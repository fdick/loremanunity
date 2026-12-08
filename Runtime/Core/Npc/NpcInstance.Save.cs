using System;
using System.Collections.Generic;
using System.Globalization;

namespace Loreman.Npc
{
    // Saving an instance and giving it back, also to a build that is not the one it was saved on (docs/NPC.ru.md §6.5). A save names states, transitions and variables by their stable
    // keys; what a build no longer has is dropped and told in the report, and what is left is put together again from the NEW program: the ancestors of an active state are the ones
    // the new graph says it has, so a state that was moved inside its brain is found where it is now.
    public sealed partial class NpcInstance
    {
        /// <summary>What the last restore of this instance did not give back as it was; null when it was never restored from a save.</summary>
        public NpcRestoreReport LastRestore { get; internal set; }

        // ── saving ──

        internal NpcInstanceSave Save(INpcEntityResolver resolver)
        {
            var now = World.Now;
            var save = new NpcInstanceSave
            {
                id = Id,
                npc = NpcId == Guid.Empty ? string.Empty : NpcId.ToString("D"),
                program = Program.Name,
                seed = _random.State.ToString(CultureInfo.InvariantCulture),
                tickClass = (int)_tickClass,
                nextTickIn = HeapIndex >= 0 ? Math.Max(0, NextTick - now) : 0,
                phase = Phase,
                phasePending = PhasePending,
                order = Order,
                started = _started,
                rootFinished = _frames[0].Finished,
                rootStatus = (int)_frames[0].Status,
                rootExit = _frames[0].Exit,
                ticked = _tick > 0,
                sinceTick = _tick > 0 ? Math.Max(0, now - _lastTick) : 0,
                overBudget = _overBudget,
            };

            foreach (var v in Program.Variables)
            {
                if (v.Scope != NpcScope.Local && v.Scope != NpcScope.Npc) continue; // parameters come from the build and the scene, shared ones are the world's
                save.variables.Add(new NpcVariableSave { key = v.Key, name = v.Path, type = (int)v.Type, v = NpcSaveValues.Encode(Read(v.Index), resolver) });
            }

            foreach (var t in Program.Transitions)
            {
                if (t.CounterSlot >= 0 && _fires[t.CounterSlot] > 0) save.fires.Add(new NpcFiresSave { transition = t.Key, count = _fires[t.CounterSlot] });
                if (t.CooldownSlot < 0) continue;
                var ready = _cooldownReady[t.CooldownSlot];
                if (double.IsPositiveInfinity(ready)) save.cooldowns.Add(new NpcCooldownSave { transition = t.Key, waiting = true });
                else if (ready > now) save.cooldowns.Add(new NpcCooldownSave { transition = t.Key, remaining = ready - now });
            }

            foreach (var s in Program.States)
            {
                if (s.ResumeSlot < 0 || _resume[s.ResumeSlot] < 0) continue;
                save.resumes.Add(new NpcResumeSave { state = s.Key, child = Program.States[_resume[s.ResumeSlot]].Key });
            }

            for (var i = 0; i < _eventCount; i++)
            {
                var slot = _events[i];
                var type = Program.Events[slot.Event];
                var e = new NpcEventSave { type = type.Id.ToString("D"), age = Math.Max(0, now - slot.SentAt), heard = slot.Serial <= _heardUpTo };
                for (var f = 0; f < type.Fields.Count; f++)
                {
                    var value = slot.Fields != null ? slot.Fields[f] : default;
                    e.fields.Add(new NpcValueSave { type = (int)value.Type, v = NpcSaveValues.Encode(value, resolver) });
                }
                save.events.Add(e);
            }

            // the active states first; each interrupt's put-aside states after, the last one first, because a level may be inside what a later interrupt put aside
            var recordOf = new int[_frames.Length];
            for (var i = 0; i < recordOf.Length; i++) recordOf[i] = -2;
            if (_frames[0].Child >= 0) EmitFrame(save, recordOf, _frames[0].Child, -1, false, now, resolver);
            for (var k = _stackCount - 1; k >= 0; k--)
            {
                var level = _stack[k].Level;
                if (level != 0 && recordOf[level] == -2) continue; // a level that was not written: it cannot be (the stack is dropped when its level goes), but a save must not fail for it
                EmitFrame(save, recordOf, _stack[k].Frame, level == 0 ? -1 : recordOf[level], true, now, resolver);
            }
            for (var k = 0; k < _stackCount; k++)
            {
                var record = recordOf[_stack[k].Frame];
                if (record < 0) continue;
                save.stack.Add(new NpcStackSave { frame = record, transition = _stack[k].Transition >= 0 ? Program.Transitions[_stack[k].Transition].Key : 0 });
            }
            return save;
        }

