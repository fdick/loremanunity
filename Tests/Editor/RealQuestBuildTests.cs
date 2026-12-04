using System;
using System.Collections.Generic;
using System.Linq;
using Loreman.Dialogues.Editor;
using Loreman.Items;
using Loreman.Quests;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.Localization;
using UnityEngine;
using UnityEngine.Localization.Tables;
using Object = UnityEngine.Object;

namespace Loreman.Dialogues.Tests
{
    /// <summary>
    /// The quest chain Loreman's own tests put into their builds (Documentation~/BUILD_FORMAT.md, “Compatibility test”); the ids never change. Reaching the gate opens the
    /// letter and the password (parallel) and an optional bread for the guard; passing the gate needs both; when passing fails there is a way through the sewers,
    /// which waits for the game to start it.
    /// </summary>
    internal static class EnterTheCity
    {
        public static readonly Guid Chain = Id("c01");
        public static readonly Guid Reach = Id("a01");
        public static readonly Guid Letter = Id("a02");
        public static readonly Guid Password = Id("a03");
        public static readonly Guid Pass = Id("a04");
        public static readonly Guid Sewers = Id("a05");
        public static readonly Guid Bread = Id("a06");

        /// <summary>The quests in the order of the build.</summary>
        public static readonly Guid[] Quests = { Reach, Letter, Password, Pass, Sewers, Bread };

        private static Guid Id(string end) => new Guid("01a1a892-d77e-7fc1-9e67-000000000" + end);

        /// <summary>The same chain written down for <see cref="QuestFixture"/>.</summary>
        public static FixtureChain AsFixture() => new FixtureChain
        {
            Id = Chain, Name = "Enter the city", Description = "Get past the city gate after dark.",
            Quests =
            {
                new FixtureQuest { Id = Reach, Name = "Reach the city gate", Description = "Follow the north road to the gate." },
                new FixtureQuest { Id = Letter, Name = "Find the mayor's letter", Description = "The courier dropped it by the well." },
                new FixtureQuest { Id = Password, Name = "Learn the night password", Note = "the baker knows it" },
                new FixtureQuest { Id = Pass, Name = "Pass through the gate", Description = "Show the letter, say the password.\nStay polite." },
                new FixtureQuest { Id = Sewers, Name = "Slip in through the sewers", Description = "The guard turned you away. There is another way.", Note = "failure branch", Manual = true },
                new FixtureQuest { Id = Bread, Name = "Bring the guard some bread", Description = "He has not eaten since noon.", Optional = true },
            },
            Links = { (0, 1, false), (0, 2, false), (0, 5, false), (1, 3, false), (2, 3, false), (3, 4, true) },
        };
    }

    /// <summary>The quests of the builds Loreman itself writes (Tests/Fixtures/sample.lorebuild and demo.lorebuild): read, played through, imported.</summary>
    public class RealQuestBuildTests
    {
        private const QuestState Locked = QuestState.Locked, Available = QuestState.Available, Active = QuestState.Active,
            Completed = QuestState.Completed, Failed = QuestState.Failed, Cancelled = QuestState.Cancelled;

        private const string Folder = "Assets/LoremanRealQuestTests";
        private LoremanSettings _settings;

        [TearDown]
        public void TearDown()
        {
            if (_settings == null) return;
            Object.DestroyImmediate(_settings);
            _settings = null;
            Cleanup();
        }

        private static QuestsData Read(LoreBuildFile file) => QuestsReader.Read(file.Read(file.Manifest.quests.catalog));

        private static Dictionary<long, StringTableEntry> Texts(LoreBuildFile file, string language) =>
            StringTableReader.Read(file.Read(LoreBuildFile.QuestTextsPath(language))).ToDictionary(e => e.Id);

        // ── reading ──

