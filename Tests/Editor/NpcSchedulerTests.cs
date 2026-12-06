using System;
using System.Collections.Generic;
using System.Linq;
using Loreman.Npc;
using NUnit.Framework;
using UnityEngine.TestTools.Constraints;
using Is = UnityEngine.TestTools.Constraints.Is;

namespace Loreman.Dialogues.Tests
{
    /// <summary>A world for the scheduler: every state runs an action that writes down when it is entered and ticked, and with what <c>dt</c>.</summary>
    internal sealed class SchedRig : INpcLog
    {
        public static readonly NpcActionType CountType = new NpcActionType("Count");
        public static readonly NpcEventType Alarm = new NpcEventType("Alarm");

        /// <summary>The times an instance was entered into a state or ticked in one: (the instance, the state, the time, dt).</summary>
        public readonly List<(string Id, string State, double Now, float Dt)> Touches = new List<(string, string, double, float)>();

        public readonly List<string> Problems = new List<string>();
        public readonly NpcWorld World;
        public double Now;
        public double FakeClock;
        public double CostOfATick;

        public SchedRig()
        {
            World = new NpcWorld(new NpcRegistry().Register(CountType, () => new Count(this)), this);
        }

        public static BrainProgram Forever(string state = "A") => OneState(state).Build();

        public static BrainBuilder OneState(string state = "A")
        {
            var b = new BrainBuilder("Forever");
            b.Start(b.State(state).Action(CountType));
            return b;
        }

        public NpcInstance Spawn(BrainProgram program, string id, NpcTickClass tickClass = NpcTickClass.Active, NpcSpawn spawn = null)
        {
            spawn = spawn ?? new NpcSpawn();
            spawn.Id = id;
            spawn.TickClass = tickClass;
            return World.Spawn(program, spawn);
        }

        /// <summary>The next update, <paramref name="seconds"/> later.</summary>
        public void Frame(double seconds)
        {
            Now += seconds;
            World.Update(Now);
        }

        public int Frames(int count, double seconds, Action<int> each = null)
        {
            var ticks = 0;
            for (var i = 0; i < count; i++)
            {
                Frame(seconds);
                ticks += World.LastTicked;
                each?.Invoke(i);
            }
            return ticks;
        }

        public int Touched(string id) => Touches.Count(t => t.Id == id);

        void INpcLog.Warning(string message) => Problems.Add(message);

        void INpcLog.Error(string message, Exception exception) => Problems.Add(message);

        private sealed class Count : NpcAction
        {
            private readonly SchedRig _rig;

            public Count(SchedRig rig) { _rig = rig; }

            public override NpcStatus OnEnter(NpcContext ctx)
            {
                Note(ctx, 0f);
                return NpcStatus.Running;
            }

            public override NpcStatus OnTick(NpcContext ctx, float dt)
            {
                Note(ctx, dt);
                return NpcStatus.Running;
            }

            private void Note(NpcContext ctx, float dt)
            {
                _rig.Touches.Add((ctx.Instance.Id, ctx.State.Name, ctx.Now, dt));
                _rig.FakeClock += _rig.CostOfATick;
            }
        }
    }

    /// <summary>The scheduler: classes and their rates, the phase of each instance, the budget of an update, sleeping and waking, the level-of-detail policy.</summary>
    public class NpcSchedulerTests
    {
        // ── rates ──

        [Test]
        public void An_active_instance_ticks_in_every_update_a_near_one_five_times_a_second_a_far_one_twice_in_four_seconds()
        {
            var rig = new SchedRig();
            var program = SchedRig.Forever();
            rig.Spawn(program, "active");
            rig.Spawn(program, "near", NpcTickClass.Near);
            rig.Spawn(program, "far", NpcTickClass.Far);

            rig.Frames(500, 0.02); // ten seconds

            Assert.AreEqual(500, rig.Touched("active"));
            Assert.That(rig.Touched("near"), Is.InRange(49, 52), "five a second, and the first tick that enters the start");
            Assert.That(rig.Touched("far"), Is.InRange(5, 7), "one in two seconds");
            Assert.IsEmpty(rig.Problems);
        }

