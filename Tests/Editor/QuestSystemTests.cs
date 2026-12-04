using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Loreman.Quests;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Loreman.Dialogues.Tests
{
    /// <summary>The class a game talks to, the shared one and the scene component, with the quests of the fixture build and no Addressables.</summary>
    public class QuestSystemTests
    {
        private readonly List<Object> _made = new List<Object>();
        private QuestTestWorld _world;
        private QuestSystem _quests;

        [SetUp]
        public void SetUp()
        {
            _world = QuestTestWorld.Create();
            _quests = _world.Quests;
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var o in _made) Object.DestroyImmediate(o);
            _made.Clear();
            _world.Dispose();
        }

        private static void Run(Task task) => Assert.IsTrue(task.Wait(TimeSpan.FromSeconds(5)), "the task did not finish");

        [Test]
        public void The_chains_and_quests_of_the_build_are_known_with_their_words_and_their_links()
        {
            Assert.IsTrue(_quests.IsReady);
            Assert.AreEqual(2, _quests.Chains.Count);
            Assert.AreEqual(5, _quests.Quests.Count);

            var door = _quests.GetChain(QuestFixture.MainChain);
            Assert.AreEqual("The door", door.Name);
            Assert.AreEqual("Get inside.", door.Description);
            Assert.AreEqual(QuestFixture.Project, door.ProjectId);
            Assert.AreEqual(3, door.Quests.Count);

            var key = _quests.Get(QuestFixture.FindKey);
            Assert.AreEqual("Find the key", key.Name);
            Assert.AreEqual("It is under a stone.\nProbably.", key.Description);
            Assert.AreEqual("if: has_map", key.Note);
            Assert.AreSame(door, key.Chain);
            Assert.IsEmpty(key.Predecessors);
            CollectionAssert.AreEqual(new[] { "Open the door", "Feed the cat" }, key.Successors.Select(c => c.Quest.Name));

            var cat = _quests.Get(QuestFixture.FeedCat);
            Assert.IsTrue(cat.IsOptional);
            Assert.AreEqual(QuestStartMode.Manual, cat.Start);
            Assert.AreSame(key, cat.Predecessors.Single().Quest);

            var apology = _quests.Get(QuestFixture.Apologise);
            Assert.AreEqual(QuestLinkWhen.Failed, apology.Predecessors.Single().When);
            Assert.AreEqual("", apology.Description);
            Assert.AreEqual("", _quests.GetChain(QuestFixture.SideChain).Description);
        }

        [Test]
        public void A_quest_is_found_by_id_by_reference_and_by_name_in_any_case()
        {
            var key = _quests.Find("  FIND THE KEY ");
            Assert.IsNotNull(key);
            Assert.AreSame(key, _quests.Get(QuestFixture.FindKey));
            Assert.AreSame(key, _quests.Get(new QuestReference(QuestFixture.FindKey)));
            Assert.AreSame(key, _quests.Get((QuestReference)key));
            var door = _quests.FindChain("the door");
            Assert.AreSame(door, _quests.Get(new QuestChainReference(QuestFixture.MainChain)));
            Assert.AreSame(door, _quests.Get((QuestChainReference)door));
            Assert.IsNull(_quests.Find("Banana"));
            Assert.IsNull(_quests.Find(""));
            Assert.IsNull(_quests.FindChain(null));
            Assert.IsFalse(_quests.TryGet(Guid.NewGuid(), out _));
            Assert.IsFalse(_quests.TryGetChain(QuestFixture.FindKey, out _));
            Assert.Throws<KeyNotFoundException>(() => _quests.Get(Guid.NewGuid()));
            Assert.Throws<KeyNotFoundException>(() => _quests.GetChain(Guid.NewGuid()));
        }

        [Test]
        public void The_actions_change_the_states_and_the_events_give_the_quests()
        {
            var log = new List<string>();
            _quests.QuestChanged += c => log.Add(c.Quest.Name + " " + c.State);
            _quests.ChainChanged += c => log.Add(c.Chain.Name + " " + c.State);

            Assert.IsTrue(_quests.StartChain(new QuestChainReference(QuestFixture.MainChain)));
            Assert.AreEqual(QuestChainState.Active, _quests.StateOf(new QuestChainReference(QuestFixture.MainChain)));
            Assert.AreEqual(QuestState.Active, _quests.StateOf(new QuestReference(QuestFixture.FindKey)));
            CollectionAssert.AreEqual(new[] { "Find the key" }, _quests.ActiveQuests.Select(q => q.Name));
            Assert.IsTrue(_quests.CompleteQuest(QuestFixture.FindKey));
            Assert.AreEqual(QuestState.Available, _quests.StateOf(_quests.Get(QuestFixture.FeedCat)));
            Assert.IsTrue(_quests.StartQuest(QuestFixture.FeedCat));
            Assert.IsTrue(_quests.FailQuest(QuestFixture.FeedCat));
            Assert.IsTrue(_quests.CompleteQuest(QuestFixture.OpenDoor));
            Assert.AreEqual(QuestChainState.Completed, _quests.StateOf(_quests.GetChain(QuestFixture.MainChain)));
            Assert.IsEmpty(_quests.ActiveQuests);
            CollectionAssert.AreEqual(new[]
            {
                "The door Active", "Find the key Active", "Find the key Completed", "Open the door Active", "Feed the cat Available",
                "Feed the cat Active", "Feed the cat Failed", "Open the door Completed", "The door Completed",
            }, log);

            _quests.ResetChain(QuestFixture.MainChain);
            Assert.AreEqual(QuestChainState.NotStarted, _quests.StateOfChain(QuestFixture.MainChain));
            Assert.IsTrue(_quests.StartChain(QuestFixture.SideChain));
            Assert.IsTrue(_quests.FailChain(QuestFixture.SideChain));
        }

        [Test]
        public void A_handler_that_throws_is_logged_and_keeps_nobody_from_hearing()
        {
            var heard = 0;
            _quests.ChainChanged += _ => throw new InvalidOperationException("screen broke");
            _quests.ChainChanged += _ => heard++;
            LogAssert.Expect(LogType.Exception, new Regex("screen broke"));
            Assert.IsTrue(_quests.StartChain(QuestFixture.MainChain));
            Assert.AreEqual(1, heard);
        }

        [Test]
        public void The_names_follow_the_language_and_fall_back_to_the_language_of_the_project()
        {
            var changed = 0;
            _quests.TextsChanged += () => changed++;
            var key = _quests.Get(QuestFixture.FindKey);
            _world.Texts.Switch("ru");
            Assert.AreEqual(1, changed);
            Assert.AreEqual("Найти ключ", key.Name);
            Assert.AreEqual("Дверь", key.Chain.Name);
            Assert.AreEqual("Open the door", _quests.Get(QuestFixture.OpenDoor).Name);
            Assert.AreSame(key, _quests.Find("найти ключ"));
        }

        [Test]
        public void Before_the_quests_are_loaded_actions_return_false_and_saving_is_an_error()
        {
            using (var world = QuestTestWorld.Create(initialize: false))
            {
                var quests = world.Quests;
                Assert.IsFalse(quests.IsReady);
                Assert.IsEmpty(quests.Chains);
                Assert.IsFalse(quests.StartChain(QuestFixture.MainChain));
                Assert.IsFalse(quests.CompleteQuest(QuestFixture.FindKey));
                quests.ResetChain(QuestFixture.MainChain);
                Assert.AreEqual(QuestState.Locked, quests.StateOf(QuestFixture.FindKey));
                Assert.AreEqual(QuestChainState.NotStarted, quests.StateOfChain(QuestFixture.MainChain));
                Assert.Throws<InvalidOperationException>(() => quests.Save());
                Assert.Throws<InvalidOperationException>(() => quests.LoadFromJson("{}"));
                var error = Assert.Throws<KeyNotFoundException>(() => quests.Get(QuestFixture.FindKey));
                StringAssert.Contains("not loaded yet", error.Message);
                var first = quests.InitializeAsync();
                Run(first);
                Assert.AreSame(first, quests.InitializeAsync());
            }
        }

        [Test]
        public void A_load_that_failed_can_be_tried_again()
        {
            using (var world = QuestTestWorld.Create(initialize: false))
            {
                var gate = new TaskCompletionSource<bool>();
                world.Loader.Gate = gate;
                var failing = world.Quests.InitializeAsync();
                world.Loader.Assets.Clear(); // the catalog is listed, and gone by the time it is loaded
                gate.SetResult(true);
                Assert.Throws<AggregateException>(() => failing.Wait(TimeSpan.FromSeconds(5)));
                Assert.IsFalse(world.Quests.IsReady);
                world.Loader.Gate = null;
                world.Loader.Assets[world.Address] = world.Catalog;
                Run(world.Quests.InitializeAsync());
                Assert.IsTrue(world.Quests.IsReady);
                Assert.AreEqual(2, world.Quests.Chains.Count);
            }
        }

        [Test]
        public void A_project_without_quest_catalogs_gives_an_empty_system()
        {
            using (var world = QuestTestWorld.Create(initialize: false))
            {
                world.Loader.Assets.Clear();
                Run(world.Quests.InitializeAsync());
                Assert.IsTrue(world.Quests.IsReady);
                Assert.IsEmpty(world.Quests.Quests);
            }
        }

        [Test]
        public void A_save_as_json_moves_the_state_to_another_system()
        {
            _quests.StartChain(QuestFixture.MainChain);
            _quests.CompleteQuest(QuestFixture.FindKey);
            var json = _quests.SaveToJson();
            using (var world = QuestTestWorld.Create())
            {
                var restored = 0;
                world.Quests.Restored += () => restored++;
                world.Quests.LoadFromJson(json);
                Assert.AreEqual(1, restored);
                Assert.AreEqual(QuestState.Completed, world.Quests.StateOf(QuestFixture.FindKey));
                Assert.AreEqual(QuestState.Active, world.Quests.StateOf(QuestFixture.OpenDoor));
                Assert.AreEqual(QuestState.Available, world.Quests.StateOf(QuestFixture.FeedCat));
                Assert.Throws<ArgumentException>(() => world.Quests.LoadFromJson(""));
                Assert.Throws<ArgumentException>(() => world.Quests.LoadFromJson("not json"));
                Assert.Throws<ArgumentException>(() => world.Quests.LoadFromJson("{\"version\":99}"));
                Assert.AreEqual(QuestState.Active, world.Quests.StateOf(QuestFixture.OpenDoor), "a save that is refused changes nothing");
            }
        }

        [Test]
        public void Disposing_lets_the_catalogs_and_the_texts_go()
        {
            _quests.StartChain(QuestFixture.MainChain);
            _quests.Dispose();
            Assert.IsTrue(_world.Texts.Disposed);
            CollectionAssert.Contains(_world.Loader.Released, _world.Catalog);
            Assert.IsFalse(_quests.IsReady);
            Assert.IsFalse(_quests.CompleteQuest(QuestFixture.FindKey));
            _quests.Dispose(); // twice is harmless
        }

        [Test]
        public void The_shared_system_is_made_once_and_can_be_replaced()
        {
            LoremanQuests.Release();
            try
            {
                LoremanQuests.Use(_quests);
                var first = LoremanQuests.GetAsync();
                Run(first);
                Assert.AreSame(_quests, first.Result);
                Assert.AreSame(first, LoremanQuests.GetAsync());
                Assert.AreSame(_quests, LoremanQuests.Shared);
                Assert.IsTrue(LoremanQuests.IsReady);
            }
            finally
            {
                LoremanQuests.Release();
            }
            Assert.IsNull(LoremanQuests.Shared);
            Assert.IsFalse(LoremanQuests.IsReady);
        }

        [Test]
        public void A_reference_keeps_only_the_id()
        {
            var id = Guid.NewGuid();
            Guid quest = new QuestReference(id);
            Guid chain = new QuestChainReference(id);
            Assert.AreEqual(id, quest);
            Assert.AreEqual(id, chain);
            Assert.IsFalse(default(QuestReference).IsSet);
            Assert.IsFalse(new QuestChainReference(Guid.Empty).IsSet);
            Assert.AreEqual("(no quest)", default(QuestReference).ToString());
            Assert.AreEqual("(no quest chain)", default(QuestChainReference).ToString());
        }

        // ── the component of a scene ──

        private QuestSystemComponent Component(string saveKey, params Guid[] startOnReady)
        {
            var go = new GameObject("quests");
            _made.Add(go);
            var component = go.AddComponent<QuestSystemComponent>();
            var so = new SerializedObject(component);
            so.FindProperty("saveKey").stringValue = saveKey;
            var list = so.FindProperty("startOnReady");
            list.arraySize = startOnReady.Length;
            for (var i = 0; i < startOnReady.Length; i++) list.GetArrayElementAtIndex(i).FindPropertyRelative("id").stringValue = startOnReady[i].ToString("D");
            so.ApplyModifiedPropertiesWithoutUndo();
            component.UseSystem(_quests);
            return component;
        }

        [Test]
        public void The_component_starts_the_chosen_chains_and_raises_its_events_with_names()
        {
            var component = Component("Loreman.Tests.Quests", QuestFixture.MainChain);
            var log = new List<string>();
            var changed = 0;
            component.OnReady.AddListener(() => log.Add("ready"));
            component.OnChainStarted.AddListener(n => log.Add("chain " + n));
            component.OnQuestActivated.AddListener(n => log.Add("active " + n));
            component.OnQuestCompleted.AddListener(n => log.Add("completed " + n));
            component.OnQuestFailed.AddListener(n => log.Add("failed " + n));
            component.OnChainCompleted.AddListener(n => log.Add("chain completed " + n));
            component.OnChainFailed.AddListener(n => log.Add("chain failed " + n));
            component.OnChanged.AddListener(() => changed++);
            Assert.IsFalse(component.IsReady);
            Assert.IsNull(component.Quests);
            Assert.IsFalse(component.StartChain(QuestFixture.SideChain));
            Assert.Throws<InvalidOperationException>(() => component.SaveToJson());

            Run(component.InitializeAsync());
            Assert.IsTrue(component.IsReady);
            Assert.AreSame(_quests, component.Quests);
            CollectionAssert.AreEqual(new[] { "ready", "chain The door", "active Find the key" }, log);
            log.Clear();
            Assert.IsTrue(component.CompleteQuest(QuestFixture.FindKey));
            Assert.IsTrue(component.StartQuest(QuestFixture.FeedCat));
            Assert.IsTrue(component.CompleteQuest(QuestFixture.OpenDoor));
            Assert.IsTrue(component.StartChain(QuestFixture.SideChain));
            Assert.IsTrue(component.FailQuest(QuestFixture.Deliver));
            Assert.IsTrue(component.FailChain(QuestFixture.SideChain));
            CollectionAssert.AreEqual(new[]
            {
                "completed Find the key", "active Open the door", "active Feed the cat", "completed Open the door", "chain completed The door",
                "chain Courier", "active Deliver the letter", "failed Deliver the letter", "active Apologise", "chain failed Courier",
            }, log);
            Assert.Greater(changed, 0);
            component.ResetChain(QuestFixture.SideChain);
            Assert.AreEqual(QuestChainState.NotStarted, _quests.StateOfChain(QuestFixture.SideChain));

            component.Detach();
            log.Clear();
            _quests.StartChain(QuestFixture.SideChain);
            Assert.IsEmpty(log);
        }

        [Test]
        public void The_component_saves_to_PlayerPrefs_and_loads_from_it()
        {
            const string key = "Loreman.Tests.Quests.Save";
            PlayerPrefs.DeleteKey(key);
            try
            {
                var component = Component(key);
                Run(component.InitializeAsync());
                Assert.IsFalse(component.TryLoadFromPlayerPrefs(), "nothing is saved");
                component.StartChain(QuestFixture.MainChain);
                component.SaveToPlayerPrefs();
                component.CompleteQuest(QuestFixture.FindKey);
                component.LoadFromPlayerPrefs();
                Assert.AreEqual(QuestState.Active, _quests.StateOf(QuestFixture.FindKey));

                PlayerPrefs.SetString(key, "rubbish");
                LogAssert.Expect(LogType.Warning, new Regex("could not be read"));
                Assert.IsFalse(component.TryLoadFromPlayerPrefs());
            }
            finally
            {
                PlayerPrefs.DeleteKey(key);
            }
        }
    }
}
