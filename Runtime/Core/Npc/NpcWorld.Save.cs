using System;
using System.Collections.Generic;
using System.Globalization;

namespace Loreman.Npc
{
    // Saving the world and giving it back. A save outlives the build it was made on, and the world is not the one it was made in, so:
    //  - an instance record is given to the instance that has the same id; one for an NPC that is not in the world is kept (pending) and given to it when it is spawned, and a save writes it again;
    //  - shared memory the world has no brain for yet is kept the same way, and given when a brain that has the variable is spawned;
    //  - nothing here is in the tick path.
    public sealed partial class NpcWorld
    {
        private readonly Dictionary<string, NpcInstanceSave> _pending = new Dictionary<string, NpcInstanceSave>(StringComparer.Ordinal);
        private readonly Dictionary<string, long> _pendingOrder = new Dictionary<string, long>(StringComparer.Ordinal);
        private readonly Dictionary<long, NpcVariableSave> _pendingShared = new Dictionary<long, NpcVariableSave>();
        private long _pendingSequence;
        private INpcEntityResolver _resolver;
        private int _restoreLogged;

        /// <summary>Above 0 while a save is being made or given back: what an action asks of the world meanwhile (a save, a load) is refused, as it is while the world ticks.</summary>
        private int _exclusive;

        private const int MaxRestoreLogs = 20;

        /// <summary>The place in the order of spawning that a save may name: more is nonsense (and would run the counter out).</summary>
        private const long MaxOrder = 1L << 40;

        /// <summary>What turns the objects of the game into ids in a save and back (also for the records that are given to NPCs spawned later); null: objects are not saved and are restored empty.</summary>
        public INpcEntityResolver EntityResolver
        {
            get => _resolver;
            set => _resolver = value;
        }

        /// <summary>
        /// An instance was spawned and given the record that a load kept for its id (<see cref="Load"/>), with what of it was not given back as it was. Raised in <see cref="Spawn"/>, while the
        /// instance is made: do not tick the world from it.
        /// </summary>
        public event Action<NpcInstance, NpcRestoreReport> Restored;

        /// <summary>How many records wait for an NPC to be spawned.</summary>
        public int PendingCount => _pending.Count;

        /// <summary>A copy of the records that wait for their NPC, in the order they came.</summary>
        public IReadOnlyList<NpcInstanceSave> GetPending()
        {
            var list = new List<KeyValuePair<long, NpcInstanceSave>>(_pending.Count);
            foreach (var pair in _pending) list.Add(new KeyValuePair<long, NpcInstanceSave>(_pendingOrder[pair.Key], pair.Value));
            list.Sort((a, b) => a.Key.CompareTo(b.Key));
            var records = new List<NpcInstanceSave>(list.Count);
            foreach (var pair in list) records.Add(pair.Value);
            return records;
        }

        /// <summary>Forgets the record of an NPC that is not coming back (the game knows it was deleted for good). False when there was none.</summary>
        public bool DropPending(string instanceId)
        {
            if (instanceId == null || !_pending.Remove(instanceId)) return false;
            _pendingOrder.Remove(instanceId);
            return true;
        }

        /// <summary>Forgets every record that waits, and the shared values that wait.</summary>
        public void ClearPending()
        {
            _pending.Clear();
            _pendingOrder.Clear();
            _pendingShared.Clear();
        }

        // ── saving ──

        /// <summary>
        /// The state of every NPC of the world: where its brain is, its memory, counters, interrupts, queue of events, generator and class, what its actions wrote (<see cref="NpcAction.Save"/>), the
        /// shared memory, and the records a load kept for NPCs that are not here. Time in it is relative, so it can be loaded into a world with another clock. Not while the world ticks.
        /// </summary>
        /// <param name="resolver">Objects of the game as ids; <see cref="EntityResolver"/> when null.</param>
        public NpcWorldSave Save(INpcEntityResolver resolver = null)
        {
            if (_ticking || _exclusive > 0) throw new InvalidOperationException("Loreman: the world is being ticked, saved or loaded. An action cannot save it.");
            _exclusive++;
            try
            {
                return SaveNow(resolver ?? _resolver);
            }
            finally
            {
                _exclusive--;
            }
        }