        [Test]
        public void The_rates_are_set_in_the_schedule_and_may_change_at_any_time()
        {
            var rig = new SchedRig();
            rig.World.Schedule.NearInterval = 1f;
            rig.World.Schedule.ActiveInterval = 0.5f;
            rig.Spawn(SchedRig.Forever(), "near", NpcTickClass.Near);
            rig.Spawn(SchedRig.Forever(), "active");
            rig.Frames(100, 0.1); // ten seconds
            Assert.That(rig.Touched("near"), Is.InRange(10, 11));
            Assert.That(rig.Touched("active"), Is.InRange(20, 21));

            rig.World.Schedule.NearInterval = -5f; // nonsense is taken for "every update"
            Assert.AreEqual(0f, rig.World.Schedule.NearInterval);
            Assert.AreEqual(0.2f, new NpcSchedule().NearInterval);
            Assert.AreEqual(2f, new NpcSchedule().FarInterval);
            Assert.AreEqual(0f, new NpcSchedule().IntervalOf(NpcTickClass.Asleep));
        }

        [Test]
        public void The_first_tick_enters_the_start_whatever_the_class_and_even_for_an_instance_that_sleeps()
        {
            var rig = new SchedRig();
            var far = rig.Spawn(SchedRig.Forever(), "far", NpcTickClass.Far);
            var asleep = rig.Spawn(SchedRig.Forever(), "asleep", NpcTickClass.Asleep);
            rig.Frame(0.01);
            Assert.IsTrue(far.IsActive("A"));
            Assert.IsTrue(asleep.IsActive("A"));
            Assert.AreEqual(2, rig.World.LastTicked);
            rig.Frames(100, 0.1);
            Assert.AreEqual(1, rig.Touched("asleep"), "nothing woke it again");
        }

        [Test]
        public void The_instances_of_a_class_are_spread_over_its_interval_instead_of_ticking_in_one_frame()
        {
            var rig = new SchedRig();
            for (var i = 0; i < 40; i++) rig.Spawn(SchedRig.Forever(), "n" + i, NpcTickClass.Near);
            rig.Frame(0.02);
            Assert.AreEqual(40, rig.World.LastTicked, "they all start in the first frame");

            var worst = 0;
            var total = 0;
            rig.Frames(200, 0.02, _ =>
            {
                worst = Math.Max(worst, rig.World.LastTicked);
                total += rig.World.LastTicked;
            });
            Assert.That(total, Is.InRange(40 * 19, 40 * 21), "five a second each, for four seconds");
            Assert.LessOrEqual(worst, 8, "forty instances every tenth frame would be forty at once; spread, it is four a frame (a few more where phases meet)");
        }

        [Test]
        public void An_instance_that_is_given_another_class_follows_it_at_once()
        {
            var rig = new SchedRig();
            var npc = rig.Spawn(SchedRig.Forever(), "n", NpcTickClass.Far);
            rig.Frames(10, 0.01);
            var before = rig.Touched("n");
            npc.TickClass = NpcTickClass.Active;
            rig.Frame(0.01);
            rig.Frame(0.01);
            Assert.AreEqual(before + 2, rig.Touched("n"));

            npc.TickClass = NpcTickClass.Far;
            var now = rig.Touched("n");
            rig.Frames(50, 0.01);
            Assert.LessOrEqual(rig.Touched("n") - now, 2, "half a second is a quarter of its interval");
            Assert.AreEqual(1, rig.World.CountOf(NpcTickClass.Far));
            Assert.Throws<ArgumentOutOfRangeException>(() => npc.TickClass = (NpcTickClass)9);
        }

        [Test]
        public void Update_ticks_an_instance_at_most_once_and_in_the_order_of_spawning_when_everyone_is_active()
        {
            var rig = new SchedRig();
            for (var i = 0; i < 5; i++) rig.Spawn(SchedRig.Forever(), "n" + i);
            rig.Frame(0);
            rig.Frame(0); // the same time again: they are ticked again, once each
            CollectionAssert.AreEqual(new[] { "n0", "n1", "n2", "n3", "n4", "n0", "n1", "n2", "n3", "n4" }, rig.Touches.Select(t => t.Id));
        }

        [Test]
        public void An_instance_spawned_during_an_update_is_ticked_from_the_next_one_and_one_removed_is_not_ticked()
        {
            var rig = new SchedRig();
            var b = new BrainBuilder("Maker");
            b.Start(b.State("A").Action(SchedRig.CountType));
            var program = b.Build();
            var first = rig.Spawn(program, "first");
            var victim = rig.Spawn(program, "victim");
            NpcInstance late = null;
            rig.World.Schedule.Clock = () => 0;
            first.StateEntered += (_, __) =>
            {
                late = rig.Spawn(program, "late");
                rig.World.Remove(victim);
            };
            rig.Frame(1);
            Assert.AreEqual(1, rig.Touched("first"));
            Assert.AreEqual(0, rig.Touched("late"), "made during the update");
            Assert.AreEqual(0, rig.Touched("victim"), "removed before its turn");
            rig.Frame(1);
            Assert.AreEqual(1, rig.Touched("late"));
            Assert.IsTrue(late.IsActive("A"));
            Assert.IsFalse(rig.World.Instances.Contains(victim));
        }

