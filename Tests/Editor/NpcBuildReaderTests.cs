using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Loreman.Dialogues.Editor;
using Loreman.Npc;
using Loreman.Quests;
using NUnit.Framework;
using UnityEditor.PackageManager;

namespace Loreman.Dialogues.Tests
{
    /// <summary>
    /// The NPCs of a build Loreman itself wrote (<c>Tests/Fixtures/npc.lorebuild</c>, the build of its “NPC Basics” project): read into the core's own programs and run for a few ticks.
    /// A guard patrols between two markers by a sub-brain, sleeps at night, answers an alarm and a player who wants to talk; the night guard, an heir, sleeps longer and yawns; the gate guard
    /// is the guard with another gate; the beggar says one line; two NPCs are drafts and are not in the file.
    /// </summary>
    public class NpcBuildReaderTests
    {
        private static readonly Guid Guard = Id(0x401), GateGuard = Id(0x402), NightGuard = Id(0x403), Beggar = Id(0x404);
        private static readonly Guid Gate = Id(0x101), Forge = Id(0x102), Bed = Id(0x103);

        private static Guid Id(int n) => new Guid("0197a000-0000-7000-8000-" + n.ToString("x12"));

        private static string FixturePath
        {
            get
            {
                var info = PackageInfo.FindForAssembly(typeof(NpcBuildReaderTests).Assembly);
                return Path.Combine(info.resolvedPath, "Tests", "Fixtures", "npc.lorebuild");
            }
        }

        private static LoreBuildFile Open() => LoreBuildFile.Open(FixturePath);

        private static NpcBuildData Read(LoreBuildFile file) => NpcBuildReader.Read(file.Read(file.Manifest.npc.catalog));

        private static Dictionary<long, StringTableEntry> Texts(LoreBuildFile file, string language) =>
            StringTableReader.Read(file.Read(LoreBuildFile.NpcTextsPath(language))).ToDictionary(e => e.Id);

        // ── reading ──

        [Test]
        public void The_manifest_of_the_build_says_where_the_NPCs_are()
        {
            using (var file = Open())
            {
                var npc = file.Manifest.npc;
                Assert.IsTrue(npc.IsPresent);
                Assert.AreEqual(LoreBuildFile.NpcPath, npc.catalog);
                Assert.AreEqual(3, npc.programs);
                Assert.AreEqual(4, npc.npcs);
                Assert.AreEqual(11, npc.declarations);
                Assert.AreEqual(10, npc.texts);
                Assert.IsTrue(file.Has(LoreBuildFile.NpcTextsPath("en")));
                Assert.IsTrue(file.Has(LoreBuildFile.NpcTextsPath("ru")));
            }
        }

        [Test]
        public void A_build_without_NPCs_has_none_in_its_manifest()
        {
            using (var file = LoreBuildFile.Open(SampleBuild.Path))
            {
                Assert.IsFalse(file.Manifest.npc.IsPresent);
                Assert.IsFalse(file.Has(LoreBuildFile.NpcPath));
            }
        }

        [Test]
        public void The_declarations_are_what_the_game_has_to_implement()
        {
            using (var file = Open())
            {
                var data = Read(file);
                CollectionAssert.AreEquivalent(new[] { "Sleep", "Say", "Talk" }, data.Actions.Select(a => a.Name));
                var sleep = data.FindAction("Sleep");
                Assert.AreEqual(Id(0x111), sleep.Id);
                Assert.AreNotEqual(0L, sleep.Signature, "the shape of the action, so a class made for another shape is told from this one");
                Assert.AreEqual(1, sleep.Params.Count);
                Assert.AreEqual("hours", sleep.Params[0].Name);
                Assert.AreEqual(NpcValueType.Duration, sleep.Params[0].Type);
                Assert.IsFalse(sleep.Params[0].IsRequired);
                Assert.AreEqual(8f, sleep.Params[0].Default.AsFloat);
                CollectionAssert.AreEqual(new[] { "Woke" }, sleep.Outcomes);
                Assert.IsTrue(data.FindAction("Say").Params[0].IsRequired);
                Assert.AreEqual(NpcValueType.Line, data.FindAction("Say").Params[0].Type);
                Assert.AreSame(data.FindAction(Id(0x111)), sleep);

                var alarm = data.FindEvent("Alarm");
                Assert.AreEqual(2f, alarm.KeepFor);
                Assert.AreEqual("loud", alarm.Fields[0].Name);
                Assert.AreEqual(NpcValueType.Bool, alarm.Fields[0].Type);
                Assert.AreEqual(0, data.FindEvent("PlayerTalks").Fields.Count);

                Assert.AreEqual(NpcValueType.Bool, data.FindQuery("IsNight").Result);
                var reputation = data.FindQuery("Reputation");
                Assert.AreEqual(NpcValueType.Int, reputation.Result);
                Assert.AreEqual(NpcValueType.Npc, reputation.Params[0].Type);

                CollectionAssert.AreEquivalent(new[] { "Gate", "Forge", "Bed" }, data.Markers.Select(m => m.Name));
                Assert.AreEqual(Gate, data.FindMarker("Gate").Id);
                var weather = data.Shared.Single();
                Assert.AreEqual("Weather", weather.Name);
                Assert.AreEqual(NpcValueType.Enum, weather.Type);
                Assert.AreEqual(NpcKeys.KeyId("npc:shared:" + weather.Id.ToString("D")), weather.Key);
            }
        }

