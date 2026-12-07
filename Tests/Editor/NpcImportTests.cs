using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Loreman.Dialogues.Editor;
using Loreman.Npc;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.Localization;
using UnityEngine;
using UnityEngine.UIElements;
using static Loreman.Dialogues.Tests.NpcCodegenFixture;

namespace Loreman.Dialogues.Tests
{
    /// <summary>The real thing, for the NPCs: syncs the fixture build into a throw-away folder and looks at what Unity has afterwards, then makes the code of it. It cleans up after itself.</summary>
    public class NpcImportTests
    {
        private const string Folder = "Assets/LoremanNpcImportTests";
        private const string CodeFolder = "Temp/LoremanNpcImportTests"; // (outside Assets: Unity does not compile it)
        private LoremanSettings _settings;

        [SetUp]
        public void SetUp()
        {
            var existing = LocalizationEditorSettings.GetStringTableCollection(LoremanNames.NpcTable(Project));
            if (existing != null && !AssetDatabase.GetAssetPath(existing).StartsWith(Folder))
                Assert.Ignore("This project already has these NPCs (" + AssetDatabase.GetAssetPath(existing) + "); these tests would overwrite them.");
            Cleanup();
            _settings = ScriptableObject.CreateInstance<LoremanSettings>();
            _settings.outputFolder = Folder + "/Generated";
            _settings.npcCodeFolder = CodeFolder;
            _settings.npcCodeNamespace = "Tmp.NpcImport";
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
            if (Directory.Exists(CodeFolder)) Directory.Delete(CodeFolder, true);
            AssetDatabase.Refresh();
            NpcLocator.Invalidate();
        }

        private UnitySyncTarget Target() => new UnitySyncTarget(_settings, Project);

        private SyncReport Sync(byte[] build = null, bool force = false)
        {
            using (var file = build == null ? LoreBuildFile.Open(BuildPath) : LoreBuildFile.Open(new MemoryStream(build)))
                return BuildSynchronizer.Run(file, Target(), force);
        }

        /// <summary>The fixture build with its manifest changed.</summary>
        private static byte[] Changed(Action<BuildManifest> change)
        {
            using (var source = new ZipArchive(new MemoryStream(File.ReadAllBytes(BuildPath)), ZipArchiveMode.Read))
            using (var result = new MemoryStream())
            {
                using (var zip = new ZipArchive(result, ZipArchiveMode.Create, true))
                {
                    foreach (var entry in source.Entries)
                    {
                        byte[] bytes;
                        using (var s = entry.Open())
                        using (var ms = new MemoryStream())
                        {
                            s.CopyTo(ms);
                            bytes = ms.ToArray();
                        }
                        if (entry.FullName == "manifest.json")
                        {
                            var manifest = JsonUtility.FromJson<BuildManifest>(System.Text.Encoding.UTF8.GetString(bytes));
                            change(manifest);
                            bytes = System.Text.Encoding.UTF8.GetBytes(JsonUtility.ToJson(manifest, true));
                        }
                        using (var stream = zip.CreateEntry(entry.FullName).Open()) stream.Write(bytes, 0, bytes.Length);
                    }
                }
                return result.ToArray();
            }
        }

        private static string Hash()
        {
            using (var file = LoreBuildFile.Open(BuildPath)) return file.Manifest.npc.hash;
        }

        // ── the import ──