        private void EmitFrame(NpcInstanceSave save, int[] recordOf, int frame, int parentRecord, bool suspended, double now, INpcEntityResolver resolver)
        {
            var f = _frames[frame];
            var state = Program.States[f.State];
            var record = new NpcFrameSave
            {
                key = state.Key,
                parent = parentRecord,
                path = state.Path,
                elapsed = Math.Max(0, (suspended ? f.SuspendedAt : now) - f.EnteredAt),
                finished = f.Finished,
                status = (int)f.Status,
                outcome = f.Outcome,
                exit = f.Exit,
            };
            if (f.Action != null && !f.Finished && state.ActionIndex >= 0)
            {
                var type = Program.Actions[state.ActionIndex];
                record.action = type.Id.ToString("D");
                record.signature = type.Signature;
                record.data = WriteAction(f.Action, state, resolver);
            }
            var index = save.frames.Count;
            save.frames.Add(record);
            recordOf[frame] = index;
            var parallel = state.Kind == NpcStateKind.Parallel;
            for (var child = f.Child; child >= 0; child = parallel ? _frames[child].Next : -1) EmitFrame(save, recordOf, child, index, suspended, now, resolver);
        }

        private string WriteAction(NpcAction action, BrainState state, INpcEntityResolver resolver)
        {
            var writer = new NpcStateWriter(resolver, NpcSaveLimits.ActionDataBytes);
            try
            {
                action.Save(writer);
            }
            catch (Exception e)
            {
                World.Log.Error("Loreman NPC " + Id + ": Save of " + state.Action.Name + " (" + state.Path + ") failed; the data of the action is not saved.", e);
                return string.Empty;
            }
            if (writer.Overflowed)
            {
                World.Log.Warning("Loreman NPC " + Id + ": the action " + state.Action.Name + " (" + state.Path + ") wrote more than " + NpcSaveLimits.ActionDataBytes + " bytes into a save, or a value that cannot be saved; its data is not saved.");
                return string.Empty;
            }
            return writer.ToBase64();
        }

        // ── restoring ──

        private string NpcText => NpcId == Guid.Empty ? string.Empty : NpcId.ToString("D");

        private void Note(NpcRestoreReport report, NpcRestoreReason reason, string subject, string message) => report.Add(Id, NpcText, reason, subject, message);

        /// <summary>
        /// Gives the instance what a save holds. What the instance was doing is left (its actions are told they were aborted), then memory, counters, events and the active states are put back;
        /// the report tells what was not. The world calls it, not while it ticks.
        /// </summary>
        internal void Restore(NpcInstanceSave save, INpcEntityResolver resolver, NpcRestoreReport report)
        {
            if (IsRemoved) return;
            save.Normalize();
            var wasBusy = _busy;
            _busy = true; // what an action asks of its instance meanwhile (Restart, Remove) waits for the end, as in a tick
            try
            {
                Forget();
                _tick = save.ticked ? Math.Max(_tick, 1) : 0; // a transition that fires while the states are put back counts in this tick, not in the next one
                RestoreMemory(save, resolver, report);
                RestoreCounters(save, report);
                RestoreEvents(save, resolver, report);
                try
                {
                    RestoreTree(save, resolver, report);
                }
                catch (Exception e)
                {
                    World.Log.Error("Loreman NPC " + Id + ": restoring the active states failed; the brain starts from its start.", e);
                    Note(report, NpcRestoreReason.RestoreFailed, string.Empty, "The active states could not be put back (" + e.Message + "): the brain starts from its start.");
                    ResetFrames();
                }
                FreeWaitingCooldowns();
                if (_rec != null) RecordHistory(NpcHistoryKind.Restored, -1, _frames[0].Child >= 0 ? _frames[_frames[0].Child].State : -1);
                var now = World.Now;
                _lastTick = now - NpcSaveValues.Seconds(save.sinceTick);
                _overBudget = save.overBudget;
                if (ulong.TryParse(save.seed, NumberStyles.None, CultureInfo.InvariantCulture, out var seed)) _random = new NpcRandom(seed);
                else Note(report, NpcRestoreReason.InvalidValue, "seed", "The random generator has no valid state in the save: it goes on from the one it has.");
            }
            finally
            {
                _busy = wasBusy;
            }
            if (!wasBusy) Deferred();
            World.RestoreSchedule(this, save);
        }

