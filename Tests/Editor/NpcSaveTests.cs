using System;
using System.Collections.Generic;
using System.Linq;
using Loreman.Npc;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools.Constraints;
using Is = UnityEngine.TestTools.Constraints.Is;

namespace Loreman.Dialogues.Tests
{
    /// <summary>
    /// Stage 8 of the NPC module: saving the NPCs of a world and giving them back, also to a build that is not the one they were saved on. Every row of the table of docs/NPC.ru.md §6.5 has its test
    /// (named after the row), then the round trip, JSON, the data of actions, objects of the game, and files that are damaged or hostile.
    /// </summary>
    public class NpcSaveTests
    {
        private static readonly NpcEventType Go = new NpcEventType("Go");
        private static readonly NpcEventType Talk = new NpcEventType("Talk");
        private static readonly NpcEventType Alarm = new NpcEventType("Alarm");
        private static readonly NpcEventType Done = new NpcEventType("Done");

        private enum Shape { Plain, Moved, NoRest, CampBoth, CampCookOnly }

        // ── the brains of the editions ──

        /// <summary>A patrol: <c>Walk</c> and <c>Rest</c>, in the shapes an edit may give it.</summary>
        private static BrainProgram Patrol(NpcActionType saver, Shape shape = Shape.Plain, bool wait = false, NpcActionType restType = null)
        {
            var b = new BrainBuilder("Town");
            var patrol = b.Composite("Patrol");
            var walk = patrol.State("Walk").Action(saver, "walk");
            NpcStateBuilder rest = null;
            switch (shape)
            {
                case Shape.Plain:
                    rest = patrol.State("Rest");
                    Rest(rest, saver, restType, wait);
                    walk.OnSuccess(rest);
                    rest.OnSuccess(walk);
                    break;
                case Shape.Moved: // Rest is in a composite of its own now
                    var camp = patrol.Composite("Camp");
                    rest = camp.State("Rest");
                    Rest(rest, saver, restType, wait);
                    walk.OnSuccess(camp);
                    camp.OnSuccess(walk);
                    break;
                case Shape.NoRest:
                    break;
                case Shape.CampBoth: // Camp holds Rest and Cook
                    var both = patrol.Composite("Camp");
                    rest = both.State("Rest");
                    Rest(rest, saver, restType, wait);
                    var cook = both.State("Cook").Action(saver, "cook");
                    rest.OnSuccess(cook);
                    walk.OnSuccess(both);
                    break;
                case Shape.CampCookOnly: // Rest is gone from Camp
                    var camp2 = patrol.Composite("Camp");
                    camp2.State("Cook").Action(saver, "cook");
                    walk.OnSuccess(camp2);
                    break;
            }
            b.Start(patrol);
            return b.Build();
        }

        private static void Rest(NpcStateBuilder rest, NpcActionType saver, NpcActionType restType, bool wait)
        {
            if (wait) rest.Wait(4f);
            else rest.Action(restType ?? saver, "rest");
        }

        /// <summary>A world with the patrol, one NPC in it, ticked until it rests: the saver of Rest has ticked twice.</summary>
        private static (SaveWorld World, NpcInstance Npc) Resting(bool wait = false, Shape shape = Shape.Plain)
        {
            var world = new SaveWorld();
            world.FinishAfter["walk"] = 1;
            var npc = world.Spawn(Patrol(SaveWorld.Saver, shape, wait), "npc-1");
            world.Tick(); // enters Patrol/Walk
            world.Tick(); // walk#1: it is done, Rest is entered
            world.Tick(); // rest#1
            world.Tick(); // rest#2
            Assert.AreEqual("Patrol/Rest", npc.DescribeActive().Replace("Patrol/Camp/", "Patrol/"), npc.DescribeActive());
            world.Journal.Clear();
            return (world, npc);
        }

        private static NpcWorldSave Roundtrip(NpcWorldSave save) => NpcSaveJson.FromJson(save.ToJson());

        // ── §6.5: the NPC was removed ──

        [Test]
        public void Row_NPC_removed__a_record_without_an_NPC_is_returned_as_an_orphan_kept_and_written_again_by_the_next_save()
        {
            var (a, _) = Resting();
            var save = a.World.Save();
            Assert.AreEqual(1, save.instances.Count);

            var b = new SaveWorld(); // the new build has no such NPC
            var report = b.World.Load(Roundtrip(save));

            Assert.IsTrue(report.IsValid);
            Assert.AreEqual(0, report.Restored);
            Assert.AreEqual(1, report.PendingCount);
            Assert.AreEqual("npc-1", report.Pending[0].id);
            Assert.AreEqual(NpcRestoreReason.Orphaned, report.Entries.Single().Reason);
            Assert.AreEqual(1, b.World.PendingCount);
            Assert.IsFalse(report.HasResets, "a record that only waits is not a reset");

            var again = b.World.Save();
            Assert.AreEqual(1, again.instances.Count, "not lost: the next save has it");
            Assert.AreEqual(JsonUtility.ToJson(save.instances[0]), JsonUtility.ToJson(again.instances[0]), "and as it was");
        }

        [Test]
        public void Row_NPC_removed__the_record_is_told_as_removed_when_the_build_is_known_and_still_kept()
        {
            var world = new SaveWorld();
            var npcId = Guid.NewGuid();
            world.Spawn(Patrol(SaveWorld.Saver), "npc-1", NpcTickClass.Active, npcId);
            world.Tick();
            var save = world.World.Save();

            var b = new SaveWorld();
            var report = b.World.Load(save, null, id => false);
            Assert.AreEqual(NpcRestoreReason.NpcRemoved, report.Entries.Single().Reason);
            Assert.AreEqual(1, b.World.Save().instances.Count);

            var known = new SaveWorld().World.Load(save, null, id => id == npcId);
            Assert.AreEqual(NpcRestoreReason.Orphaned, known.Entries.Single().Reason, "the build has it, it is only not spawned yet");
        }

        [Test]
        public void A_kept_record_is_given_to_the_NPC_when_it_is_spawned_later_and_is_not_kept_any_more()
        {
            var (a, _) = Resting();
            var save = Roundtrip(a.World.Save());

            var b = new SaveWorld();
            var restored = new List<string>();
            b.World.Restored += (npc, report) => restored.Add(npc.Id + " " + report.Restored);
            b.World.Load(save);
            Assert.AreEqual(1, b.World.PendingCount);

            var npc = b.Spawn(Patrol(SaveWorld.Saver), "npc-1");
            Assert.AreEqual(0, b.World.PendingCount);
            Assert.AreEqual("Patrol/Rest", npc.DescribeActive());
            CollectionAssert.AreEqual(new[] { "npc-1 1" }, restored);
            Assert.AreEqual(1, npc.LastRestore.Restored);
            Assert.AreEqual("+rest! load rest 2 tag-rest", b.Take());
            b.Tick();
            Assert.AreEqual("rest#3", b.Take(), "the saver goes on counting where it was");
            Assert.AreEqual(1, b.World.Save().instances.Count);
            Assert.IsEmpty(b.Problems);
        }

        [Test]
        public void A_record_for_an_id_that_is_another_NPC_now_is_kept_and_not_used()
        {
            var world = new SaveWorld();
            var one = Guid.NewGuid();
            var two = Guid.NewGuid();
            world.Spawn(Patrol(SaveWorld.Saver), "npc-1", NpcTickClass.Active, one);
            world.Tick();
            var save = world.World.Save();

            var b = new SaveWorld();
            var other = b.Spawn(Patrol(SaveWorld.Saver), "npc-1", NpcTickClass.Active, two);
            var report = b.World.Load(save);
            Assert.AreEqual(NpcRestoreReason.NpcMismatch, report.Entries.Single().Reason);
            Assert.AreEqual(0, report.Restored);
            Assert.AreEqual(1, b.World.PendingCount, "it is not given to the wrong NPC, and not lost");
            Assert.IsNull(other.LastRestore);
        }