        [Test]
        public void A_sync_makes_the_NPC_catalog_and_its_table_and_registers_the_catalog_in_addressables()
        {
            var report = Sync();
            Assert.IsTrue(report.NpcWritten);
            Assert.AreEqual(4, report.Npcs);
            Assert.AreEqual(3, report.NpcPrograms);
            StringAssert.Contains("NPCs: 4 with 3 program(s) written", report.ToString());

            var path = _settings.NpcCatalogPath(Project);
            var catalog = AssetDatabase.LoadAssetAtPath<NpcCatalog>(path);
            Assert.IsNotNull(catalog);
            Assert.AreEqual(Hash(), catalog.ContentHash);
            Assert.AreEqual(Project, catalog.ProjectGuid);
            Assert.AreEqual("en", catalog.BaseLanguage);
            Assert.AreEqual(4, catalog.Data.Npcs.Count);
            Assert.AreEqual(3, catalog.Data.Programs.Count);
            Assert.AreEqual(3, catalog.Data.Actions.Count);
            Assert.Greater(catalog.ByteCount, 0);
            Assert.AreEqual(catalog.ContentHash, Target().NpcHash);

            var aa = AddressableAssetSettingsDefaultObject.GetSettings(false);
            var entry = aa.FindAssetEntry(AssetDatabase.AssetPathToGUID(path));
            Assert.AreEqual(LoremanNames.NpcCatalogAddress(Project), entry.address);
            Assert.AreEqual("loreman/npc/" + Project.ToString("N"), entry.address);
            Assert.IsTrue(entry.labels.Contains(LoremanNames.NpcCatalogLabel), "the game finds the NPC catalogs by this label");
            Assert.IsTrue(entry.labels.Contains(LoremanNames.Label));
            Assert.AreEqual(_settings.npcAddressablesGroup, entry.parentGroup.Name);
        }

        [Test]
        public void The_graph_layout_is_kept_for_the_editor_only_and_made_again_when_its_code_changes()
        {
            Sync();
            var path = _settings.NpcLayoutPath(Project);
            var layout = AssetDatabase.LoadAssetAtPath<NpcLayoutAsset>(path);
            Assert.IsNotNull(layout);
            StringAssert.Contains("/Editor/", path, "an Editor folder is never in a player");
            Assert.AreEqual("Loreman.Dialogues.Editor", layout.GetType().Assembly.GetName().Name, "nor is its class");
            var aa = AddressableAssetSettingsDefaultObject.GetSettings(false);
            Assert.IsNull(aa.FindAssetEntry(AssetDatabase.AssetPathToGUID(path)), "and Addressables is not given it");
            CollectionAssert.DoesNotContain(AssetDatabase.GetDependencies(_settings.NpcCatalogPath(Project), true), path);
            Assert.AreEqual(Project, layout.ProjectGuid);
            Assert.AreEqual(4, layout.Layout.NpcCount);
            Assert.AreEqual(layout.ContentHash, Target().NpcLayoutHash);
            var npc = AssetDatabase.LoadAssetAtPath<NpcCatalog>(_settings.NpcCatalogPath(Project)).Data.Npcs[0];
            Assert.IsNotNull(NpcLayoutLocator.Find(npc.Id, npc.Program), "the Brain Monitor finds it");
            Assert.IsTrue(Sync().WasUpToDate);

            // a card was moved in Loreman: the layout is written again, the NPCs are not
            var moved = Changed(m =>
            {
                m.contentHash = "another build";
                m.npc.layoutHash = "moved";
            });
            var report = Sync(moved);
            Assert.IsFalse(report.NpcWritten);
            Assert.AreEqual("moved", Target().NpcLayoutHash);

            // a project that synced the build with a package that did not know the layout gets it on the next sync (the importer imports the builds again after the update, and after a recompile the build counts as not synced)
            Assert.AreEqual("moved", BuildListing.LayoutOf(_settings, Project));
            AssetDatabase.DeleteAsset(path);
            Assert.AreEqual(string.Empty, BuildListing.LayoutOf(_settings, Project));
            Assert.IsNull(BuildListing.LayoutOf(_settings, Guid.NewGuid()), "a project without NPCs here");
            Assert.IsFalse(Sync(moved).WasUpToDate);
            Assert.AreEqual("moved", Target().NpcLayoutHash);

            // a build of a Loreman that writes no layout takes the old one away
            Sync(Changed(m =>
            {
                m.contentHash = "no layout";
                m.npc.layout = null;
                m.npc.layoutHash = null;
            }));
            Assert.IsNull(AssetDatabase.LoadAssetAtPath<NpcLayoutAsset>(path));
            Assert.IsFalse(AssetDatabase.IsValidFolder(_settings.NpcEditorFolder(Project)));
        }

