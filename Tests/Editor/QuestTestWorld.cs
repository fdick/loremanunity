using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Loreman.Dialogues.Editor;
using Loreman.Quests;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Loreman.Dialogues.Tests
{
    /// <summary>The words of the quests from the tables of the fixture build, in a language that can be switched, so the tests need neither Addressables nor Localization.</summary>
    internal sealed class FakeQuestTexts : IQuestTextSource
    {
        private readonly Dictionary<string, Dictionary<long, string>> _languages = new Dictionary<string, Dictionary<long, string>>();
        public string Language = "en";
        public bool Disposed;

        public FakeQuestTexts(LoreBuildFile file)
        {
            foreach (var l in file.Manifest.languages)
            {
                var path = LoreBuildFile.QuestTextsPath(l.code);
                if (file.Has(path)) _languages[l.code] = StringTableReader.Read(file.Read(path)).ToDictionary(e => e.Id, e => e.Text);
            }
        }

        public event Action TextsChanged;

        public Task InitializeAsync(IReadOnlyList<QuestCatalog> catalogs, CancellationToken cancellationToken) => Task.CompletedTask;

        public string GetText(Guid projectId, TextKey key)
        {
            if (_languages.TryGetValue(Language, out var current) && current.TryGetValue(key.Id, out var text)) return text;
            return _languages.TryGetValue("en", out var fallback) && fallback.TryGetValue(key.Id, out var t) ? t : string.Empty;
        }

        public void Switch(string language)
        {
            Language = language;
            TextsChanged?.Invoke();
        }

        public void Dispose() => Disposed = true;
    }

    /// <summary>A quest system made of the fixture build, without Addressables.</summary>
    internal sealed class QuestTestWorld : IDisposable
    {
        public readonly FakeLoader Loader = new FakeLoader();
        public FakeQuestTexts Texts;
        public QuestCatalog Catalog;
        public string Address;
        public QuestSystem Quests;

        public static QuestTestWorld Create(IReadOnlyList<FixtureChain> chains = null, bool initialize = true)
        {
            var world = new QuestTestWorld();
            using (var file = LoreBuildFile.Open(new System.IO.MemoryStream(QuestFixture.Build(chains))))
            {
                var m = file.Manifest;
                world.Catalog = ScriptableObject.CreateInstance<QuestCatalog>();
                world.Catalog.Populate(m.projectId, m.projectName, m.quests.hash, m.baseLanguage, file.Read(m.quests.catalog));
                world.Texts = new FakeQuestTexts(file);
                world.Address = LoremanNames.QuestCatalogAddress(Guid.Parse(m.projectId));
            }
            world.Loader.Assets[world.Address] = world.Catalog;
            world.Quests = new QuestSystem(new QuestDatabase(world.Loader, world.Texts));
            if (initialize) Assert(world.Quests.InitializeAsync());
            return world;
        }

        private static void Assert(Task task) => NUnit.Framework.Assert.IsTrue(task.Wait(TimeSpan.FromSeconds(5)), "the task did not finish");

        public void Dispose()
        {
            Quests.Dispose();
            Object.DestroyImmediate(Catalog);
        }
    }
}
