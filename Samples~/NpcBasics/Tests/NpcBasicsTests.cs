using System;
using Loreman.Npc;
using NUnit.Framework;
using UnityEngine;

namespace Loreman.Dialogues.Samples.NpcBasicsExample.Tests
{
    /// <summary>Runs the brain of the sample without a scene: the world and the body are driven by hand, 0.1 s a tick.</summary>
    public class NpcBasicsTests
    {
        private sealed class Silent : INpcLog
        {
            public void Warning(string message) => Assert.Fail(message);

            public void Error(string message, Exception exception) => Assert.Fail(message + " " + exception);
        }

        private GameObject _body;
        private NpcWorld _world;
        private NpcInstance _npc;
        private TransformMover _mover;
        private double _time;

        [SetUp]
        public void SetUp()
        {
            _body = new GameObject("Npc");
            var brain = NpcBasicsBrain.Build(new NpcPosition(5, 0, 0), new NpcPosition(5, 0, 5), new NpcPosition(-5, 0, 0));
            _world = new NpcWorld(new NpcRegistry(), new Silent());
            _mover = new TransformMover(_body.transform, 5f);
            _npc = _world.Spawn(brain, new NpcSpawn { Movement = _mover });
        }

        [TearDown]
        public void TearDown() => UnityEngine.Object.DestroyImmediate(_body);

        // One tick of the game; false when the state was not reached in the given number of ticks.
        private bool RunUntil(string state, int maxTicks = 400)
        {
            for (var i = 0; i < maxTicks && !_npc.IsActive(state); i++)
            {
                _time += 0.1;
                _world.Update(_time);
                _mover.Step(0.1f);
            }
            return _npc.IsActive(state);
        }

        [Test]
        public void The_brain_builds_and_listens_to_the_alarm()
        {
            var brain = NpcBasicsBrain.Build(default, default, default);
            Assert.AreEqual("Patrol", brain.Name);
            Assert.GreaterOrEqual(brain.FindState("RunToAlarm"), 0);
        }

        [Test]
        public void The_npc_reaches_the_first_point_and_then_the_second()
        {
            Assert.IsTrue(RunUntil("WaitA"));
            Assert.AreEqual(new Vector3(5, 0, 0), _body.transform.position);
            Assert.IsTrue(RunUntil("WaitB"));
            Assert.AreEqual(new Vector3(5, 0, 5), _body.transform.position);
            Assert.IsTrue(RunUntil("WaitA"), "and it goes round again");
        }

        [Test]
        public void The_alarm_sends_it_to_the_spot_and_it_returns_to_what_it_was_doing()
        {
            Assert.IsTrue(RunUntil("WaitA"));
            _world.Send(_npc, NpcBasicsBrain.Alarm);
            Assert.IsTrue(RunUntil("RunToAlarm"));
            Assert.IsTrue(_npc.IsSuspended("WaitA"));
            Assert.IsTrue(RunUntil("LookAround"));
            Assert.AreEqual(new Vector3(-5, 0, 0), _body.transform.position);
            Assert.IsTrue(RunUntil("WaitA"), "back to the interrupted wait");
            Assert.AreEqual(0, _npc.InterruptDepth);
        }
    }
}