        [Test]
        public void The_words_of_the_NPCs_are_in_one_table_per_language_and_a_missing_translation_is_missing()
        {
            Sync();
            var collection = LocalizationEditorSettings.GetStringTableCollection(LoremanNames.NpcTable(Project));
            Assert.IsNotNull(collection);
            var data = AssetDatabase.LoadAssetAtPath<NpcCatalog>(_settings.NpcCatalogPath(Project)).Data;
            var guard = data.FindNpc(new Guid("0197a000-0000-7000-8000-000000000401"));
            var gateGuard = data.FindNpc(new Guid("0197a000-0000-7000-8000-000000000402"));
            var en = collection.StringTables.Single(t => t.LocaleIdentifier.Code == "en");
            var ru = collection.StringTables.Single(t => t.LocaleIdentifier.Code == "ru");
            Assert.AreEqual("Guard", en.GetEntry(guard.Name.Id).Value);
            Assert.AreEqual("Стражник", ru.GetEntry(guard.Name.Id).Value);
            Assert.AreEqual("Keeps the city gate.", en.GetEntry(guard.Description.Id).Value);
            Assert.AreEqual("Guard", en.GetEntry(guard.SpeakerName.Id).Value, "the name of the speaker of an NPC is in this table");
            Assert.IsNull(ru.GetEntry(gateGuard.Name.Id), "not translated: the game falls back to the base language");
        }

        [Test]
        public void Syncing_the_same_build_again_changes_nothing_and_a_forced_sync_duplicates_nothing()
        {
            Sync();
            var again = Sync();
            Assert.IsTrue(again.WasUpToDate);
            Assert.IsFalse(again.NpcWritten);
            var forced = Sync(force: true);
            Assert.IsTrue(forced.NpcWritten);
            Assert.AreEqual(1, AssetDatabase.FindAssets("t:NpcCatalog", new[] { Folder }).Length);
            Assert.AreEqual(1, LocalizationEditorSettings.GetStringTableCollections().Count(c => c.TableCollectionName == LoremanNames.NpcTable(Project)));
        }

        [Test]
        public void The_NPCs_are_remade_only_when_their_code_changed_and_into_the_same_assets()
        {
            Sync();
            var guid = AssetDatabase.AssetPathToGUID(_settings.NpcCatalogPath(Project));

            // the code of the NPCs is the same, the rest of the build is not: the NPCs are left alone
            var other = Sync(Changed(m => m.contentHash = "something else"));
            Assert.IsFalse(other.WasUpToDate);
            Assert.IsFalse(other.NpcWritten);
            StringAssert.Contains("NPCs: 4 unchanged", other.ToString());

            var changed = Sync(Changed(m => m.npc.hash = "a new code"));
            Assert.IsTrue(changed.NpcWritten);
            Assert.AreEqual(guid, AssetDatabase.AssetPathToGUID(_settings.NpcCatalogPath(Project)));
            Assert.AreEqual("a new code", AssetDatabase.LoadAssetAtPath<NpcCatalog>(_settings.NpcCatalogPath(Project)).ContentHash);
            Assert.IsFalse(Sync(Changed(m => m.npc.hash = "a new code")).NpcWritten, "and again the same: nothing to do");
        }

        [Test]
        public void A_build_without_NPCs_takes_the_catalog_and_the_table_of_an_older_build_away()
        {
            Sync();
            var report = Sync(Changed(m => m.npc = new ManifestNpc()));
            Assert.IsTrue(report.NpcRemoved);
            StringAssert.Contains("NPCs: removed", report.ToString());
            Assert.IsNull(AssetDatabase.LoadAssetAtPath<NpcCatalog>(_settings.NpcCatalogPath(Project)));
            Assert.IsFalse(AssetDatabase.IsValidFolder(_settings.NpcFolder(Project)));
            Assert.IsNull(LocalizationEditorSettings.GetStringTableCollection(LoremanNames.NpcTable(Project)));
            Assert.AreEqual(string.Empty, Target().NpcHash);
            var aa = AddressableAssetSettingsDefaultObject.GetSettings(false);
            Assert.IsFalse(aa.groups.SelectMany(g => g.entries).Any(e => e.address == LoremanNames.NpcCatalogAddress(Project)));
        }