        // ── §6.5: a variable is new, removed or has another type ──

        private static BrainProgram Memory(int edition)
        {
            var b = new BrainBuilder("Mem");
            if (edition == 1)
            {
                b.Memory("count", 0);
                b.Memory("gone", 0);
                b.Memory("mood", 0);
                b.Memory("ratio", 0f);
                b.Memory("label", string.Empty);
            }
            else
            {
                b.Memory("count", 0);
                b.Memory("fresh", 7);
                b.Memory("mood", 0f);
                b.Memory("ratio", 0);
                b.Memory("label", 0);
            }
            b.State("Idle");
            return b.Build();
        }

        [Test]
        public void Row_variable__a_new_variable_gets_its_default_and_one_that_is_gone_is_dropped_and_the_rest_come_back()
        {
            var a = new SaveWorld();
            var npc = a.Spawn(Memory(1), "m");
            a.Tick();
            npc.Set("count", 3);
            npc.Set("gone", 5);

            var b = new SaveWorld();
            var restored = b.Spawn(Memory(2), "m");
            var report = b.World.Load(Roundtrip(a.World.Save()));

            Assert.AreEqual(3, restored.Get("count").AsInt);
            Assert.AreEqual(7, restored.Get("fresh").AsInt, "the new variable starts as the build says");
            Assert.AreEqual(1, report.Count(NpcRestoreReason.VariableAdded));
            Assert.AreEqual(1, report.Count(NpcRestoreReason.VariableRemoved));
            Assert.IsTrue(report.Entries.Any(e => e.Reason == NpcRestoreReason.VariableAdded && e.Message.Contains("fresh")));
            Assert.IsTrue(report.Entries.Any(e => e.Reason == NpcRestoreReason.VariableRemoved && e.Message.Contains("gone")));
            Assert.IsTrue(report.HasResets);
        }

        [Test]
        public void Row_variable__Int_and_Float_are_converted_and_any_other_change_of_type_gives_the_default()
        {
            var a = new SaveWorld();
            var npc = a.Spawn(Memory(1), "m");
            a.Tick();
            npc.Set("mood", 4);
            npc.Set("ratio", 2.75f);
            npc.Set("label", "grumpy");

            var b = new SaveWorld();
            var restored = b.Spawn(Memory(2), "m");
            restored.Set("label", 41);
            var report = b.World.Load(Roundtrip(a.World.Save()));

            Assert.AreEqual(NpcValueType.Float, restored.Get("mood").Type);
            Assert.AreEqual(4f, restored.Get("mood").AsFloat, "an Int comes back as a Float");
            Assert.AreEqual(NpcValueType.Int, restored.Get("ratio").Type);
            Assert.AreEqual(2, restored.Get("ratio").AsInt, "a Float is cut to a whole number");
            Assert.AreEqual(41, restored.Get("label").AsInt, "a Text is no number: the variable keeps what it starts with");
            Assert.AreEqual(3, report.Count(NpcRestoreReason.VariableTypeChanged));
            Assert.IsTrue(report.Entries.Any(e => e.Reason == NpcRestoreReason.VariableTypeChanged && e.Message.Contains("label")));
        }

        [Test]
        public void Row_variable__a_Float_that_does_not_fit_an_Int_is_the_default()
        {
            var a = new SaveWorld();
            var one = new BrainBuilder("Mem");
            one.Memory("big", 0f);
            one.State("Idle");
            var npc = a.Spawn(one.Build(), "m");
            a.Tick();
            npc.Set("big", 3e20f);

            var two = new BrainBuilder("Mem");
            two.Memory("big", 9);
            two.State("Idle");
            var b = new SaveWorld();
            var restored = b.Spawn(two.Build(), "m");
            var report = b.World.Load(a.World.Save());
            Assert.AreEqual(9, restored.Get("big").AsInt);
            Assert.AreEqual(1, report.Count(NpcRestoreReason.VariableTypeChanged));
        }

        [Test]
        public void A_local_variable_that_is_kept_comes_back_and_one_that_is_not_is_reset_when_its_brain_is_entered_again()
        {
            BrainProgram Make(out NpcVar turns, out NpcVar scratch)
            {
                var b = new BrainBuilder("Talker");
                var chat = b.SubBrain("Chat");
                turns = chat.Local("turns", 0, true);
                scratch = chat.Local("scratch", 0);
                chat.State("Listen").Action(SaveWorld.Saver, "listen");
                b.Start(chat);
                return b.Build();
            }

            var a = new SaveWorld();
            var program = Make(out var turns, out var scratch);
            var npc = a.Spawn(program, "t");
            a.Tick();
            npc.Set(turns, 4);
            npc.Set(scratch, 5);

            var b2 = new SaveWorld();
            var program2 = Make(out var turns2, out var scratch2);
            var restored = b2.Spawn(program2, "t");
            b2.World.Load(Roundtrip(a.World.Save()));
            Assert.AreEqual(4, restored.Get(turns2).AsInt);
            Assert.AreEqual(5, restored.Get(scratch2).AsInt, "the brain was not entered again: nothing resets it");

            restored.Restart();
            b2.Tick();
            Assert.AreEqual(4, restored.Get(turns2).AsInt, "kept for as long as the instance lives");
            Assert.AreEqual(0, restored.Get(scratch2).AsInt, "reset by the new entry, as ever");
        }

        // ── §6.5: the active leaf is there, also when it was moved inside the brain ──

        [Test]
        public void Row_active_leaf__a_leaf_that_is_still_there_goes_on_with_its_data_in_the_same_state()
        {
            var (a, _) = Resting();
            var b = new SaveWorld();
            var npc = b.Spawn(Patrol(SaveWorld.Saver), "npc-1");
            var report = b.World.Load(Roundtrip(a.World.Save()));

            Assert.AreEqual("Patrol/Rest", npc.DescribeActive());
            Assert.AreEqual("+rest! load rest 2 tag-rest", b.Take(), "OnEnter told it is a restore, then Load");
            Assert.AreEqual(0, report.Entries.Count, string.Join("; ", report.Entries.Select(e => e.Message)));
            b.Tick();
            Assert.AreEqual("rest#3", b.Take());
            Assert.IsEmpty(b.Problems);
        }

        [Test]
        public void Row_active_leaf__a_leaf_that_was_moved_inside_the_brain_is_found_with_the_ancestors_of_the_new_graph()
        {
            var (a, _) = Resting();
            var b = new SaveWorld();
            var npc = b.Spawn(Patrol(SaveWorld.Saver, Shape.Moved), "npc-1");
            var report = b.World.Load(Roundtrip(a.World.Save()));

            Assert.AreEqual("Patrol/Camp/Rest", npc.DescribeActive(), "Camp is new: the path is the one the new brain has");
            Assert.IsTrue(npc.IsActive("Camp"));
            Assert.AreEqual("+rest! load rest 2 tag-rest", b.Take());
            Assert.AreEqual(0, report.Entries.Count, "nothing was lost by moving it");
            b.Tick();
            Assert.AreEqual("rest#3", b.Take());
            Assert.IsEmpty(b.Problems);
        }

        [Test]
        public void Row_active_leaf__the_time_in_the_state_is_kept_a_wait_that_was_half_over_ends_on_time()
        {
            var (a, _) = Resting(true); // Rest waits 4 seconds; two have gone
            var b = new SaveWorld();
            var npc = b.Spawn(Patrol(SaveWorld.Saver, Shape.Moved, true), "npc-1");
            b.World.Load(Roundtrip(a.World.Save()));

            Assert.AreEqual("Patrol/Camp/Rest", npc.DescribeActive());
            b.Tick();
            Assert.AreEqual("Patrol/Camp/Rest", npc.DescribeActive(), "three seconds");
            b.Journal.Clear();
            b.Tick();
            Assert.AreEqual("+walk", b.Take(), "four seconds: the wait is over, as it would be in the first build");
        }