        [Test]
        public void The_quests_of_a_build_Loreman_made_are_read()
        {
            using (var file = SampleBuild.Open())
            {
                var manifest = file.Manifest.quests;
                Assert.IsTrue(manifest.IsPresent);
                Assert.AreEqual(LoreBuildFile.QuestsPath, manifest.catalog);
                Assert.AreEqual(1, manifest.chains);
                Assert.AreEqual(6, manifest.count);
                Assert.AreEqual(13, manifest.texts);

                var chain = Read(file).Chains.Single();
                Assert.AreEqual(EnterTheCity.Chain, chain.Id);
                CollectionAssert.AreEqual(EnterTheCity.Quests, chain.Quests.Select(q => q.Id));
                CollectionAssert.AreEqual(new[] { false, false, false, false, false, true }, chain.Quests.Select(q => q.Optional));
                CollectionAssert.AreEqual(new[] { false, false, false, false, true, false }, chain.Quests.Select(q => q.Start == QuestStartMode.Manual));
                Assert.IsTrue(chain.Quests.All(q => q.Join == QuestJoin.All));
                CollectionAssert.AreEqual(new[] { "", "", "the baker knows it", "", "failure branch", "" }, chain.Quests.Select(q => q.Note));
                Assert.IsTrue(chain.Quests[2].Description.IsNone, "the password has no description");
                CollectionAssert.AreEqual(
                    new[] { "0>1 Completed", "0>2 Completed", "0>5 Completed", "1>3 Completed", "2>3 Completed", "3>4 Failed" },
                    chain.Links.Select(l => l.From + ">" + l.To + " " + l.When));
            }
        }

        [Test]
        public void Every_text_the_catalog_names_is_in_the_tables_under_the_number_of_its_key()
        {
            using (var file = SampleBuild.Open())
            {
                var chain = Read(file).Chains.Single();
                var english = Texts(file, "en");
                var russian = Texts(file, "ru");
                Assert.AreEqual(13, english.Count);
                CollectionAssert.AreEquivalent(english.Keys, russian.Keys);
                Assert.IsFalse(file.Has(LoreBuildFile.QuestTextsPath("de")));
                foreach (var entry in english.Values.Concat(russian.Values)) Assert.AreEqual(QuestFixture.KeyId(entry.Key), entry.Id, entry.Key);

                var named = new List<(TextKey Text, string Key)>
                {
                    (chain.Name, "questchain:" + chain.Id.ToString("D") + ":name"),
                    (chain.Description, "questchain:" + chain.Id.ToString("D") + ":description"),
                };
                foreach (var quest in chain.Quests)
                {
                    named.Add((quest.Name, "quest:" + quest.Id.ToString("D") + ":name"));
                    if (!quest.Description.IsNone) named.Add((quest.Description, "quest:" + quest.Id.ToString("D") + ":description"));
                }
                CollectionAssert.AreEquivalent(english.Keys, named.Select(n => n.Text.Id));
                foreach (var (text, key) in named) Assert.AreEqual(key, english[text.Id].Key);
                Assert.AreEqual("Enter the city", english[chain.Name.Id].Text);
                Assert.AreEqual("Войти в город", russian[chain.Name.Id].Text);
            }
        }

        [Test]
        public void The_texts_of_the_quests_are_counted_with_all_the_others_of_the_build()
        {
            var info = BuildListing.Read(SampleBuild.Path, "Assets/sample.lorebuild", null);
            Assert.IsNull(info.Error);
            Assert.AreEqual(6, info.Quests);
            CollectionAssert.AreEqual(new[] { "en 22 22 0", "ru 22 16 1", "de 22 0 0" }, info.Languages.Select(l => l.code + " " + l.total + " " + l.translated + " " + l.stale));
        }

        [Test]
        public void The_quest_parts_the_tests_write_themselves_have_the_bytes_Loreman_writes()
        {
            using (var file = SampleBuild.Open())
            {
                var chains = new[] { EnterTheCity.AsFixture() };
                CollectionAssert.AreEqual(file.Read(LoreBuildFile.QuestsPath), QuestFixture.Catalog(chains));
                CollectionAssert.AreEqual(file.Read(LoreBuildFile.QuestTextsPath("en")), QuestFixture.Table(QuestFixture.BaseTexts(chains)));
            }
        }