        /// <summary>Lets go of what the instance is doing and counting, as a new one: the actions that run are told they were aborted. Memory is left (what a save does not name keeps its value).</summary>
        private void Forget()
        {
            LeaveAll();
            ForgetEvents();
            if (_rec != null) _rec.ForgetJudgements();
            _stackCount = 0;
            _started = false;
            _restartPending = false;
            _frames[0].Finished = false;
            _frames[0].FiredTick = 0;
            ForgetResume();
            Array.Clear(_fires, 0, _fires.Length);
            for (var i = 0; i < _cooldownReady.Length; i++) _cooldownReady[i] = double.NegativeInfinity;
            Array.Clear(_budgets, 0, _budgets.Length);
        }

        /// <summary>The frames as a new instance has them: for a restore that failed half way (actions it entered are not told).</summary>
        private void ResetFrames()
        {
            _free = -1;
            for (var i = _frames.Length - 1; i > 0; i--)
            {
                _frames[i] = new Frame { Next = _free, Child = -1 };
                _free = i;
            }
            _frames[0] = new Frame { State = 0, Parent = -1, Child = -1, Next = -1, Serial = ++_serials };
            _stackCount = 0;
            _started = false;
            _restartPending = false;
        }

        /// <summary>
        /// A cooldown that counts from leaving its target waits while the target is active. When the restore does not bring the target back (it was not saved, or is gone), nobody will leave it:
        /// the time starts now, as <c>ExitSubtree</c> does when the state is aborted.
        /// </summary>
        private void FreeWaitingCooldowns()
        {
            foreach (var t in Program.Transitions)
            {
                if (t.CooldownSlot < 0 || !double.IsPositiveInfinity(_cooldownReady[t.CooldownSlot])) continue;
                var there = false;
                for (var i = 1; i < _frames.Length && !there; i++)
                    there = _frames[i].Serial != 0 && _frames[i].State == t.To;
                if (!there) _cooldownReady[t.CooldownSlot] = World.Now + t.Cooldown;
            }
        }

        private void ForgetEvents()
        {
            while (_eventCount > 0) RemoveEvent(_eventCount - 1);
            _heardUpTo = _lastSerial;
        }

        private void RestoreMemory(NpcInstanceSave save, INpcEntityResolver resolver, NpcRestoreReport report)
        {
            var saved = new Dictionary<long, NpcVariableSave>();
            var count = Math.Min(save.variables.Count, NpcSaveLimits.Entries);
            for (var i = 0; i < count; i++)
            {
                var record = save.variables[i];
                if (record != null && !saved.ContainsKey(record.key)) saved[record.key] = record;
            }
            foreach (var v in Program.Variables)
            {
                if (v.Scope != NpcScope.Local && v.Scope != NpcScope.Npc) continue;
                if (!saved.TryGetValue(v.Key, out var record))
                {
                    Note(report, NpcRestoreReason.VariableAdded, v.Path, "The variable “" + v.Path + "” is new: it starts with " + Read(v.Index) + ".");
                    continue;
                }
                saved.Remove(v.Key);
                if (!NpcSaveValues.TryDecode(record.type, record.v, resolver, out var value, out var unresolved))
                {
                    Note(report, NpcRestoreReason.InvalidValue, v.Path, "The saved value of “" + v.Path + "” cannot be read: it keeps " + Read(v.Index) + ".");
                    continue;
                }
                if (unresolved) Note(report, NpcRestoreReason.EntityUnresolved, v.Path, "The object of “" + v.Path + "” cannot be found again: it is empty.");
                if (!NpcSaveValues.TryAdapt(value, v.Type, out var adapted))
                {
                    Note(report, NpcRestoreReason.VariableTypeChanged, v.Path, "The variable “" + v.Path + "” was a " + (NpcValueType)record.type + " and is a " + v.Type + " now: it keeps " + Read(v.Index) + ".");
                    continue;
                }
                if (value.Type != v.Type)
                    Note(report, NpcRestoreReason.VariableTypeChanged, v.Path, "The variable “" + v.Path + "” was a " + (NpcValueType)record.type + " and is a " + v.Type + " now: the value is " + adapted + ".");
                Write(v.Index, adapted);
            }
            foreach (var pair in saved)
            {
                if (Program.FindVariable(pair.Key) >= 0) continue; // a parameter or a shared variable: not the save's to give
                Note(report, NpcRestoreReason.VariableRemoved, pair.Value.name ?? string.Empty, "The variable “" + pair.Value.name + "” is not in the brain any more: its value was dropped.");
            }
        }