        // ── §6.5: the leaf is deleted or disabled for an heir ──

        [Test]
        public void Row_leaf_removed__the_nearest_state_of_the_saved_chain_that_is_left_begins_again_from_its_start()
        {
            var (a, _) = Resting(false, Shape.CampBoth); // Patrol/Camp/Rest ... saved at Rest
            Assert.AreEqual("Patrol/Camp/Rest", a.World.Instances[0].DescribeActive());
            var b = new SaveWorld();
            var npc = b.Spawn(Patrol(SaveWorld.Saver, Shape.CampCookOnly), "npc-1"); // Rest is gone from Camp
            var report = b.World.Load(Roundtrip(a.World.Save()));

            Assert.AreEqual("Patrol/Camp/Cook", npc.DescribeActive(), "Camp is still there: it goes on from its start");
            Assert.AreEqual("+cook", b.Take(), "entered as if a transition came: no restore, no data");
            Assert.AreEqual(1, report.Count(NpcRestoreReason.StateRemoved));
            Assert.IsTrue(report.Entries.Single().Message.Contains("Patrol/Camp/Rest") && report.Entries.Single().Message.Contains("Patrol/Camp"));
        }

        [Test]
        public void Row_leaf_removed__a_leaf_that_is_disabled_for_an_heir_leaves_the_state_above_it_from_its_start()
        {
            var (a, _) = Resting();
            var b = new SaveWorld();
            var npc = b.Spawn(Patrol(SaveWorld.Saver, Shape.NoRest), "npc-1");
            var report = b.World.Load(a.World.Save());

            Assert.AreEqual("Patrol/Walk", npc.DescribeActive());
            Assert.AreEqual("+walk", b.Take());
            Assert.AreEqual(1, report.Count(NpcRestoreReason.StateRemoved));
            Assert.AreEqual(0, report.Count(NpcRestoreReason.NoActiveState));
        }

        [Test]
        public void Row_leaf_removed__when_nothing_of_the_saved_chain_is_left_the_brain_starts_from_its_start()
        {
            var (a, _) = Resting();
            var other = new BrainBuilder("Town");
            other.State("Elsewhere").Action(SaveWorld.Saver, "elsewhere");

            var b = new SaveWorld();
            var npc = b.Spawn(other.Build(), "npc-1");
            var report = b.World.Load(a.World.Save());

            Assert.AreEqual(1, report.Count(NpcRestoreReason.NoActiveState));
            Assert.AreEqual(string.Empty, npc.DescribeActive(), "nothing has been entered yet: the first tick enters the start");
            b.Tick();
            Assert.AreEqual("Elsewhere", npc.DescribeActive());
            Assert.AreEqual("+elsewhere", b.Take(), "a new start, not a restore");
        }

        // ── §6.5: a state is overridden or reverted to the base (the same key) ──

        [Test]
        public void Row_overridden_state__the_same_key_restores_the_path_but_another_action_is_not_given_the_data_of_the_old_one_and_starts_again()
        {
            var (a, _) = Resting();
            var b = new SaveWorld(SaveWorld.Saver, SaveWorld.Other);
            var npc = b.Spawn(Patrol(SaveWorld.Saver, Shape.Plain, false, SaveWorld.Other), "npc-1"); // the heir's Rest is its own: another action
            var report = b.World.Load(Roundtrip(a.World.Save()));

            Assert.AreEqual("Patrol/Rest", npc.DescribeActive(), "the key is the same: the path is back");
            Assert.AreEqual("+rest", b.Take(), "another action: entered as a new one, no restore and no Load");
            Assert.AreEqual(1, report.Count(NpcRestoreReason.ActionChanged));
            Assert.IsTrue(report.HasResets);
            b.Tick();
            Assert.AreEqual("rest#1", b.Take(), "it counts from its own start");
        }

        [Test]
        public void Row_overridden_state__reverted_to_the_base_with_the_same_action_gets_its_data_again()
        {
            var (a, _) = Resting();
            var b = new SaveWorld(SaveWorld.Saver, SaveWorld.Other);
            b.Spawn(Patrol(SaveWorld.Saver), "npc-1");
            var report = b.World.Load(a.World.Save());
            Assert.AreEqual("+rest! load rest 2 tag-rest", b.Take());
            Assert.AreEqual(0, report.Count(NpcRestoreReason.ActionChanged));
        }

        [Test]
        public void Row_overridden_state__a_state_that_had_no_action_and_has_one_now_is_entered_as_a_new_one()
        {
            var one = new BrainBuilder("Town");
            one.State("Stay");
            var a = new SaveWorld();
            a.Spawn(one.Build(), "npc-1");
            a.Tick();

            var two = new BrainBuilder("Town");
            two.State("Stay").Action(SaveWorld.Saver, "stay");
            var b = new SaveWorld();
            var npc = b.Spawn(two.Build(), "npc-1");
            var report = b.World.Load(a.World.Save());
            Assert.AreEqual("Stay", npc.DescribeActive());
            Assert.AreEqual("+stay", b.Take());
            Assert.AreEqual(1, report.Count(NpcRestoreReason.ActionChanged));
        }

        // ── §6.5: the signature of the action changed ──

        [Test]
        public void Row_signature_changed__the_data_is_not_given_and_the_action_starts_again()
        {
            var (a, _) = Resting();
            var b = new SaveWorld(SaveWorld.SaverV2);
            var npc = b.Spawn(Patrol(SaveWorld.SaverV2), "npc-1");
            var report = b.World.Load(Roundtrip(a.World.Save()));

            Assert.AreEqual("Patrol/Rest", npc.DescribeActive(), "the state is where it was");
            Assert.AreEqual("+rest", b.Take(), "entered as a new one: no restore, no Load");
            Assert.AreEqual(1, report.Count(NpcRestoreReason.ActionSignatureChanged));
            Assert.AreEqual(0, report.Count(NpcRestoreReason.ActionChanged));
            b.Tick();
            Assert.AreEqual("rest#1", b.Take());
        }

        // ── §6.5: a transition was removed ──

        private static BrainProgram Counted(bool keepGo, bool keepBack)
        {
            var b = new BrainBuilder("Counted");
            var a = b.State("A").Action(SaveWorld.Saver, "a");
            var c = b.State("B").Action(SaveWorld.Saver, "b");
            a.To(c).On(Go).Id(keepGo ? "go" : "go-new").MaxFires(2).Cooldown(4f, NpcCooldownFrom.Enter);
            c.To(a).On(Go).Id(keepBack ? "back" : "back-new").Cooldown(5f, NpcCooldownFrom.Enter);
            b.Start(a);
            return b.Build();
        }

        /// <summary>Goes to B and back to A: the transition into B fired once (and began its cooldown of 4 seconds), the one back too (5 seconds). Time: 3.</summary>
        private static (SaveWorld World, NpcInstance Npc) Gone_and_back()
        {
            var world = new SaveWorld();
            var npc = world.Spawn(Counted(true, true), "c");
            world.Tick(); // 1: enters A
            world.World.Send(npc, Go);
            world.Tick(); // 2: A -> B
            Assert.IsTrue(npc.IsActive("B"));
            world.Tick(5); // 7: the cooldown of B -> A is not for the first time: it fires at once when the event comes
            world.World.Send(npc, Go);
            world.Tick(); // 8: B -> A
            Assert.IsTrue(npc.IsActive("A"), npc.DescribeActive());
            return (world, npc);
        }

