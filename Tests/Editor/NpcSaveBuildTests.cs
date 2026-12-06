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
    /// A save of the NPCs made on one build of a Loreman project and loaded into the next one: the two files of the stage 7 sample (<c>npc-stage7.lorebuild</c> and <c>npc-stage7-edited.lorebuild</c>,
    /// “NPC Layers”). The designer edited the sub-brains and the base brain between them: a state in every leg, a longer default rest, <c>Gossip</c> deleted for <c>Stretch</c>, a longer alarm and sleep,
    /// and an NPC that overrode what the base deleted. The keys of the states that both files have are the same (<c>NpcLayersTests</c> shows it), so a save finds its way.
    /// </summary>
    public class NpcSaveBuildTests
    {
        private static Guid Id(int n) => new Guid("0197a000-0000-7000-8000-" + n.ToString("x12"));

        private static readonly Guid Warden = Id(0x7501), Early = Id(0x7502), Humming = Id(0x7503), Jumpy = Id(0x7504), Scout = Id(0x7505), Courier = Id(0x7506);
        private static readonly Guid[] Everybody = { Warden, Early, Humming, Jumpy, Scout, Courier };

        private const string First = "npc-stage7.lorebuild", Second = "npc-stage7-edited.lorebuild";

        private static string FixturePath(string file) => Path.Combine(PackageInfo.FindForAssembly(typeof(NpcSaveBuildTests).Assembly).resolvedPath, "Tests", "Fixtures", file);

        /// <summary>A town of one build: the game answers the hour, sleeps and hums, and every NPC has legs. The NPCs are spawned in a fixed order, so their ids (“npc-1” ...) are the same in every town.</summary>
        private sealed class Town : INpcLog, IDisposable
        {
            public readonly List<string> Problems = new List<string>();
            public readonly Dictionary<Guid, List<float>> Slept = new Dictionary<Guid, List<float>>();
            public readonly Dictionary<Guid, NpcInstance> Npcs = new Dictionary<Guid, NpcInstance>();
            public readonly Dictionary<Guid, string> Ids = new Dictionary<Guid, string>();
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
                    .Register(Data.FindAction("Hum"), () => new Humming())
                    .Register(Data.FindQuery("Hour"), (ctx, args) => NpcValue.Int(Hour));
                World = new NpcWorld(registry, this);
            }

            public NpcInstance Spawn(Guid npc)
            {
                var spawn = Data.FindNpc(npc).NewSpawn();
                spawn.Movement = new Legs();
                spawn.Seed = 1;
                var instance = World.Spawn(Data.FindNpc(npc).Program, spawn);
                Ids[npc] = instance.Id;
                return Npcs[npc] = instance;
            }

            public void SpawnAll(params Guid[] who)
            {
                foreach (var npc in who.Length == 0 ? Everybody : who) Spawn(npc);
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

            public bool Active(Guid npc, string state) => Npcs[npc].IsActive(state);

            public string Where(Guid npc) => Npcs[npc].DescribeActive();

            public void Dispose() => _file.Dispose();

            void INpcLog.Warning(string message) => Problems.Add(message);

            void INpcLog.Error(string message, Exception exception) => Problems.Add(message + " " + exception);

            private sealed class Legs : IMovement
            {
                private long _asked;

                public MoveHandle MoveTo(in MoveTarget target, in MoveOptions options) => new MoveHandle(++_asked);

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
                    list.Add(Args.Float(0) + (ctx.IsRestore ? 1000 : 0)); // a restore is told apart
                    return NpcStatus.Running;
                }

                public override NpcStatus OnTick(NpcContext ctx, float dt) => NpcStatus.Running;
            }

            private sealed class Humming : NpcAction
            {
                private int _ticks;

                public override NpcStatus OnEnter(NpcContext ctx)
                {
                    _ticks = 0;
                    return NpcStatus.Running;
                }

                public override NpcStatus OnTick(NpcContext ctx, float dt) => ++_ticks >= 1 ? NpcStatus.Success : NpcStatus.Running;
            }
        }

        private static NpcWorldSave Saved(Town town) => NpcSaveJson.FromJson(town.World.Save().ToJson());

        private static string Describe(Town town) => string.Join("; ", Everybody.Where(town.Npcs.ContainsKey).Select(n => town.Where(n)));

        // ── the whole town, saved in the middle of its round and loaded into the next build ──

        [Test]
        public void A_town_saved_on_the_first_build_is_loaded_into_the_second_and_every_NPC_goes_on_in_a_state_of_its_own_path()
        {
            foreach (var seconds in new[] { 0, 1, 2, 3, 4, 5, 6, 8, 11, 14 })
            {
                using (var old = new Town(First))
                using (var now = new Town(Second))
                {
                    old.SpawnAll();
                    old.Tick(0);
                    old.Run(seconds);
                    var save = Saved(old);

                    now.SpawnAll();
                    var report = now.World.Load(save);
                    now.Problems.Clear(); // what the load says is in the report
                    var what = "after " + seconds + " seconds: " + Describe(old) + " -> " + Describe(now);

                    Assert.IsTrue(report.IsValid, what);
                    Assert.AreEqual(6, report.Restored, what);
                    Assert.AreEqual(0, report.PendingCount, what);
                    Assert.AreEqual(0, report.Count(NpcRestoreReason.RestoreFailed), what + report.Summary());
                    Assert.AreEqual(0, report.Count(NpcRestoreReason.InvalidValue), what + report.Summary());
                    Assert.AreEqual(0, report.Count(NpcRestoreReason.ActionDataDamaged), what);

                    // each NPC is in a state of its program that has the same key as the one it was in, or in the nearest one of its path that is still there
                    foreach (var npc in Everybody)
                    {
                        var program = now.Data.FindNpc(npc).Program;
                        foreach (var path in now.Npcs[npc].DescribeActive().Split(new[] { " | " }, StringSplitOptions.RemoveEmptyEntries))
                            Assert.GreaterOrEqual(program.FindState(path), 0, npc + ": " + path + " is in its program. " + what);
                    }

                    // and they go on: a minute of the new build, with nothing said
                    now.Run(60);
                    Assert.IsEmpty(now.Problems, what);
                    Assert.AreEqual(0, now.World.PendingCount);
                }
            }
        }

        [Test]
        public void A_leaf_that_both_builds_have_is_restored_in_it_and_the_wait_goes_on_where_it_was()
        {
            using (var old = new Town(First))
            using (var now = new Town(Second))
            {
                old.SpawnAll(Warden);
                old.Tick(0);
                old.Run(2); // the warden rests three seconds at its post: two have gone
                Assert.IsTrue(old.Active(Warden, "Patrol/Out/Linger"), old.Where(Warden));

                now.SpawnAll(Warden);
                var report = now.World.Load(Saved(old));
                now.Problems.Clear();
                Assert.IsTrue(now.Active(Warden, "Patrol/Out/Linger"), now.Where(Warden));
                Assert.AreEqual(0, report.Count(NpcRestoreReason.StateRemoved), report.Summary());

                // the second build looks around after the rest, in every leg: it comes a second after the load, as it does for a warden that was never stopped
                now.Tick();
                Assert.IsTrue(now.Active(Warden, "Patrol/Out/Look around"), now.Where(Warden));

                using (var control = new Town(Second))
                {
                    control.SpawnAll(Warden);
                    control.Tick(0);
                    control.Run(3);
                    Assert.IsTrue(control.Active(Warden, "Patrol/Out/Look around"), "the control, on the second build all along: " + control.Where(Warden));
                }
            }
        }

        [Test]
        public void The_state_the_base_deleted_is_left_by_the_NPCs_that_were_in_it_and_the_one_that_had_made_it_its_own_starts_its_round_again()
        {
            using (var old = new Town(First))
            using (var now = new Town(Second))
            {
                old.SpawnAll();
                old.Tick(0);
                old.Run(7);
                Assert.IsTrue(old.Active(Warden, "Gossip"), old.Where(Warden));
                Assert.IsTrue(old.Active(Jumpy, "Gossip"), "the jumpy warden made Gossip its own: " + old.Where(Jumpy));

                now.SpawnAll();
                var report = now.World.Load(Saved(old));
                now.Problems.Clear();
                Assert.AreEqual(-1, now.Data.FindNpc(Warden).Program.FindState("Gossip"), "the second build has no Gossip");
                foreach (var npc in new[] { Warden, Jumpy })
                {
                    Assert.AreEqual(string.Empty, now.Where(npc), npc + ": nothing of its path is in the second build: its brain starts from its start");
                    Assert.IsTrue(report.Entries.Any(e => e.InstanceId == now.Ids[npc] && e.Reason == NpcRestoreReason.NoActiveState), npc.ToString());
                }
                now.Tick();
                foreach (var npc in new[] { Warden, Jumpy }) Assert.IsTrue(now.Active(npc, "Patrol"), "back on the rounds: " + now.Where(npc));
                Assert.IsEmpty(now.Problems);
            }
        }

        [Test]
        public void An_NPC_that_disables_a_state_of_the_base_does_not_get_the_NPC_that_was_in_it_there_the_nearest_state_of_its_path_is_not_in_the_brain_either()
        {
            // the humming warden has no Gossip: a record of the warden's gossip, given to it, finds no state to put it in
            using (var old = new Town(First))
            using (var now = new Town(First))
            {
                old.SpawnAll(Warden);
                old.Tick(0);
                old.Run(7);
                Assert.IsTrue(old.Active(Warden, "Gossip"), old.Where(Warden));
                var save = Saved(old);
                var record = save.instances.Single();
                record.id = "npc-1";
                record.npc = Humming.ToString("D");

                now.SpawnAll(Humming);
                Assert.AreEqual(-1, now.Data.FindNpc(Humming).Program.FindState("Gossip"), "it disables the state");
                var report = now.World.Load(save);
                now.Problems.Clear();
                Assert.AreEqual(1, report.Restored);
                Assert.AreEqual(1, report.Count(NpcRestoreReason.NoActiveState), report.Summary());
                now.Tick();
                Assert.IsTrue(now.Active(Humming, "Patrol"), now.Where(Humming));
                Assert.IsEmpty(now.Problems);
            }
        }

        // ── the states that were overridden keep their keys ──

        [Test]
        public void The_early_warden_that_slept_in_its_own_copy_of_Sleep_sleeps_on_and_the_action_is_told_it_is_a_restore_with_the_new_hours()
        {
            using (var old = new Town(First))
            using (var now = new Town(Second))
            {
                old.SpawnAll(Early, Warden);
                old.Hour = 21;
                old.Tick(0);
                old.Tick();
                Assert.IsTrue(old.Active(Early, "Sleep"), old.Where(Early));
                Assert.IsFalse(old.Active(Warden, "Sleep"));
                CollectionAssert.AreEqual(new[] { 9f }, old.Slept[Early]);
                var save = Saved(old);

                now.Hour = 21;
                now.SpawnAll(Early, Warden);
                var report = now.World.Load(save);
                now.Problems.Clear();
                Assert.IsTrue(now.Active(Early, "Sleep"), "the key of its copy is the key of the base's: " + now.Where(Early));
                CollectionAssert.AreEqual(new[] { 1009f }, now.Slept[Early], "OnEnter of the action was told it is a restore, with the hours of the state it has now");
                Assert.AreEqual(0, report.Count(NpcRestoreReason.ActionChanged));
                Assert.AreEqual(0, report.Count(NpcRestoreReason.ActionSignatureChanged));
                now.Tick();
                Assert.IsTrue(now.Active(Early, "Sleep"), "still asleep at nine in the evening: " + now.Where(Early));
                Assert.IsFalse(now.Active(Warden, "Sleep"));
                Assert.IsEmpty(now.Problems);
            }
        }

        [Test]
        public void The_base_that_sleeps_from_ten_is_still_asleep_after_the_load_and_wakes_by_its_own_arrow()
        {
            using (var old = new Town(First))
            using (var now = new Town(Second))
            {
                old.SpawnAll(Warden);
                old.Hour = 23;
                old.Tick(0);
                old.Tick();
                Assert.IsTrue(old.Active(Warden, "Sleep"), old.Where(Warden));

                now.Hour = 23;
                now.SpawnAll(Warden);
                now.World.Load(Saved(old));
                Assert.IsTrue(now.Active(Warden, "Sleep"), now.Where(Warden));
                now.Hour = 9;
                now.Tick();
                Assert.IsFalse(now.Active(Warden, "Sleep"), "awake in the morning: " + now.Where(Warden));
                Assert.IsEmpty(now.Problems);
            }
        }

        // ── memory ──

        [Test]
        public void The_memory_the_sub_brains_wrote_comes_back_and_the_variable_the_heir_added_with_it()
        {
            using (var old = new Town(First))
            using (var now = new Town(Second))
            {
                old.SpawnAll();
                old.Tick(0);
                old.Run(8);
                var rounds = Everybody.ToDictionary(n => n, n => old.Npcs[n].Program.FindVariable("rounds") >= 0 ? old.Npcs[n].Get("rounds").AsInt : -1);
                var trips = old.Npcs[Courier].Get("trips").AsInt;
                var hums = old.Npcs[Humming].Get("hums").AsInt;
                Assert.Greater(rounds[Warden], 0, "the laps were counted");

                now.SpawnAll();
                var report = now.World.Load(Saved(old));
                foreach (var npc in Everybody.Where(n => rounds[n] >= 0)) Assert.AreEqual(rounds[npc], now.Npcs[npc].Get("rounds").AsInt, npc.ToString());
                Assert.AreEqual(trips, now.Npcs[Courier].Get("trips").AsInt);
                Assert.AreEqual(hums, now.Npcs[Humming].Get("hums").AsInt, "memory an heir added to the brain");
                Assert.AreEqual(0, report.Count(NpcRestoreReason.VariableRemoved), report.Summary());
            }
        }

        // ── the file that is nothing like the build ──

        [Test]
        public void A_save_of_the_town_loaded_into_a_world_that_has_none_of_it_is_kept_and_a_world_with_the_NPCs_later_takes_it()
        {
            using (var old = new Town(First))
            {
                old.SpawnAll();
                old.Tick(0);
                old.Run(4);
                var save = Saved(old);

                using (var later = new Town(Second))
                {
                    var report = later.World.Load(save, null, id => later.Data.FindNpc(id) != null);
                    Assert.AreEqual(6, report.PendingCount);
                    Assert.AreEqual(6, report.Count(NpcRestoreReason.Orphaned));
                    Assert.AreEqual(6, later.World.Save().instances.Count, "kept, and written again");
                    later.SpawnAll();
                    later.Problems.Clear(); // what the records said is in their reports
                    Assert.AreEqual(0, later.World.PendingCount);
                    Assert.IsTrue(Everybody.All(n => later.Npcs[n].LastRestore != null && later.Npcs[n].LastRestore.Restored == 1));
                    later.Run(30);
                    Assert.IsEmpty(later.Problems);
                }
            }
        }

        [Test]
        public void An_NPC_that_is_not_in_the_second_build_any_more_is_told_as_removed_and_its_record_is_not_lost()
        {
            using (var old = new Town(First))
            using (var now = new Town(Second))
            {
                old.SpawnAll();
                old.Tick(0);
                old.Run(3);
                var save = Saved(old);
                var gone = Guid.NewGuid();
                save.instances[5].npc = gone.ToString("D"); // the courier is somebody who is not in the build
                save.instances[5].id = "the-one-who-left";

                now.SpawnAll(Warden, Early, Humming, Jumpy, Scout);
                var report = now.World.Load(save, null, id => now.Data.FindNpc(id) != null);
                Assert.AreEqual(5, report.Restored);
                Assert.AreEqual(NpcRestoreReason.NpcRemoved, report.Entries.Single(e => e.InstanceId == "the-one-who-left").Reason);
                var again = now.World.Save();
                Assert.IsTrue(again.instances.Any(i => i.id == "the-one-who-left" && i.npc == gone.ToString("D")), "written again by the next save");
                Assert.AreEqual(6, again.instances.Count);
            }
        }
    }
}