        private NpcWorldSave SaveNow(INpcEntityResolver resolver)
        {
            var save = new NpcWorldSave();
            for (var slot = 0; slot < _shared.Count; slot++)
            {
                var value = _shared[slot];
                save.shared.Add(new NpcVariableSave { key = _sharedKeyOf[slot], name = _sharedNames[slot], type = (int)value.Type, v = NpcSaveValues.Encode(value, resolver) });
            }
            foreach (var pair in _pendingShared)
                if (!_sharedKeys.ContainsKey(pair.Key)) save.shared.Add(pair.Value);

            foreach (var instance in _instances)
            {
                if (instance.IsRemoved) continue;
                save.instances.Add(instance.Save(resolver));
            }
            // every record that waits is written: also one a live instance with its id did not take (it is another NPC), so nothing a load kept is lost
            foreach (var record in GetPending()) save.instances.Add(record);
            return save;
        }

        // ── loading ──

        /// <summary>
        /// Gives the NPCs of the world the state a save holds, and says what could not be given back as it was (<see cref="NpcRestoreReport"/>): a new build may have other states, variables and
        /// actions. An instance with the id of a record gets it now (its actions are told: <c>OnEnter</c> with <see cref="NpcContext.IsRestore"/>, then <see cref="NpcAction.Load"/>); a record for an
        /// NPC that is not in the world is kept, written again by the next <see cref="Save"/>, and given to the NPC when it is spawned. A save that is none, or of a version this package does not read,
        /// loads nothing and is told in the report; nothing here throws for what a file holds. Not while the world ticks.
        /// </summary>
        /// <param name="resolver">Finds the objects of the game again; remembered for the records that wait (<see cref="EntityResolver"/>). Without one they are restored empty.</param>
        /// <param name="npcExists">Tells whether an NPC (its id in Loreman) is in the build: a record for one that is not is told as <see cref="NpcRestoreReason.NpcRemoved"/>, not as one that only waits.</param>
        public NpcRestoreReport Load(NpcWorldSave save, INpcEntityResolver resolver = null, Func<Guid, bool> npcExists = null)
        {
            if (_ticking || _exclusive > 0) throw new InvalidOperationException("Loreman: the world is being ticked, saved or loaded. An action cannot load into it.");
            var report = new NpcRestoreReport();
            if (save == null)
            {
                report.Fail(NpcRestoreReason.InvalidSave, "There is no save to load.");
                return Finish(report);
            }
            if (save.version < 1 || save.version > NpcWorldSave.CurrentVersion)
            {
                report.Fail(NpcRestoreReason.UnknownVersion, "The save is of version " + save.version + "; this package reads version " + NpcWorldSave.CurrentVersion + " and older. Nothing was loaded.");
                return Finish(report);
            }
            if (resolver != null) _resolver = resolver;
            resolver = resolver ?? _resolver;

            // a load replaces what the world was keeping from an earlier one: a game that loads slot B after slot A must not find the NPCs of A in it
            ClearPending();
            var restored = new List<KeyValuePair<NpcInstance, NpcRestoreReport>>();
            _exclusive++;
            try
            {
                LoadNow(save, resolver, npcExists, report, restored);
            }
            finally
            {
                _exclusive--;
            }
            foreach (var pair in restored) RaiseRestored(pair.Key, pair.Value);
            return Finish(report);
        }