        [Test]
        public void Row_transition_removed__a_transition_that_is_still_there_keeps_its_counter_and_its_cooldown()
        {
            var (a, _) = Gone_and_back();
            // A -> B fired at 2 (4 seconds, until 6: over); B -> A at 8 (5 seconds, until 13)
            var b = new SaveWorld();
            var npc = b.Spawn(Counted(true, true), "c");
            var report = b.World.Load(Roundtrip(a.World.Save()));
            Assert.AreEqual(0, report.Count(NpcRestoreReason.TransitionRemoved));
            Assert.IsTrue(npc.IsActive("A"));

            b.World.Send(npc, Go);
            b.Tick();
            Assert.IsTrue(npc.IsActive("B"), "A -> B fired once: one more is allowed");
            b.World.Send(npc, Go);
            b.Tick();
            Assert.IsTrue(npc.IsActive("B"), "B -> A is on its cooldown: five seconds from its last fire, four more to wait");
            b.Tick(3);
            b.World.Send(npc, Go);
            b.Tick();
            Assert.IsTrue(npc.IsActive("A"), "and it fires when the time is up");
            b.World.Send(npc, Go);
            b.Tick(5);
            Assert.IsTrue(npc.IsActive("A"), "A -> B has fired twice: that is its limit");
        }

        [Test]
        public void Row_transition_removed__the_counter_and_the_cooldown_of_a_transition_that_is_gone_are_dropped()
        {
            var (a, _) = Gone_and_back();
            var b = new SaveWorld();
            var npc = b.Spawn(Counted(false, false), "c"); // the keys of both are other ones: the transitions of the first build are gone
            var report = b.World.Load(Roundtrip(a.World.Save()));

            Assert.AreEqual(2, report.Count(NpcRestoreReason.TransitionRemoved), "the counter of A -> B and the cooldown of B -> A");
            Assert.IsTrue(npc.IsActive("A"));

            void Step()
            {
                b.World.Send(npc, Go);
                b.Tick(6); // longer than any cooldown
            }

            Step();
            Assert.IsTrue(npc.IsActive("B"), "no cooldown remains");
            Step();
            Assert.IsTrue(npc.IsActive("A"));
            Step();
            Assert.IsTrue(npc.IsActive("B"), "the new transition has its two fires, whatever the one it came from had spent");
            Step();
            Assert.IsTrue(npc.IsActive("A"));
            Step();
            Assert.IsTrue(npc.IsActive("A"), "and not a third");
        }

        // ── §6.5: an element of the stack of interrupts cannot be restored ──

        /// <summary>
        /// Walk, and the handlers: a talk interrupts, the talk goes on to Chat2 by itself, an alarm interrupts that (two wait: Walk, Chat2). <paramref name="home"/>: Walk is not in the build any more.
        /// <paramref name="noChat2"/>: Chat2 is not.
        /// </summary>
        private static BrainProgram Interruptible(bool home = false, bool noChat2 = false)
        {
            var b = new BrainBuilder("Guard");
            var walk = home ? b.State("Home").Action(SaveWorld.Saver, "home") : b.State("Walk").Action(SaveWorld.Saver, "walk");
            var chat = b.State("Chat").Action(SaveWorld.Saver, "chat");
            var fight = b.State("Fight").Action(SaveWorld.Saver, "fight");
            b.Any(chat).On(Talk).Interrupt().Id("talk");
            b.Any(fight).On(Alarm).Interrupt().Id("alarm");
            if (!noChat2)
            {
                var chat2 = b.State("Chat2").Action(SaveWorld.Saver, "chat2");
                chat.OnSuccess(chat2);
                chat2.To(BrainBuilder.Back).On(Done).Id("chat2-done");
            }
            else chat.To(BrainBuilder.Back).On(Done).Id("chat-done");
            fight.To(BrainBuilder.Back).On(Done).Id("fight-done");
            b.Start(walk);
            return b.Build();
        }

        /// <summary>Two interrupts wait: Walk (put aside by the talk) and Chat2 (by the alarm); Fight is active.</summary>
        private static (SaveWorld World, NpcInstance Npc) Interrupted()
        {
            var world = new SaveWorld();
            world.FinishAfter["chat"] = 1;
            var npc = world.Spawn(Interruptible(), "g");
            world.Tick(); // enters Walk
            world.World.Send(npc, Talk);
            world.Tick(); // Walk is put aside, Chat is entered
            world.Tick(); // chat#1: it is done and goes on to Chat2, in the same handler
            Assert.IsTrue(npc.IsActive("Chat2"), npc.DescribeActive());
            world.World.Send(npc, Alarm);
            world.Tick();
            Assert.IsTrue(npc.IsActive("Fight") && npc.InterruptDepth == 2, npc.DescribeActive() + " " + npc.InterruptDepth);
            world.Tick();
            world.Journal.Clear();
            return (world, npc);
        }

        [Test]
        public void Row_interrupt_stack__interrupts_that_can_be_restored_are_put_back_and_the_way_back_goes_through_them_in_order()
        {
            var (a, _) = Interrupted();
            var b = new SaveWorld();
            b.FinishAfter["chat"] = 1;
            var npc = b.Spawn(Interruptible(), "g");
            var report = b.World.Load(Roundtrip(a.World.Save()));

            Assert.AreEqual(2, npc.InterruptDepth);
            Assert.AreEqual("Fight", npc.DescribeActive());
            Assert.IsTrue(npc.IsSuspended("Walk"));
            Assert.IsTrue(npc.IsSuspended("Chat2"));
            var told = b.Take();
            StringAssert.Contains("+fight! load fight", told);
            StringAssert.Contains("+walk! load walk", told);
            StringAssert.Contains("~walk", told, "what was put aside is told so, as it was");
            StringAssert.Contains("+chat2! load chat2", told);
            StringAssert.Contains("~chat2", told);
            Assert.AreEqual(0, report.Entries.Count, string.Join("; ", report.Entries.Select(e => e.Message)));

            b.World.Send(npc, Done);
            b.Tick();
            StringAssert.Contains("^chat2", b.Take());
            Assert.AreEqual("Chat2", npc.DescribeActive());
            b.World.Send(npc, Done);
            b.Tick();
            StringAssert.Contains("^walk", b.Take());
            Assert.AreEqual("Walk", npc.DescribeActive());
            Assert.AreEqual(0, npc.InterruptDepth);
        }

        [Test]
        public void Row_interrupt_stack__an_interrupt_that_cannot_be_put_back_is_dropped_with_the_ones_after_it()
        {
            var (a, _) = Interrupted();
            var b = new SaveWorld();
            var npc = b.Spawn(Interruptible(true), "g"); // Walk, the first that waited, is not in the build: Home is the start
            var report = b.World.Load(Roundtrip(a.World.Save()));

            Assert.AreEqual("Fight", npc.DescribeActive(), "the active state is restored");
            Assert.AreEqual(0, npc.InterruptDepth, "the first is gone, so the second goes with it: it would return to something that was put aside above the first");
            Assert.IsFalse(npc.IsSuspended("Chat2"));
            Assert.AreEqual(1, report.Count(NpcRestoreReason.InterruptDropped));
            StringAssert.Contains("2 interrupt", report.Entries.First(e => e.Reason == NpcRestoreReason.InterruptDropped).Message);
            StringAssert.DoesNotContain("+chat2", b.Take(), "what was dropped is not entered");
        }

        [Test]
        public void Row_interrupt_stack__only_the_interrupts_after_the_one_that_cannot_be_put_back_are_dropped()
        {
            var (a, _) = Interrupted();
            var b = new SaveWorld();
            var npc = b.Spawn(Interruptible(false, true), "g"); // Chat2, which the alarm put aside, is not in the build
            var report = b.World.Load(Roundtrip(a.World.Save()));

            Assert.AreEqual("Fight", npc.DescribeActive());
            Assert.AreEqual(1, npc.InterruptDepth, "the talk's interrupt remains");
            Assert.IsTrue(npc.IsSuspended("Walk"));
            Assert.AreEqual(1, report.Count(NpcRestoreReason.InterruptDropped));
            b.World.Send(npc, Done);
            b.Tick();
            Assert.AreEqual("Walk", npc.DescribeActive(), "Back from Fight goes to what is left on the stack: Walk, which the talk put aside; Chat2 is not in the build");
            Assert.AreEqual(0, npc.InterruptDepth);
        }

