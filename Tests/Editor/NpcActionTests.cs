using System;
using System.Collections.Generic;
using Loreman.Npc;
using Loreman.Quests;
using NUnit.Framework;

namespace Loreman.Dialogues.Tests
{
    /// <summary>The built-in actions, and the life of an instance around the actions of the game.</summary>
    public class NpcActionTests
    {
        private static readonly NpcEventType Talk = new NpcEventType("Talk");
        private static readonly NpcEventType Done = new NpcEventType("Done");

        private sealed class Body : IMovement
        {
            public readonly List<string> Calls = new List<string>();
            public MoveState State = MoveState.Moving;
            private long _last;

            public MoveHandle MoveTo(in MoveTarget target, in MoveOptions options)
            {
                Calls.Add("move " + target.Kind + " " + options.Speed + " #" + ++_last);
                return new MoveHandle(_last);
            }

            public MoveState StateOf(MoveHandle handle) => State;

            public void Stop(MoveHandle handle) => Calls.Add("stop #" + handle.Id);

            public string Take()
            {
                var text = string.Join(", ", Calls);
                Calls.Clear();
                return text;
            }
        }

        [Test]
        public void Wait_succeeds_after_its_time()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var wait = b.State("Wait").Wait(1f);
            var after = b.Probe("After");
            wait.OnSuccess(after);
            rig.Start(b);
            for (var i = 0; i < 9; i++) Assert.AreEqual(string.Empty, rig.Step(0.1));
            Assert.AreEqual("+After", rig.Step(0.1));
        }

        [Test]
        public void MoveTo_follows_the_movement_stops_when_aborted_and_asks_again_after_an_interrupt()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var go = b.State("Go").MoveTo(new NpcPosition(1, 0, 0), 2f);
            var there = b.State("There");
            var lost = b.State("Lost");
            var talk = b.State("Talk");
            var away = b.State("Away");
            go.OnSuccess(there);
            go.OnFailure(lost);
            go.To(away).On(Done);
            b.Any(talk).On(Talk).Interrupt();
            talk.To(BrainBuilder.Back).On(Done);
            b.Start(go);
            var program = b.Build();
            var body = new Body();
            var npc = rig.World.Spawn(program, new NpcSpawn { Movement = body });
            rig.Tick();
            Assert.AreEqual("move Position 2 #1", body.Take());
            npc.Send(Talk);
            rig.Tick();
            Assert.AreEqual("stop #1", body.Take());
            npc.Send(Done);
            rig.Tick();
            Assert.AreEqual("move Position 2 #2", body.Take());
            body.State = MoveState.Arrived;
            rig.Tick();
            Assert.IsTrue(npc.IsActive("There"));
            Assert.AreEqual(string.Empty, body.Take());

            body.State = MoveState.Moving;
            npc.Restart();
            rig.Tick();
            body.Take();
            npc.Send(Done);
            rig.Tick();
            Assert.AreEqual("stop #3", body.Take());

