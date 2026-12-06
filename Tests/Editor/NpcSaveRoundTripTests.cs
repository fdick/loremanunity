using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Loreman.Npc;
using NUnit.Framework;

namespace Loreman.Dialogues.Tests
{
    /// <summary>
    /// Save, load, go on: a world that was saved in the middle of everything and loaded into another one does what the first one did, tick by tick, in every tick class. Four NPCs (Active, Near, Far,
    /// Asleep) run a brain that has a parallel, a composite that resumes, a sub-brain with a kept variable, interrupts that nest, an uninterruptible state, cooldowns, limits, a chance (the random
    /// generator), events that are kept and events that wait, and a clock that goes in steps of a sixteenth of a second, so that the sums of times are exact.
    /// </summary>
    public class NpcSaveRoundTripTests
    {
        private const double Step = 1.0 / 16;
        private const int Steps = 230;
        private static readonly string[] Ids = { "a", "n", "f", "s" };
        private static readonly NpcTickClass[] Classes = { NpcTickClass.Active, NpcTickClass.Near, NpcTickClass.Far, NpcTickClass.Asleep };

        private static readonly NpcEventType Greet = new NpcEventType("Greet", new[] { new NpcParam("who", NpcValueType.Int) });
        private static readonly NpcEventType Alarm = new NpcEventType("Alarm", new[] { new NpcParam("loud", NpcValueType.Int) });
        private static readonly NpcEventType Beep = new NpcEventType("Beep", null, 2f);

        private static readonly int[] Beeps = { 5, 33, 90, 150, 151 };
        private static readonly int[] Greets = { 40, 74, 100, 160 };
        private static readonly int[] Alarms = { 46, 70, 71, 110, 170 };

        private static BrainProgram Rich()
        {
            var b = new BrainBuilder("Rich");
            var pause = b.Param("pause", NpcValue.Duration(0.5f));
            var visits = b.Memory("visits", 0);
            var mood = b.Memory("mood", 0f);
            var friend = b.Memory("friend", 0);

            var duty = b.Parallel("Duty");
            var main = duty.Branch("Main");
            var patrol = main.Composite("Patrol").Resume();
            var rest = patrol.State("Rest").Wait(pause);
            var work = patrol.State("Work").Action(SaveWorld.Saver, "work");
            var breath = patrol.State("Breath").Wait(0.25f);
            rest.OnSuccess(work);
            work.OnSuccess(breath).Add(visits, 1);
            breath.OnSuccess(rest);
            patrol.Start(rest);
            var nap = main.State("Nap").Wait(0.5f);
            patrol.To(nap).When(NpcWhen.Chance(0.05f)).Id("sleepy");
            nap.OnSuccess(patrol);
            nap.To(patrol).On(Beep).Id("beep");
            main.Start(patrol);

            var eyes = duty.Branch("Eyes");
            var look = eyes.State("Look").Wait(0.375f);
            var blink = eyes.State("Blink").Wait(0.125f);
            look.OnSuccess(blink);
            blink.OnSuccess(look);
            eyes.Start(look);

            var chat = b.SubBrain("Chat");
            var turns = chat.Local("turns", 0, true);
            var listen = chat.State("Listen").Wait(0.25f);
            var answer = chat.State("Answer").Wait(0.25f);
            listen.OnSuccess(answer).Add(turns, 1);
            answer.OnSuccess(chat.ExitSuccess());
            chat.Start(listen);

            var alert = b.State("Alert").Wait(0.75f).Uninterruptible();
            b.Any(chat).On(Greet).Interrupt().Set(friend, NpcArg.Field("who")).Id("greet");
            chat.OnFinished(BrainBuilder.Back);
            b.Any(alert).On(Alarm).Interrupt().Add(mood, NpcArg.Field("loud")).Cooldown(1.5f, NpcCooldownFrom.Enter).MaxFires(3).Id("alarm");
            alert.OnFinished(BrainBuilder.Back);
            b.Start(duty);
            return b.Build();
        }

        /// <summary>One run of the four NPCs: events at fixed steps, one update a step.</summary>
        private sealed class Sim
        {
            public readonly SaveWorld World = new SaveWorld();
            public NpcInstance[] Npcs = new NpcInstance[0];
            private readonly double _offset;

            /// <param name="offset">What is taken off the time of a step: the clock of a world that was loaded starts when its save was made.</param>
            public Sim(double offset)
            {
                _offset = offset;
                World.FinishAfter["work"] = 3;
                World.World.Schedule.NearInterval = 0.25f;
                World.World.Schedule.FarInterval = 1f;
            }

