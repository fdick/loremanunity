using System;
using System.Collections.Generic;
using Loreman.Npc;
using NUnit.Framework;
using Debug = UnityEngine.Debug;

namespace Loreman.Dialogues.Samples.NpcCrowdExample.Tests
{
    /// <summary>Runs the crowd of the sample without a scene, in steps of 1/16 s (exact in a double, so that sums of times are exact).</summary>
    public class NpcCrowdTests
    {
        private const float Step = 1f / 16;

        private sealed class Recording : INpcLog
        {
            public readonly List<string> Problems = new List<string>();

            public void Warning(string message) => Problems.Add(message);

            public void Error(string message, Exception exception) => Problems.Add(message + " " + exception);
        }

        private readonly Recording _log = new Recording();

        [TearDown]
        public void TearDown() => Assert.IsEmpty(_log.Problems, string.Join("\n", _log.Problems));

        private CrowdWorld Crowd(int count, int seed = CrowdWorld.DefaultSeed) => new CrowdWorld(count, seed, null, default, _log);

        private static void Run(CrowdWorld crowd, double seconds)
        {
            for (var i = 0; i < (int)(seconds / Step); i++) crowd.Advance(Step);
        }

        [Test]
        public void A_crowd_spawns_the_count_it_was_asked_for_and_every_npc_is_in_one_class()
        {
            var crowd = Crowd(300);
            Run(crowd, 1);
            var stats = crowd.Stats();
            Assert.AreEqual(300, crowd.World.Instances.Count);
            Assert.AreEqual(300, stats.Active + stats.Near + stats.Far + stats.Asleep);
            Assert.AreEqual("crowd-0", crowd.World.Instances[0].Id);
            Assert.AreEqual("crowd-299", crowd.World.Instances[299].Id);
        }

        [Test]
        public void The_distance_policy_puts_the_ones_near_the_viewer_in_Active_and_the_far_ones_to_sleep()
        {
            var crowd = Crowd(1000);
            Run(crowd, 2);
            var stats = crowd.Stats();
            Assert.Greater(stats.Active, 0, "some are near the viewer");
            Assert.Greater(stats.Near, 0);
            Assert.Greater(stats.Far, 0);
            Assert.Greater(stats.Asleep, 0, "the corners of the town are farther than 90 away");
            Assert.Less(stats.Active, 100, "a crowd of 1000 in a town of 190 has about 20 inside 15");
            Assert.Greater(stats.Ticked, 0);
            Assert.Less(stats.Ticked, 1000, "an update does not tick the whole crowd");

            // the viewer walks to a corner: the classes follow it
            var before = stats.Active;
            crowd.Viewer = new NpcPosition(crowd.Side / 2, 0, crowd.Side / 2);
            Run(crowd, 4); // the policy asks about everyone within LodInterval
            var moved = crowd.World.Instances[0];
            Assert.IsTrue(moved.TryGetPosition(out _));
            Assert.AreEqual(1000, crowd.Stats().Active + crowd.Stats().Near + crowd.Stats().Far + crowd.Stats().Asleep);
            Assert.Greater(before, 0);
        }

        [Test]
        public void The_npcs_walk_and_rest_and_count_their_laps()
        {
            var crowd = Crowd(200);
            Run(crowd, 60);
            Assert.Greater(crowd.Stats().Laps, 0, "a lap takes about 20 seconds");
            crowd.TryGetPosition(0, out var a);
            Run(crowd, 5);
            crowd.TryGetPosition(0, out var b);
            Assert.AreNotEqual(a, b, "an NPC that is not resting moves, also one that sleeps (its walk is timed)");
        }

        [Test]
        public void Without_the_policy_everybody_is_Active_and_with_it_again_they_spread_out()
        {
            var crowd = Crowd(500);
            Run(crowd, 2);
            crowd.UseDistancePolicy = false;
            Run(crowd, 1);
            Assert.AreEqual(500, crowd.Stats().Active);
            Assert.AreEqual(500, crowd.Stats().Ticked, "an update ticks all of them");
            crowd.UseDistancePolicy = true;
            Run(crowd, 2);
            Assert.Less(crowd.Stats().Active, 500);
        }

        [Test]
        public void A_budget_defers_the_ones_that_did_not_get_their_turn()
        {
            var crowd = Crowd(400);
            crowd.UseDistancePolicy = false;
            Run(crowd, 1);
            double fake = 0;
            crowd.World.Schedule.Clock = () => fake += 1; // each look at the clock is a millisecond: ten ticks fill 10 ms
            crowd.BudgetMilliseconds = 10;
            crowd.Advance(Step);
            var stats = crowd.Stats();
            Assert.Greater(stats.Ticked, 0);
            Assert.Less(stats.Ticked, 400);
            Assert.AreEqual(400 - stats.Ticked, stats.Deferred, "what was due and did not run is told");
        }