            body.State = MoveState.Failed;
            npc.Restart();
            rig.Tick();
            Assert.IsTrue(npc.IsActive("Lost"));
        }

        [Test]
        public void StopMoving_stops_the_last_movement()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var both = b.Parallel("Both");
            var main = both.Branch("Main");
            var wait = main.State("Wait");
            var stop = main.State("Stop").StopMoving();
            wait.To(stop).On(Done);
            stop.OnSuccess(main.State("Stopped"));
            both.Branch("Legs").State("Walk").MoveTo(NpcValue.Marker(Guid.NewGuid()));
            var body = new Body();
            var npc = rig.Spawn(b, new NpcSpawn { Movement = body });
            rig.Tick();
            body.Take();
            npc.Send(Done);
            rig.Tick();
            Assert.AreEqual("stop #1", body.Take());
        }

        [Test]
        public void Without_a_movement_MoveTo_fails()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var go = b.State("Go").MoveTo(new NpcPosition(1, 0, 0));
            var lost = b.State("Lost");
            go.OnFailure(lost);
            var npc = rig.Spawn(b);
            rig.Tick();
            Assert.IsTrue(npc.IsActive("Lost"));
            Assert.AreEqual(1, rig.Warnings.Count);
        }

        [Test]
        public void The_quest_actions_move_the_quests_and_fail_when_a_call_does_not_fit()
        {
            Guid chain = Guid.NewGuid(), quest = Guid.NewGuid();
            var journal = new QuestJournal(new[]
            {
                new QuestChainData(chain, TextKey.None, TextKey.None, new[] { new QuestData(quest, TextKey.None, TextKey.None) }, new List<QuestLinkData>()),
            });
            var rig = new NpcRig();
            rig.World.UseQuests(journal);
            var b = new BrainBuilder("b");
            var start = b.State("Start").StartChain(chain);
            var complete = b.State("Complete").CompleteQuest(quest);
            var again = b.State("Again").CompleteQuest(quest);
            var refused = b.State("Refused");
            start.OnSuccess(complete);
            complete.OnSuccess(again);
            again.OnFailure(refused);
            b.Start(start);
            var npc = rig.Spawn(b);
            rig.Tick();
            Assert.AreEqual(QuestState.Completed, journal.StateOfQuest(quest));
            Assert.IsTrue(npc.IsActive("Refused"));
        }

        [Test]
        public void An_action_without_a_class_fails_and_is_reported_when_the_brain_is_first_spawned()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var sleep = b.State("Sleep").Action(new NpcActionType("Sleep"));
            var awake = b.State("Awake");
            sleep.OnFailure(awake);
            var program = b.Build();
            var npc = rig.World.Spawn(program);
            rig.World.Spawn(program);
            Assert.AreEqual(1, rig.Errors.Count);
            rig.Tick();
            Assert.IsTrue(npc.IsActive("Awake"));
        }

        [Test]
        public void A_class_made_for_another_signature_is_not_used()
        {
            var rig = new NpcRig();
            var id = Guid.NewGuid();
            rig.Registry.Register(new NpcActionType("Sit", id: id, signature: 1), () => throw new InvalidOperationException("must not be made"));
            var b = new BrainBuilder("b");
            var sit = b.State("Sit").Action(new NpcActionType("Sit", id: id, signature: 2));
            var up = b.State("Up");
            sit.OnFailure(up);
            var npc = rig.Spawn(b);
            rig.Tick();
            Assert.IsTrue(npc.IsActive("Up"));
            Assert.AreEqual(1, rig.Errors.Count);
        }

        [TestCase("Enter")]
        [TestCase("Tick")]
        public void An_action_that_throws_fails_its_state_and_the_others_go_on(string call)
        {
            var rig = new NpcRig();
            rig.Throws["A"] = call;
            var b = new BrainBuilder("b");
            var a = b.Probe("A");
            var broken = b.Probe("Broken");
            a.OnFailure(broken);
            var other = new BrainBuilder("other");
            other.Probe("Fine");
            var first = rig.Spawn(b);
            var second = rig.Spawn(other);
            rig.Tick();
            rig.Tick();
            Assert.IsTrue(first.IsActive("Broken"));
            Assert.IsTrue(second.IsActive("Fine"));
            Assert.AreEqual(1, rig.Errors.Count);
            Assert.IsFalse(rig.Trace.Contains("xA") || rig.Trace.Contains("-A"));
        }

        [Test]
        public void An_exit_that_throws_does_not_keep_the_instance_from_going_on()
        {
            var rig = new NpcRig();
            rig.Throws["A"] = "Exit";
            var b = new BrainBuilder("b");
            var a = b.Probe("A");
            a.OnSuccess(b.Probe("B"));
            b.Start(a);
            var npc = rig.Start(b);
            rig.Succeed("A");
            rig.Tick();
            Assert.IsTrue(npc.IsActive("B"));
            Assert.AreEqual(1, rig.Errors.Count);
        }

        [Test]
        public void An_instance_removed_during_its_own_tick_is_aborted_when_the_tick_is_over()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var both = b.Parallel("Both");
            both.Branch("Main").Probe("M");
            both.Branch("Side").Probe("S");
            var program = b.Build();
            var first = rig.World.Spawn(program);
            rig.World.Spawn(program);
            rig.Tick();
            rig.Ticking = (name, ctx) =>
            {
                if (ctx.Instance == first) ctx.World.Remove(ctx.Instance);
            };
            Assert.AreEqual("M xM xS M S", rig.Step());
            Assert.AreEqual(1, rig.World.Instances.Count);
            Assert.IsTrue(first.IsRemoved);
            Assert.IsFalse(first.Send(Talk));
        }

        private static Action<string, NpcContext> Ask(string probe, bool remove) => (name, ctx) =>
        {
            if (name != probe) return;
            if (remove) ctx.World.Remove(ctx.Instance);
            else ctx.Instance.Restart();
        };

        [TestCase(true)]
        [TestCase(false)]
        public void Nothing_more_is_entered_once_the_first_branch_asks_to_be_removed_or_started_again(bool remove)
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var both = b.Parallel("Both");
            both.Branch("Main").Probe("M");
            both.Branch("Side").Probe("S");
            rig.Spawn(b);
            rig.Entering = Ask("M", remove);
            Assert.AreEqual("+M xM", rig.Step());
            rig.Entering = null;
            Assert.AreEqual(remove ? string.Empty : "+M +S", rig.Step());
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Nothing_is_entered_once_an_exit_asks_to_be_removed_or_started_again(bool remove)
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var a = b.Probe("A");
            a.To(b.Probe("C")).On(Done);
            b.Start(a);
            var npc = rig.Start(b);
            rig.Exiting = Ask("A", remove);
            npc.Send(Done);
            Assert.AreEqual("xA", rig.Step());
            rig.Exiting = null;
            Assert.AreEqual(remove ? string.Empty : "+A", rig.Step());
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Nothing_is_entered_once_a_suspension_asks_to_be_removed_or_started_again(bool remove)
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var patrol = b.Probe("Patrol");
            b.Any(b.Probe("Talk")).On(Talk).Interrupt();
            b.Start(patrol);
            var npc = rig.Start(b);
            rig.Suspending = Ask("Patrol", remove);
            npc.Send(Talk);
            Assert.AreEqual("~Patrol xPatrol", rig.Step());
            Assert.AreEqual(0, npc.InterruptDepth);
        }

        [Test]
        public void Nothing_is_resumed_once_an_exit_asks_to_start_again()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var patrol = b.Probe("Patrol");
            var talk = b.Probe("Talk");
            b.Any(talk).On(Talk).Interrupt();
            talk.To(BrainBuilder.Back).On(Done);
            b.Start(patrol);
            var npc = rig.Start(b);
            npc.Send(Talk);
            rig.Tick();
            rig.Exiting = Ask("Talk", false);
            npc.Send(Done);
            Assert.AreEqual("xTalk xPatrol", rig.Step());
        }

        [Test]
        public void Once_a_restart_is_asked_nothing_else_ticks_and_what_was_not_heard_waits_for_the_new_start()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var a = b.Probe("A");
            a.To(b.Probe("C")).On(Talk);
            b.Any(b.Probe("D")).On(Done);
            b.Start(a);
            var npc = rig.Start(b);
            rig.Exiting = Ask("A", false);
            npc.Send(Talk);
            npc.Send(Done);
            Assert.AreEqual("xA", rig.Step());
            Assert.AreEqual(1, npc.PendingEvents);
            rig.Exiting = null;
            Assert.AreEqual("+A xA +D", rig.Step());
        }

        [Test]
        public void A_restart_asked_by_a_tick_stops_the_other_branches_at_once()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var both = b.Parallel("Both");
            both.Branch("Main").Probe("M");
            both.Branch("Side").Probe("S");
            rig.Start(b);
            rig.Ticking = Ask("M", false);
            Assert.AreEqual("M xM xS", rig.Step());
        }

        [Test]
        public void Removing_and_restarting_abort_what_runs_and_what_is_suspended()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var patrol = b.Probe("Patrol");
            var talk = b.Probe("Talk");
            b.Any(talk).On(Talk).Interrupt();
            b.Start(patrol);
            var npc = rig.Start(b);
            npc.Send(Talk);
            rig.Tick();
            rig.Trace.Clear();
            npc.Restart();
            Assert.AreEqual("xTalk xPatrol", rig.Take());
            Assert.AreEqual("+Patrol", rig.Step());
            rig.Trace.Clear();
            Assert.IsTrue(rig.World.Remove(npc));
            Assert.AreEqual("xPatrol", rig.Take());
            Assert.IsFalse(rig.World.Remove(npc));
        }

        [Test]
        public void An_action_may_not_tick_the_world()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            b.Probe("A");
            rig.Start(b);
            rig.Ticking = (name, ctx) => ctx.World.Update(ctx.Now + 1);
            rig.Tick();
            Assert.AreEqual(1, rig.Errors.Count);
            rig.Ticking = null;
            Assert.AreEqual("+A", rig.Step()); // the state failed, so the brain starts again
        }
    }
}