        [Test]
        public void The_demo_build_holds_the_same_quests_beside_its_dialogue_and_items()
        {
            using (var sample = SampleBuild.Open())
            using (var demo = SampleBuild.OpenDemo())
            {
                CollectionAssert.AreEqual(sample.Read(LoreBuildFile.QuestsPath), demo.Read(demo.Manifest.quests.catalog));
                CollectionAssert.AreEqual(sample.Read(LoreBuildFile.QuestTextsPath("ru")), demo.Read(LoreBuildFile.QuestTextsPath("ru")));
                Assert.AreEqual(1, demo.Manifest.dialogues.Count);
                Assert.AreEqual(7, ItemsReader.Read(demo.Read(demo.Manifest.items.catalog)).Items.Count);
            }
        }

        // ── playing it ──

        private static QuestJournal Journal()
        {
            using (var file = SampleBuild.Open()) return new QuestJournal(Read(file).Chains);
        }

        private static QuestState[] States(QuestJournal journal) => EnterTheCity.Quests.Select(journal.StateOfQuest).ToArray();

        /// <summary>The chain up to the gate: reached, with the letter and the password.</summary>
        private static QuestJournal AtTheGate()
        {
            var journal = Journal();
            journal.StartChain(EnterTheCity.Chain);
            journal.CompleteQuest(EnterTheCity.Reach);
            journal.CompleteQuest(EnterTheCity.Letter);
            journal.CompleteQuest(EnterTheCity.Password);
            return journal;
        }

        [Test]
        public void Reaching_the_gate_opens_two_parallel_quests_and_passing_it_needs_both()
        {
            var journal = Journal();
            Assert.IsTrue(journal.StartChain(EnterTheCity.Chain));
            CollectionAssert.AreEqual(new[] { Active, Locked, Locked, Locked, Locked, Locked }, States(journal));
            journal.CompleteQuest(EnterTheCity.Reach);
            CollectionAssert.AreEqual(new[] { Completed, Active, Active, Locked, Locked, Active }, States(journal));
            journal.CompleteQuest(EnterTheCity.Password); // either of the two first
            Assert.AreEqual(Locked, journal.StateOfQuest(EnterTheCity.Pass));
            journal.CompleteQuest(EnterTheCity.Letter);
            Assert.AreEqual(Active, journal.StateOfQuest(EnterTheCity.Pass));
        }

        [Test]
        public void Passing_the_gate_completes_the_chain_and_cancels_the_sewers_and_the_bread_nobody_brought()
        {
            var journal = AtTheGate();
            var log = new List<string>();
            journal.QuestChanged += c => log.Add(c.QuestId.ToString("N").Substring(29) + " " + c.State);
            journal.ChainChanged += c => log.Add("chain " + c.State);
            Assert.IsTrue(journal.CompleteQuest(EnterTheCity.Pass));
            CollectionAssert.AreEqual(new[] { Completed, Completed, Completed, Completed, Cancelled, Cancelled }, States(journal));
            Assert.AreEqual(QuestChainState.Completed, journal.StateOfChain(EnterTheCity.Chain));
            CollectionAssert.AreEqual(new[] { "a04 Completed", "a05 Cancelled", "a06 Cancelled", "chain Completed" }, log);
        }

        [Test]
        public void Failing_to_pass_the_gate_opens_the_way_through_the_sewers_which_waits_to_be_started()
        {
            var journal = AtTheGate();
            Assert.IsTrue(journal.FailQuest(EnterTheCity.Pass));
            Assert.AreEqual(QuestChainState.Active, journal.StateOfChain(EnterTheCity.Chain));
            Assert.AreEqual(Available, journal.StateOfQuest(EnterTheCity.Sewers));
            Assert.IsFalse(journal.CompleteQuest(EnterTheCity.Sewers), "not started yet");

            var loaded = Journal();
            loaded.Load(JsonUtility.FromJson<QuestSave>(JsonUtility.ToJson(journal.Save())));
            CollectionAssert.AreEqual(States(journal), States(loaded));

            Assert.IsTrue(loaded.StartQuest(EnterTheCity.Sewers));
            Assert.IsTrue(loaded.CompleteQuest(EnterTheCity.Sewers));
            CollectionAssert.AreEqual(new[] { Completed, Completed, Completed, Failed, Completed, Cancelled }, States(loaded));
            Assert.AreEqual(QuestChainState.Completed, loaded.StateOfChain(EnterTheCity.Chain));
        }