            public void Spawn(bool withClasses)
            {
                var program = Rich();
                Npcs = Ids.Select((id, i) => World.Spawn(program, id, withClasses ? Classes[i] : NpcTickClass.Active, default, (ulong)(11 * (i + 1)))).ToArray();
            }

            public static double TimeOf(int step) => (step + 1) * Step;

            public void Events(int step)
            {
                var all = World.World.Instances;
                if (Beeps.Contains(step)) foreach (var npc in all) World.World.Send(npc, Beep);
                if (Greets.Contains(step)) foreach (var npc in all) World.World.Send(npc, new NpcEvent(Greet).Set("who", step));
                if (Alarms.Contains(step)) foreach (var npc in all) World.World.Send(npc, new NpcEvent(Alarm).Set("loud", 2));
            }

            public void Update(int step) => World.World.Update(TimeOf(step) - _offset);

            /// <summary>What the NPCs are, and what their actions did in the update.</summary>
            public string Describe()
            {
                var text = new StringBuilder();
                foreach (var npc in Npcs)
                {
                    text.Append(npc.Id).Append(':').Append(npc.DescribeActive())
                        .Append(" v").Append(npc.Get("visits").AsInt)
                        .Append(" m").Append(npc.Get("mood").AsFloat)
                        .Append(" f").Append(npc.Get("friend").AsInt)
                        .Append(" t").Append(npc.Get("turns").AsInt)
                        .Append(" d").Append(npc.InterruptDepth)
                        .Append(" e").Append(npc.PendingEvents)
                        .Append(" c").Append((int)npc.TickClass)
                        .Append(" | ");
                }
                return text.Append(World.Take()).ToString();
            }

            public List<string> Run(int from, int to, bool eventsOfFirst = true)
            {
                var trace = new List<string>();
                for (var step = from; step < to; step++)
                {
                    if (step > from || eventsOfFirst) Events(step);
                    Update(step);
                    trace.Add(Describe());
                }
                return trace;
            }
        }

        /// <summary>What the checkpoints have shown between them: a test that does not reach these says nothing.</summary>
        private sealed class Coverage
        {
            public int MaxDepth;
            public int Pending;
            public int AlertWithEvent;
            public int Cooldowns;
            public int Fires;
            public int Resumes;
            public readonly HashSet<string> Paths = new HashSet<string>();
            public readonly HashSet<NpcTickClass> Classes = new HashSet<NpcTickClass>();

            public void Add(NpcWorldSave save)
            {
                foreach (var record in save.instances)
                {
                    MaxDepth = Math.Max(MaxDepth, record.stack.Count);
                    Pending += record.events.Count;
                    if (record.events.Count > 0 && record.frames.Any(f => f.path == "Alert" && !f.finished)) AlertWithEvent++;
                    Cooldowns += record.cooldowns.Count;
                    Fires += record.fires.Count;
                    Resumes += record.resumes.Count;
                    Classes.Add((NpcTickClass)record.tickClass);
                    foreach (var frame in record.frames) Paths.Add(frame.path);
                }
            }
        }

        private static readonly (int Step, bool BeforeUpdate)[] Checkpoints =
        {
            (0, false), (1, true), (3, false), (6, true), (9, false), (12, true), (21, false), (33, true), (34, false), (41, false), (42, true), (47, false), (48, true), (51, false),
            (53, true), (55, false), (60, true), (75, false), (75, true), (77, false), (99, false), (100, true), (130, false), (161, true), (171, false), (200, true),
        };

        /// <summary>The numbers of a save with the dust of their sums shaken off (a timer of a sleeper is worked out again from what it waits for).</summary>
        private static string Rounded(string json) =>
            System.Text.RegularExpressions.Regex.Replace(json, @"\d+(\.\d+([Ee][-+]?\d+)?|[Ee][-+]?\d+)", m => double.Parse(m.Value, System.Globalization.CultureInfo.InvariantCulture).ToString("F8", System.Globalization.CultureInfo.InvariantCulture));