        [Test]
        public void The_NPCs_run_the_programs_of_their_brains_and_those_that_come_out_the_same_share_one()
        {
            using (var file = Open())
            {
                var data = Read(file);
                Assert.AreEqual(3, data.Programs.Count);
                CollectionAssert.AreEqual(new[] { Guard, GateGuard, NightGuard, Beggar }, data.Npcs.Select(n => n.Id));
                Assert.IsNull(data.FindNpc(Id(0x405)), "an NPC without a brain is a draft: it is not in the build");
                Assert.IsNull(data.FindNpc(Id(0x406)), "an NPC whose brain is broken is not in the build");
                Assert.IsNull(data.FindNpc(Id(0x407)));

                var guard = data.FindNpc(Guard);
                Assert.AreSame(guard.Program, data.FindNpc(GateGuard).Program, "the gate guard has the same brain, with another value for a parameter");
                Assert.AreNotSame(guard.Program, data.FindNpc(NightGuard).Program, "the night guard changed the graph");
                Assert.AreEqual("Guard", guard.Program.Name);
                Assert.AreEqual("Guard (Night Guard)", data.FindNpc(NightGuard).Program.Name);
                Assert.AreEqual("Beggar", data.FindNpc(Beggar).Program.Name);

                Assert.AreEqual(NpcTickClass.Near, guard.TickClass);
                Assert.AreEqual(NpcTickClass.Near, data.FindNpc(NightGuard).TickClass, "taken from the base");
                Assert.IsNull(data.FindNpc(Beggar).TickClass);
                Assert.IsFalse(guard.IsTemplate);
                Assert.AreEqual(Id(0x501), guard.SpeakerId);
                Assert.AreEqual(Guid.Empty, data.FindNpc(Beggar).SpeakerId);
                Assert.IsTrue(data.FindNpc(Beggar).Description.IsNone);
            }
        }

        [Test]
        public void A_program_is_the_flat_brain_with_its_sub_brain_put_in_and_the_keys_of_its_states_are_made_of_ids()
        {
            using (var file = Open())
            {
                var program = Read(file).FindNpc(Guard).Program;
                Assert.AreEqual(12, program.StateCount);
                Assert.AreEqual(14, program.TransitionCount);

                var patrol = program.FindState("Patrol");
                Assert.AreEqual(NpcStateKind.SubBrain, program.State(patrol).Kind);
                Assert.AreEqual(5, program.State(patrol).ChildCount);
                CollectionAssert.AreEqual(new[] { "Tired" }, program.State(patrol).Exits);
                Assert.AreEqual(program.FindState("Patrol/Go out"), program.State(patrol).StartChild);
                Assert.AreEqual(NpcStateKind.Exit, program.State(program.FindState("Patrol/Tired")).Kind);
                Assert.AreEqual(0, program.State(program.FindState("Patrol/Tired")).ExitIndex);

                // the key of a state in a save: its id, and the ids of the sub-brain states around it
                Assert.AreEqual(NpcKeys.KeyId("npc:state:/" + Id(0x321).ToString("D")), program.State(patrol).Key);
                Assert.AreEqual(NpcKeys.KeyId("npc:state:/" + Id(0x321).ToString("D") + "/" + Id(0x221).ToString("D")), program.State(program.FindState("Patrol/Go out")).Key);

                // the parameters of the brain are variables; the memory of the sub-brain is its own
                var gate = program.FindVariable("gate");
                Assert.AreEqual(NpcScope.Param, program.Variable(gate).Scope);
                Assert.AreEqual(NpcKeys.KeyId("npc:var:/" + Id(0x311).ToString("D")), program.Variable(gate).Key);
                Assert.AreEqual(gate, program.FindVariable(program.Variable(gate).Key));
                var laps = program.FindVariable("Patrol/laps");
                Assert.IsTrue(program.Variable(laps).Keep);
                Assert.AreEqual(patrol, program.Variable(laps).Owner);
                Assert.AreEqual(NpcScope.Npc, program.Variable(program.FindVariable("alert")).Scope);

                // the actions are the declared ones and the built-in ones
                CollectionAssert.AreEquivalent(new[] { "Sleep", "Say", "SetMemory", "Talk", "Wait", "MoveTo" }, program.ActionTypes.Select(a => a.Name));
                CollectionAssert.AreEquivalent(new[] { "IsNight" }, program.QueryTypes.Select(q => q.Name));
                CollectionAssert.AreEquivalent(new[] { "PlayerTalks", "Alarm" }, program.EventTypes.Select(e => e.Name));
            }
        }