        [Test]
        public void An_instance_can_be_ticked_by_hand_whatever_its_class_and_is_not_ticked_again_for_it()
        {
            var rig = new SchedRig();
            var npc = rig.Spawn(SchedRig.Forever(), "n", NpcTickClass.Asleep);
            rig.World.Tick(npc, 1);
            Assert.AreEqual(1, rig.Touched("n"));
            rig.Frame(1.1);
            Assert.AreEqual(1, rig.Touched("n"), "asleep: the update leaves it alone");
            rig.World.Tick(npc, 3);
            Assert.AreEqual(2, rig.Touched("n"));
            Assert.AreEqual(3, rig.World.Now);
        }

        // ── the budget ──

        [Test]
        public void An_update_stops_when_its_budget_is_spent_and_those_that_did_not_fit_go_first_in_the_next_one()
        {
            var rig = new SchedRig { CostOfATick = 1 };
            rig.World.Schedule.Clock = () => rig.FakeClock;
            rig.World.Schedule.BudgetMilliseconds = 3;
            for (var i = 0; i < 10; i++) rig.Spawn(SchedRig.Forever(), "n" + i);

            rig.Frame(1);
            Assert.AreEqual(3, rig.World.LastTicked);
            Assert.AreEqual(7, rig.World.LastDeferred);
            CollectionAssert.AreEqual(new[] { "n0", "n1", "n2" }, rig.Touches.Select(t => t.Id));

            rig.Frame(1);
            CollectionAssert.AreEqual(new[] { "n0", "n1", "n2", "n3", "n4", "n5" }, rig.Touches.Select(t => t.Id), "the ones left over come before the ones that were ticked");
            rig.Frame(1);
            rig.Frame(1);
            Assert.AreEqual(10, rig.Touches.Select(t => t.Id).Distinct().Count(), "nobody starves");
            Assert.AreEqual(1, rig.Touches.Count(t => t.Id == "n9"), "the last got its first tick in the fourth update");
        }

        [Test]
        public void The_time_an_instance_waited_for_its_turn_comes_to_it_as_one_longer_dt()
        {
            var rig = new SchedRig { CostOfATick = 1 };
            rig.World.Schedule.Clock = () => rig.FakeClock;
            rig.World.Schedule.BudgetMilliseconds = 2;
            for (var i = 0; i < 6; i++) rig.Spawn(SchedRig.Forever(), "n" + i);
            rig.Frames(30, 1);

            foreach (var id in new[] { "n0", "n3", "n5" })
            {
                var mine = rig.Touches.Where(t => t.Id == id).ToList();
                Assert.Greater(mine.Count, 3, id);
                for (var i = 1; i < mine.Count; i++)
                    Assert.AreEqual(mine[i].Now - mine[i - 1].Now, mine[i].Dt, 1e-4, id + ": dt is the time since its last tick, however long that was");
                Assert.Greater(mine.Skip(1).Max(t => t.Dt), 1.5f, id + " waited");
            }
        }

        [Test]
        public void A_budget_smaller_than_one_tick_still_lets_one_instance_through_in_every_update()
        {
            var rig = new SchedRig { CostOfATick = 5 };
            rig.World.Schedule.Clock = () => rig.FakeClock;
            rig.World.Schedule.BudgetMilliseconds = 0.001;
            for (var i = 0; i < 4; i++) rig.Spawn(SchedRig.Forever(), "n" + i);
            Assert.AreEqual(4, rig.Frames(4, 1));
            Assert.AreEqual(4, rig.Touches.Select(t => t.Id).Distinct().Count());
            rig.World.Schedule.BudgetMilliseconds = -1;
            Assert.AreEqual(0, rig.World.Schedule.BudgetMilliseconds, "no budget is no limit");
        }

        // ── sleeping ──

