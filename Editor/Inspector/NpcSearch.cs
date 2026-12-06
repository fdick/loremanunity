using System;
using System.Collections.Generic;
using System.Linq;

namespace Loreman.Dialogues.Editor
{
    /// <summary>An NPC as the pickers list it (names are in the language of the project: the editor does not know the player's).</summary>
    public sealed class NpcEntry
    {
        public NpcEntry(string id, string name, string group, string description, string info)
        {
            Id = id;
            Name = name ?? string.Empty;
            Group = group ?? string.Empty;
            Description = description ?? string.Empty;
            Info = info ?? string.Empty;
        }

        public string Id { get; }

        public string Name { get; }

        /// <summary>The Loreman project when there are several builds; else empty.</summary>
        public string Group { get; }

        public string Description { get; }

        /// <summary>A short remark: “template”.</summary>
        public string Info { get; }

        public bool HasGroup => Group.Length > 0;

        public string FullName => HasGroup ? Group + " / " + Name : Name;
    }

    /// <summary>What the NPC picker (the inspector field, the window) needs to find and order NPCs. Pure, so the search is tested without the editor.</summary>
    public static class NpcSearch
    {
        /// <summary>By project, then by name, ignoring case.</summary>
        public static List<NpcEntry> Sort(IEnumerable<NpcEntry> entries) =>
            entries.OrderBy(e => e.Group, StringComparer.OrdinalIgnoreCase).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();

        /// <summary>
        /// The entries that match what was typed: every word is a part of the name, the project or the description, in any order. Names that begin with a word come first, then names
        /// that contain it, then the rest. An empty query gives everything in the order given.
        /// </summary>
        public static List<NpcEntry> Filter(IReadOnlyList<NpcEntry> entries, string query)
        {
            var words = (query ?? string.Empty).Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0) return entries.ToList();
            return entries
                .Select((e, i) => (Entry: e, Index: i, Score: Score(e, words)))
                .Where(x => x.Score >= 0)
                .OrderBy(x => x.Score)
                .ThenBy(x => x.Index)
                .Select(x => x.Entry)
                .ToList();
        }

        private static int Score(NpcEntry e, string[] words)
        {
            var score = 0;
            foreach (var word in words)
            {
                if (e.Name.StartsWith(word, StringComparison.OrdinalIgnoreCase)) continue;
                if (e.Name.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0) score += 1;
                else if (e.Group.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0 || e.Description.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0) score += 3;
                else return -1;
            }
            return score;
        }

        /// <summary>What a field shows for an id: the name, or a reminder that the project no longer has it.</summary>
        public static string Label(IReadOnlyList<NpcEntry> entries, string id)
        {
            if (string.IsNullOrEmpty(id)) return "(none)";
            foreach (var e in entries)
                if (string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase)) return e.FullName;
            return "(missing) " + id;
        }
    }
}