        [Test]
        public void The_texts_of_the_NPCs_are_in_the_table_of_each_language_by_the_keys_of_the_NPCs()
        {
            using (var file = Open())
            {
                var data = Read(file);
                var english = Texts(file, "en");
                var russian = Texts(file, "ru");
                var guard = data.FindNpc(Guard);
                Assert.AreEqual("Guard", english[guard.Name.Id].Text);
                Assert.AreEqual("npc:" + Guard.ToString("D") + ":name", english[guard.Name.Id].Key);
                Assert.AreEqual("Keeps the city gate.", english[guard.Description.Id].Text);
                Assert.AreEqual("Guard", english[guard.SpeakerName.Id].Text, "the name of the speaker is in this table too: it is not one of the speakers of the dialogues");
                Assert.AreEqual("Стражник", russian[guard.Name.Id].Text);
                Assert.AreEqual("Ночной стражник", russian[data.FindNpc(NightGuard).Name.Id].Text);
                // a line that an NPC gives to a parameter is a value with the key of its text: the heirs have it from the base
                var shout = NpcKeys.KeyId("npc:var:/" + Id(0x312).ToString("D"));
                foreach (var who in new[] { Guard, GateGuard, NightGuard })
                {
                    var value = data.FindNpc(who).Values.Single(v => v.Key == shout).Value;
                    Assert.AreEqual(NpcValueType.Line, value.Type);
                    Assert.AreEqual("Stop right there!", english[value.AsLine.Id].Text);
                    Assert.AreEqual("Стоять на месте!", russian[value.AsLine.Id].Text);
                }
                Assert.IsFalse(russian.ContainsKey(data.FindNpc(GateGuard).Name.Id), "what is not translated is not in the table: the game falls back to the language of the project");
                Assert.AreEqual(10, english.Count);
            }
        }

        // ── running ──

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

        private sealed class Rig : INpcLog
        {
            public readonly List<string> Problems = new List<string>();
            public readonly List<float> Slept = new List<float>();
            public readonly List<long> Said = new List<long>();
            public bool Night;
            public NpcWorld World;
            public NpcBuildData Data;
            public LoreBuildFile File;
            public double Now;

            public Rig()
            {
                File = LoreBuildFile.Open(FixturePath);
                Data = Read(File);
                var registry = new NpcRegistry()
                    .Register(Data.FindAction("Sleep"), () => new Sleeping(this))
                    .Register(Data.FindAction("Say"), () => new Saying(this))
                    .Register(Data.FindAction("Talk"), () => new Talking())
                    .Register(Data.FindQuery("IsNight"), (ctx, args) => NpcValue.Bool(Night));
                World = new NpcWorld(registry, this);
                var quests = QuestsReader.Read(File.Read(File.Manifest.quests.catalog));
                World.UseQuests(new QuestJournal(quests.Chains));
            }

            public NpcInstance Spawn(Guid npc, Legs legs, ulong seed = 1)
            {
                var spawn = Data.FindNpc(npc).NewSpawn();
                spawn.Movement = legs;
                spawn.Seed = seed;
                return World.Spawn(Data.FindNpc(npc).Program, spawn);
            }

