using System;
using Loreman.Npc;
using NUnit.Framework;

namespace Loreman.Dialogues.Tests
{
    /// <summary>The queue of events: order, who takes them, how long they stay, what they carry.</summary>
    public class NpcEventTests
    {
        private static readonly NpcEventType Go = new NpcEventType("Go");
        private static readonly NpcEventType Stop = new NpcEventType("Stop");
        private static readonly NpcEventType Later = new NpcEventType("Later", keepFor: 3);

        private static readonly NpcEventType Shot = new NpcEventType("Shot", new[]
        {
            new NpcParam("damage", NpcValueType.Int),
            new NpcParam("from", NpcValueType.Entity),
            new NpcParam("loud", NpcValueType.Bool, true),
        });

        private static BrainBuilder Line()
        {
            var b = new BrainBuilder("b");
            var a = b.Probe("A");
            var c = b.Probe("C");
            var d = b.Probe("D");
            a.To(c).On(Go);
            c.To(d).On(Stop);
            b.Start(a);
            return b;
        }

        [Test]
        public void Events_are_taken_one_by_one_in_the_order_they_came()
        {
            var rig = new NpcRig();
            var npc = rig.Start(Line());
            npc.Send(Go);
            npc.Send(Stop);
            Assert.AreEqual("xA +C xC +D", rig.Step());
        }

        [Test]
        public void An_event_nothing_takes_is_gone_at_the_end_of_the_tick()
        {
            var rig = new NpcRig();
            var npc = rig.Start(Line());
            npc.Send(Stop);
            npc.Send(Go);
            Assert.AreEqual("xA +C", rig.Step()); // Stop came first, when nothing listened for it
            Assert.AreEqual(0, npc.PendingEvents);
            Assert.AreEqual("C", rig.Step());
        }

        [Test]
        public void An_event_that_is_kept_waits_for_its_time()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var ready = b.Memory("ready", false);
            var a = b.Probe("A");
            var c = b.Probe("C");
            a.To(c).On(Later).When(NpcWhen.True(ready));
            b.Start(a);
            var npc = rig.Start(b);
            npc.Send(Later);
            rig.Tick();
            rig.Tick();
            Assert.AreEqual(1, npc.PendingEvents);
            npc.Set(ready, true);
            Assert.AreEqual("xA +C", rig.Step()); // three seconds after it was sent: its last chance
            Assert.AreEqual(0, npc.PendingEvents);

            var other = rig.Start(b);
            other.Send(Later);
            rig.Tick(4);
            Assert.AreEqual(0, other.PendingEvents);
        }