        [Test]
        public void A_deleted_table_makes_the_NPCs_count_as_missing_so_the_next_sync_makes_them_again()
        {
            Sync();
            var collection = LocalizationEditorSettings.GetStringTableCollection(LoremanNames.NpcTable(Project));
            AssetDatabase.DeleteAsset(AssetDatabase.GetAssetPath(collection));
            AssetDatabase.Refresh();
            Assert.AreEqual(string.Empty, Target().NpcHash);
            Assert.IsTrue(Sync().NpcWritten);
            Assert.IsNotNull(LocalizationEditorSettings.GetStringTableCollection(LoremanNames.NpcTable(Project)));
        }

        [Test]
        public void A_build_with_damaged_NPC_data_is_refused_before_anything_is_written()
        {
            var bytes = Changed(m => m.npc.catalog = "quests/quests.bin"); // not the NPC catalog
            Assert.Throws<DialogueFormatException>(() => Sync(bytes));
            Assert.IsNull(AssetDatabase.LoadAssetAtPath<NpcCatalog>(_settings.NpcCatalogPath(Project)));
        }

        [Test]
        public void The_picker_finds_the_NPCs_with_their_names()
        {
            Sync();
            NpcLocator.Invalidate();
            var ids = new[] { "0197a000-0000-7000-8000-000000000401", "0197a000-0000-7000-8000-000000000402", "0197a000-0000-7000-8000-000000000403", "0197a000-0000-7000-8000-000000000404" };
            var npcs = NpcLocator.FindAll().Where(n => ids.Contains(n.Id)).ToList();
            Assert.AreEqual(4, npcs.Count);
            Assert.IsTrue(npcs.All(n => n.Name != "(unnamed)"));
            var guard = npcs.Single(n => n.Id == "0197a000-0000-7000-8000-000000000401");
            Assert.AreEqual("Guard", guard.Name);
            Assert.AreEqual("Keeps the city gate.", guard.Description);
        }

        // ── the code ──

        [Test]
        public void The_code_of_the_synced_NPCs_is_made_into_the_folder_of_the_settings_and_compiles()
        {
            Sync();
            var catalog = AssetDatabase.LoadAssetAtPath<NpcCatalog>(_settings.NpcCatalogPath(Project));
            Assert.IsTrue(NpcCodegenEditor.Generate(catalog, _settings));

            foreach (var file in new[] { "Generated/SleepActionBase.g.cs", "Generated/NpcActionRegistry.g.cs", "Generated/NpcEvents.g.cs", "Generated/NpcMemory.g.cs", "Generated/NpcQueries.g.cs", "Generated/codegen.json", "Actions/SleepAction.cs", "Queries/IsNightQuery.cs" })
                Assert.IsTrue(File.Exists(CodeFolder + "/" + file), file);
            StringAssert.Contains("namespace Tmp.NpcImport" + (char)10, File.ReadAllText(CodeFolder + "/Generated/SleepActionBase.g.cs").Replace("" + (char)13 + (char)10, "" + (char)10));

            var sources = Directory.GetFiles(CodeFolder, "*.cs", SearchOption.AllDirectories).Select(File.ReadAllText).ToList();
            Assert.AreEqual(12, sources.Count);
            var errors = NpcRoslyn.Errors(sources);
            if (errors != null) CollectionAssert.IsEmpty(errors, string.Join("\n", errors));

            // the code is up to date now, and a class of the game is not touched when the declarations change
            Assert.IsFalse(NpcCodegenEditor.DryRun(catalog, _settings).HasChanges);
            var mine = "// my sleep\n";
            File.WriteAllText(CodeFolder + "/Actions/SleepAction.cs", mine);
            File.Delete(CodeFolder + "/Generated/SleepActionBase.g.cs");
            var again = NpcCodegenEditor.DryRun(catalog, _settings);
            Assert.AreEqual(CodegenOp.Create, again.Files.Single(f => f.Path == "Generated/SleepActionBase.g.cs").Op);
            Assert.AreEqual(CodegenOp.Kept, again.Files.Single(f => f.Path == "Actions/SleepAction.cs").Op);
            Assert.IsTrue(NpcCodegenEditor.Generate(catalog, _settings));
            Assert.AreEqual(mine, File.ReadAllText(CodeFolder + "/Actions/SleepAction.cs"));
            Assert.IsTrue(File.Exists(CodeFolder + "/Generated/SleepActionBase.g.cs"));
        }