        [Test]
        public void The_bread_is_optional_and_may_fail_while_a_quest_without_a_failure_link_fails_the_chain()
        {
            var journal = Journal();
            journal.StartChain(EnterTheCity.Chain);
            journal.CompleteQuest(EnterTheCity.Reach);
            Assert.IsTrue(journal.FailQuest(EnterTheCity.Bread));
            Assert.AreEqual(QuestChainState.Active, journal.StateOfChain(EnterTheCity.Chain));
            Assert.IsTrue(journal.FailQuest(EnterTheCity.Letter));
            Assert.AreEqual(QuestChainState.Failed, journal.StateOfChain(EnterTheCity.Chain));
            CollectionAssert.AreEqual(new[] { Completed, Failed, Cancelled, Cancelled, Cancelled, Failed }, States(journal));
        }

        [Test]
        public void The_quest_system_speaks_the_words_of_Loremans_build_in_English_and_Russian()
        {
            var loader = new FakeLoader();
            var catalog = ScriptableObject.CreateInstance<QuestCatalog>();
            try
            {
                FakeQuestTexts texts;
                using (var file = SampleBuild.Open())
                {
                    var m = file.Manifest;
                    catalog.Populate(m.projectId, m.projectName, m.quests.hash, m.baseLanguage, file.Read(m.quests.catalog));
                    texts = new FakeQuestTexts(file);
                }
                loader.Assets[LoremanNames.QuestCatalogAddress(catalog.ProjectGuid)] = catalog;
                using (var quests = new QuestSystem(new QuestDatabase(loader, texts)))
                {
                    Assert.IsTrue(quests.InitializeAsync().Wait(TimeSpan.FromSeconds(5)));
                    var chain = quests.FindChain("enter the city");
                    Assert.AreEqual(EnterTheCity.Chain, chain.Id);
                    Assert.AreEqual("Get past the city gate after dark.", chain.Description);
                    var pass = quests.Find("Pass through the gate");
                    Assert.AreEqual("Show the letter, say the password.\nStay polite.", pass.Description);
                    CollectionAssert.AreEqual(new[] { EnterTheCity.Letter, EnterTheCity.Password }, pass.Predecessors.Select(c => c.Quest.Id));
                    Assert.AreEqual(QuestLinkWhen.Failed, pass.Successors.Single().When);
                    Assert.AreEqual(EnterTheCity.Sewers, pass.Successors.Single().Quest.Id);
                    Assert.AreEqual("", quests.Get(EnterTheCity.Password).Description);

                    texts.Switch("ru");
                    Assert.AreEqual("Войти в город", chain.Name);
                    Assert.AreEqual("Пройти через ворота", pass.Name);
                    Assert.AreEqual("Узнать ночной пароль", quests.Get(EnterTheCity.Password).Name);
                }
            }
            finally
            {
                Object.DestroyImmediate(catalog);
            }
        }

        // ── importing it ──

        private void PrepareImport(Func<LoreBuildFile> open)
        {
            Guid project;
            using (var file = open()) project = Guid.Parse(file.Manifest.projectId);
            var existing = LocalizationEditorSettings.GetStringTableCollection(LoremanNames.QuestsTable(project));
            existing = existing != null ? existing : LocalizationEditorSettings.GetStringTableCollection(LoremanNames.SpeakersTable(project));
            if (existing != null && !AssetDatabase.GetAssetPath(existing).StartsWith(Folder))
                Assert.Ignore("This project already has this build (" + AssetDatabase.GetAssetPath(existing) + "); these tests would overwrite it.");
            Cleanup();
            _settings = ScriptableObject.CreateInstance<LoremanSettings>();
            _settings.outputFolder = Folder + "/Generated";
        }

        private static void Cleanup()
        {
            if (AssetDatabase.IsValidFolder(Folder))
            {
                var aa = AddressableAssetSettingsDefaultObject.GetSettings(false);
                if (aa != null)
                    foreach (var guid in AssetDatabase.FindAssets("t:Object", new[] { Folder }))
                        aa.RemoveAssetEntry(guid, false);
                AssetDatabase.DeleteAsset(Folder);
            }
            AssetDatabase.Refresh();
            QuestLocator.Invalidate();
        }

