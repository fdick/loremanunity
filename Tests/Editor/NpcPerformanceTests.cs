using System.Diagnostics;
using Loreman.Npc;
using NUnit.Framework;
using UnityEngine.TestTools.Constraints;
using Is = UnityEngine.TestTools.Constraints.Is;

namespace Loreman.Dialogues.Tests
{
    /// <summary>The cost of a tick. Allocations are asserted; times are only written to the log, because they depend on the machine.</summary>
    public class NpcPerformanceTests
    {
        [Test]
        public void A_steady_tick_allocates_nothing()
        {
            Assert.That(() => { new object().GetHashCode(); }, Is.AllocatingGCMemory(), "the measurement sees allocations");

            var crowd = new NpcCrowd(50, true, false);
            crowd.Run(5100); // pools reach their size, every path has been taken
            var visits = crowd.Visits;
            var noise = crowd.Noise;
            TestDelegate frames = () => crowd.Run(1700);

            Assert.That(frames, Is.Not.AllocatingGCMemory());
            Assert.Greater(crowd.Visits, visits, "the NPCs went on");
            Assert.AreNotEqual(0, noise + crowd.Noise);
            Assert.AreEqual(0, crowd.Complaints);
        }

        [Test]
        public void A_brain_that_keeps_failing_allocates_nothing_once_it_has_said_so()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var a = b.State("A").Wait(0f);
            a.OnSuccess(b.ExitFailure());
            b.Start(a);
            rig.Spawn(b);
            for (var i = 0; i < 10; i++) rig.Tick();
            TestDelegate frames = () =>
            {
                for (var i = 0; i < 100; i++) rig.Tick();
            };

            Assert.That(frames, Is.Not.AllocatingGCMemory());
            Assert.AreEqual(1, rig.Warnings.Count);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Five_hundred_instances_are_measured(bool rich)
        {
            const int count = 500;
            const int frames = 3400;
            var crowd = new NpcCrowd(count, rich, true);
            crowd.Run(1700);

            var watch = new Stopwatch();
            var worst = 0.0;
            var total = 0.0;
            for (var i = 0; i < frames; i++)
            {
                watch.Restart();
                crowd.Run(1);
                var ms = watch.Elapsed.TotalMilliseconds;
                total += ms;
                if (ms > worst) worst = ms;
            }
            UnityEngine.Debug.Log("Loreman NPC performance: " + count + (rich ? " rich" : " simple") + " instances, " + (total / frames).ToString("0.000") +
                                  " ms a tick on average, worst " + worst.ToString("0.000") + " ms (editor, " + UnityEngine.SystemInfo.processorType + ")");
            Assert.AreEqual(0, crowd.Complaints);
            Assert.Greater(crowd.Visits, 0);
        }
    }
}
