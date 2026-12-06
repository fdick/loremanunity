using System;
using System.Linq;
using Loreman.Npc;
using NUnit.Framework;

namespace Loreman.Dialogues.Tests
{
    /// <summary>The component and the helpers of <see cref="NpcWorlds"/> around saving: a record that a load kept is given to the brain with its instance id when it spawns.</summary>
    public class NpcBrainSaveTests
    {
        [SetUp]
        public void SetUp()
        {
            NpcWorlds.Release();
            NpcWorlds.UseSharedQuests = false;
        }

        [TearDown]
        public void TearDown()
        {
            NpcWorlds.Release();
            NpcWorlds.UseSharedQuests = true;
        }

        private static string SaveAGuard(out string path, int ticks = 25)
        {
            using (var rig = new NpcBrainRig())
            {
                var brain = rig.Brain(NpcBrainRig.Guard, "guard-1");
                var instance = brain.Attach(rig.Database, rig.World);
                for (var i = 0; i < ticks; i++) rig.Tick();
                path = instance.DescribeActive();
                Assert.IsNotEmpty(path);
                return NpcWorlds.SaveToJson(rig.World);
            }
        }

        [Test]
        public void A_brain_that_is_spawned_after_the_save_was_loaded_takes_its_record_and_goes_on_in_the_state_it_was_in()
        {
            var json = SaveAGuard(out var path);

            using (var rig = new NpcBrainRig())
            {
                var report = NpcWorlds.LoadFromJson(json, rig.World, null, rig.Database);
                Assert.IsTrue(report.IsValid);
                Assert.AreEqual(1, report.PendingCount, "no NPC is in the world yet: the record waits");
                Assert.AreEqual(NpcRestoreReason.Orphaned, report.Entries.Single().Reason, "the build has the NPC, it is only not spawned");

                var brain = rig.Brain(NpcBrainRig.Guard, "guard-1");
                NpcRestoreReport told = null;
                brain.Restored += (b, r) => told = r;
                var instance = brain.Attach(rig.Database, rig.World);

                Assert.IsNotNull(told, "the component says it was given a saved state");
                Assert.AreSame(told, brain.LastRestore);
                Assert.AreEqual(1, told.Restored);
                Assert.IsFalse(told.HasResets, told.Summary());
                Assert.AreEqual(path, instance.DescribeActive());
                Assert.AreEqual(0, rig.World.PendingCount);
                for (var i = 0; i < 30; i++) rig.Tick();
                Assert.IsNotEmpty(instance.DescribeActive());
            }
        }

        [Test]
        public void A_brain_with_an_instance_id_nobody_saved_starts_as_a_new_one_and_the_record_of_another_id_waits()
        {
            var json = SaveAGuard(out _);

            using (var rig = new NpcBrainRig())
            {
                NpcWorlds.LoadFromJson(json, rig.World, null, rig.Database);
                var brain = rig.Brain(NpcBrainRig.Guard, "guard-2");
                var instance = brain.Attach(rig.Database, rig.World);
                Assert.IsNull(brain.LastRestore);
                Assert.AreEqual(1, rig.World.PendingCount, "guard-1 has not come yet");
                Assert.AreEqual(string.Empty, instance.DescribeActive(), "it has not ticked");
            }
        }

        [Test]
        public void A_record_of_an_NPC_the_build_does_not_have_is_told_as_removed_and_is_in_the_next_save()
        {
            var json = SaveAGuard(out _);
            var save = NpcSaveJson.FromJson(json);
            var gone = Guid.NewGuid();
            save.instances[0].npc = gone.ToString("D");
            save.instances[0].id = "the-one-who-left";

            using (var rig = new NpcBrainRig())
            {
                var report = NpcWorlds.Load(save, rig.World, null, rig.Database);
                Assert.AreEqual(NpcRestoreReason.NpcRemoved, report.Entries.Single().Reason);
                var again = NpcWorlds.Save(rig.World);
                Assert.AreEqual(1, again.instances.Count);
                Assert.AreEqual("the-one-who-left", again.instances[0].id);
            }
        }

