using System;
using System.Collections.Generic;
using System.Text;

namespace Loreman.Npc
{
    /// <summary>Why something of a save was not given back as it was (the table of docs/NPC.ru.md §6.5).</summary>
    public enum NpcRestoreReason
    {
        /// <summary>The save is not one (nothing, or text that is no save): nothing was loaded.</summary>
        InvalidSave = 0,

        /// <summary>The save is of a version this package does not know: nothing was loaded.</summary>
        UnknownVersion,

        /// <summary>There is no world of NPCs to load into (<c>NpcWorlds</c> has no default world yet): nothing was loaded.</summary>
        NoWorld,

        /// <summary>More records than a save may hold (<see cref="NpcSaveLimits"/>): the rest were ignored.</summary>
        TooMany,

        /// <summary>Two records of one instance: the first was used.</summary>
        DuplicateRecord,

        /// <summary>No NPC with that id is in the world (yet): the record is kept, and written again by the next <see cref="NpcWorld.Save"/>. It is given to the NPC when it is spawned.</summary>
        Orphaned,

        /// <summary>No such NPC in the build any more: the record is kept all the same, so that an older build can have it back.</summary>
        NpcRemoved,

        /// <summary>The instance id is another NPC's now: the record is kept and not used.</summary>
        NpcMismatch,

        /// <summary>The brain has a variable the save did not know: it keeps the value it starts with.</summary>
        VariableAdded,

        /// <summary>The save has a variable the brain no longer has: it was dropped.</summary>
        VariableRemoved,

        /// <summary>The variable has another type now: converted when both are numbers (<c>Int</c>, <c>Float</c>, <c>Duration</c>), else it keeps the value it starts with.</summary>
        VariableTypeChanged,

        /// <summary>A value that is no value (a number that does not parse, an id that is no id, a number out of range): it was dropped.</summary>
        InvalidValue,

        /// <summary>The state the NPC was in is not in the build (or is switched off for this NPC): it goes on from the nearest state of the path that is, from its start.</summary>
        StateRemoved,

        /// <summary>Nothing of the path is in the build any more: the brain starts from its start.</summary>
        NoActiveState,

        /// <summary>The state has another action now: its data was not given to it.</summary>
        ActionChanged,

        /// <summary>The action has another shape now (its signature changed): its data was not given to it and it starts again.</summary>
        ActionSignatureChanged,

        /// <summary>What the action wrote cannot be read (damaged, too big): it was not given.</summary>
        ActionDataDamaged,

        /// <summary>The transition is gone (or has no limit or cooldown now): its counter or cooldown was dropped.</summary>
        TransitionRemoved,

        /// <summary>An interrupt that waits for its “Resume” and everything pushed after it could not be put back, and was dropped.</summary>
        InterruptDropped,

        /// <summary>An event that waited in the queue is not one this brain hears any more, or is damaged: it was dropped.</summary>
        EventDropped,

        /// <summary>An object of the game could not be found again (no <see cref="INpcEntityResolver"/>, or it does not know the id): the value is empty.</summary>
        EntityUnresolved,

        /// <summary>The restore of the path failed: the brain starts from its start.</summary>
        RestoreFailed,
    }

    /// <summary>One thing that was not given back as it was.</summary>
    public sealed class NpcRestoreEntry
    {
        internal NpcRestoreEntry(string instanceId, string npcId, NpcRestoreReason reason, string subject, string message)
        {
            InstanceId = instanceId ?? string.Empty;
            NpcId = npcId ?? string.Empty;
            Reason = reason;
            Subject = subject ?? string.Empty;
            Message = message ?? string.Empty;
        }

        /// <summary>The instance it is about; empty for the world (shared memory) or the save as a whole.</summary>
        public string InstanceId { get; }

        public string NpcId { get; }

        public NpcRestoreReason Reason { get; }

        /// <summary>The variable, state, transition or event.</summary>
        public string Subject { get; }

        /// <summary>For people.</summary>
        public string Message { get; }

        public override string ToString() => (InstanceId.Length == 0 ? string.Empty : InstanceId + ": ") + Message;
    }

    /// <summary>
    /// What <see cref="NpcWorld.Load"/> did not give back as it was, and why. A save that loads exactly has no entries; a record that waits for its NPC (<see cref="NpcRestoreReason.Orphaned"/>,
    /// <see cref="NpcRestoreReason.NpcRemoved"/>) is told, and kept: <see cref="Pending"/> lists them, and the next <see cref="NpcWorld.Save"/> writes them again.
    /// </summary>
    public sealed class NpcRestoreReport
    {
        /// <summary>The entries a report keeps; a damaged save cannot make it grow without end. <see cref="Skipped"/> counts the rest.</summary>
        public const int MaxEntries = 1000;

