using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Loreman.Dialogues.Editor;
using Loreman.Npc;
using NUnit.Framework;
using UnityEditor.PackageManager;

namespace Loreman.Dialogues.Tests
{
    /// <summary>
    /// Stage 7 of the NPC module end to end: the two builds Loreman wrote of one project (<c>Tests/Fixtures/npc-stage7.lorebuild</c> and <c>npc-stage7-edited.lorebuild</c>, “NPC Layers”), read by
    /// the package and ticked. A sub-brain <c>Patrol</c> (which holds a sub-brain <c>Leg</c> twice) walks the warden, the scout and the courier along three routes with three rests; the warden has
    /// three heirs: the early warden overrides the states that hold the hour of sleep, the humming warden does without <c>Gossip</c> and hums instead, the jumpy warden heeds <c>Fire</c> and
    /// not <c>Alarm</c> (an override of the “any state” of the brain). The second file is the same project after the designer edited the sub-brains and the base: a look around in every leg, a longer
    /// default rest, <c>Gossip</c> deleted for <c>Stretch</c>, a longer alarm and sleep, <c>Quake</c> in the “any state” of the base. What the build tells about it is the business of the server's tests
    /// (<c>NpcStage7Tests</c> in Loreman); here is what the game does.
    /// </summary>
    public class NpcLayersTests
    {
        private static Guid Id(int n) => new Guid("0197a000-0000-7000-8000-" + n.ToString("x12"));

        private static readonly Guid Warden = Id(0x7501), Early = Id(0x7502), Humming = Id(0x7503), Jumpy = Id(0x7504), Scout = Id(0x7505), Courier = Id(0x7506);
        private static readonly Guid[] Everybody = { Warden, Early, Humming, Jumpy, Scout, Courier };

        private const string First = "npc-stage7.lorebuild", Second = "npc-stage7-edited.lorebuild";

        private static string FixturePath(string file) => Path.Combine(PackageInfo.FindForAssembly(typeof(NpcLayersTests).Assembly).resolvedPath, "Tests", "Fixtures", file);

        /// <summary>A world of the project: the game answers the hour, sleeps and hums; every NPC has legs that write down where it was sent.</summary>
        private sealed class Town : INpcLog, IDisposable
        {
            public sealed class Log : INpcLog
            {
                public readonly List<string> Problems = new List<string>();

                public void Warning(string message) => Problems.Add(message);

                public void Error(string message, Exception exception) => Problems.Add(message + " " + exception);
            }

            public readonly List<string> Problems = new List<string>();
            public readonly Dictionary<Guid, List<float>> Slept = new Dictionary<Guid, List<float>>();
            public readonly Dictionary<Guid, int> Hums = new Dictionary<Guid, int>();
            public readonly Dictionary<Guid, Legs> Routes = new Dictionary<Guid, Legs>();
            public readonly Dictionary<Guid, NpcInstance> Npcs = new Dictionary<Guid, NpcInstance>();
            public readonly NpcBuildData Data;
            public readonly NpcWorld World;
            private readonly LoreBuildFile _file;
            private double _now;
            public int Hour = 12;

            public Town(string fixture)
            {
                _file = LoreBuildFile.Open(FixturePath(fixture));
                Data = NpcBuildReader.Read(_file.Read(_file.Manifest.npc.catalog));
                var registry = new NpcRegistry()
                    .Register(Data.FindAction("Sleep"), () => new Sleeping(this))
                    .Register(Data.FindAction("Hum"), () => new Humming(this))
                    .Register(Data.FindQuery("Hour"), (ctx, args) => NpcValue.Int(Hour));
                World = new NpcWorld(registry, this);
            }

            public NpcInstance Spawn(Guid npc)
            {
                var spawn = Data.FindNpc(npc).NewSpawn();
                var legs = new Legs();
                spawn.Movement = legs;
                spawn.Seed = 1;
                Routes[npc] = legs;
                return Npcs[npc] = World.Spawn(Data.FindNpc(npc).Program, spawn);
            }

            public void SpawnAll() => SpawnOnly(Everybody);

            public void SpawnOnly(params Guid[] who)
            {
                foreach (var npc in who) Spawn(npc);
                Tick(0);
            }

            public void Tick(double seconds = 1)
            {
                _now += seconds;
                World.Update(_now);
            }

