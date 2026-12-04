using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Loreman.Items;
using Loreman.Quests;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Loreman.Dialogues.Tests
{
    /// <summary>The trigger components, set off through their internal handlers (edit mode runs no physics and no Update).</summary>
    public class QuestTriggerTests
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

        private GameObject Object_(string name)
        {
            var go = new GameObject(name);
            _made.Add(go);
            return go;
        }

        private T Trigger<T>(QuestCommand command, QuestSystem quests = null, bool activate = true) where T : QuestTrigger
        {
            var trigger = Object_(typeof(T).Name).AddComponent<T>();
            trigger.Command = command;
            trigger.UseSystem(quests ?? _quests);
            if (activate) trigger.Activate();
            return trigger;
        }

        private QuestState State(Guid quest) => _quests.StateOf(quest);

        // ── the base ──

        [Test]
        public void Only_when_active_the_trigger_reacts_only_while_its_command_would_change_something()
        {
            var trigger = Trigger<QuestEventTrigger>(QuestCommand.Complete(QuestFixture.FindKey));
            var fired = 0;
            trigger.OnFired.AddListener(() => fired++);

            Assert.IsFalse(trigger.CanFire);
            Assert.IsFalse(trigger.TryFire());
            Assert.AreEqual(0, fired);
            Assert.IsFalse(trigger.HasFired);

            _quests.StartChain(QuestFixture.MainChain);
            Assert.IsTrue(trigger.CanFire);
            var seen = new List<QuestTrigger>();
            trigger.Fired += seen.Add;
            Assert.IsTrue(trigger.TryFire());
            Assert.AreEqual(1, fired);
            CollectionAssert.AreEqual(new[] { trigger }, seen);
            Assert.AreEqual(QuestState.Completed, State(QuestFixture.FindKey));
        }

        [Test]
        public void Without_only_when_active_the_trigger_reacts_every_time_and_the_journal_still_refuses_what_does_not_fit()
        {
            var trigger = Trigger<QuestEventTrigger>(QuestCommand.Complete(QuestFixture.FindKey));
            trigger.OnlyWhenActive = false;
            var fired = 0;
            trigger.OnFired.AddListener(() => fired++);
            Assert.IsFalse(trigger.TryFire());
            Assert.AreEqual(1, fired);
            Assert.AreEqual(QuestState.Locked, State(QuestFixture.FindKey));
        }

        [Test]
        public void A_trigger_that_reacts_once_is_armed_again_by_hand_or_by_loading_a_save()
        {
            var trigger = Trigger<QuestEventTrigger>(QuestCommand.StartChain(QuestFixture.MainChain));
            trigger.Once = true;
            trigger.Fire();
            Assert.AreEqual(QuestChainState.Active, _quests.StateOfChain(QuestFixture.MainChain));
            _quests.ResetChain(QuestFixture.MainChain);
            Assert.IsFalse(trigger.TryFire(), "it has reacted");
            trigger.Rearm();
            Assert.IsTrue(trigger.TryFire());
            var empty = new QuestSave();
            _quests.Load(empty);
            Assert.IsFalse(trigger.HasFired);
            Assert.IsTrue(trigger.TryFire());
        }

        [Test]
        public void Every_action_can_be_a_command()
        {
            var door = QuestFixture.MainChain;
            Assert.IsTrue(QuestCommand.StartChain(door).CanApply(_quests));
            Assert.IsFalse(QuestCommand.ResetChain(door).CanApply(_quests));
            Assert.IsFalse(QuestCommand.FailChain(door).CanApply(_quests));
            Assert.IsTrue(QuestCommand.StartChain(door).Apply(_quests));
            Assert.IsFalse(QuestCommand.StartQuest(QuestFixture.FeedCat).CanApply(_quests));
            Assert.IsTrue(QuestCommand.Complete(QuestFixture.FindKey).Apply(_quests));
            Assert.IsTrue(QuestCommand.StartQuest(QuestFixture.FeedCat).CanApply(_quests));
            Assert.IsTrue(QuestCommand.StartQuest(QuestFixture.FeedCat).Apply(_quests));
            Assert.IsTrue(QuestCommand.Fail(QuestFixture.FeedCat).Apply(_quests));
            Assert.IsTrue(QuestCommand.FailChain(door).Apply(_quests));
            Assert.IsTrue(QuestCommand.ResetChain(door).CanApply(_quests));
            Assert.IsTrue(QuestCommand.ResetChain(door).Apply(_quests));
            Assert.IsFalse(QuestCommand.ResetChain(door).Apply(_quests), "it is not started");
            Assert.IsFalse(QuestCommand.StartChain(Guid.NewGuid()).CanApply(_quests));
            Assert.IsFalse(default(QuestCommand).CanApply(_quests));
            Assert.IsTrue(QuestCommand.FailChain(door).TargetsChain);
            Assert.IsFalse(QuestCommand.Fail(QuestFixture.FindKey).TargetsChain);
        }

        [Test]
        public void A_trigger_set_off_before_the_quests_are_loaded_does_its_work_when_they_are()
        {
            using (var world = QuestTestWorld.Create(initialize: false))
            {
                var gate = new TaskCompletionSource<bool>();
                world.Loader.Gate = gate;
                var early = Trigger<QuestEventTrigger>(QuestCommand.StartChain(QuestFixture.MainChain), world.Quests, activate: false);
                early.Fire(); // not even listening yet
                var trigger = Trigger<QuestEventTrigger>(QuestCommand.StartChain(QuestFixture.SideChain), world.Quests);
                trigger.Fire();
                Assert.IsNull(trigger.Quests);
                early.Activate();
                gate.SetResult(true);
                Assert.AreSame(world.Quests, trigger.Quests);
                Assert.AreEqual(QuestChainState.Active, world.Quests.StateOfChain(QuestFixture.SideChain));
                Assert.AreEqual(QuestChainState.Active, world.Quests.StateOfChain(QuestFixture.MainChain));
            }
        }

        [Test]
        public void A_trigger_that_is_switched_off_while_the_quests_load_does_nothing()
        {
            using (var world = QuestTestWorld.Create(initialize: false))
            {
                var gate = new TaskCompletionSource<bool>();
                world.Loader.Gate = gate;
                var trigger = Trigger<QuestEventTrigger>(QuestCommand.StartChain(QuestFixture.MainChain), world.Quests);
                trigger.Fire();
                trigger.Deactivate();
                gate.SetResult(true);
                Assert.IsNull(trigger.Quests);
                Assert.AreEqual(QuestChainState.NotStarted, world.Quests.StateOfChain(QuestFixture.MainChain));

                trigger.enabled = false;
                Assert.IsFalse(trigger.TryFire(), "a disabled trigger ignores calls");
            }
        }

        [Test]
        public void A_trigger_with_nothing_picked_says_so_once()
        {
            var trigger = Trigger<QuestEventTrigger>(default);
            LogAssert.Expect(LogType.Warning, new Regex("has no quest chain picked"));
            trigger.Fire();
            trigger.Fire();
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void An_event_trigger_is_set_off_by_a_UnityEvent()
        {
            var trigger = Trigger<QuestEventTrigger>(QuestCommand.StartChain(QuestFixture.MainChain));
            var button = new UnityEvent();
            button.AddListener(trigger.Fire);
            button.Invoke();
            Assert.AreEqual(QuestChainState.Active, _quests.StateOfChain(QuestFixture.MainChain));
        }

        // ── zones and interaction ──

        [Test]
        public void A_zone_reacts_to_what_passes_its_filter()
        {
            var zone = Trigger<QuestZoneTrigger>(QuestCommand.StartChain(QuestFixture.MainChain));
            zone.Filter.RequiredTag = "Player";
            zone.Filter.Layers = 1 << 0;
            var walker = Object_("walker");
            Assert.IsFalse(zone.HandleEnter(walker), "no tag");
            walker.tag = "Player";
            walker.layer = 2;
            Assert.IsFalse(zone.HandleEnter(walker), "another layer");
            walker.layer = 0;
            var part = Object_("hand"); // a collider of a body that has the tag
            Assert.IsTrue(zone.HandleEnter(part, walker));
            Assert.AreEqual(QuestChainState.Active, _quests.StateOfChain(QuestFixture.MainChain));
            Assert.IsFalse(zone.HandleEnter(walker), "the chain is started already");
        }

        [Test]
        public void A_2D_zone_reacts_the_same_way()
        {
            var zone = Trigger<QuestZoneTrigger2D>(QuestCommand.StartChain(QuestFixture.SideChain));
            Assert.IsTrue(zone.HandleEnter(Object_("anything")));
            Assert.AreEqual(QuestChainState.Active, _quests.StateOfChain(QuestFixture.SideChain));
        }

        [Test]
        public void An_interaction_that_needs_somebody_in_range_works_only_then()
        {
            var interact = Trigger<QuestInteractTrigger>(QuestCommand.Complete(QuestFixture.FindKey));
            interact.RequireRange = true;
            interact.Filter.RequiredTag = "Player";
            var entered = 0;
            var exited = 0;
            interact.OnRangeEntered.AddListener(() => entered++);
            interact.OnRangeExited.AddListener(() => exited++);
            _quests.StartChain(QuestFixture.MainChain);

            Assert.IsFalse(interact.TryInteract());
            interact.HandleEnter(Object_("crate").transform);
            Assert.IsFalse(interact.IsInRange, "the filter");

            var player = Object_("player");
            player.tag = "Player";
            var foot = Object_("foot");
            interact.HandleEnter(player.transform);
            interact.HandleEnter(foot.transform, player);
            Assert.IsTrue(interact.IsInRange);
            Assert.IsTrue(interact.CanInteract);
            Assert.AreEqual(1, entered);
            interact.HandleExit(foot.transform);
            Assert.AreEqual(0, exited, "somebody is still there");
            interact.HandleExit(player.transform);
            Assert.AreEqual(1, exited);
            Assert.IsFalse(interact.CanInteract);

            interact.HandleEnter(player.transform);
            player.SetActive(false); // switched off inside: it never leaves
            Assert.IsFalse(interact.IsInRange);
            player.SetActive(true);
            interact.HandleEnter(player.transform);
            interact.Interact();
            Assert.AreEqual(QuestState.Completed, State(QuestFixture.FindKey));
            Assert.IsFalse(interact.CanInteract, "nothing left to do");
        }

        [Test]
        public void An_interaction_without_a_range_just_works()
        {
            var interact = Trigger<QuestInteractTrigger>(QuestCommand.StartChain(QuestFixture.MainChain));
            Assert.IsTrue(interact.CanInteract);
            Assert.IsTrue(interact.TryInteract());
        }

        // ── time ──

        [Test]
        public void A_timer_runs_while_its_quest_is_active_and_starts_over_when_the_quest_does()
        {
            var timer = Trigger<QuestTimerTrigger>(QuestCommand.Fail(QuestFixture.Deliver));
            timer.Seconds = 10f;
            timer.Tick(100f);
            Assert.AreEqual(0f, timer.Elapsed, "the quest is not active");
            Assert.IsFalse(timer.IsRunning);

            _quests.StartChain(QuestFixture.SideChain);
            Assert.IsTrue(timer.IsRunning);
            timer.Tick(6f);
            Assert.AreEqual(4f, timer.Remaining, 0.001f);
            _quests.ResetChain(QuestFixture.SideChain);
            _quests.StartChain(QuestFixture.SideChain);
            Assert.AreEqual(0f, timer.Elapsed);
            timer.Tick(6f);
            _quests.StartChain(QuestFixture.MainChain);
            Assert.AreEqual(6f, timer.Elapsed, 0.001f, "another chain does not matter");
            timer.Tick(4f);
            Assert.AreEqual(QuestState.Failed, State(QuestFixture.Deliver));
            Assert.AreEqual(QuestState.Active, State(QuestFixture.Apologise));
            Assert.IsFalse(timer.IsRunning);
        }

        [Test]
        public void A_timer_without_only_when_active_repeats_unless_it_reacts_once()
        {
            var timer = Trigger<QuestTimerTrigger>(QuestCommand.StartChain(QuestFixture.MainChain));
            timer.OnlyWhenActive = false;
            timer.Seconds = 1f;
            var fired = 0;
            timer.OnFired.AddListener(() => fired++);
            timer.Tick(1f);
            timer.Tick(0.5f);
            timer.Tick(0.5f);
            Assert.AreEqual(2, fired);
            timer.Once = true;
            timer.Tick(5f);
            Assert.AreEqual(2, fired);
        }

        // ── dialogues ──

        [Test]
        public void A_dialogue_trigger_watches_the_end_of_a_dialogue_or_a_line_of_it()
        {
            Guid dialogue = Guid.NewGuid(), line = Guid.NewGuid();
            _quests.StartChain(QuestFixture.MainChain);
            var atEnd = Trigger<QuestDialogueTrigger>(QuestCommand.Complete(QuestFixture.FindKey), activate: false);
            LogAssert.Expect(LogType.Warning, new Regex("has no Dialogue Player"));
            atEnd.Activate();
            atEnd.Dialogue = new DialogueReference(dialogue);

            atEnd.HandleEnded(Guid.NewGuid(), true);
            atEnd.HandleEnded(dialogue, false);
            atEnd.HandleLine(dialogue, line);
            Assert.AreEqual(QuestState.Active, State(QuestFixture.FindKey));
            atEnd.HandleEnded(dialogue, true);
            Assert.AreEqual(QuestState.Completed, State(QuestFixture.FindKey));

            atEnd.Command = QuestCommand.Complete(QuestFixture.OpenDoor);
            atEnd.AlsoWhenStopped = true;
            atEnd.Dialogue = default; // any dialogue
            atEnd.HandleEnded(Guid.NewGuid(), false);
            Assert.AreEqual(QuestState.Completed, State(QuestFixture.OpenDoor));

            _quests.StartChain(QuestFixture.SideChain);
            var onLine = Trigger<QuestDialogueTrigger>(QuestCommand.Complete(QuestFixture.Deliver), activate: false);
            LogAssert.Expect(LogType.Warning, new Regex("has no Dialogue Player"));
            onLine.Activate();
            onLine.Moment = QuestDialogueMoment.LineShown;
            onLine.LineId = line;
            onLine.HandleLine(dialogue, Guid.NewGuid());
            onLine.HandleEnded(dialogue, true);
            Assert.AreEqual(QuestState.Active, State(QuestFixture.Deliver));
            onLine.HandleLine(dialogue, line);
            Assert.AreEqual(QuestState.Completed, State(QuestFixture.Deliver));
        }

        // ── items ──

        private (InventoryComponent Bag, ItemDefinition Potion) Bag()
        {
            var loader = new FakeLoader();
            ItemDatabase items;
            using (var file = SampleBuild.OpenItems())
            {
                var catalog = ScriptableObject.CreateInstance<ItemCatalog>();
                _made.Add(catalog);
                catalog.Populate(file.Manifest.projectId, "Game", file.Manifest.items.hash, "en", file.Read(file.Manifest.items.catalog));
                loader.Assets[LoremanNames.ItemCatalogAddress(Guid.Parse(file.Manifest.projectId))] = catalog;
                items = new ItemDatabase(loader, new FakeItemTexts(file));
            }
            items.InitializeAsync().Wait();
            items.StackRule = _ => 99;
            var bag = Object_("bag").AddComponent<InventoryComponent>();
            bag.UseDatabase(items);
            bag.InitializeAsync().Wait();
            return (bag, items.Find("Potion"));
        }

        private QuestItemTrigger ItemTrigger(InventoryComponent bag, ItemDefinition item, int count, QuestCommand command)
        {
            var trigger = Trigger<QuestItemTrigger>(command, activate: false);
            trigger.Inventory = bag;
            trigger.Item = item;
            trigger.Count = count;
            trigger.Activate();
            return trigger;
        }

        [Test]
        public void An_item_trigger_reacts_when_the_inventory_holds_enough_also_if_it_did_before_the_quest_began()
        {
            var (bag, potion) = Bag();
            var trigger = ItemTrigger(bag, potion, 3, QuestCommand.Complete(QuestFixture.FindKey));
            bag.Add(potion, 2);
            _quests.StartChain(QuestFixture.MainChain);
            trigger.Check();
            Assert.AreEqual(QuestState.Active, State(QuestFixture.FindKey), "two of three");
            bag.Add(potion, 1);
            Assert.AreEqual(QuestState.Active, State(QuestFixture.FindKey), "it looks at the next frame");
            trigger.Check();
            Assert.AreEqual(QuestState.Completed, State(QuestFixture.FindKey));

            _quests.ResetChain(QuestFixture.MainChain);
            _quests.StartChain(QuestFixture.MainChain);
            trigger.Check();
            Assert.AreEqual(QuestState.Completed, State(QuestFixture.FindKey), "the potions were there before");
            trigger.Deactivate();
        }

        [Test]
        public void Without_only_when_active_an_item_trigger_reacts_each_time_the_count_rises_to_the_number()
        {
            var (bag, potion) = Bag();
            var trigger = ItemTrigger(bag, potion, 2, QuestCommand.StartChain(QuestFixture.MainChain));
            trigger.OnlyWhenActive = false;
            var fired = 0;
            trigger.OnFired.AddListener(() => fired++);
            bag.Add(potion, 2);
            trigger.Check();
            bag.Add(potion, 1);
            trigger.Check();
            Assert.AreEqual(1, fired);
            bag.Remove(potion, 3);
            trigger.Check();
            bag.Add(potion, 2);
            trigger.Check();
            Assert.AreEqual(2, fired);
            trigger.Deactivate();
        }

        // ── the listener ──

        private (QuestStateListener Listener, List<string> Log) Listener(QuestReference quest, QuestChainReference chain = default)
        {
            var listener = Object_("listener").AddComponent<QuestStateListener>();
            listener.Quest = quest;
            listener.Chain = chain;
            var log = new List<string>();
            listener.OnActive.AddListener(() => log.Add("active"));
            listener.OnCompleted.AddListener(() => log.Add("completed"));
            listener.OnFailed.AddListener(() => log.Add("failed"));
            listener.OnInactive.AddListener(() => log.Add("inactive"));
            listener.UseSystem(_quests);
            return (listener, log);
        }

        [Test]
        public void A_listener_applies_the_state_it_finds_when_it_is_enabled_and_follows_every_change()
        {
            _quests.StartChain(QuestFixture.MainChain);
            var (listener, log) = Listener(new QuestReference(QuestFixture.FindKey));
            listener.Activate();
            CollectionAssert.AreEqual(new[] { "active" }, log);
            _quests.CompleteQuest(QuestFixture.FindKey);
            CollectionAssert.AreEqual(new[] { "active", "completed" }, log);

            listener.Deactivate();
            _quests.ResetChain(QuestFixture.MainChain);
            Assert.AreEqual(2, log.Count, "a disabled listener hears nothing");
            listener.Activate();
            CollectionAssert.AreEqual(new[] { "active", "completed", "inactive" }, log);
            listener.Deactivate();
        }

        [Test]
        public void A_listener_says_the_state_again_after_a_load_and_can_follow_a_chain()
        {
            var (listener, log) = Listener(default, new QuestChainReference(QuestFixture.SideChain));
            listener.Activate();
            CollectionAssert.AreEqual(new[] { "inactive" }, log);
            _quests.StartChain(QuestFixture.SideChain);
            _quests.FailChain(QuestFixture.SideChain);
            CollectionAssert.AreEqual(new[] { "inactive", "active", "failed" }, log);
            var save = _quests.Save();
            log.Clear();
            _quests.Load(save);
            CollectionAssert.AreEqual(new[] { "failed" }, log);
            log.Clear();
            _quests.Load(new QuestSave());
            CollectionAssert.AreEqual(new[] { "inactive" }, log);
            listener.Deactivate();
        }
    }
}