        [Test]
        public void An_event_wakes_a_sleeping_instance_for_the_next_update_and_only_one_that_listens_to_it()
        {
            var rig = new SchedRig();
            var b = new BrainBuilder("Sleeper");
            var a = b.State("A").Action(SchedRig.CountType);
            var woke = b.State("Woke").Action(SchedRig.CountType);
            b.Any(woke).On(SchedRig.Alarm);
            b.Start(a);
            var npc = rig.Spawn(b.Build(), "ears", NpcTickClass.Asleep);
            var deaf = rig.Spawn(SchedRig.Forever(), "deaf", NpcTickClass.Asleep);
            rig.Frames(5, 1);
            Assert.AreEqual(1, rig.Touched("ears"));

            Assert.IsTrue(rig.World.Send(npc, SchedRig.Alarm));
            Assert.IsFalse(rig.World.Send(deaf, SchedRig.Alarm), "its brain does not listen: it is not woken for nothing");
            rig.Frame(1);
            Assert.IsTrue(npc.IsActive("Woke"));
            Assert.AreEqual(1, rig.World.LastTicked);
            rig.Frames(5, 1);
            Assert.AreEqual(2, rig.Touched("ears"), "and asleep again");
            Assert.AreEqual(1, rig.Touched("deaf"));
        }

        [Test]
        public void A_wait_wakes_a_sleeping_instance_when_it_is_over_and_the_time_it_slept_is_given_to_it_whole()
        {
            var rig = new SchedRig();
            var b = new BrainBuilder("Waiter");
            var wait = b.State("Wait").Wait(5f);
            var after = b.State("After").Action(SchedRig.CountType);
            wait.OnSuccess(after);
            b.Start(wait);
            var npc = rig.Spawn(b.Build(), "w", NpcTickClass.Asleep);

            var ticks = 0;
            var wokeAt = -1.0;
            for (var i = 0; i < 80; i++)
            {
                rig.Frame(0.1);
                ticks += rig.World.LastTicked;
                if (wokeAt < 0 && npc.IsActive("After")) wokeAt = rig.Now;
            }
            Assert.AreEqual(2, ticks, "the first tick that enters the wait, and the one that ends it: nothing in between");
            Assert.That(wokeAt, Is.InRange(5.05, 5.35), "five seconds after it began");
            Assert.AreEqual(1, rig.Touches.Count(t => t.State == "After"));
            Assert.IsEmpty(rig.Problems);
        }

        [Test]
        public void A_time_in_state_condition_and_the_cooldown_of_a_transition_that_waits_wake_a_sleeping_instance()
        {
            var rig = new SchedRig();
            var b = new BrainBuilder("Timers");
            var a = b.State("A").Action(SchedRig.CountType);
            var late = b.State("Late").Action(SchedRig.CountType);
            var again = b.State("Again").Action(SchedRig.CountType);
            a.To(late).When(NpcWhen.After(3f));
            b.Any(again).When(NpcWhen.True(true)).Cooldown(4, NpcCooldownFrom.Enter).Reenter();
            b.Start(a);
            var npc = rig.Spawn(b.Build(), "t", NpcTickClass.Asleep);

            var ticks = 0;
            for (var i = 0; i < 160; i++)
            {
                rig.Frame(0.1);
                ticks += rig.World.LastTicked;
            }
            // the first tick enters A and the global transition takes the NPC to "Again" at once, then every four seconds (a cooldown of 4 from entering): at 0.1, 4.2, 8.3, 12.4 (a frame late each time)
            var entries = rig.Touches.Where(t => t.State == "Again").Select(t => t.Now).ToList();
            Assert.That(entries.Count, Is.InRange(4, 5), string.Join(", ", entries));
            Assert.AreEqual(4.0, entries[1] - entries[0], 0.3);
            Assert.That(ticks, Is.LessThanOrEqualTo(entries.Count + 1), "it was ticked for the timers, and at no other time");
            Assert.IsFalse(npc.IsActive("Late"), "the time in a state the NPC was taken out of does not count");
        }

        [Test]
        public void A_time_in_state_condition_alone_wakes_the_instance_when_the_time_is_up()
        {
            var rig = new SchedRig();
            var b = new BrainBuilder("Late");
            var a = b.State("A").Action(SchedRig.CountType);
            var late = b.State("Late").Action(SchedRig.CountType);
            a.To(late).When(NpcWhen.After(3f));
            b.Start(a);
            var npc = rig.Spawn(b.Build(), "t", NpcTickClass.Asleep);
            var ticks = 0;
            var at = -1.0;
            for (var i = 0; i < 60; i++)
            {
                rig.Frame(0.1);
                ticks += rig.World.LastTicked;
                if (at < 0 && npc.IsActive("Late")) at = rig.Now;
            }
            Assert.AreEqual(2, ticks);
            Assert.That(at, Is.InRange(3.05, 3.35));
        }