            public void Run(int seconds)
            {
                for (var i = 0; i < seconds; i++) Tick();
            }

            /// <summary>The markers an NPC was sent to, in order, by name.</summary>
            public string Route(Guid npc) => string.Join(",", Routes[npc].Targets.Select(t => Data.Markers.Single(m => m.Id == t).Name));

            public bool Active(Guid npc, string state) => Npcs[npc].IsActive(state);

            /// <summary>False when the program of the NPC does not listen to the event at all (nothing could ever take it).</summary>
            public bool Send(Guid npc, string eventName) => World.Send(Npcs[npc], Data.FindEvent(eventName));

            public string Where(Guid npc) => Npcs[npc].DescribeActive();

            public void Dispose() => _file.Dispose();

            void INpcLog.Warning(string message) => Problems.Add(message);

            void INpcLog.Error(string message, Exception exception) => Problems.Add(message + " " + exception);

            public sealed class Legs : IMovement
            {
                public readonly List<Guid> Targets = new List<Guid>();


                public MoveHandle MoveTo(in MoveTarget target, in MoveOptions options)
                {
                    Targets.Add(target.Marker);
                    return new MoveHandle(Targets.Count);
                }

                public MoveState StateOf(MoveHandle handle) => MoveState.Arrived;

                public void Stop(MoveHandle handle) { }
            }

            private sealed class Sleeping : NpcAction
            {
                private readonly Town _town;

                public Sleeping(Town town) { _town = town; }

                public override NpcStatus OnEnter(NpcContext ctx)
                {
                    var who = ctx.Instance.NpcId;
                    if (!_town.Slept.TryGetValue(who, out var list)) _town.Slept[who] = list = new List<float>();
                    list.Add(Args.Float(0));
                    return NpcStatus.Running;
                }

                public override NpcStatus OnTick(NpcContext ctx, float dt) => NpcStatus.Running;
            }

            private sealed class Humming : NpcAction
            {
                private readonly Town _town;
                private int _ticks;

                public Humming(Town town) { _town = town; }

                public override NpcStatus OnEnter(NpcContext ctx)
                {
                    _ticks = 0;
                    var who = ctx.Instance.NpcId;
                    _town.Hums[who] = (_town.Hums.TryGetValue(who, out var n) ? n : 0) + 1;
                    return NpcStatus.Running;
                }

                public override NpcStatus OnTick(NpcContext ctx, float dt) => ++_ticks >= 1 ? NpcStatus.Success : NpcStatus.Running;
            }
        }

        private static void Seen(Town town, Guid npc, string state, int within, string what)
        {
            for (var i = 0; i < within && !town.Active(npc, state); i++) town.Tick();
            Assert.IsTrue(town.Active(npc, state), what + ": " + town.Where(npc));
        }

        private static Town Alone(string fixture, Guid npc)
        {
            var town = new Town(fixture);
            town.SpawnOnly(npc);
            return town;
        }

        // ── the files ──

        [Test]
        public void The_two_files_are_the_two_editions_of_one_project()
        {
            foreach (var file in new[] { First, Second })
            {
                using (var open = LoreBuildFile.Open(FixturePath(file)))
                {
                    var npc = open.Manifest.npc;
                    Assert.AreEqual(5, npc.programs, file + ": the warden and the scout share one program");
                    Assert.AreEqual(6, npc.npcs, file);
                    Assert.AreEqual(12, npc.declarations, file);
                    var data = NpcBuildReader.Read(open.Read(npc.catalog));
                    CollectionAssert.AreEqual(Everybody, data.Npcs.Select(n => n.Id).ToArray(), file);
                    Assert.AreSame(data.FindNpc(Warden).Program, data.FindNpc(Scout).Program, file);
                    Assert.AreEqual("Warden (Early Warden)", data.FindNpc(Early).Program.Name, file);
                    Assert.AreEqual("Courier", data.FindNpc(Courier).Program.Name, file);
                    Assert.AreEqual(NpcTickClass.Near, data.FindNpc(Warden).TickClass, file);
                }
            }
            using (var first = LoreBuildFile.Open(FixturePath(First)))
            using (var second = LoreBuildFile.Open(FixturePath(Second)))
                Assert.AreNotEqual(first.Manifest.npc.hash, second.Manifest.npc.hash, "the edit is in the NPC part of the file");
        }

