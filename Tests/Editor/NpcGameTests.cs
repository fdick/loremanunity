using System;
using System.Collections.Generic;
using System.Linq;
using Game;
using Loreman.Dialogues.Editor;
using Loreman.Npc;
using Loreman.Quests;
using NUnit.Framework;

namespace Loreman.Dialogues.Tests
{
    /// <summary>
    /// The code the generator made from <c>Tests/Fixtures/npc.lorebuild</c> (<c>Tests/Editor/NpcGame/Generated</c>, compiled with these tests, so it is the real thing: it compiles against the
    /// public API of the core), with the classes of the game filled in the way a game does it (<c>NpcGame/Actions</c>, <c>NpcGame/Queries</c>). The guard of the build runs on them.
    /// </summary>
    public class NpcGameTests
    {
        private static readonly Guid Guard = new Guid("0197a000-0000-7000-8000-000000000401");
        private static readonly Guid GateGuard = new Guid("0197a000-0000-7000-8000-000000000402");
        private static readonly Guid NightGuard = new Guid("0197a000-0000-7000-8000-000000000403");
        private static readonly Guid Beggar = new Guid("0197a000-0000-7000-8000-000000000404");

        private sealed class Legs : IMovement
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

        private sealed class Log : INpcLog
        {
            public readonly List<string> Warnings = new List<string>();
            public readonly List<string> Errors = new List<string>();

            public void Warning(string message) => Warnings.Add(message);

            public void Error(string message, Exception exception) => Errors.Add(message);
        }

        private sealed class Rig : IDisposable
        {
            public readonly Log Log = new Log();
            public readonly NpcBuildData Data;
            public readonly NpcWorld World;
            public readonly NpcBindReport Report;
            public readonly Legs Legs = new Legs();
            private readonly LoreBuildFile _file;
            private double _now;

            public Rig()
            {
                GameProbe.Reset();
                _file = LoreBuildFile.Open(NpcCodegenFixture.BuildPath);
                Data = NpcBuildReader.Read(_file.Read(_file.Manifest.npc.catalog));
                var registry = new NpcRegistry();
                Report = NpcActionRegistry.Register(registry, Data, Log); // (the build of its own project: what the database gives by DataOf)
                World = new NpcWorld(registry, Log);
                World.UseQuests(new QuestJournal(QuestsReader.Read(_file.Read(_file.Manifest.quests.catalog)).Chains));
            }

            public NpcInstance Spawn(Guid npc)
            {
                var spawn = Data.FindNpc(npc).NewSpawn();
                spawn.Movement = Legs;
                spawn.Seed = 1;
                return World.Spawn(Data.FindNpc(npc).Program, spawn);
            }

            public void Tick(double seconds = 1)
            {
                _now += seconds;
                World.Update(_now);
            }

            public void Dispose() => _file.Dispose();
        }

        [Test]
        public void The_table_of_the_generated_code_has_a_class_that_fits_every_declaration_of_the_build()
        {
            using (var rig = new Rig())
            {
                Assert.IsTrue(rig.Report.IsComplete);
                Assert.AreEqual(5, rig.Report.Count(NpcBindStatus.Ready));
                Assert.AreEqual(0, rig.Report.Count(NpcBindStatus.Missing) + rig.Report.Count(NpcBindStatus.SignatureChanged) + rig.Report.Count(NpcBindStatus.Rebound) + rig.Report.Count(NpcBindStatus.Unused));
                Assert.IsEmpty(rig.Log.Errors);
                Assert.IsEmpty(rig.Log.Warnings);
                CollectionAssert.AreEquivalent(new[] { "SayAction", "SleepAction", "TalkAction", "IsNightQuery", "ReputationQuery" }, rig.Report.Rows.Select(r => r.ClassName));
            }
        }