        private void RestoreCounters(NpcInstanceSave save, NpcRestoreReport report)
        {
            var now = World.Now;
            var fires = Math.Min(save.fires.Count, NpcSaveLimits.Entries);
            for (var i = 0; i < fires; i++)
            {
                var record = save.fires[i];
                if (record == null) continue;
                var index = Program.FindTransitionByKey(record.transition);
                if (index < 0 || Program.Transitions[index].CounterSlot < 0)
                {
                    Note(report, NpcRestoreReason.TransitionRemoved, record.transition.ToString(CultureInfo.InvariantCulture), "A transition that counted its fires is gone (or has no limit now): its counter was dropped.");
                    continue;
                }
                if (record.count < 0)
                {
                    Note(report, NpcRestoreReason.InvalidValue, record.transition.ToString(CultureInfo.InvariantCulture), "A counter of fires is negative in the save: it was dropped.");
                    continue;
                }
                var t = Program.Transitions[index];
                _fires[t.CounterSlot] = Math.Min(record.count, t.MaxFires);
            }
            var cooldowns = Math.Min(save.cooldowns.Count, NpcSaveLimits.Entries);
            for (var i = 0; i < cooldowns; i++)
            {
                var record = save.cooldowns[i];
                if (record == null) continue;
                var index = Program.FindTransitionByKey(record.transition);
                if (index < 0 || Program.Transitions[index].CooldownSlot < 0)
                {
                    Note(report, NpcRestoreReason.TransitionRemoved, record.transition.ToString(CultureInfo.InvariantCulture), "A transition that had a cooldown running is gone (or has none now): the cooldown was dropped.");
                    continue;
                }
                var t = Program.Transitions[index];
                if (record.waiting)
                {
                    if (t.CooldownFrom == NpcCooldownFrom.Exit && t.To >= 0) _cooldownReady[t.CooldownSlot] = double.PositiveInfinity;
                    continue;
                }
                var remaining = Math.Min(NpcSaveValues.Seconds(record.remaining), t.Cooldown); // a cooldown that was made shorter does not wait longer than it says
                if (remaining > 0) _cooldownReady[t.CooldownSlot] = now + remaining;
            }
            foreach (var record in save.resumes)
            {
                if (record == null) continue;
                var state = Program.FindStateByKey(record.state);
                var child = Program.FindStateByKey(record.child);
                if (state > 0 && child > 0 && Program.States[state].ResumeSlot >= 0 && Program.States[child].Parent == state) _resume[Program.States[state].ResumeSlot] = child;
            }
        }

        private void RestoreEvents(NpcInstanceSave save, INpcEntityResolver resolver, NpcRestoreReport report)
        {
            var now = World.Now;
            var first = _lastSerial;
            var heardUpTo = first;
            var count = Math.Min(save.events.Count, NpcSaveLimits.Events * 4);
            for (var i = 0; i < count; i++)
            {
                var record = save.events[i];
                if (record == null) continue;
                var index = Guid.TryParse(record.type, out var id) ? Program.FindEvent(id) : -1;
                if (index < 0)
                {
                    Note(report, NpcRestoreReason.EventDropped, record.type ?? string.Empty, "A waiting event is not one this brain listens to any more: it was dropped.");
                    continue;
                }
                if (_eventCount >= _events.Length)
                {
                    Note(report, NpcRestoreReason.EventDropped, record.type, "More events were waiting than a queue holds: the rest were dropped.");
                    break;
                }
                var type = Program.Events[index];
                NpcValue[] fields = null;
                if (type.Fields.Count > 0)
                {
                    fields = World.RentPayload();
                    for (var f = 0; f < type.Fields.Count; f++)
                    {
                        var field = type.Fields[f];
                        var value = default(NpcValue);
                        var given = record.fields != null && f < record.fields.Count && record.fields[f] != null
                            && NpcSaveValues.TryDecode(record.fields[f].type, record.fields[f].v, resolver, out value, out _);
                        if (given && !value.IsNone && NpcValueTypes.Fits(field.Type, value.Type)) fields[f] = NpcValueTypes.Convert(value, field.Type);
                        else fields[f] = field.IsRequired ? NpcValue.Zero(field.Type) : field.Default;
                    }
                }
                _events[_eventCount++] = new EventSlot { Event = index, Serial = ++_lastSerial, SentAt = now - NpcSaveValues.Seconds(record.age), Fields = fields };
                if (record.heard) heardUpTo = _lastSerial;
            }
            _heardUpTo = heardUpTo;
        }