            public void Tick(double seconds = 1)
            {
                Now += seconds;
                World.Update(Now);
            }

            public void Close() => File.Dispose();

            void INpcLog.Warning(string message) => Problems.Add(message);

            void INpcLog.Error(string message, Exception exception) => Problems.Add(message);

            private sealed class Sleeping : NpcAction
            {
                private readonly Rig _rig;

                public Sleeping(Rig rig) { _rig = rig; }

                public override NpcStatus OnEnter(NpcContext ctx)
                {
                    _rig.Slept.Add(Args.Float(0));
                    return NpcStatus.Running;
                }

                public override NpcStatus OnTick(NpcContext ctx, float dt) => NpcStatus.Running;
            }

            private sealed class Saying : NpcAction
            {
                private readonly Rig _rig;

                public Saying(Rig rig) { _rig = rig; }

                public override NpcStatus OnEnter(NpcContext ctx)
                {
                    _rig.Said.Add(Args.Get(0).AsLine.Id);
                    return NpcStatus.Success;
                }

                public override NpcStatus OnTick(NpcContext ctx, float dt) => NpcStatus.Success;
            }

            private sealed class Talking : NpcAction
            {
                private int _ticks;

                public override NpcStatus OnEnter(NpcContext ctx)
                {
                    _ticks = 0;
                    return NpcStatus.Running;
                }

                public override NpcStatus OnTick(NpcContext ctx, float dt) => ++_ticks >= 2 ? NpcStatus.Success : NpcStatus.Running;
            }
        }

        [Test]
        public void The_guard_patrols_between_the_markers_that_its_parameter_and_the_sub_brain_say()
        {
            var rig = new Rig();
            try
            {
                var legs = new Legs();
                var npc = rig.Spawn(Guard, legs);
                rig.Tick(0);
                Assert.IsTrue(npc.IsActive("Patrol"));
                Assert.IsTrue(npc.IsActive("Patrol/Rest"), npc.DescribeActive());
                CollectionAssert.AreEqual(new[] { Gate }, legs.Targets, "the first leg goes to the gate: the parameter `gate` of the guard, passed to the sub-brain");
                rig.Tick(2);
                Assert.IsTrue(npc.IsActive("Patrol/Rest"), "the pause the state gave the sub-brain is three seconds");
                rig.Tick(1.5);
                CollectionAssert.AreEqual(new[] { Gate, Forge }, legs.Targets.Take(2), "back goes to the forge: the constant the state gave");
                Assert.IsEmpty(rig.Problems);
            }
            finally
            {
                rig.Close();
            }
        }

        [Test]
        public void An_heir_with_another_value_for_a_parameter_goes_to_its_own_gate()
        {
            var rig = new Rig();
            try
            {
                var legs = new Legs();
                var npc = rig.Spawn(GateGuard, legs);
                rig.Tick(0);
                CollectionAssert.AreEqual(new[] { Bed }, legs.Targets);
                Assert.AreEqual(Bed, npc.Get("gate").AsId);
                Assert.AreEqual(Gate, rig.Spawn(Guard, legs).Get("gate").AsId);
                Assert.AreEqual(GateGuard, npc.NpcId);
            }
            finally
            {
                rig.Close();
            }
        }

        [Test]
        public void At_night_the_guard_sleeps_as_long_as_his_state_says_and_the_night_guard_as_long_as_the_heir_says()
        {
            var rig = new Rig();
            try
            {
                rig.Night = true;
                var guard = rig.Spawn(Guard, new Legs());
                rig.Tick(0);
                rig.Tick();
                Assert.IsTrue(guard.IsActive("Sleep"), guard.DescribeActive());
                CollectionAssert.AreEqual(new[] { 6f }, rig.Slept);

                rig.Slept.Clear();
                var night = rig.Spawn(NightGuard, new Legs());
                for (var i = 0; i < 40 && !night.IsActive("Sleep"); i++) rig.Tick(); // now and then it yawns first
                Assert.IsTrue(night.IsActive("Sleep"), night.DescribeActive());
                CollectionAssert.AreEqual(new[] { 10f }, rig.Slept);
                Assert.IsEmpty(rig.Problems);
            }
            finally
            {
                rig.Close();
            }
        }