        [Test]
        public void A_movement_that_tells_how_long_it_takes_wakes_a_sleeping_instance_on_arrival_and_a_bodyless_one_walks_in_the_core()
        {
            var rig = new SchedRig();
            var b = new BrainBuilder("Walker");
            var go = b.State("Go").MoveTo(new NpcPosition(30, 0, 0));
            var there = b.State("There").Action(SchedRig.CountType);
            go.OnSuccess(there);
            b.Start(go);
            var legs = new NpcBodylessMovement(rig.World) { Speed = 3f };
            var npc = rig.Spawn(b.Build(), "w", NpcTickClass.Asleep, new NpcSpawn { Movement = legs });

            var ticks = 0;
            var at = -1.0;
            for (var i = 0; i < 130; i++)
            {
                rig.Frame(0.1);
                ticks += rig.World.LastTicked;
                if (at < 0 && npc.IsActive("There")) at = rig.Now;
                if (i == 49)
                {
                    Assert.IsTrue(npc.TryGetPosition(out var halfway));
                    Assert.AreEqual(15f, halfway.X, 0.5f, "five seconds of ten: halfway, though nothing ticked");
                }
            }
            Assert.AreEqual(2, ticks, "it set off, and it was woken when it arrived");
            Assert.That(at, Is.InRange(10.05, 10.35));
            Assert.IsTrue(npc.TryGetPosition(out var end));
            Assert.AreEqual(30f, end.X, 1e-3f);
        }

        [Test]
        public void A_bodyless_movement_can_teleport_and_fails_for_a_target_it_cannot_find()
        {
            var rig = new SchedRig();
            var legs = new NpcBodylessMovement(rig.World, (in MoveTarget t, out NpcPosition p) =>
            {
                p = new NpcPosition(7, 0, 0);
                return t.Kind == MoveTargetKind.Marker;
            }) { Teleport = true };
            var handle = legs.MoveTo(MoveTarget.From(NpcValue.Marker(Guid.NewGuid())), new MoveOptions(0));
            Assert.AreEqual(MoveState.Arrived, legs.StateOf(handle));
            Legs(legs, 7);
            var lost = legs.MoveTo(MoveTarget.From(NpcValue.Entity(new object())), new MoveOptions(0));
            Assert.AreEqual(MoveState.Failed, legs.StateOf(lost));
            Assert.AreEqual(MoveState.Failed, legs.StateOf(handle), "an old handle is for an old movement");
            Assert.IsTrue(float.IsPositiveInfinity(legs.SecondsLeft(lost)));

            var slow = new NpcBodylessMovement(rig.World);
            var go = slow.MoveTo(MoveTarget.From(NpcValue.Position(6, 0, 0)), new MoveOptions(2f));
            Assert.AreEqual(3f, slow.SecondsLeft(go), 1e-3f);
            slow.Stop(go);
            Assert.AreEqual(MoveState.Failed, slow.StateOf(go));
        }

        private static void Legs(NpcBodylessMovement legs, float x)
        {
            Assert.IsTrue(legs.TryGetPosition(out var at));
            Assert.AreEqual(x, at.X);
        }

        // ── level of detail ──

        [Test]
        public void The_distance_policy_puts_each_ring_in_its_class_and_a_border_has_a_dead_zone()
        {
            var distance = 0f;
            var policy = new NpcDistanceLod(_ => distance) { ActiveRadius = 10, NearRadius = 30, FarRadius = 100, Hysteresis = 2 };
            var rig = new SchedRig();
            var npc = rig.Spawn(SchedRig.Forever(), "n");

            NpcTickClass At(float d, NpcTickClass current)
            {
                distance = d;
                return policy.Classify(npc, current);
            }

            Assert.AreEqual(NpcTickClass.Active, At(5, NpcTickClass.Far));
            Assert.AreEqual(NpcTickClass.Near, At(20, NpcTickClass.Active));
            Assert.AreEqual(NpcTickClass.Far, At(60, NpcTickClass.Near));
            Assert.AreEqual(NpcTickClass.Asleep, At(150, NpcTickClass.Far));

            // on the border of Active (10): inside it stays inside up to 12, outside it comes in only below 8
            Assert.AreEqual(NpcTickClass.Active, At(11.9f, NpcTickClass.Active));
            Assert.AreEqual(NpcTickClass.Near, At(12.1f, NpcTickClass.Active));
            Assert.AreEqual(NpcTickClass.Near, At(9f, NpcTickClass.Near), "9 is inside the radius, and not yet 2 inside it");
            Assert.AreEqual(NpcTickClass.Active, At(7.9f, NpcTickClass.Near));
            // the same at the border of Far (100) and of sleep
            Assert.AreEqual(NpcTickClass.Far, At(101.9f, NpcTickClass.Far));
            Assert.AreEqual(NpcTickClass.Asleep, At(98.5f, NpcTickClass.Asleep));
            Assert.AreEqual(NpcTickClass.Far, At(97.9f, NpcTickClass.Asleep));
            // not known: it stays where it is
            Assert.AreEqual(NpcTickClass.Near, At(float.NaN, NpcTickClass.Near));
            Assert.Throws<ArgumentNullException>(() => new NpcDistanceLod(null));
        }