        [Test]
        public void The_table_of_the_window_finds_the_generated_registry_and_lists_each_class_once()
        {
            Assert.IsTrue(NpcBindingTable.TryFindTables(out var actions, out var queries), "the registry is marked, so the editor finds it without a search");
            Assert.AreEqual(3, actions.Count);
            Assert.AreEqual(2, queries.Count);
            var report = NpcBindingTable.Check(NpcCodegenFixture.Data(), NpcCodegenFixture.Project);
            Assert.IsTrue(report.IsComplete);
            Assert.AreEqual(5, report.Count(NpcBindStatus.Ready));
            Assert.AreEqual(0, report.Count(NpcBindStatus.Unused));
            Assert.AreEqual("ready", NpcBindingTable.StatusText(NpcBindStatus.Ready));
            Assert.AreEqual("no class", NpcBindingTable.StatusText(NpcBindStatus.Missing));

            // a table says which project it is for: the table of another project is not listed under this one
            Assert.AreEqual(NpcCodegenFixture.Project, NpcActionRegistry.ProjectId);
            Assert.IsFalse(NpcBindingTable.TryFindTables(out var others, out var otherQueries, Guid.NewGuid()));
            Assert.IsEmpty(others);
            Assert.IsEmpty(otherQueries);
            var foreign = NpcBindingTable.Check(NpcCodegenFixture.Data(), Guid.NewGuid());
            Assert.AreEqual(5, foreign.Count(NpcBindStatus.Missing), "no class of this project's table is another project's");
            Assert.AreEqual(0, foreign.Count(NpcBindStatus.Unused));
        }

        [Test]
        public void A_class_made_by_the_generator_reads_its_parameters_as_typed_properties_and_finishes_with_a_named_outcome()
        {
            using (var rig = new Rig())
            {
                GameProbe.Night = true;
                var guard = rig.Spawn(Guard);
                rig.Tick(0);
                rig.Tick();
                Assert.IsTrue(guard.IsActive("Sleep"), guard.DescribeActive());
                CollectionAssert.AreEqual(new[] { 6f }, GameProbe.Slept, "Hours is the parameter of the state, read from the arguments");

                GameProbe.Slept.Clear();
                var night = rig.Spawn(NightGuard);
                for (var i = 0; i < 40 && !night.IsActive("Sleep"); i++) rig.Tick();
                CollectionAssert.AreEqual(new[] { 10f }, GameProbe.Slept);
                for (var i = 0; i < 12 && night.IsActive("Sleep"); i++) rig.Tick();
                Assert.IsFalse(night.IsActive("Sleep"), "after the hours it woke (Succeed with the outcome Woke)");
                Assert.IsEmpty(rig.Log.Errors);
            }
        }

        [Test]
        public void A_query_class_answers_for_a_condition_of_the_brain()
        {
            using (var rig = new Rig())
            {
                var guard = rig.Spawn(Guard);
                rig.Tick(0);
                rig.Tick();
                Assert.IsFalse(guard.IsActive("Sleep"));
                GameProbe.Night = true;
                rig.Tick();
                Assert.IsTrue(guard.IsActive("Sleep"), guard.DescribeActive());
            }
        }

        [Test]
        public void A_typed_event_goes_to_the_queue_with_its_fields_and_nothing_is_boxed_for_it()
        {
            using (var rig = new Rig())
            {
                var npc = rig.Spawn(Guard);
                rig.Tick(0);
                Assert.IsFalse(npc.Get("alert").AsBool);
                Assert.IsTrue(rig.World.Send(npc, new AlarmEvent(true)));
                rig.Tick();
                Assert.IsTrue(npc.Get("alert").AsBool);
                Assert.IsTrue(npc.Get("lastLoud").AsBool, "the field of the event is the argument of the struct");
                Assert.IsTrue(rig.World.Send(npc, new AlarmEvent()));
                rig.Tick();
                Assert.IsFalse(npc.Get("lastLoud").AsBool, "the default of the field in Loreman is the default of the argument");

                Assert.IsTrue(rig.World.Send(npc, new PlayerTalksEvent()));
                rig.Tick();
                Assert.IsTrue(npc.IsActive("Chat"));
                Assert.AreEqual(1, GameProbe.Talked.Count, "the Talk class was entered, and read its dialogue parameter as a Guid property of the generated base class");
                Assert.AreNotEqual(Guid.Empty, GameProbe.Talked[0]);
            }
        }

