using System;
using System.IO;
using System.Linq;
using Loreman.Dialogues.Editor;
using Loreman.Quests;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.Localization;
using UnityEngine;
using UnityEngine.Localization.Tables;

namespace Loreman.Dialogues.Tests
{
    /// <summary>The real thing, for the quests: syncs a build with quests into a throw-away folder and looks at what Unity has afterwards. It cleans up after itself.</summary>
    public class QuestImportTests
    {
        private const string Folder = "Assets/LoremanQuestImportTests";
        private LoremanSettings _settings;
        private static Guid Project => QuestFixture.Project;

        [SetUp]
        public void SetUp()
        {
            var existing = LocalizationEditorSettings.GetStringTableCollection(LoremanNames.QuestsTable(Project));
            if (existing != null && !AssetDatabase.GetAssetPath(existing).StartsWith(Folder))
                Assert.Ignore("This project already has these quests (" + AssetDatabase.GetAssetPath(existing) + "); these tests would overwrite them.");
            Cleanup();
            _settings = ScriptableObject.CreateInstance<LoremanSettings>();
            _settings.outputFolder = Folder + "/Generated";
        }

        [TearDown]
        public void TearDown()
        {
            if (_settings != null) UnityEngine.Object.DestroyImmediate(_settings);
            Cleanup();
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

        private UnitySyncTarget Target() => new UnitySyncTarget(_settings, Project);

        private SyncReport Sync(byte[] build = null, bool force = false)
        {
            using (var file = LoreBuildFile.Open(new MemoryStream(build ?? QuestFixture.Build())))
                return BuildSynchronizer.Run(file, Target(), force);
        }

        private static string HashOf(byte[] build)
        {
            using (var file = LoreBuildFile.Open(new MemoryStream(build))) return file.Manifest.quests.hash;
        }

        [Test]
        public void A_sync_makes_the_quest_catalog_and_its_table_and_registers_the_catalog_in_addressables()
        {
            var report = Sync();
            Assert.IsTrue(report.QuestsWritten);
            Assert.AreEqual(5, report.Quests);

            var path = _settings.QuestCatalogPath(Project);
            var catalog = AssetDatabase.LoadAssetAtPath<QuestCatalog>(path);
            Assert.IsNotNull(catalog);
            Assert.AreEqual(HashOf(QuestFixture.Build()), catalog.ContentHash);
            Assert.AreEqual(Project, catalog.ProjectGuid);
            Assert.AreEqual("en", catalog.BaseLanguage);
            Assert.AreEqual(2, catalog.Data.Chains.Count);
            Assert.AreEqual(catalog.ContentHash, Target().QuestsHash);

            var aa = AddressableAssetSettingsDefaultObject.GetSettings(false);
            var entry = aa.FindAssetEntry(AssetDatabase.AssetPathToGUID(path));
            Assert.AreEqual(LoremanNames.QuestCatalogAddress(Project), entry.address);
            Assert.IsTrue(entry.labels.Contains(LoremanNames.QuestCatalogLabel), "the game finds the quest catalogs by this label");
            Assert.IsTrue(entry.labels.Contains(LoremanNames.Label));
            Assert.AreEqual(_settings.questsAddressablesGroup, entry.parentGroup.Name);
        }

        [Test]
        public void The_words_of_the_quests_are_in_one_table_per_language_and_a_missing_translation_is_missing()
        {
            Sync();
            var collection = LocalizationEditorSettings.GetStringTableCollection(LoremanNames.QuestsTable(Project));
            Assert.IsNotNull(collection);
            var key = QuestsReader.Read(QuestFixture.Catalog(QuestFixture.Chains())).Chains[0].Quests[0];
            var en = collection.StringTables.Single(t => t.LocaleIdentifier.Code == "en");
            var ru = collection.StringTables.Single(t => t.LocaleIdentifier.Code == "ru");
            Assert.AreEqual("Find the key", en.GetEntry(key.Name.Id).Value);
            Assert.AreEqual("Найти ключ", ru.GetEntry(key.Name.Id).Value);
            Assert.IsNull(ru.GetEntry(key.Description.Id), "not translated: the game falls back to the base language");
        }

        [Test]
        public void Syncing_the_same_build_again_changes_nothing_and_a_forced_sync_duplicates_nothing()
        {
            Sync();
            var again = Sync();
            Assert.IsTrue(again.WasUpToDate);
            Assert.IsFalse(again.QuestsWritten);
            var forced = Sync(force: true);
            Assert.IsTrue(forced.QuestsWritten);
            Assert.AreEqual(1, AssetDatabase.FindAssets("t:QuestCatalog", new[] { Folder }).Length);
            Assert.AreEqual(1, LocalizationEditorSettings.GetStringTableCollections().Count(c => c.TableCollectionName == LoremanNames.QuestsTable(Project)));
        }

        [Test]
        public void Changed_quests_are_written_into_the_same_assets_and_texts_that_are_gone_leave_the_table()
        {
            Sync();
            var guid = AssetDatabase.AssetPathToGUID(_settings.QuestCatalogPath(Project));
            var oldKey = QuestFixture.KeyId("quest:" + QuestFixture.Apologise.ToString("D") + ":name");
            var chains = QuestFixture.Chains();
            chains[1].Quests.RemoveAt(1);
            chains[1].Links.Clear();
            chains[0].Quests[1].Name = "Open the gate";
            var report = Sync(QuestFixture.Build(chains));
            Assert.IsTrue(report.QuestsWritten);
            Assert.AreEqual(4, report.Quests);
            Assert.AreEqual(guid, AssetDatabase.AssetPathToGUID(_settings.QuestCatalogPath(Project)));
            var catalog = AssetDatabase.LoadAssetAtPath<QuestCatalog>(_settings.QuestCatalogPath(Project));
            Assert.AreEqual(1, catalog.Data.Chains[1].Quests.Count);
            var collection = LocalizationEditorSettings.GetStringTableCollection(LoremanNames.QuestsTable(Project));
            Assert.IsFalse(collection.SharedData.Contains(oldKey));
            var en = collection.StringTables.Single(t => t.LocaleIdentifier.Code == "en");
            Assert.AreEqual("Open the gate", en.GetEntry(QuestFixture.KeyId("quest:" + QuestFixture.OpenDoor.ToString("D") + ":name")).Value);
        }

        [Test]
        public void A_build_without_quests_takes_the_catalog_and_the_table_of_an_older_build_away()
        {
            Sync();
            var report = Sync(QuestFixture.Build(without: true));
            Assert.IsTrue(report.QuestsRemoved);
            Assert.IsNull(AssetDatabase.LoadAssetAtPath<QuestCatalog>(_settings.QuestCatalogPath(Project)));
            Assert.IsFalse(AssetDatabase.IsValidFolder(_settings.QuestsFolder(Project)));
            Assert.IsNull(LocalizationEditorSettings.GetStringTableCollection(LoremanNames.QuestsTable(Project)));
            Assert.AreEqual(string.Empty, Target().QuestsHash);
            var aa = AddressableAssetSettingsDefaultObject.GetSettings(false);
            Assert.IsFalse(aa.groups.SelectMany(g => g.entries).Any(e => e.address == LoremanNames.QuestCatalogAddress(Project)));
        }

        [Test]
        public void A_deleted_table_makes_the_quests_count_as_missing_so_the_next_sync_makes_them_again()
        {
            Sync();
            var collection = LocalizationEditorSettings.GetStringTableCollection(LoremanNames.QuestsTable(Project));
            AssetDatabase.DeleteAsset(AssetDatabase.GetAssetPath(collection));
            AssetDatabase.Refresh();
            Assert.AreEqual(string.Empty, Target().QuestsHash);
            Assert.IsTrue(Sync().QuestsWritten);
            Assert.IsNotNull(LocalizationEditorSettings.GetStringTableCollection(LoremanNames.QuestsTable(Project)));
        }

        [Test]
        public void The_pickers_find_the_chains_and_quests_with_their_names()
        {
            Sync();
            QuestLocator.Invalidate();
            var chains = QuestLocator.FindChains().Where(c => c.Id == QuestFixture.MainChain.ToString("D") || c.Id == QuestFixture.SideChain.ToString("D")).ToList();
            CollectionAssert.AreEqual(new[] { "Courier", "The door" }, chains.Select(c => c.Name));
            Assert.AreEqual("2 quest(s)", chains[0].Info);
            var cat = QuestLocator.FindQuests().Single(q => q.Id == QuestFixture.FeedCat.ToString("D"));
            Assert.AreEqual("Feed the cat", cat.Name);
            StringAssert.EndsWith("The door", cat.Group);
            Assert.AreEqual("optional", cat.Info);
        }

        [Test]
        public void The_quest_monitor_names_what_a_scene_refers_to_from_the_imported_catalog()
        {
            Sync();
            var go = new GameObject("Key");
            try
            {
                go.AddComponent<QuestEventTrigger>().Command = QuestCommand.Complete(QuestFixture.FindKey);
                var model = new QuestSceneModel(() => QuestSceneScanner.Scan(new[] { new QuestSceneRoots("Scene", new[] { go }) }));
                model.Rescan();

                var chain = model.Chains().Single(c => c.Chain.Id == QuestFixture.MainChain);
                Assert.AreEqual("The door", chain.Chain.Name);
                Assert.AreEqual("Get inside.", chain.Chain.Description);
                var quest = chain.Quests.Single();
                Assert.AreEqual("Find the key", quest.Quest.Name);
                Assert.AreSame(go, quest.Uses.Single().Component.gameObject);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }
    }
}