        [Test]
        public void What_an_NPC_gives_to_its_memory_is_there_from_the_start_and_stays_through_the_ticks()
        {
            var rig = new Rig();
            try
            {
                var legs = new Legs();
                var guard = rig.Spawn(Guard, legs);
                var gateGuard = rig.Spawn(GateGuard, legs);
                var night = rig.Spawn(NightGuard, legs);
                // the memory of the NPC is written into the instance by the key of its variable
                Assert.IsFalse(guard.Get("alert").AsBool);
                Assert.IsTrue(gateGuard.Get("alert").AsBool);
                // the local memory of the brain is reset to its default every time the brain is entered: the default of the night guard's own program is what it gave
                Assert.AreEqual(3, guard.Get("patience").AsInt);
                Assert.AreEqual(7, night.Get("patience").AsInt);
                for (var i = 0; i < 6; i++) rig.Tick(1);
                Assert.AreEqual(3, guard.Get("patience").AsInt);
                Assert.AreEqual(7, night.Get("patience").AsInt, "the first tick enters the brain, which resets its local memory to the default of the program");
                Assert.IsTrue(gateGuard.Get("alert").AsBool);
                Assert.IsEmpty(rig.Problems);
            }
            finally
            {
                rig.Close();
            }
        }

        [Test]
        public void An_alarm_interrupts_the_patrol_writes_its_field_into_the_memory_and_the_patrol_goes_on()
        {
            var rig = new Rig();
            try
            {
                var npc = rig.Spawn(Guard, new Legs());
                rig.Tick(0);
                Assert.IsFalse(npc.Get("alert").AsBool);
                var alarm = rig.Data.FindEvent("Alarm");
                Assert.IsTrue(rig.World.Send(npc, new NpcEvent(alarm).Set("loud", NpcValue.Bool(true))));
                rig.Tick();
                Assert.IsTrue(npc.Get("alert").AsBool, "the state the alarm leads to is SetMemory");
                Assert.IsTrue(npc.Get("lastLoud").AsBool, "the effect of the transition put the field of the event into the memory");
                Assert.AreEqual(0, npc.InterruptDepth, "the state it interrupted was restored");
                Assert.IsTrue(npc.IsActive("Patrol/Rest"), npc.DescribeActive());
                rig.World.Send(npc, new NpcEvent(alarm).Set("loud", NpcValue.Bool(false)));
                rig.Tick();
                Assert.IsFalse(npc.Get("lastLoud").AsBool);
                Assert.IsEmpty(rig.Problems);
            }
            finally
            {
                rig.Close();
            }
        }

        [Test]
        public void A_player_who_wants_to_talk_interrupts_the_patrol_and_the_guard_goes_back_to_it_afterwards()
        {
            var rig = new Rig();
            try
            {
                var npc = rig.Spawn(Guard, new Legs());
                rig.Tick(0);
                Assert.IsTrue(rig.World.Send(npc, rig.Data.FindEvent("PlayerTalks")));
                rig.Tick();
                Assert.IsTrue(npc.IsActive("Chat"));
                Assert.IsTrue(npc.IsSuspended("Patrol/Rest"));
                Assert.AreEqual(1, npc.InterruptDepth);
                for (var i = 0; i < 5 && npc.InterruptDepth > 0; i++) rig.Tick(); // the talk lasts two ticks
                Assert.AreEqual(0, npc.InterruptDepth);
                Assert.IsTrue(npc.IsActive("Patrol/Rest"), npc.DescribeActive());
            }
            finally
            {
                rig.Close();
            }
        }

        [Test]
        public void A_line_of_the_brain_is_the_key_of_a_text_in_the_table_of_the_NPCs()
        {
            var rig = new Rig();
            try
            {
                rig.Spawn(Beggar, new Legs());
                rig.Tick(0);
                rig.Tick(5);
                Assert.IsNotEmpty(rig.Said);
                var english = Texts(rig.File, "en");
                var russian = Texts(rig.File, "ru");
                Assert.AreEqual("Spare a coin?", english[rig.Said[0]].Text);
                Assert.AreEqual("Подайте монетку?", russian[rig.Said[0]].Text);
                Assert.AreEqual(NpcKeys.KeyId("npctext:" + Id(0x513).ToString("D")), rig.Said[0]);
                Assert.IsEmpty(rig.Problems);
            }
            finally
            {
                rig.Close();
            }
        }