        // ── 7a: one sub-brain, three NPCs, three sets of arguments ──

        [Test]
        public void One_sub_brain_walks_three_NPCs_along_three_routes_with_three_rests()
        {
            using (var town = new Town(First))
            {
                town.SpawnAll();
                // the warden: gate and forge, three seconds at each; the scout: market and bench, one second; the courier: well and bed, the two seconds the sub-brain gives when nobody says
                Assert.AreEqual("Gate", town.Route(Warden));
                Assert.AreEqual("Market", town.Route(Scout));
                Assert.AreEqual("Well", town.Route(Courier));
                Assert.IsTrue(town.Active(Warden, "Patrol/Out/Linger"), town.Where(Warden));

                town.Run(1);
                Assert.AreEqual("Market,Bench", town.Route(Scout), "one second of rest");
                Assert.AreEqual("Gate", town.Route(Warden));
                Assert.AreEqual("Well", town.Route(Courier));
                town.Run(1);
                Assert.AreEqual("Well,Bed", town.Route(Courier), "two seconds of rest");
                Assert.AreEqual("Gate", town.Route(Warden), "three seconds of rest: not yet");
                town.Run(1);
                Assert.AreEqual("Gate,Forge", town.Route(Warden));
                Assert.IsTrue(town.Active(Warden, "Patrol/Back/Linger"), town.Where(Warden));
                Assert.IsEmpty(town.Problems);
            }
        }

        [Test]
        public void The_laps_come_back_to_the_memory_of_each_NPC_that_was_passed_to_the_sub_brain()
        {
            using (var town = new Town(First))
            {
                town.SpawnAll();
                Assert.AreEqual(0, town.Npcs[Warden].Get("rounds").AsInt);
                town.Run(6);
                Assert.AreEqual(1, town.Npcs[Warden].Get("rounds").AsInt, "a lap is two legs of three seconds");
                Assert.IsTrue(town.Active(Warden, "Pause"), town.Where(Warden));
                Assert.AreEqual(1, town.Npcs[Scout].Get("rounds").AsInt, "two seconds a lap, then the pause and the gossip: the scout counts in its own variable, though it has the warden's program");
                Assert.AreEqual(1, town.Npcs[Courier].Get("trips").AsInt, "four seconds a lap; the courier's variable has another name and another brain");
                Assert.AreEqual(1, town.Npcs[Early].Get("rounds").AsInt);
                town.Run(1);
                Assert.AreEqual(1, town.Npcs[Warden].Get("rounds").AsInt);
                Assert.AreEqual(2, town.Npcs[Early].Get("rounds").AsInt, "the early warden is on its second lap: a rest of one second in its own copy of the state");
                Assert.AreEqual(2, town.Npcs[Scout].Get("rounds").AsInt, "memory of the NPC is not reset when the sub-brain is entered again");
                Assert.IsEmpty(town.Problems);
            }
        }

        [Test]
        public void The_rounds_repeat_after_the_pause_and_the_gossip_with_the_sub_brain_entered_from_its_start_again()
        {
            using (var town = new Town(First))
            {
                town.SpawnAll();
                town.Run(9);
                Assert.AreEqual("Gate,Forge,Gate", town.Route(Warden));
                Assert.IsTrue(town.Active(Warden, "Patrol/Out/Linger"), town.Where(Warden));
                town.Run(3);
                Assert.AreEqual("Gate,Forge,Gate,Forge", town.Route(Warden));
                Assert.IsEmpty(town.Problems);
            }
        }

        // ── 7b: the three heirs ──