        private static void Check(int checkpoint, bool beforeUpdate, bool loadFirst, List<string> uninterrupted, Coverage coverage)
        {
            var where = "saved " + (beforeUpdate ? "after the events of step " : "after the update of step ") + (beforeUpdate ? checkpoint : checkpoint - 1) + (loadFirst ? ", loaded before the NPCs are spawned" : ", loaded into the NPCs");

            // the world that is saved: it runs up to the checkpoint (it is the uninterrupted one, run again, which also shows that a run is the same every time)
            var first = new Sim(0);
            first.Spawn(true);
            var before = first.Run(0, checkpoint);
            for (var i = 0; i < checkpoint; i++) Assert.AreEqual(uninterrupted[i], before[i], "a run is the same every time, step " + i);
            if (beforeUpdate) first.Events(checkpoint);
            var save = first.World.World.Save();
            coverage.Add(save);
            var json = save.ToJson();

            // another world, whose clock starts where the first one's was when it was saved
            var second = new Sim(checkpoint == 0 ? 0 : Sim.TimeOf(checkpoint - 1));
            var loaded = NpcSaveJson.FromJson(json);
            Assert.IsNotNull(loaded, where);
            NpcRestoreReport report;
            if (loadFirst)
            {
                report = second.World.World.Load(loaded);
                Assert.AreEqual(4, report.PendingCount, where);
                second.Spawn(false);
            }
            else
            {
                second.Spawn(false);
                report = second.World.World.Load(loaded);
            }
            Assert.IsTrue(report.IsValid, where);
            Assert.IsFalse(report.HasResets, where + ": " + report.Summary());
            Assert.AreEqual(0, second.World.World.PendingCount, where);
            Assert.AreEqual(0, second.World.Problems.Count, where + ": " + string.Join("; ", second.World.Problems));
            second.World.Journal.Clear(); // what the restore told the actions is not what a run does

            // a save of what was just loaded is the save it was loaded from
            Assert.AreEqual(Rounded(json), Rounded(second.World.World.Save().ToJson()), where + ": save, load, save");

            var after = second.Run(checkpoint, Steps, !beforeUpdate);
            for (var i = 0; i < after.Count; i++) Assert.AreEqual(uninterrupted[checkpoint + i], after[i], where + ", step " + (checkpoint + i));
            Assert.AreEqual(0, second.World.Problems.Count, where + ": " + string.Join("; ", second.World.Problems));
        }

        [Test]
        public void A_world_that_was_saved_in_the_middle_of_everything_goes_on_as_the_one_that_was_not_stopped_in_every_class()
        {
            var uninterrupted = new Sim(0);
            uninterrupted.Spawn(true);
            var trace = uninterrupted.Run(0, Steps);
            var coverage = new Coverage();
            foreach (var (checkpoint, beforeUpdate) in Checkpoints) Check(checkpoint, beforeUpdate, false, trace, coverage);

            // that the run was worth comparing, and the checkpoints worth taking
            Assert.GreaterOrEqual(coverage.MaxDepth, 2, "two interrupts waited at some checkpoint");
            Assert.Greater(coverage.Pending, 0, "events waited");
            Assert.Greater(coverage.AlertWithEvent, 0, "an event waited while the uninterruptible state was active");
            Assert.Greater(coverage.Cooldowns, 0, "a cooldown was running");
            Assert.Greater(coverage.Fires, 0, "a limit of fires was counted");
            Assert.Greater(coverage.Resumes, 0, "a composite had its place to go on from");
            CollectionAssert.AreEquivalent(Classes, coverage.Classes, "every class");
            foreach (var path in new[] { "Duty/Main/Patrol/Work", "Duty/Main/Nap", "Chat/Answer", "Alert", "Duty/Eyes/Blink" })
                Assert.IsTrue(coverage.Paths.Contains(path), path + " was an active state at some checkpoint: " + string.Join(", ", coverage.Paths));
            Assert.IsTrue(trace.Any(t => t.Contains("work#3")), "the work was done");
            Assert.IsTrue(trace.Any(t => t.Contains(" v3 ")), "the visits were counted");
        }

        [Test]
        public void A_save_loaded_before_the_NPCs_are_spawned_goes_on_the_same_way_they_take_their_records_when_they_spawn()
        {
            var uninterrupted = new Sim(0);
            uninterrupted.Spawn(true);
            var trace = uninterrupted.Run(0, Steps);
            var coverage = new Coverage();
            foreach (var (checkpoint, beforeUpdate) in Checkpoints) Check(checkpoint, beforeUpdate, true, trace, coverage);
        }

        [Test]
        public void A_world_saved_twice_in_a_row_gives_two_equal_saves_and_loading_does_not_change_what_was_saved()
        {
            var sim = new Sim(0);
            sim.Spawn(true);
            sim.Run(0, 60);
            var one = sim.World.World.Save().ToJson();
            var two = sim.World.World.Save().ToJson();
            Assert.AreEqual(one, two, "saving changes nothing");
            sim.World.World.Load(NpcSaveJson.FromJson(one));
            Assert.AreEqual(one, sim.World.World.Save().ToJson(), "loading what a world saved into itself changes nothing");
        }
    }
}
