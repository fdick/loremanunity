using System;
using System.Collections.Generic;
using System.Linq;
using Loreman.Quests;
using UnityEditor;

namespace Loreman.Dialogues.Editor
{
    /// <summary>A quest of an imported catalog, with its words in the language of the project.</summary>
    internal sealed class QuestCatalogQuest
    {
        public Guid Id { get; set; }

        public string Name { get; set; }

        public string Description { get; set; }

        public bool IsOptional { get; set; }

        public bool IsManual { get; set; }
    }

    /// <summary>A chain of an imported catalog. A chain that several catalogs have is listed once, with all of them.</summary>
    internal sealed class QuestCatalogChain
    {
        public Guid Id { get; set; }

        public string Name { get; set; }

        public string Description { get; set; }

        /// <summary>The name of the Loreman project when there are several catalogs, else an empty string.</summary>
        public string Project { get; set; }

        /// <summary>The assets that have this chain. More than one: the game takes only one of them.</summary>
        public List<string> Catalogs { get; } = new List<string>();

        public List<QuestCatalogQuest> Quests { get; } = new List<QuestCatalogQuest>();
    }

    /// <summary>
    /// The chains and quests of every quest catalog of the Unity project, by id, for looking up what a scene refers to. It is made from the imported assets,
    /// without starting the game.
    /// </summary>
    internal sealed class QuestCatalogIndex
    {
        private readonly List<QuestCatalogChain> _chains = new List<QuestCatalogChain>();
        private readonly Dictionary<Guid, QuestCatalogChain> _byChain = new Dictionary<Guid, QuestCatalogChain>();
        private readonly Dictionary<Guid, QuestCatalogChain> _chainOfQuest = new Dictionary<Guid, QuestCatalogChain>();
        private readonly Dictionary<Guid, List<string>> _catalogsOfQuest = new Dictionary<Guid, List<string>>();
        private readonly List<string> _unreadable = new List<string>();

        /// <summary>In the order the game has them: by project, a quest after every quest that leads to it.</summary>
        public IReadOnlyList<QuestCatalogChain> Chains => _chains;

        /// <summary>How many catalogs could be read.</summary>
        public int CatalogCount { get; private set; }

        /// <summary>The assets that are damaged.</summary>
        public IReadOnlyList<string> Unreadable => _unreadable;

        public bool TryGetChain(Guid id, out QuestCatalogChain chain) => _byChain.TryGetValue(id, out chain);

        /// <summary>The chain a quest belongs to (the first one, when catalogs disagree).</summary>
        public bool TryGetChainOfQuest(Guid questId, out QuestCatalogChain chain) => _chainOfQuest.TryGetValue(questId, out chain);

        /// <summary>The assets that have this quest.</summary>
        public IReadOnlyList<string> CatalogsOfQuest(Guid questId) => _catalogsOfQuest.TryGetValue(questId, out var list) ? list : (IReadOnlyList<string>)Array.Empty<string>();

        public static QuestCatalogIndex FromProject()
        {
            var map = LoremanSettings.Find()?.LocaleMap();
            var catalogs = AssetDatabase.FindAssets("t:QuestCatalog")
                .Select(AssetDatabase.GUIDToAssetPath)
                .Select(path => (path, AssetDatabase.LoadAssetAtPath<QuestCatalog>(path)));
            return Build(catalogs, catalog => QuestLocator.BaseTexts(catalog, map));
        }

        public static QuestCatalogIndex Build(IEnumerable<(string Path, QuestCatalog Catalog)> catalogs, Func<QuestCatalog, Func<TextKey, string>> texts)
        {
            var index = new QuestCatalogIndex();
            var readable = new List<(string Path, QuestCatalog Catalog, QuestsData Data)>();
            // the order of the addresses of the catalogs, which is the order the game loads them in
            foreach (var (path, catalog) in catalogs.Where(c => c.Catalog != null && c.Catalog.ProjectGuid != Guid.Empty)
                         .OrderBy(c => c.Catalog.ProjectGuid.ToString("D"), StringComparer.Ordinal).ThenBy(c => c.Path, StringComparer.Ordinal))
            {
                try
                {
                    readable.Add((path, catalog, catalog.Data));
                }
                catch (DialogueFormatException)
                {
                    index._unreadable.Add(path);
                }
            }
            index.CatalogCount = readable.Count;
            var names = readable.Select(c => string.IsNullOrWhiteSpace(c.Catalog.ProjectName) ? "Project" : c.Catalog.ProjectName).ToList();
            for (var i = 0; i < readable.Count; i++)
            {
                var project = readable.Count <= 1 ? string.Empty : names.Count(n => n == names[i]) > 1 ? names[i] + " - " + readable[i].Path : names[i];
                index.Add(readable[i].Path, readable[i].Data, project, texts(readable[i].Catalog));
            }
            return index;
        }

        private void Add(string path, QuestsData data, string project, Func<TextKey, string> text)
        {
            string Text(TextKey key) => key.IsNone ? string.Empty : text(key) ?? string.Empty;
            string Named(TextKey key) => Text(key) is var found && found.Length > 0 ? found : "(unnamed)";

            foreach (var chainData in data.Chains)
            {
                if (!_byChain.TryGetValue(chainData.Id, out var chain))
                {
                    chain = new QuestCatalogChain { Id = chainData.Id, Name = Named(chainData.Name), Description = Text(chainData.Description), Project = project };
                    _byChain[chain.Id] = chain;
                    _chains.Add(chain);
                }
                if (!chain.Catalogs.Contains(path)) chain.Catalogs.Add(path);
                foreach (var quest in chainData.Quests)
                {
                    if (!_catalogsOfQuest.TryGetValue(quest.Id, out var having)) _catalogsOfQuest[quest.Id] = having = new List<string>();
                    if (!having.Contains(path)) having.Add(path);
                    if (!_chainOfQuest.ContainsKey(quest.Id)) _chainOfQuest[quest.Id] = chain;
                    if (chain.Quests.Any(q => q.Id == quest.Id)) continue; // a copy of the chain: its quests are listed once
                    chain.Quests.Add(new QuestCatalogQuest
                    {
                        Id = quest.Id,
                        Name = Named(quest.Name),
                        Description = Text(quest.Description),
                        IsOptional = quest.Optional,
                        IsManual = quest.Start == QuestStartMode.Manual,
                    });
                }
            }
        }
    }
}