        [Test]
        public void A_class_made_for_another_shape_of_an_action_is_told_from_the_one_of_the_build()
        {
            using (var file = Open())
            {
                var data = Read(file);
                var shape = data.FindAction("Sleep");
                var log = new Rig();
                try
                {
                    var other = new NpcActionType("Sleep", new[] { new NpcParam("hours", NpcValueType.Duration, 8f), new NpcParam("deep", NpcValueType.Bool, true) }, new[] { "Woke" }, shape.Id, shape.Signature + 1);
                    var registry = new NpcRegistry().Register(other, () => throw new InvalidOperationException());
                    var world = new NpcWorld(registry, log);
                    world.Spawn(data.FindNpc(Guard).Program);
                    Assert.IsTrue(log.Problems.Any(p => p.Contains("another shape")), string.Join("; ", log.Problems));
                }
                finally
                {
                    log.Close();
                }
            }
        }

        // ── damaged data ──

        [Test]
        public void Data_that_ends_too_early_or_is_not_the_catalog_of_NPCs_is_refused_as_damaged()
        {
            byte[] bytes;
            using (var file = Open()) bytes = file.Read(LoreBuildFile.NpcPath);
            for (var length = 0; length < bytes.Length; length += 37)
                Assert.Throws<DialogueFormatException>(() => NpcBuildReader.Read(bytes.Take(length).ToArray()), "cut at " + length);
            Assert.Throws<DialogueFormatException>(() => NpcBuildReader.Read(bytes.Concat(new byte[] { 1 }).ToArray()), "bytes left over");
            var wrong = (byte[])bytes.Clone();
            wrong[0] = (byte)'X';
            Assert.Throws<DialogueFormatException>(() => NpcBuildReader.Read(wrong));
            var newer = (byte[])bytes.Clone();
            newer[4] = 2;
            var error = Assert.Throws<DialogueFormatException>(() => NpcBuildReader.Read(newer));
            StringAssert.Contains("version 2", error.Message);
        }

        [Test]
        public void Whatever_a_byte_of_the_data_is_changed_to_the_reader_never_fails_in_any_other_way()
        {
            byte[] bytes;
            using (var file = Open()) bytes = file.Read(LoreBuildFile.NpcPath);
            var seed = 12345;
            for (var i = 0; i < 600; i++)
            {
                seed = seed * 1103515245 + 12345;
                var damaged = (byte[])bytes.Clone();
                damaged[(seed >> 8 & 0x7fffffff) % damaged.Length] = (byte)(seed >> 3);
                try
                {
                    NpcBuildReader.Read(damaged);
                }
                catch (DialogueFormatException)
                {
                }
            }
        }