        private void LoadNow(NpcWorldSave save, INpcEntityResolver resolver, Func<Guid, bool> npcExists, NpcRestoreReport report, List<KeyValuePair<NpcInstance, NpcRestoreReport>> restored)
        {
            if (save.shared != null)
            {
                var shared = Math.Min(save.shared.Count, NpcSaveLimits.Entries);
                if (save.shared.Count > shared) report.Add(string.Empty, string.Empty, NpcRestoreReason.TooMany, string.Empty, "The save has more shared variables than " + NpcSaveLimits.Entries + ": the rest were ignored.");
                for (var i = 0; i < shared; i++)
                    if (save.shared[i] != null) LoadShared(save.shared[i], report);
            }

            if (save.instances != null)
            {
                var count = Math.Min(save.instances.Count, NpcSaveLimits.Instances);
                if (save.instances.Count > count) report.Add(string.Empty, string.Empty, NpcRestoreReason.TooMany, string.Empty, "The save has more NPCs than " + NpcSaveLimits.Instances + ": the rest were ignored.");
                var seen = new HashSet<string>(StringComparer.Ordinal);
                var live = new Dictionary<string, NpcInstance>(StringComparer.Ordinal); // a record finds its instance without a search of the whole world
                foreach (var instance in _instances)
                    if (!instance.IsRemoved && !live.ContainsKey(instance.Id)) live[instance.Id] = instance;
                for (var i = 0; i < count; i++)
                {
                    var record = save.instances[i];
                    if (record == null || string.IsNullOrEmpty(record.id))
                    {
                        report.Add(string.Empty, string.Empty, NpcRestoreReason.InvalidValue, string.Empty, "A record of an NPC has no id: it was ignored.");
                        continue;
                    }
                    record.Normalize();
                    if (!seen.Add(record.id + "|" + record.npc)) // one id may be two NPCs: the record of the other is kept (see NpcMismatch)
                    {
                        report.Add(record.id, record.npc, NpcRestoreReason.DuplicateRecord, record.id, "The save has two records of the NPC " + record.id + ": the first was used.");
                        continue;
                    }
                    live.TryGetValue(record.id, out var found);
                    LoadInstance(record, found, resolver, npcExists, report, restored);
                }
            }
        }

        private NpcRestoreReport Finish(NpcRestoreReport report)
        {
            if (report.HasResets || !report.IsValid)
                Log.Warning("Loreman: loading the saved NPCs: " + report.Summary());
            return report;
        }

        private void LoadInstance(NpcInstanceSave record, NpcInstance live, INpcEntityResolver resolver, Func<Guid, bool> npcExists, NpcRestoreReport report,
            List<KeyValuePair<NpcInstance, NpcRestoreReport>> restored)
        {
            if (live != null)
            {
                if (!SameNpc(live, record))
                {
                    report.Add(record.id, record.npc, NpcRestoreReason.NpcMismatch, record.id, "The NPC " + record.id + " is another NPC in the world than in the save: its record is kept and was not used.");
                    Keep(record);
                    report.AddPending(record);
                    return;
                }
                _pending.Remove(record.id); // what is loaded now is what counts
                _pendingOrder.Remove(record.id);
                var own = new NpcRestoreReport();
                RestoreInto(live, record, resolver, own);
                own.Restored = 1;
                live.LastRestore = own;
                report.Merge(own);
                report.Restored++;
                restored.Add(new KeyValuePair<NpcInstance, NpcRestoreReport>(live, own));
                return;
            }
            Keep(record);
            report.AddPending(record);
            if (npcExists != null && Guid.TryParse(record.npc, out var npc) && npc != Guid.Empty && !Exists(npcExists, npc))
                report.Add(record.id, record.npc, NpcRestoreReason.NpcRemoved, record.id, "The NPC " + record.id + " (" + record.npc + ") is not in the build any more: its record is kept, and saved again.");
            else
                report.Add(record.id, record.npc, NpcRestoreReason.Orphaned, record.id, "No NPC " + record.id + " is in the world: its record is kept until it is spawned, and saved again.");
        }