        [Test]
        public void An_interrupt_whose_transition_was_removed_is_dropped()
        {
            var (a, _) = Interrupted();
            var b = new SaveWorld();
            var changed = new BrainBuilder("Guard");
            var walk = changed.State("Walk").Action(SaveWorld.Saver, "walk");
            var chat = changed.State("Chat").Action(SaveWorld.Saver, "chat");
            var fight = changed.State("Fight").Action(SaveWorld.Saver, "fight");
            var chat2 = changed.State("Chat2").Action(SaveWorld.Saver, "chat2");
            changed.Any(chat).On(Talk).Interrupt().Id("talk-now-another");
            changed.Any(fight).On(Alarm).Interrupt().Id("alarm");
            chat.OnSuccess(chat2);
            chat2.To(BrainBuilder.Back).On(Done);
            fight.To(BrainBuilder.Back).On(Done);
            changed.Start(walk);
            var npc = b.Spawn(changed.Build(), "g");
            var report = b.World.Load(a.World.Save());
            Assert.AreEqual(0, npc.InterruptDepth);
            Assert.AreEqual(1, report.Count(NpcRestoreReason.TransitionRemoved));
            Assert.AreEqual(1, report.Count(NpcRestoreReason.InterruptDropped));
            Assert.AreEqual("Fight", npc.DescribeActive());
        }

        // ── parallel branches ──

        private static BrainProgram Duty(bool peek)
        {
            var b = new BrainBuilder("Duty");
            var duty = b.Parallel("Duty");
            var main = duty.Branch("Main");
            main.State("Walk").Action(SaveWorld.Saver, "main");
            var eyes = duty.Branch("Eyes");
            if (peek) eyes.State("Peek").Action(SaveWorld.Saver, "peek");
            else eyes.State("Look").Action(SaveWorld.Saver, "look");
            b.Start(duty);
            return b.Build();
        }

        [Test]
        public void The_branches_of_a_parallel_come_back_and_a_branch_whose_leaf_is_gone_begins_from_its_start()
        {
            var a = new SaveWorld();
            a.Spawn(Duty(false), "d");
            a.Tick();
            a.Tick();
            Assert.AreEqual("Duty/Main/Walk | Duty/Eyes/Look", a.World.Instances[0].DescribeActive());
            var save = Roundtrip(a.World.Save());

            var same = new SaveWorld();
            var one = same.Spawn(Duty(false), "d");
            same.World.Load(save);
            Assert.AreEqual("Duty/Main/Walk | Duty/Eyes/Look", one.DescribeActive());
            StringAssert.Contains("+main! load main 1", same.Take());

            var b = new SaveWorld();
            var npc = b.Spawn(Duty(true), "d"); // the leaf of the second branch is another state now
            var report = b.World.Load(save);
            Assert.AreEqual("Duty/Main/Walk | Duty/Eyes/Peek", npc.DescribeActive());
            var told = b.Take();
            StringAssert.Contains("+main! load main 1", told, "the branch that is as it was is given back");
            StringAssert.Contains("+peek", told);
            StringAssert.DoesNotContain("+peek!", told);
            Assert.AreEqual(1, report.Count(NpcRestoreReason.StateRemoved));
        }

        // ── damaged and hostile data ──

        [Test]
        public void A_save_that_is_none_or_of_an_unknown_version_loads_nothing_and_says_so()
        {
            var world = new SaveWorld();
            var npc = world.Spawn(Patrol(SaveWorld.Saver), "npc-1");
            world.Tick();
            var before = npc.DescribeActive();

            var none = world.World.Load(null);
            Assert.IsFalse(none.IsValid);
            Assert.AreEqual(NpcRestoreReason.InvalidSave, none.Entries.Single().Reason);

            foreach (var version in new[] { 0, -3, NpcWorldSave.CurrentVersion + 1, int.MaxValue })
            {
                var report = world.World.Load(new NpcWorldSave { version = version, instances = { new NpcInstanceSave { id = "npc-1" } } });
                Assert.IsFalse(report.IsValid, "version " + version);
                Assert.AreEqual(NpcRestoreReason.UnknownVersion, report.Entries.Single().Reason);
                Assert.AreEqual(0, report.Restored);
            }
            Assert.AreEqual(0, world.World.PendingCount, "nothing was kept either");
            Assert.AreEqual(before, npc.DescribeActive());
        }

        [Test]
        public void Text_that_is_no_save_is_none_and_never_an_exception()
        {
            foreach (var text in new[] { null, string.Empty, "   ", "not json", "{", "\u0000\u0001" })
            {
                Assert.IsNull(NpcSaveJson.FromJson(text), text);
                Assert.IsFalse(NpcSaveJson.TryFromJson(text, out _, out var error), text);
                Assert.IsNotEmpty(error);
            }
            foreach (var text in new[] { "[1,2,3]", "{\"version\":", "{\"instances\":5}", "{\"instances\":[null, 7, \"x\"]}", "42", "\"save\"" })
                Assert.DoesNotThrow(() => NpcSaveJson.FromJson(text), text);
            var world = new SaveWorld();
            var report = NpcWorlds.LoadFromJson("garbage", world.World);
            Assert.IsFalse(report.IsValid);
            Assert.AreEqual(NpcRestoreReason.InvalidSave, report.Entries.Single().Reason);
        }

        [Test]
        public void Text_longer_than_the_limit_is_refused_before_anything_is_made_of_it()
        {
            var text = new string('x', NpcSaveLimits.JsonChars + 1);
            Assert.IsFalse(NpcSaveJson.TryFromJson(text, out var save, out var error));
            Assert.IsNull(save);
            StringAssert.Contains("longer", error);
        }

        [Test]
        public void Negative_and_absurd_numbers_in_a_save_are_dropped_or_made_harmless_with_a_report_and_no_exception()
        {
            var (a, _) = Gone_and_back();
            var save = a.World.Save();
            var record = save.instances[0];
            foreach (var fires in record.fires) fires.count = -5;
            foreach (var cooldown in record.cooldowns)
            {
                cooldown.remaining = double.NaN;
                cooldown.waiting = false;
            }
            record.cooldowns.Add(new NpcCooldownSave { transition = record.fires[0].transition, remaining = -3 });
            record.cooldowns.Add(new NpcCooldownSave { transition = record.fires[0].transition, remaining = double.PositiveInfinity });
            record.sinceTick = -10;
            record.nextTickIn = double.NaN;
            record.phase = float.NaN;
            record.order = -4;
            record.tickClass = 99;
            record.seed = "minus one";
            foreach (var frame in record.frames)
            {
                frame.elapsed = double.NegativeInfinity;
                frame.status = 77;
                frame.outcome = -9;
                frame.exit = 1 << 30;
            }

            var b = new SaveWorld();
            var npc = b.Spawn(Counted(true, true), "c");
            NpcRestoreReport report = null;
            Assert.DoesNotThrow(() => report = b.World.Load(save));
            Assert.AreEqual(1, report.Restored);
            Assert.AreEqual(2, report.Count(NpcRestoreReason.InvalidValue), "the negative counter; the seed that is no number");
            Assert.IsTrue(report.Entries.Any(e => e.Subject == "seed"));
            Assert.IsTrue(npc.IsActive("A"));
            Assert.DoesNotThrow(() =>
            {
                for (var i = 0; i < 10; i++) b.Tick();
            });
        }