        [Test]
        public void A_policy_of_the_world_is_asked_about_every_instance_within_its_interval_and_changes_their_classes()
        {
            var rig = new SchedRig();
            var far = new HashSet<string>();
            rig.World.Schedule.LodInterval = 1f;
            rig.World.Schedule.LodPolicy = new Policy(i => far.Contains(i.Id) ? NpcTickClass.Far : NpcTickClass.Near);
            for (var i = 0; i < 20; i++) rig.Spawn(SchedRig.Forever(), "n" + i);
            Assert.AreEqual(20, rig.World.CountOf(NpcTickClass.Near), "asked when it is made: no instance starts in the wrong class");
            rig.Frame(0.1);

            for (var i = 0; i < 10; i++) far.Add("n" + i);
            rig.Frames(4, 0.1); // 0.4 s: 8 instances asked
            var changed = rig.World.CountOf(NpcTickClass.Far);
            Assert.That(changed, Is.InRange(1, 9), "a slice of them, not all at once");
            rig.Frames(12, 0.1);
            Assert.AreEqual(10, rig.World.CountOf(NpcTickClass.Far), "everyone has been asked within a second");
            Assert.AreEqual(10, rig.World.CountOf(NpcTickClass.Near));

            far.Clear();
            rig.Frames(12, 0.1);
            Assert.AreEqual(20, rig.World.CountOf(NpcTickClass.Near));
        }

        [Test]
        public void A_policy_that_fails_is_told_once_and_the_classes_stay_as_they_are_until_another_is_given()
        {
            var rig = new SchedRig();
            rig.Spawn(SchedRig.Forever(), "n", NpcTickClass.Far);
            rig.World.Schedule.LodPolicy = new Policy(_ => throw new InvalidOperationException("broken"));
            rig.Frames(10, 0.1);
            Assert.AreEqual(1, rig.Problems.Count(p => p.Contains("level-of-detail")));
            Assert.AreEqual(NpcTickClass.Far, rig.World.Instances[0].TickClass);

            rig.World.Schedule.LodPolicy = new Policy(_ => NpcTickClass.Active);
            rig.Frames(15, 0.1);
            Assert.AreEqual(NpcTickClass.Active, rig.World.Instances[0].TickClass);
        }

        [Test]
        public void A_policy_may_put_instances_to_sleep_and_an_event_still_reaches_them()
        {
            var rig = new SchedRig();
            var b = new BrainBuilder("Sleeper");
            var a = b.State("A").Action(SchedRig.CountType);
            var woke = b.State("Woke").Action(SchedRig.CountType);
            b.Any(woke).On(SchedRig.Alarm);
            b.Start(a);
            var npc = rig.Spawn(b.Build(), "s");
            rig.World.Schedule.LodPolicy = new Policy(_ => NpcTickClass.Asleep);
            rig.Frames(15, 0.1);
            Assert.AreEqual(NpcTickClass.Asleep, npc.TickClass);
            var before = rig.Touched("s");
            rig.Frames(10, 0.1);
            Assert.AreEqual(before, rig.Touched("s"));
            rig.World.Send(npc, SchedRig.Alarm);
            rig.Frame(0.1);
            Assert.IsTrue(npc.IsActive("Woke"));
        }

        [Test]
        public void Who_hears_an_event_is_the_game_to_say_and_a_distance_filter_is_there_for_it()
        {
            var rig = new SchedRig();
            var b = new BrainBuilder("Listener");
            var a = b.State("A").Action(SchedRig.CountType);
            var woke = b.State("Woke").Action(SchedRig.CountType);
            b.Any(woke).On(SchedRig.Alarm);
            b.Start(a);
            var program = b.Build();
            var near = rig.Spawn(program, "near", NpcTickClass.Active, new NpcSpawn { Movement = new NpcBodylessMovement(rig.World, null, new NpcPosition(3, 0, 0)) });
            var far = rig.Spawn(program, "far", NpcTickClass.Active, new NpcSpawn { Movement = new NpcBodylessMovement(rig.World, null, new NpcPosition(30, 0, 0)) });
            var nowhere = rig.Spawn(program, "nowhere");
            rig.Frame(1);

            var sent = rig.World.Broadcast(new NpcEvent(SchedRig.Alarm), NpcFilters.Within(new NpcPosition(0, 0, 0), 10f));
            Assert.AreEqual(1, sent);
            rig.Frame(1);
            Assert.IsTrue(near.IsActive("Woke"));
            Assert.IsFalse(far.IsActive("Woke"));
            Assert.IsFalse(nowhere.IsActive("Woke"));

            Assert.AreEqual(2, rig.World.Broadcast(new NpcEvent(SchedRig.Alarm), NpcFilters.Within(new NpcPosition(0, 0, 0), 10f, includeUnknown: true)), "the one near that already woke takes it again; the unknown one too");
        }

