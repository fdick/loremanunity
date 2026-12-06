using System;
using System.Collections.Generic;
using System.Linq;
using Loreman.Npc;
using NUnit.Framework;

namespace Loreman.Dialogues.Tests
{
    /// <summary>What the review of stage 8 found: each of these was a defect, and each test failed before it was mended.</summary>
    public class NpcSaveFixesTests
    {
        private static readonly NpcEventType Go = new NpcEventType("Go");
        private static readonly NpcEventType Done = new NpcEventType("Done");

        private static NpcWorldSave Roundtrip(NpcWorldSave save) => NpcSaveJson.FromJson(save.ToJson());

        /// <summary>One idle state that runs a saver, and a variable.</summary>
        private static BrainProgram Idle(string name = "Idle")
        {
            var b = new BrainBuilder("Town");
            b.State(name).Action(SaveWorld.Saver, name.ToLowerInvariant());
            return b.Build();
        }

        // ── 1: the precision of real numbers ──

        private static BrainProgram Summing()
        {
            var b = new BrainBuilder("Sum");
            var x = b.Memory("x", 0f);
            var s = b.State("S");
            var t = b.State("T");
            s.To(s).On(Go).Add(x, 0.1f);
            s.To(t).When(NpcWhen.GreaterOrEqual(x, 0.3f));
            return b.Build();
        }

        [Test]
        public void A_Float_that_was_added_to_comes_back_as_the_same_double_and_the_comparison_that_followed_it_still_says_what_it_said()
        {
            // 0.1f three times is a double a hair below 0.3f; as a float it would be 0.3f, and the transition would fire
            var a = new SaveWorld();
            var npc = a.Spawn(Summing(), "s");
            a.Tick();
            for (var i = 0; i < 3; i++)
            {
                a.World.Send(npc, Go);
                a.Tick();
            }
            Assert.IsTrue(npc.IsActive("S"), npc.DescribeActive());
            var x = npc.Get("x").AsDouble;
            Assert.Less(x, (double)0.3f);

            var b = new SaveWorld();
            var restored = b.Spawn(Summing(), "s");
            b.World.Load(Roundtrip(a.World.Save()));
            Assert.AreEqual(x, restored.Get("x").AsDouble, "the same bits");
            b.Tick();
            Assert.IsTrue(restored.IsActive("S"), "no transition fires that did not fire before the save");
        }

        [Test]
        public void The_data_of_an_action_keeps_the_doubles_it_wrote_and_a_blob_of_floats_from_before_is_still_read()
        {
            var writer = new NpcStateWriter(null, 1000);
            writer.Write(NpcValue.Float(0.1 + 0.2));
            writer.Write(NpcValue.Duration(1.0 / 3));
            writer.Write(NpcValue.Float(0.5f));
            writer.Write(NpcValue.Int(7));
            var reader = new NpcStateReader(Convert.FromBase64String(writer.ToBase64()), null);
            Assert.IsTrue(reader.TryReadDouble(out var one));
            Assert.AreEqual(0.1 + 0.2, one);
            Assert.IsTrue(reader.TryRead(out var two));
            Assert.AreEqual(NpcValueType.Duration, two.Type);
            Assert.AreEqual(1.0 / 3, two.AsDouble);
            Assert.IsTrue(reader.TryReadFloat(out var three));
            Assert.AreEqual(0.5f, three);
            Assert.IsTrue(reader.TryReadInt(out var four));
            Assert.AreEqual(7, four);
            Assert.IsFalse(reader.Damaged);

            // a Float of 4 bytes: the type 3 and the bits of 0.5f
            var old = new NpcStateReader(new byte[] { 3, 0, 0, 0, 0x3F }, null);
            Assert.IsTrue(old.TryReadDouble(out var half));
            Assert.AreEqual(0.5, half);
            Assert.IsFalse(new NpcStateReader(new byte[] { 3 | 0x80, 1, 2 }, null).TryRead(out _), "a wide Float that ends in the middle");
            Assert.IsFalse(new NpcStateReader(new byte[] { 2 | 0x80, 1, 2, 3, 4 }, null).TryRead(out _), "a tag of an Int cannot be wide");
        }

        [Test]
        public void The_elapsed_time_of_a_wait_is_saved_as_a_double()
        {
            var b = new BrainBuilder("Waiter");
            b.State("W").Wait(1f);
            var program = b.Build();
            var a = new SaveWorld();
            a.Spawn(program, "w");
            a.Tick();
            for (var i = 0; i < 3; i++) a.Tick(0.1);
            var json = a.World.Save().ToJson();
            var saved = NpcSaveJson.FromJson(json).instances[0].frames[0].data;
            var reader = new NpcStateReader(Convert.FromBase64String(saved), null);
            Assert.IsTrue(reader.TryReadDouble(out var elapsed));
            Assert.AreEqual(3 * (double)0.1f, elapsed, 1e-12, "three ticks of a tenth of a second, as the action was told them");
            Assert.AreNotEqual((double)(float)elapsed, elapsed, "it is not a float that was written");
        }

