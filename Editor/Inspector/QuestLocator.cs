using System;
using System.Collections.Generic;
using System.Linq;
using Loreman.Quests;
using UnityEditor;
using UnityEditor.Localization;
using UnityEngine.Localization.Tables;

namespace Loreman.Dialogues.Editor
{
    /// <summary>Finds the quest chains and quests the importer made, with their names (in the language of the project), for the pickers and the window.</summary>
    public static class QuestLocator
    {
        private static List<QuestEntry> _chains;
        private static List<QuestEntry> _quests;
        private static double _cachedAt;

        /// <summary>Forgets the lists: something was imported. (A field of an inspector asks for them on every repaint, so they are kept for a moment.)</summary>
        public static void Invalidate() => _chains = null;

        /// <summary>The quest chains of the project, sorted. The list is the same object for a second, then it is made again.</summary>
        public static List<QuestEntry> FindChains()
        {
            Refresh();
            return _chains;
        }

        /// <summary>The quests of every chain, by chain, in the order they are played.</summary>
        public static List<QuestEntry> FindQuests()
        {
            Refresh();
            return _quests;
        }

        private static void Refresh()
        {
            if (_chains != null && EditorApplication.timeSinceStartup - _cachedAt < 1.0) return;
            var chains = new List<QuestEntry>();
            var quests = new List<QuestEntry>();
            var catalogs = AssetDatabase.FindAssets("t:QuestCatalog")
                .Select(guid => AssetDatabase.LoadAssetAtPath<QuestCatalog>(AssetDatabase.GUIDToAssetPath(guid)))
                .Where(c => c != null && c.ProjectGuid != Guid.Empty)
                .ToList();
            var map = LoremanSettings.Find()?.LocaleMap();
            foreach (var catalog in catalogs)
            {
                try
                {
                    Add(catalog, catalogs.Count > 1, map, chains, quests);
                }
                catch (DialogueFormatException)
                {
                    // a damaged catalog lists nothing; the next sync makes it again
                }
            }
            _chains = QuestSearch.Sort(chains.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase));
            _quests = QuestSearch.Sort(quests);
            _cachedAt = EditorApplication.timeSinceStartup;
        }

        /// <summary>The words of a catalog in the language of its project (an empty string where the table has none).</summary>
        internal static Func<TextKey, string> BaseTexts(QuestCatalog catalog, IReadOnlyDictionary<string, string> map)
        {
            var collection = LocalizationEditorSettings.GetStringTableCollection(LoremanNames.QuestsTable(catalog.ProjectGuid));
            var code = LocaleCodes.ToUnity(catalog.BaseLanguage, map);
            var table = collection?.StringTables.FirstOrDefault(t => string.Equals(t.LocaleIdentifier.Code, code, StringComparison.OrdinalIgnoreCase))
                        ?? collection?.StringTables.FirstOrDefault();
            return key => key.IsNone || table == null ? string.Empty : table.GetEntry(key.Id)?.Value ?? string.Empty;
        }

        private static void Add(QuestCatalog catalog, bool severalProjects, IReadOnlyDictionary<string, string> map, List<QuestEntry> chains, List<QuestEntry> quests)
        {
            var data = catalog.Data;
            var Text = BaseTexts(catalog, map);
            string Named(TextKey key) => Text(key) is var text && text.Length > 0 ? text : "(unnamed)";

            var project = !severalProjects ? string.Empty : string.IsNullOrWhiteSpace(catalog.ProjectName) ? "Project" : catalog.ProjectName;
            foreach (var chain in data.Chains)
            {
                var chainName = Named(chain.Name);
                chains.Add(new QuestEntry(chain.Id.ToString("D"), chainName, project, Text(chain.Description), chain.Quests.Count + " quest(s)"));
                var group = project.Length > 0 ? project + " / " + chainName : chainName;
                foreach (var quest in chain.Quests)
                    quests.Add(new QuestEntry(quest.Id.ToString("D"), Named(quest.Name), group, Text(quest.Description), quest.Optional ? "optional" : string.Empty));
            }
        }
    }

    /// <summary>Anything imported may be a quest catalog or a table of its words: the lists are read again.</summary>
    internal sealed class QuestLocatorInvalidator : AssetPostprocessor
    {
        /// <summary>Assets were imported, moved or deleted.</summary>
        internal static event Action Imported;

        private static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            QuestLocator.Invalidate();
            Imported?.Invoke();
        }
    }
}