        [Test]
        public void The_early_warden_sleeps_from_eight_and_as_long_as_its_own_state_says_and_the_others_from_ten()
        {
            using (var town = new Town(First))
            {
                town.SpawnAll();
                town.Hour = 21;
                town.Tick();
                Assert.IsTrue(town.Active(Early, "Sleep"), town.Where(Early));
                Assert.IsFalse(town.Active(Warden, "Sleep"), "the base sleeps from ten");
                CollectionAssert.AreEqual(new[] { 9f }, town.Slept[Early]);
                Assert.IsFalse(town.Slept.ContainsKey(Warden));
                town.Hour = 22;
                town.Tick();
                Assert.IsTrue(town.Active(Warden, "Sleep"), town.Where(Warden));
                CollectionAssert.AreEqual(new[] { 6f }, town.Slept[Warden]);
                CollectionAssert.AreEqual(new[] { 6f }, town.Slept[Humming], "the humming warden keeps the sleep of the base");
                CollectionAssert.AreEqual(new[] { 6f }, town.Slept[Jumpy]);
                CollectionAssert.AreEqual(new[] { 9f }, town.Slept[Early], "and the early warden is not woken and put to sleep again");

                // the copy of Sleep has the arrow back: the base's wakes at ten, which would wake the early warden at once
                town.Hour = 21;
                town.Tick();
                Assert.IsTrue(town.Active(Early, "Sleep"), "still asleep at nine in the evening");
                Assert.IsFalse(town.Active(Warden, "Sleep"), "the base wakes below ten: " + town.Where(Warden));
                Assert.IsTrue(town.Active(Warden, "Patrol"), town.Where(Warden));
                town.Hour = 19;
                town.Tick();
                Assert.IsFalse(town.Active(Early, "Sleep"), town.Where(Early));
                Assert.IsTrue(town.Active(Early, "Patrol"), town.Where(Early));
                Assert.IsEmpty(town.Problems);
            }
        }

        [Test]
        public void The_early_warden_walks_the_rounds_its_own_sub_brain_state_gives_it_and_keeps_the_key_of_the_state_of_the_base()
        {
            using (var town = new Town(First))
            {
                town.SpawnAll();
                Assert.AreEqual("Bed", town.Route(Early), "its own post, a value it gave the parameter");
                town.Run(1);
                Assert.AreEqual("Bed,Forge", town.Route(Early), "one second of rest: the argument its copy of the state gives the sub-brain, and not the base's three");
                var early = town.Data.FindNpc(Early).Program;
                var basis = town.Data.FindNpc(Warden).Program;
                foreach (var state in new[] { "Patrol", "Sleep", "Patrol/Out/Walk", "Patrol/Back/Linger" })
                    Assert.AreEqual(basis.State(basis.FindState(state)).Key, early.State(early.FindState(state)).Key, state + ": a save of the base still finds the state of the override");
            }
        }

        [Test]
        public void The_humming_warden_never_gossips_but_hums_after_the_pause_and_then_goes_on_with_the_rounds()
        {
            using (var town = new Town(First))
            {
                town.SpawnAll();
                var program = town.Data.FindNpc(Humming).Program;
                Assert.AreEqual(-1, program.FindState("Gossip"), "the state is not in its program");
                Assert.GreaterOrEqual(town.Data.FindNpc(Warden).Program.FindState("Gossip"), 0);
                town.Run(6);
                Assert.IsTrue(town.Active(Humming, "Pause"), town.Where(Humming));
                town.Run(1);
                Assert.IsTrue(town.Active(Humming, "Hum"), "after the pause comes the state it added: " + town.Where(Humming));
                Assert.IsTrue(town.Active(Warden, "Gossip"), "while the base gossips");
                town.Run(1);
                Assert.IsTrue(town.Active(Humming, "Patrol"), town.Where(Humming));
                Assert.AreEqual(1, town.Hums[Humming]);
                Assert.AreEqual(6, town.Npcs[Humming].Get("hums").AsInt, "memory the heir added to the brain: it starts at the five the NPC gave and the arrow into Hum adds one");
                Assert.AreEqual(-1, town.Npcs[Warden].Program.FindVariable("hums"), "and the base has no such variable");
                Assert.AreEqual("Gate,Forge,Gate", town.Route(Humming), "back on the rounds a second sooner than the warden, who still gossips");
                Assert.IsFalse(town.Hums.ContainsKey(Warden));
                Assert.IsEmpty(town.Problems);
            }
        }

