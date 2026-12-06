using System.Linq;
using Loreman.Npc;
using NUnit.Framework;

namespace Loreman.Dialogues.Tests
{
    /// <summary>Interrupts with return, cooldowns, limits of fires and uninterruptible states.</summary>
    public class NpcTransitionTests
    {
        private static readonly NpcEventType Talk = new NpcEventType("Talk");
        private static readonly NpcEventType Hit = new NpcEventType("Hit");
        private static readonly NpcEventType Done = new NpcEventType("Done");

        // ── interrupts ──

        private static BrainBuilder Interrupted(out NpcStateBuilder patrol, out NpcStateBuilder talk)
        {
            var b = new BrainBuilder("b");
            patrol = b.Probe("Patrol");
            talk = b.Probe("Talk");
            b.Any(talk).On(Talk).Interrupt();
            talk.OnFinished(BrainBuilder.Back);
            b.Start(patrol);
            return b;
        }

        [Test]
        public void An_interrupt_suspends_the_path_and_back_restores_it()
        {
            var rig = new NpcRig();
            var npc = rig.Start(Interrupted(out _, out _));

            npc.Send(Talk);
            Assert.AreEqual("~Patrol +Talk", rig.Step());
            Assert.AreEqual(1, npc.InterruptDepth);
            Assert.IsTrue(npc.IsSuspended("Patrol"));
            Assert.IsFalse(npc.IsActive("Patrol"));
            Assert.AreEqual("Talk", rig.Step());

            rig.Succeed("Talk");
            Assert.AreEqual("Talk -Talk ^Patrol", rig.Step());
            Assert.AreEqual(0, npc.InterruptDepth);
            Assert.AreEqual("Patrol", rig.Step());
        }

        [Test]
        public void A_whole_path_is_suspended_inner_first_and_resumed_outer_first()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var both = b.Parallel("Both");
            both.Branch("Main").Probe("M");
            both.Branch("Side").Composite("Deep").Probe("S");
            var talk = b.Probe("Talk");
            b.Any(talk).On(Talk).Interrupt();
            talk.OnFinished(BrainBuilder.Back);
            b.Start(both);
            var npc = rig.Start(b);

            npc.Send(Talk);
            Assert.AreEqual("~M ~S +Talk", rig.Step());
            rig.Succeed("Talk");
            Assert.AreEqual("Talk -Talk ^M ^S", rig.Step());
            Assert.AreEqual("M S", rig.Step());
        }