        // ── the active states ──

        /// <summary>What is worked out from the saved states before any is made: which saved state is which state of the new program, and which of them the new tree is made of.</summary>
        private sealed class Plan
        {
            public NpcFrameSave[] Records;
            public int[] State;
            public int[] Parent;
            public int[] Owner;
            public bool[] HasChild;
            public int[] Claim;
            public int[] ActiveChild;
            public int[] RecordOf;
            public bool[] Anchor;
            public bool[] Exact;
            public int[] FrameOf;
            public int Kept;
            public int[] LevelOf;
            public int[] RootOf;
            public int[] TransitionOf;
        }

        private const int Free = -2;

        private void RestoreTree(NpcInstanceSave save, INpcEntityResolver resolver, NpcRestoreReport report)
        {
            var now = World.Now;
            _started = save.started;
            if (!_started) return; // never ticked: it enters its start in its first tick
            if (save.rootFinished)
            {
                _frames[0].Finished = true;
                _frames[0].Status = save.rootStatus == (int)NpcStatus.Failure ? NpcStatus.Failure : NpcStatus.Success;
                _frames[0].Exit = -1;
                _restartPending = true; // a brain that ended starts again
                return;
            }

            var states = Program.States;
            var n = Math.Min(save.frames.Count, NpcSaveLimits.FramesPerInstance);
            var plan = new Plan
            {
                Records = new NpcFrameSave[n],
                State = new int[n],
                Parent = new int[n],
                Owner = new int[n],
                HasChild = new bool[n],
                Claim = new int[states.Length],
                ActiveChild = new int[states.Length],
                RecordOf = new int[states.Length],
                Anchor = new bool[states.Length],
                Exact = new bool[states.Length],
                FrameOf = new int[states.Length],
            };
            for (var s = 0; s < states.Length; s++)
            {
                plan.Claim[s] = Free;
                plan.ActiveChild[s] = -1;
                plan.RecordOf[s] = -1;
                plan.FrameOf[s] = -1;
            }
            var stackRoot = new int[n];
            for (var r = 0; r < n; r++)
            {
                var record = save.frames[r];
                plan.Records[r] = record;
                plan.State[r] = record == null ? -1 : Program.FindStateByKey(record.key);
                if (plan.State[r] == 0) plan.State[r] = -1; // the brain itself is not a state of its path
                plan.Parent[r] = record != null && record.parent >= 0 && record.parent < r ? record.parent : -1;
            }

            // the put-aside states are told by the stack: each root starts a group of its own, and what hangs under it belongs to that group; the active states are group -1
            var entries = Math.Min(save.stack.Count, 64);
            var rootOf = new int[entries];
            plan.RootOf = rootOf;
            for (var k = 0; k < entries; k++)
            {
                var entry = save.stack[k];
                rootOf[k] = entry != null && entry.frame >= 0 && entry.frame < n && stackRoot[entry.frame] == 0 ? entry.frame : -1;
                if (rootOf[k] >= 0) stackRoot[rootOf[k]] = k + 1;
            }
            for (var r = 0; r < n; r++)
            {
                plan.Owner[r] = stackRoot[r] > 0 ? stackRoot[r] - 1 : plan.Parent[r] < 0 ? -1 : plan.Owner[plan.Parent[r]];
                if (plan.Parent[r] >= 0 && plan.Owner[r] == plan.Owner[plan.Parent[r]]) plan.HasChild[plan.Parent[r]] = true;
            }

            // 1. the active states: the end of each saved path is found in the new program (or its nearest ancestor that is), and the path up from it is the new graph's
            var claimedAny = false;
            for (var r = 0; r < n; r++)
            {
                if (plan.Owner[r] != -1 || plan.HasChild[r]) continue;
                var anchor = FindAnchor(plan, r, -1, 0);
                if (anchor < 0)
                {
                    Note(report, NpcRestoreReason.StateRemoved, plan.Records[r]?.path ?? string.Empty, "The state “" + plan.Records[r]?.path + "” is not in the build any more, and nothing above it is.");
                    continue;
                }
                if (!Claim(plan, anchor, -1, 0, anchor == r))
                {
                    Note(report, NpcRestoreReason.StateRemoved, plan.Records[r]?.path ?? string.Empty, "The state “" + plan.Records[r]?.path + "” and another saved state lie in the same place of the new brain: the first was kept.");
                    continue;
                }
                claimedAny = true;
                if (anchor != r)
                    Note(report, NpcRestoreReason.StateRemoved, plan.Records[r].path, "The state “" + plan.Records[r].path + "” is not in the build (or is switched off for this NPC): it goes on from “" + states[plan.State[anchor]].Path + "”, from its start.");
            }
            if (!claimedAny)
            {
                Note(report, NpcRestoreReason.NoActiveState, string.Empty, "None of the states the NPC was in is in the build any more: its brain starts from its start.");
                _started = false;
                return;
            }

            // 2. the interrupts, the first first: one that cannot be put back takes those pushed after it with it
            var kept = 0;
            plan.LevelOf = new int[entries];
            plan.TransitionOf = new int[entries];
            string dropped = null;
            for (var k = 0; k < entries && dropped == null; k++)
            {
                var why = TryClaimInterrupt(plan, save, k, report);
                if (why != null) dropped = why;
                else kept = k + 1;
            }
            // a level may be inside what a later interrupt put aside: it must be there, with what it was doing (the handler)
            for (var again = true; again;)
            {
                again = false;
                for (var k = 0; k < kept; k++)
                {
                    var level = plan.LevelOf[k];
                    var group = level == 0 ? -1 : plan.Claim[level];
                    if ((group == -1 || (group > k && group < kept)) && plan.ActiveChild[level] >= 0) continue;
                    dropped = dropped ?? "the level it was put aside at is not restored with the state that was handling it";
                    Unclaim(plan, k);
                    kept = k;
                    again = true;
                    break;
                }
            }
            if (entries > kept)
                Note(report, NpcRestoreReason.InterruptDropped, string.Empty, (entries - kept) + " interrupt(s) that waited for their “Resume” were dropped, the first for this reason: " + (dropped ?? "the stack of the save is damaged") + ".");
            plan.Kept = kept;

            // 3. the frames of everything that is claimed, parents first (a state comes after its parent in the program)
            var needed = 0;
            for (var s = 1; s < states.Length; s++)
                if (plan.Claim[s] != Free) needed++;
            if (needed > _frames.Length - 1) throw new InvalidOperationException("The saved states are more than the brain can have active.");
            plan.FrameOf[0] = 0;
            _frames[0].EnteredAt = now;
            for (var s = 1; s < states.Length; s++)
            {
                if (plan.Claim[s] == Free) continue;
                plan.FrameOf[s] = NewFrame(s, plan.FrameOf[states[s].Parent]);
                var frame = plan.FrameOf[s];
                var record = plan.RecordOf[s] >= 0 ? plan.Records[plan.RecordOf[s]] : null;
                _frames[frame].EnteredAt = now - (record == null ? 0 : NpcSaveValues.Seconds(record.elapsed));
                _frames[frame].SuspendedAt = now;
                if (record != null && record.finished && plan.Anchor[s] && plan.Exact[s] && plan.ActiveChild[s] < 0)
                {
                    _frames[frame].Finished = true; // it was finished and waiting to be followed: it is, still
                    _frames[frame].Status = record.status == (int)NpcStatus.Failure ? NpcStatus.Failure : NpcStatus.Success;
                    _frames[frame].Outcome = record.outcome >= 0 && record.outcome < NpcLimits.ActionOutcomes ? record.outcome : -1;
                    _frames[frame].Exit = record.exit >= 0 && record.exit < 64 ? record.exit : -1;
                }
                var parent = states[s].Parent;
                if (states[parent].Kind != NpcStateKind.Parallel && plan.Claim[s] == (parent == 0 ? -1 : plan.Claim[parent])) _frames[plan.FrameOf[parent]].Child = frame;
            }

            // 4. the states are entered: the ones that were there are told so (OnEnter with IsRestore, and Load), what the new build added is entered as if a transition came
            Realize(plan, 0, resolver, report);
            for (var k = 0; k < kept; k++)
            {
                var root = plan.FrameOf[plan.State[rootOf[k]]];
                Realize(plan, root, resolver, report);
                Suspend(root);
                _stack[_stackCount++] = new Interruption { Level = plan.FrameOf[plan.LevelOf[k]], Frame = root, Transition = plan.TransitionOf[k] };
            }

            // what finished at once when it was entered goes on as it does in a tick: an instance that sleeps is not ticked to do it
            SettleSubtree(0);
        }

