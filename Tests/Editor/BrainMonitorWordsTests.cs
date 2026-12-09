using System;
using System.Collections.Generic;
using System.Linq;
using Loreman.Dialogues.Editor;
using Loreman.Npc;
using NUnit.Framework;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace Loreman.Dialogues.Tests
{
    /// <summary>What the NPC Monitor says in words (what the NPC does now, why it does not do something else), what it shows when there is nothing to show, and how it arranges itself.</summary>
    public class BrainMonitorWordsTests
    {
        private static readonly NpcEventType Shout = new NpcEventType("Shout");

        private readonly List<Object> _made = new List<Object>();

        [SetUp]
        public void SetUp() => NpcWorldRegistry.Clear();

        [TearDown]
        public void TearDown()
        {
            foreach (var made in _made)
                if (made != null) Object.DestroyImmediate(made);
            _made.Clear();
            NpcWorlds.Release();
            NpcWorldRegistry.Clear();
        }

        // a patrol (walk, rest) with a condition to rest, an interrupt to a fight, and a sleep that needs two things
        private static BrainBuilder Guard()
        {
            var b = new BrainBuilder("guard");
            var go = b.Memory("go", false);
            var hour = b.Memory("hour", 14);
            var tired = b.Memory("tired", false);
            var patrol = b.Composite("Patrol");
            var walk = patrol.Probe("Walk");
            var rest = patrol.Probe("Rest");
            patrol.Start(walk);
            var fight = b.Probe("Fight");
            var sleep = b.Probe("Sleep");
            var bed = b.Composite("Bed");
            var lie = bed.Probe("Lie");
            var dream = bed.Probe("Dream");
            bed.Start(lie);
            lie.OnSuccess(dream);
            walk.To(rest).When(NpcWhen.True(go)).Cooldown(30f);
            rest.OnSuccess(walk);
            patrol.To(sleep).When(NpcWhen.All(NpcWhen.True(tired), NpcWhen.GreaterOrEqual(hour, 22)));
            sleep.OnSuccess(bed);
            b.Any(fight).On(Shout).Interrupt();
            fight.OnFinished(BrainBuilder.Back);
            b.Start(patrol);
            return b;
        }

        private static NpcInstance Observed(NpcRig rig, BrainBuilder brain = null)
        {
            var npc = rig.Spawn(brain ?? Guard());
            npc.Observe = true;
            rig.Tick();
            return npc;
        }

        private static int State(NpcInstance npc, string path)
        {
            var state = npc.Program.FindState(path);
            Assert.Greater(state, 0, path);
            return state;
        }

        private static BrainWhyReport Why(NpcInstance npc, string path) => BrainWhy.Target(NpcInspector.Snapshot(npc), State(npc, path), i => NpcInspector.Transition(npc, i));

        private static BrainWhyRow Next(NpcInstance npc, string title) => BrainWhy.Next(NpcInspector.Snapshot(npc)).Rows.Single(r => !r.IsHeader && r.Title == title);

        // ── what it does now ──

        [Test]
        public void Now_says_where_it_is_what_runs_and_what_an_interrupt_put_aside()
        {
            var rig = new NpcRig();
            var npc = Observed(rig);
            var now = BrainNow.Of(NpcInspector.Snapshot(npc));
            Assert.AreEqual("Patrol › Walk", now.Title);
            StringAssert.StartsWith("Probe running · ", now.Doing);
            Assert.AreEqual("Running", now.Badge);
            Assert.AreEqual(BrainNowTone.Running, now.Tone);

            rig.World.Send(npc, new NpcEvent(Shout));
            rig.Tick();
            now = BrainNow.Of(NpcInspector.Snapshot(npc));
            Assert.AreEqual("Fight", now.Title);
            Assert.AreEqual("Put aside: Patrol › Walk, returns on Resume", now.Notes[0]);
            StringAssert.Contains("gives the return up", now.Details[0]);
            StringAssert.StartsWith("Left Patrol ", now.Notes[1]);
            StringAssert.EndsWith(" on Shout", now.Notes[1]);
        }

        [Test]
        public void Now_warns_of_what_stops_the_NPC_or_hides_the_reasons()
        {
            var rig = new NpcRig();
            var npc = rig.Spawn(Guard());
            var now = BrainNow.Of(NpcInspector.Snapshot(npc));
            Assert.AreEqual("Not started yet", now.Title);
            Assert.IsTrue(now.Notes.Any(n => n.StartsWith("Reasons appear after")));

            rig.Tick();
            rig.World.Paused = true;
            now = BrainNow.Of(NpcInspector.Snapshot(npc));
            Assert.AreEqual("Paused", now.Badge);
            StringAssert.Contains("Step", now.Notes[0]);
            rig.World.Paused = false;
            npc.Paused = true;
            Assert.AreEqual("Held", BrainNow.Of(NpcInspector.Snapshot(npc)).Badge);
            Assert.AreEqual(BrainRowMarker.Held, BrainMonitorRules.MarkerOf(npc));
            npc.Paused = false;

            Assert.AreEqual(BrainRowMarker.None, BrainMonitorRules.MarkerOf(npc));
            rig.World.Send(npc, new NpcEvent(Shout));
            rig.Tick();
            Assert.AreEqual(BrainRowMarker.Interrupted, BrainMonitorRules.MarkerOf(npc));
        }

        [Test]
        public void An_action_that_failed_with_nowhere_to_go_is_marked()
        {
            var b = new BrainBuilder("stuck");
            var ok = b.Memory("ok", false);
            var dig = b.Probe("Dig");
            var rest = b.Probe("Rest");
            dig.OnFailure(rest).When(NpcWhen.True(ok)); // the only way on, and it says no
            b.Start(dig);
            var rig = new NpcRig();
            var npc = Observed(rig, b);
            rig.Fail("Dig");
            rig.Tick();
            var snap = NpcInspector.Snapshot(npc);
            Assert.AreEqual(NpcFrameStatus.Failed, snap.Leaves.Single().Status);
            var now = BrainNow.Of(snap);
            Assert.AreEqual("Failed", now.Badge);
            Assert.AreEqual(BrainNowTone.Trouble, now.Tone);
            StringAssert.Contains("failed, no arrow taken", now.Doing);
            Assert.AreEqual(BrainRowMarker.Failed, BrainMonitorRules.MarkerOf(npc));
        }

        // ── one arrow ──

        [Test]
        public void A_false_condition_shows_only_the_part_that_says_no_with_its_value()
        {
            var rig = new NpcRig();
            var npc = Observed(rig);
            rig.Tick();

            var one = Next(npc, "→ Patrol › Rest");
            Assert.AreEqual(BrainTone.False, one.Tone);
            Assert.AreEqual("False", one.Word);
            Assert.AreEqual("go == true (now false)", one.Fact);
            StringAssert.Contains("Condition is false: go == true.", one.Detail);

            var two = Next(npc, "→ Sleep");
            Assert.AreEqual("tired == true (now false), hour >= 22 (now 14)", two.Fact, "both say no, each with what it saw");
            StringAssert.Contains("Arrow: if tired == true AND hour >= 22", two.Detail);
            StringAssert.Contains("false: tired == true   (tired = false)", two.Detail);
            StringAssert.Contains("false: hour >= 22", two.Detail);

            var info = NpcInspector.Transition(npc, two.Transition);
            Assert.AreEqual(2, info.ConditionParts.Count);
            Assert.AreEqual(false, info.ConditionParts[0].Result);
        }

        [Test]
        public void Waiting_cooling_down_and_waiting_for_the_end_are_told_apart()
        {
            var rig = new NpcRig();
            var npc = Observed(rig);
            Assert.AreEqual("waits Shout", Next(npc, "→ Fight").Fact);

            NpcInspector.TrySetVariable(npc, npc.Program.FindVariable("go"), NpcValue.Bool(true));
            rig.Tick();
            var back = Next(npc, "→ Patrol › Walk");
            Assert.AreEqual(BrainTone.Waiting, back.Tone);
            Assert.AreEqual("end: success", back.Fact);
            StringAssert.StartsWith("Waits for Patrol › Rest to finish; it is still running.", back.Detail);

            rig.Succeed("Rest");
            rig.Tick();
            rig.Tick();
            var cooling = Next(npc, "→ Patrol › Rest");
            Assert.AreEqual(BrainTone.Blocked, cooling.Tone);
            Assert.AreEqual("Cooldown", cooling.Word);
            StringAssert.EndsWith(" s left", cooling.Fact);
        }

        [Test]
        public void A_finish_arrow_says_end_as_Loreman_does()
        {
            Assert.AreEqual("end: success", BrainWhy.End("Success"));
            Assert.AreEqual("end: failure", BrainWhy.End("Failure"));
            Assert.AreEqual("end", BrainWhy.End("any result"));
            Assert.AreEqual("end: Found", BrainWhy.End("exit Found"));
            Assert.AreEqual("end: Hit", BrainWhy.End("outcome Hit"));
        }

        private static BrainStateHead Head(NpcInstance npc, string path) => BrainWhy.Head(NpcInspector.Snapshot(npc), State(npc, path), i => NpcInspector.Transition(npc, i));

        [Test]
        public void A_picked_state_has_a_short_head_and_one_line_of_why_only_when_the_NPC_is_not_there()
        {
            var rig = new NpcRig();
            var npc = Observed(rig);

            var walk = Head(npc, "Patrol/Walk");
            Assert.AreEqual("Patrol › Walk", walk.Title);
            StringAssert.StartsWith("Action · ", walk.Kind);
            StringAssert.StartsWith("Now · ", walk.Status);
            Assert.AreEqual(BrainTone.Ready, walk.Tone);
            Assert.AreEqual(string.Empty, walk.Reason, "nothing about why while it is there");
            Assert.AreEqual("Group", Head(npc, "Patrol").Kind);
            StringAssert.StartsWith("Now · ", Head(npc, "Patrol").Status);

            var rest = Head(npc, "Patrol/Rest");
            Assert.AreEqual(string.Empty, rest.Status);
            Assert.AreEqual("Walk → Rest: go == true (now false)", rest.Reason, "the way there and what stands in it");
            StringAssert.Contains("Condition is false", rest.ReasonDetail, "the rest in the tooltip");

            var sleep = Head(npc, "Sleep");
            StringAssert.StartsWith("Patrol → Sleep: ", sleep.Reason);
            Assert.IsFalse(sleep.Reason.Contains("\n"), "one line");
            Assert.AreEqual("Needs Sleep first", Head(npc, "Bed").Reason);

            rig.World.Send(npc, Shout);
            rig.Tick();
            Assert.AreEqual("Put aside", Head(npc, "Patrol/Walk").Status);
            StringAssert.Contains("Resume", Head(npc, "Patrol/Walk").Reason);
            StringAssert.StartsWith("Now · ", Head(npc, "Fight").Status);
        }

        [Test]
        public void An_arrow_of_a_state_the_NPC_is_not_in_is_not_checked_now()
        {
            var rig = new NpcRig();
            var npc = Observed(rig);
            var info = NpcInspector.Transition(npc, Enumerable.Range(0, npc.Program.TransitionCount).Single(i => npc.Program.Transition(i).From == State(npc, "Sleep")));
            var row = BrainWhy.Explain(npc.Program, info, null, true);
            Assert.AreEqual(BrainTone.Idle, row.Tone);
            Assert.AreEqual("end: success", row.Fact);
            StringAssert.StartsWith("Checked only while the NPC is in Sleep.", row.Detail);
        }

        [Test]
        public void The_arrows_are_listed_in_the_order_the_engine_checks_them()
        {
            // both hear the same event: the one that leaves Patrol wins over the one inside it
            var b = new BrainBuilder("order");
            var patrol = b.Composite("Patrol");
            var walk = patrol.Probe("Walk");
            var look = patrol.Probe("Look");
            patrol.Start(walk);
            var flee = b.Probe("Flee");
            patrol.To(flee).On(Shout);
            patrol.Any(look).On(Shout);
            b.Start(patrol);
            var rig = new NpcRig();
            var npc = Observed(rig, b);
            var rows = BrainWhy.Next(NpcInspector.Snapshot(npc)).Rows;
            CollectionAssert.AreEqual(new[] { "→ Flee", "→ Patrol › Look" }, rows.Where(r => !r.IsHeader).Select(r => r.Title));
            CollectionAssert.AreEqual(new[] { "From Patrol", "→ Flee", "Any time in Patrol", "→ Patrol › Look" }, Why(npc, "Patrol/Walk").Rows.Select(r => r.Title));
            rig.World.Send(npc, new NpcEvent(Shout));
            rig.Tick();
            Assert.IsTrue(npc.IsActive("Flee"), "and so it is");
        }

        [Test]
        public void A_negated_condition_is_quoted_with_its_NOT()
        {
            var b = new BrainBuilder("not");
            var alarm = b.Memory("alarm", true);
            var calm = b.Probe("Calm");
            var work = b.Probe("Work");
            calm.To(work).When(NpcWhen.Not(NpcWhen.True(alarm)));
            b.Start(calm);
            var rig = new NpcRig();
            var npc = Observed(rig, b);
            rig.Tick();
            Assert.AreEqual("NOT alarm == true (now true)", Next(npc, "→ Work").Fact);
        }

        [Test]
        public void Of_an_OR_every_way_is_named_of_a_NOT_around_an_AND_the_whole_and_an_AND_in_an_OR_is_not_cut_down()
        {
            var b = new BrainBuilder("shapes");
            var yes = b.Memory("yes", true);
            var no = b.Memory("no", false);
            var hour = b.Memory("hour", 14);
            var here = b.Probe("Here");
            var either = b.Probe("Either");
            var neither = b.Probe("Neither");
            var inner = b.Probe("Inner");
            var turned = b.Probe("Turned");
            here.To(either).When(NpcWhen.Any(NpcWhen.True(no), NpcWhen.GreaterOrEqual(hour, 22)));
            here.To(neither).When(NpcWhen.Not(NpcWhen.All(NpcWhen.True(yes), NpcWhen.True(yes))));
            here.To(inner).When(NpcWhen.Any(NpcWhen.True(no), NpcWhen.All(NpcWhen.True(no), NpcWhen.True(yes))));
            here.To(turned).When(NpcWhen.All(NpcWhen.True(yes), NpcWhen.Not(NpcWhen.Any(NpcWhen.True(no), NpcWhen.True(yes)))));
            b.Start(here);
            var rig = new NpcRig();
            var npc = Observed(rig, b);
            rig.Tick();
            Assert.AreEqual("no == true (now false) or hour >= 22 (now 14)", Next(npc, "→ Either").Fact);
            Assert.AreEqual("NOT (yes == true AND yes == true)", Next(npc, "→ Neither").Fact);
            Assert.AreEqual("no == true (now false) or (no == true AND yes == true)", Next(npc, "→ Inner").Fact);
            Assert.AreEqual("NOT yes == true (now true)", Next(npc, "→ Turned").Fact, "the one that made the OR true");
        }

        [Test]
        public void An_event_that_came_to_a_false_condition_and_an_arrow_held_back_say_which()
        {
            var b = new BrainBuilder("held");
            var go = b.Memory("go", false);
            var dig = b.Probe("Dig").Uninterruptible();
            var look = b.Probe("Look");
            var run = b.Probe("Run");
            dig.To(look).On(Shout).When(NpcWhen.True(go));
            dig.To(run).On(Shout);
            b.Start(dig);
            var rig = new NpcRig();
            var npc = Observed(rig, b);
            rig.World.Send(npc, new NpcEvent(Shout));
            rig.Tick();
            Assert.AreEqual("Shout came; go == true (now false)", Next(npc, "→ Look").Fact);
            var held = Next(npc, "→ Run");
            Assert.AreEqual("Blocked", held.Word);
            Assert.AreEqual("Dig can't be interrupted; event waits", held.Fact);
        }

        [Test]
        public void A_limit_counted_for_one_activation_is_not_said_to_be_for_ever()
        {
            var b = new BrainBuilder("limit");
            var once = b.Memory("once", true);
            var job = b.Composite("Job");
            var a = job.Probe("A");
            var c = job.Probe("C");
            job.Start(a);
            a.To(c).When(NpcWhen.True(once)).MaxFires(1, NpcFiresScope.Level);
            c.OnSuccess(a);
            b.Start(job);
            var rig = new NpcRig();
            var npc = Observed(rig, b);
            rig.Tick();
            rig.Succeed("C");
            rig.Tick();
            rig.Tick();
            var used = Next(npc, "→ Job › C");
            Assert.AreEqual("1/1 until Job is entered again", used.Fact);
            StringAssert.StartsWith("It has fired 1 of 1 times: it can fire again after Job is entered again.", used.Detail);
        }

        [Test]
        public void A_composite_that_resumes_is_not_promised_to_begin_at_its_start()
        {
            var b = new BrainBuilder("resume");
            var job = b.Composite("Job").Resume();
            var saw = job.Probe("Saw");
            var nail = job.Probe("Nail");
            job.Start(saw);
            saw.OnSuccess(nail);
            var idle = b.Probe("Idle");
            idle.OnSuccess(job);
            b.Start(idle);
            var rig = new NpcRig();
            var npc = Observed(rig, b);
            var report = Why(npc, "Job/Saw");
            var then = report.Rows.Single(r => r.IsHeader && r.Title.StartsWith("Then"));
            Assert.AreEqual("Then Job remembers its step", then.Title);
            StringAssert.Contains("goes on with the state it was in (at Saw the first time, or after it finished)", then.Detail);
        }

        [Test]
        public void A_side_branch_that_ended_offers_no_arrows()
        {
            var b = new BrainBuilder("branches");
            var both = b.Parallel("Both");
            var main = both.Branch("Main");
            main.Start(main.Probe("Walk"));
            var side = both.Branch("Watch");
            var look = side.Probe("Look");
            side.Start(look);
            var other = side.Probe("Other");
            side.Any(other).On(Shout);
            b.Start(both);
            var rig = new NpcRig();
            var npc = Observed(rig, b);
            rig.Succeed("Look");
            rig.Tick();
            var snap = NpcInspector.Snapshot(npc);
            Assert.IsTrue(snap.FindFrame(State(npc, "Both/Watch")).Finished);
            CollectionAssert.DoesNotContain(BrainWhy.Next(snap).Rows.Select(r => r.Title).ToList(), "→ Both › Watch › Other");
            Assert.AreEqual("Both › Watch has ended", Why(npc, "Both/Watch").Title);
            StringAssert.Contains("has finished", Why(npc, "Both/Watch/Other").Summary);
        }

        [Test]
        public void With_no_arrow_at_all_it_says_what_finishing_does()
        {
            var runs = new BrainBuilder("runs");
            runs.Start(runs.Probe("Idle"));
            StringAssert.Contains("the brain starts again", BrainWhy.Next(NpcInspector.Snapshot(Observed(new NpcRig(), runs))).Summary);
            var waits = new BrainBuilder("waits");
            waits.Start(waits.State("Stand"));
            var stays = BrainWhy.Next(NpcInspector.Snapshot(Observed(new NpcRig(), waits)));
            Assert.AreEqual("No arrows and no action: it stays here", stays.Summary);
            StringAssert.Contains("never finishes", stays.Detail);
        }

        // ── why is it not there ──

        [Test]
        public void Why_not_lists_the_arrows_into_the_state_those_from_where_it_is_first()
        {
            var rig = new NpcRig();
            var npc = Observed(rig);
            rig.Tick();
            var report = Why(npc, "Sleep");
            Assert.AreEqual("Not in Sleep", report.Title);
            Assert.AreEqual(string.Empty, report.Summary, "the row says it");
            Assert.AreEqual("[False] Patrol → Sleep  tired == true (now false), hour >= 22 (now 14)", report.Rows.Single().ToString());

            var bed = Why(npc, "Bed/Dream");
            Assert.AreEqual("Needs Sleep first", bed.Summary);
            StringAssert.StartsWith("First it has to enter Bed.", bed.Detail);
            StringAssert.Contains("first it has to be in Sleep", bed.Detail);
            CollectionAssert.AreEqual(new[] { "Sleep → Bed", "Then in Bed", "Lie → Dream" }, bed.Rows.Select(r => r.Title));
        }

        [Test]
        public void Why_not_knows_an_active_state_a_put_aside_one_and_one_no_arrow_leads_to()
        {
            var rig = new NpcRig();
            var npc = Observed(rig);
            var active = Why(npc, "Patrol/Walk");
            Assert.AreEqual("In Patrol › Walk now", active.Title);
            CollectionAssert.Contains(active.Rows.Where(r => !r.IsHeader).Select(r => r.Title).ToList(), "→ Fight", "the ways out of everything around it count");

            rig.World.Send(npc, new NpcEvent(Shout));
            rig.Tick();
            Assert.AreEqual("Patrol › Walk is put aside", Why(npc, "Patrol/Walk").Title);
            var inside = Why(npc, "Patrol/Rest");
            Assert.AreEqual("Patrol is put aside; returns on Resume", inside.Summary);
            StringAssert.Contains("gives the return up", inside.Detail);
            Assert.AreEqual("Put aside", inside.Rows.Single(r => !r.IsHeader).Word);
            var sleep = Why(npc, "Sleep");
            Assert.AreEqual("Way in starts at Patrol, put aside until Resume", sleep.Summary);
            StringAssert.Contains("which an interrupt has put aside", sleep.Detail);

            var lonely = new BrainBuilder("lonely");
            lonely.Start(lonely.State("Here"));
            lonely.State("Nowhere");
            var other = Observed(new NpcRig(), lonely);
            Assert.AreEqual("No arrow leads to Nowhere", Why(other, "Nowhere").Summary);
        }

        [Test]
        public void A_picked_arrow_is_explained_by_itself()
        {
            var rig = new NpcRig();
            var npc = Observed(rig);
            var arrow = Next(npc, "→ Fight").Transition;
            var report = BrainWhy.ForArrow(NpcInspector.Snapshot(npc), arrow, i => NpcInspector.Transition(npc, i));
            Assert.AreEqual("Picked arrow", report.Title);
            Assert.AreEqual("[Waiting] Any time → Fight  waits Shout", report.Rows.Single().ToString());
        }

        // ── empty, layout, keys, memory ──

        [Test]
        public void Every_empty_state_says_what_is_going_on_and_what_to_do()
        {
            var play = BrainMonitorEmpty.NotPlaying(0, 0);
            Assert.AreEqual(BrainMonitorEmpty.Play, play.Action);
            StringAssert.Contains("NPC Brain", play.Body);
            StringAssert.Contains("Fix the problems below", BrainMonitorEmpty.NotPlaying(2, 1).Body);
            StringAssert.Contains("No problem found in the 2", BrainMonitorEmpty.NotPlaying(2, 0).Body);
            StringAssert.Contains("NpcWorlds.Watch", BrainMonitorEmpty.For(BrainMonitorStatus.NoWorld, false).Body);
            StringAssert.Contains("world.Spawn", BrainMonitorEmpty.For(BrainMonitorStatus.NoNpcs, false).Body);
            Assert.AreEqual("Pick an NPC", BrainMonitorEmpty.For(BrainMonitorStatus.Ready, false).Title);
            StringAssert.Contains("taken out", BrainMonitorEmpty.For(BrainMonitorStatus.Ready, true).Body);
        }

        [Test]
        public void The_panel_goes_beside_below_or_into_a_tab_by_the_room_there_is()
        {
            Assert.AreEqual(BrainMonitorLayout.Beside, BrainMonitorRules.LayoutFor(float.NaN, float.NaN));
            Assert.AreEqual(BrainMonitorLayout.Beside, BrainMonitorRules.LayoutFor(1000, 300));
            Assert.AreEqual(BrainMonitorLayout.Below, BrainMonitorRules.LayoutFor(600, 800));
            Assert.AreEqual(BrainMonitorLayout.Tabs, BrainMonitorRules.LayoutFor(430, 380));
            Assert.AreEqual(300, BrainMonitorRules.PanelWidth(760));
            Assert.AreEqual(440, BrainMonitorRules.PanelWidth(3000));
        }

        [Test]
        public void Keys_do_their_thing_only_when_nobody_else_wants_them()
        {
            Assert.AreEqual(BrainShortcut.Pause, BrainMonitorRules.ShortcutFor(KeyCode.Space, false, false, false));
            Assert.AreEqual(BrainShortcut.None, BrainMonitorRules.ShortcutFor(KeyCode.Space, false, false, true), "a button has its own Space");
            Assert.AreEqual(BrainShortcut.Step, BrainMonitorRules.ShortcutFor(KeyCode.S, false, false, true));
            Assert.AreEqual(BrainShortcut.None, BrainMonitorRules.ShortcutFor(KeyCode.S, true, false, false), "Ctrl+S saves");
            Assert.AreEqual(BrainShortcut.None, BrainMonitorRules.ShortcutFor(KeyCode.F, false, true, false), "typing");
            Assert.AreEqual(BrainShortcut.FrameCurrent, BrainMonitorRules.ShortcutFor(KeyCode.F, false, false, false));
            Assert.AreEqual(BrainShortcut.FrameAll, BrainMonitorRules.ShortcutFor(KeyCode.A, false, false, false));
            Assert.AreEqual(BrainShortcut.Back, BrainMonitorRules.ShortcutFor(KeyCode.Escape, false, false, false));
        }

        [Test]
        public void The_memory_is_grouped_by_whose_it_is_and_keeps_its_order_within_a_group()
        {
            var b = new BrainBuilder("memory");
            b.Param("gate", NpcValue.Int(1));
            b.Memory("a", 1);
            b.Memory("b", 2);
            b.Start(b.State("Here"));
            var rig = new NpcRig();
            var snap = NpcInspector.Snapshot(rig.Spawn(b));
            CollectionAssert.AreEqual(new[] { "a", "b", "gate" }, BrainMonitorRules.ByScope(snap.Variables).Select(v => v.Name));
            Assert.AreEqual("Parameters (read only)", BrainMonitorRules.GroupOf(NpcScope.Param));
        }

        // ── the graph ──

        [Test]
        public void The_graph_writes_less_the_farther_it_is_seen_from()
        {
            Assert.AreEqual(BrainGraphDetail.Full, BrainGraphModel.DetailAt(1));
            Assert.AreEqual(BrainGraphDetail.Compact, BrainGraphModel.DetailAt(0.6f));
            Assert.AreEqual(BrainGraphDetail.Names, BrainGraphModel.DetailAt(0.3f));
            Assert.AreEqual(BrainGraphDetail.Shapes, BrainGraphModel.DetailAt(0.1f));
        }

        [Test]
        public void With_focus_only_what_can_happen_now_is_bright_and_labelled_and_a_picked_arrow_too()
        {
            var rig = new NpcRig();
            var npc = Observed(rig);
            var graph = BrainGraphModel.Build(npc.Program);
            var current = graph.Edges.Single(e => e.From.Title == "Walk" && e.To.Title == "Rest");
            var other = graph.Edges.Single(e => e.From.Title == "Sleep");
            Assert.IsTrue(graph.ShowsLabel(other, 1, true), "nothing is active yet: nothing to focus on");

            graph.Apply(NpcInspector.Snapshot(npc), i => NpcInspector.LastVerdict(npc, i), null, -1, 0);
            Assert.IsTrue(graph.ShowsLabel(current, 1, true));
            Assert.IsFalse(graph.ShowsLabel(other, 1, true));
            Assert.IsTrue(graph.ShowsLabel(other, 1, false));
            Assert.IsFalse(graph.ShowsLabel(other, 0.45f, false), "too small to read");
            Assert.IsNull(graph.LabelUnder(other.LabelAt, e => graph.ShowsLabel(e, 1, true) && e == other));
            Assert.IsTrue(graph.Node(State(npc, "Patrol/Rest")).Relevant, "it can be gone to");
            Assert.IsTrue(graph.Node(State(npc, "Fight")).Relevant, "so can this, at any time");
            Assert.IsFalse(graph.Node(State(npc, "Bed")).Relevant);
            Assert.IsFalse(graph.Node(State(npc, "Bed/Dream")).Relevant);

            graph.Apply(NpcInspector.Snapshot(npc), i => NpcInspector.LastVerdict(npc, i), null, -1, 0, other.Transition);
            Assert.IsTrue(other.Selected);
            Assert.IsTrue(graph.ShowsLabel(other, 1, true));
            Assert.IsTrue(graph.Node(State(npc, "Bed")).Relevant);
            Assert.AreEqual(1f, BrainGraphView.ColourOf(other).a);
        }

        [Test]
        public void What_is_worth_seeing_goes_from_everything_around_the_NPC_down_to_what_it_does()
        {
            var rig = new NpcRig();
            var npc = Observed(rig);
            rig.World.Send(npc, new NpcEvent(Shout));
            rig.Tick();
            var graph = BrainGraphModel.Build(npc.Program);
            Assert.IsEmpty(graph.AreasOfInterest());
            graph.Apply(NpcInspector.Snapshot(npc), i => NpcInspector.LastVerdict(npc, i), null, -1, 0);
            var areas = graph.AreasOfInterest();
            var fight = graph.Node(State(npc, "Fight")).Rect;
            var aside = graph.Node(State(npc, "Patrol/Walk")).Rect;
            Assert.IsTrue(areas[0].Contains(fight.center) && areas[0].Contains(aside.center));
            Assert.IsTrue(areas[areas.Count - 1].Contains(fight.center));
            Assert.IsFalse(areas[areas.Count - 1].Contains(aside.center));
        }

        // ── the model and the window ──

        [Test]
        public void A_lone_NPC_is_selected_by_itself_filters_are_counted_and_cleared_and_an_arrow_replaces_a_state()
        {
            var rig = new NpcRig();
            var npc = Observed(rig);
            using (var model = new BrainMonitorModel())
            {
                model.Follow(new[] { rig.World }, rig.World);
                Assert.IsTrue(model.SelectOnlyNpc());
                Assert.AreSame(npc, model.Selected);
                Assert.IsFalse(model.SelectOnlyNpc(), "selected already");

                model.Search = "x";
                Assert.AreEqual(0, model.ActiveFilters);
                Assert.IsTrue(model.IsFiltering);
                model.StateFilter = "walk";
                model.TickClassFilter = NpcTickClass.Far;
                Assert.AreEqual(2, model.ActiveFilters);
                model.ClearFilters();
                Assert.IsFalse(model.IsFiltering);

                model.SelectState(2);
                model.SelectTransition(1);
                Assert.AreEqual(-1, model.SelectedState);
                model.SelectState(2);
                Assert.AreEqual(-1, model.SelectedTransition);

                rig.World.Spawn(npc.Program, new NpcSpawn { Id = "second" });
                model.Select(null);
                Assert.IsFalse(model.SelectOnlyNpc(), "two: the person picks");
            }
        }

        private BrainMonitorWindow Window(NpcRig rig)
        {
            NpcWorldRegistry.Add(rig.World);
            var window = ScriptableObject.CreateInstance<BrainMonitorWindow>();
            _made.Add(window);
            window.Playing = () => true;
            window.PlacesOf = _ => null;
            window.CreateGUI();
            window.Model.Choose(rig.World);
            window.Refresh();
            return window;
        }

        private static bool IsShown(VisualElement element) => element.style.display.value != DisplayStyle.None;

        [Test]
        public void In_a_small_window_the_graph_and_the_pages_take_turns()
        {
            var rig = new NpcRig();
            Observed(rig);
            var window = Window(rig);
            var root = window.rootVisualElement;
            Assert.IsFalse(IsShown(root.Q<ToolbarToggle>("view-graph")), "wide: no need for the tab");

            window.Layout = BrainMonitorLayout.Tabs;
            Assert.IsTrue(IsShown(root.Q<ToolbarToggle>("view-graph")));
            Assert.IsTrue(IsShown(root.Q("graph-area")));
            Assert.IsFalse(IsShown(root.Q("details-scroll")));
            window.Tab = BrainMonitorTab.Events;
            Assert.IsFalse(IsShown(root.Q("graph-area")));
            Assert.IsTrue(IsShown(root.Q("details-scroll")));
            Assert.IsTrue(IsShown(root.Q("events")));
            Assert.IsFalse(IsShown(root.Q("why")));
            window.ShowsGraph = true;
            Assert.IsTrue(IsShown(root.Q("graph-area")));
        }

        [Test]
        public void Escape_lets_what_was_picked_go_and_Space_pauses_the_world()
        {
            var rig = new NpcRig();
            var npc = Observed(rig);
            var window = Window(rig);
            var root = window.rootVisualElement;
            Assert.AreSame(npc, window.Model.Selected, "the only NPC needs no click");
            Assert.AreEqual("Patrol › Walk", root.Q<Label>("now-title").text);

            Assert.IsFalse(window.Do(BrainShortcut.Back), "nothing picked: the key is someone else's");
            window.Model.SelectState(State(npc, "Sleep"));
            window.Refresh();
            Assert.IsTrue(IsShown(root.Q("state-panel")));
            Assert.IsTrue(window.Do(BrainShortcut.Back));
            Assert.IsFalse(IsShown(root.Q("state-panel")));

            Assert.IsTrue(window.Do(BrainShortcut.Pause));
            Assert.IsTrue(rig.World.Paused);
            window.Refresh();
            Assert.IsTrue(IsShown(root.Q("paused")));
            Assert.AreEqual("PAUSED", root.Q<Label>("now-badge").text);
            Assert.IsTrue(window.Do(BrainShortcut.Pause));
            Assert.IsFalse(rig.World.Paused);
            Assert.IsFalse(window.Do(BrainShortcut.None));
        }

        [Test]
        public void Looking_again_keeps_the_lines_of_the_panel_and_the_recent_strip()
        {
            var rig = new NpcRig();
            var npc = Observed(rig);
            var window = Window(rig);
            var root = window.rootVisualElement;
            rig.World.Send(npc, new NpcEvent(Shout));
            rig.Tick();
            window.Model.Poll();
            window.Refresh();
            var rows = root.Q("transition-rows").Children().ToList();
            var chips = root.Q("recent-rows").Children().ToList();
            Assert.IsNotEmpty(rows);
            Assert.AreEqual(2, chips.Count, "the start and the interrupt, the newest first");
            StringAssert.StartsWith("Patrol → Fight · on Shout", ((Button)chips[0]).text);
            StringAssert.StartsWith("started in Patrol", ((Button)chips[1]).text);

            rig.Tick();
            window.Model.Poll();
            window.Refresh();
            CollectionAssert.AreEqual(rows, root.Q("transition-rows").Children().ToList());
            CollectionAssert.AreEqual(chips, root.Q("recent-rows").Children().ToList());
        }
    }
}
