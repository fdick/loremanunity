using System;
using System.Collections.Generic;
using System.Linq;
using Loreman.Npc;
using UnityEditor;
using UnityEditor.Localization;

namespace Loreman.Dialogues.Editor
{
    /// <summary>Finds the NPCs the importer made, with their names (in the language of the project), for the picker and the window.</summary>
    public static class NpcLocator
    {
        private static List<NpcEntry> _npcs;
        private static double _cachedAt;

        /// <summary>Forgets the list: something was imported. (A field of an inspector asks for it on every repaint, so it is kept for a moment.)</summary>
        public static void Invalidate() => _npcs = null;

        /// <summary>The catalogs of the project (one for each Loreman project that has NPCs), in the order of their project ids.</summary>
        public static List<(string Path, NpcCatalog Catalog)> FindCatalogs() =>
            AssetDatabase.FindAssets("t:NpcCatalog")
                .Select(AssetDatabase.GUIDToAssetPath)
                .Select(path => (Path: path, Catalog: AssetDatabase.LoadAssetAtPath<NpcCatalog>(path)))
                .Where(c => c.Catalog != null && c.Catalog.ProjectGuid != Guid.Empty)
                .OrderBy(c => c.Catalog.ProjectGuid.ToString("D"), StringComparer.Ordinal).ThenBy(c => c.Path, StringComparer.Ordinal)
                .ToList();

        /// <summary>The NPCs of the project, sorted. The list is the same object for a second, then it is made again.</summary>
        public static List<NpcEntry> FindAll()
        {
            if (_npcs != null && EditorApplication.timeSinceStartup - _cachedAt < 1.0) return _npcs;
            var entries = new List<NpcEntry>();
            var catalogs = FindCatalogs();
            var map = LoremanSettings.Find()?.LocaleMap();
            foreach (var (_, catalog) in catalogs)
            {
                try
                {
                    Add(catalog, catalogs.Count > 1, map, entries);
                }
                catch (DialogueFormatException)
                {
                    // a damaged catalog lists nothing; the next sync makes it again
                }
            }
            _npcs = NpcSearch.Sort(entries);
            _cachedAt = EditorApplication.timeSinceStartup;
            return _npcs;
        }

        /// <summary>The words of a catalog in the language of its project (an empty string where the table has none).</summary>
        internal static Func<TextKey, string> BaseTexts(NpcCatalog catalog, IReadOnlyDictionary<string, string> map)
        {
            var collection = LocalizationEditorSettings.GetStringTableCollection(LoremanNames.NpcTable(catalog.ProjectGuid));
            var code = LocaleCodes.ToUnity(catalog.BaseLanguage, map);
            var table = collection?.StringTables.FirstOrDefault(t => string.Equals(t.LocaleIdentifier.Code, code, StringComparison.OrdinalIgnoreCase))
                        ?? collection?.StringTables.FirstOrDefault();
            return key => key.IsNone || table == null ? string.Empty : table.GetEntry(key.Id)?.Value ?? string.Empty;
        }

        private static void Add(NpcCatalog catalog, bool severalProjects, IReadOnlyDictionary<string, string> map, List<NpcEntry> entries)
        {
            var text = BaseTexts(catalog, map);
            var project = !severalProjects ? string.Empty : string.IsNullOrWhiteSpace(catalog.ProjectName) ? "Project" : catalog.ProjectName;
            foreach (var npc in catalog.Data.Npcs)
            {
                var name = text(npc.Name);
                entries.Add(new NpcEntry(npc.Id.ToString("D"), name.Length > 0 ? name : "(unnamed)", project, text(npc.Description), npc.IsTemplate ? "template" : string.Empty));
            }
        }
    }

    /// <summary>Anything imported may be an NPC catalog or a table of its words: the list is read again.</summary>
    internal sealed class NpcLocatorInvalidator : AssetPostprocessor
    {
        private static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom) => NpcLocator.Invalidate();
    }
}