        // ── 2: a load replaces what the world was keeping ──

        [Test]
        public void A_load_replaces_the_records_and_the_shared_values_an_earlier_load_kept()
        {
            BrainProgram Sharing()
            {
                var b = new BrainBuilder("Sharing");
                b.Shared("weather", 0);
                b.State("Idle");
                return b.Build();
            }

            var slotA = new SaveWorld();
            var npc = slotA.Spawn(Sharing(), "a");
            slotA.Tick();
            npc.Set("weather", 7);
            var saveA = slotA.World.Save();
            var slotB = new SaveWorld();
            slotB.Spawn(Idle(), "b");
            slotB.Tick();
            var saveB = slotB.World.Save();

            var world = new SaveWorld();
            world.World.Load(saveA);
            Assert.AreEqual(1, world.World.PendingCount);
            world.World.Load(saveB);
            Assert.AreEqual(1, world.World.PendingCount, "the record of slot A is gone");
            Assert.AreEqual("b", world.World.GetPending().Single().id);
            Assert.AreEqual(1, world.World.Save().instances.Count);
            Assert.AreEqual(0, world.World.Save().shared.Count, "so is the shared value of slot A");

            var late = world.Spawn(Sharing(), "a");
            Assert.AreEqual(0, late.Get("weather").AsInt, "an NPC of slot A that comes now is a new one");
            Assert.IsNull(late.LastRestore);
        }

        // ── 3: a cooldown that waits for its target ──

        private static BrainProgram Cooling()
        {
            var b = new BrainBuilder("Cooling");
            var a = b.State("A").Action(SaveWorld.Saver, "a");
            var c = b.State("B").Action(SaveWorld.Saver, "b");
            a.To(c).On(Go).Id("go").Cooldown(4f, NpcCooldownFrom.Exit);
            c.To(a).On(Done).Id("done");
            b.Start(a);
            return b.Build();
        }

        private static NpcWorldSave InB(out SaveWorld world)
        {
            world = new SaveWorld();
            var npc = world.Spawn(Cooling(), "c");
            world.Tick();
            world.World.Send(npc, Go);
            world.Tick();
            Assert.IsTrue(npc.IsActive("B"));
            var save = world.World.Save();
            Assert.IsTrue(save.instances[0].cooldowns.Single().waiting, "it waits for B to be left");
            return Roundtrip(save);
        }

        [Test]
        public void A_cooldown_that_waits_for_its_target_to_be_left_starts_when_the_restore_does_not_bring_the_target_back()
        {
            var save = InB(out _);
            save.instances[0].started = false; // nothing of the path is restored: B is not active, and nobody will leave it

            var b = new SaveWorld();
            var npc = b.Spawn(Cooling(), "c");
            b.World.Load(save);
            b.Tick(); // 1: A is entered
            b.World.Send(npc, Go);
            b.Tick(); // 2: the four seconds have begun at the load
            Assert.IsTrue(npc.IsActive("A"), "still waiting");
            b.Tick(2); // 4
            b.World.Send(npc, Go);
            b.Tick(); // 5
            Assert.IsTrue(npc.IsActive("B"), "it is not stuck for ever: " + npc.DescribeActive());
        }

        [Test]
        public void A_cooldown_that_waits_for_its_target_goes_on_waiting_when_the_target_is_restored()
        {
            var save = InB(out _);
            var b = new SaveWorld();
            var npc = b.Spawn(Cooling(), "c");
            b.World.Load(save);
            Assert.IsTrue(npc.IsActive("B"));
            b.World.Send(npc, Done);
            b.Tick(); // 1: B is left: the cooldown begins now (until 5)
            Assert.IsTrue(npc.IsActive("A"));
            b.World.Send(npc, Go);
            b.Tick(); // 2
            Assert.IsTrue(npc.IsActive("A"), "waiting");
            b.Tick(3); // 5
            b.World.Send(npc, Go);
            b.Tick(); // 6
            Assert.IsTrue(npc.IsActive("B"));
        }

        // ── 4: the order of the heap is not the number of ids and seeds ──