        /// <summary>The state of a saved path that is still in the program (the end of the path itself, else its nearest ancestor that is), inside the group; -1 when none is.</summary>
        private int FindAnchor(Plan plan, int record, int group, int topState)
        {
            for (var cur = record; cur >= 0 && plan.Owner[cur] == group; cur = plan.Parent[cur])
            {
                var s = plan.State[cur];
                if (s > 0 && (group == -1 || IsWithin(s, topState))) return cur;
            }
            return -1;
        }

        private bool IsWithin(int state, int ancestor)
        {
            for (var s = state; s > 0; s = Program.States[s].Parent)
                if (s == ancestor) return true;
            return false;
        }

        /// <summary>
        /// Takes the states from the anchor up (to the brain, or to the root of the interrupt's group) as part of the new tree. False, and nothing taken, when a state of it is taken by another
        /// group or a level would have two active states.
        /// </summary>
        private bool Claim(Plan plan, int anchorRecord, int group, int top, bool exact)
        {
            var states = Program.States;
            var chain = new List<int>();
            for (var s = plan.State[anchorRecord]; s > 0; s = states[s].Parent)
            {
                chain.Add(s);
                if (group >= 0 && s == top) break;
            }
            foreach (var c in chain)
            {
                if (plan.Claim[c] != Free && plan.Claim[c] != group) return false;
                if (group >= 0 && c == top) continue; // what holds it is a level of another group
                var p = states[c].Parent;
                if (states[p].Kind != NpcStateKind.Parallel && plan.ActiveChild[p] >= 0 && plan.ActiveChild[p] != c) return false;
            }
            foreach (var c in chain)
            {
                plan.Claim[c] = group;
                if (!(group >= 0 && c == top)) plan.ActiveChild[states[c].Parent] = c;
            }
            // the saved states of the path give their time and the action's data to the states of the same keys
            for (var cur = anchorRecord; cur >= 0 && plan.Owner[cur] == group; cur = plan.Parent[cur])
            {
                var s = plan.State[cur];
                if (s > 0 && plan.Claim[s] == group && plan.RecordOf[s] < 0) plan.RecordOf[s] = cur;
            }
            var anchorState = plan.State[anchorRecord];
            plan.Anchor[anchorState] = true;
            plan.Exact[anchorState] = exact;
            return true;
        }