        [Test]
        public void Absurd_sizes_in_a_save_cannot_make_the_game_make_more_than_the_limits()
        {
            var save = new NpcWorldSave();
            for (var i = 0; i < NpcSaveLimits.Instances + 500; i++) save.instances.Add(new NpcInstanceSave { id = "n" + i });
            for (var i = 0; i < NpcSaveLimits.Entries + 500; i++) save.shared.Add(new NpcVariableSave { key = i, type = (int)NpcValueType.Int, v = "1" });

            var world = new SaveWorld();
            NpcRestoreReport report = null;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            Assert.DoesNotThrow(() => report = world.World.Load(save));
            Assert.Less(watch.Elapsed.TotalSeconds, 20, "it takes the limit and no more");
            Assert.AreEqual(NpcSaveLimits.Instances, world.World.PendingCount);
            Assert.AreEqual(2, report.Count(NpcRestoreReason.TooMany));
            Assert.LessOrEqual(report.Entries.Count, NpcRestoreReport.MaxEntries, "the report itself is bounded");
            Assert.Greater(report.Skipped, 0);
        }

        [Test]
        public void Huge_lists_inside_a_record_are_cut_to_what_a_brain_can_hold()
        {
            var (a, _) = Interrupted();
            var save = a.World.Save();
            var record = save.instances[0];
            var frame = record.frames[0];
            for (var i = 0; i < 20000; i++) record.frames.Add(new NpcFrameSave { key = frame.key, parent = 0 });
            for (var i = 0; i < 5000; i++) record.stack.Add(new NpcStackSave { frame = i % 7, transition = i });
            for (var i = 0; i < 70000; i++) record.variables.Add(new NpcVariableSave { key = i, type = (int)NpcValueType.Int, v = "9" });
            for (var i = 0; i < 70000; i++) record.fires.Add(new NpcFiresSave { transition = i, count = 4 });
            for (var i = 0; i < 5000; i++) record.events.Add(new NpcEventSave { type = Guid.NewGuid().ToString("D"), age = 1 });
            for (var i = 0; i < 5000; i++) record.resumes.Add(new NpcResumeSave { state = i, child = i });

            var b = new SaveWorld();
            b.FinishAfter["chat"] = 1;
            var npc = b.Spawn(Interruptible(), "g");
            NpcRestoreReport report = null;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            Assert.DoesNotThrow(() => report = b.World.Load(save));
            Assert.Less(watch.Elapsed.TotalSeconds, 20);
            Assert.AreEqual(1, report.Restored);
            Assert.LessOrEqual(npc.InterruptDepth, NpcLimits.InterruptStack);
            Assert.LessOrEqual(npc.PendingEvents, NpcLimits.EventQueue);
            Assert.DoesNotThrow(() =>
            {
                for (var i = 0; i < 5; i++) b.Tick();
            });
        }

        [Test]
        public void Two_records_with_one_id_two_frames_with_one_state_and_two_variables_with_one_key_use_the_first_and_say_so()
        {
            var (a, _) = Resting();
            var save = a.World.Save();
            var record = save.instances[0];
            record.variables.Add(new NpcVariableSave { key = 5, type = (int)NpcValueType.Int, v = "1" });
            record.variables.Add(new NpcVariableSave { key = 5, type = (int)NpcValueType.Int, v = "2" });
            record.fires.Add(new NpcFiresSave { transition = 9, count = 1 });
            record.fires.Add(new NpcFiresSave { transition = 9, count = 2 });
            record.frames.AddRange(record.frames.Select(f => JsonUtility.FromJson<NpcFrameSave>(JsonUtility.ToJson(f))).ToList()); // every state twice
            save.instances.Add(JsonUtility.FromJson<NpcInstanceSave>(JsonUtility.ToJson(record))); // and the NPC twice

            var b = new SaveWorld();
            var npc = b.Spawn(Patrol(SaveWorld.Saver), "npc-1");
            var report = b.World.Load(save);
            Assert.AreEqual(1, report.Count(NpcRestoreReason.DuplicateRecord));
            Assert.AreEqual(1, report.Restored);
            Assert.AreEqual("Patrol/Rest", npc.DescribeActive());
            Assert.DoesNotThrow(() => b.Tick());
        }

        [Test]
        public void A_path_that_is_nonsense_cannot_break_the_instance_it_starts_from_its_start()
        {
            var (a, _) = Interrupted();
            var save = a.World.Save();
            var record = save.instances[0];
            // parents that point forward or at themselves, a stack that names frames that are not there or one frame twice
            for (var i = 0; i < record.frames.Count; i++) record.frames[i].parent = i % 2 == 0 ? i : record.frames.Count + 3;
            record.stack[0].frame = 99;
            record.stack[1].frame = 99;
            record.stack.Add(new NpcStackSave { frame = -1 });
            record.stack.Add(null);
            record.frames.Add(null);
            record.events.Add(null);
            record.variables.Add(null);
            record.fires.Add(null);
            record.cooldowns.Add(null);
            record.resumes.Add(null);

            var b = new SaveWorld();
            var npc = b.Spawn(Interruptible(), "g");
            NpcRestoreReport report = null;
            Assert.DoesNotThrow(() => report = b.World.Load(save));
            Assert.AreEqual(0, npc.InterruptDepth);
            Assert.DoesNotThrow(() =>
            {
                for (var i = 0; i < 5; i++) b.Tick();
            });
            Assert.IsEmpty(b.Problems.Where(p => p.Contains("Exception")));
        }

        [Test]
        public void Values_that_cannot_be_read_keep_what_the_variable_starts_with()
        {
            var a = new SaveWorld();
            var npc = a.Spawn(Memory(1), "m");
            a.Tick();
            var save = a.World.Save();
            var vars = save.instances[0].variables;
            vars.First(v => v.name == "count").v = "twelve";
            vars.First(v => v.name == "ratio").v = "1.5x";
            vars.First(v => v.name == "mood").type = 4000;
            vars.First(v => v.name == "label").type = -1;
            vars.First(v => v.name == "gone").v = "99999999999999999999";

            var b = new SaveWorld();
            var restored = b.Spawn(Memory(1), "m");
            restored.Set("count", 8);
            var report = b.World.Load(save);
            Assert.AreEqual(8, restored.Get("count").AsInt);
            Assert.AreEqual(5, report.Count(NpcRestoreReason.InvalidValue));
        }

        // ── the data of actions ──

        [Test]
        public void The_data_of_an_action_goes_through_the_save_with_every_kind_of_value_and_an_object_by_its_id()
        {
            var objects = new SaveObjects();
            var thing = new object();
            objects.ById["thing"] = thing;
            var a = new SaveWorld { Entity = thing };
            a.World.EntityResolver = objects;
            var npc = a.Spawn(Patrol(SaveWorld.Saver), "npc-1");
            a.FinishAfter["walk"] = 1;
            for (var i = 0; i < 4; i++) a.Tick();
            var json = a.World.Save().ToJson();

            var b = new SaveWorld { Entity = thing };
            b.Spawn(Patrol(SaveWorld.Saver), "npc-1");
            var report = b.World.Load(NpcSaveJson.FromJson(json), objects);
            Assert.AreEqual("+rest! load rest 2 tag-rest/" + thing, b.Take(), "the object came back as the same object");
            Assert.AreEqual(0, report.Entries.Count);

            var without = new SaveWorld { Entity = thing };
            without.Spawn(Patrol(SaveWorld.Saver), "npc-1");
            var empty = without.World.Load(NpcSaveJson.FromJson(json));
            Assert.AreEqual("+rest! load rest 2 tag-rest/no-object", without.Take(), "no resolver: the object is empty");
            Assert.AreEqual(1, empty.Count(NpcRestoreReason.EntityUnresolved));
        }