        [Test]
        public void A_restored_place_in_the_order_does_not_change_the_ids_and_seeds_of_the_NPCs_spawned_later()
        {
            var a = new SaveWorld();
            a.Spawn(Idle(), "a");
            a.Tick();
            var save = a.World.Save();
            save.instances[0].order = 5000;

            var b = new SaveWorld();
            b.World.Load(save);
            var first = b.World.Spawn(Idle(), new NpcSpawn { Id = "a" });
            Assert.AreEqual(5000, first.Order, "the heap keeps the order of the save");
            var second = b.World.Spawn(Idle());

            var control = new SaveWorld();
            control.World.Spawn(Idle(), new NpcSpawn { Id = "a" });
            var expected = control.World.Spawn(Idle());
            Assert.AreEqual(expected.Id, second.Id, "npc-2, as in a world that loaded nothing");
            Assert.AreEqual(expected.Save(null).seed, second.Save(null).seed);
            Assert.Greater(second.Order, first.Order, "and it goes after the restored ones");
        }

        // ── 5: a sleeper that finishes at once is followed ──

        [Test]
        public void A_state_that_finishes_when_it_is_entered_by_a_restore_is_followed_also_for_an_NPC_that_sleeps()
        {
            var one = new BrainBuilder("Town");
            var patrol1 = one.Composite("Patrol");
            var walk = patrol1.State("Walk").Action(SaveWorld.Saver, "walk");
            var rest = patrol1.State("Rest").Action(SaveWorld.Saver, "rest");
            walk.OnSuccess(rest);
            one.Start(patrol1);
            var a = new SaveWorld();
            a.FinishAfter["walk"] = 1;
            var first = a.Spawn(one.Build(), "n");
            for (var i = 0; i < 4; i++) a.Tick();
            Assert.AreEqual("Patrol/Rest", first.DescribeActive());
            var save = a.World.Save();
            save.instances[0].tickClass = (int)NpcTickClass.Asleep;

            var two = new BrainBuilder("Town");
            var m = two.Memory("m", 0);
            var patrol2 = two.Composite("Patrol");
            var hello = patrol2.State("Hello").SetMemory(m, 1); // an instant action
            var idle = patrol2.State("Idle");
            hello.OnSuccess(idle);
            patrol2.Start(hello);
            two.Start(patrol2);
            var b = new SaveWorld();
            var npc = b.Spawn(two.Build(), "n");
            b.World.Load(save);

            Assert.AreEqual(NpcTickClass.Asleep, npc.TickClass);
            Assert.AreEqual(1, npc.Get("m").AsInt, "Hello was entered");
            Assert.AreEqual("Patrol/Idle", npc.DescribeActive(), "and followed at once: nobody ticks a sleeper for it");
        }

        // ── 6: null lists ──

        [Test]
        public void A_save_made_in_code_with_null_lists_loads_and_never_throws()
        {
            var world = new SaveWorld();
            world.Spawn(Idle(), "n");
            world.Spawn(Idle(), "m");
            world.Tick();
            var save = new NpcWorldSave
            {
                shared = null,
                instances = new List<NpcInstanceSave>
                {
                    new NpcInstanceSave { id = "n", started = true, frames = null, stack = null, variables = null, fires = null, cooldowns = null, resumes = null, events = null },
                    new NpcInstanceSave
                    {
                        id = "m",
                        started = true,
                        frames = new List<NpcFrameSave> { null },
                        stack = new List<NpcStackSave> { null },
                        events = new List<NpcEventSave> { new NpcEventSave { type = Guid.NewGuid().ToString("D"), fields = null }, null },
                    },
                    new NpcInstanceSave { id = "orphan", frames = null, stack = null, variables = null, fires = null, cooldowns = null, resumes = null, events = null },
                },
            };
            NpcRestoreReport report = null;
            Assert.DoesNotThrow(() => report = world.World.Load(save));
            Assert.AreEqual(2, report.Restored);
            Assert.AreEqual(1, report.PendingCount);
            Assert.DoesNotThrow(() => world.World.Save());
            Assert.DoesNotThrow(() => world.Tick());
            Assert.DoesNotThrow(() => world.World.Load(new NpcWorldSave { shared = null, instances = null }));
        }

        // ── 7: an action cannot save or load while the world does ──

        private sealed class Meddler : NpcAction
        {
            private readonly List<string> _said;
            private NpcWorld _world;

            public Meddler(List<string> said) { _said = said; }

            public override NpcStatus OnEnter(NpcContext ctx)
            {
                _world = ctx.World;
                Try(ctx.IsRestore ? "restore" : "enter");
                return NpcStatus.Running;
            }

            public override NpcStatus OnTick(NpcContext ctx, float dt) => NpcStatus.Running;

            public override void Save(INpcStateWriter writer) => Try("save");

            public override void Load(INpcStateReader reader) => Try("load");

            public override void OnExit(NpcContext ctx, NpcExitReason reason) => Try("exit");

            private void Try(string where)
            {
                try
                {
                    _world.Save();
                    _said.Add(where + ": saved");
                }
                catch (InvalidOperationException)
                {
                    _said.Add(where + ": refused");
                }
                try
                {
                    _world.Load(new NpcWorldSave());
                    _said.Add(where + ": loaded");
                }
                catch (InvalidOperationException)
                {
                    _said.Add(where + ": refused");
                }
            }
        }