        [Test]
        public void Back_outside_an_interrupt_ends_the_level_with_success()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var work = b.Composite("Work");
            var a = work.Probe("A");
            a.OnFinished(BrainBuilder.Back);
            var done = b.Probe("Done");
            work.OnSuccess(done);
            rig.Start(b);
            rig.Fail("A");
            Assert.AreEqual("A -A +Done", rig.Step());
        }

        [Test]
        public void Local_and_finish_moves_inside_a_handler_keep_the_way_back()
        {
            var rig = new NpcRig();
            var b = Interrupted(out _, out var talk);
            var greet = b.Probe("Greet");
            var bye = b.Probe("Bye");
            talk.To(greet).On(Done);
            greet.OnSuccess(bye);
            bye.OnFinished(BrainBuilder.Back);
            var npc = rig.Start(b);
            npc.Send(Talk);
            rig.Tick();

            npc.Send(Done);
            Assert.AreEqual("xTalk +Greet", rig.Step());
            Assert.AreEqual(1, npc.InterruptDepth);
            Assert.IsTrue(npc.IsSuspended("Patrol"));
            rig.Succeed("Greet");
            Assert.AreEqual("Greet -Greet +Bye", rig.Step());
            Assert.AreEqual(1, npc.InterruptDepth);
            rig.Succeed("Bye");
            Assert.AreEqual("Bye -Bye ^Patrol", rig.Step());
            Assert.AreEqual(0, npc.InterruptDepth);
        }

        [Test]
        public void A_global_transition_that_does_not_interrupt_gives_the_way_back_up()
        {
            var rig = new NpcRig();
            var b = Interrupted(out _, out _);
            var flee = b.Probe("Flee");
            b.Any(flee).On(Done);
            var npc = rig.Start(b);
            npc.Send(Talk);
            rig.Tick();
            npc.Send(Done);
            Assert.AreEqual("xTalk xPatrol +Flee", rig.Step());
            Assert.AreEqual(0, npc.InterruptDepth);
        }

        [Test]
        public void A_plain_transition_to_a_suspended_state_gives_the_way_back_up()
        {
            var rig = new NpcRig();
            var b = Interrupted(out var patrol, out var talk);
            talk.To(patrol).On(Done);
            var npc = rig.Start(b);
            npc.Send(Talk);
            rig.Tick();
            npc.Send(Done);
            Assert.AreEqual("xTalk xPatrol +Patrol", rig.Step());
            Assert.AreEqual(0, npc.InterruptDepth);
        }

        [Test]
        public void A_handler_of_several_states_is_a_composite_that_goes_back_when_it_has_finished()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var patrol = b.Probe("Patrol");
            var talk = b.Composite("Talk");
            var greet = talk.Probe("Greet");
            var pay = talk.Probe("Pay");
            greet.OnSuccess(pay);
            b.Any(talk).On(Talk).Interrupt();
            talk.OnFinished(BrainBuilder.Back);
            b.Start(patrol);
            var npc = rig.Start(b);
            npc.Send(Talk);
            rig.Tick();
            rig.Succeed("Greet");
            Assert.AreEqual("Greet -Greet +Pay", rig.Step());
            Assert.AreEqual(1, npc.InterruptDepth);
            rig.Succeed("Pay");
            Assert.AreEqual("Pay -Pay ^Patrol", rig.Step());
        }

        [Test]
        public void The_same_transition_does_not_interrupt_again_while_it_waits_for_its_back()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var patrol = b.Probe("Patrol");
            var talk = b.Probe("Talk");
            var eat = b.Probe("Eat");
            b.Any(talk).On(Talk).Interrupt();
            b.Any(eat).On(Hit).Interrupt();
            b.Start(patrol);
            var npc = rig.Start(b);
            npc.Send(Talk);
            rig.Tick();
            npc.Send(Hit);
            rig.Tick();
            npc.Send(Talk);
            Assert.AreEqual("Eat", rig.Step());
            Assert.AreEqual(2, npc.InterruptDepth);
        }

        [Test]
        public void Four_interrupts_may_wait_and_a_fifth_is_dropped_which_is_said_once_for_a_brain()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var patrol = b.Probe("Patrol");
            var events = Enumerable.Range(1, 5).Select(i => new NpcEventType("E" + i)).ToArray();
            for (var i = 0; i < 5; i++) b.Any(b.Probe("H" + (i + 1))).On(events[i]).Interrupt();
            b.Start(patrol);
            var program = b.Build();
            var npc = rig.World.Spawn(program);
            var other = rig.World.Spawn(program);
            rig.Tick();
            for (var i = 0; i < 4; i++)
            {
                npc.Send(events[i]);
                other.Send(events[i]);
                rig.Tick();
            }
            Assert.AreEqual(4, npc.InterruptDepth);
            Assert.IsEmpty(rig.Warnings);
            npc.Send(events[4]);
            Assert.AreEqual("H4 H4", rig.Step());
            Assert.AreEqual(4, npc.InterruptDepth);
            Assert.AreEqual(0, npc.PendingEvents);
            Assert.AreEqual(1, rig.Warnings.Count);
            npc.Send(events[4]);
            other.Send(events[4]);
            rig.Tick();
            Assert.AreEqual(1, rig.Warnings.Count);
        }

        [Test]
        public void Leaving_a_level_aborts_what_is_suspended_in_it_nested_interrupts_too()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var go = b.Memory("go", false);
            var work = b.Composite("Work");
            var patrol = work.Probe("Patrol");
            var talk = work.Probe("Talk");
            work.Any(talk).On(Talk).Interrupt();
            work.Start(patrol);
            var hurt = b.Probe("Hurt");
            b.Any(hurt).On(Hit).Interrupt();
            var away = b.Probe("Away");
            b.Any(away).When(NpcWhen.True(go));
            b.Start(work);
            var npc = rig.Start(b);

            npc.Send(Talk);
            rig.Tick();
            npc.Send(Hit);
            Assert.AreEqual("~Talk +Hurt", rig.Step());
            Assert.AreEqual(2, npc.InterruptDepth);

            npc.Set(go, true);
            Assert.AreEqual("xHurt xTalk xPatrol +Away", rig.Step());
            Assert.AreEqual(0, npc.InterruptDepth);
        }

        [Test]
        public void A_level_that_ends_aborts_what_it_had_put_aside()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var work = b.Composite("Work");
            var patrol = work.Probe("Patrol");
            var talk = work.Probe("Talk");
            work.Any(talk).On(Talk).Interrupt();
            work.Start(patrol);
            var done = b.Probe("Done");
            work.OnSuccess(done);
            var npc = rig.Start(b);
            npc.Send(Talk);
            rig.Tick();
            rig.Succeed("Talk");
            Assert.AreEqual("Talk -Talk xPatrol +Done", rig.Step());
            Assert.AreEqual(0, npc.InterruptDepth);
        }

        [Test]
        public void Time_spent_aside_is_not_time_in_the_state()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var patrol = b.Probe("Patrol");
            var talk = b.Probe("Talk");
            var tired = b.Probe("Tired");
            b.Any(talk).On(Talk).Interrupt();
            talk.To(BrainBuilder.Back).On(Done);
            patrol.To(tired).When(NpcWhen.After(5f));
            b.Start(patrol);
            var npc = rig.Start(b);

            rig.Tick(2);
            npc.Send(Talk);
            rig.Tick(1);
            npc.Send(Done);
            rig.Tick(100);
            Assert.AreEqual("Patrol", rig.Step(1));
            Assert.AreEqual("xPatrol +Tired", rig.Step(1));
        }

        // ── cooldowns and limits ──

        private static BrainBuilder PingPong(out NpcTransitionBuilder there, out NpcVar go)
        {
            var b = new BrainBuilder("b");
            go = b.Memory("go", false);
            var a = b.Probe("A");
            var c = b.Probe("C");
            there = a.To(c).When(NpcWhen.True(go));
            c.To(a).On(Done);
            b.Start(a);
            return b;
        }

        [Test]
        public void A_cooldown_counted_from_entering_the_target_starts_when_the_transition_fires()
        {
            var rig = new NpcRig();
            var b = PingPong(out var there, out var go);
            there.Cooldown(10, NpcCooldownFrom.Enter);
            var npc = rig.Start(b);
            npc.Set(go, true);
            Assert.AreEqual("xA +C", rig.Step());      // fires at 2
            rig.Tick(8);
            npc.Send(Done);
            Assert.AreEqual("xC +A", rig.Step(1));     // 11: back in A
            Assert.AreEqual("xA +C", rig.Step(1));     // 12: ten seconds after 2
        }

        [Test]
        public void A_cooldown_counted_from_leaving_the_target_starts_when_it_is_left()
        {
            var rig = new NpcRig();
            var b = PingPong(out var there, out var go);
            there.Cooldown(10, NpcCooldownFrom.Exit);
            var npc = rig.Start(b);
            npc.Set(go, true);
            rig.Tick();                                // 2: to C
            npc.Send(Done);
            Assert.AreEqual("xC +A", rig.Step(100));   // 102: C is left
            Assert.AreEqual("A", rig.Step(9));
            Assert.AreEqual("xA +C", rig.Step(1));     // 112
        }

        [Test]
        public void A_state_that_enters_itself_again_counts_its_cooldown_from_that_moment()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var go = b.Memory("go", false);
            var a = b.Probe("A");
            a.To(a).When(NpcWhen.True(go)).Cooldown(3);
            rig.Start(b).Set(go, true);
            Assert.AreEqual("xA +A", rig.Step());
            Assert.AreEqual("A", rig.Step());
            Assert.AreEqual("A", rig.Step());
            Assert.AreEqual("xA +A", rig.Step());
        }

        [Test]
        public void A_limit_of_fires_holds_for_the_life_of_the_instance()
        {
            var rig = new NpcRig();
            var b = PingPong(out var there, out var go);
            there.MaxFires(2);
            var npc = rig.Start(b);
            for (var i = 0; i < 2; i++)
            {
                npc.Set(go, true);
                Assert.AreEqual("xA +C", rig.Step());
                npc.Set(go, false);
                npc.Send(Done);
                rig.Tick();
            }
            npc.Set(go, true);
            Assert.AreEqual("A", rig.Step());
            npc.Restart();
            rig.Tick();
            Assert.AreEqual("A", rig.Step());
        }

        [Test]
        public void A_limit_of_fires_for_a_level_starts_over_when_the_level_is_entered()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var go = b.Memory("go", false);
            var work = b.Composite("Work");
            var a = work.Probe("A");
            var c = work.Probe("C");
            a.To(c).When(NpcWhen.True(go)).MaxFires(1, NpcFiresScope.Level);
            c.To(a).On(Done);
            work.Start(a);
            var rest = b.Probe("Rest");
            work.To(rest).On(Hit);
            rest.To(work).On(Talk);
            b.Start(work);
            var npc = rig.Start(b);
            npc.Set(go, true);
            Assert.AreEqual("xA +C", rig.Step());
            npc.Send(Done);
            rig.Tick();
            Assert.AreEqual("A", rig.Step());

            npc.Send(Hit);
            rig.Tick();
            npc.Send(Talk);
            // entering again, and the condition is looked at in the same tick, after the events
            Assert.AreEqual("xRest +A xA +C", rig.Step());
        }

        // ── uninterruptible ──

        private static BrainBuilder Protected(bool force)
        {
            var b = new BrainBuilder("b");
            var work = b.Composite("Work");
            var a = work.Probe("A").Uninterruptible();
            var local = work.Probe("Local");
            var after = work.Probe("After");
            var own = a.To(local).On(Talk);
            a.OnSuccess(after);
            work.Start(a);
            var parentLocal = b.Probe("ParentLocal");
            var outerGlobal = b.Probe("OuterGlobal");
            var up = work.To(parentLocal).On(Done);
            var global = b.Any(outerGlobal).On(Hit);
            b.Start(work);
            if (force)
            {
                own.Force();
                up.Force();
                global.Force();
            }
            return b;
        }

        [Test]
        public void An_unfinished_uninterruptible_state_holds_back_its_own_transitions_and_all_around_it()
        {
            var rig = new NpcRig();
            var npc = rig.Start(Protected(false));
            npc.Send(Talk);
            npc.Send(Done);
            npc.Send(Hit);
            Assert.AreEqual("A", rig.Step());
            Assert.AreEqual("A", rig.Step());
            Assert.AreEqual(3, npc.PendingEvents);

            rig.Succeed("A");
            Assert.AreEqual("A -A +After", rig.Step());
            // Talk was for A alone and nothing hears it now; the other two get through
            Assert.AreEqual("xAfter +ParentLocal xParentLocal +OuterGlobal", rig.Step());
            Assert.AreEqual(0, npc.PendingEvents);
        }

        [Test]
        public void An_interrupt_an_uninterruptible_state_holds_back_happens_after_the_action_has_finished()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var a = b.Probe("A").Uninterruptible();
            var after = b.Probe("After");
            var talk = b.Probe("Talk");
            a.OnSuccess(after);
            b.Any(talk).On(Talk).Interrupt();
            talk.OnFinished(BrainBuilder.Back);
            b.Start(a);
            var npc = rig.Start(b);

            npc.Send(Talk);
            Assert.AreEqual("A", rig.Step(100)); // however long it takes
            Assert.AreEqual(1, npc.PendingEvents);
            rig.Succeed("A");
            Assert.AreEqual("A -A +After", rig.Step());
            Assert.AreEqual("~After +Talk", rig.Step());
            Assert.AreEqual(0, npc.PendingEvents);
        }

        [Test]
        public void A_held_event_is_heard_once_the_uninterruptible_state_has_been_left()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var a = b.Probe("A").Uninterruptible();
            var away = b.Probe("Away");
            var talk = b.Probe("Talk");
            a.To(away).On(Done).Force();
            b.Any(talk).On(Talk);
            b.Start(a);
            var npc = rig.Start(b);

            npc.Send(Talk);
            npc.Send(Done);
            Assert.AreEqual("xA +Away", rig.Step());
            Assert.AreEqual(1, npc.PendingEvents);
            Assert.AreEqual("xAway +Talk", rig.Step());
            Assert.AreEqual(0, npc.PendingEvents);
        }

        [Test]
        public void An_event_its_condition_would_not_let_through_is_not_held()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var open = b.Memory("open", false);
            var a = b.Probe("A").Uninterruptible();
            b.Any(b.Probe("Talk")).On(Talk).When(NpcWhen.True(open));
            b.Start(a);
            var npc = rig.Start(b);

            npc.Send(Talk);
            rig.Tick();
            Assert.AreEqual(0, npc.PendingEvents);
        }

        [Test]
        public void A_held_event_that_is_kept_for_a_time_stays_for_it_after_the_action_has_finished()
        {
            var later = new NpcEventType("Later", keepFor: 3);
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var a = b.Probe("A").Uninterruptible();
            var after = b.Probe("After");
            a.OnSuccess(after);
            a.To(b.Probe("Other")).On(later);
            b.Start(a);
            var npc = rig.Start(b);

            npc.Send(later);
            rig.Succeed("A");
            rig.Tick();                       // one second old: held, then A finishes
            rig.Tick();                       // two: nothing hears it any more, its own time still runs
            Assert.AreEqual(1, npc.PendingEvents);
            rig.Tick();
            Assert.AreEqual(0, npc.PendingEvents);
        }

        // ── side branches ──

        private static BrainBuilder Branches(bool mainProtected)
        {
            var b = new BrainBuilder("b");
            var both = b.Parallel("Both");
            var main = both.Branch("Main");
            var side = both.Branch("Side");
            var m = main.Probe("M");
            var s = side.Probe("S");
            if (mainProtected) m.Uninterruptible();
            else s.Uninterruptible();
            s.To(side.Probe("S2")).On(Talk);
            both.To(b.Probe("Away")).On(Done);
            b.Start(both);
            return b;
        }

        [Test]
        public void An_uninterruptible_state_in_a_side_branch_holds_back_its_branch_but_not_what_leaves_the_parallel()
        {
            var rig = new NpcRig();
            var npc = rig.Start(Branches(false));
            npc.Send(Talk);
            Assert.AreEqual("M S", rig.Step());
            npc.Send(Done);
            Assert.AreEqual("xM xS +Away", rig.Step());
        }

        [Test]
        public void An_uninterruptible_state_in_the_main_branch_holds_back_what_leaves_the_parallel()
        {
            var rig = new NpcRig();
            var npc = rig.Start(Branches(true));
            npc.Send(Done);
            Assert.AreEqual("M S", rig.Step());
            Assert.AreEqual(1, npc.PendingEvents);
        }

        // ── the budget of a tick ──

        [Test]
        public void A_transition_the_budget_refuses_keeps_inner_levels_from_taking_the_event()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var both = b.Parallel("Both");
            both.Branch("Main").Probe("M");
            var side = both.Branch("Side");
            var s = side.Probe("S");
            s.To(side.Probe("S2")).On(Done);
            both.To(b.Probe("Away")).On(Done);
            b.Any(both).On(Hit).Reenter();
            b.Start(both);
            var npc = rig.Start(b);

            for (var i = 0; i < NpcLimits.TransitionsPerTick; i++) npc.Send(Hit);
            npc.Send(Done);
            rig.Tick();
            Assert.IsTrue(npc.IsActive("S"));
            Assert.AreEqual(1, npc.PendingEvents);
            rig.Tick();
            Assert.IsTrue(npc.IsActive("Away"));
        }

        [Test]
        public void Entering_a_parallel_again_does_not_give_its_branches_a_fresh_budget()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var count = b.Memory("count", 0);
            var both = b.Parallel("Both");
            both.Branch("Main").State("Idle");
            var side = both.Branch("Side");
            var a = side.State("A").Wait(0f);
            var c = side.State("B").Wait(0f);
            a.OnSuccess(c).Add(count, 1);
            c.OnSuccess(a).Add(count, 1);
            side.Start(a);
            b.Any(both).On(Hit).Reenter();
            b.Start(both);
            var npc = rig.Spawn(b);
            rig.Tick();
            Assert.AreEqual(8, npc.Get(count).AsInt);

            for (var i = 0; i < 3; i++) npc.Send(Hit);
            rig.Tick();
            Assert.AreEqual(16, npc.Get(count).AsInt);
        }

        [TestCase("Talk", "xA +Local")]
        [TestCase("Done", "xA +ParentLocal")]
        [TestCase("Hit", "xA +OuterGlobal")]
        public void A_forced_transition_goes_through(string heard, string expected)
        {
            var rig = new NpcRig();
            var npc = rig.Start(Protected(true));
            npc.Send(heard == "Talk" ? Talk : heard == "Done" ? Done : Hit);
            Assert.AreEqual(expected, rig.Step());
        }

        [Test]
        public void A_state_that_only_waits_cannot_be_made_unable_to_leave()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var idle = b.State("Idle").Uninterruptible();
            var a = b.Probe("A");
            idle.To(a).On(Talk);
            b.Start(idle);
            var npc = rig.Start(b);
            npc.Send(Talk);
            Assert.AreEqual("+A", rig.Step());
        }
    }
}