        [Test]
        public void The_jumpy_warden_heeds_fire_and_not_the_alarm_and_the_others_the_alarm_and_not_the_fire()
        {
            using (var town = new Town(First))
            {
                town.SpawnAll();
                // an event nobody in the program listens to cannot be sent at all
                Assert.IsFalse(town.Send(Jumpy, "Alarm"), "its own list of the “any state” has no alarm");
                foreach (var npc in new[] { Warden, Early, Humming }) Assert.IsFalse(town.Send(npc, "Fire"), "the base has no fire");
                town.Tick();
                foreach (var npc in new[] { Jumpy, Warden, Early, Humming }) Assert.IsFalse(town.Active(npc, "Alert"), town.Where(npc));

                Assert.IsTrue(town.Send(Jumpy, "Fire"));
                foreach (var npc in new[] { Warden, Early, Humming }) Assert.IsTrue(town.Send(npc, "Alarm"));
                town.Tick();
                foreach (var npc in new[] { Jumpy, Warden, Early, Humming }) Assert.IsTrue(town.Active(npc, "Alert"), town.Where(npc));
                town.Run(2);
                Assert.IsTrue(town.Active(Warden, "Alert"), "three seconds of alert");
                town.Run(2);
                foreach (var npc in new[] { Jumpy, Warden, Early, Humming }) Assert.IsFalse(town.Active(npc, "Alert"), town.Where(npc));
                Assert.IsTrue(town.Active(Jumpy, "Patrol"), town.Where(Jumpy));
                Assert.IsEmpty(town.Problems);
            }
        }

        [Test]
        public void The_jumpy_warden_gossips_longer_than_the_base_and_the_others_gossip_as_the_base_does()
        {
            using (var town = new Town(First))
            {
                town.SpawnAll();
                town.Run(7);
                Assert.IsTrue(town.Active(Jumpy, "Gossip"), town.Where(Jumpy));
                Assert.IsTrue(town.Active(Warden, "Gossip"), town.Where(Warden));
                town.Run(2);
                Assert.IsTrue(town.Active(Warden, "Patrol"), "two seconds of gossip: " + town.Where(Warden));
                Assert.IsTrue(town.Active(Jumpy, "Gossip"), "five seconds of gossip: " + town.Where(Jumpy));
                town.Run(3);
                Assert.IsTrue(town.Active(Jumpy, "Patrol"), town.Where(Jumpy));
            }
        }

        // ── the ceiling ──

        [Test]
        public void A_program_of_exactly_a_thousand_states_that_an_override_made_is_read_and_runs_and_the_heir_with_one_use_more_is_not_in_the_file()
        {
            using (var file = LoreBuildFile.Open(FixturePath("npc-stage7-limits.lorebuild")))
            {
                Assert.AreEqual(2, file.Manifest.npc.npcs, "the third NPC would have a program of eleven hundred states: the server left it out");
                var data = NpcBuildReader.Read(file.Read(file.Manifest.npc.catalog));
                var crowd = data.FindNpc(Id(0x7811)).Program;
                var fits = data.FindNpc(Id(0x7812)).Program;
                Assert.IsNull(data.FindNpc(Id(0x7813)));
                Assert.AreEqual(902, crowd.StateCount, "the root and 9 × 100 states and one that waits");
                Assert.AreEqual(1001, fits.StateCount, "the root and a thousand states: the most the core takes");
                Assert.AreEqual(crowd.State(crowd.FindState("Use3/W50")).Key, fits.State(fits.FindState("Use3/W50")).Key);

                var log = new Town.Log();
                var world = new NpcWorld(new NpcRegistry(), log);
                var instance = world.Spawn(fits);
                var now = 0.0;
                var reached = false;
                for (var i = 0; i < 400 && !reached; i++)
                {
                    world.Update(now += 1);
                    reached = instance.IsActive("Plain");
                }
                Assert.IsTrue(reached, "after nine rows it comes to the state that became a tenth: " + instance.DescribeActive());
                Assert.IsEmpty(log.Problems);
            }
        }

        // ── the second file: the project after the edit ──

        [Test]
        public void After_the_edit_the_sub_brains_look_around_in_every_leg_of_every_NPC_that_walks_them()
        {
            using (var town = new Town(Second))
            {
                town.SpawnAll();
                // the warden: three seconds of rest and one of looking around, in each of two legs; then the pause and the new stretch; no gossip
                Assert.AreEqual("Gate", town.Route(Warden));
                town.Run(3);
                Assert.IsTrue(town.Active(Warden, "Patrol/Out/Look around"), town.Where(Warden));
                Assert.AreEqual("Gate", town.Route(Warden));
                town.Run(1);
                Assert.AreEqual("Gate,Forge", town.Route(Warden));
                town.Run(4);
                Assert.IsTrue(town.Active(Warden, "Pause"), town.Where(Warden));
                Assert.AreEqual(1, town.Npcs[Warden].Get("rounds").AsInt);
                town.Run(1);
                Assert.IsTrue(town.Active(Warden, "Stretch"), town.Where(Warden));
                town.Run(1);
                Assert.IsTrue(town.Active(Warden, "Patrol/Out/Linger"), town.Where(Warden));
                Assert.AreEqual("Gate,Forge,Gate", town.Route(Warden));
                Assert.AreEqual(-1, town.Data.FindNpc(Warden).Program.FindState("Gossip"));
                Assert.IsEmpty(town.Problems);
            }
        }

