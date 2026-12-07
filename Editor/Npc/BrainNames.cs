using System;
using System.Collections.Generic;
using System.Linq;
using Loreman.Items;
using Loreman.Npc;
using Loreman.Quests;
using UnityEditor;
using UnityEditor.Localization;

namespace Loreman.Dialogues.Editor
{
    /// <summary>
    /// The names the Brain Monitor shows instead of ids, from the catalogs the importer made, in the language of their project (as the pickers and the Quest Monitor have them). Each kind is read
    /// once, when it is first asked for, and kept until something is imported: the monitor asks several times a second. An id no catalog has, and one that two catalogs name differently, is not
    /// known.
    /// </summary>
    internal static class BrainNames
    {
        // what the other locators write for a thing that has no words
        private const string Unnamed = "(unnamed)";

        // a null name: two catalogs disagree
        private static readonly Dictionary<NpcValueType, Dictionary<NpcValue, string>> Cache = new Dictionary<NpcValueType, Dictionary<NpcValue, string>>();

        /// <summary>Where the names of one kind come from. A test gives its own.</summary>
        internal static Func<NpcValueType, IEnumerable<(NpcValue Value, string Name)>> Source = FromProject;

        /// <summary>Goes up when the names are forgotten: what was written with them is to be written again.</summary>
        public static int Version { get; private set; }

        /// <summary>The resolver for <see cref="NpcInspector"/>.</summary>
        public static string Find(NpcValue value)
        {
            if (!Cache.TryGetValue(value.Type, out var names)) Cache[value.Type] = names = Read(value.Type);
            return names.TryGetValue(value, out var name) ? name : null;
        }

        public static void Invalidate()
        {
            Cache.Clear();
            Version++;
        }

        private static Dictionary<NpcValue, string> Read(NpcValueType type)
        {
            var names = new Dictionary<NpcValue, string>();
            foreach (var (value, name) in Source(type))
            {
                if (string.IsNullOrWhiteSpace(name) || name == Unnamed) continue;
                if (!names.TryGetValue(value, out var known)) names[value] = name;
                else if (known != name) names[value] = null;
            }
            return names;
        }

        private static IEnumerable<(NpcValue, string)> FromProject(NpcValueType type)
        {
            var found = new List<(NpcValue, string)>();
            var map = LoremanSettings.Find()?.LocaleMap();
            switch (type)
            {
                case NpcValueType.Quest:
                case NpcValueType.QuestChain:
                    foreach (var catalog in Assets<QuestCatalog>().Where(c => c.ProjectGuid != Guid.Empty))
                        Readable(() =>
                        {
                            var text = QuestLocator.BaseTexts(catalog, map);
                            foreach (var chain in catalog.Data.Chains)
                            {
                                if (type == NpcValueType.QuestChain) found.Add((NpcValue.QuestChain(chain.Id), text(chain.Name)));
                                else
                                    foreach (var quest in chain.Quests) found.Add((NpcValue.Quest(quest.Id), text(quest.Name)));
                            }
                        });
                    break;
                case NpcValueType.Item:
                    foreach (var item in ItemLocator.FindAll())
                        if (Guid.TryParse(item.Id, out var itemId)) found.Add((NpcValue.Item(itemId), item.Name));
                    break;
                case NpcValueType.Npc:
                    foreach (var npc in NpcLocator.FindAll())
                        if (Guid.TryParse(npc.Id, out var npcId)) found.Add((NpcValue.Npc(npcId), npc.Name));
                    break;
                case NpcValueType.Dialogue:
                    foreach (var catalog in CatalogLocator.FindAll())
                        foreach (var dialogue in catalog.Dialogues) found.Add((NpcValue.Dialogue(dialogue.Guid), dialogue.name));
                    break;
                case NpcValueType.Speaker:
                    foreach (var catalog in CatalogLocator.FindAll())
                    {
                        var text = Texts(LoremanNames.SpeakersTable(catalog.ProjectGuid), catalog.BaseLanguage, map);
                        for (var i = 0; i < catalog.SpeakerCount; i++)
                            if (catalog.TryGetSpeaker(i, out var speaker)) found.Add((NpcValue.Speaker(speaker.Id), text(speaker.Name)));
                    }
                    break;
                case NpcValueType.Marker:
                    foreach (var (_, catalog) in NpcLocator.FindCatalogs())
                        Readable(() =>
                        {
                            foreach (var marker in catalog.Data.Markers) found.Add((NpcValue.Marker(marker.Id), marker.Name));
                        });
                    break;
                case NpcValueType.Line:
                    foreach (var (_, catalog) in NpcLocator.FindCatalogs())
                    {
                        var table = Table(LoremanNames.NpcTable(catalog.ProjectGuid), catalog.BaseLanguage, map);
                        if (table == null) continue;
                        foreach (var entry in table.Values)
                            if (entry != null) found.Add((NpcValue.Line(new TextKey(entry.KeyId)), entry.Value));
                    }
                    break;
            }
            return found;
        }

        private static IEnumerable<T> Assets<T>() where T : UnityEngine.Object =>
            AssetDatabase.FindAssets("t:" + typeof(T).Name).Select(guid => AssetDatabase.LoadAssetAtPath<T>(AssetDatabase.GUIDToAssetPath(guid))).Where(a => a != null);

        // a damaged catalog names nothing; the next sync makes it again
        private static void Readable(Action read)
        {
            try
            {
                read();
            }
            catch (DialogueFormatException)
            {
            }
        }

        private static UnityEngine.Localization.Tables.StringTable Table(string name, string language, IReadOnlyDictionary<string, string> map)
        {
            var collection = LocalizationEditorSettings.GetStringTableCollection(name);
            var code = LocaleCodes.ToUnity(language, map);
            return collection?.StringTables.FirstOrDefault(t => string.Equals(t.LocaleIdentifier.Code, code, StringComparison.OrdinalIgnoreCase))
                   ?? collection?.StringTables.FirstOrDefault();
        }

        private static Func<TextKey, string> Texts(string name, string language, IReadOnlyDictionary<string, string> map)
        {
            var table = Table(name, language, map);
            return key => key.IsNone || table == null ? string.Empty : table.GetEntry(key.Id)?.Value ?? string.Empty;
        }

        private sealed class Watch : AssetPostprocessor
        {
            private static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom) => Invalidate();
        }
    }
}