        [Test]
        public void A_saved_crowd_is_loaded_into_a_new_one_that_saves_the_same_text_and_goes_on_like_the_first()
        {
            var crowd = Crowd(400);
            Run(crowd, 37);
            var json = crowd.Save();
            var before = crowd.Stats(); // after the save: it ticks everybody once, which lets the ones that had arrived notice

            var loaded = CrowdWorld.Load(json, out var report, out var error, default, _log);
            Assert.IsNotNull(loaded, error);
            Assert.IsTrue(report.IsValid);
            Assert.AreEqual(400, report.Restored);
            Assert.IsFalse(report.HasResets, report.Summary());
            Assert.IsTrue(CrowdWorld.Same(json, loaded.Save()), "saved again at once, it says the same");
            Assert.AreEqual(before.Laps, loaded.Stats().Laps, "the memory came back");
            for (var i = 0; i < 400; i++)
            {
                Assert.AreEqual(crowd.World.Instances[i].DescribeActive(), loaded.World.Instances[i].DescribeActive(), "NPC " + i);
                crowd.TryGetPosition(i, out var was);
                loaded.TryGetPosition(i, out var now);
                Assert.AreEqual(was, now, "the body of NPC " + i);
            }

            Run(crowd, 20);
            Run(loaded, 20);
            Assert.AreEqual(crowd.Stats().Laps, loaded.Stats().Laps, "both went on the same way");
            Assert.IsTrue(CrowdWorld.Same(crowd.Save(), loaded.Save()));
        }

        [Test]
        public void A_text_that_is_no_save_of_a_crowd_loads_nothing_and_says_why()
        {
            foreach (var text in new[] { null, "", "not json", "{}", "{\"count\":5,\"places\":[],\"npcs\":\"{}\"}", "{\"count\":-1}" })
            {
                Assert.IsNull(CrowdWorld.Load(text, out var report, out var error, default, _log), text);
                Assert.IsNull(report);
                Assert.IsNotEmpty(error);
            }
        }

        [Test]
        public void The_cost_of_an_update_for_1000_and_500_NPCs_is_written_to_the_log()
        {
            foreach (var count in new[] { 500, 1000 })
            {
                var all = Measure(count, false);
                var lod = Measure(count, true);
                Debug.Log("Loreman NPC Crowd: " + count + " NPCs, NpcWorld.Update, mean / worst over 2000 updates (editor, " + UnityEngine.SystemInfo.processorType + "): all Active " +
                          all.mean.ToString("0.000") + " / " + all.worst.ToString("0.000") + " ms (ticked " + all.ticked + "); distance policy " + lod.mean.ToString("0.000") + " / " +
                          lod.worst.ToString("0.000") + " ms (ticked " + lod.ticked + ")");
                Assert.Greater(all.mean, 0);
            }
        }

        [Test]
        public void The_size_and_time_of_a_save_of_1000_and_2000_NPCs_are_written_to_the_log()
        {
            foreach (var count in new[] { 1000, 2000 })
            {
                var crowd = Crowd(count);
                Run(crowd, 30);
                crowd.Save(); // the first one makes the classes and the pools
                var watch = System.Diagnostics.Stopwatch.StartNew();
                var json = crowd.Save();
                var saved = watch.Elapsed.TotalMilliseconds;
                watch.Restart();
                var loaded = CrowdWorld.Load(json, out var report, out var error, default, _log);
                var loadedIn = watch.Elapsed.TotalMilliseconds;
                Assert.IsNotNull(loaded, error);
                Assert.AreEqual(count, report.Restored);
                Debug.Log("Loreman NPC Crowd: " + count + " NPCs, a save is " + (json.Length / 1024) + " KB of JSON (" + (json.Length / count) + " bytes an NPC), Save " + saved.ToString("0.0") +
                          " ms, Load (spawning the crowd included) " + loadedIn.ToString("0.0") + " ms (editor)");
            }
        }

        private (double mean, double worst, int ticked) Measure(int count, bool policy)
        {
            var crowd = Crowd(count);
            crowd.UseDistancePolicy = policy;
            Run(crowd, 30); // everything has been entered, the pools have their size
            var total = 0.0;
            var worst = 0.0;
            var ticked = 0;
            const int updates = 2000;
            for (var i = 0; i < updates; i++)
            {
                crowd.Advance(0.02f);
                var ms = crowd.LastMs;
                total += ms;
                if (ms > worst) worst = ms;
                ticked += crowd.World.LastTicked;
            }
            return (total / updates, worst, ticked / updates);
        }
    }
}