        private readonly List<NpcRestoreEntry> _entries = new List<NpcRestoreEntry>();
        private readonly List<NpcInstanceSave> _pending = new List<NpcInstanceSave>();

        /// <summary>False when the save was refused as a whole (see <see cref="NpcRestoreReason.InvalidSave"/>, <see cref="NpcRestoreReason.UnknownVersion"/>): nothing was loaded.</summary>
        public bool IsValid { get; internal set; } = true;

        /// <summary>How many instances got their saved state.</summary>
        public int Restored { get; internal set; }

        /// <summary>How many records were kept for NPCs that are not in the world.</summary>
        public int PendingCount => _pending.Count;

        /// <summary>The records that wait for their NPC. They are the world's too: the next save writes them again.</summary>
        public IReadOnlyList<NpcInstanceSave> Pending => _pending;

        public IReadOnlyList<NpcRestoreEntry> Entries => _entries;

        /// <summary>Entries not kept because the report was full.</summary>
        public int Skipped { get; private set; }

        /// <summary>Something was reset, dropped or converted (a record that only waits for its NPC is not).</summary>
        public bool HasResets
        {
            get
            {
                foreach (var entry in _entries)
                    if (entry.Reason != NpcRestoreReason.Orphaned && entry.Reason != NpcRestoreReason.NpcRemoved) return true;
                return Skipped > 0;
            }
        }

        public bool Has(NpcRestoreReason reason) => Count(reason) > 0;

        public int Count(NpcRestoreReason reason)
        {
            var count = 0;
            foreach (var entry in _entries)
                if (entry.Reason == reason) count++;
            return count;
        }

        internal void Add(string instanceId, string npcId, NpcRestoreReason reason, string subject, string message)
        {
            if (_entries.Count >= MaxEntries)
            {
                Skipped++;
                return;
            }
            _entries.Add(new NpcRestoreEntry(instanceId, npcId, reason, subject, message));
        }

        internal void AddPending(NpcInstanceSave record) => _pending.Add(record);

        internal void Merge(NpcRestoreReport other)
        {
            foreach (var entry in other._entries)
            {
                if (_entries.Count >= MaxEntries) Skipped++;
                else _entries.Add(entry);
            }
            Skipped += other.Skipped;
        }

        internal void Fail(NpcRestoreReason reason, string message)
        {
            IsValid = false;
            Add(string.Empty, string.Empty, reason, string.Empty, message);
        }

        /// <summary>The report of a save that was refused as a whole: nothing was loaded (the text was no save).</summary>
        public static NpcRestoreReport Refused(NpcRestoreReason reason, string message)
        {
            var report = new NpcRestoreReport();
            report.Fail(reason, message);
            return report;
        }

        /// <summary>A few lines for a log: how many things of each kind were reset, and the first of them in words.</summary>
        public string Summary(int examples = 3)
        {
            var text = new StringBuilder();
            if (!IsValid)
            {
                text.Append("the save was not loaded");
                if (_entries.Count > 0) text.Append(": ").Append(_entries[0].Message);
                return text.ToString();
            }
            text.Append(Restored).Append(" restored");
            if (_pending.Count > 0) text.Append(", ").Append(_pending.Count).Append(" kept for NPCs that are not in the world");
            var counts = new Dictionary<NpcRestoreReason, int>();
            foreach (var entry in _entries)
            {
                counts.TryGetValue(entry.Reason, out var n);
                counts[entry.Reason] = n + 1;
            }
            foreach (var pair in counts)
            {
                if (pair.Key == NpcRestoreReason.Orphaned || pair.Key == NpcRestoreReason.NpcRemoved) continue;
                text.Append(", ").Append(pair.Value).Append(' ').Append(pair.Key);
            }
            if (Skipped > 0) text.Append(", ").Append(Skipped).Append(" more not listed");
            var shown = 0;
            foreach (var entry in _entries)
            {
                if (entry.Reason == NpcRestoreReason.Orphaned || entry.Reason == NpcRestoreReason.NpcRemoved) continue;
                if (shown++ >= examples) break;
                text.Append("\n  ").Append(entry.Message);
            }
            return text.ToString();
        }

        public override string ToString() => Summary();
    }
}