        private static byte[] Catalog(Action<BinaryWriter> declarations, Action<BinaryWriter> programs)
        {
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms, Encoding.UTF8))
            {
                w.Write(Encoding.ASCII.GetBytes("LNPC"));
                w.Write((byte)1);
                declarations(w);
                w.Write((byte)0); // no shared variables
                programs(w);
                w.Write((byte)0); // no NPCs
                w.Flush();
                return ms.ToArray();
            }
        }

        [Test]
        public void Fields_a_later_version_adds_at_the_end_of_a_record_are_skipped()
        {
            var id = Guid.NewGuid();
            var bytes = Catalog(w =>
            {
                w.Write((byte)1); // one declaration
                using (var record = new MemoryStream())
                using (var d = new BinaryWriter(record, Encoding.UTF8))
                {
                    d.Write(id.ToByteArray());
                    d.Write((byte)4); // a marker
                    d.Write("Altar");
                    d.Write(0L);
                    d.Write((byte)0); // parameters
                    d.Write((byte)0); // outcomes
                    d.Write((byte)0); // result type
                    d.Write(0f);
                    d.Write(new byte[] { 9, 9, 9 }); // what a later version knows
                    d.Flush();
                    w.Write((byte)record.Length);
                    w.Write(record.ToArray());
                }
            }, w => w.Write((byte)0));
            var data = NpcBuildReader.Read(bytes);
            Assert.AreEqual("Altar", data.Markers.Single().Name);
            Assert.AreEqual(id, data.Markers.Single().Id);
        }

        [Test]
        public void A_program_that_breaks_a_rule_of_the_core_is_refused_with_what_the_core_says()
        {
            // a root and nothing in it: no start
            var bytes = Catalog(w => w.Write((byte)0), w =>
            {
                w.Write((byte)1);
                using (var record = new MemoryStream())
                using (var p = new BinaryWriter(record, Encoding.UTF8))
                {
                    p.Write(1L);
                    p.Write("Empty");
                    p.Write((byte)1); // one state
                    using (var state = new MemoryStream())
                    using (var s = new BinaryWriter(state, Encoding.UTF8))
                    {
                        s.Write(1L); // key
                        s.Write((byte)NpcStateKind.Composite);
                        s.Write(new byte[] { 0, 0, 0, 0, 0 }); // parent, first child, children, start, action
                        s.Write(new byte[8]); // four ranges
                        s.Write(new byte[] { 0, 0, 0 }); // flags, exit, exit index
                        s.Write("Empty");
                        s.Write((byte)0);
                        s.Flush();
                        p.Write((byte)state.Length);
                        p.Write(state.ToArray());
                    }
                    p.Write(new byte[9]); // no transitions, conditions, operands, constants, effects, actions, queries, events, variables
                    p.Flush();
                    w.Write((byte)record.Length);
                    w.Write(record.ToArray());
                }
            });
            var error = Assert.Throws<DialogueFormatException>(() => NpcBuildReader.Read(bytes));
            StringAssert.Contains("Empty", error.Message);
            StringAssert.Contains("has no states", error.Message);
        }

        // ── counts that claim more than the data can hold ──

        private static byte[] VarInt(int value)
        {
            var bytes = new List<byte>();
            var v = (uint)value;
            while (v >= 0x80)
            {
                bytes.Add((byte)(v | 0x80));
                v >>= 7;
            }
            bytes.Add((byte)v);
            return bytes.ToArray();
        }

        private static void Prefixed(BinaryWriter w, Action<BinaryWriter> body)
        {
            using (var ms = new MemoryStream())
            using (var inner = new BinaryWriter(ms, Encoding.UTF8))
            {
                body(inner);
                inner.Flush();
                w.Write(VarInt((int)ms.Length));
                w.Write(ms.ToArray());
            }
        }

        private static byte[] WholeCatalog(Action<BinaryWriter> declarations, Action<BinaryWriter> shared, Action<BinaryWriter> programs, Action<BinaryWriter> npcs)
        {
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms, Encoding.UTF8))
            {
                w.Write(Encoding.ASCII.GetBytes("LNPC"));
                w.Write((byte)1);
                declarations(w);
                shared(w);
                programs(w);
                npcs(w);
                w.Flush();
                return ms.ToArray();
            }
        }

        private static readonly Action<BinaryWriter> None = w => w.Write((byte)0);

        /// <summary>A program of a root and one state that waits, with one variable of the NPC (an int, key 77); <paramref name="exits"/> is what is written where the exits of the first state are counted.</summary>
        private static Action<BinaryWriter> Program(byte[] exits = null)
        {
            return w =>
            {
                w.Write((byte)1);
                Prefixed(w, p =>
                {
                    p.Write(1L);
                    p.Write("Tiny");
                    p.Write((byte)2);
                    Prefixed(p, s =>
                    {
                        s.Write(1L);
                        s.Write((byte)NpcStateKind.Composite);
                        s.Write(new byte[] { 0, 1, 1, 2, 0 }); // parent (none), first child, children, start (the child, as a ref), action
                        s.Write(new byte[8]);
                        s.Write(new byte[] { 0, 0, 0 });
                        s.Write("Tiny");
                        s.Write(exits ?? new byte[] { 0 });
                    });
                    Prefixed(p, s =>
                    {
                        s.Write(2L);
                        s.Write((byte)NpcStateKind.Action);
                        s.Write(new byte[] { 1, 0, 0, 0, 0 }); // parent (the root, as a ref)
                        s.Write(new byte[8]);
                        s.Write(new byte[] { 0, 0, 0 });
                        s.Write("Wait here");
                        s.Write((byte)0);
                    });
                    p.Write(new byte[7]); // no transitions, conditions, operands, constants, effects, actions, queries
                    p.Write((byte)0); // events
                    p.Write((byte)1); // one variable
                    p.Write(77L);
                    p.Write("mood");
                    p.Write(new byte[] { (byte)NpcValueType.Int, (byte)NpcScope.Npc, (byte)NpcValueType.Int, 0, 0, 0 }); // type, scope, default (an int, zigzag 0), keep, owner
                });
            };
        }

        private static Action<BinaryWriter> Npcs(long key, byte[] value)
        {
            return w =>
            {
                w.Write((byte)1);
                Prefixed(w, n =>
                {
                    n.Write(Guid.NewGuid().ToByteArray());
                    n.Write(0L);
                    n.Write(0L);
                    n.Write(new byte[16]);
                    n.Write(0L);
                    n.Write((byte)1); // the first program
                    n.Write((byte)0); // flags
                    n.Write((byte)255); // no tick class
                    n.Write((byte)1); // one value
                    n.Write(key);
                    n.Write(value);
                });
            };
        }

        [Test]
        public void A_handmade_program_and_an_NPC_with_a_value_are_read()
        {
            var data = NpcBuildReader.Read(WholeCatalog(None, None, Program(), Npcs(77, new byte[] { (byte)NpcValueType.Int, 10 })));
            Assert.AreEqual(1, data.Programs.Count);
            Assert.AreEqual(5, data.Npcs[0].Values[0].Value.AsInt);
            Assert.AreEqual(5, data.Npcs[0].Spawn(new NpcWorld(new NpcRegistry(), new Silent())).Get("mood").AsInt);
        }

        private sealed class Silent : INpcLog
        {
            public void Warning(string message) { }

            public void Error(string message, Exception exception) { }
        }

        [Test]
        public void A_value_for_a_variable_the_program_does_not_have_or_of_another_type_is_refused()
        {
            Assert.Throws<DialogueFormatException>(() => NpcBuildReader.Read(WholeCatalog(None, None, Program(), Npcs(78, new byte[] { (byte)NpcValueType.Int, 10 }))), "no such variable");
            Assert.Throws<DialogueFormatException>(() => NpcBuildReader.Read(WholeCatalog(None, None, Program(), Npcs(77, new byte[] { (byte)NpcValueType.Bool, 1 }))), "another type");
        }

        [Test]
        public void A_count_that_asks_for_more_than_the_data_can_hold_is_refused_before_anything_is_made_of_it()
        {
            var huge = VarInt(0x0fffffff);
            Assert.Throws<DialogueFormatException>(() => NpcBuildReader.Read(WholeCatalog(w => w.Write(huge), None, None, None)), "declarations");
            Assert.Throws<DialogueFormatException>(() => NpcBuildReader.Read(WholeCatalog(None, w => w.Write(huge), None, None)), "shared variables");
            Assert.Throws<DialogueFormatException>(() => NpcBuildReader.Read(WholeCatalog(None, None, w => w.Write(huge), None)), "programs");
            Assert.Throws<DialogueFormatException>(() => NpcBuildReader.Read(WholeCatalog(None, None, None, w => w.Write(huge))), "NPCs");
            Assert.Throws<DialogueFormatException>(() => NpcBuildReader.Read(WholeCatalog(None, None, Program(huge), None)), "the exits of a state");
            Assert.Throws<DialogueFormatException>(() => NpcBuildReader.Read(WholeCatalog(None, None, Program(VarInt(9)), None)), "more exits than a sub-brain may have");
        }

        [Test]
        public void A_count_is_held_to_the_bytes_that_are_left_of_its_record_and_not_to_the_size_of_the_file()
        {
            // two declarations: the first is a record of a few bytes that says it has 200 parameters; the second is big, so the file as a whole could hold them
            var bytes = WholeCatalog(w =>
            {
                w.Write((byte)2);
                Prefixed(w, d =>
                {
                    d.Write(Guid.NewGuid().ToByteArray());
                    d.Write((byte)0);
                    d.Write("Many");
                    d.Write(0L);
                    d.Write(VarInt(200));
                });
                Prefixed(w, d =>
                {
                    d.Write(Guid.NewGuid().ToByteArray());
                    d.Write((byte)4);
                    d.Write("Altar");
                    d.Write(0L);
                    d.Write(new byte[] { 0, 0, 0 });
                    d.Write(0f);
                    d.Write(new byte[6000]); // what a later version knows
                });
            }, None, None, None);
            var error = Assert.Throws<DialogueFormatException>(() => NpcBuildReader.Read(bytes));
            StringAssert.Contains("parameters", error.Message);
        }
    }
}