        private static bool Exists(Func<Guid, bool> exists, Guid npc)
        {
            try
            {
                return exists(npc);
            }
            catch (Exception)
            {
                return true; // not knowing is not a reason to call it gone
            }
        }

        private void Keep(NpcInstanceSave record)
        {
            _pending[record.id] = record;
            _pendingOrder[record.id] = ++_pendingSequence;
        }

        /// <summary>The record is of this NPC: the ids in Loreman are the same, and when one of them is not known, the brain has the name it had.</summary>
        private static bool SameNpc(NpcInstance instance, NpcInstanceSave record)
        {
            if (Guid.TryParse(record.npc, out var saved) && saved != Guid.Empty && instance.NpcId != Guid.Empty) return saved == instance.NpcId;
            return string.IsNullOrEmpty(record.program) || string.Equals(record.program, instance.Program.Name, StringComparison.Ordinal);
        }

        /// <summary>Gives a record to an instance; what goes wrong in it (an action that throws is caught already) cannot take a load or a spawn down.</summary>
        private void RestoreInto(NpcInstance instance, NpcInstanceSave record, INpcEntityResolver resolver, NpcRestoreReport report)
        {
            _exclusive++;
            try
            {
                instance.Restore(record, resolver, report);
            }
            catch (Exception e)
            {
                Log.Error("Loreman NPC " + instance.Id + ": giving back the saved state failed.", e);
                report.Add(instance.Id, record.npc, NpcRestoreReason.RestoreFailed, string.Empty, "Giving back the saved state failed: " + e.Message);
            }
            finally
            {
                _exclusive--;
            }
        }

        /// <summary>Keeps the state of an instance that is about to leave the world (an <c>NpcBrain</c> that is disabled), as a record that waits: the next instance with its id gets it, and a save writes it. False when the world cannot be saved now.</summary>
        public bool Park(NpcInstance instance)
        {
            if (instance == null || instance.World != this || instance.IsRemoved || _ticking || _exclusive > 0) return false;
            _exclusive++;
            try
            {
                Keep(instance.Save(_resolver));
                return true;
            }
            catch (Exception e)
            {
                Log.Error("Loreman NPC " + instance.Id + ": its state could not be kept.", e);
                return false;
            }
            finally
            {
                _exclusive--;
            }
        }

        private void RaiseRestored(NpcInstance instance, NpcRestoreReport report)
        {
            var handler = Restored;
            if (handler == null) return;
            try
            {
                handler(instance, report);
            }
            catch (Exception e)
            {
                Log.Error("Loreman NPC " + instance.Id + ": a handler of Restored failed.", e);
            }
        }

        /// <summary>A new instance has the id of a record a load kept: it is given back now, at the end of <see cref="Spawn"/>.</summary>
        private void RestorePending(NpcInstance instance)
        {
            if (!_pending.TryGetValue(instance.Id, out var record)) return;
            var report = new NpcRestoreReport();
            if (!SameNpc(instance, record))
            {
                report.Add(instance.Id, record.npc, NpcRestoreReason.NpcMismatch, instance.Id, "The NPC " + instance.Id + " is another NPC than the one in the save: its record is kept and was not used.");
                instance.LastRestore = report;
                LogRestore(instance, report);
                return;
            }
            _pending.Remove(instance.Id);
            _pendingOrder.Remove(instance.Id);
            record.Normalize();
            RestoreInto(instance, record, _resolver, report);
            report.Restored = 1;
            instance.LastRestore = report;
            LogRestore(instance, report);
            RaiseRestored(instance, report);
        }

        private void LogRestore(NpcInstance instance, NpcRestoreReport report)
        {
            if (!report.HasResets && report.Entries.Count == 0) return;
            if (_restoreLogged > MaxRestoreLogs) return;
            if (_restoreLogged++ == MaxRestoreLogs)
            {
                Log.Warning("Loreman: more NPCs got a saved state that did not fit this build; they are not told one by one (NpcWorld.Restored and NpcInstance.LastRestore have each report).");
                return;
            }
            Log.Warning("Loreman NPC " + instance.Id + ": the saved state does not fit this build in some places: " + report.Summary());
        }