        private void Unclaim(Plan plan, int fromGroup)
        {
            for (var s = 0; s < plan.Claim.Length; s++)
                if (plan.Claim[s] >= fromGroup) plan.Claim[s] = Free;
        }

        /// <summary>Takes the states of one interrupt; null when it was taken, else why it could not be (the interrupt and all after it are dropped).</summary>
        private string TryClaimInterrupt(Plan plan, NpcInstanceSave save, int k, NpcRestoreReport report)
        {
            var states = Program.States;
            if (k >= NpcLimits.InterruptStack) return "more interrupts than a brain keeps";
            var root = plan.RootOf[k];
            if (root < 0) return "the save does not say which state it put aside";
            var rootState = plan.State[root];
            if (rootState <= 0) return "the state it put aside (“" + plan.Records[root]?.path + "”) is not in the build any more";
            var levelRecord = plan.Parent[root];
            var level = levelRecord < 0 ? 0 : plan.State[levelRecord];
            if (level < 0) return "the level it was put aside at (“" + plan.Records[levelRecord]?.path + "”) is not in the build any more";
            if (states[rootState].Parent != level) return "the state it put aside (“" + plan.Records[root].path + "”) is in another level now";
            var kind = states[level].Kind;
            if (level != 0 && kind != NpcStateKind.Composite && kind != NpcStateKind.SubBrain) return "its level is no longer a graph of states";
            var transition = Program.FindTransitionByKey(save.stack[k].transition);
            if (transition < 0 || !Program.Transitions[transition].Has(NpcTransitionFlags.Interrupt) || Program.Transitions[transition].Level != level)
            {
                Note(report, NpcRestoreReason.TransitionRemoved, save.stack[k].transition.ToString(CultureInfo.InvariantCulture), "The transition that interrupted the NPC is gone.");
                return "the transition that interrupted it is not in the build any more";
            }
            plan.LevelOf[k] = level;
            plan.TransitionOf[k] = transition;
            var claimed = false;
            for (var r = 0; r < plan.Owner.Length; r++)
            {
                if (plan.Owner[r] != k || plan.HasChild[r]) continue;
                var anchor = FindAnchor(plan, r, k, rootState);
                if (anchor < 0 || !Claim(plan, anchor, k, rootState, anchor == r))
                {
                    Unclaim(plan, k);
                    return "its states and the active ones lie in the same place of the new brain";
                }
                claimed = true;
            }
            if (claimed) return null;
            Unclaim(plan, k);
            return "nothing of what it put aside is in the build any more";
        }