        [Test]
        public void Save_and_Load_called_from_an_action_while_the_world_saves_or_loads_are_refused_as_they_are_in_a_tick()
        {
            var said = new List<string>();
            var log = new SaveWorld();
            var world = new NpcWorld(new NpcRegistry().Register(SaveWorld.Saver, () => new Meddler(said)), log);
            var program = Idle();
            world.Spawn(program, new NpcSpawn { Id = "n" });
            world.Update(1);
            var save = world.Save(); // the action's Save calls the world's
            CollectionAssert.AreEquivalent(new[] { "enter: refused", "save: refused" }, said.Distinct().ToArray(), "no call was let in: " + string.Join(", ", said));
            Assert.IsFalse(said.Any(s => s.EndsWith("saved") || s.EndsWith("loaded")));

            said.Clear();
            var other = new NpcWorld(new NpcRegistry().Register(SaveWorld.Saver, () => new Meddler(said)), log);
            other.Spawn(program, new NpcSpawn { Id = "n" });
            other.Load(save); // OnEnter(Restore) and Load call the world's
            Assert.IsTrue(said.Contains("restore: refused") && said.Contains("load: refused"), string.Join(", ", said));
            Assert.IsFalse(said.Any(s => s.EndsWith("saved") || s.EndsWith("loaded")));
            Assert.DoesNotThrow(() => other.Save(), "and the world is not left locked");
        }

        // ── 9: a record for an id that is another NPC is written, and read back ──

        [Test]
        public void A_record_kept_because_the_id_is_another_NPC_is_written_by_the_next_save_and_read_back_without_a_duplicate()
        {
            var one = Guid.NewGuid();
            var two = Guid.NewGuid();
            var a = new SaveWorld();
            a.Spawn(Idle(), "npc-1", NpcTickClass.Active, one);
            a.Tick();
            var save = a.World.Save();

            var b = new SaveWorld();
            b.Spawn(Idle(), "npc-1", NpcTickClass.Active, two);
            b.Tick();
            b.World.Load(save);
            var again = b.World.Save();
            Assert.AreEqual(2, again.instances.Count, "the NPC that is there, and the record that was not used");
            Assert.AreEqual(new[] { two.ToString("D"), one.ToString("D") }, again.instances.Select(i => i.npc).ToArray());

            var c = new SaveWorld();
            c.Spawn(Idle(), "npc-1", NpcTickClass.Active, two);
            var report = c.World.Load(Roundtrip(again));
            Assert.AreEqual(0, report.Count(NpcRestoreReason.DuplicateRecord));
            Assert.AreEqual(1, report.Restored);
            Assert.AreEqual(1, c.World.PendingCount, "the one that was not used waits again");
        }

        // ── 11: restored events, programs, the format ──

        [Test]
        public void An_instance_that_is_restored_while_it_lives_raises_Restored_too()
        {
            var a = new SaveWorld();
            a.Spawn(Idle(), "n");
            a.Tick();
            var save = a.World.Save();

            var b = new SaveWorld();
            var npc = b.Spawn(Idle(), "n");
            var told = new List<string>();
            b.World.Restored += (instance, report) => told.Add(instance.Id + " " + report.Restored);
            b.World.Load(save);
            CollectionAssert.AreEqual(new[] { "n 1" }, told);
            Assert.IsNotNull(npc.LastRestore);
        }

        [Test]
        public void An_instance_with_no_id_in_Loreman_is_told_from_another_by_the_name_of_its_brain()
        {
            var a = new SaveWorld();
            a.Spawn(Idle(), "n");
            a.Tick();
            var save = a.World.Save();
            save.instances[0].program = "Somebody Else";

            var b = new SaveWorld();
            var npc = b.Spawn(Idle(), "n");
            var report = b.World.Load(save);
            Assert.AreEqual(NpcRestoreReason.NpcMismatch, report.Entries.Single().Reason);
            Assert.IsNull(npc.LastRestore);
            Assert.AreEqual(1, b.World.PendingCount);
        }

        [Test]
        public void A_save_with_the_field_that_was_dropped_from_the_format_is_still_read()
        {
            var a = new SaveWorld();
            a.Spawn(Idle(), "n");
            a.Tick();
            var json = a.World.Save().ToJson().Replace("\"started\":", "\"restartPending\":true,\"started\":");
            StringAssert.Contains("restartPending", json);
            var save = NpcSaveJson.FromJson(json);
            Assert.IsNotNull(save);
            var b = new SaveWorld();
            b.Spawn(Idle(), "n");
            Assert.AreEqual(1, b.World.Load(save).Restored);
        }
    }
}
