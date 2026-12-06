using System;
using Loreman.Npc;
using NUnit.Framework;

namespace Loreman.Dialogues.Tests
{
    /// <summary>The example of the README, kept true.</summary>
    public class NpcExampleTests
    {
        private sealed class FightAction : NpcAction
        {
            public override NpcStatus OnTick(NpcContext ctx, float dt) => Args.Entity(0) == null ? NpcStatus.Failure : NpcStatus.Success;
        }

        private sealed class Legs : IMovement
        {
            public MoveHandle MoveTo(in MoveTarget target, in MoveOptions options) => new MoveHandle(1);

            public MoveState StateOf(MoveHandle handle) => MoveState.Arrived;

            public void Stop(MoveHandle handle) { }
        }

        private sealed class Silent : INpcLog
        {
            public void Warning(string message) => Assert.Fail(message);

            public void Error(string message, Exception exception) => Assert.Fail(message + " " + exception);
        }

        [Test]
        public void The_guard_of_the_readme_walks_rests_fights_when_attacked_and_goes_back()
        {
            var gateId = Guid.NewGuid();
            var wolf = new object();

            var attacked = new NpcEventType("Attacked", new[] { new NpcParam("by", NpcValueType.Entity) });
            var fightType = new NpcActionType("Fight", new[] { new NpcParam("enemy", NpcValueType.Entity) });

            var b = new BrainBuilder("Guard");
            var gate = b.Param("gate", NpcValue.Zero(NpcValueType.Marker));
            var enemy = b.Memory("enemy", NpcValue.Entity(null));
            var walk = b.State("Walk").MoveTo(gate);
            var rest = b.State("Rest").Wait(3f);
            var fight = b.State("Fight").Action(fightType, enemy);
            walk.OnSuccess(rest);
            rest.OnSuccess(walk);
            b.Any(fight).On(attacked).Interrupt().Set(enemy, NpcArg.Field("by"));
            fight.OnFinished(BrainBuilder.Back);
            b.Start(walk);
            BrainProgram guard = b.Build();

            var registry = new NpcRegistry().Register<FightAction>(fightType);
            var world = new NpcWorld(registry, new Silent());
            var npc = world.Spawn(guard, new NpcSpawn { Movement = new Legs() }.Set(gate, NpcValue.Marker(gateId)));

            world.Update(0.0);
            Assert.IsTrue(npc.IsActive("Rest"));
            world.Send(npc, new NpcEvent(attacked).Set("by", NpcValue.Entity(wolf)));
            world.Update(1.0);
            Assert.IsTrue(npc.IsActive("Fight"));
            Assert.IsTrue(npc.IsSuspended("Rest"));
            world.Update(2.0);
            Assert.IsTrue(npc.IsActive("Rest"));
            Assert.AreEqual(0, npc.InterruptDepth);
        }
    }
}