        // ── shared memory ──

        private void LoadShared(NpcVariableSave record, NpcRestoreReport report)
        {
            if (_sharedKeys.TryGetValue(record.key, out var slot)) ApplyShared(record, slot, report);
            else _pendingShared[record.key] = record; // no brain that has it is spawned yet
        }

        private void TakePendingShared(long key, int slot)
        {
            if (!_pendingShared.TryGetValue(key, out var record)) return;
            _pendingShared.Remove(key);
            var report = new NpcRestoreReport();
            ApplyShared(record, slot, report);
            if (report.HasResets) Log.Warning("Loreman: the saved shared variable “" + _sharedNames[slot] + "” does not fit this build: " + report.Summary());
        }

        private void ApplyShared(NpcVariableSave record, int slot, NpcRestoreReport report)
        {
            var name = _sharedNames[slot];
            var type = _shared[slot].Type;
            if (!NpcSaveValues.TryDecode(record.type, record.v, _resolver, out var value, out var unresolved))
            {
                report.Add(string.Empty, string.Empty, NpcRestoreReason.InvalidValue, name, "The saved value of the shared variable “" + name + "” cannot be read: it keeps " + _shared[slot] + ".");
                return;
            }
            if (unresolved) report.Add(string.Empty, string.Empty, NpcRestoreReason.EntityUnresolved, name, "The object of the shared variable “" + name + "” cannot be found again: it is empty.");
            if (!NpcSaveValues.TryAdapt(value, type, out var adapted))
            {
                report.Add(string.Empty, string.Empty, NpcRestoreReason.VariableTypeChanged, name, "The shared variable “" + name + "” was a " + value.Type + " and is a " + type + " now: it keeps " + _shared[slot] + ".");
                return;
            }
            if (value.Type != type)
                report.Add(string.Empty, string.Empty, NpcRestoreReason.VariableTypeChanged, name, "The shared variable “" + name + "” was a " + value.Type + " and is a " + type + " now: the value is " + adapted + ".");
            _shared[slot] = adapted;
        }

        // ── the schedule ──

        /// <summary>The class and the time of the next tick of a restored instance: what it was waiting for, or, when it sleeps, what it waits for now.</summary>
        internal void RestoreSchedule(NpcInstance instance, NpcInstanceSave save)
        {
            if (instance.IsRemoved) return;
            if (save.order > 0 && save.order < MaxOrder)
            {
                instance.Order = save.order;
                if (save.order > _orderSequence) _orderSequence = save.order; // a later instance goes after the restored ones; the numbers of ids and seeds (_spawned) are left alone
            }
            if (save.phase >= 0f && save.phase < 1f) instance.Phase = save.phase;
            instance.PhasePending = save.phasePending;
            var tickClass = save.tickClass >= 0 && save.tickClass <= (int)NpcTickClass.Asleep ? (NpcTickClass)save.tickClass : instance.TickClass;
            instance.SetTickClass(tickClass);

            double at;
            if (tickClass == NpcTickClass.Asleep)
            {
                var wake = instance.NextWake(Now);
                if (double.IsPositiveInfinity(wake))
                {
                    if (!instance.HoldsSchedule) HeapRemove(instance); // nothing is waited for: an event or a change of class will bring it back
                    return;
                }
                at = Math.Max(wake, Now);
            }
            else at = Now + Math.Min(NpcSaveValues.Seconds(save.nextTickIn), Schedule.IntervalOf(tickClass));
            if (instance.HoldsSchedule)
            {
                instance.NextTick = at; // it is put in the heap when the update is over
                return;
            }
            Set(instance, at);
        }
    }
}