        [Test]
        public void An_object_that_cannot_be_found_any_more_is_empty_and_a_resolver_that_fails_cannot_stop_a_save_or_a_load()
        {
            var objects = new SaveObjects();
            var thing = new object();
            objects.ById["thing"] = thing;
            var a = new SaveWorld { Entity = thing };
            a.Spawn(Patrol(SaveWorld.Saver), "npc-1");
            a.FinishAfter["walk"] = 1;
            for (var i = 0; i < 4; i++) a.Tick();
            var save = a.World.Save(objects);

            objects.ById.Clear(); // it was destroyed
            var b = new SaveWorld { Entity = thing };
            b.Spawn(Patrol(SaveWorld.Saver), "npc-1");
            var report = b.World.Load(save, objects);
            Assert.AreEqual("+rest! load rest 2 tag-rest/no-object", b.Take());
            Assert.AreEqual(1, report.Count(NpcRestoreReason.EntityUnresolved));

            objects.Throws = true;
            Assert.DoesNotThrow(() => a.World.Save(objects), "the id of an object is not asked of the game's code without a guard");
            var c = new SaveWorld { Entity = thing };
            c.Spawn(Patrol(SaveWorld.Saver), "npc-1");
            Assert.DoesNotThrow(() => c.World.Load(save, objects));
        }

        [Test]
        public void An_object_in_the_memory_of_an_NPC_is_saved_by_its_id_and_found_again()
        {
            BrainProgram Make()
            {
                var b = new BrainBuilder("Looker");
                b.Memory("target", NpcValue.Entity(null));
                b.State("Idle");
                return b.Build();
            }

            var objects = new SaveObjects();
            var wolf = new object();
            objects.ById["wolf"] = wolf;
            var a = new SaveWorld();
            var npc = a.Spawn(Make(), "l");
            a.Tick();
            npc.Set("target", NpcValue.Entity(wolf));
            var save = a.World.Save(objects);
            Assert.AreEqual("wolf", save.instances[0].variables.Single().v);

            var b2 = new SaveWorld();
            var restored = b2.Spawn(Make(), "l");
            b2.World.Load(save, objects);
            Assert.AreSame(wolf, restored.Get("target").AsEntity);

            var b3 = new SaveWorld();
            var empty = b3.Spawn(Make(), "l");
            var report = b3.World.Load(save);
            Assert.IsNull(empty.Get("target").AsEntity);
            Assert.AreEqual(1, report.Count(NpcRestoreReason.EntityUnresolved));
        }

        [Test]
        public void The_data_of_an_action_that_is_damaged_too_big_or_for_another_action_is_not_given_and_the_state_is_still_restored()
        {
            var (a, _) = Resting();
            var save = a.World.Save();
            var frame = save.instances[0].frames.Last();

            // (the data, how many things are told as damaged, what the action saw)
            var cases = new[]
            {
                ("!!not base 64!!", 1, "+rest!"),
                (new string('A', 40000), 1, "+rest!"), // more than a save takes
                ("AQ==", 1, "+rest! load rest -1 ?"), // a Bool that ends in the middle: the action is asked and gets what is readable (nothing)
                ("BQAAAAA=", 0, "+rest! load rest -1 ?"), // a text where the action wanted a number: it is its business
                (string.Empty, 0, "+rest! load rest -1 ?"), // nothing was written
            };
            foreach (var (damage, told, seen) in cases)
            {
                frame.data = damage;
                var b = new SaveWorld();
                var npc = b.Spawn(Patrol(SaveWorld.Saver), "npc-1");
                NpcRestoreReport report = null;
                Assert.DoesNotThrow(() => report = b.World.Load(save), damage);
                Assert.AreEqual("Patrol/Rest", npc.DescribeActive(), "the state is restored whatever the data is");
                Assert.AreEqual(seen, b.Take(), damage.Length > 20 ? "a long text" : damage);
                Assert.AreEqual(told, report.Count(NpcRestoreReason.ActionDataDamaged), damage.Length > 20 ? "a long text" : damage);
            }
        }

        [Test]
        public void An_action_that_writes_more_than_a_save_takes_is_told_and_gets_a_load_with_nothing_to_read()
        {
            var a = new SaveWorld { ExtraBytes = NpcSaveLimits.ActionDataBytes * 2 };
            a.World.Spawn(Patrol(SaveWorld.Saver), new NpcSpawn { Id = "npc-1" });
            a.FinishAfter["walk"] = 1;
            for (var i = 0; i < 4; i++) a.Tick();
            var save = a.World.Save();
            Assert.IsTrue(a.Said("wrote more than"));
            Assert.AreEqual(string.Empty, save.instances[0].frames.Last().data);

            var b = new SaveWorld();
            b.Spawn(Patrol(SaveWorld.Saver), "npc-1");
            b.World.Load(save);
            Assert.AreEqual("+rest! load rest -1 ?", b.Take(), "nothing to read: it begins as a new one");
        }

        [Test]
        public void An_action_that_throws_in_Save_or_Load_hurts_nobody_but_itself()
        {
            var world = new NpcWorld(new NpcRegistry().Register(SaveWorld.Saver, () => new Thrower()), new SaveWorld());
            var b = new BrainBuilder("T");
            b.State("S").Action(SaveWorld.Saver, "s");
            var program = b.Build();
            world.Spawn(program, new NpcSpawn { Id = "t" });
            world.Spawn(program, new NpcSpawn { Id = "u" });
            world.Update(1);
            NpcWorldSave save = null;
            Assert.DoesNotThrow(() => save = world.Save());
            Assert.AreEqual(2, save.instances.Count);

            var log = new SaveWorld();
            var world2 = new NpcWorld(new NpcRegistry().Register(SaveWorld.Saver, () => new Thrower()), log);
            world2.Spawn(program, new NpcSpawn { Id = "t" });
            world2.Spawn(program, new NpcSpawn { Id = "u" });
            save.instances[0].frames[0].data = "AQAAAAA="; // an Int the action reads and chokes on
            save.instances[1].frames[0].data = "AQAAAAA=";
            Assert.DoesNotThrow(() => world2.Load(save));
            Assert.Greater(log.Problems.Count, 0);
            Assert.DoesNotThrow(() => world2.Update(2));
        }

        private sealed class Thrower : NpcAction
        {
            public override NpcStatus OnTick(NpcContext ctx, float dt) => NpcStatus.Running;

            public override void Save(INpcStateWriter writer) => throw new InvalidOperationException("no save");

            public override void Load(INpcStateReader reader) => throw new InvalidOperationException("no load");
        }

        // ── JSON ──

        [Test]
        public void A_save_makes_a_round_trip_through_JSON_with_keys_that_are_whole_64_bit_numbers()
        {
            var (a, _) = Interrupted();
            var save = a.World.Save();
            var json = save.ToJson();
            var back = NpcSaveJson.FromJson(json);
            Assert.IsNotNull(back);
            Assert.AreEqual(json, back.ToJson(), "what is read is what was written");
            Assert.AreEqual(NpcWorldSave.CurrentVersion, back.version);
            Assert.IsTrue(back.instances[0].frames.Any(f => f.key > int.MaxValue), "the keys are big numbers");
            CollectionAssert.AreEqual(save.instances[0].frames.Select(f => f.key).ToArray(), back.instances[0].frames.Select(f => f.key).ToArray());
            Assert.AreEqual(json, NpcSaveJson.FromJson(save.ToJson(true)).ToJson(), "pretty or not it is one save");
        }

        [Test]
        public void The_JSON_of_a_save_is_stable_a_second_save_of_the_same_world_is_the_same_text()
        {
            var (a, _) = Interrupted();
            Assert.AreEqual(a.World.Save().ToJson(), a.World.Save().ToJson());
        }

        [Test]
        public void The_helpers_of_NpcWorlds_save_and_load_a_world_and_tell_the_game_what_was_reset()
        {
            var (a, _) = Resting();
            var json = NpcWorlds.SaveToJson(a.World);

            var b = new SaveWorld();
            var npc = b.Spawn(Patrol(SaveWorld.Saver, Shape.NoRest), "npc-1");
            var report = NpcWorlds.LoadFromJson(json, b.World);
            Assert.IsTrue(report.IsValid);
            Assert.AreEqual(1, report.Restored);
            Assert.AreEqual(1, b.Problems.Count, "the report is told once, in a few lines");
            StringAssert.Contains("1 restored", b.Problems[0]);
            StringAssert.Contains("Patrol/Rest", b.Problems[0]);
            Assert.AreEqual("Patrol/Walk", npc.DescribeActive());
        }

