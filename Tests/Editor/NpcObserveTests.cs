using System;
using System.Collections.Generic;
using System.Linq;
using Loreman.Npc;
using Loreman.Quests;
using NUnit.Framework;
using UnityEngine.TestTools.Constraints;
using Is = UnityEngine.TestTools.Constraints.Is;

namespace Loreman.Dialogues.Tests
{
    /// <summary>
    /// Looking inside an NPC (the Brain Monitor's side of the core): what a transition answered the last time it was judged and why, recorded while the instance runs and handed out as a snapshot,
    /// the history and the log, memory that is set from outside, pause, step, breakpoints, and entering a state by key. None of it may change what the NPC does, or work a condition out again.
    /// </summary>
    public class NpcObserveTests
    {
        private static readonly NpcEventType Talk = new NpcEventType("Talk");
        private static readonly NpcEventType Hit = new NpcEventType("Hit");
        private static readonly NpcEventType Done = new NpcEventType("Done");
        private static readonly NpcEventType Shout = new NpcEventType("Shout", new[] { new NpcParam("loud", NpcValueType.Int), new NpcParam("who", NpcValueType.Text, NpcValue.Text("someone")) }, 3f);

        private static NpcSnapshot Snap(NpcInstance npc) => NpcInspector.Snapshot(npc);

        private static NpcTransitionInfo To(NpcSnapshot snapshot, string target) => snapshot.Transitions.Single(t => t.ToName == target);

        /// <summary>A to C when <c>go</c> holds.</summary>
        private static BrainBuilder Simple(out NpcVar go)
        {
            var b = new BrainBuilder("simple");
            go = b.Memory("go", false);
            var a = b.Probe("A");
            var c = b.Probe("C");
            a.To(c).When(NpcWhen.True(go));
            b.Start(a);
            return b;
        }

        // ── on and off ──

        [Test]
        public void Nothing_is_recorded_unless_somebody_asks()
        {
            var rig = new NpcRig();
            var npc = rig.Start(Simple(out _));
            rig.Tick();

            Assert.IsFalse(npc.IsObserved);
            var snap = Snap(npc);
            Assert.IsFalse(snap.Observed);
            Assert.AreEqual(NpcTransitionVerdict.NotJudged, snap.Transitions.Single().Verdict);
            StringAssert.Contains("Observe", snap.Transitions.Single().Reason);
            Assert.IsEmpty(snap.History);
            Assert.IsEmpty(snap.EventLog);
            Assert.AreEqual("A", snap.DescribeActive(), "what is read from the state itself is there all the same");
        }

        [Test]
        public void An_instance_or_the_whole_world_can_be_made_to_record_and_the_records_start_empty()
        {
            var rig = new NpcRig();
            var first = rig.Start(Simple(out _));
            Assert.IsFalse(first.IsObserved);

            first.Observe = true;
            Assert.IsTrue(first.IsObserved);
            Assert.AreEqual(NpcTransitionVerdict.NotJudged, Snap(first).Transitions.Single().Verdict, "what happened before is not known");
            rig.Tick();
            Assert.AreEqual(NpcTransitionVerdict.ConditionFalse, Snap(first).Transitions.Single().Verdict);

            first.Observe = false;
            Assert.IsFalse(first.IsObserved);
            first.Observe = true;
            Assert.AreEqual(NpcTransitionVerdict.NotJudged, Snap(first).Transitions.Single().Verdict, "turning it off forgets");

            var second = rig.Start(Simple(out _));
            rig.World.Debug = true;
            Assert.IsTrue(second.IsObserved, "the world makes the ones that exist record");
            var third = rig.Spawn(Simple(out _));
            Assert.IsTrue(third.IsObserved, "and the ones that are spawned later");
            rig.World.Debug = false;
            Assert.IsFalse(second.IsObserved);
            Assert.IsFalse(third.IsObserved);
            Assert.IsTrue(first.IsObserved, "an instance that was asked on its own goes on");
        }

        // ── what a transition answered ──

        [Test]
        public void A_false_condition_is_told_with_what_each_leaf_of_it_was()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var go = b.Memory("go", false);
            var hour = b.Memory("hour", 20);
            var a = b.Probe("A");
            var c = b.Probe("C");
            a.To(c).When(NpcWhen.All(NpcWhen.True(go), NpcWhen.GreaterOrEqual(hour, 22)));
            b.Start(a);
            var npc = rig.Start(b);
            npc.Observe = true;
            rig.Tick();

            var t = To(Snap(npc), "C");
            Assert.AreEqual(NpcTransitionVerdict.ConditionFalse, t.Verdict);
            Assert.IsTrue(t.Judged);
            Assert.AreEqual(false, t.ConditionHolds);
            Assert.AreEqual("(go == true AND hour >= 22)", t.Condition, "the condition as the brain has it");
            Assert.AreEqual("(go(false) == true [false] AND hour(20) >= 22 [false])  =>  false", t.ConditionResult, "and as it was when it was judged: every leaf is worked out, none is skipped");

            npc.Set(go, true);
            npc.Set(hour, 23);
            rig.Tick();
            Assert.IsTrue(npc.IsActive("C"));
        }

        [Test]
        public void A_transition_that_fired_says_so_and_the_event_it_took_and_the_history_and_the_log_have_it()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var a = b.Probe("A");
            var c = b.Probe("C");
            b.Any(c).On(Hit);
            b.Start(a);
            var npc = rig.Start(b);
            npc.Observe = true;
            npc.Send(Hit);
            rig.Tick();

