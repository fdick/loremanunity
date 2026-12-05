using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Loreman.Dialogues.Editor;
using Loreman.Quests;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace Loreman.Dialogues.Tests
{
    /// <summary>The Quest Monitor: the registry of live quest systems, what the window lists and allows (its model), and the elements it makes of that.</summary>
    public class QuestMonitorTests
    {
        private static readonly Guid Chain = new Guid("30000000-0000-4000-8000-000000000001");
        private static readonly Guid Left = new Guid("30000000-0000-4000-8000-000000000011");
        private static readonly Guid Right = new Guid("30000000-0000-4000-8000-000000000012");
        private static readonly Guid Both = new Guid("30000000-0000-4000-8000-000000000013");
        private static readonly Guid Either = new Guid("30000000-0000-4000-8000-000000000014");

        private QuestTestWorld _world;
        private QuestSystem _quests;
        private QuestMonitorModel _model;
        private DateTime _now;

        [SetUp]
        public void SetUp()
        {
            _world = QuestTestWorld.Create();
            _quests = _world.Quests;
            _now = new DateTime(2026, 12, 5, 10, 0, 0);
            _model = new QuestMonitorModel(() => _now);
            _model.Choose(_quests);
        }

        [TearDown]
        public void TearDown()
        {
            _model.Dispose();
            _world.Dispose();
        }

        private static void Run(Task task) => Assert.IsTrue(task.Wait(TimeSpan.FromSeconds(5)), "the task did not finish");

        private QuestMonitorChain Door => _model.Chains().Single(c => c.Chain.Id == QuestFixture.MainChain);

        private QuestMonitorQuest Row(Guid id) => _model.Chains().SelectMany(c => c.Quests).Single(q => q.Quest.Id == id);

        private IEnumerable<string> Shown() => _model.Chains().SelectMany(c => c.Quests).Select(q => q.Name);

        /// <summary>Two quests side by side, one that waits for both of them and one that waits for either.</summary>
        private static List<FixtureChain> Joins() => new List<FixtureChain>
        {
            new FixtureChain
            {
                Id = Chain, Name = "Joins",
                Quests =
                {
                    new FixtureQuest { Id = new Guid("30000000-0000-4000-8000-000000000010"), Name = "Begin" },
                    new FixtureQuest { Id = Left, Name = "Left", Optional = true },
                    new FixtureQuest { Id = Right, Name = "Right", Optional = true },
                    new FixtureQuest { Id = Both, Name = "Both" },
                    new FixtureQuest { Id = Either, Name = "Either", JoinAny = true },
                },
                Links = { (0, 1, false), (0, 2, false), (1, 3, false), (2, 3, false), (1, 4, false), (2, 4, false) },
            },
        };

        // ── the queries of the system ──

        [Test]
        public void The_quests_and_chains_in_a_state_can_be_asked_for()
        {
            Assert.AreEqual(5, _quests.QuestsIn(QuestState.Locked).Count);
            CollectionAssert.AreEqual(new[] { "The door", "Courier" }, _quests.ChainsIn(QuestChainState.NotStarted).Select(c => c.Name));
            Assert.IsEmpty(_quests.ChainsIn(QuestChainState.Active));

            _quests.StartChain(QuestFixture.MainChain);
            _quests.CompleteQuest(QuestFixture.FindKey);

            CollectionAssert.AreEqual(new[] { "Find the key" }, _quests.QuestsIn(QuestState.Completed).Select(q => q.Name));
            CollectionAssert.AreEqual(new[] { "Open the door" }, _quests.QuestsIn(QuestState.Active).Select(q => q.Name));
            CollectionAssert.AreEqual(new[] { "Feed the cat" }, _quests.QuestsIn(QuestState.Available).Select(q => q.Name));
            CollectionAssert.AreEqual(new[] { "Deliver the letter", "Apologise" }, _quests.QuestsIn(QuestState.Locked).Select(q => q.Name));
            CollectionAssert.AreEqual(new[] { "The door" }, _quests.ChainsIn(QuestChainState.Active).Select(c => c.Name));
            CollectionAssert.AreEqual(new[] { "Courier" }, _quests.ChainsIn(QuestChainState.NotStarted).Select(c => c.Name));
            Assert.IsEmpty(_quests.ChainsIn(QuestChainState.Failed));
        }

        [Test]
        public void Before_the_quests_are_loaded_nothing_is_in_any_state()
        {
            using (var world = QuestTestWorld.Create(initialize: false))
            {
                Assert.IsEmpty(world.Quests.QuestsIn(QuestState.Locked));
                Assert.IsEmpty(world.Quests.ChainsIn(QuestChainState.NotStarted));
            }
        }

        // ── the registry ──

        [Test]
        public void A_system_is_listed_once_from_when_it_is_made_until_it_is_disposed()
        {
            var changes = 0;
            Action count = () => changes++;
            QuestSystemRegistry.Changed += count;
            try
            {
                var world = QuestTestWorld.Create(initialize: false);
                Assert.AreEqual(1, QuestSystemRegistry.All().Count(s => s == world.Quests));
                Assert.AreEqual(1, changes, "made");
                QuestSystemRegistry.Add(world.Quests);
                Assert.AreEqual(1, QuestSystemRegistry.All().Count(s => s == world.Quests), "no duplicates");
                Assert.AreEqual(1, changes);
                Run(world.Quests.InitializeAsync());
                Assert.AreEqual(2, changes, "loaded");
                Assert.AreNotEqual(_quests.RegistryNumber, world.Quests.RegistryNumber);

                world.Dispose();
                Assert.IsFalse(QuestSystemRegistry.All().Contains(world.Quests));
                Assert.AreEqual(3, changes, "disposed");
                world.Quests.Dispose();
                Assert.AreEqual(3, changes);
                Assert.IsTrue(QuestSystemRegistry.All().Contains(_quests), "the others stay");
            }
            finally
            {
                QuestSystemRegistry.Changed -= count;
            }
        }

        [Test]
        public void Clearing_the_registry_forgets_the_systems_and_keeps_the_listeners()
        {
            var changes = 0;
            Action count = () => changes++;
            QuestSystemRegistry.Changed += count;
            try
            {
                QuestSystemRegistry.Clear();
                Assert.IsEmpty(QuestSystemRegistry.All());
                using (var world = QuestTestWorld.Create(initialize: false)) CollectionAssert.AreEqual(new[] { world.Quests }, QuestSystemRegistry.All());
                Assert.AreEqual(3, changes);
            }
            finally
            {
                QuestSystemRegistry.Changed -= count;
            }
        }

        [Test]
        public void A_listener_of_the_registry_that_throws_does_not_break_the_game()
        {
            Action broken = () => throw new InvalidOperationException("monitor broke");
            QuestSystemRegistry.Changed += broken;
            try
            {
                LogAssert.Expect(LogType.Exception, new Regex("monitor broke"));
                var world = QuestTestWorld.Create(initialize: false);
                LogAssert.Expect(LogType.Exception, new Regex("monitor broke"));
                world.Dispose();
            }
            finally
            {
                QuestSystemRegistry.Changed -= broken;
            }
        }

        [Test]
        public void Changing_the_shared_system_is_told()
        {
            LoremanQuests.Release();
            var changes = 0;
            Action count = () => changes++;
            QuestSystemRegistry.Changed += count;
            try
            {
                LoremanQuests.Use(_quests);
                Assert.AreEqual(1, changes);
            }
            finally
            {
                QuestSystemRegistry.Changed -= count;
                LoremanQuests.Release(); // disposes the system of this test; TearDown may dispose it again
            }
        }

        // ── which system ──

        [Test]
        public void The_shared_system_is_shown_first_and_a_picked_one_stays_while_it_lives()
        {
            using (var other = QuestTestWorld.Create())
            using (var model = new QuestMonitorModel())
            {
                var both = new[] { _quests, other.Quests };
                model.Follow(both, null);
                Assert.AreSame(_quests, model.Current);
                model.Follow(both, other.Quests);
                Assert.AreSame(other.Quests, model.Current, "the shared one, once there is one");
                model.Choose(_quests);
                model.Follow(both, other.Quests);
                Assert.AreSame(_quests, model.Current, "picked");
                model.Follow(new[] { other.Quests }, other.Quests);
                Assert.AreSame(other.Quests, model.Current, "the picked one is gone");
                model.Follow(new QuestSystem[0], null);
                Assert.IsNull(model.Current);
            }
        }

        [Test]
        public void A_loaded_system_is_preferred_to_one_that_is_not()
        {
            using (var empty = QuestTestWorld.Create(initialize: false))
            using (var model = new QuestMonitorModel())
            {
                model.Follow(new[] { empty.Quests, _quests }, null);
                Assert.AreSame(_quests, model.Current);
            }
        }

        [Test]
        public void The_status_says_why_there_is_nothing_to_show()
        {
            Assert.AreEqual(QuestMonitorStatus.NotPlaying, _model.Status(false));
            Assert.AreEqual(QuestMonitorStatus.Ready, _model.Status(true));
            _model.Follow(new QuestSystem[0], null);
            Assert.AreEqual(QuestMonitorStatus.NoSystem, _model.Status(true));
            Assert.IsEmpty(_model.Chains());
            Assert.AreEqual(0, _model.Count(QuestState.Locked));

            using (var world = QuestTestWorld.Create(initialize: false))
            {
                _model.Choose(world.Quests);
                Assert.AreEqual(QuestMonitorStatus.NotLoaded, _model.Status(true));
                var gate = new TaskCompletionSource<bool>();
                world.Loader.Gate = gate;
                var failing = world.Quests.InitializeAsync();
                Assert.AreEqual(QuestMonitorStatus.Loading, _model.Status(true));
                world.Loader.Assets.Clear();
                gate.SetResult(true);
                Assert.Throws<AggregateException>(() => failing.Wait(TimeSpan.FromSeconds(5)));
                Assert.AreEqual(QuestMonitorStatus.LoadFailed, _model.Status(true));
                StringAssert.Contains("no such asset", _model.LoadError);
            }
            using (var world = QuestTestWorld.Create(initialize: false))
            {
                world.Loader.Assets.Clear();
                Run(world.Quests.InitializeAsync());
                _model.Choose(world.Quests);
                Assert.AreEqual(QuestMonitorStatus.NoQuests, _model.Status(true));
            }
        }

        [Test]
        public void The_label_of_a_system_says_whose_it_is_and_what_it_holds()
        {
            Assert.AreEqual("Shared (LoremanQuests) - Quest fixture, 2 chain(s)", QuestMonitorModel.Label(_quests, _quests));
            Assert.AreEqual("Quest system #" + _quests.RegistryNumber + " - Quest fixture, 2 chain(s)", QuestMonitorModel.Label(_quests, null));
            using (var world = QuestTestWorld.Create(initialize: false))
                Assert.AreEqual("System #" + world.Quests.RegistryNumber + " of Town - not loaded", QuestMonitorModel.Label(world.Quests, null, "Town"));
        }

        // ── what is listed, and what the buttons may do ──

        [Test]
        public void The_quests_are_listed_by_chain_with_the_states_and_the_progress()
        {
            _quests.StartChain(QuestFixture.MainChain);
            _quests.CompleteQuest(QuestFixture.FindKey);
            var chains = _model.Chains();
            CollectionAssert.AreEqual(new[] { "The door", "Courier" }, chains.Select(c => c.Name));
            Assert.AreEqual(QuestChainState.Active, chains[0].State);
            Assert.AreEqual(QuestChainState.NotStarted, chains[1].State);
            Assert.AreEqual(3, chains[0].Total);
            Assert.AreEqual(1, chains[0].Over);
            CollectionAssert.AreEqual(new[] { "Find the key", "Open the door", "Feed the cat" }, chains[0].Quests.Select(q => q.Name));
            CollectionAssert.AreEqual(new[] { QuestState.Completed, QuestState.Active, QuestState.Available }, chains[0].Quests.Select(q => q.State));
        }

        [Test]
        public void A_button_is_enabled_only_while_its_call_would_change_something()
        {
            Assert.IsTrue(Door.CanStart);
            Assert.IsFalse(Door.CanFail);
            Assert.IsFalse(Door.CanReset);
            Assert.IsFalse(Row(QuestFixture.FindKey).CanStart || Row(QuestFixture.FindKey).CanComplete || Row(QuestFixture.FindKey).CanFail);

            Assert.IsTrue(_model.Run(QuestCommand.StartChain(QuestFixture.MainChain)));
            Assert.IsFalse(Door.CanStart);
            Assert.IsTrue(Door.CanFail);
            Assert.IsTrue(Door.CanReset);
            var key = Row(QuestFixture.FindKey);
            Assert.IsFalse(key.CanStart);
            Assert.IsTrue(key.CanComplete);
            Assert.IsTrue(key.CanFail);

            Assert.IsTrue(_model.Run(QuestCommand.Complete(QuestFixture.FindKey)));
            var cat = Row(QuestFixture.FeedCat);
            Assert.IsTrue(cat.CanStart);
            Assert.IsFalse(cat.CanComplete || cat.CanFail);
            Assert.IsFalse(Row(QuestFixture.FindKey).CanComplete);
            Assert.IsFalse(_model.Run(QuestCommand.Complete(QuestFixture.FindKey)), "a button that is out of date");

            Assert.IsTrue(_model.Run(QuestCommand.FailChain(QuestFixture.MainChain)));
            Assert.IsFalse(Door.CanStart || Door.CanFail);
            Assert.IsTrue(Door.CanReset);
            Assert.IsTrue(_model.Run(QuestCommand.ResetChain(QuestFixture.MainChain)));
            Assert.IsTrue(Door.CanStart);
            Assert.IsFalse(_model.Run(QuestCommand.ResetChain(QuestFixture.MainChain)));
        }

        [Test]
        public void Without_a_system_nothing_can_be_done()
        {
            _model.Follow(new QuestSystem[0], null);
            Assert.IsFalse(_model.Run(QuestCommand.StartChain(QuestFixture.MainChain)));
            Assert.AreEqual(QuestChainState.NotStarted, _quests.StateOfChain(QuestFixture.MainChain));
        }

        [Test]
        public void The_states_filter_the_list_and_do_not_change_the_counts()
        {
            _quests.StartChain(QuestFixture.MainChain);
            Assert.IsFalse(_model.IsFiltering);
            _model.SetShown(QuestState.Locked, false);
            Assert.IsTrue(_model.IsFiltering);
            Assert.IsFalse(_model.IsShown(QuestState.Locked));
            CollectionAssert.AreEqual(new[] { "Find the key" }, Shown());
            CollectionAssert.AreEqual(new[] { "The door" }, _model.Chains().Select(c => c.Name), "a chain with nothing to show is left out");
            Assert.AreEqual(3, Door.Total);
            Assert.AreEqual(4, _model.Count(QuestState.Locked));
            Assert.AreEqual(1, _model.Count(QuestState.Active));
            _model.SetShown(QuestState.Locked, true);
            Assert.AreEqual(5, Shown().Count());
        }

        [Test]
        public void Only_active_overrides_the_states_and_gives_them_back()
        {
            _quests.StartChain(QuestFixture.MainChain);
            _model.SetShown(QuestState.Active, false);
            _model.OnlyActive = true;
            CollectionAssert.AreEqual(new[] { "Find the key" }, Shown());
            _model.OnlyActive = false;
            Assert.IsFalse(Shown().Contains("Find the key"));
        }

        [Test]
        public void The_search_looks_in_the_names_of_the_quests_and_of_their_chains()
        {
            _model.Search = "THE key";
            CollectionAssert.AreEqual(new[] { "Find the key" }, Shown());
            _model.Search = "courier";
            CollectionAssert.AreEqual(new[] { "Deliver the letter", "Apologise" }, Shown());
            _model.Search = "door open";
            CollectionAssert.AreEqual(new[] { "Open the door" }, Shown());
            _model.Search = "banana";
            Assert.IsEmpty(_model.Chains());
            _model.Search = "  ";
            Assert.IsFalse(_model.IsFiltering);
            Assert.AreEqual(5, Shown().Count());
            _model.Search = null;
            Assert.AreEqual(string.Empty, _model.Search);
        }

        [Test]
        public void A_locked_quest_says_what_it_waits_for()
        {
            Assert.AreEqual("waits for: the chain to start", Row(QuestFixture.FindKey).WaitingFor);
            Assert.AreEqual("waits for: Find the key (completed)", Row(QuestFixture.OpenDoor).WaitingFor);
            Assert.AreEqual("waits for: Deliver the letter (failed)", Row(QuestFixture.Apologise).WaitingFor);
            _quests.StartChain(QuestFixture.MainChain);
            Assert.AreEqual(string.Empty, Row(QuestFixture.FindKey).WaitingFor, "active");
            Assert.AreEqual("waits for: Find the key (completed)", Row(QuestFixture.OpenDoor).WaitingFor);
        }

        [Test]
        public void A_quest_with_several_links_waits_for_what_is_still_open()
        {
            using (var world = QuestTestWorld.Create(Joins()))
            {
                _model.Choose(world.Quests);
                world.Quests.StartChain(Chain);
                world.Quests.CompleteQuest(world.Quests.Find("Begin").Id);
                Assert.AreEqual("waits for: Left (completed), Right (completed)", Row(Both).WaitingFor);
                Assert.AreEqual("waits for any of: Left (completed), Right (completed)", Row(Either).WaitingFor);

                world.Quests.FailQuest(Left); // optional: the chain goes on, the way to Both is closed
                Assert.AreEqual(QuestState.Cancelled, Row(Both).State);
                Assert.AreEqual(string.Empty, Row(Both).WaitingFor);
                Assert.AreEqual("waits for: Right (completed)", Row(Either).WaitingFor, "a link that is dead is not waited for");
            }
            using (var world = QuestTestWorld.Create(Joins()))
            {
                _model.Choose(world.Quests);
                world.Quests.StartChain(Chain);
                world.Quests.CompleteQuest(world.Quests.Find("Begin").Id);
                world.Quests.CompleteQuest(Right);
                Assert.AreEqual("waits for: Left (completed)", Row(Both).WaitingFor, "a link that is satisfied is not waited for");
                Assert.AreEqual(QuestState.Active, Row(Either).State);
            }
        }

        // ── what changed ──

        [Test]
        public void The_changes_are_logged_with_the_time_the_newest_first()
        {
            var told = 0;
            _model.Changed += () => told++;
            _quests.StartChain(QuestFixture.MainChain);
            Assert.AreEqual(2, told);
            _now = _now.AddSeconds(5);
            _quests.CompleteQuest(QuestFixture.FindKey);

            Assert.AreEqual("Open the door  [The door]:  Locked → Active", _model.Log[1].Text);
            Assert.AreEqual("Chain The door:  NotStarted → Active", _model.Log.Last(e => e.Text.StartsWith("Chain")).Text);
            Assert.AreEqual(_now, _model.Log[0].Time);
            Assert.AreEqual("10:00:05   " + _model.Log[0].Text, _model.Log[0].ToString());
            Assert.AreEqual(_now.AddSeconds(-5), _model.Log.Last().Time);

            _quests.LoadFromJson(_quests.SaveToJson());
            Assert.AreEqual("A save was loaded", _model.Log[0].Text);

            told = 0;
            _world.Texts.Switch("ru");
            Assert.AreEqual(1, told, "the names are drawn again");
            Assert.AreEqual("Найти ключ", Row(QuestFixture.FindKey).Name);

            _model.ClearLog();
            Assert.IsEmpty(_model.Log);
        }

        [Test]
        public void The_log_keeps_only_the_latest_changes()
        {
            for (var i = 0; i < 20; i++)
            {
                _quests.StartChain(QuestFixture.SideChain);
                _quests.ResetChain(QuestFixture.SideChain);
            }
            Assert.AreEqual(QuestMonitorModel.LogLimit, _model.Log.Count);
            Assert.AreEqual("Chain Courier:  Active → NotStarted", _model.Log[0].Text);
        }

        [Test]
        public void Only_the_shown_system_is_listened_to_and_its_log_is_its_own()
        {
            _quests.StartChain(QuestFixture.MainChain);
            _model.Follow(new QuestSystem[0], null);
            Assert.IsNotEmpty(_model.Log, "kept to be read after the system is gone");
            var told = 0;
            _model.Changed += () => told++;
            _quests.CompleteQuest(QuestFixture.FindKey);
            Assert.AreEqual(0, told);

            using (var other = QuestTestWorld.Create())
            {
                _model.Choose(other.Quests);
                Assert.IsEmpty(_model.Log);
                _model.Dispose();
                other.Quests.StartChain(QuestFixture.MainChain);
                Assert.IsEmpty(_model.Log);
            }
        }

        // ── the window ──

        private static bool IsShown(VisualElement element) => element.style.display.value != DisplayStyle.None;

        private static VisualElement QuestRow(EditorWindow window, Guid id) => window.rootVisualElement.Q("quest-" + id.ToString("D"));

        private static VisualElement ChainRow(EditorWindow window, Guid id) => window.rootVisualElement.Q("chain-" + id.ToString("D"));

        [Test]
        public void Outside_play_mode_the_window_shows_no_live_quests_and_says_to_enter_it()
        {
            var window = ScriptableObject.CreateInstance<QuestMonitorWindow>();
            try
            {
                window.Playing = () => false;
                window.CreateGUI();
                StringAssert.Contains("Enter Play Mode", window.rootVisualElement.Q<HelpBox>("message").text);
                Assert.IsFalse(IsShown(window.rootVisualElement.Q("content")));
                Assert.IsFalse(IsShown(window.rootVisualElement.Q("load")));
                Assert.IsNull(window.Model.Current);
            }
            finally
            {
                Object.DestroyImmediate(window);
            }
        }

        [Test]
        public void The_window_lists_the_quests_with_their_states_and_buttons()
        {
            var window = ScriptableObject.CreateInstance<QuestMonitorWindow>();
            try
            {
                window.Playing = () => true;
                window.CreateGUI();
                window.Model.Choose(_quests);
                window.Refresh();
                Assert.IsTrue(IsShown(window.rootVisualElement.Q("content")));
                Assert.IsFalse(IsShown(window.rootVisualElement.Q("message")));
                Assert.AreEqual("Locked  5", window.rootVisualElement.Q<Button>("count-Locked").text);
                var row = QuestRow(window, QuestFixture.FindKey);
                Assert.AreEqual("Locked", row.Q<Label>("state").text);
                Assert.IsFalse(row.Q<Button>("complete").enabledSelf);
                Assert.IsTrue(ChainRow(window, QuestFixture.MainChain).Q<Button>("start").enabledSelf);
                StringAssert.Contains("(optional, manual)", QuestRow(window, QuestFixture.FeedCat).Q<Label>("name").text);

                _quests.StartChain(QuestFixture.MainChain);
                window.Refresh();
                Assert.AreSame(row, QuestRow(window, QuestFixture.FindKey), "the elements are kept");
                Assert.AreEqual("Active", row.Q<Label>("state").text);
                Assert.IsTrue(row.Q<Button>("complete").enabledSelf);
                Assert.AreEqual("waits for: Find the key (completed)", QuestRow(window, QuestFixture.OpenDoor).Q<Label>("waiting").text);
                StringAssert.Contains("Chain The door", window.rootVisualElement.Q<Label>("log-text").text);

                window.Model.OnlyActive = true;
                window.Refresh();
                Assert.IsNotNull(QuestRow(window, QuestFixture.FindKey));
                Assert.IsNull(QuestRow(window, QuestFixture.OpenDoor));
                Assert.IsNull(ChainRow(window, QuestFixture.SideChain));
                window.Model.OnlyActive = false;
                window.Refresh();
                CollectionAssert.AreEqual(new[] { "quest-" + QuestFixture.FindKey.ToString("D"), "quest-" + QuestFixture.OpenDoor.ToString("D"), "quest-" + QuestFixture.FeedCat.ToString("D") },
                    QuestRow(window, QuestFixture.FindKey).parent.Children().Select(c => c.name), "back in their order");

                window.Playing = () => false;
                window.Follow();
                window.Refresh();
                Assert.IsFalse(IsShown(window.rootVisualElement.Q("content")));
                Assert.IsNull(window.Model.Current);
            }
            finally
            {
                Object.DestroyImmediate(window);
            }
        }

        [Test]
        public void With_several_systems_the_window_offers_a_list_with_labels_that_differ()
        {
            var window = ScriptableObject.CreateInstance<QuestMonitorWindow>();
            using (var other = QuestTestWorld.Create())
            {
                try
                {
                    window.Playing = () => true;
                    window.CreateGUI();
                    window.Model.Choose(other.Quests);
                    window.Refresh();
                    var picker = window.rootVisualElement.Q<DropdownField>("systems");
                    Assert.IsTrue(IsShown(picker));
                    Assert.IsFalse(IsShown(window.rootVisualElement.Q("system")));
                    var mine = QuestMonitorModel.Label(_quests, null);
                    var theirs = QuestMonitorModel.Label(other.Quests, null);
                    CollectionAssert.IsSubsetOf(new[] { mine, theirs }, picker.choices);
                    CollectionAssert.AllItemsAreUnique(picker.choices);
                    Assert.AreEqual(theirs, picker.value);
                }
                finally
                {
                    Object.DestroyImmediate(window);
                }
            }
        }

        [Test]
        public void The_components_that_use_a_system_are_found()
        {
            var holder = new GameObject("Town quests");
            try
            {
                var component = holder.AddComponent<QuestSystemComponent>();
                component.UseSystem(_quests);
                CollectionAssert.AreEqual(new[] { component }, QuestMonitorWindow.ComponentsOf(_quests));
                using (var other = QuestTestWorld.Create(initialize: false)) Assert.IsEmpty(QuestMonitorWindow.ComponentsOf(other.Quests));
            }
            finally
            {
                Object.DestroyImmediate(holder);
            }
        }

        [Test]
        public void The_catalog_asset_of_the_quests_is_found_even_when_a_copy_was_loaded()
        {
            const string path = "Assets/LoremanQuestMonitorTest.asset";
            var asset = Object.Instantiate(_world.Catalog);
            try
            {
                AssetDatabase.CreateAsset(asset, path);
                CollectionAssert.AreEqual(new[] { asset }, QuestMonitorWindow.CatalogAssetsOf(_quests), "the loaded one is not an asset: the asset of its project");
            }
            finally
            {
                AssetDatabase.DeleteAsset(path);
            }
        }
    }
}