        [Test]
        public void The_default_world_is_asked_for_when_none_is_given_and_it_has_to_exist()
        {
            Assert.Throws<InvalidOperationException>(() => NpcWorlds.Save());
            var none = NpcWorlds.Load(new NpcWorldSave());
            Assert.IsFalse(none.IsValid, "no world to load into: told, not thrown");
            Assert.AreEqual(NpcRestoreReason.NoWorld, none.Entries.Single().Reason);
            Assert.AreEqual(NpcRestoreReason.NoWorld, NpcWorlds.LoadFromJson(new NpcWorldSave().ToJson()).Entries.Single().Reason);
            using (var rig = new NpcBrainRig())
            {
                NpcWorlds.Use(rig.World);
                Assert.AreEqual(0, NpcWorlds.Save().instances.Count);
                Assert.IsTrue(NpcWorlds.Load(new NpcWorldSave()).IsValid);
                Assert.IsTrue(NpcWorlds.LoadFromJson(NpcWorlds.SaveToJson()).IsValid);
            }
        }

        [Test]
        public void A_brain_that_keeps_its_state_when_disabled_gives_it_back_when_it_is_spawned_again_and_a_save_has_it_meanwhile()
        {
            using (var rig = new NpcBrainRig())
            {
                var brain = rig.Brain(NpcBrainRig.Guard, "guard-1");
                brain.KeepStateWhenDisabled = true;
                var instance = brain.Attach(rig.Database, rig.World);
                for (var i = 0; i < 25; i++) rig.Tick();
                var path = instance.DescribeActive();

                brain.Detach();
                Assert.AreEqual(1, rig.World.PendingCount, "its state waits in the world");
                Assert.IsNull(rig.World.Find("guard-1"));
                Assert.AreEqual("guard-1", rig.World.Save().instances.Single().id, "and a save has it");

                NpcRestoreReport told = null;
                brain.Restored += (b, r) => told = r;
                var again = brain.Attach(rig.Database, rig.World);
                Assert.IsNotNull(told);
                Assert.AreEqual(path, again.DescribeActive());
                Assert.AreEqual(0, rig.World.PendingCount);
            }
        }

        [Test]
        public void A_brain_that_does_not_keep_its_state_loses_it_when_disabled_and_one_that_does_loses_it_when_the_application_quits()
        {
            using (var rig = new NpcBrainRig())
            {
                var plain = rig.Brain(NpcBrainRig.Guard, "plain");
                plain.Attach(rig.Database, rig.World);
                rig.Tick();
                plain.Detach();
                Assert.AreEqual(0, rig.World.PendingCount);

                var keeper = rig.Brain(NpcBrainRig.Guard, "keeper");
                keeper.KeepStateWhenDisabled = true;
                keeper.Attach(rig.Database, rig.World);
                rig.Tick();
                NpcWorlds.IsQuitting = true;
                try
                {
                    keeper.Detach();
                }
                finally
                {
                    NpcWorlds.IsQuitting = false;
                }
                Assert.AreEqual(0, rig.World.PendingCount, "the whole world goes: nothing is kept");
            }
        }

        [Test]
        public void A_brain_is_told_when_a_save_is_loaded_into_the_NPC_while_it_lives()
        {
            var json = SaveAGuard(out var path);
            using (var rig = new NpcBrainRig())
            {
                var brain = rig.Brain(NpcBrainRig.Guard, "guard-1");
                brain.Attach(rig.Database, rig.World);
                var told = 0;
                brain.Restored += (b, r) => told++;
                var report = NpcWorlds.LoadFromJson(json, rig.World, null, rig.Database);
                Assert.AreEqual(1, report.Restored);
                Assert.AreEqual(1, told);
                Assert.AreEqual(path, brain.Instance.DescribeActive());
                brain.Detach();
                NpcWorlds.LoadFromJson(json, rig.World, null, rig.Database);
                Assert.AreEqual(1, told, "a brain that is out of the world hears nothing");
            }
        }

        [Test]
        public void JSON_of_a_version_this_package_does_not_know_is_refused_with_a_report_and_the_world_is_left_as_it_is()
        {
            using (var rig = new NpcBrainRig())
            {
                var brain = rig.Brain(NpcBrainRig.Guard, "guard-1");
                var instance = brain.Attach(rig.Database, rig.World);
                rig.Tick();
                var path = instance.DescribeActive();
                var report = NpcWorlds.LoadFromJson("{\"version\":99,\"instances\":[{\"id\":\"guard-1\"}]}", rig.World);
                Assert.IsFalse(report.IsValid);
                Assert.AreEqual(NpcRestoreReason.UnknownVersion, report.Entries.Single().Reason);
                Assert.AreEqual(path, instance.DescribeActive());
                Assert.AreEqual(0, rig.World.PendingCount);
            }
        }
    }
}