        [Test]
        public void The_window_lists_the_NPCs_the_programs_and_the_table_of_classes()
        {
            Sync();
            var window = ScriptableObject.CreateInstance<LoremanWindow>();
            try
            {
                window.CreateGUI();
                var texts = window.rootVisualElement.Query<Label>().ToList().Select(l => l.text).ToList();
                Assert.IsTrue(texts.Any(t => t.StartsWith("4 NPC(s) · 3 brain program(s) · 3 action(s), 2 query(ies), 2 event(s), 3 marker(s)")), string.Join(" | ", texts));
                CollectionAssert.IsSubsetOf(new[] { "Declaration", "Class", "Status", "action Sleep", "query IsNight" }, texts);
                Assert.IsTrue(texts.Any(t => t == "4 NPC(s)"), "the list of the NPCs of the project");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(window);
            }
        }

        [Test]
        public void A_damaged_state_file_stops_the_generator_instead_of_losing_the_pinned_names()
        {
            Sync();
            var catalog = AssetDatabase.LoadAssetAtPath<NpcCatalog>(_settings.NpcCatalogPath(Project));
            Directory.CreateDirectory(CodeFolder + "/Generated");
            File.WriteAllText(CodeFolder + "/Generated/codegen.json", "{ this is not it");
            UnityEngine.TestTools.LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex("codegen.json is damaged"));
            Assert.IsFalse(NpcCodegenEditor.Generate(catalog, _settings));
            Assert.AreEqual("{ this is not it", File.ReadAllText(CodeFolder + "/Generated/codegen.json"));
        }

        [Test]
        public void The_settings_validator_checks_the_NPC_settings()
        {
            Assert.IsEmpty(SettingsValidator.Validate(ScriptableObject.CreateInstance<LoremanSettings>()));
            _settings.npcAddressablesGroup = " ";
            _settings.npcCodeNamespace = "Game.1Bad";
            _settings.npcCodeFolder = "Outside/Assets";
            var fields = SettingsValidator.Validate(_settings).Where(i => i.Severity == IssueSeverity.Error).Select(i => i.Field).ToList();
            CollectionAssert.AreEquivalent(new[] { nameof(LoremanSettings.npcAddressablesGroup), nameof(LoremanSettings.npcCodeNamespace), nameof(LoremanSettings.npcCodeFolder) }, fields);
            _settings.npcCodeNamespace = string.Empty;
            _settings.npcCodeFolder = _settings.outputFolder + "/Npc";
            Assert.IsTrue(SettingsValidator.Validate(_settings).Any(i => i.Field == nameof(LoremanSettings.npcCodeFolder) && i.Severity == IssueSeverity.Warning));
        }

        // ── where the code of a project lives ──

        private static CodegenFile StateAt(string folder) => CodegenJson.Read(File.ReadAllText(folder + "/Generated/codegen.json"));

        private NpcCatalog MakeCatalog(Guid project, string name, string asset)
        {
            LoremanSettings.EnsureFolder(Folder);
            var catalog = ScriptableObject.CreateInstance<NpcCatalog>();
            catalog.Populate(project.ToString("D"), name, "a code", "en", CatalogBytes());
            AssetDatabase.CreateAsset(catalog, Folder + "/" + asset + ".asset");
            NpcLocator.Invalidate();
            return catalog;
        }