        private (SyncReport Report, Guid Project) Sync(Func<LoreBuildFile> open)
        {
            using (var file = open())
            {
                var project = Guid.Parse(file.Manifest.projectId);
                return (BuildSynchronizer.Run(file, new UnitySyncTarget(_settings, project)), project);
            }
        }

        [Test]
        public void A_sync_of_Loremans_build_makes_the_quest_catalog_and_its_english_and_russian_tables()
        {
            PrepareImport(SampleBuild.Open);
            var (report, project) = Sync(SampleBuild.Open);
            Assert.IsTrue(report.QuestsWritten);
            Assert.AreEqual(6, report.Quests);
            Assert.AreEqual(1, report.QuestChains);

            var path = _settings.QuestCatalogPath(project);
            var catalog = AssetDatabase.LoadAssetAtPath<QuestCatalog>(path);
            Assert.IsNotNull(catalog);
            Assert.AreEqual(project, catalog.ProjectGuid);
            Assert.AreEqual("en", catalog.BaseLanguage);
            CollectionAssert.AreEqual(EnterTheCity.Quests, catalog.Data.Chains.Single().Quests.Select(q => q.Id));
            using (var file = SampleBuild.Open()) Assert.AreEqual(file.Manifest.quests.hash, catalog.ContentHash);

            var entry = AddressableAssetSettingsDefaultObject.GetSettings(false).FindAssetEntry(AssetDatabase.AssetPathToGUID(path));
            Assert.AreEqual(LoremanNames.QuestCatalogAddress(project), entry.address);
            Assert.IsTrue(entry.labels.Contains(LoremanNames.QuestCatalogLabel));

            var collection = LocalizationEditorSettings.GetStringTableCollection(LoremanNames.QuestsTable(project));
            StringTable Table(string code) => collection.StringTables.Single(t => t.LocaleIdentifier.Code == code);
            var chain = catalog.Data.Chains.Single();
            Assert.AreEqual("Enter the city", Table("en").GetEntry(chain.Name.Id).Value);
            Assert.AreEqual("Войти в город", Table("ru").GetEntry(chain.Name.Id).Value);
            Assert.AreEqual("Reach the city gate", Table("en").GetEntry(chain.Quests[0].Name.Id).Value);
            Assert.AreEqual("Добраться до городских ворот", Table("ru").GetEntry(chain.Quests[0].Name.Id).Value);
            Assert.AreEqual(13, Table("en").Count);
            Assert.AreEqual(13, Table("ru").Count);
            Assert.AreEqual(0, Table("de").Count, "nothing is translated into German: the game falls back to English");

            QuestLocator.Invalidate();
            var found = QuestLocator.FindQuests().Single(q => q.Id == EnterTheCity.Sewers.ToString("D"));
            Assert.AreEqual("Slip in through the sewers", found.Name);

            var again = Sync(SampleBuild.Open).Report;
            Assert.IsTrue(again.WasUpToDate);
        }

        [Test]
        public void A_sync_of_the_demo_build_brings_its_dialogue_items_and_quests_together()
        {
            PrepareImport(SampleBuild.OpenDemo);
            var (report, project) = Sync(SampleBuild.OpenDemo);
            Assert.AreEqual(1, report.Added);
            Assert.IsTrue(report.ItemsWritten);
            Assert.AreEqual(7, report.Items);
            Assert.IsTrue(report.QuestsWritten);
            Assert.AreEqual(6, report.Quests);
            Assert.IsNotNull(AssetDatabase.LoadAssetAtPath<DialogueCatalog>(_settings.CatalogPath(project)));
            Assert.IsNotNull(AssetDatabase.LoadAssetAtPath<ItemCatalog>(_settings.ItemCatalogPath(project)));
            Assert.IsNotNull(AssetDatabase.LoadAssetAtPath<QuestCatalog>(_settings.QuestCatalogPath(project)));
            Assert.IsTrue(Sync(SampleBuild.OpenDemo).Report.WasUpToDate);
        }
    }
}
