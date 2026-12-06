using Loreman.Npc;
using NUnit.Framework;

namespace Loreman.Dialogues.Tests
{
    /// <summary>The order of a tick, levels, finishing and parallels (Loreman's docs/NPC.ru.md §2.1).</summary>
    public class NpcTreeTests
    {
        private static NpcWhen On(NpcVar flag) => NpcWhen.True(flag);

        [Test]
        public void The_first_tick_enters_the_start_path_outer_first_and_ticks_nothing_yet()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var outer = b.Composite("Outer");
            outer.Probe("A");
            var npc = rig.Spawn(b);
            Assert.AreEqual(string.Empty, npc.DescribeActive());

            Assert.AreEqual("+A", rig.Step());
            Assert.AreEqual("Outer/A", npc.DescribeActive());
            Assert.AreEqual("A", rig.Step());
        }

        [Test]
        public void The_start_is_the_first_state_nothing_leads_to_unless_one_is_chosen()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var second = b.Probe("Second");
            var first = b.Probe("First");
            first.OnSuccess(second);
            Assert.AreEqual("First", rig.Spawn(b).Program.State(2).Name);
            Assert.AreEqual("+First", rig.Step());

            var chosen = new NpcRig();
            b.Start(second);
            chosen.Spawn(b);
            Assert.AreEqual("+Second", chosen.Step());
        }

        [Test]
        public void A_transition_replaces_the_action_which_ticks_from_the_next_tick()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var go = b.Memory("go", false);
            var a = b.Probe("A");
            var c = b.Probe("C");
            a.To(c).When(On(go));
            var npc = rig.Start(b);

            Assert.AreEqual("A", rig.Step());
            npc.Set(go, true);
            Assert.AreEqual("xA +C", rig.Step());
            Assert.AreEqual("C", rig.Step());
        }

        [Test]
        public void An_outer_transition_wins_over_an_inner_one()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var go = b.Memory("go", false);
            var outer = b.Composite("Outer");
            var a = outer.Probe("A");
            var inner = outer.Probe("Inner");
            var away = b.Probe("Away");
            a.To(inner).When(On(go));
            outer.To(away).When(On(go));
            var npc = rig.Start(b);

            npc.Set(go, true);
            Assert.AreEqual("xA +Away", rig.Step());
        }

        [Test]
        public void On_one_level_global_transitions_are_checked_before_local_ones()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var go = b.Memory("go", false);
            var a = b.Probe("A");
            var local = b.Probe("Local");
            var global = b.Probe("Global");
            a.To(local).When(On(go)).Priority(100);
            b.Any(global).When(On(go));
            var npc = rig.Start(b);

            npc.Set(go, true);
            Assert.AreEqual("xA +Global", rig.Step());
        }

        [Test]
        public void Globals_of_an_outer_level_come_before_everything_inside()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var go = b.Memory("go", false);
            var outer = b.Composite("Outer");
            outer.Probe("A");
            var innerGlobal = outer.Probe("InnerGlobal");
            var outerGlobal = b.Probe("OuterGlobal");
            outer.Any(innerGlobal).When(On(go));
            b.Any(outerGlobal).When(On(go));
            var npc = rig.Start(b);

            npc.Set(go, true);
            Assert.AreEqual("xA +OuterGlobal", rig.Step());
        }

        [Test]
        public void A_higher_priority_is_checked_first_and_equal_ones_in_the_order_they_were_added()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var go = b.Memory("go", false);
            var a = b.Probe("A");
            var low = b.Probe("Low");
            var high = b.Probe("High");
            var second = b.Probe("AlsoHigh");
            a.To(low).When(On(go));
            a.To(high).When(On(go)).Priority(5);
            a.To(second).When(On(go)).Priority(5);
            var npc = rig.Start(b);

            npc.Set(go, true);
            Assert.AreEqual("xA +High", rig.Step());
        }

        [Test]
        public void A_global_transition_does_not_enter_its_active_target_again_unless_it_may()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var go = b.Memory("go", false);
            var again = b.Memory("again", false);
            var a = b.Probe("A");
            b.Any(a).When(On(go));
            b.Any(a).When(On(again)).Reenter();
            var npc = rig.Start(b);

            npc.Set(go, true);
            Assert.AreEqual("A", rig.Step());
            npc.Set(again, true);
            Assert.AreEqual("xA +A", rig.Step());
        }

        // ── one walk for transitions with and without an event ──

        private static readonly NpcEventType Talk = new NpcEventType("Talk");

        [Test]
        public void A_transition_without_an_event_takes_its_rank_in_the_walk_of_an_event()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var flag = b.Memory("flag", false);
            var patrol = b.Probe("Patrol");
            b.Any(b.Probe("Talk")).On(Talk);
            b.Any(b.Probe("Sleep")).When(On(flag)).Priority(10);
            b.Start(patrol);
            var npc = rig.Start(b);

            npc.Set(flag, true);
            npc.Send(Talk);
            Assert.AreEqual("xPatrol +Sleep", rig.Step());
            Assert.AreEqual(0, npc.PendingEvents);
            // while its condition holds, what ranks below it does not pull the NPC away
            npc.Send(Talk);
            Assert.AreEqual("Sleep", rig.Step());
            npc.Set(flag, false);
            npc.Send(Talk);
            Assert.AreEqual("xSleep +Talk", rig.Step());
        }

        [Test]
        public void Two_conditions_that_both_hold_leave_the_npc_with_the_higher_one()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var night = b.Memory("night", false);
            var hungry = b.Memory("hungry", false);
            var patrol = b.Probe("Patrol");
            b.Any(b.Probe("Sleep")).When(On(night)).Priority(10);
            b.Any(b.Probe("Eat")).When(On(hungry));
            b.Start(patrol);
            var npc = rig.Start(b);

            npc.Set(night, true);
            npc.Set(hungry, true);
            Assert.AreEqual("xPatrol +Sleep", rig.Step());
            Assert.AreEqual("Sleep", rig.Step());
            Assert.AreEqual("Sleep", rig.Step());
            npc.Set(night, false);
            Assert.AreEqual("xSleep +Eat", rig.Step());
        }

        [Test]
        public void A_condition_that_has_used_up_its_fires_holds_nothing()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var flag = b.Memory("flag", false);
            var patrol = b.Probe("Patrol");
            b.Any(b.Probe("Talk")).On(Talk);
            b.Any(b.Probe("Sleep")).When(On(flag)).Priority(10).MaxFires(1);
            b.Start(patrol);
            var npc = rig.Start(b);

            npc.Set(flag, true);
            rig.Tick();
            npc.Send(Talk);
            Assert.AreEqual("xSleep +Talk", rig.Step());
        }

        [Test]
        public void A_condition_on_the_time_in_the_state_holds_nothing_for_whatever_comes_next_starts_at_zero()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var patrol = b.Probe("Patrol");
            b.Any(b.Probe("Talk")).On(Talk);
            b.Any(b.Probe("Rest")).When(NpcWhen.After(5f)).Priority(10);
            b.Start(patrol);
            var npc = rig.Start(b);

            Assert.AreEqual("xPatrol +Rest", rig.Step(6));
            rig.Tick(6);
            npc.Send(Talk);
            Assert.AreEqual("xRest +Talk", rig.Step());
        }

        [Test]
        public void An_outer_transition_without_an_event_wins_over_an_inner_one_that_hears_the_event()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var flag = b.Memory("flag", false);
            var outer = b.Composite("Outer");
            var a = outer.Probe("A");
            a.To(outer.Probe("Inner")).On(Talk);
            outer.To(b.Probe("Away")).When(On(flag));
            var npc = rig.Start(b);

            npc.Set(flag, true);
            npc.Send(Talk);
            Assert.AreEqual("xA +Away", rig.Step());
        }

        [Test]
        public void Within_a_kind_priority_decides_between_a_condition_and_an_event()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var flag = b.Memory("flag", false);
            var a = b.Probe("A");
            a.To(b.Probe("Heard")).On(Talk);
            a.To(b.Probe("Flagged")).When(On(flag)).Priority(5);
            b.Start(a);
            var npc = rig.Start(b);

            npc.Set(flag, true);
            npc.Send(Talk);
            Assert.AreEqual("xA +Flagged", rig.Step());
        }

        [Test]
        public void A_transition_without_an_event_does_not_take_the_event_which_is_walked_again()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var flag = b.Memory("flag", false);
            var a = b.Probe("A");
            var c = b.Probe("C");
            a.To(c).When(On(flag));
            c.To(b.Probe("D")).On(Talk);
            b.Start(a);
            var npc = rig.Start(b);

            npc.Set(flag, true);
            npc.Send(Talk);
            Assert.AreEqual("xA +C xC +D", rig.Step());
        }

        [Test]
        public void The_budget_bounds_the_walks_of_an_event_and_it_waits_for_the_next_tick()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var flag = b.Memory("flag", true);
            var count = b.Memory("count", 0);
            var a = b.State("A");
            var c = b.State("C");
            a.To(a).When(On(flag)).Add(count, 1);
            a.To(c).On(Talk);
            b.Start(a);
            var npc = rig.Spawn(b);
            npc.Set(flag, false);
            rig.Tick();

            npc.Set(flag, true);
            npc.Send(Talk);
            rig.Tick();
            Assert.AreEqual(NpcLimits.TransitionsPerTick, npc.Get(count).AsInt);
            Assert.AreEqual(1, npc.PendingEvents);
            npc.Set(flag, false);
            rig.Tick();
            Assert.IsTrue(npc.IsActive("C"));
        }

        // ── finishing ──

        private static BrainBuilder Results(out NpcStateBuilder a)
        {
            var b = new BrainBuilder("b");
            a = b.Probe("A");
            var any = b.Probe("Any");
            var success = b.Probe("Success");
            var refused = b.Probe("Refused");
            var failure = b.Probe("Failure");
            a.OnFinished(any).Priority(100);
            a.OnSuccess(success);
            a.OnOutcome("Refused", refused);
            a.OnFailure(failure);
            b.Start(a);
            return b;
        }

        [TestCase(-1, "A -A +Success")]
        [TestCase(0, "A -A +Refused")]
        [TestCase(1, "A -A +Success")]
        [TestCase(-2, "A -A +Failure")]
        public void A_finish_transition_is_chosen_by_the_result_a_named_one_before_success_before_any(int result, string expected)
        {
            var rig = new NpcRig();
            rig.Start(Results(out _));
            if (result == -2) rig.Fail("A");
            else if (result == -1) rig.Succeed("A");
            else rig.Outcome("A", result);
            Assert.AreEqual(expected, rig.Step());
        }

        [Test]
        public void Any_takes_what_nothing_else_waits_for()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var a = b.Probe("A");
            var any = b.Probe("Any");
            var success = b.Probe("Success");
            a.OnSuccess(success);
            a.OnFinished(any);
            rig.Start(b);
            rig.Fail("A");
            Assert.AreEqual("A -A +Any", rig.Step());
        }

        [Test]
        public void An_action_that_finishes_on_entry_is_followed_in_the_same_tick()
        {
            var rig = new NpcRig();
            rig.OnEnter["Quick"] = NpcStatus.Success;
            var b = new BrainBuilder("b");
            var a = b.Probe("A");
            var quick = b.Probe("Quick");
            var end = b.Probe("End");
            a.OnSuccess(quick);
            quick.OnSuccess(end);
            rig.Start(b);
            rig.Succeed("A");
            Assert.AreEqual("A -A +Quick -Quick +End", rig.Step());
        }

        [Test]
        public void A_result_nothing_waits_for_ends_the_level_with_it_and_the_parent_decides()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var work = b.Composite("Work");
            var inner = work.Composite("Inner");
            inner.Probe("A");
            var failed = b.Probe("Failed");
            work.OnFailure(failed);
            rig.Start(b);
            rig.Fail("A");
            Assert.AreEqual("A -A +Failed", rig.Step());
        }

        [Test]
        public void At_the_root_the_brain_starts_again_on_the_next_tick_and_a_failure_is_logged()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var a = b.Probe("A");
            var c = b.Probe("C");
            a.OnSuccess(c);
            var npc = rig.Start(b);
            rig.Succeed("A");
            rig.Tick();
            rig.Succeed("C");
            Assert.AreEqual("C -C", rig.Step());
            Assert.AreEqual(string.Empty, npc.DescribeActive());
            Assert.IsEmpty(rig.Warnings);

            Assert.AreEqual("+A", rig.Step());
            rig.Fail("A");
            rig.Tick();
            Assert.AreEqual(1, rig.Warnings.Count);
            Assert.AreEqual("+A", rig.Step());
        }

        [Test]
        public void A_brain_that_keeps_failing_says_so_once()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var a = b.State("A").Wait(0f);
            a.OnSuccess(b.ExitFailure());
            b.Start(a);
            var program = b.Build();
            rig.World.Spawn(program);
            rig.World.Spawn(program);
            for (var i = 0; i < 5; i++) rig.Tick();
            Assert.AreEqual(1, rig.Warnings.Count);
        }

        [Test]
        public void After_a_failure_at_the_root_a_composite_that_resumes_starts_anew()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var away = b.Memory("away", false);
            var work = b.Composite("Work").Resume();
            var first = work.Probe("First");
            first.OnSuccess(work.Probe("Second"));
            var other = b.Probe("Other");
            work.To(other).When(On(away));
            other.OnSuccess(b.ExitFailure());
            b.Start(work);
            var npc = rig.Start(b);
            rig.Succeed("First");
            rig.Tick();
            npc.Set(away, true);
            Assert.AreEqual("xSecond +Other", rig.Step());
            npc.Set(away, false);
            rig.Succeed("Other");
            Assert.AreEqual("Other -Other", rig.Step());
            Assert.AreEqual("+First", rig.Step());
        }

        [Test]
        public void An_exit_state_ends_its_level()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var work = b.Composite("Work");
            var a = work.Probe("A");
            var bad = work.ExitFailure();
            a.OnSuccess(bad);
            var failed = b.Probe("Failed");
            work.OnFailure(failed);
            rig.Start(b);
            rig.Succeed("A");
            Assert.AreEqual("A -A +Failed", rig.Step());
        }

        [Test]
        public void A_transition_may_lead_to_an_exit_of_an_outer_level_and_cuts_everything_between()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var go = b.Memory("go", false);
            var work = b.Composite("Work");
            var deep = work.Composite("Deep");
            var a = deep.Probe("A");
            var skipped = work.Probe("Skipped");
            var exit = work.ExitFailure();
            deep.OnFailure(skipped);
            a.To(exit).When(On(go));
            var failed = b.Probe("Failed");
            work.OnFailure(failed);
            var npc = rig.Start(b);
            npc.Set(go, true);
            Assert.AreEqual("xA +Failed", rig.Step());
        }

        [Test]
        public void A_named_exit_travels_through_the_composites_of_its_sub_brain_to_the_state_that_holds_it()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var sub = b.SubBrain("Sub");
            sub.DeclareExit("Calm").DeclareExit("Fled");
            var nest = sub.Composite("Nest");
            var a = nest.Probe("A");
            a.OnSuccess(nest.Exit("Fled"));
            var fled = b.Probe("Fled");
            var calm = b.Probe("Calm");
            var plain = b.Probe("Plain");
            sub.OnExit("Calm", calm);
            sub.OnExit("Fled", fled);
            sub.OnSuccess(plain);
            rig.Start(b);
            rig.Succeed("A");
            Assert.AreEqual("A -A +Fled", rig.Step());
        }

        [Test]
        public void A_named_exit_that_nothing_takes_is_a_success_for_the_level_around_the_sub_brain()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var work = b.Composite("Work");
            var sub = work.SubBrain("Sub");
            var a = sub.Probe("A");
            a.OnSuccess(sub.Exit("Fled"));
            var done = b.Probe("Done");
            work.OnSuccess(done);
            rig.Start(b);
            rig.Succeed("A");
            Assert.AreEqual("A -A +Done", rig.Step());
        }

        [Test]
        public void A_finished_state_whose_transition_cannot_fire_waits_without_ticking()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var open = b.Memory("open", false);
            var work = b.Composite("Work");
            var a = work.Probe("A");
            var next = work.Probe("Next");
            a.OnSuccess(next).When(On(open));
            var npc = rig.Start(b);
            rig.Succeed("A");
            Assert.AreEqual("A", rig.Step());
            Assert.AreEqual(string.Empty, rig.Step());
            Assert.AreEqual("Work/A", npc.DescribeActive());
            npc.Set(open, true);
            Assert.AreEqual("-A +Next", rig.Step());
        }

        [Test]
        public void A_finish_transition_that_has_used_up_its_fires_does_not_let_the_level_end()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var a = b.Probe("A");
            var c = b.Probe("C");
            a.OnSuccess(c).MaxFires(1);
            c.OnSuccess(a);
            b.Start(a);
            var npc = rig.Start(b);
            rig.Succeed("A");
            rig.Tick();
            rig.Succeed("C");
            rig.Tick();
            rig.Succeed("A");
            Assert.AreEqual("A", rig.Step());
            Assert.AreEqual(string.Empty, rig.Step());
            Assert.IsTrue(npc.IsActive("A"));
        }

        [Test]
        public void A_composite_that_resumes_goes_on_where_it_was_left_but_starts_anew_once_it_has_finished()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var away = b.Memory("away", false);
            var back = b.Memory("back", false);
            var work = b.Composite("Work").Resume();
            var first = work.Probe("First");
            var second = work.Probe("Second");
            first.OnSuccess(second);
            var other = b.Probe("Other");
            work.To(other).When(On(away));
            work.OnSuccess(other);
            other.To(work).When(On(back));
            b.Start(work);
            var npc = rig.Start(b);
            rig.Succeed("First");
            rig.Tick();

            npc.Set(away, true);
            Assert.AreEqual("xSecond +Other", rig.Step());
            npc.Set(away, false);
            npc.Set(back, true);
            Assert.AreEqual("xOther +Second", rig.Step());

            npc.Set(back, false);
            rig.Succeed("Second");
            Assert.AreEqual("Second -Second +Other", rig.Step());
            npc.Set(back, true);
            Assert.AreEqual("xOther +First", rig.Step());
        }

        // ── the limit of a tick ──

        [Test]
        public void No_more_than_eight_transitions_are_made_in_a_tick_and_the_chain_goes_on_in_the_next()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var count = b.Memory("count", 0);
            var a = b.State("A").Wait(0f);
            var c = b.State("B").Wait(0f);
            a.OnSuccess(c).Add(count, 1);
            c.OnSuccess(a).Add(count, 1);
            b.Start(a);
            var npc = rig.Spawn(b);
            rig.Tick();
            Assert.AreEqual(8, npc.Get(count).AsInt);
            rig.Tick();
            Assert.AreEqual(16, npc.Get(count).AsInt);
        }

        [Test]
        public void Each_branch_of_a_parallel_counts_its_transitions_on_its_own()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var first = b.Memory("first", 0);
            var second = b.Memory("second", 0);
            var both = b.Parallel("Both");
            var main = both.Branch("Main");
            var side = both.Branch("Side");
            foreach (var (branch, counter) in new[] { (main, first), (side, second) })
            {
                var a = branch.State("A:" + counter.Name).Wait(0f);
                var c = branch.State("B:" + counter.Name).Wait(0f);
                a.OnSuccess(c).Add(counter, 1);
                c.OnSuccess(a).Add(counter, 1);
                branch.Start(a);
            }
            var npc = rig.Spawn(b);
            rig.Tick();
            Assert.AreEqual(8, npc.Get(first).AsInt);
            Assert.AreEqual(8, npc.Get(second).AsInt);
            rig.Tick();
            Assert.AreEqual(16, npc.Get(first).AsInt);
            Assert.AreEqual(16, npc.Get(second).AsInt);
        }

        // ── parallel ──

        private static BrainBuilder Two(out NpcStateBuilder both, out NpcStateBuilder main, out NpcStateBuilder side)
        {
            var b = new BrainBuilder("b");
            both = b.Parallel("Both");
            main = both.Branch("Main");
            side = both.Branch("Side");
            main.Probe("M");
            side.Probe("S");
            return b;
        }

        [Test]
        public void The_branches_of_a_parallel_tick_in_their_order()
        {
            var rig = new NpcRig();
            var b = Two(out _, out _, out _);
            var npc = rig.Spawn(b);
            Assert.AreEqual("+M +S", rig.Step());
            Assert.AreEqual("M S", rig.Step());
            Assert.AreEqual("Both/Main/M | Both/Side/S", npc.DescribeActive());
        }

        [Test]
        public void The_end_of_the_main_branch_ends_the_parallel_and_aborts_the_others()
        {
            var rig = new NpcRig();
            var b = Two(out var both, out _, out _);
            var after = b.Probe("After");
            both.OnSuccess(after);
            b.Start(both);
            rig.Start(b);
            rig.Succeed("M");
            Assert.AreEqual("M -M xS +After", rig.Step());
        }

        [Test]
        public void A_side_branch_that_ends_only_stops()
        {
            var rig = new NpcRig();
            var b = Two(out _, out _, out _);
            var npc = rig.Start(b);
            rig.Succeed("S");
            Assert.AreEqual("M S -S", rig.Step());
            Assert.AreEqual("M", rig.Step());
            Assert.IsTrue(npc.IsActive("Both/Side"));
            Assert.IsFalse(npc.IsActive("S"));
        }

        [Test]
        public void A_transition_in_one_branch_leaves_the_others_ticking()
        {
            var rig = new NpcRig();
            var b = Two(out _, out var main, out _);
            var go = b.Memory("go", false);
            var next = main.Probe("N");
            main.Any(next).When(On(go));
            var npc = rig.Start(b);
            npc.Set(go, true);
            Assert.AreEqual("xM +N S", rig.Step());
        }

        [Test]
        public void A_transition_above_a_parallel_leaves_all_its_branches()
        {
            var rig = new NpcRig();
            var b = Two(out var both, out var main, out _);
            var go = b.Memory("go", false);
            var next = main.Probe("N");
            main.Any(next).When(On(go));
            var away = b.Probe("Away");
            both.To(away).When(On(go));
            b.Start(both);
            var npc = rig.Start(b);
            npc.Set(go, true);
            Assert.AreEqual("xM xS +Away", rig.Step());
        }
    }
}