        [Test]
        public void A_typed_event_that_no_brain_listens_to_is_refused_and_so_is_one_to_a_removed_instance()
        {
            using (var rig = new Rig())
            {
                var beggar = rig.Spawn(Beggar);
                Assert.IsFalse(rig.World.Send(beggar, new AlarmEvent(true)), "the brain of the beggar has no transition on it");
                var guard = rig.Spawn(Guard);
                rig.World.Remove(guard);
                Assert.IsFalse(rig.World.Send(guard, new AlarmEvent(true)));
                rig.Spawn(Guard);
                Assert.AreEqual(1, rig.World.Broadcast(new AlarmEvent(true)), "Broadcast: only the guard that is there listens");
            }
        }

        [Test]
        public void Typed_keys_read_and_write_the_memory_of_an_instance_and_of_the_world()
        {
            using (var rig = new Rig())
            {
                var guard = rig.Spawn(Guard);
                var heir = rig.Spawn(GateGuard);
                Assert.IsFalse(guard.Get(NpcMemory.Vars.Alert));
                Assert.IsTrue(heir.Get(NpcMemory.Vars.Alert), "the heir gives it another value");
                guard.Set(NpcMemory.Vars.Alert, true);
                Assert.IsTrue(guard.Get(NpcMemory.Vars.Alert));
                Assert.AreEqual(NpcMemory.Markers.Gate, guard.Get(NpcMemory.Params.Gate));
                Assert.AreEqual(NpcMemory.Markers.Bed, heir.Get(NpcMemory.Params.Gate), "a marker is a typed key and a value of the memory");
                Assert.AreNotEqual(NpcMemory.Markers.Forge, heir.Get(NpcMemory.Params.Gate));

                Assert.IsTrue(guard.TryGet(NpcMemory.Vars.Alert, out var alert));
                Assert.IsTrue(alert);
                var beggar = rig.Spawn(Beggar);
                Assert.IsFalse(beggar.TryGet(NpcMemory.Vars.Alert, out _), "the brain of the beggar has no such variable");
                Assert.Throws<ArgumentException>(() => beggar.Get(NpcMemory.Vars.Alert));
                Assert.Throws<ArgumentException>(() => beggar.Set(NpcMemory.Vars.Alert, true));

                // the variable of the world that the generated code names: no brain of the build uses it, so no instance has it, and the world has no place for it yet
                Assert.AreEqual(0, rig.World.Get(NpcMemory.Shared.Weather));
                Assert.IsFalse(guard.TryGet(NpcMemory.Shared.Weather, out _));
                Assert.Throws<ArgumentException>(() => rig.World.Set(NpcMemory.Shared.Weather, 2));
            }
        }

        [Test]
        public void A_variable_of_the_world_is_read_and_written_by_its_typed_key_through_the_world_and_through_an_instance()
        {
            var b = new BrainBuilder("probe");
            b.Shared("weather", NpcValue.Enum(1));
            b.State("Idle");
            var key = new NpcVarKey<int>(NpcKeys.KeyId("npc:shared:weather"), "weather", NpcValueType.Enum);
            var world = new NpcWorld(new NpcRegistry(), new Log());
            Assert.AreEqual(0, world.Get(key), "nothing in the world has it yet");
            var npc = world.Spawn(b.Build());
            Assert.AreEqual(1, world.Get(key));
            world.Set(key, 3);
            Assert.AreEqual(3, npc.Get(key));
            npc.Set(key, 2);
            Assert.AreEqual(2, world.Get(key));
        }

        [Test]
        public void A_line_a_brain_gives_an_action_is_a_text_key_the_class_can_pass_on()
        {
            using (var rig = new Rig())
            {
                rig.Spawn(Beggar);
                rig.Tick(0);
                rig.Tick(5);
                Assert.IsNotEmpty(GameProbe.Said);
                Assert.IsTrue(GameProbe.Said.All(id => id != 0));
            }
        }
    }
}
