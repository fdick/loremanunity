using System;
using System.Collections.Generic;
using System.Linq;
using Loreman.Dialogues.Editor;
using Loreman.Quests;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace Loreman.Dialogues.Tests
{
    /// <summary>The Quest Monitor before Play Mode: what is found in the scenes, how it is looked up in the catalogs and grouped, and what the window makes of it.</summary>
    public class QuestSceneTests
    {
        private static readonly Guid Unknown = new Guid("99999999-0000-4000-8000-000000000009");

        private QuestTestWorld _world;
        private GameObject _town;
        private readonly List<Object> _made = new List<Object>();

        [SetUp]
        public void SetUp()
        {
            _world = QuestTestWorld.Create(initialize: false);
            _town = new GameObject("Town");
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_town);
            foreach (var made in _made.Where(m => m != null)) Object.DestroyImmediate(made);
            _made.Clear();
            _world.Dispose();
        }

        private GameObject Child(string name, GameObject parent = null)
        {
            var child = new GameObject(name);
            child.transform.SetParent((parent != null ? parent : _town).transform);
            return child;
        }

        private T Add<T>(string name, GameObject parent = null) where T : Component => Child(name, parent).AddComponent<T>();

        private QuestEventTrigger Trigger(string name, QuestCommand command)
        {
            var trigger = Add<QuestEventTrigger>(name);
            trigger.Command = command;
            return trigger;
        }

        private QuestSceneScan Scan() => QuestSceneScanner.Scan(new[] { new QuestSceneRoots("Scene", new[] { _town }) });

        private List<QuestSceneUse> Of(Component component) => Scan().Uses.Where(u => u.Component == component).ToList();

        private QuestCatalogIndex Index(params (string Path, QuestCatalog Catalog)[] catalogs)
        {
            if (catalogs.Length == 0) catalogs = new[] { ("Assets/Town/Quests.asset", _world.Catalog) };
            return QuestCatalogIndex.Build(catalogs, c => key => _world.Texts.GetText(c.ProjectGuid, key));
        }

        private QuestSceneModel Model(Func<QuestCatalogIndex> catalogs = null)
        {
            var model = new QuestSceneModel(Scan, catalogs ?? (() => Index()));
            model.Rescan();
            return model;
        }

        private QuestCatalog Catalog(Guid project, string name, List<FixtureChain> chains)
        {
            var catalog = ScriptableObject.CreateInstance<QuestCatalog>();
            catalog.Populate(project.ToString("D"), name, "hash", "en", QuestFixture.Catalog(chains));
            _made.Add(catalog);
            return catalog;
        }

        private static void SetId(SerializedProperty reference, Guid id) => reference.FindPropertyRelative("id").stringValue = id == Guid.Empty ? string.Empty : id.ToString("D");

        // ── what is found ──

        [Test]
        public void A_trigger_is_found_with_what_it_does_and_how()
        {
            var zone = Add<QuestZoneTrigger>("Gate");
            zone.Command = QuestCommand.Complete(QuestFixture.OpenDoor);
            zone.Once = true;
            var flat = Add<QuestZoneTrigger2D>("Flat");
            flat.Command = QuestCommand.StartChain(QuestFixture.MainChain);
            flat.OnlyWhenActive = false;
            var talk = Add<QuestInteractTrigger>("Cat");
            talk.Command = QuestCommand.StartQuest(QuestFixture.FeedCat);
            talk.RequireRange = true;
            var timer = Add<QuestTimerTrigger>("Letter");
            timer.Command = QuestCommand.Fail(QuestFixture.Deliver);
            timer.Seconds = 12.5f;
            var item = Add<QuestItemTrigger>("Herbs");
            item.Command = QuestCommand.FailChain(QuestFixture.SideChain);
            item.Count = 5;
            var line = Add<QuestDialogueTrigger>("Talk");
            line.Command = QuestCommand.ResetChain(QuestFixture.SideChain);

            var use = Of(zone).Single();
            Assert.AreEqual("Town/Gate", use.Path);
            Assert.AreEqual("QuestZoneTrigger", use.ComponentType);
            Assert.AreEqual("completes on zone enter", use.What);
            Assert.AreEqual(QuestSceneTarget.Quest, use.Kind);
            Assert.AreEqual(QuestFixture.OpenDoor, use.Target);
            CollectionAssert.AreEqual(new[] { "once", "only when active" }, use.Marks);
            Assert.AreEqual("Town/Gate   [QuestZoneTrigger]   completes on zone enter · once · only when active", use.ToString());

            var started = Of(flat).Single();
            Assert.AreEqual("starts chain on 2D zone enter", started.What);
            Assert.AreEqual(QuestSceneTarget.Chain, started.Kind);
            Assert.AreEqual(QuestFixture.MainChain, started.Target);
            Assert.IsEmpty(started.Marks);
            Assert.AreEqual("starts on interaction in range", Of(talk).Single().What);
            Assert.AreEqual("fails after 12.5 s", Of(timer).Single().What);
            Assert.AreEqual("fails chain when the inventory holds 5 of an item", Of(item).Single().What);
            Assert.AreEqual("resets chain when a dialogue ends", Of(line).Single().What);
            Assert.AreEqual("completes when Fire() is called", Of(Trigger("Event", QuestCommand.Complete(QuestFixture.FindKey))).Single().What);
        }

        [Test]
        public void Inactive_objects_and_disabled_components_are_looked_through_and_marked()
        {
            var hidden = Child("Hidden");
            var inside = Add<QuestEventTrigger>("Deeper", Child("Inside", hidden));
            inside.Command = QuestCommand.Complete(QuestFixture.FindKey);
            hidden.SetActive(false);
            var off = Trigger("Off", QuestCommand.Complete(QuestFixture.FindKey));
            off.enabled = false;

            var use = Of(inside).Single();
            Assert.AreEqual("Town/Hidden/Inside/Deeper", use.Path);
            CollectionAssert.AreEqual(new[] { "only when active", "inactive object" }, use.Marks);
            CollectionAssert.AreEqual(new[] { "only when active", "disabled" }, Of(off).Single().Marks);
        }

        [Test]
        public void A_state_listener_listens_to_its_quest_else_to_its_chain()
        {
            var quest = Add<QuestStateListener>("Marker");
            quest.Quest = new QuestReference(QuestFixture.FindKey);
            quest.Chain = new QuestChainReference(QuestFixture.SideChain); // not used while a quest is picked
            var chain = Add<QuestStateListener>("Flag");
            chain.Chain = new QuestChainReference(QuestFixture.SideChain);
            var nothing = Add<QuestStateListener>("Forgotten");

            var use = Of(quest).Single();
            Assert.AreEqual("listens", use.What);
            Assert.AreEqual((QuestSceneTarget.Quest, QuestFixture.FindKey), (use.Kind, use.Target));
            use = Of(chain).Single();
            Assert.AreEqual((QuestSceneTarget.Chain, QuestFixture.SideChain), (use.Kind, use.Target));
            use = Of(nothing).Single();
            Assert.AreEqual((QuestSceneTarget.QuestOrChain, Guid.Empty), (use.Kind, use.Target));
        }

        [Test]
        public void The_chains_a_quest_system_starts_are_found_and_an_empty_entry_too()
        {
            var system = Add<QuestSystemComponent>("Quests");
            Assert.IsEmpty(Of(system), "an empty list is nothing wrong");
            using (var serialized = new SerializedObject(system))
            {
                var list = serialized.FindProperty("startOnReady");
                list.arraySize = 2;
                SetId(list.GetArrayElementAtIndex(0), QuestFixture.MainChain);
                SetId(list.GetArrayElementAtIndex(1), Guid.Empty);
                serialized.ApplyModifiedPropertiesWithoutUndo();
            }
            var uses = Of(system);
            CollectionAssert.AreEqual(new[] { QuestFixture.MainChain, Guid.Empty }, uses.Select(u => u.Target));
            Assert.IsTrue(uses.All(u => u.What == "starts chain when loaded" && u.Kind == QuestSceneTarget.Chain));
        }

        [Test]
        public void The_references_of_the_components_of_the_game_are_found_wherever_they_are_serialized()
        {
            var giver = Add<GameQuestGiver>("Giver");
            giver.Fill(QuestFixture.FindKey, QuestFixture.SideChain, QuestFixture.Deliver);

            var uses = Of(giver);
            CollectionAssert.AreEquivalent(new[]
            {
                "field “Inherited”|Quest|" + QuestFixture.FeedCat,
                "field “Reward”|Quest|" + QuestFixture.FindKey,
                "field “Chains [0]”|Chain|" + QuestFixture.SideChain,
                "field “Chains [1]”|Chain|" + Guid.Empty,
                "field “Steps [0] > Quest”|Quest|" + QuestFixture.Deliver,
                "completes (command in field “On Win”)|Quest|" + QuestFixture.OpenDoor,
                "starts chain (command in field “On Enter”)|Chain|" + QuestFixture.MainChain,
                "field “Property”|Quest|" + QuestFixture.Apologise,
                "field “Anything > Quest”|Quest|" + QuestFixture.FindKey,
            }, uses.Select(u => u.What + "|" + u.Kind + "|" + u.Target));
            Assert.IsTrue(uses.All(u => u.ComponentType == nameof(GameQuestGiver) && u.Path == "Town/Giver"));
            Assert.IsEmpty(Scan().CutShort);
        }

        [Test]
        public void A_trigger_of_the_game_is_told_with_its_command_and_its_own_fields()
        {
            var lever = Add<GameLeverTrigger>("Lever");
            lever.Command = QuestCommand.Complete(QuestFixture.OpenDoor);
            lever.Also = new QuestReference(QuestFixture.FeedCat);

            CollectionAssert.AreEqual(new[] { "completes when its script fires it", "field “Also”" }, Of(lever).Select(u => u.What));
        }

        [Test]
        public void Components_that_refer_to_nothing_are_not_listed()
        {
            Add<GamePlain>("Plain");
            Add<DialoguePlayer>("Player");
            Child("Empty");
            Assert.IsEmpty(Scan().Uses);
        }

        [Test]
        public void A_huge_list_is_looked_through_only_so_far_and_that_is_said()
        {
            var giver = Add<GameQuestGiver>("Giver");
            giver.Many(QuestSceneScanner.ValueBudget * 2);

            var scan = Scan();
            Assert.Less(scan.Uses.Count, QuestSceneScanner.ValueBudget);
            CollectionAssert.AreEqual(new Component[] { giver }, scan.CutShort);
            var model = Model();
            var problem = model.Problems.Single(p => p.Kind == QuestSceneProblemKind.CutShort);
            StringAssert.Contains("Giver [GameQuestGiver]", problem.Message);
            Assert.AreSame(giver, problem.Component);
        }

        [Test]
        public void Managed_references_that_go_in_a_circle_are_looked_at_once()
        {
            var giver = Add<GameQuestGiver>("Giver");
            giver.Circle(QuestFixture.FindKey);

            Assert.AreEqual(1, Of(giver).Count(u => u.Target == QuestFixture.FindKey));
        }

        // ── the catalogs ──

        [Test]
        public void The_names_come_from_the_catalog_in_the_language_of_the_project()
        {
            var index = Index();
            Assert.AreEqual(1, index.CatalogCount);
            Assert.IsTrue(index.TryGetChain(QuestFixture.MainChain, out var chain));
            Assert.AreEqual("The door", chain.Name);
            Assert.AreEqual("Get inside.", chain.Description);
            Assert.AreEqual(string.Empty, chain.Project, "one catalog needs no project name");
            CollectionAssert.AreEqual(new[] { "Find the key", "Open the door", "Feed the cat" }, chain.Quests.Select(q => q.Name));
            Assert.IsTrue(chain.Quests[2].IsOptional && chain.Quests[2].IsManual);
            Assert.IsTrue(index.TryGetChainOfQuest(QuestFixture.Apologise, out var courier));
            Assert.AreEqual("Courier", courier.Name);
            Assert.IsFalse(index.TryGetChain(QuestFixture.FindKey, out _), "a quest is not a chain");
        }

        [Test]
        public void With_several_catalogs_the_chains_are_told_apart_by_their_project()
        {
            var other = Catalog(new Guid("ffffffff-1111-4222-8333-444455556666"), "Second", new List<FixtureChain>
            {
                new FixtureChain { Id = new Guid("40000000-0000-4000-8000-000000000001"), Name = "", Quests = { new FixtureQuest { Id = new Guid("40000000-0000-4000-8000-000000000011") } } },
            });
            var index = Index(("Assets/B.asset", other), ("Assets/A.asset", _world.Catalog));

            Assert.AreEqual(2, index.CatalogCount);
            CollectionAssert.AreEqual(new[] { "Quest fixture", "Quest fixture", "Second" }, index.Chains.Select(c => c.Project), "in the order the game loads them");
            Assert.AreEqual("(unnamed)", index.Chains[2].Name);
            Assert.AreEqual("(unnamed)", index.Chains[2].Quests[0].Name);
            Assert.IsTrue(index.Chains.All(c => c.Catalogs.Count == 1));
        }

        [Test]
        public void A_chain_that_two_catalogs_have_is_listed_once_and_called_ambiguous()
        {
            var copy = Catalog(QuestFixture.Project, "Quest fixture", QuestFixture.Chains());
            var trigger = Trigger("Key", QuestCommand.Complete(QuestFixture.FindKey));
            var model = Model(() => Index(("Assets/B.asset", copy), ("Assets/A.asset", _world.Catalog)));

            var chain = model.Chains().Single();
            Assert.IsTrue(chain.IsAmbiguous);
            CollectionAssert.AreEqual(new[] { "Assets/A.asset", "Assets/B.asset" }, chain.Chain.Catalogs);
            StringAssert.Contains("Quest fixture - Assets/A.asset", chain.Chain.Project, "two catalogs with one project name are told apart by their place");
            var quest = chain.Quests.Single();
            Assert.IsTrue(quest.IsAmbiguous);
            Assert.AreSame(trigger, quest.Uses.Single().Component);
            var problems = model.Problems.Where(p => p.Kind == QuestSceneProblemKind.Ambiguous).ToList();
            Assert.AreEqual(2, problems.Count, "one for each chain, none for each of its quests");
            StringAssert.Contains("“The door” is in 2 quest catalogs (Assets/A.asset, Assets/B.asset)", problems[0].Message);
            model.ShowUnwired = true;
            Assert.AreEqual(5, model.Chains().Sum(c => c.Quests.Count), "the copy adds nothing");
        }

        [Test]
        public void A_quest_that_two_catalogs_have_in_different_chains_is_called_ambiguous_and_its_uses_are_told_once()
        {
            var other = Catalog(new Guid("ffffffff-1111-4222-8333-444455556666"), "Second", new List<FixtureChain>
            {
                new FixtureChain { Id = new Guid("40000000-0000-4000-8000-000000000001"), Name = "Copied", Quests = { new FixtureQuest { Id = QuestFixture.FindKey, Name = "Find it" } } },
            });
            Trigger("Key", QuestCommand.Complete(QuestFixture.FindKey));
            var model = Model(() => Index(("Assets/A.asset", _world.Catalog), ("Assets/B.asset", other)));

            StringAssert.Contains("the quest “Find the key” is in 2 quest catalogs", model.Problems.Single().Message);
            Assert.AreEqual("The door", model.Chains().Single().Chain.Name);
            model.ShowUnwired = true;
            var second = model.Chains().Single(c => c.Chain.Id == new Guid("40000000-0000-4000-8000-000000000001")).Quests.Single();
            Assert.IsTrue(second.IsAmbiguous);
            Assert.IsFalse(second.IsWired);
        }

        [Test]
        public void A_damaged_catalog_is_a_problem_and_the_others_are_still_read()
        {
            var damaged = ScriptableObject.CreateInstance<QuestCatalog>();
            damaged.Populate(Guid.NewGuid().ToString("D"), "Broken", "hash", "en", new byte[] { 1, 2, 3 });
            _made.Add(damaged);
            var model = Model(() => Index(("Assets/Broken.asset", damaged), ("Assets/A.asset", _world.Catalog)));

            var problem = model.Problems.Single();
            Assert.AreEqual(QuestSceneProblemKind.Catalog, problem.Kind);
            StringAssert.Contains("Assets/Broken.asset", problem.Message);
            model.ShowUnwired = true;
            Assert.AreEqual(2, model.Chains().Count);
        }

        // ── what is listed ──

        [Test]
        public void The_uses_are_grouped_by_chain_and_quest_in_the_order_of_the_catalog()
        {
            var late = Trigger("Late", QuestCommand.Complete(QuestFixture.OpenDoor));
            var apology = Trigger("Apology", QuestCommand.Complete(QuestFixture.Apologise));
            var early = Trigger("Early", QuestCommand.Complete(QuestFixture.FindKey));
            var watcher = Add<QuestStateListener>("Watcher");
            watcher.Quest = new QuestReference(QuestFixture.FindKey);
            var start = Trigger("Start", QuestCommand.StartChain(QuestFixture.MainChain));

            var model = Model();

            Assert.IsEmpty(model.Problems);
            var chains = model.Chains();
            CollectionAssert.AreEqual(new[] { "The door", "Courier" }, chains.Select(c => c.Chain.Name));
            CollectionAssert.AreEqual(new[] { start }, chains[0].Uses.Select(u => u.Component));
            CollectionAssert.AreEqual(new[] { "Find the key", "Open the door" }, chains[0].Quests.Select(q => q.Quest.Name));
            CollectionAssert.AreEqual(new Component[] { early, watcher }, chains[0].Quests[0].Uses.Select(u => u.Component));
            CollectionAssert.AreEqual(new Component[] { late }, chains[0].Quests[1].Uses.Select(u => u.Component));
            Assert.IsEmpty(chains[1].Uses);
            CollectionAssert.AreEqual(new Component[] { apology }, chains[1].Quests.Single().Uses.Select(u => u.Component));
            Assert.AreEqual("3 of 5 quest(s) wired in the open scene(s)", model.Summary());
            Assert.AreEqual(string.Empty, model.Nothing());
        }

        [Test]
        public void What_nothing_refers_to_is_listed_only_when_asked_for()
        {
            Trigger("Start", QuestCommand.StartChain(QuestFixture.MainChain));
            var model = Model();

            var chain = model.Chains().Single();
            Assert.AreEqual("The door", chain.Chain.Name, "wired by the chain alone");
            Assert.IsEmpty(chain.Quests);

            model.ShowUnwired = true;
            var all = model.Chains();
            Assert.AreEqual(2, all.Count);
            Assert.AreEqual(5, all.Sum(c => c.Quests.Count));
            Assert.IsTrue(all.SelectMany(c => c.Quests).All(q => !q.IsWired));
        }

        [Test]
        public void A_scene_that_refers_to_nothing_says_so()
        {
            var model = Model();
            Assert.IsEmpty(model.Chains());
            Assert.AreEqual("Nothing in the open scene(s) refers to a quest of the catalogs.", model.Nothing());
        }

        [Test]
        public void Empty_and_stale_references_are_problems_and_not_listed_under_a_chain()
        {
            var empty = Trigger("Empty", QuestCommand.Complete(Guid.Empty));
            var stale = Trigger("Stale", QuestCommand.Complete(Unknown));
            var wrongKind = Trigger("Wrong", QuestCommand.StartChain(QuestFixture.FindKey));
            var forgotten = Add<QuestStateListener>("Forgotten");

            var model = Model();

            Assert.IsEmpty(model.Chains());
            Assert.AreEqual(4, model.Problems.Count);
            var by = model.Problems.ToDictionary(p => p.Component);
            Assert.AreEqual(QuestSceneProblemKind.Empty, by[empty].Kind);
            Assert.AreEqual("Empty reference: no quest picked.", by[empty].Message);
            Assert.AreEqual("Empty reference: no quest or chain picked.", by[forgotten].Message);
            Assert.AreEqual(QuestSceneProblemKind.Stale, by[stale].Kind);
            StringAssert.Contains("The quest id " + Unknown.ToString("D") + " is not in any quest catalog", by[stale].Message);
            StringAssert.Contains("The quest chain id " + QuestFixture.FindKey.ToString("D"), by[wrongKind].Message);
            StringAssert.StartsWith("Town/Stale   [QuestEventTrigger]", by[stale].ToString());
        }

        [Test]
        public void Without_a_catalog_every_reference_is_unknown_and_the_reason_is_said()
        {
            Trigger("Key", QuestCommand.Complete(QuestFixture.FindKey));
            var model = Model(() => QuestCatalogIndex.Build(new (string, QuestCatalog)[0], c => key => string.Empty));

            StringAssert.Contains("there is no quest catalog in the project", model.Problems.Single().Message);
            StringAssert.Contains("There is no quest catalog", model.Nothing());
        }

        [Test]
        public void The_catalogs_are_read_again_only_when_the_assets_changed()
        {
            var read = 0;
            var model = Model(() =>
            {
                read++;
                return Index();
            });
            model.Invalidate();
            Assert.IsFalse(model.IsCurrent);
            model.Rescan();
            Assert.IsTrue(model.IsCurrent);
            Assert.AreEqual(1, read);
            model.InvalidateCatalogs();
            Assert.IsFalse(model.IsCurrent);
            model.Rescan();
            Assert.AreEqual(2, read);
        }

        // ── the window ──

        private static bool IsShown(VisualElement element) => element.style.display.value != DisplayStyle.None;

        private void WithWindow(Action<QuestMonitorWindow, Func<int>> test, Func<bool> playing = null)
        {
            var window = ScriptableObject.CreateInstance<QuestMonitorWindow>();
            try
            {
                var scans = 0;
                window.Playing = playing ?? (() => false);
                window.SceneModel = new QuestSceneModel(() =>
                {
                    scans++;
                    return Scan();
                }, () => Index());
                window.CreateGUI();
                test(window, () => scans);
            }
            finally
            {
                Object.DestroyImmediate(window);
            }
        }

        private static VisualElement Quest(EditorWindow window, Guid id) => window.rootVisualElement.Q("scene-quest-" + id.ToString("D"));

        [Test]
        public void Before_play_mode_the_window_lists_what_the_scene_wires()
        {
            Trigger("Key", QuestCommand.Complete(QuestFixture.FindKey));
            Trigger("Stale", QuestCommand.Complete(Unknown));
            WithWindow((window, scans) =>
            {
                var root = window.rootVisualElement;
                Assert.IsTrue(IsShown(root.Q("scene")));
                Assert.IsFalse(IsShown(root.Q("content")));
                Assert.AreEqual(1, scans());
                var chain = root.Q<Foldout>("scene-chain-" + QuestFixture.MainChain.ToString("D"));
                Assert.AreEqual("The door", chain.text);
                var quest = Quest(window, QuestFixture.FindKey);
                Assert.AreEqual("Find the key", quest.Q<Label>("name").text);
                Assert.AreEqual("Town/Key   [QuestEventTrigger]   completes when Fire() is called · only when active", quest.Q<Button>("use").text);
                Assert.IsNull(Quest(window, QuestFixture.OpenDoor));
                Assert.AreEqual("Problems (1)", root.Q<Label>("scene-problems-title").text);
                StringAssert.Contains("Town/Stale", root.Q<Button>("problem-Stale").text);
                Assert.IsFalse(IsShown(root.Q("scene-nothing")));

                window.SetShowUnwired(true);
                StringAssert.EndsWith("not wired in this scene", Quest(window, QuestFixture.OpenDoor).Q<Label>("name").text);
                Assert.IsNotNull(Quest(window, QuestFixture.Deliver));
                Assert.IsTrue(root.Q<Toggle>("show-unwired").value);
                Assert.AreEqual(1, scans(), "showing more needs no new look");

                Trigger("Door", QuestCommand.Complete(QuestFixture.OpenDoor));
                window.ScanNow();
                Assert.IsNotNull(Quest(window, QuestFixture.OpenDoor).Q<Button>("use"));
                Assert.AreEqual(2, scans());
            });
        }

        [Test]
        public void A_row_of_the_list_selects_its_object()
        {
            var trigger = Trigger("Key", QuestCommand.Complete(QuestFixture.FindKey));
            var before = Selection.objects;
            try
            {
                WithWindow((window, scans) =>
                {
                    window.SelectObject(trigger);
                    Assert.AreSame(trigger.gameObject, Selection.activeGameObject);
                    var gone = Trigger("Gone", QuestCommand.Complete(QuestFixture.FindKey));
                    Object.DestroyImmediate(gone.gameObject);
                    window.SelectObject(gone);
                    Assert.AreSame(trigger.gameObject, Selection.activeGameObject, "a destroyed object selects nothing");
                    Assert.IsFalse(window.SceneModel.IsCurrent);
                });
            }
            finally
            {
                Selection.objects = before;
            }
        }

        [Test]
        public void In_play_mode_the_scene_is_not_looked_through()
        {
            var playing = true;
            WithWindow((window, scans) =>
            {
                window.RequestScan();
                window.ScanNow();
                window.Refresh();
                Assert.AreEqual(0, scans());
                Assert.IsFalse(IsShown(window.rootVisualElement.Q("scene")));

                playing = false;
                window.Follow();
                window.Refresh();
                Assert.AreEqual(1, scans(), "back in edit mode");
                window.Refresh();
                Assert.AreEqual(1, scans(), "drawing alone looks at nothing");
            }, () => playing);
        }

        [Test]
        public void An_import_makes_the_list_out_of_date()
        {
            const string path = "Assets/LoremanQuestSceneImportTest.txt";
            WithWindow((window, scans) =>
            {
                Assert.IsTrue(window.SceneModel.IsCurrent);
                try
                {
                    System.IO.File.WriteAllText(path, "x");
                    AssetDatabase.ImportAsset(path);
                    Assert.IsFalse(window.SceneModel.IsCurrent);
                }
                finally
                {
                    AssetDatabase.DeleteAsset(path);
                }
            });
        }

        [Test]
        public void The_monitor_is_in_the_tools_menu_with_the_rest_of_the_package()
        {
            var open = Resources.FindObjectsOfTypeAll<QuestMonitorWindow>();
            if (open.Length > 0) Assert.Ignore("The Quest Monitor is open: this test would close it.");
            // without a display (a build machine) Unity opens the window but complains that it cannot draw it
            var ignored = LogAssert.ignoreFailingMessages;
            LogAssert.ignoreFailingMessages = ignored || SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null;
            try
            {
                Assert.IsTrue(EditorApplication.ExecuteMenuItem("Tools/Loreman/Quest Monitor"));
                Resources.FindObjectsOfTypeAll<QuestMonitorWindow>().Single().Close();
            }
            finally
            {
                LogAssert.ignoreFailingMessages = ignored;
            }
        }
    }

    /// <summary>Scenes and prefabs, as the editor has them open.</summary>
    public class QuestSceneOpenPlacesTests
    {
        private const string Folder = "Assets/LoremanQuestSceneTests";
        private SceneSetup[] _setup;

        [SetUp]
        public void SetUp()
        {
            for (var i = 0; i < SceneManager.sceneCount; i++)
                if (SceneManager.GetSceneAt(i).isDirty && !Application.isBatchMode) Assert.Ignore("An open scene has unsaved changes; these tests open other scenes.");
            _setup = EditorSceneManager.GetSceneManagerSetup();
            AssetDatabase.DeleteAsset(Folder);
            AssetDatabase.CreateFolder("Assets", "LoremanQuestSceneTests");
        }

        [TearDown]
        public void TearDown()
        {
            StageUtility.GoToMainStage();
            if (_setup.Any(s => s.isLoaded && !string.IsNullOrEmpty(s.path))) EditorSceneManager.RestoreSceneManagerSetup(_setup);
            else EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            AssetDatabase.DeleteAsset(Folder);
        }

        private static GameObject Trigger(string name, Guid quest)
        {
            var go = new GameObject(name);
            go.AddComponent<QuestEventTrigger>().Command = QuestCommand.Complete(quest);
            return go;
        }

        private static List<string> Paths() => QuestSceneScanner.Scan().Uses.Select(u => u.Path).ToList();

        [Test]
        public void Every_open_scene_is_looked_through_and_the_prefab_that_is_edited()
        {
            // a prefab with a prefab inside
            var inner = Trigger("Inner", QuestFixture.FindKey);
            var innerPrefab = PrefabUtility.SaveAsPrefabAsset(inner, Folder + "/Inner.prefab");
            Object.DestroyImmediate(inner);
            var outer = new GameObject("Outer");
            ((GameObject)PrefabUtility.InstantiatePrefab(innerPrefab)).transform.SetParent(outer.transform);
            var outerPrefab = PrefabUtility.SaveAsPrefabAsset(outer, Folder + "/Outer.prefab");
            Object.DestroyImmediate(outer);

            var first = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            PrefabUtility.InstantiatePrefab(outerPrefab);
            Assert.IsTrue(EditorSceneManager.SaveScene(first, Folder + "/First.unity"));
            CollectionAssert.AreEqual(new[] { "Outer/Inner" }, Paths(), "one scene needs no name before the path");

            var second = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            SceneManager.SetActiveScene(second);
            Trigger("Other", QuestFixture.OpenDoor);
            Assert.IsTrue(EditorSceneManager.SaveScene(second, Folder + "/Second.unity"));
            CollectionAssert.AreEqual(new[] { "First: Outer/Inner", "Second: Other" }, Paths());

            EditorSceneManager.CloseScene(second, false);
            CollectionAssert.AreEqual(new[] { "Outer/Inner" }, Paths(), "a scene that is not loaded has nothing to look at");

            Assert.IsNotNull(PrefabStageUtility.OpenPrefab(Folder + "/Inner.prefab"));
            CollectionAssert.AreEqual(new[] { "Outer/Inner", "Prefab Inner: Inner" }, Paths());
        }

        [Test]
        public void Opening_saving_and_closing_a_scene_make_the_list_of_the_window_out_of_date()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            Assert.IsTrue(EditorSceneManager.SaveScene(scene, Folder + "/First.unity"));
            var window = ScriptableObject.CreateInstance<QuestMonitorWindow>();
            try
            {
                window.Playing = () => false;
                window.SceneModel = new QuestSceneModel(() => new QuestSceneScan(), () => QuestCatalogIndex.Build(new (string, QuestCatalog)[0], c => key => string.Empty));
                window.CreateGUI();

                void Expect(string what, Action action)
                {
                    window.SceneModel.Rescan();
                    action();
                    Assert.IsFalse(window.SceneModel.IsCurrent, what);
                }

                Expect("saved", () => EditorSceneManager.SaveScene(SceneManager.GetActiveScene()));
                Scene added = default;
                Expect("opened or made", () => added = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive));
                Expect("closed", () => EditorSceneManager.CloseScene(added, true));
                Expect("opened", () => EditorSceneManager.OpenScene(Folder + "/First.unity", OpenSceneMode.Single));
            }
            finally
            {
                Object.DestroyImmediate(window);
            }
        }
    }

    // ── components as a game would write them ──

    [Serializable]
    public class GameStep
    {
        public string title;
        public QuestReference quest;
    }

    public interface IGameReward { }

    [Serializable]
    public class GameQuestReward : IGameReward
    {
        public QuestReference quest;
        [SerializeReference] public IGameReward next;
    }

    public abstract class GameQuestBase : MonoBehaviour
    {
        [SerializeField] private QuestReference inherited;

        protected void FillBase(Guid id) => inherited = new QuestReference(id);
    }

    public class GameQuestGiver : GameQuestBase
    {
        public QuestReference reward;
        [SerializeField] private List<QuestChainReference> chains = new List<QuestChainReference>();
        [SerializeField] private GameStep[] steps = new GameStep[0];
        [SerializeField] private QuestCommand onWin;
        [SerializeField] private QuestCommand onEnter;
        [field: SerializeField] public QuestReference Property { get; private set; }
        [SerializeReference] private IGameReward anything;
        [SerializeReference] private IGameReward nothing;
        [SerializeField] private float[] numbers = new float[10000];
        [NonSerialized] public QuestReference NotSaved;
        public static QuestReference Shared;
        private QuestReference _private;

        public void Fill(Guid quest, Guid chain, Guid step)
        {
            FillBase(QuestFixture.FeedCat);
            reward = new QuestReference(quest);
            chains = new List<QuestChainReference> { new QuestChainReference(chain), default };
            steps = new[] { new GameStep { title = "one", quest = new QuestReference(step) } };
            onWin = QuestCommand.Complete(QuestFixture.OpenDoor);
            onEnter = QuestCommand.StartChain(QuestFixture.MainChain);
            Property = new QuestReference(QuestFixture.Apologise);
            anything = new GameQuestReward { quest = new QuestReference(quest) };
            NotSaved = _private = new QuestReference(quest);
        }

        public void Many(int count) => chains = Enumerable.Repeat(new QuestChainReference(QuestFixture.MainChain), count).ToList();

        public void Circle(Guid quest)
        {
            var loop = new GameQuestReward { quest = new QuestReference(quest) };
            loop.next = loop;
            anything = loop;
        }
    }

    public class GameLeverTrigger : QuestTrigger
    {
        [SerializeField] private QuestReference also;

        public QuestReference Also
        {
            set => also = value;
        }
    }

    public class GamePlain : MonoBehaviour
    {
        public int number;
        public GameObject target;
        public List<Vector3> points = new List<Vector3>();
    }
}