        // ── what a sleeping instance must not lose (all of it works the same for every class; the times are not round, to be at the edge of what a float tells) ──

        private static readonly NpcEventType Kept = new NpcEventType("Kept", null, 5f);

        [TestCase(NpcTickClass.Active)]
        [TestCase(NpcTickClass.Near)]
        [TestCase(NpcTickClass.Far)]
        [TestCase(NpcTickClass.Asleep)]
        public void An_event_that_was_heard_and_not_taken_is_gone_when_its_time_is_up_though_nobody_ticked_the_sleeper_for_long(NpcTickClass tickClass)
        {
            var rig = new SchedRig();
            var b = new BrainBuilder("Kept");
            var flag = b.Memory("flag", false);
            var wait = b.State("Wait").Wait(100f);
            var after = b.State("After").Action(SchedRig.CountType);
            var woke = b.State("Woke").Action(SchedRig.CountType);
            wait.OnSuccess(after);
            b.Any(woke).On(Kept).When(NpcWhen.True(flag));
            b.Start(wait);
            var npc = rig.Spawn(b.Build(), "k", tickClass);
            const double step = 0.37;

            rig.Frames(3, step);
            Assert.IsTrue(rig.World.Send(npc, Kept)); // sent at 1.11, kept for 5 seconds, and nothing takes it: the flag is false
            rig.Frames(130, step); // until 49.21
            npc.Set(flag, true);
            rig.Frames(300, step); // until 160: the wait is over at 100, and the sleeper was ticked then for the first time in ninety seconds
            Assert.IsTrue(npc.IsActive("After"), npc.DescribeActive());
            Assert.AreEqual(0, rig.Touches.Count(t => t.State == "Woke"), "an event of the second second does not take the NPC away at the hundredth");
            Assert.IsEmpty(rig.Problems);

            // the same event sent when the flag is up is taken, so the test sees what it is about
            Assert.IsTrue(rig.World.Send(npc, Kept));
            rig.Frames(20, step);
            Assert.IsTrue(npc.IsActive("Woke"));
        }

        [TestCase(NpcTickClass.Active)]
        [TestCase(NpcTickClass.Near)]
        [TestCase(NpcTickClass.Far)]
        [TestCase(NpcTickClass.Asleep)]
        public void More_transitions_than_a_tick_may_make_go_on_in_the_next_tick_also_for_an_instance_that_sleeps(NpcTickClass tickClass)
        {
            var rig = new SchedRig();
            var b = new BrainBuilder("Chain");
            var counter = b.Memory("counter", 0);
            var states = Enumerable.Range(0, 12).Select(i => b.State("S" + i).SetMemory(counter, i + 1)).ToList();
            var end = b.State("End").Action(SchedRig.CountType);
            for (var i = 0; i < states.Count; i++) states[i].OnSuccess(i + 1 < states.Count ? states[i + 1] : end);
            b.Start(states[0]);
            var npc = rig.Spawn(b.Build(), "c", tickClass);

            var ticks = 0;
            for (var i = 0; i < 60 && !npc.IsActive("End"); i++)
            {
                rig.Frame(0.37);
                ticks += rig.World.LastTicked;
            }
            Assert.IsTrue(npc.IsActive("End"), npc.DescribeActive());
            Assert.AreEqual(12, npc.Get(counter).AsInt);
            if (tickClass == NpcTickClass.Asleep) Assert.AreEqual(2, ticks, "eight transitions in the first tick, four in the next, which it asked for itself");
        }