        [Test]
        public void After_the_edit_each_NPC_that_uses_the_sub_brain_walks_the_new_state_including_those_that_override_the_state_that_holds_it()
        {
            foreach (var npc in Everybody)
                using (var town = Alone(Second, npc))
                {
                    var prefix = npc == Courier ? "Run" : "Patrol";
                    Seen(town, npc, prefix + "/Out/Look around", 12, "the first leg of " + npc);
                    Seen(town, npc, prefix + "/Back/Look around", 12, "the second leg of " + npc);
                    Assert.IsEmpty(town.Problems);
                }
        }

        [Test]
        public void After_the_edit_a_default_that_changed_reaches_those_that_take_it_and_not_those_that_were_given_a_value()
        {
            using (var town = new Town(Second))
            {
                town.SpawnAll();
                // the courier takes the default of the sub-brain: four seconds now (it was two)
                town.Run(3);
                Assert.AreEqual("Well", town.Route(Courier), "four seconds of rest");
                Assert.IsTrue(town.Active(Courier, "Run/Out/Linger"), town.Where(Courier));
                town.Run(1);
                Assert.IsTrue(town.Active(Courier, "Run/Out/Look around"), town.Where(Courier));
                town.Run(1);
                Assert.AreEqual("Well,Bed", town.Route(Courier));
                // the scout was given one second: a leg is a second of rest and a second of looking
                Assert.AreEqual("Market,Bench", town.Route(Scout));
            }
        }

        [Test]
        public void After_the_edit_the_kept_states_follow_the_base_the_alarm_is_longer_and_so_is_the_sleep()
        {
            using (var town = new Town(Second))
            {
                town.SpawnAll();
                Assert.IsTrue(town.Send(Warden, "Alarm"));
                Assert.IsTrue(town.Send(Early, "Alarm"));
                Assert.IsFalse(town.Send(Humming, "Fire")); // it has the alarm of the base, and not the fire
                Assert.IsTrue(town.Send(Jumpy, "Fire"));
                town.Tick();
                foreach (var npc in new[] { Warden, Early, Jumpy }) Assert.IsTrue(town.Active(npc, "Alert"), town.Where(npc));
                Assert.IsFalse(town.Active(Humming, "Alert"));
                town.Run(4);
                foreach (var npc in new[] { Warden, Early, Jumpy }) Assert.IsTrue(town.Active(npc, "Alert"), "five seconds now: " + town.Where(npc));
                town.Run(2);
                foreach (var npc in new[] { Warden, Early, Jumpy }) Assert.IsFalse(town.Active(npc, "Alert"), town.Where(npc));

                town.Hour = 23;
                town.Tick();
                foreach (var npc in new[] { Warden, Scout, Humming, Jumpy }) CollectionAssert.AreEqual(new[] { 7f }, town.Slept[npc], "the base sleeps seven hours now");
                CollectionAssert.AreEqual(new[] { 9f }, town.Slept[Early], "the override of the early warden is its own, and so is its nine");
                Assert.IsEmpty(town.Problems);
            }
        }

        [Test]
        public void After_the_edit_the_new_event_of_the_base_reaches_those_that_follow_its_any_state_and_not_the_one_that_made_it_its_own()
        {
            using (var town = new Town(Second))
            {
                town.SpawnAll();
                foreach (var npc in new[] { Warden, Early, Humming, Scout }) Assert.IsTrue(town.Send(npc, "Quake"), npc.ToString());
                Assert.IsFalse(town.Send(Jumpy, "Quake"), "nothing in its program listens to it");
                town.Tick();
                foreach (var npc in new[] { Warden, Early, Humming, Scout }) Assert.IsTrue(town.Active(npc, "Alert"), town.Where(npc));
                Assert.IsFalse(town.Active(Jumpy, "Alert"), "its list of the “any state” is its own: the base's new arrow is not in it");
            }
        }