        [Test]
        public void A_load_that_resets_nothing_does_not_trouble_the_log()
        {
            var (a, _) = Resting();
            var b = new SaveWorld();
            b.Spawn(Patrol(SaveWorld.Saver), "npc-1");
            b.World.Load(a.World.Save());
            Assert.IsEmpty(b.Problems);
        }

        // ── shared memory ──

        private static BrainProgram Sharing(NpcValueType type = NpcValueType.Int)
        {
            var b = new BrainBuilder("Sharing");
            b.Shared("weather", type == NpcValueType.Int ? (NpcValue)0 : NpcValue.Text(string.Empty));
            b.State("Idle");
            return b.Build();
        }

        [Test]
        public void Shared_memory_is_saved_with_the_world_and_comes_back_also_to_a_world_that_has_no_brain_for_it_yet()
        {
            var a = new SaveWorld();
            var npc = a.Spawn(Sharing(), "s");
            a.Tick();
            npc.Set("weather", 7);
            var save = Roundtrip(a.World.Save());
            Assert.AreEqual(1, save.shared.Count);

            var b = new SaveWorld();
            b.World.Load(save); // no NPC yet: kept
            Assert.AreEqual(1, b.World.Save().shared.Count, "not lost");
            var late = b.Spawn(Sharing(), "late");
            Assert.AreEqual(7, late.Get("weather").AsInt, "given when a brain that has the variable is spawned");

            var c = new SaveWorld();
            var first = c.Spawn(Sharing(), "first");
            c.World.Load(save);
            Assert.AreEqual(7, first.Get("weather").AsInt, "and at once when one is there");
        }

        [Test]
        public void A_shared_variable_that_changed_its_type_is_converted_or_keeps_its_value_and_says_so()
        {
            var a = new SaveWorld();
            var npc = a.Spawn(Sharing(), "s");
            a.Tick();
            npc.Set("weather", 7);
            var save = a.World.Save();

            var b = new SaveWorld();
            var text = b.Spawn(Sharing(NpcValueType.Text), "s");
            var report = b.World.Load(save);
            Assert.AreEqual(1, report.Count(NpcRestoreReason.VariableTypeChanged));
            Assert.AreEqual(string.Empty, text.Get("weather").AsText);
        }

        // ── scheduling ──

        private static BrainProgram Sleeper()
        {
            var b = new BrainBuilder("Sleeper");
            b.State("Nap").Wait(5f);
            return b.Build();
        }

        [Test]
        public void The_tick_class_and_the_time_of_the_next_tick_come_back_and_a_sleeper_is_woken_by_what_it_waits_for_now()
        {
            var a = new SaveWorld();
            a.World.Schedule.NearInterval = 0.25f;
            a.Spawn(Sleeper(), "z", NpcTickClass.Asleep);
            a.Spawn(Sleeper(), "n", NpcTickClass.Near);
            a.Tick(); // 1: both enter the start
            a.Tick(2); // 3
            var save = Roundtrip(a.World.Save());

            var b = new SaveWorld(); // another clock: it has not been updated yet
            b.World.Schedule.NearInterval = 0.25f;
            var sleeper = b.Spawn(Sleeper(), "z");
            var nearer = b.Spawn(Sleeper(), "n");
            var entered = 0;
            sleeper.StateEntered += (n, s) => entered++;
            b.World.Load(save);

            Assert.AreEqual(NpcTickClass.Asleep, sleeper.TickClass);
            Assert.AreEqual(NpcTickClass.Near, nearer.TickClass);
            Assert.AreEqual(0.0, b.World.Now);
            Assert.AreEqual(3.0, sleeper.NextWake(0), 1e-3, "the wait of five seconds was started two seconds before the save: three to go");
            b.Tick(2.9);
            Assert.AreEqual("Nap", sleeper.DescribeActive(), "asleep: not ticked until its time");
            b.Tick(0.2);
            Assert.AreEqual(string.Empty, sleeper.DescribeActive(), "its time came: the wait is over and the brain ends, to start again");
            b.Tick(1);
            Assert.AreEqual("Nap", sleeper.DescribeActive());
            Assert.AreEqual(1, entered, "entered once: by the restart, not by the restore");
            Assert.IsEmpty(b.Problems);
        }

        [Test]
        public void An_instance_that_is_spawned_while_the_world_ticks_gets_the_record_that_was_kept_and_is_placed_when_the_update_is_over()
        {
            var made = new BrainBuilder("Quiet");
            made.State("Idle").Action(SaveWorld.Saver, "idle");
            var quiet = made.Build();

            var a = new SaveWorld();
            a.World.Schedule.NearInterval = 0.25f;
            a.Spawn(quiet, "late", NpcTickClass.Near);
            a.Tick();
            var save = a.World.Save();

            var log = new SaveWorld(); // for its log
            var world = new NpcWorld(new NpcRegistry().Register(SaveWorld.Saver, () => new SpawnAction(quiet)), log);
            world.Schedule.NearInterval = 0.25f;
            world.Load(save);
            Assert.AreEqual(1, world.PendingCount);
            var host = new BrainBuilder("Host");
            host.State("S").Action(SaveWorld.Saver, "spawn");
            world.Spawn(host.Build(), new NpcSpawn { Id = "host" });

            world.Update(1);
            world.Update(2); // the action of the host spawns "late", in the middle of the update
            var late = world.Find("late");
            Assert.IsNotNull(late);
            Assert.AreEqual(NpcTickClass.Near, late.TickClass, "its class came back");
            Assert.AreEqual(0, world.PendingCount);
            Assert.IsNotNull(late.LastRestore);
            Assert.DoesNotThrow(() => world.Update(3));
            Assert.IsEmpty(log.Problems);
        }

        /// <summary>The action of an instance with the id “host”: it spawns the NPC the save has a record for, once, in the middle of a tick.</summary>
        private sealed class SpawnAction : NpcAction
        {
            private readonly BrainProgram _program;
            private bool _done;

            public SpawnAction(BrainProgram program) { _program = program; }

            public override NpcStatus OnTick(NpcContext ctx, float dt)
            {
                if (!_done && ctx.Instance.Id == "host")
                {
                    _done = true;
                    ctx.World.Spawn(_program, new NpcSpawn { Id = "late" });
                }
                return NpcStatus.Running;
            }
        }

        // ── without allocations ──

        [Test]
        public void After_a_load_a_tick_of_a_world_with_every_class_allocates_nothing()
        {
            var a = new NpcCrowd(40, true, true);
            for (var i = 0; i < a.World.Instances.Count; i++) a.World.Instances[i].TickClass = (NpcTickClass)(i % 4);
            a.Run(600);
            var save = Roundtrip(a.World.Save());

            var b = new NpcCrowd(40, true, true);
            var report = b.World.Load(save);
            Assert.AreEqual(40, report.Restored);
            b.Run(5100); // the pools reach their size, every path has been taken
            Assert.That(() => b.Run(1700), Is.Not.AllocatingGCMemory());
            Assert.AreEqual(0, b.Complaints, "nothing was said");
        }

        [Test]
        public void A_crowd_that_was_loaded_is_in_the_states_it_was_saved_in()
        {
            var a = new NpcCrowd(30, true, true);
            a.Run(137);
            var save = Roundtrip(a.World.Save());
            var b = new NpcCrowd(30, true, true);
            b.World.Load(save);
            // the same frames from here on: both have the same time (the crowd's clock is its frame counter, which the loaded one did not live)
            for (var i = 0; i < 30; i++) Assert.AreEqual(a.World.Instances[i].DescribeActive(), b.World.Instances[i].DescribeActive(), "instance " + i);
        }
    }

}