        [Test]
        public void A_second_project_never_moves_the_code_of_the_first_and_a_renamed_project_finds_its_folder_again()
        {
            Sync();
            var first = AssetDatabase.LoadAssetAtPath<NpcCatalog>(_settings.NpcCatalogPath(Project));
            Assert.IsTrue(NpcCodegenEditor.Generate(first, _settings));
            Assert.AreEqual(Project.ToString("D"), StateAt(CodeFolder).projectId, "alone, a project has the root folder");

            var secondId = Guid.NewGuid();
            var second = MakeCatalog(secondId, "NPC Basics", "Second");
            Assert.IsTrue(NpcCodegenEditor.Generate(second, _settings));
            var sub = CodeFolder + "/NPC_Basics";
            Assert.AreEqual(secondId.ToString("D"), StateAt(sub).projectId, "the second has a folder of its own, named after it");
            StringAssert.Contains("namespace Tmp.NpcImport.NPC_Basics", File.ReadAllText(sub + "/Generated/SleepActionBase.g.cs"));
            Assert.AreEqual(CodeFolder, NpcCodegenEditor.Locate(_settings, first).Folder, "the first is where it was, with its namespace");
            Assert.AreEqual("Tmp.NpcImport", NpcCodegenEditor.Locate(_settings, first).Namespace);
            Assert.IsFalse(NpcCodegenEditor.DryRun(first, _settings).HasChanges);
            Assert.IsFalse(NpcCodegenEditor.DryRun(second, _settings).HasChanges);

            // a third project that has the same name once made an identifier: a folder of its own again
            var third = MakeCatalog(Guid.NewGuid(), "NPC Basics", "Third");
            Assert.IsTrue(NpcCodegenEditor.Generate(third, _settings));
            var thirdFolder = NpcCodegenEditor.Locate(_settings, third).Folder;
            Assert.AreNotEqual(sub, thirdFolder);
            Assert.AreNotEqual(CodeFolder, thirdFolder);
            Assert.AreEqual(third.ProjectGuid.ToString("D"), StateAt(thirdFolder).projectId);
            Assert.AreEqual(secondId.ToString("D"), StateAt(sub).projectId, "the second was not touched");

            // the second project is renamed in Loreman: the folder is found by the id in codegen.json
            second.Populate(secondId.ToString("D"), "A better name", "a code", "en", CatalogBytes());
            Assert.AreEqual(sub, NpcCodegenEditor.Locate(_settings, second).Folder);
        }

        /// <summary>The state of the code at the root, as if it had been made for another project (what a copy of a project in Loreman looks like to the code of the original).</summary>
        private static void MakeStateForAnotherProject()
        {
            var state = StateAt(CodeFolder);
            state.projectId = Guid.NewGuid().ToString("D");
            state.projectName = "The original";
            foreach (var a in state.actions)
            {
                a.id = Guid.NewGuid().ToString("D");
                foreach (var p in a.parameters) p.id = Guid.NewGuid().ToString("D");
                foreach (var o in a.outcomes) o.id = Guid.NewGuid().ToString("D");
            }
            foreach (var q in state.queries)
            {
                q.id = Guid.NewGuid().ToString("D");
                foreach (var p in q.parameters) p.id = Guid.NewGuid().ToString("D");
            }
            foreach (var e in state.events) e.id = Guid.NewGuid().ToString("D");
            foreach (var m in state.markers) m.id = Guid.NewGuid().ToString("D");
            File.WriteAllText(CodeFolder + "/Generated/codegen.json", CodegenJson.Write(state));
        }