            var snap = Snap(npc);
            var t = To(snap, "C");
            Assert.AreEqual(NpcTransitionVerdict.Fired, t.Verdict);
            Assert.AreEqual("Hit", t.HeardEvent);
            Assert.AreEqual(snap.TickCount, t.JudgedTick);
            var entry = snap.History.Single();
            Assert.AreEqual(NpcHistoryKind.Transition, entry.Kind);
            Assert.AreEqual("A", entry.FromName);
            Assert.AreEqual("C", entry.ToName);
            Assert.AreEqual(snap.Program.State(snap.Program.FindState("C")).Key, entry.ToKey);
            Assert.AreEqual("event Hit", entry.Trigger);
            CollectionAssert.AreEqual(new[] { NpcEventFate.Received, NpcEventFate.Taken }, snap.EventLog.Select(e => e.Fate));
            StringAssert.Contains("any state", snap.EventLog[1].TakenBy);
            Assert.IsEmpty(snap.Events, "it was taken");
        }

        [Test]
        public void A_transition_that_waits_for_an_event_says_that_none_came_or_that_another_one_did()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var go = b.Memory("go", false);
            var a = b.Probe("A");
            var c = b.Probe("C");
            var d = b.Probe("D");
            a.To(c).On(Talk);
            a.To(d).On(Hit).When(NpcWhen.True(go));
            b.Start(a);
            var npc = rig.Start(b);
            npc.Observe = true;
            rig.Tick();
            Assert.AreEqual(NpcTransitionVerdict.NoEvent, To(Snap(npc), "C").Verdict);
            StringAssert.Contains("Talk", To(Snap(npc), "C").Reason);

            npc.Send(Hit);
            rig.Tick();
            var snap = Snap(npc);
            Assert.AreEqual(NpcTransitionVerdict.EventNotMatched, To(snap, "C").Verdict);
            Assert.AreEqual("Hit", To(snap, "C").HeardEvent);
            StringAssert.Contains("Hit", To(snap, "C").Reason);
            Assert.AreEqual(NpcTransitionVerdict.ConditionFalse, To(snap, "D").Verdict, "the one that waited for it took a look and its condition said no");

            rig.Tick();
            Assert.AreEqual(NpcTransitionVerdict.NoEvent, To(Snap(npc), "C").Verdict, "the event was not taken and went at the end of its tick");
        }

        [Test]
        public void A_cooldown_blocks_and_says_how_much_of_it_is_left()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var go = b.Memory("go", false);
            var a = b.Probe("A");
            a.To(a).When(NpcWhen.True(go)).Cooldown(3);
            b.Start(a);
            var npc = rig.Start(b);
            npc.Observe = true;
            npc.Set(go, true);
            rig.Tick();
            Assert.AreEqual(NpcTransitionVerdict.Fired, Snap(npc).Transitions.Single().Verdict);

            rig.Tick();
            var t = Snap(npc).Transitions.Single();
            Assert.AreEqual(NpcTransitionVerdict.BlockedByCooldown, t.Verdict);
            Assert.AreEqual(2.0, t.CooldownLeft, 1e-6);
            StringAssert.Contains("2", t.Reason);
            StringAssert.Contains("left", t.Reason);
            Assert.IsNull(t.ConditionHolds, "it was not asked: the cooldown said no first, as the NPC itself would");
        }

        [Test]
        public void A_spent_limit_of_fires_blocks()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var go = b.Memory("go", false);
            var a = b.Probe("A");
            a.To(a).When(NpcWhen.True(go)).MaxFires(2);
            b.Start(a);
            var npc = rig.Start(b);
            npc.Observe = true;
            npc.Set(go, true);
            rig.Tick();
            rig.Tick();
            Assert.AreEqual(NpcTransitionVerdict.Fired, Snap(npc).Transitions.Single().Verdict);
            rig.Tick();
            var t = Snap(npc).Transitions.Single();
            Assert.AreEqual(NpcTransitionVerdict.BlockedByMaxFires, t.Verdict);
            Assert.AreEqual(2, t.Fires);
            StringAssert.Contains("2 of 2", t.Reason);
        }

        [Test]
        public void An_unfinished_uninterruptible_state_blocks_what_would_take_the_NPC_out_of_it_and_is_named()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var work = b.Composite("Work");
            var a = work.Probe("A").Uninterruptible();
            var local = work.Probe("Local");
            a.To(local).On(Talk);
            work.Start(a);
            b.Start(work);
            var npc = rig.Start(b);
            npc.Observe = true;
            npc.Send(Talk);
            rig.Tick();

            var snap = Snap(npc);
            var t = To(snap, "Work/Local");
            Assert.AreEqual(NpcTransitionVerdict.BlockedByUninterruptible, t.Verdict);
            StringAssert.Contains("Work/A", t.Reason);
            Assert.IsTrue(snap.FindFrame(snap.Program.FindState("Work/A")).Protects);
            Assert.AreEqual(1, snap.Events.Count, "the event waits for it");
        }

        [Test]
        public void The_transitions_of_a_tick_that_do_not_fit_in_its_eight_are_told_as_over_budget()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var a = b.State("A").Wait(0f);
            var c = b.State("B").Wait(0f);
            a.OnSuccess(c);
            c.OnSuccess(a);
            b.Start(a);
            var npc = rig.Spawn(b);
            npc.Observe = true;
            rig.Tick();

            var snap = Snap(npc);
            Assert.IsTrue(snap.OverBudget);
            Assert.AreEqual(NpcTransitionVerdict.OverBudget, snap.Transitions.Single().Verdict);
            StringAssert.Contains("next tick", snap.Transitions.Single().Reason);
            Assert.AreEqual(NpcLimits.TransitionsPerTick + 1, snap.History.Count, "the start and the eight");
        }

        [Test]
        public void A_global_to_the_state_that_is_active_is_already_there_or_keeps_it_and_the_one_below_it_is_outranked()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var go = b.Memory("go", false);
            var other = b.Memory("other", false);
            var a = b.Probe("A");
            var c = b.Probe("C");
            b.Any(a).When(NpcWhen.True(go)).Priority(10);
            b.Any(c).When(NpcWhen.True(other));
            b.Start(a);
            var npc = rig.Start(b);
            npc.Observe = true;
            rig.Tick();
            var snap = Snap(npc);
            Assert.AreEqual(NpcTransitionVerdict.AlreadyThere, To(snap, "A").Verdict, "its condition is false and its target is where the NPC is");
            Assert.AreEqual(NpcTransitionVerdict.ConditionFalse, To(snap, "C").Verdict);

            npc.Set(go, true);
            npc.Set(other, true);
            rig.Tick();
            snap = Snap(npc);
            Assert.IsTrue(npc.IsActive("A"), "what ranks below a global that still wants the active state does not take the NPC away");
            Assert.AreEqual(NpcTransitionVerdict.KeepsState, To(snap, "A").Verdict);
            Assert.AreEqual(NpcTransitionVerdict.Outranked, To(snap, "C").Verdict);
        }

        [Test]
        public void A_transition_that_follows_the_end_of_a_state_says_when_the_state_ended_with_another_result()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var go = b.Memory("go", false);
            var a = b.Probe("A");
            var c = b.Probe("C");
            var d = b.Probe("D");
            a.OnFailure(c);
            a.OnSuccess(d).When(NpcWhen.True(go));
            b.Start(a);
            var npc = rig.Start(b);
            npc.Observe = true;
            rig.Succeed("A");
            rig.Tick();

            var snap = Snap(npc);
            Assert.AreEqual(NpcTransitionVerdict.FinishNotMatched, To(snap, "C").Verdict);
            Assert.AreEqual(NpcTransitionVerdict.ConditionFalse, To(snap, "D").Verdict);
            var frame = snap.FindFrame(snap.Program.FindState("A"));
            Assert.IsTrue(frame.Finished);
            Assert.AreEqual(NpcFrameStatus.Succeeded, frame.Status);
            Assert.AreEqual("Failure", To(snap, "C").FinishOn);
        }

        [Test]
        public void A_condition_that_nobody_can_answer_is_told_apart_from_one_that_is_false()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var a = b.Probe("A");
            var c = b.Probe("C");
            a.To(c).When(NpcWhen.Quest(Guid.NewGuid(), QuestState.Active));
            b.Start(a);
            var npc = rig.Start(b);
            npc.Observe = true;
            rig.Tick();

            var t = Snap(npc).Transitions.Single();
            Assert.AreEqual(NpcTransitionVerdict.ConditionUnavailable, t.Verdict);
            Assert.AreEqual(false, t.ConditionHolds);
            StringAssert.Contains("cannot be worked out", t.ConditionResult);
            Assert.AreEqual(1, rig.Warnings.Count, "the brain said so once, as it always does");
        }

        [Test]
        public void The_interrupts_that_wait_for_their_back_are_shown_with_what_they_put_aside_and_a_full_stack_blocks_the_next()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var patrol = b.Probe("Patrol");
            var events = Enumerable.Range(1, 5).Select(i => new NpcEventType("E" + i)).ToArray();
            for (var i = 0; i < events.Length; i++) b.Any(b.Probe("H" + (i + 1))).On(events[i]).Interrupt();
            b.Start(patrol);
            var npc = rig.Start(b);
            npc.Observe = true;
            for (var i = 0; i < NpcLimits.InterruptStack; i++)
            {
                npc.Send(events[i]);
                rig.Tick();
            }

            var snap = Snap(npc);
            Assert.AreEqual(NpcLimits.InterruptStack, snap.InterruptDepth);
            Assert.AreEqual("H4", snap.DescribeActive());
            CollectionAssert.AreEqual(new[] { "H1", "H2", "H3", "H4" }, snap.Interrupts.Select(i => i.Handler));
            Assert.AreEqual("Patrol", snap.Interrupts[0].Suspended.Path, "the oldest put the patrol aside");
            Assert.AreEqual("H1", snap.Interrupts[1].Suspended.Path);
            Assert.IsTrue(snap.Interrupts[0].Suspended.Suspended);
            Assert.AreEqual(snap.Program.Name, snap.Interrupts[0].LevelName);
            CollectionAssert.AreEqual(new[] { NpcHistoryKind.Interrupt, NpcHistoryKind.Interrupt, NpcHistoryKind.Interrupt, NpcHistoryKind.Interrupt }, snap.History.Select(h => h.Kind));

            npc.Send(events[4]);
            rig.Tick();
            Assert.AreEqual(NpcTransitionVerdict.StackFull, To(Snap(npc), "H5").Verdict);
            Assert.AreEqual("H4", Snap(npc).DescribeActive(), "nothing happened");

            npc.Send(events[0]);
            rig.Tick();
            var blocked = To(Snap(npc), "H1");
            Assert.AreEqual(NpcTransitionVerdict.InterruptBlocked, blocked.Verdict);
            StringAssert.Contains("put aside", blocked.Reason);
        }

        [Test]
        public void A_verdict_that_is_left_over_from_an_earlier_tick_is_not_said_to_be_the_last_one()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var go = b.Memory("go", false);
            var other = b.Memory("other", false);
            var a = b.Probe("A");
            var c = b.Probe("C");
            a.To(a).When(NpcWhen.True(go)).Priority(5);
            a.To(c).When(NpcWhen.True(other));
            b.Start(a);
            var npc = rig.Start(b);
            npc.Observe = true;
            rig.Tick();
            Assert.IsTrue(To(Snap(npc), "C").Judged);
            var judgedIn = To(Snap(npc), "C").JudgedTick;

            npc.Set(go, true);
            rig.Tick();
            var snap = Snap(npc);
            Assert.AreEqual(NpcTransitionVerdict.ConditionFalse, To(snap, "C").Verdict);
            Assert.IsFalse(To(snap, "C").Judged, "the first one fired and the walk of the level ended there");
            Assert.AreEqual(judgedIn, To(snap, "C").JudgedTick);
            Assert.Greater(snap.TickCount, judgedIn);
        }

        // ── it changes nothing ──

        [Test]
        public void Recording_changes_nothing_of_what_the_NPCs_do()
        {
            var plain = new NpcCrowd(30, true, true);
            var watched = new NpcCrowd(30, true, true);
            watched.World.Debug = true;
            for (var round = 0; round < 8; round++)
            {
                plain.Run(500);
                watched.Run(500);
                Assert.AreEqual(Everyone(plain), Everyone(watched), "round " + round);
            }
            Assert.AreEqual(plain.Visits, watched.Visits);
            Assert.AreEqual(plain.Noise, watched.Noise);
            Assert.Greater(plain.Visits, 0);
            Assert.AreEqual(0, watched.Complaints);
        }

        private static string Everyone(NpcCrowd crowd) => string.Join("|", crowd.World.Instances.Select(i => i.DescribeActive() + "@" + i.InterruptDepth + "/" + i.PendingEvents));

        [Test]
        public void A_chance_is_rolled_once_whether_somebody_looks_or_not()
        {
            string Run(bool observed)
            {
                var rig = new NpcRig(7);
                var b = new BrainBuilder("b");
                var seen = b.Memory("seen", 0);
                var a = b.Probe("A");
                var c = b.Probe("C");
                a.To(c).When(NpcWhen.Chance(0.3f));
                c.To(a).When(NpcWhen.After(2f)).Add(seen, 1);
                b.Start(a);
                var npc = rig.Spawn(b);
                rig.World.Debug = observed;
                var trace = new List<string>();
                for (var i = 0; i < 400; i++) trace.Add(rig.Step());
                if (observed) Snap(npc);
                return string.Join(",", trace) + "#" + npc.Get(seen).AsInt;
            }

            Assert.AreEqual(Run(false), Run(true));
        }

        [Test]
        public void A_query_is_asked_once_in_a_tick_and_never_for_the_monitor()
        {
            var calls = 0;
            var question = new NpcQueryType("Count", NpcValueType.Bool);

            NpcInstance Make(NpcRig rig, bool observed)
            {
                rig.Registry.Register(question, (ctx, args) =>
                {
                    calls++;
                    return NpcValue.Bool(false);
                });
                var b = new BrainBuilder("b");
                var a = b.Probe("A");
                var c = b.Probe("C");
                a.To(c).When(NpcWhen.Query(question));
                b.Start(a);
                var npc = rig.Spawn(b);
                npc.Observe = observed;
                rig.Tick();
                return npc;
            }

            var plainRig = new NpcRig();
            var plain = Make(plainRig, false);
            for (var i = 0; i < 9; i++) plainRig.Tick();
            var withoutLooking = calls;
            calls = 0;

            var watchedRig = new NpcRig();
            var watched = Make(watchedRig, true);
            for (var i = 0; i < 9; i++) watchedRig.Tick();
            Assert.AreEqual(withoutLooking, calls, "recording is not asking");
            Assert.AreEqual(10, calls);

            var before = calls;
            for (var i = 0; i < 20; i++) Snap(watched);
            Assert.AreEqual(before, calls, "looking is not asking");
            Assert.AreEqual("Count()(false) == true [false]  =>  false", Snap(watched).Transitions.Single().ConditionResult);
            Assert.AreEqual(plain.DescribeActive(), watched.DescribeActive());
        }

        // ── the snapshot ──

        [Test]
        public void The_snapshot_says_where_the_NPC_is_how_long_what_it_does_and_how_that_is_going()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var go = b.Memory("go", false);
            var work = b.Composite("Work");
            var walk = work.Probe("Walk");
            var rest = work.Probe("Rest");
            walk.OnOutcome("Refused", rest).When(NpcWhen.True(go));
            work.Start(walk);
            b.Start(work);
            var npc = rig.Start(b);
            npc.Observe = true;
            rig.Tick(2);

            var snap = Snap(npc);
            Assert.AreEqual("b", snap.ProgramName);
            Assert.IsTrue(snap.Started);
            CollectionAssert.AreEqual(new[] { "Work", "Work/Walk" }, snap.Frames.Select(f => f.Path));
            var leaf = snap.Leaves.Single();
            Assert.AreEqual("Walk", leaf.Name);
            Assert.AreEqual("Work", leaf.Parent.Name);
            Assert.AreEqual(NpcStateKind.Composite, leaf.Parent.Kind);
            Assert.AreSame(snap.Root, leaf.Parent.Parent);
            Assert.AreEqual(1, leaf.Depth);
            Assert.AreEqual(2.0, leaf.TimeInState, 1e-6);
            Assert.AreEqual("Probe", leaf.Action);
            Assert.AreEqual("Probe", leaf.ActionClass);
            Assert.AreEqual(NpcFrameStatus.Running, leaf.Status);
            Assert.AreEqual(3.0, snap.WorldTime, 1e-6);
            Assert.AreEqual(3.0, snap.LastTickAt, 1e-6);
            Assert.AreEqual(2, snap.TickCount);

            rig.Outcome("Walk", 0);
            rig.Tick();
            leaf = Snap(npc).Leaves.Single();
            Assert.AreEqual(NpcFrameStatus.Succeeded, leaf.Status, "it ended and waits for the transition that follows");
            Assert.IsTrue(leaf.Finished);
            Assert.AreEqual("Refused", leaf.Outcome);
        }

        [Test]
        public void A_parallel_has_a_leaf_for_each_branch_and_the_main_one_is_told()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var both = b.Parallel("Both");
            var main = both.Branch("Main");
            var side = both.Branch("Side");
            main.Start(main.Probe("M"));
            side.Start(side.Probe("S"));
            b.Start(both);
            var npc = rig.Start(b);
            npc.Observe = true;
            rig.Tick();

            var snap = Snap(npc);
            CollectionAssert.AreEqual(new[] { "M", "S" }, snap.Leaves.Select(l => l.Name));
            var branches = snap.Frames.Where(f => f.IsBranch).ToList();
            Assert.AreEqual(2, branches.Count);
            Assert.IsTrue(branches[0].IsMainBranch);
            Assert.IsFalse(branches[1].IsMainBranch);
            Assert.AreSame(branches[0], snap.Leaves[0].Parent);
            Assert.AreEqual(NpcStateKind.Parallel, branches[0].Parent.Kind);
            Assert.AreEqual("Both/Main/M | Both/Side/S", snap.DescribeActive());
        }

        [Test]
        public void The_events_that_wait_are_told_with_their_age_what_is_left_of_their_time_and_their_payload()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var go = b.Memory("go", false);
            var a = b.Probe("A");
            var c = b.Probe("C");
            a.To(c).On(Shout).When(NpcWhen.True(go));
            b.Start(a);
            var npc = rig.Start(b);
            npc.Observe = true;
            npc.Send(new NpcEvent(Shout).Set("loud", 7));
            rig.Tick();

            var snap = Snap(npc);
            var e = snap.Events.Single();
            Assert.AreEqual("Shout", e.Name);
            Assert.AreEqual(1.0, e.Age, 1e-6);
            Assert.AreEqual(3f, e.KeepFor);
            Assert.AreEqual(2.0, e.Remaining, 1e-6);
            Assert.IsTrue(e.Heard);
            Assert.AreEqual("loud", e.Fields[0].Key);
            Assert.AreEqual(7, e.Fields[0].Value.AsInt);
            Assert.AreEqual("someone", e.Fields[1].Value.AsText);

            rig.Tick(3);
            snap = Snap(npc);
            Assert.IsEmpty(snap.Events);
            CollectionAssert.AreEqual(new[] { NpcEventFate.Received, NpcEventFate.Expired }, snap.EventLog.Select(l => l.Fate));
        }

        [Test]
        public void The_history_remembers_the_last_transitions_and_no_more()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var a = b.State("A").Wait(0f);
            var c = b.State("B").Wait(0f);
            a.OnSuccess(c);
            c.OnSuccess(a);
            b.Start(a);
            var npc = rig.Spawn(b);
            npc.Observe = true;
            for (var i = 0; i < 12; i++) rig.Tick();

            var history = Snap(npc).History;
            Assert.AreEqual(NpcInspector.HistoryCapacity, history.Count);
            Assert.AreEqual(NpcHistoryKind.Transition, history[0].Kind, "the start is long gone");
            for (var i = 1; i < history.Count; i++)
            {
                Assert.GreaterOrEqual(history[i].Tick, history[i - 1].Tick, "the oldest first");
                Assert.AreNotEqual(history[i].FromName, history[i].ToName);
                Assert.AreEqual(history[i - 1].ToName, history[i].FromName, "each starts where the one before ended");
            }
            Assert.AreEqual(Snap(npc).TickCount, history[history.Count - 1].Tick);
        }

        [Test]
        public void The_log_of_events_is_bounded_and_a_queue_that_overflows_is_told_as_lost()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var go = b.Memory("go", false);
            var a = b.Probe("A");
            var c = b.Probe("C");
            a.To(c).On(Hit).When(NpcWhen.True(go));
            b.Start(a);
            var npc = rig.Start(b);
            npc.Observe = true;
            for (var i = 0; i < 40; i++) npc.Send(Hit);

            var snap = Snap(npc);
            Assert.AreEqual(NpcLimits.EventQueue, snap.Events.Count);
            Assert.AreEqual(NpcInspector.EventLogCapacity, snap.EventLog.Count);
            Assert.IsTrue(snap.EventLog.Any(e => e.Fate == NpcEventFate.Lost));
            Assert.AreEqual(1, rig.Warnings.Count);
        }

        [Test]
        public void Starting_over_and_a_restored_state_are_in_the_history()
        {
            var rig = new NpcRig();
            var npc = rig.Spawn(Simple(out _));
            npc.Observe = true;
            rig.Tick();
            Assert.AreEqual(NpcHistoryKind.Started, Snap(npc).History.Single().Kind);

            npc.Restart();
            rig.Tick();
            CollectionAssert.AreEqual(new[] { NpcHistoryKind.Started, NpcHistoryKind.Restarted }, Snap(npc).History.Select(h => h.Kind));

            var save = rig.World.Save();
            rig.World.Load(save);
            var snap = Snap(npc);
            Assert.AreEqual(NpcHistoryKind.Restored, snap.History[snap.History.Count - 1].Kind);
            Assert.AreSame(npc.LastRestore, snap.LastRestore);
        }

        // ── memory ──

        private static BrainBuilder Memories(out NpcVar hp, out NpcVar speed, out NpcVar limit, out NpcVar target, out NpcVar alarm)
        {
            var b = new BrainBuilder("b");
            hp = b.Memory("hp", 10);
            speed = b.Memory("speed", 1.5f);
            b.Memory("name", "x");
            b.Memory("flag", false);
            b.Memory("quest", NpcValue.Quest(Guid.Empty));
            b.Memory("spot", NpcValue.Position(0, 0, 0));
            limit = b.Param("limit", 3);
            target = b.Memory("target", NpcValue.Zero(NpcValueType.Entity));
            alarm = b.Shared("alarm", false);
            b.Start(b.Probe("A"));
            return b;
        }

        [Test]
        public void Memory_is_set_through_the_snapshot_API_with_the_type_of_the_variable()
        {
            var rig = new NpcRig();
            var npc = rig.Start(Memories(out var hp, out var speed, out var limit, out var target, out var alarm));
            var p = npc.Program;

            Assert.AreEqual(NpcSetResult.Ok, NpcInspector.TrySetVariable(npc, p.FindVariable("hp"), NpcValue.Int(5)));
            Assert.AreEqual(5, npc.Get(hp).AsInt);
            Assert.AreEqual(NpcSetResult.Ok, NpcInspector.TrySetVariable(npc, p.FindVariable("speed"), NpcValue.Int(2)), "an Int fits a Float");
            Assert.AreEqual(2f, npc.Get(speed).AsFloat);
            Assert.AreEqual(NpcValueType.Float, npc.Get(speed).Type);
            Assert.AreEqual(NpcSetResult.WrongType, NpcInspector.TrySetVariable(npc, p.FindVariable("hp"), NpcValue.Float(1.5f)), "a Float does not fit an Int");
            Assert.AreEqual(NpcSetResult.WrongType, NpcInspector.TrySetVariable(npc, p.FindVariable("hp"), NpcValue.Bool(true)));
            Assert.AreEqual(NpcSetResult.WrongType, NpcInspector.TrySetVariable(npc, p.FindVariable("hp"), default));
            Assert.AreEqual(NpcSetResult.WrongType, NpcInspector.TrySetVariable(npc, p.FindVariable("quest"), NpcValue.Item(Guid.NewGuid())), "a reference to another kind of thing");
            Assert.AreEqual(5, npc.Get(hp).AsInt, "a refusal changes nothing");
            Assert.AreEqual(NpcSetResult.ReadOnly, NpcInspector.TrySetVariable(npc, p.FindVariable("limit"), NpcValue.Int(9)), "a parameter is read by the brain, not set");
            Assert.AreEqual(3, npc.Get(limit).AsInt);
            Assert.AreEqual(NpcSetResult.ReadOnly, NpcInspector.TrySetVariable(npc, p.FindVariable("target"), NpcValue.Entity(new object())));
            Assert.AreEqual(NpcSetResult.NoSuchVariable, NpcInspector.TrySetVariable(npc, 99, NpcValue.Int(1)));
            Assert.AreEqual(NpcSetResult.NoSuchVariable, NpcInspector.TrySetVariable(npc, -1, NpcValue.Int(1)));

            Assert.AreEqual(NpcSetResult.Ok, NpcInspector.TrySetVariable(npc, p.FindVariable("alarm"), NpcValue.Bool(true)));
            Assert.IsTrue(npc.Get(alarm).AsBool, "a variable of the whole world is set in the world");
            Assert.IsTrue(rig.World.GetShared(alarm).AsBool);

            var snap = Snap(npc);
            Assert.AreEqual("5", snap.FindVariable("hp").Text);
            Assert.IsTrue(snap.FindVariable("hp").Editable);
            Assert.IsFalse(snap.FindVariable("limit").Editable);
            Assert.IsFalse(snap.FindVariable("target").Editable);
            Assert.AreEqual(NpcScope.Shared, snap.FindVariable("alarm").Scope);
            Assert.AreEqual(NpcScope.Param, snap.FindVariable("limit").Scope);
        }

        [Test]
        public void Text_that_a_person_typed_is_read_as_the_type_of_the_variable_or_refused()
        {
            var rig = new NpcRig();
            var npc = rig.Start(Memories(out var hp, out var speed, out _, out _, out _));
            var p = npc.Program;
            string say;

            Assert.AreEqual(NpcSetResult.Ok, NpcInspector.TrySetVariable(npc, p.FindVariable("hp"), " 12 ", out say));
            Assert.AreEqual(12, npc.Get(hp).AsInt);
            Assert.AreEqual(NpcSetResult.BadText, NpcInspector.TrySetVariable(npc, p.FindVariable("hp"), "twelve", out say));
            StringAssert.Contains("Int", say);
            Assert.AreEqual(NpcSetResult.BadText, NpcInspector.TrySetVariable(npc, p.FindVariable("hp"), "1.5", out say), "an Int is whole");
            Assert.AreEqual(12, npc.Get(hp).AsInt);
            Assert.AreEqual(NpcSetResult.Ok, NpcInspector.TrySetVariable(npc, p.FindVariable("speed"), "2,25", out say), "a comma is read as a point");
            Assert.AreEqual(2.25f, npc.Get(speed).AsFloat);
            Assert.AreEqual(NpcSetResult.BadText, NpcInspector.TrySetVariable(npc, p.FindVariable("speed"), "NaN", out say));
            Assert.AreEqual(NpcSetResult.Ok, NpcInspector.TrySetVariable(npc, p.FindVariable("flag"), "yes", out say));
            Assert.IsTrue(npc.Get("flag").AsBool);
            Assert.AreEqual(NpcSetResult.BadText, NpcInspector.TrySetVariable(npc, p.FindVariable("flag"), "maybe", out say));
            Assert.AreEqual(NpcSetResult.Ok, NpcInspector.TrySetVariable(npc, p.FindVariable("name"), "Eri", out say));
            Assert.AreEqual("Eri", npc.Get("name").AsText);
            Assert.AreEqual(NpcSetResult.Ok, NpcInspector.TrySetVariable(npc, p.FindVariable("spot"), "(1, 2.5, -3)", out say));
            Assert.AreEqual(new NpcPosition(1, 2.5f, -3), npc.Get("spot").AsPosition);
            Assert.AreEqual(NpcSetResult.BadText, NpcInspector.TrySetVariable(npc, p.FindVariable("spot"), "1, 2", out say));
            var id = Guid.NewGuid();
            Assert.AreEqual(NpcSetResult.Ok, NpcInspector.TrySetVariable(npc, p.FindVariable("quest"), id.ToString("D"), out say));
            Assert.AreEqual(id, npc.Get("quest").AsId);
            Assert.AreEqual(NpcSetResult.Ok, NpcInspector.TrySetVariable(npc, p.FindVariable("quest"), "", out say), "no text is no reference");
            Assert.AreEqual(Guid.Empty, npc.Get("quest").AsId);
            Assert.AreEqual(NpcSetResult.BadText, NpcInspector.TrySetVariable(npc, p.FindVariable("quest"), "not a guid", out say));
            Assert.AreEqual(NpcSetResult.ReadOnly, NpcInspector.TrySetVariable(npc, p.FindVariable("limit"), "4", out say));
            StringAssert.Contains("parameter", say);
            Assert.AreEqual(NpcSetResult.BadText, NpcInspector.TrySetVariable(npc, p.FindVariable("target"), "x", out say), "an object of the game has no text");
        }

        [Test]
        public void Memory_is_not_set_from_inside_a_tick()
        {
            var rig = new NpcRig();
            NpcSetResult? answer = null;
            string refused = null;
            var b = Memories(out _, out _, out _, out _, out _);
            rig.Entering = (name, ctx) =>
            {
                answer = NpcInspector.TrySetVariable(ctx.Instance, 0, NpcValue.Int(1));
                NpcInspector.TryEnterState(ctx.Instance, 1, out refused);
            };
            rig.Spawn(b);
            rig.Tick();

            Assert.AreEqual(NpcSetResult.Busy, answer);
            StringAssert.Contains("ticked", refused);
        }

        // ── events by name ──

        [Test]
        public void An_event_is_sent_by_name_with_values_for_some_of_its_fields_and_the_others_take_their_defaults()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var heard = b.Memory("heard", 0);
            var who = b.Memory("who", "nobody");
            var a = b.Probe("A");
            var c = b.Probe("C");
            a.To(c).On(Shout).Set(heard, NpcArg.Field("loud")).Set(who, NpcArg.Field("who"));
            b.Start(a);
            var npc = rig.Start(b);

            Assert.IsTrue(rig.World.Send(npc, "Shout", new Dictionary<string, NpcValue> { { "loud", NpcValue.Int(9) } }));
            rig.Tick();
            Assert.IsTrue(npc.IsActive("C"));
            Assert.AreEqual(9, npc.Get(heard).AsInt);
            Assert.AreEqual("someone", npc.Get(who).AsText);

            var other = rig.Start(b);
            Assert.IsTrue(NpcInspector.TrySend(other, "Shout", null, out var error), error);
            Assert.IsFalse(NpcInspector.TrySend(other, "Nothing", null, out error));
            StringAssert.Contains("does not listen", error);
            Assert.IsFalse(NpcInspector.TrySend(other, "Shout", new Dictionary<string, NpcValue> { { "volume", NpcValue.Int(1) } }, out error));
            StringAssert.Contains("no field", error);
            Assert.IsFalse(NpcInspector.TrySend(other, "Shout", new Dictionary<string, NpcValue> { { "loud", NpcValue.Text("very") } }, out error));
            StringAssert.Contains("Int", error);
            Assert.IsFalse(rig.World.Send(other, "Nothing"));
            rig.World.Remove(other);
            Assert.IsFalse(NpcInspector.TrySend(other, "Shout", null, out error));
        }

        // ── pause and step ──

        [Test]
        public void A_paused_world_ticks_nothing_and_what_passed_meanwhile_is_not_its_time()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var a = b.Probe("A");
            var c = b.Probe("C");
            a.To(c).When(NpcWhen.After(5f));
            b.Start(a);
            var npc = rig.Start(b);                   // entered A at 1
            rig.World.Paused = true;
            Assert.AreEqual(string.Empty, rig.Step(100));
            Assert.AreEqual(1.0, rig.World.Now, 1e-9, "its clock stood still");
            Assert.AreEqual(0, rig.World.LastTicked);
            Assert.IsTrue(Snap(npc).WorldPaused);

            rig.World.Paused = false;
            Assert.AreEqual("A", rig.Step(1), "it goes on at once");
            Assert.AreEqual(2.0, rig.World.Now, 1e-9, "one second more, not a hundred");
            Assert.IsTrue(npc.IsActive("A"), "a hundred seconds of looking at it were not time in the state");
            for (var i = 0; i < 3; i++) rig.Tick();
            Assert.IsTrue(npc.IsActive("A"));
            rig.Tick();
            Assert.IsTrue(npc.IsActive("C"), "after the five seconds that did pass");
        }

        [Test]
        public void A_step_ticks_what_is_due_once_and_the_world_stands_still_again()
        {
            var rig = new NpcRig();
            var npc = rig.Start(Simple(out _));
            rig.World.Paused = true;
            Assert.AreEqual(string.Empty, rig.Step());

            rig.World.StepOnce();
            Assert.AreEqual("A", rig.Step(0.5), "one tick");
            Assert.AreEqual(1.5, rig.World.Now, 1e-9, "by the length of the frame");
            Assert.IsTrue(rig.World.Paused);
            Assert.AreEqual(string.Empty, rig.Step(0.5), "and it stands still again");
            Assert.AreEqual(1.5, rig.World.Now, 1e-9);

            rig.World.StepSeconds = 0.25;
            rig.World.StepOnce();
            Assert.AreEqual("A", rig.Step(7));
            Assert.AreEqual(1.75, rig.World.Now, 1e-9, "or by the step that was asked for");

            var running = new NpcRig();
            running.Start(Simple(out _));
            running.World.StepOnce();
            Assert.IsTrue(running.World.Paused, "a step pauses a world that runs");
            Assert.AreEqual("A", running.Step());
            Assert.AreEqual(string.Empty, running.Step());
        }

        [Test]
        public void An_instance_that_is_held_is_not_ticked_and_the_others_are()
        {
            var rig = new NpcRig();
            var ticks = new Dictionary<string, int>();
            rig.Ticking = (name, ctx) => ticks[ctx.Instance.Id] = (ticks.TryGetValue(ctx.Instance.Id, out var n) ? n : 0) + 1;
            var first = rig.Start(Simple(out _));
            var second = rig.Start(Simple(out _));
            ticks.Clear();

            first.Paused = true;
            rig.Tick();
            rig.Tick();
            Assert.IsFalse(ticks.ContainsKey(first.Id));
            Assert.AreEqual(2, ticks[second.Id]);
            Assert.IsTrue(Snap(first).InstancePaused);
            Assert.AreEqual(1, rig.World.LastTicked);

            first.Paused = false;
            rig.Tick();
            Assert.AreEqual(1, ticks[first.Id]);
        }

        // ── breakpoints ──

        private static BrainProgram GoesToB(out long keyOfB)
        {
            var b = new BrainBuilder("b");
            var go = b.Memory("go", false);
            var a = b.Probe("A");
            var c = b.Probe("B");
            a.To(c).When(NpcWhen.True(go));
            b.Start(a);
            var program = b.Build();
            keyOfB = program.State(program.FindState("B")).Key;
            return program;
        }

        [Test]
        public void A_breakpoint_stops_the_world_where_a_state_is_entered_and_the_instances_that_were_due_wait()
        {
            var rig = new NpcRig();
            var program = GoesToB(out var key);
            var all = Enumerable.Range(0, 3).Select(_ => rig.World.Spawn(program)).ToList();
            rig.Tick(); // each enters its start
            foreach (var n in all) n.Set("go", true);
            var hits = new List<(NpcInstance, int)>();
            rig.World.BreakpointHit += (npc, state) => hits.Add((npc, state));
            all[0].Observe = true;
            rig.World.AddBreakpoint(key);

            rig.Tick();
            Assert.AreEqual(1, hits.Count);
            Assert.AreSame(all[0], hits[0].Item1);
            Assert.AreEqual("B", program.State(hits[0].Item2).Path);
            Assert.IsTrue(rig.World.Paused, "the world is stopped");
            Assert.AreEqual(1, rig.World.LastTicked);
            Assert.AreEqual(2, rig.World.LastDeferred);
            Assert.IsTrue(all[0].IsActive("B"));
            Assert.IsTrue(all[1].IsActive("A") && all[2].IsActive("A"), "the others were due and did not get their turn");
            Assert.AreEqual(1, rig.World.Breakpoints.Single().Hits);
            Assert.IsTrue(Snap(all[0]).History.Any(h => h.Kind == NpcHistoryKind.Breakpoint));

            rig.World.RemoveBreakpoint(key);
            rig.World.Paused = false;
            rig.Tick();
            Assert.IsTrue(all.All(n => n.IsActive("B")), "they are ticked when the world goes on");
            Assert.AreEqual(1, hits.Count);
        }

        [Test]
        public void A_breakpoint_of_one_instance_stops_only_for_it_and_goes_with_it()
        {
            var rig = new NpcRig();
            var program = GoesToB(out var key);
            var all = Enumerable.Range(0, 3).Select(_ => rig.World.Spawn(program)).ToList();
            rig.Tick();
            foreach (var n in all) n.Set("go", true);
            var hits = new List<NpcInstance>();
            rig.World.BreakpointHit += (npc, state) => hits.Add(npc);
            var stop = rig.World.AddBreakpoint(key, all[2]);
            Assert.AreSame(stop, rig.World.AddBreakpoint(key, all[2]), "the same one is not added twice");
            Assert.IsTrue(rig.World.HasBreakpoint(key, all[2]));
            Assert.IsFalse(rig.World.HasBreakpoint(key));

            rig.Tick();
            CollectionAssert.AreEqual(new[] { all[2] }, hits);
            Assert.IsTrue(all[0].IsActive("B") && all[1].IsActive("B") && all[2].IsActive("B"));
            Assert.IsTrue(rig.World.Paused);

            rig.World.Remove(all[2]);
            Assert.IsEmpty(rig.World.Breakpoints, "an instance that is gone takes its breakpoints with it");
            rig.World.AddBreakpoint(7);
            rig.World.ClearBreakpoints();
            Assert.IsEmpty(rig.World.Breakpoints);
        }

        [Test]
        public void A_handler_of_the_breakpoint_that_throws_does_not_break_the_tick()
        {
            var rig = new NpcRig();
            var program = GoesToB(out var key);
            var npc = rig.World.Spawn(program);
            rig.Tick();
            npc.Set("go", true);
            rig.World.BreakpointHit += (n, s) => throw new InvalidOperationException("monitor broke");
            rig.World.AddBreakpoint(key);
            rig.Tick();
            Assert.IsTrue(npc.IsActive("B"));
            Assert.IsTrue(rig.World.Paused);
            Assert.AreEqual(1, rig.Errors.Count);
        }

        // ── entering a state ──

        private static BrainBuilder Town(out NpcStateBuilder patrol)
        {
            var b = new BrainBuilder("town");
            patrol = b.Probe("Patrol");
            var work = b.Composite("Work");
            var prep = work.Probe("Prep");
            work.Probe("Hammer");
            work.Start(prep);
            var both = b.Parallel("Both");
            var main = both.Branch("Main");
            var side = both.Branch("Side");
            main.Start(main.Probe("M1"));
            main.Probe("M2");
            side.Start(side.Probe("S1"));
            side.Probe("S2");
            b.Any(b.Probe("Talk")).On(Talk).Interrupt();
            b.Start(patrol);
            return b;
        }

        private static long KeyOf(NpcInstance npc, string path) => npc.Program.State(npc.Program.FindState(path)).Key;

        [Test]
        public void A_state_is_entered_by_its_key_with_the_states_around_it_and_not_the_start_of_what_is_around()
        {
            var rig = new NpcRig();
            var npc = rig.Start(Town(out _));
            npc.Observe = true;

            Assert.IsTrue(NpcInspector.TryEnterState(npc, KeyOf(npc, "Work/Hammer"), out var error), error);
            Assert.AreEqual("xPatrol +Hammer", rig.Take(), "Prep is not entered: the way is made to the state asked for");
            Assert.IsTrue(npc.IsActive("Work"));
            Assert.AreEqual("Work/Hammer", npc.DescribeActive());
            Assert.AreEqual(NpcHistoryKind.Forced, Snap(npc).History.Last().Kind);
            Assert.AreEqual("entered by a tool", Snap(npc).History.Last().Trigger);

            Assert.IsTrue(NpcInspector.TryEnterState(npc, KeyOf(npc, "Work/Prep"), out error), error);
            Assert.AreEqual("xHammer +Prep", rig.Take(), "inside the same composite only the state changes");

            Assert.IsTrue(NpcInspector.TryEnterState(npc, KeyOf(npc, "Work/Prep"), out error), error);
            Assert.AreEqual("xPrep +Prep", rig.Take(), "a state that is active is entered again");

            Assert.IsTrue(NpcInspector.TryEnterState(npc, KeyOf(npc, "Both/Side/S2"), out error), error);
            CollectionAssert.AreEquivalent(new[] { "xPrep", "+M1", "+S2" }, rig.Take().Split(' '), "the other branch starts as always, this one where it was asked to");
            Assert.AreEqual("Both/Main/M1 | Both/Side/S2", npc.DescribeActive());

            rig.Tick();
            Assert.AreEqual("M1 S2", rig.Take(), "and it goes on from there");
        }

        [Test]
        public void Entering_a_state_gives_up_the_interrupts_of_its_level()
        {
            var rig = new NpcRig();
            var npc = rig.Start(Town(out _));
            npc.Send(Talk);
            rig.Tick();
            Assert.AreEqual(1, npc.InterruptDepth);
            rig.Take();

            Assert.IsTrue(NpcInspector.TryEnterState(npc, KeyOf(npc, "Work/Hammer"), out var error), error);
            Assert.AreEqual(0, npc.InterruptDepth);
            CollectionAssert.AreEquivalent(new[] { "xTalk", "xPatrol", "+Hammer" }, rig.Take().Split(' '));
        }

        [Test]
        public void Entering_a_state_is_refused_when_it_cannot_be_done_and_says_why()
        {
            var rig = new NpcRig();
            var program = Town(out _).Build();
            var npc = rig.World.Spawn(program);
            Assert.IsFalse(NpcInspector.TryEnterState(npc, KeyOf(npc, "Work/Hammer"), out var error), "before the first tick");
            StringAssert.Contains("not started", error);

            rig.Tick();
            Assert.IsFalse(NpcInspector.TryEnterState(npc, 123456789L, out error));
            StringAssert.Contains("no state", error);
            Assert.IsFalse(NpcInspector.TryEnterState(npc, 0, out error));
            Assert.IsFalse(NpcInspector.TryEnterState(npc, 99, out error));
            Assert.IsTrue(NpcInspector.TryEnterState(npc, npc.Program.FindState("Both/Side/S1"), out error), error);
            Assert.IsFalse(NpcInspector.TryEnterState(npc, npc.Program.FindState("Both/Main"), out error), "the branch of a parallel that is running");
            StringAssert.Contains("parallel", error);

            rig.World.Remove(npc);
            Assert.IsFalse(NpcInspector.TryEnterState(npc, KeyOf(npc, "Work/Hammer"), out error));
        }

        [Test]
        public void A_sleeping_NPC_that_is_put_in_a_state_is_woken_to_run_it()
        {
            var rig = new NpcRig();
            var npc = rig.Start(Town(out _));
            npc.TickClass = NpcTickClass.Asleep;
            rig.Tick();
            Assert.AreEqual(string.Empty, rig.Take());

            Assert.IsTrue(NpcInspector.TryEnterState(npc, KeyOf(npc, "Work/Hammer"), out var error), error);
            rig.Take();
            rig.Tick();
            Assert.AreEqual("Hammer", rig.Take());
        }

        [Test]
        public void Entering_a_state_in_a_side_branch_that_has_ended_makes_it_run_again()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var both = b.Parallel("Both");
            var main = both.Branch("Main");
            var side = both.Branch("Side");
            main.Start(main.Probe("M"));
            var s1 = side.Probe("S1");
            side.Probe("S2");
            side.Start(s1);
            b.Start(both);
            var npc = rig.Start(b);
            rig.Succeed("S1");
            rig.Tick(); // the side branch ends and only stops; the main one goes on
            rig.Take();
            Assert.IsTrue(Snap(npc).Frames.Single(f => f.Name == "Side").Finished);

            Assert.IsTrue(NpcInspector.TryEnterState(npc, KeyOf(npc, "Both/Side/S2"), out var error), error);
            Assert.AreEqual("+S2", rig.Take());
            Assert.IsFalse(Snap(npc).Frames.Single(f => f.Name == "Side").Finished);
            rig.Tick();
            Assert.AreEqual("M S2", rig.Take(), "the state that was entered is ticked");
        }

        [Test]
        public void Entering_a_state_of_a_composite_that_waits_for_the_transition_after_it_makes_it_run_again()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var go = b.Memory("go", false);
            var work = b.Composite("Work");
            var prep = work.Probe("Prep");
            work.Probe("Hammer");
            work.Start(prep);
            work.OnSuccess(b.Probe("After")).When(NpcWhen.True(go));
            b.Start(work);
            var npc = rig.Start(b);
            rig.Succeed("Prep");
            rig.Tick(); // the composite ended and waits
            rig.Take();
            Assert.IsTrue(Snap(npc).FindFrame(npc.Program.FindState("Work")).Finished);

            Assert.IsTrue(NpcInspector.TryEnterState(npc, KeyOf(npc, "Work/Hammer"), out var error), error);
            Assert.IsFalse(Snap(npc).FindFrame(npc.Program.FindState("Work")).Finished);
            rig.Take();
            rig.Tick();
            Assert.AreEqual("Hammer", rig.Take());
        }

        [Test]
        public void A_parallel_that_has_ended_is_entered_again_as_a_whole_when_a_state_in_it_is_asked_for()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var go = b.Memory("go", false);
            var both = b.Parallel("Both");
            var main = both.Branch("Main");
            var side = both.Branch("Side");
            var m1 = main.Probe("M1");
            main.Start(m1);
            side.Start(side.Probe("S1"));
            both.OnSuccess(b.Probe("After")).When(NpcWhen.True(go));
            b.Start(both);
            var npc = rig.Start(b);
            rig.Succeed("M1");
            rig.Tick(); // the main branch ends, so does the parallel, and waits
            rig.Take();

            Assert.IsTrue(NpcInspector.TryEnterState(npc, KeyOf(npc, "Both/Side/S1"), out var error), error);
            rig.Take();
            rig.Tick();
            Assert.AreEqual("M1 S1", rig.Take());
        }

        [Test]
        public void An_instance_that_is_held_is_not_moved_by_the_game_ticking_it_either()
        {
            var rig = new NpcRig();
            var npc = rig.Start(Simple(out _));
            rig.Take();
            npc.Paused = true;
            rig.World.Tick(npc, 10);
            Assert.AreEqual(string.Empty, rig.Take());
            Assert.AreEqual(1.0, rig.World.Now, 1e-9);
            npc.Paused = false;
            rig.World.Tick(npc, 11);
            Assert.AreEqual("A", rig.Take());
        }

        [Test]
        public void After_a_load_what_was_judged_before_is_not_said_to_be_judged_in_the_last_tick()
        {
            var rig = new NpcRig();
            var npc = rig.Start(Simple(out _));
            npc.Observe = true;
            rig.Tick();
            Assert.IsTrue(Snap(npc).Transitions.Single().Judged);

            rig.World.Load(rig.World.Save());
            var t = Snap(npc).Transitions.Single();
            Assert.AreEqual(NpcTransitionVerdict.NotJudged, t.Verdict);
            Assert.IsFalse(t.Judged);
            rig.Tick();
            Assert.IsTrue(Snap(npc).Transitions.Single().Judged);
        }

        [Test]
        public void A_text_keeps_its_spaces_and_an_enum_is_checked_against_its_options_when_they_are_known()
        {
            Assert.IsTrue(NpcInspector.TryParse(NpcValueType.Text, "  hi ", out var text));
            Assert.AreEqual("  hi ", text.AsText);
            Assert.IsTrue(NpcInspector.TryParse(NpcValueType.Text, null, out text));
            Assert.AreEqual(string.Empty, text.AsText);
            Assert.IsTrue(NpcInspector.TryParse(NpcValueType.Enum, "7", out _), "options not known: any whole number");
            Assert.IsTrue(NpcInspector.TryParse(NpcValueType.Enum, "2", out _, 3));
            Assert.IsFalse(NpcInspector.TryParse(NpcValueType.Enum, "3", out _, 3));
            Assert.IsFalse(NpcInspector.TryParse(NpcValueType.Enum, "-1", out _, 3));

            var rig = new NpcRig();
            var npc = rig.Start(Memories(out _, out _, out _, out _, out _));
            Assert.AreEqual(NpcSetResult.Ok, NpcInspector.TrySetVariable(npc, npc.Program.FindVariable("name"), " Eri ", out _));
            Assert.AreEqual(" Eri ", npc.Get("name").AsText);
        }

        // ── nothing is paid for it when it is off ──

        [Test]
        public void A_steady_tick_allocates_nothing_with_the_monitor_off_and_with_it_on()
        {
            var crowd = new NpcCrowd(50, true, false);
            crowd.Run(5100);
            TestDelegate off = () => crowd.Run(1700);
            Assert.That(off, Is.Not.AllocatingGCMemory(), "off");

            crowd.World.AddBreakpoint(424242); // a breakpoint nobody reaches costs a look at a short list, not memory
            crowd.Run(5100);
            Assert.That(off, Is.Not.AllocatingGCMemory(), "a breakpoint that is never hit");
            crowd.World.ClearBreakpoints();

            crowd.World.Debug = true; // the recorders are made here
            crowd.Run(5100);
            TestDelegate on = () => crowd.Run(1700);
            Assert.That(on, Is.Not.AllocatingGCMemory(), "recording");
            var snap = Snap(crowd.First);
            Assert.IsTrue(snap.Observed);
            Assert.IsTrue(snap.Transitions.Any(t => t.Verdict != NpcTransitionVerdict.NotJudged), "and it did record");
            Assert.Greater(snap.History.Count, 0);
            Assert.AreEqual(0, crowd.Complaints);

            crowd.World.Paused = true;
            var clock = 1e6;
            TestDelegate paused = () =>
            {
                for (var i = 0; i < 200; i++) crowd.World.Update(clock += 0.02); // (not Run: it sends events, and a world that does not tick keeps them)
            };
            Assert.That(paused, Is.Not.AllocatingGCMemory(), "a paused world");
        }

        [Test]
        public void Recording_and_breakpoints_are_one_test_of_a_field_when_they_are_off()
        {
            var rig = new NpcRig();
            var npc = rig.Start(Simple(out _));
            Assert.IsFalse(npc.IsObserved);
            Assert.IsFalse(rig.World.Debug);
            Assert.IsFalse(rig.World.Paused);
            Assert.IsFalse(npc.Paused);
            Assert.IsEmpty(rig.World.Breakpoints);
            Assert.IsFalse(rig.World.IsTicking);
        }
    }
}
