using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Loreman.Dialogues.Editor;
using Loreman.Npc;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace Loreman.Dialogues.Tests
{
    /// <summary>The NPC Monitor: the registry of live worlds, what the window lists and does (its model), the problems of the open scenes, and the elements the window makes of that.</summary>
    public class BrainMonitorTests
    {
        private static readonly NpcEventType Shout = new NpcEventType("Shout", new[] { new NpcParam("loud", NpcValueType.Int), new NpcParam("who", NpcValueType.Text, NpcValue.Text("someone")) }, 3f);
        private static readonly NpcEventType Talk = new NpcEventType("Talk");

        private readonly List<Object> _made = new List<Object>();
        private readonly List<NpcWorld> _registered = new List<NpcWorld>();
        private BrainMonitorModel _model;

        [SetUp]
        public void SetUp()
        {
            NpcWorldRegistry.Clear();
            _model = new BrainMonitorModel();
        }

        [TearDown]
        public void TearDown()
        {
            _model.Dispose();
            foreach (var made in _made)
                if (made != null) Object.DestroyImmediate(made);
            _made.Clear();
            NpcWorlds.Release();
            NpcWorldRegistry.Clear();
        }

        private Transform Body(string name)
        {
            var go = new GameObject(name);
            _made.Add(go);
            return go.transform;
        }

        /// <summary>A brain with a patrol and a rest, an event that sends it to a third state, and memory.</summary>
        private static BrainBuilder Guard(string name = "guard")
        {
            var b = new BrainBuilder(name);
            var go = b.Memory("go", false);
            b.Memory("hp", 10);
            var patrol = b.Composite("Patrol");
            var walk = patrol.Probe("Walk");
            var rest = patrol.Probe("Rest");
            patrol.Start(walk);
            var fight = b.Probe("Fight");
            walk.To(rest).When(NpcWhen.True(go));
            b.Any(fight).On(Shout).Interrupt();
            fight.OnFinished(BrainBuilder.Back);
            b.Start(patrol);
            return b;
        }

        private NpcInstance Spawn(NpcRig rig, BrainBuilder brain, string id, string body = null, NpcTickClass? tickClass = null) =>
            rig.World.Spawn(brain.Build(), new NpcSpawn { Id = id, UserData = body == null ? null : Body(body), TickClass = tickClass });

        // ── the registry ──

        [Test]
        public void A_world_is_listed_once_from_when_it_is_added_until_it_is_removed_and_its_number_stays()
        {
            var changes = 0;
            Action count = () => changes++;
            NpcWorldRegistry.Changed += count;
            try
            {
                var rig = new NpcRig();
                NpcWorlds.Add(rig.World);
                NpcWorlds.Add(rig.World);
                CollectionAssert.AreEqual(new[] { rig.World }, NpcWorldRegistry.All());
                Assert.AreEqual(1, changes, "once");
                var number = NpcWorldRegistry.NumberOf(rig.World);
                Assert.AreNotEqual(0, number);

                var other = new NpcRig();
                NpcWorlds.Add(other.World);
                Assert.AreNotEqual(number, NpcWorldRegistry.NumberOf(other.World));
                NpcWorlds.Remove(rig.World);
                CollectionAssert.AreEqual(new[] { other.World }, NpcWorldRegistry.All());
                Assert.AreEqual(0 + number, NpcWorldRegistry.NumberOf(rig.World), "a world keeps its number");
                Assert.AreEqual(3, changes);
            }
            finally
            {
                NpcWorldRegistry.Changed -= count;
                NpcWorlds.Release();
            }
        }

        [Test]
        public void The_worlds_NpcWorlds_makes_and_is_given_are_listed_and_releasing_forgets_them()
        {
            using (var rig = new NpcBrainRig())
            {
                var made = NpcWorlds.CreateWorld(rig.Database, rig.Log);
                CollectionAssert.Contains(NpcWorldRegistry.All(), made, "a world that was made is listed before anything is in it");
                NpcWorlds.Use(rig.World);
                CollectionAssert.Contains(NpcWorldRegistry.All(), rig.World);
                NpcWorlds.Release();
                Assert.IsEmpty(NpcWorldRegistry.All());
            }
        }

        [Test]
        public void The_registry_holds_a_world_weakly_and_a_listener_that_throws_does_not_break_the_game()
        {
            var weak = ListedAndForgotten();
            for (var i = 0; i < 4; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
            if (weak.TryGetTarget(out _)) Assert.Inconclusive("The runtime still holds the world (a conservative stack); the registry itself keeps only a weak reference.");
            Assert.IsEmpty(NpcWorldRegistry.All(), "a world nobody holds is gone from the list");

            Action broken = () => throw new InvalidOperationException("monitor broke");
            NpcWorldRegistry.Changed += broken;
            try
            {
                UnityEngine.TestTools.LogAssert.Expect(LogType.Exception, new System.Text.RegularExpressions.Regex("monitor broke"));
                NpcWorldRegistry.Add(new NpcRig().World);
            }
            finally
            {
                NpcWorldRegistry.Changed -= broken;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static WeakReference<NpcWorld> ListedAndForgotten()
        {
            var world = new NpcRig().World;
            NpcWorldRegistry.Add(world);
            Assert.AreEqual(1, NpcWorldRegistry.All().Count);
            return new WeakReference<NpcWorld>(world);
        }

        [Test]
        public void Letting_the_world_go_puts_it_back_as_it_was_found()
        {
            var rig = Crowd(out var anna, out _, out _);
            var game = rig.World.AddBreakpoint(12345); // the game's own
            _model.Select(anna);
            _model.SelectState(anna.Program.FindState("Patrol/Walk"));
            _model.ToggleBreakpoint(false);
            _model.TogglePause();
            _model.RecordAll = true;
            Assert.AreEqual(2, rig.World.Breakpoints.Count);
            Assert.IsTrue(rig.World.Paused && rig.World.Debug);

            _model.Dispose();
            Assert.IsFalse(rig.World.Paused, "a world the monitor stopped goes on");
            Assert.IsFalse(rig.World.Debug);
            CollectionAssert.AreEqual(new[] { game }, rig.World.Breakpoints, "the monitor's breakpoint goes, the game's stays");
            Assert.IsFalse(anna.IsObserved);
        }

        [Test]
        public void Picking_another_world_lets_the_first_go_and_a_world_somebody_else_paused_is_left_paused()
        {
            var a = Crowd(out var anna, out _, out _);
            var b = new NpcRig();
            Spawn(b, Guard(), "b1");
            _model.Select(anna);
            _model.Step();
            _model.RecordAll = true;
            _model.Choose(b.World);
            Assert.IsFalse(a.World.Paused);
            Assert.IsFalse(a.World.Debug);

            b.World.Paused = true; // the game's own pause
            _model.Choose(a.World);
            Assert.IsTrue(b.World.Paused);
        }

        [Test]
        public void Closing_the_window_lets_the_world_go()
        {
            var rig = Crowd(out _, out var boris, out _);
            NpcWorldRegistry.Add(rig.World);
            var window = NewWindow(true);
            window.CreateGUI();
            window.Model.Choose(rig.World);
            window.Model.Select(boris);
            window.Model.TogglePause();
            window.Model.RecordAll = true;
            Assert.IsTrue(rig.World.Paused);

            Object.DestroyImmediate(window);
            Assert.IsFalse(rig.World.Paused);
            Assert.IsFalse(rig.World.Debug);
            Assert.IsFalse(boris.IsObserved);
        }

        [Test]
        public void A_world_that_ticks_itself_is_listed_with_Watch_and_is_not_given_to_the_runner()
        {
            var rig = new NpcRig();
            NpcWorlds.Watch(rig.World);
            CollectionAssert.Contains(NpcWorldRegistry.All(), rig.World);
            CollectionAssert.DoesNotContain(NpcWorlds.All, rig.World);
            Assert.Throws<ArgumentNullException>(() => NpcWorlds.Watch(null));
        }

        [Test]
        public void A_value_typed_into_a_row_that_was_given_to_another_NPC_is_dropped()
        {
            var rig = Crowd(out var anna, out var boris, out _);
            NpcWorldRegistry.Add(rig.World);
            var window = NewWindow(true);
            window.CreateGUI();
            window.Model.Choose(rig.World);
            window.Model.Select(anna);
            window.Tab = BrainMonitorTab.Memory;
            var row = window.rootVisualElement.Q("memory-rows")[1]; // hp
            Assert.IsTrue(window.CommitMemory(row, "11"));
            Assert.AreEqual(11, anna.Get("hp").AsInt);

            window.Model.Select(boris); // the row has not been given to Boris yet: what is typed in it is not his
            Assert.IsFalse(window.CommitMemory(row, "77"));
            Assert.AreEqual(10, boris.Get("hp").AsInt);
            Assert.AreEqual(11, anna.Get("hp").AsInt);
            window.Refresh();
            Assert.IsTrue(window.CommitMemory(row, "12"), "after the look the row is Boris's");
            Assert.AreEqual(12, boris.Get("hp").AsInt);
        }

        // ── which world ──

        [Test]
        public void The_default_world_is_shown_unless_another_was_picked_and_a_world_that_is_gone_is_left()
        {
            var a = new NpcRig();
            var b = new NpcRig();
            NpcWorldRegistry.Add(a.World);
            NpcWorldRegistry.Add(b.World);
            Spawn(a, Guard(), "a1");
            Assert.AreEqual(BrainMonitorStatus.NotPlaying, _model.Status(false));
            Assert.AreEqual(BrainMonitorStatus.NoWorld, _model.Status(true));

            _model.Follow(new[] { a.World, b.World }, b.World);
            Assert.AreSame(b.World, _model.Current, "the default world first, though nothing is in it");
            Assert.AreEqual(BrainMonitorStatus.NoNpcs, _model.Status(true));

            _model.Choose(a.World);
            _model.Follow(new[] { a.World, b.World }, b.World);
            Assert.AreSame(a.World, _model.Current, "the one that was picked stays");
            Assert.AreEqual(BrainMonitorStatus.Ready, _model.Status(true));

            _model.Follow(new[] { b.World }, b.World);
            Assert.AreSame(b.World, _model.Current);
            _model.Follow(Array.Empty<NpcWorld>(), null);
            Assert.IsNull(_model.Current);
            Assert.AreEqual(BrainMonitorStatus.NoWorld, _model.Status(true));

            Assert.AreNotEqual(BrainMonitorModel.Label(a.World, null), BrainMonitorModel.Label(b.World, null));
            StringAssert.StartsWith("Default world", BrainMonitorModel.Label(a.World, a.World));
            a.World.Paused = true;
            StringAssert.Contains("paused", BrainMonitorModel.Label(a.World, null));
        }

        // ── the list and its filters ──

        private NpcRig Crowd(out NpcInstance anna, out NpcInstance boris, out NpcInstance clara)
        {
            var rig = new NpcRig();
            anna = Spawn(rig, Guard("guard"), "g1", "Guard Anna");
            boris = Spawn(rig, Guard("guard"), "g2", "Guard Boris", NpcTickClass.Far);
            var cook = new BrainBuilder("cook");
            cook.Start(cook.Probe("Bake"));
            clara = rig.World.Spawn(cook.Build(), new NpcSpawn { Id = "c1", UserData = Body("Cook Clara") });
            rig.Tick();
            _model.Follow(new[] { rig.World }, rig.World);
            return rig;
        }

        [Test]
        public void The_list_has_the_NPCs_in_the_order_they_were_spawned_and_the_filters_narrow_it()
        {
            Crowd(out var anna, out var boris, out var clara);
            CollectionAssert.AreEqual(new[] { "Guard Anna", "Guard Boris", "Cook Clara" }, _model.Rows().Select(r => r.Name));
            Assert.IsFalse(_model.IsFiltering);
            Assert.AreEqual("Patrol/Walk", _model.Rows()[0].State);
            Assert.AreEqual("Bake", _model.Rows()[2].State);
            CollectionAssert.AreEqual(new[] { "cook", "guard" }, _model.Profiles());

            _model.Search = "guard";
            CollectionAssert.AreEqual(new[] { anna, boris }, _model.Rows().Select(r => r.Instance), "the name, and the profile");
            _model.Search = "ANNA g";
            CollectionAssert.AreEqual(new[] { anna }, _model.Rows().Select(r => r.Instance), "all the words, in any order, whatever their case");
            _model.Search = "c1";
            CollectionAssert.AreEqual(new[] { clara }, _model.Rows().Select(r => r.Instance), "the id");
            _model.Search = "nobody";
            Assert.IsEmpty(_model.Rows());
            _model.Search = string.Empty;

            _model.ProfileFilter = "cook";
            CollectionAssert.AreEqual(new[] { clara }, _model.Rows().Select(r => r.Instance));
            _model.ProfileFilter = string.Empty;

            _model.StateFilter = "walk";
            CollectionAssert.AreEqual(new[] { anna, boris }, _model.Rows().Select(r => r.Instance), "a word of the path of the state the NPC is in");
            _model.StateFilter = "bake";
            CollectionAssert.AreEqual(new[] { clara }, _model.Rows().Select(r => r.Instance));
            _model.StateFilter = string.Empty;

            _model.TickClassFilter = NpcTickClass.Far;
            CollectionAssert.AreEqual(new[] { boris }, _model.Rows().Select(r => r.Instance));
            Assert.IsTrue(_model.IsFiltering);
            _model.Search = "bake";
            Assert.IsEmpty(_model.Rows(), "the filters all apply");
            _model.TickClassFilter = null;
            _model.Search = string.Empty;
            Assert.AreEqual(3, _model.Rows().Count);
        }

        [Test]
        public void An_NPC_that_is_taken_out_leaves_the_list_and_a_name_falls_back_to_the_id()
        {
            var rig = Crowd(out var anna, out _, out _);
            var bare = rig.World.Spawn(Guard("bare").Build(), new NpcSpawn { Id = "bare-1" });
            Assert.AreEqual("bare-1", _model.Rows().Last().Name);
            rig.World.Remove(anna);
            CollectionAssert.DoesNotContain(_model.Rows().Select(r => r.Instance), anna);
            Assert.AreEqual(3, _model.Rows().Count);
            Assert.AreSame(bare, _model.Rows().Last().Instance);
        }

        // ── the selection ──

        [Test]
        public void The_selected_NPC_records_and_stops_when_it_is_not_selected_and_one_that_recorded_already_goes_on()
        {
            Crowd(out var anna, out var boris, out _);
            Assert.IsFalse(anna.IsObserved);
            Assert.IsTrue(_model.Select(anna));
            Assert.IsTrue(anna.IsObserved);
            Assert.AreSame(anna, _model.Selected);
            Assert.IsNotNull(_model.Snapshot);
            Assert.AreEqual("guard", _model.Snapshot.ProgramName);

            boris.Observe = true; // somebody else asked for this one
            Assert.IsTrue(_model.Select(boris));
            Assert.IsFalse(anna.IsObserved, "it is not looked at any more");
            Assert.IsTrue(_model.Select(null));
            Assert.IsTrue(boris.IsObserved, "and the one that was recording before is left as it was");
            Assert.IsNull(_model.Snapshot);

            _model.Select(anna);
            _model.Dispose();
            Assert.IsFalse(anna.IsObserved, "closing the monitor stops it");
        }

        [Test]
        public void An_NPC_of_another_world_or_one_that_is_gone_cannot_be_selected()
        {
            var rig = Crowd(out var anna, out _, out _);
            var other = new NpcRig();
            var stranger = Spawn(other, Guard(), "x1");
            Assert.IsFalse(_model.Select(stranger));
            Assert.IsNull(_model.Selected);
            rig.World.Remove(anna);
            Assert.IsFalse(_model.Select(anna));
        }

        [Test]
        public void Looking_again_shows_what_the_NPC_did_since_and_says_when_it_was_taken_out()
        {
            var rig = Crowd(out var anna, out _, out _);
            _model.Select(anna);
            var before = _model.Snapshot.TickCount;
            rig.Tick();
            Assert.AreEqual(before, _model.Snapshot.TickCount, "the snapshot is the moment it was made");
            _model.Poll();
            Assert.AreEqual(before + 1, _model.Snapshot.TickCount);

            rig.World.Remove(anna);
            _model.Poll();
            Assert.IsNull(_model.Selected);
            Assert.IsNull(_model.Snapshot);
            Assert.IsTrue(_model.SelectionLost);
            _model.Select(_model.Rows()[0].Instance);
            Assert.IsFalse(_model.SelectionLost);
        }

        [Test]
        public void Recording_all_turns_the_debug_flag_of_the_world_on_and_off()
        {
            var rig = Crowd(out var anna, out var boris, out _);
            Assert.IsFalse(_model.RecordAll);
            _model.RecordAll = true;
            Assert.IsTrue(rig.World.Debug);
            Assert.IsTrue(anna.IsObserved && boris.IsObserved);
            _model.Select(anna);
            _model.Select(null);
            Assert.IsTrue(anna.IsObserved, "the world records it all the same");
            _model.RecordAll = false;
            Assert.IsFalse(anna.IsObserved);
        }

        [Test]
        public void Selecting_an_object_that_has_an_NPC_Brain_selects_its_NPC_and_its_world()
        {
            using (var rig = new NpcBrainRig())
            {
                var brain = rig.Brain(NpcBrainRig.Guard);
                brain.Attach(rig.Database, rig.World);
                rig.Tick();
                var empty = rig.Brain(NpcBrainRig.GateGuard, "unattached");
                var elsewhere = new NpcRig();

                Assert.IsFalse(_model.FollowUnitySelection(new[] { empty }, new[] { rig.World }), "not spawned: nothing to show");
                Assert.IsFalse(_model.FollowUnitySelection(new[] { brain }, new[] { elsewhere.World }), "its world is not alive");
                Assert.IsTrue(_model.FollowUnitySelection(new[] { empty, brain }, new[] { elsewhere.World, rig.World }));
                Assert.AreSame(rig.World, _model.Current);
                Assert.AreSame(brain.Instance, _model.Selected);

                _model.Select(null);
                _model.FollowSelection = false;
                Assert.IsFalse(_model.FollowUnitySelection(new[] { brain }, new[] { rig.World }), "following can be turned off");
                Assert.IsNull(_model.Selected);
            }
        }

        // ── what the snapshot says, as lines ──

        [Test]
        public void The_transitions_are_listed_in_the_order_they_are_checked_with_what_each_owner_has()
        {
            var rig = Crowd(out var anna, out _, out _);
            _model.Select(anna);
            rig.Tick();
            _model.Poll();
            var rows = BrainWhy.Next(_model.Snapshot).Rows;
            CollectionAssert.AreEqual(new[] { "At any time", "From Patrol › Walk" }, rows.Where(r => r.IsHeader).Select(r => r.Title));
            var arrows = rows.Where(r => !r.IsHeader).ToList();
            CollectionAssert.AreEqual(new[] { "→ Fight", "→ Patrol › Rest" }, arrows.Select(r => r.Title), "outer before inner");
            CollectionAssert.AreEqual(new[] { BrainTone.Waiting, BrainTone.False }, arrows.Select(r => r.Tone));
            Assert.AreEqual("waits Shout", arrows[0].Fact);
            Assert.AreEqual("go == true (now false)", arrows[1].Fact);
        }

        [Test]
        public void Every_answer_of_a_transition_has_its_own_word_and_colour()
        {
            var verdicts = (NpcTransitionVerdict[])Enum.GetValues(typeof(NpcTransitionVerdict));
            CollectionAssert.AllItemsAreUnique(verdicts.Select(BrainMonitorLook.Word));
            Assert.IsTrue(verdicts.All(v => BrainMonitorLook.Word(v).Length > 0));
            Assert.AreNotEqual(BrainMonitorLook.Colour(NpcTransitionVerdict.Fired), BrainMonitorLook.Colour(NpcTransitionVerdict.BlockedByCooldown));
            Assert.AreNotEqual(BrainMonitorLook.Colour(NpcTransitionVerdict.BlockedByUninterruptible), BrainMonitorLook.Colour(NpcTransitionVerdict.ConditionFalse));
            Assert.AreEqual("0.5 s", BrainMonitorLook.Seconds(0.5));
            Assert.AreEqual("2 min 5 s", BrainMonitorLook.Seconds(125));
            Assert.AreEqual("never", BrainMonitorLook.Seconds(double.PositiveInfinity));
        }

        // ── what the buttons do ──

        [Test]
        public void Buttons_that_need_an_NPC_say_so_when_none_is_selected()
        {
            Crowd(out _, out _, out _);
            foreach (var result in new[] { _model.SendEvent("Shout", null), _model.EnterState(1), _model.SetVariable(0, "1"), _model.ToggleBreakpoint(false) })
            {
                Assert.IsFalse(result.Ok);
                StringAssert.Contains("Select an NPC", result.Message);
            }
            Assert.IsTrue(_model.MessageIsError);
        }

        [Test]
        public void An_event_is_sent_with_the_fields_a_person_typed_and_a_bad_one_is_refused_before_it_is_sent()
        {
            var rig = Crowd(out var anna, out _, out _);
            _model.Select(anna);

            var refused = _model.SendEvent("Shout", new Dictionary<string, string> { { "loud", "very" } });
            Assert.IsFalse(refused.Ok);
            StringAssert.Contains("Int", refused.Message);
            Assert.AreEqual(0, anna.PendingEvents);
            Assert.IsFalse(_model.SendEvent("Whistle", null).Ok);
            Assert.IsFalse(_model.SendEvent("Shout", new Dictionary<string, string> { { "volume", "1" } }).Ok);

            var sent = _model.SendEvent("Shout", new Dictionary<string, string> { { "loud", "7" }, { "who", "" } });
            Assert.IsTrue(sent.Ok, sent.Message);
            Assert.AreEqual(1, anna.PendingEvents);
            rig.Tick();
            Assert.IsTrue(anna.IsActive("Fight"), "it heard it");
            Assert.AreEqual(1, anna.InterruptDepth);
        }

        [Test]
        public void An_NPC_is_put_in_a_state_and_its_memory_is_edited_from_the_window()
        {
            var rig = Crowd(out var anna, out _, out _);
            _model.Select(anna);
            var rest = anna.Program.FindState("Patrol/Rest");
            Assert.IsTrue(_model.EnterState(rest).Ok);
            Assert.IsTrue(anna.IsActive("Patrol/Rest"));
            Assert.AreEqual("Patrol/Rest", _model.Snapshot.DescribeActive(), "it looks at once");
            Assert.IsFalse(_model.EnterState(0).Ok);

            Assert.IsTrue(_model.SetVariable(anna.Program.FindVariable("hp"), "42").Ok);
            Assert.AreEqual(42, anna.Get("hp").AsInt);
            Assert.AreEqual("42", _model.Snapshot.FindVariable("hp").Text);
            var bad = _model.SetVariable(anna.Program.FindVariable("hp"), "lots");
            Assert.IsFalse(bad.Ok);
            Assert.AreEqual(42, anna.Get("hp").AsInt);
            Assert.IsTrue(_model.MessageIsError);
        }

        [Test]
        public void The_world_is_paused_resumed_and_stepped_from_the_model()
        {
            var rig = Crowd(out var anna, out _, out _);
            Assert.IsFalse(_model.IsPaused);
            Assert.IsTrue(_model.TogglePause().Ok);
            Assert.IsTrue(_model.IsPaused);
            Assert.AreEqual(string.Empty, rig.Step());
            Assert.IsTrue(_model.Step().Ok);
            Assert.AreNotEqual(string.Empty, rig.Step());
            Assert.IsTrue(_model.IsPaused);
            Assert.IsTrue(_model.TogglePause().Ok);
            Assert.IsFalse(_model.IsPaused);
        }

        [Test]
        public void A_breakpoint_is_put_on_the_state_that_was_picked_and_when_it_stops_the_world_the_NPC_that_hit_it_is_selected()
        {
            var rig = Crowd(out var anna, out var boris, out _);
            _model.Select(boris);
            Assert.IsFalse(_model.ToggleBreakpoint(false).Ok, "no state is picked yet");
            var rest = boris.Program.FindState("Patrol/Rest");
            _model.SelectState(rest);
            Assert.IsFalse(_model.HasBreakpoint(rest));
            Assert.IsTrue(_model.ToggleBreakpoint(false).Ok);
            Assert.IsTrue(_model.HasBreakpoint(rest));
            Assert.AreEqual(1, _model.Breakpoints);
            Assert.IsTrue(_model.ToggleBreakpoint(false).Ok);
            Assert.IsFalse(_model.HasBreakpoint(rest));
            Assert.AreEqual(0, _model.Breakpoints);

            Assert.IsTrue(_model.ToggleBreakpoint(true).Ok, "for this NPC only");
            Assert.IsTrue(rig.World.HasBreakpoint(boris.Program.State(rest).Key, boris));
            Assert.IsFalse(rig.World.HasBreakpoint(boris.Program.State(rest).Key));
            _model.ToggleBreakpoint(true);
            _model.ToggleBreakpoint(false);

            var reached = 0;
            _model.BreakpointReached += (npc, state) => reached++;
            _model.Select(anna);
            anna.Set("go", true);
            boris.Set("go", true);
            Assert.AreEqual(1, _model.Breakpoints);
            rig.Tick();

            Assert.IsTrue(rig.World.Paused);
            Assert.AreEqual(1, reached);
            _model.Poll();
            Assert.AreSame(anna, _model.Selected, "the NPC that hit it is shown");
            Assert.AreEqual(rest, _model.SelectedState);
            StringAssert.Contains("Patrol/Rest", _model.TakeBreakpointNotice());
            Assert.IsNull(_model.TakeBreakpointNotice(), "it is told once");

            _model.ClearBreakpoints();
            Assert.AreEqual(0, _model.Breakpoints);
            Assert.IsEmpty(rig.World.Breakpoints);
        }

        // ── the open scenes ──

        private NpcBrain Brain(Guid npc, string id, bool bind)
        {
            var go = new GameObject("NPC " + id);
            _made.Add(go);
            go.AddComponent<TransformMovement>();
            var brain = go.AddComponent<NpcBrain>();
            brain.Npc = new NpcReference(npc);
            brain.SetInstanceId(id);
            if (bind)
                foreach (var marker in new[] { NpcBrainRig.Gate, NpcBrainRig.Forge }) brain.Bind(new NpcMarkerId(marker), go.transform);
            return brain;
        }

        private BrainMonitorSceneModel SceneOf(params NpcBrain[] brains) =>
            new BrainMonitorSceneModel(() => NpcSceneValidator.Validate(brains, new NpcMarker[0], new FixtureLookup()), () => brains);

        [Test]
        public void Outside_play_mode_the_brains_that_have_a_problem_are_listed_the_worst_first()
        {
            var fine = Brain(NpcBrainRig.Guard, "fine", true);
            var unbound = Brain(NpcBrainRig.Guard, "unbound", false);
            var nothing = Brain(Guid.Empty, "empty", false);
            var lost = Brain(Guid.NewGuid(), "lost", false);
            var scene = SceneOf(fine, unbound, nothing, lost);
            Assert.IsFalse(scene.IsCurrent);
            scene.Rescan();
            Assert.IsTrue(scene.IsCurrent);

            var rows = scene.Rows();
            CollectionAssert.AreEqual(new[] { "NPC lost", "NPC empty", "NPC unbound" }, rows.Select(r => r.Name), "an NPC that is not in the project, then what is only a warning");
            Assert.AreEqual(NpcProblemSeverity.Error, rows[0].Worst);
            Assert.AreEqual(NpcProblemSeverity.Warning, rows[1].Worst);
            Assert.IsTrue(rows.All(r => r.IsBrain && r.Problems.Count > 0));
            Assert.AreEqual(4, scene.BrainCount);
            Assert.AreEqual("NPC unbound", rows[2].Path);

            scene.ShowAll = true;
            scene.Rescan();
            Assert.AreEqual(4, scene.Rows().Count);
            Assert.AreEqual(0, scene.Rows().Single(r => r.Name == "NPC fine").Problems.Count);

            scene.Search = "marker";
            CollectionAssert.AreEqual(new[] { "NPC unbound" }, scene.Rows().Select(r => r.Name), "a word of a problem");
            scene.Search = "lost";
            CollectionAssert.AreEqual(new[] { "NPC lost" }, scene.Rows().Select(r => r.Name), "a word of the path");
        }

        [Test]
        public void A_marker_with_a_problem_is_listed_too_and_a_clean_scene_lists_nothing()
        {
            var marker = new GameObject("Spot").AddComponent<NpcMarker>();
            _made.Add(marker.gameObject);
            var fine = Brain(NpcBrainRig.Guard, "fine", true);
            var scene = new BrainMonitorSceneModel(() => NpcSceneValidator.Validate(new[] { fine }, new[] { marker }, new FixtureLookup()), () => new[] { fine });
            scene.Rescan();
            var row = scene.Rows().Single();
            Assert.IsFalse(row.IsBrain);
            Assert.AreEqual("Spot", row.Name);
            StringAssert.Contains("no marker is picked", row.Problems[0].Message);

            var clean = SceneOf(fine);
            clean.Rescan();
            Assert.IsEmpty(clean.Rows());
            Assert.AreEqual(1, clean.BrainCount);
            Assert.AreEqual(0, clean.ProblemCount);
        }

        [Test]
        public void A_path_in_the_hierarchy_is_made_of_the_names_of_the_parents()
        {
            var parent = Body("Town");
            var child = Body("Guards");
            child.SetParent(parent);
            var leaf = Body("Guard");
            leaf.SetParent(child);
            Assert.AreEqual("Town/Guards/Guard", BrainMonitorSceneModel.PathOf(leaf));
        }

        // ── the window ──

        private static bool IsShown(VisualElement element) => element.style.display.value != DisplayStyle.None;

        private BrainMonitorWindow NewWindow(bool playing)
        {
            var window = ScriptableObject.CreateInstance<BrainMonitorWindow>();
            _made.Add(window);
            window.Playing = () => playing;
            return window;
        }

        [Test]
        public void Before_play_mode_the_window_lists_the_brains_with_a_problem_and_says_to_enter_play_mode()
        {
            var window = NewWindow(false);
            var unbound = Brain(NpcBrainRig.Guard, "unbound", false);
            window.SceneModel = SceneOf(unbound);
            window.CreateGUI();
            window.ScanNow();

            var root = window.rootVisualElement;
            StringAssert.Contains("Press Play", root.Q<Label>("message-title").text);
            Assert.AreEqual(BrainMonitorEmpty.Play, root.Q<Button>("message-action").text);
            Assert.IsTrue(IsShown(root.Q("scene")));
            Assert.IsFalse(IsShown(root.Q("content")));
            var rows = root.Q("scene-rows");
            Assert.AreEqual(1, rows.childCount);
            Assert.AreEqual("NPC unbound", rows[0].Q<Label>("path").text);
            Assert.AreEqual("warning", rows[0].Q<Label>("severity").text);
            StringAssert.Contains("marker", rows[0].Q<Label>("problems").text);
            StringAssert.Contains("1 NPC Brain(s)", root.Q<Label>("scene-summary").text);
            Assert.IsFalse(root.Q<ToolbarButton>("pause").enabledSelf, "nothing to pause");

            window.ShowBrain(unbound);
            Assert.IsTrue(window.SceneModel.ShowAll, "the brain the person came from is listed whether it has a problem or not");
        }

        [Test]
        public void In_play_mode_the_window_lists_the_NPCs_and_shows_the_selected_one()
        {
            var rig = Crowd(out _, out var boris, out _);
            NpcWorldRegistry.Add(rig.World);
            var window = NewWindow(true);
            window.CreateGUI();
            var root = window.rootVisualElement;
            window.Model.Choose(rig.World);
            window.Refresh();

            Assert.IsTrue(IsShown(root.Q("content")));
            Assert.IsFalse(IsShown(root.Q("scene")));
            Assert.IsFalse(IsShown(root.Q("message")));
            Assert.AreEqual(3, root.Q<ListView>("instances").itemsSource.Count);
            StringAssert.Contains("3 NPC", root.Q<Label>("list-summary").text);
            Assert.IsTrue(IsShown(root.Q("nothing")));
            Assert.IsFalse(IsShown(root.Q("details")));
            Assert.IsTrue(root.Q<ToolbarButton>("pause").enabledSelf);

            window.Model.Select(boris);
            rig.Tick(5); // it is Far: ticked once in 2 seconds
            window.Model.Poll();
            window.Refresh();
            Assert.IsTrue(IsShown(root.Q("details")));
            Assert.IsFalse(IsShown(root.Q("nothing")));
            StringAssert.Contains("Guard Boris", root.Q<Label>("title").text);
            StringAssert.Contains("guard", root.Q<Label>("subtitle").text);
            Assert.AreEqual("Far", root.Q<Label>("class-chip").text);
            Assert.AreEqual("Patrol › Walk", root.Q<Label>("now-title").text);
            StringAssert.Contains("Probe running", root.Q<Label>("now-doing").text);

            Assert.IsTrue(window.ShowsGraph, "the graph is what is shown first");
            Assert.IsTrue(IsShown(root.Q("graph-area")));
            Assert.IsTrue(IsShown(root.Q("details-scroll")), "a wide window has the reasons beside the graph");
            window.ShowsGraph = false;
            Assert.IsFalse(IsShown(root.Q("graph-area")));
            Assert.IsTrue(IsShown(root.Q("details-scroll")));
            window.ShowsGraph = true;

            var path = root.Q("path-rows");
            Assert.AreEqual(2, path.childCount, "Patrol, Walk");
            Assert.AreEqual("Walk", path[1].Q<Label>("name").text);
            Assert.AreEqual("running", path[1].Q<Label>("status").text);
            StringAssert.Contains("Probe", path[1].Q<Label>("info").text);

            var transitions = root.Q("transition-rows");
            Assert.AreEqual(4, transitions.childCount, "two headers and two transitions");
            var judged = transitions.Children().Select(r => r.Q<Label>("verdict")).Where(l => l != null && IsShown(l.parent)).Select(l => l.text).ToList();
            CollectionAssert.AreEqual(new[] { "Waiting", "False" }, judged);

            window.Tab = BrainMonitorTab.Memory;
            var memory = root.Q("memory-rows");
            Assert.AreEqual(2, memory.childCount);
            Assert.IsNotNull(memory[0].Q("value"));
            Assert.IsNotNull(root.Q<DropdownField>("send-event"));
            CollectionAssert.AreEqual(new[] { "Shout" }, root.Q<DropdownField>("send-event").choices);
            Assert.IsNotNull(root.Q<TextField>("field-loud"), "a box for each field of the event");

            // the buttons act on the model, and the window shows what they said
            root.Q<TextField>("field-loud").value = "5";
            window.SendPickedEvent();
            Assert.AreEqual(1, boris.PendingEvents);
            StringAssert.Contains("Sent Shout", window.Model.Message);
            window.Refresh();
            StringAssert.Contains("Sent Shout", root.Q<Label>("report").text);

            window.Tab = BrainMonitorTab.Info;
            Assert.AreEqual("Info", root.Q<ToolbarToggle>("tab-why").text);
            window.Model.SelectState(boris.Program.FindState("Patrol/Walk"));
            window.Refresh();
            Assert.AreEqual("Set breakpoint", root.Q<Button>("breakpoint-toggle").text);
            Assert.IsTrue(window.Model.ToggleBreakpoint(false).Ok);
            window.Refresh();
            Assert.AreEqual("Remove breakpoint", root.Q<Button>("breakpoint-toggle").text);
            Assert.AreEqual(1, rig.World.Breakpoints.Count);
            window.Model.SelectState(-1);
            window.Refresh();
            StringAssert.StartsWith("● ", root.Q("path-rows")[1].Q<Label>("name").text);

            Assert.IsTrue(window.Model.TogglePause().Ok);
            Assert.IsTrue(rig.World.Paused);
            window.Refresh();
            Assert.AreEqual("Resume", root.Q<ToolbarButton>("pause").text);
            window.Model.RecordAll = true;
            window.Refresh();
            Assert.IsTrue(root.Q<ToolbarToggle>("record-all").value);
            Assert.IsTrue(rig.World.Debug);
        }

        [Test]
        public void The_window_follows_the_world_that_goes_away_and_the_NPC_that_is_taken_out()
        {
            var rig = Crowd(out var anna, out _, out _);
            NpcWorldRegistry.Add(rig.World);
            var window = NewWindow(true);
            window.CreateGUI();
            window.Model.Select(anna);
            window.Refresh();
            Assert.IsTrue(IsShown(window.rootVisualElement.Q("details")));

            rig.World.Remove(anna);
            window.Model.Poll();
            window.Refresh();
            Assert.IsFalse(IsShown(window.rootVisualElement.Q("details")));
            StringAssert.Contains("taken out", window.rootVisualElement.Q<Label>("nothing-body").text);

            NpcWorldRegistry.Clear();
            window.Follow();
            window.Refresh();
            Assert.IsNull(window.Model.Current);
            Assert.IsFalse(IsShown(window.rootVisualElement.Q("content")));
            StringAssert.Contains("No world", window.rootVisualElement.Q<Label>("message-body").text);
        }
    }
}