        [Test]
        public void After_a_sync_nothing_is_written_over_the_code_of_the_original_of_a_copy_and_Rebind_ids_takes_it_over()
        {
            Sync();
            var catalog = AssetDatabase.LoadAssetAtPath<NpcCatalog>(_settings.NpcCatalogPath(Project));
            Assert.IsTrue(NpcCodegenEditor.AfterSync(_settings, Project), "the first time the root is free");
            var mine = "// my sleep, written by hand\n";
            File.WriteAllText(CodeFolder + "/Actions/SleepAction.cs", mine);
            MakeStateForAnotherProject();
            var before = File.ReadAllText(CodeFolder + "/Generated/codegen.json");
            var sleepBase = File.ReadAllText(CodeFolder + "/Generated/SleepActionBase.g.cs");

            UnityEngine.TestTools.LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("was made for the project .The original."));
            Assert.IsFalse(NpcCodegenEditor.AfterSync(_settings, Project), "a sync cannot tell a copy from another project: it asks to be told");
            Assert.AreEqual(before, File.ReadAllText(CodeFolder + "/Generated/codegen.json"));
            Assert.AreEqual(sleepBase, File.ReadAllText(CodeFolder + "/Generated/SleepActionBase.g.cs"));
            Assert.IsFalse(Directory.Exists(CodeFolder + "/NPC_Basics"));
            StringAssert.Contains("Rebind ids", NpcCodegenEditor.Remark(_settings, catalog), "the window says so");

            Assert.IsTrue(NpcCodegenEditor.Generate(catalog, _settings, CodegenMode.RebindIds));
            var state = StateAt(CodeFolder);
            Assert.AreEqual(Project.ToString("D"), state.projectId);
            var sleep = catalog.Data.FindAction("Sleep");
            Assert.AreEqual(sleep.Id.ToString("D"), state.actions.Single(a => a.stem == "Sleep").id);
            Assert.AreEqual(mine, File.ReadAllText(CodeFolder + "/Actions/SleepAction.cs"), "your class is not touched");
            Assert.IsFalse(Directory.Exists(CodeFolder + "/NPC_Basics"), "the code stays where it was");
            Assert.IsNull(NpcCodegenEditor.Remark(_settings, catalog));
            Assert.IsFalse(NpcCodegenEditor.DryRun(catalog, _settings).HasChanges);
        }

        [Test]
        public void By_hand_Generate_for_a_project_that_is_not_the_one_at_the_root_makes_a_folder_of_its_own()
        {
            Sync();
            var catalog = AssetDatabase.LoadAssetAtPath<NpcCatalog>(_settings.NpcCatalogPath(Project));
            Assert.IsTrue(NpcCodegenEditor.Generate(catalog, _settings));
            MakeStateForAnotherProject();
            var before = File.ReadAllText(CodeFolder + "/Generated/codegen.json");
            Assert.IsTrue(NpcCodegenEditor.Generate(catalog, _settings));
            Assert.AreEqual(before, File.ReadAllText(CodeFolder + "/Generated/codegen.json"), "the code at the root is not the project's");
            Assert.AreEqual(Project.ToString("D"), StateAt(CodeFolder + "/NPC_Basics").projectId);
        }

        [Test]
        public void With_no_code_of_another_project_to_take_over_Rebind_ids_says_so_and_writes_nothing()
        {
            Sync();
            var catalog = AssetDatabase.LoadAssetAtPath<NpcCatalog>(_settings.NpcCatalogPath(Project));
            UnityEngine.TestTools.LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex("no code of another project"));
            Assert.IsFalse(NpcCodegenEditor.Generate(catalog, _settings, CodegenMode.RebindIds));
            Assert.IsFalse(Directory.Exists(CodeFolder));
        }

        [Test]
        public void A_wrong_setting_of_the_NPCs_stops_only_the_NPC_part_of_a_sync()
        {
            _settings.npcCodeNamespace = "Game.class";
            _settings.npcAddressablesGroup = "";
            var issues = SettingsValidator.Validate(_settings);
            Assert.IsTrue(SettingsValidator.HasErrors(issues));
            Assert.IsFalse(SettingsValidator.HasErrorsOutsideNpc(issues), "the dialogues, items and quests are still synced");
            Assert.IsTrue(SettingsValidator.BlocksNpcImport(issues));
            Assert.IsTrue(SettingsValidator.BlocksNpcCode(issues), "a keyword is no part of a namespace");
            _settings.addressablesGroup = "";
            Assert.IsTrue(SettingsValidator.HasErrorsOutsideNpc(SettingsValidator.Validate(_settings)));
        }
    }
}