        [TestCase(NpcTickClass.Active, 64f, false)]
        [TestCase(NpcTickClass.Asleep, 64f, false)]
        [TestCase(NpcTickClass.Asleep, 64f, true)]
        [TestCase(NpcTickClass.Asleep, 3600f, false)]
        [TestCase(NpcTickClass.Asleep, 3600f, true)]
        [TestCase(NpcTickClass.Asleep, 100000f, true)]
        [TestCase(NpcTickClass.Near, 3600f, true)]
        [TestCase(NpcTickClass.Far, 3600f, true)]
        public void A_condition_on_a_long_time_in_the_state_wakes_the_sleeper_though_the_time_is_a_float_in_it(NpcTickClass tickClass, float seconds, bool strictly)
        {
            var rig = new SchedRig();
            var b = new BrainBuilder("Long");
            var a = b.State("A").Action(SchedRig.CountType);
            var late = b.State("Late").Action(SchedRig.CountType);
            a.To(late).When(NpcWhen.TimeInState(strictly ? NpcCompare.Greater : NpcCompare.GreaterOrEqual, seconds));
            b.Start(a);
            var npc = rig.Spawn(b.Build(), "l", tickClass);
            rig.Frame(0.37);
            Assert.IsTrue(npc.IsActive("A"));
            var enteredAt = rig.Now;

            rig.Frame(seconds - 0.001); // just before
            Assert.IsTrue(npc.IsActive("A"));
            rig.Frame(0.001); // exactly at the time: "at least" holds, "more than" does not, and the instance is not due yet either way
            var ticks = 0;
            var woke = -1.0;
            for (var i = 0; i < 40 && !npc.IsActive("Late"); i++)
            {
                rig.Frame(tickClass == NpcTickClass.Far ? 0.5 : 0.07);
                ticks += rig.World.LastTicked;
                if (npc.IsActive("Late")) woke = rig.Now - enteredAt;
            }
            Assert.IsTrue(npc.IsActive("Late"), npc.DescribeActive());
            Assert.Less(woke, seconds + 3, "woken within a few seconds of the time");
            if (tickClass == NpcTickClass.Asleep) Assert.LessOrEqual(ticks, 3, "woken for it, not ticked all the while");
        }

        [Test]
        public void A_policy_that_failed_is_asked_again_when_it_is_given_again()
        {
            var rig = new SchedRig();
            rig.Spawn(SchedRig.Forever(), "n", NpcTickClass.Far);
            var broken = true;
            var policy = new Policy(_ => broken ? throw new InvalidOperationException("broken") : NpcTickClass.Active);
            rig.World.Schedule.LodPolicy = policy;
            rig.Frames(10, 0.37);
            Assert.AreEqual(NpcTickClass.Far, rig.World.Instances[0].TickClass);
            broken = false;
            rig.Frames(10, 0.37);
            Assert.AreEqual(NpcTickClass.Far, rig.World.Instances[0].TickClass, "not before it is given");
            rig.World.Schedule.LodPolicy = policy;
            rig.Frames(10, 0.37);
            Assert.AreEqual(NpcTickClass.Active, rig.World.Instances[0].TickClass);
        }

        // ── no allocations ──

        [Test]
        public void A_tick_of_a_world_with_every_class_a_policy_a_budget_and_sleepers_allocates_nothing()
        {
            var crowd = new NpcCrowd(60, true, true);
            var step = 0;
            crowd.World.Schedule.BudgetMilliseconds = 50; // a budget that is never reached, but is measured every time
            crowd.World.Schedule.LodInterval = 0.5f;
            crowd.World.Schedule.LodPolicy = new NpcDistanceLod(instance => (instance.Order * 7 + step) % 100) { ActiveRadius = 20, NearRadius = 45, FarRadius = 80, Hysteresis = 3 };
            for (var i = 0; i < 3000; i++)
            {
                step++;
                crowd.Run(1); // the classes come and go, instances sleep and are woken by the events of the crowd, the pools reach their size
            }
            Assert.Greater(crowd.World.CountOf(NpcTickClass.Asleep), 0);
            Assert.Greater(crowd.World.CountOf(NpcTickClass.Far), 0);
            Assert.Greater(crowd.World.CountOf(NpcTickClass.Near), 0);
            Assert.Greater(crowd.World.CountOf(NpcTickClass.Active), 0);

            var visits = crowd.Visits;
            TestDelegate frames = () =>
            {
                for (var i = 0; i < 1500; i++)
                {
                    step++;
                    crowd.Run(1);
                }
            };
            Assert.That(frames, Is.Not.AllocatingGCMemory());
            Assert.AreEqual(0, crowd.Complaints);
            Assert.GreaterOrEqual(crowd.Visits, visits);
        }

        private sealed class Policy : INpcLodPolicy
        {
            private readonly Func<NpcInstance, NpcTickClass> _classify;

            public Policy(Func<NpcInstance, NpcTickClass> classify) { _classify = classify; }

            public NpcTickClass Classify(NpcInstance instance, NpcTickClass current) => _classify(instance);
        }
    }
}