        /// <summary>Makes a claimed frame work again: its action is entered and given its data, a level without an active state begins at its start, a parallel gets the branches it lacks.</summary>
        private void Realize(Plan plan, int frame, INpcEntityResolver resolver, NpcRestoreReport report)
        {
            var stateIndex = _frames[frame].State;
            var state = Program.States[stateIndex];
            if (_frames[frame].Finished) return;
            switch (state.Kind)
            {
                case NpcStateKind.Action:
                    if (state.ActionIndex >= 0) RestoreAction(plan, frame, state, resolver, report);
                    break;
                case NpcStateKind.Exit:
                    _frames[frame].Finished = true;
                    _frames[frame].Status = state.ExitStatus;
                    _frames[frame].Outcome = -1;
                    _frames[frame].Exit = state.ExitIndex;
                    break;
                case NpcStateKind.Parallel:
                    var previous = -1;
                    _frames[frame].Child = -1;
                    for (var c = state.FirstChild; c < state.FirstChild + state.ChildCount; c++)
                    {
                        var claimed = plan.FrameOf[c] >= 0 && plan.Claim[c] == (stateIndex == 0 ? -1 : plan.Claim[stateIndex]);
                        var branch = claimed ? plan.FrameOf[c] : NewFrame(c, frame);
                        _frames[branch].Next = -1;
                        if (previous < 0) _frames[frame].Child = branch;
                        else _frames[previous].Next = branch;
                        previous = branch;
                        if (claimed) Realize(plan, branch, resolver, report);
                        else Enter(branch);
                    }
                    break;
                default:
                    var child = _frames[frame].Child;
                    if (child >= 0)
                    {
                        Realize(plan, child, resolver, report);
                        break;
                    }
                    var start = state.ResumeSlot >= 0 && _resume[state.ResumeSlot] >= 0 ? _resume[state.ResumeSlot] : state.StartChild;
                    child = NewFrame(start, frame);
                    _frames[frame].Child = child;
                    Enter(child);
                    break;
            }
        }

        private void RestoreAction(Plan plan, int frame, BrainState state, INpcEntityResolver resolver, NpcRestoreReport report)
        {
            var type = Program.Actions[state.ActionIndex];
            var record = plan.RecordOf[state.Index] >= 0 ? plan.Records[plan.RecordOf[state.Index]] : null;
            if (record == null || !plan.Exact[state.Index])
            {
                StartAction(frame, state); // the state it was in is gone, and this is where it begins
                return;
            }
            if (!Guid.TryParse(record.action, out var saved) || saved != type.Id)
            {
                Note(report, NpcRestoreReason.ActionChanged, state.Path, "The state “" + state.Path + "” does another action now (" + type.Name + "): what the old one saved was not given to it, and it starts again.");
                _frames[frame].EnteredAt = World.Now;
                StartAction(frame, state);
                return;
            }
            if (record.signature != type.Signature)
            {
                Note(report, NpcRestoreReason.ActionSignatureChanged, state.Path, "The action " + type.Name + " of the state “" + state.Path + "” has another shape now: what it saved was not given to it, and it starts again.");
                _frames[frame].EnteredAt = World.Now;
                StartAction(frame, state);
                return;
            }
            if (!NpcSaveValues.TryDecodeBlob(record.data, out var bytes))
            {
                Note(report, NpcRestoreReason.ActionDataDamaged, state.Path, "What the action " + type.Name + " of the state “" + state.Path + "” saved cannot be read: it was not given.");
                StartAction(frame, state, true);
                return;
            }
            var reader = new NpcStateReader(bytes, resolver);
            StartAction(frame, state, true, reader);
            if (reader.Damaged) Note(report, NpcRestoreReason.ActionDataDamaged, state.Path, "What the action " + type.Name + " of the state “" + state.Path + "” saved is damaged: what could be read was given.");
            if (reader.Unresolved > 0) Note(report, NpcRestoreReason.EntityUnresolved, state.Path, "An object of the action " + type.Name + " of the state “" + state.Path + "” cannot be found again.");
        }
    }
}