        [Test]
        public void After_the_edit_what_the_heirs_kept_still_works_and_what_the_base_no_longer_has_does_not_trouble_them()
        {
            // the early warden: the hour and the sleep are still its own
            using (var town = Alone(Second, Early))
            {
                town.Hour = 20;
                town.Tick();
                Assert.IsTrue(town.Active(Early, "Sleep"), town.Where(Early));
                town.Hour = 12;
                town.Tick();
                Assert.IsTrue(town.Active(Early, "Patrol"), town.Where(Early));
                Assert.IsEmpty(town.Problems);
            }
            using (var town = Alone(Second, Warden))
            {
                town.Hour = 20;
                town.Tick();
                Assert.IsFalse(town.Active(Warden, "Sleep"), "the base sleeps from ten");
            }

            // the humming warden: its arrow goes first, so it hums after the pause and the new Stretch is not its way
            using (var town = Alone(Second, Humming))
            {
                var stretched = 0;
                for (var i = 0; i < 60; i++)
                {
                    town.Tick();
                    if (town.Active(Humming, "Stretch")) stretched++;
                }
                Assert.Greater(town.Hums[Humming], 3, "it hummed on every round");
                Assert.AreEqual(0, stretched);
                Assert.IsEmpty(town.Problems);
            }

            // the jumpy warden: its copy of Gossip is not in its program, so after the pause comes the stretch
            using (var town = Alone(Second, Jumpy))
            {
                Assert.AreEqual(-1, town.Data.FindNpc(Jumpy).Program.FindState("Gossip"));
                var seen = new HashSet<string>();
                for (var i = 0; i < 30; i++)
                {
                    town.Tick();
                    if (town.Active(Jumpy, "Pause")) seen.Add("Pause");
                    if (town.Active(Jumpy, "Stretch")) seen.Add("Stretch");
                }
                CollectionAssert.AreEquivalent(new[] { "Pause", "Stretch" }, seen);
                Assert.IsEmpty(town.Problems);
            }
        }

        [Test]
        public void The_keys_of_the_states_that_both_files_have_are_the_same_so_a_save_of_the_first_finds_them_in_the_second()
        {
            using (var first = new Town(First))
            using (var second = new Town(Second))
            {
                var kept = new[] { "Patrol", "Pause", "Sleep", "Alert", "Patrol/Out", "Patrol/Out/Walk", "Patrol/Out/Linger", "Patrol/Back/Walk", "Patrol/Back/Linger" };
                foreach (var npc in new[] { Warden, Early, Humming, Jumpy, Scout })
                {
                    var a = first.Data.FindNpc(npc).Program;
                    var b = second.Data.FindNpc(npc).Program;
                    foreach (var path in kept) Assert.AreEqual(a.State(a.FindState(path)).Key, b.State(b.FindState(path)).Key, npc + " " + path);
                }
                var courierA = first.Data.FindNpc(Courier).Program;
                var courierB = second.Data.FindNpc(Courier).Program;
                foreach (var path in new[] { "Run", "Breath", "Run/Out/Walk", "Run/Back/Linger" }) Assert.AreEqual(courierA.State(courierA.FindState(path)).Key, courierB.State(courierB.FindState(path)).Key, path);
                var wardenA = first.Data.FindNpc(Warden).Program;
                var wardenB = second.Data.FindNpc(Warden).Program;
                Assert.GreaterOrEqual(wardenA.FindVariable("rounds"), 0);
                Assert.GreaterOrEqual(wardenB.FindVariable("rounds"), 0);
                Assert.AreEqual(wardenA.Variable(wardenA.FindVariable("rounds")).Key, wardenB.Variable(wardenB.FindVariable("rounds")).Key);
                // and the states that are new have keys that are new
                var keys = new HashSet<long>(Enumerable.Range(0, wardenA.StateCount).Select(i => wardenA.State(i).Key));
                Assert.IsFalse(keys.Contains(wardenB.State(wardenB.FindState("Stretch")).Key));
                Assert.IsFalse(keys.Contains(wardenB.State(wardenB.FindState("Patrol/Out/Look around")).Key));
            }
        }
    }
}