        [Test]
        public void One_transition_takes_an_event_so_one_branch_of_a_parallel_hears_it()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var both = b.Parallel("Both");
            var main = both.Branch("Main");
            var side = both.Branch("Side");
            main.Probe("M").To(main.Probe("M2")).On(Go);
            side.Probe("S").To(side.Probe("S2")).On(Go);
            var npc = rig.Start(b);
            npc.Send(Go);
            Assert.AreEqual("xM +M2 S", rig.Step());
            npc.Send(Go);
            Assert.AreEqual("xS +S2 M2", rig.Step());
        }

        [Test]
        public void What_is_sent_during_a_tick_is_heard_in_the_next()
        {
            var rig = new NpcRig();
            var npc = rig.Start(Line());
            rig.Ticking = (name, ctx) =>
            {
                if (name == "A") ctx.Instance.Send(Go);
            };
            Assert.AreEqual("A", rig.Step());
            Assert.AreEqual(1, npc.PendingEvents);
            Assert.AreEqual("xA +C", rig.Step());
        }

        [Test]
        public void Events_beyond_the_eight_transitions_of_a_tick_are_kept_for_the_next()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var count = b.Memory("count", 0);
            var a = b.State("A");
            var c = b.State("B");
            a.To(c).On(Go).Add(count, 1);
            c.To(a).On(Go).Add(count, 1);
            b.Start(a);
            var npc = rig.Start(b);
            for (var i = 0; i < 11; i++) npc.Send(Go);
            rig.Tick();
            Assert.AreEqual(8, npc.Get(count).AsInt);
            Assert.AreEqual(3, npc.PendingEvents);
            rig.Tick();
            Assert.AreEqual(11, npc.Get(count).AsInt);
        }

        [Test]
        public void A_full_queue_loses_the_oldest_event_and_says_so_once()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var total = b.Memory("total", 0);
            var a = b.State("A");
            b.Any(a).On(Shot).Reenter().Add(total, NpcArg.Field("damage"));
            var npc = rig.Start(b);
            var shot = new NpcEvent(Shot);
            for (var i = 1; i <= 18; i++) npc.Send(shot.Set("damage", i));
            Assert.AreEqual(NpcLimits.EventQueue, npc.PendingEvents);
            Assert.AreEqual(1, rig.Warnings.Count);
            rig.Tick();
            rig.Tick();
            Assert.AreEqual(18 * 19 / 2 - 1 - 2, npc.Get(total).AsInt);
        }

        [Test]
        public void The_fields_of_an_event_can_be_tested_and_put_into_memory()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var enemy = b.Memory("enemy", NpcValue.Entity(null));
            var health = b.Memory("health", 100f);
            var loud = b.Memory("loud", false);
            var calm = b.Probe("Calm");
            var fight = b.Probe("Fight");
            calm.To(fight).On(Shot).When(NpcWhen.Greater(NpcArg.Field("damage"), 10))
                .Set(enemy, NpcArg.Field("from")).Add(health, -2.5f).Set(loud, NpcArg.Field("loud"));
            b.Start(calm);
            var npc = rig.Start(b);
            var wolf = new object();

            npc.Send(new NpcEvent(Shot).Set("damage", 5).Set("from", NpcValue.Entity(wolf)));
            Assert.AreEqual("Calm", rig.Step());
            npc.Send(new NpcEvent(Shot).Set("damage", 15).Set("from", NpcValue.Entity(wolf)));
            Assert.AreEqual("xCalm +Fight", rig.Step());
            Assert.AreSame(wolf, npc.Get(enemy).AsEntity);
            Assert.AreEqual(97.5f, npc.Get(health).AsFloat);
            Assert.IsTrue(npc.Get(loud).AsBool);
        }

        [Test]
        public void An_event_the_brain_never_listens_to_is_not_queued()
        {
            var rig = new NpcRig();
            var npc = rig.Start(Line());
            Assert.IsFalse(npc.Send(Shot));
            Assert.AreEqual(0, npc.PendingEvents);
            Assert.IsTrue(npc.Send(Go));
        }

        [Test]
        public void A_broadcast_reaches_those_the_filter_lets_through()
        {
            var rig = new NpcRig();
            var program = Line().Build();
            var near = rig.World.Spawn(program, new NpcSpawn { UserData = "near" });
            var far = rig.World.Spawn(program, new NpcSpawn { UserData = "far" });
            rig.Tick();
            Assert.AreEqual(1, rig.World.Broadcast(new NpcEvent(Go), npc => Equals(npc.UserData, "near")));
            rig.Tick();
            Assert.IsTrue(near.IsActive("C"));
            Assert.IsTrue(far.IsActive("A"));
        }

        [Test]
        public void SendEvent_reaches_the_instance_the_others_an_npc_or_an_object()
        {
            var rig = new NpcRig();
            var ping = new NpcEventType("Ping", new[] { new NpcParam("number", NpcValueType.Int) });

            var listen = new BrainBuilder("listener");
            var heard = listen.Memory("heard", 0);
            listen.Any(listen.State("Idle")).On(ping).Reenter().Add(heard, NpcArg.Field("number"));
            var listener = listen.Build();

            var profile = Guid.NewGuid();
            var body = new object();

            var tell = new BrainBuilder("teller");
            var target = tell.Memory("target", NpcValue.Entity(null));
            var own = tell.Memory("own", 0);
            var self = tell.State("Self").SendEvent(ping, NpcSendTarget.Self, 1);
            var others = tell.State("Others").SendEvent(ping, NpcSendTarget.Others, 10);
            var npc = tell.State("Npc").SendEventToNpc(NpcValue.Npc(profile), ping, 100);
            var entity = tell.State("Entity").SendEventTo(target, ping, 1000);
            var lost = tell.State("Lost");
            var end = tell.State("End");
            self.OnSuccess(others);
            others.OnSuccess(npc);
            npc.OnSuccess(entity);
            entity.OnSuccess(end);
            entity.OnFailure(lost);
            tell.Any(end).On(ping).Reenter().Add(own, NpcArg.Field("number"));
            tell.Start(self);

            var first = rig.World.Spawn(listener, new NpcSpawn { NpcId = profile });
            var second = rig.World.Spawn(listener, new NpcSpawn { UserData = body });
            var teller = rig.World.Spawn(tell.Build(), new NpcSpawn().Set(target, NpcValue.Entity(body)));
            rig.Tick();
            Assert.IsTrue(teller.IsActive("End"));
            rig.Tick();

            Assert.AreEqual(110, first.Get(heard).AsInt);
            Assert.AreEqual(1010, second.Get(heard).AsInt);
            Assert.AreEqual(1, teller.Get(own).AsInt);
        }
    }
}
