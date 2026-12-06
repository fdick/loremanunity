using System;
using System.Collections.Generic;
using System.Text;
using Loreman.Npc;
using NUnit.Framework;

namespace Loreman.Dialogues.Tests
{
    /// <summary>A brain with every kind of state and transition, driven at random: whatever the order, the tree stays whole.</summary>
    public class NpcStressTests
    {
        private static readonly NpcEventType[] Events =
        {
            new NpcEventType("S0"), new NpcEventType("S1"), new NpcEventType("S2", keepFor: 2), new NpcEventType("S3"), new NpcEventType("S4"),
        };

        private static BrainProgram Tangle()
        {
            var b = new BrainBuilder("Tangle");
            var work = b.Composite("Work").Resume();
            var both = work.Parallel("Both");
            var main = both.Branch("Main");
            var side = both.Branch("Side").Resume();
            var m1 = main.Probe("m1");
            var m2 = main.Probe("m2").Uninterruptible();
            var inner = main.Composite("Inner");
            var i1 = inner.Probe("i1");
            var i2 = inner.Probe("i2");
            var mEnd = main.ExitSuccess();
            m1.OnSuccess(m2);
            m2.OnSuccess(inner);
            m2.OnFailure(mEnd);
            i1.OnSuccess(i2);
            i2.OnSuccess(BrainBuilder.Back);
            i1.To(mEnd).On(Events[3]);
            inner.OnFinished(m1);
            inner.Any(i2).On(Events[1]).Interrupt();
            main.Any(inner).On(Events[0]).Interrupt();
            main.Start(m1);

            var s1 = side.Probe("s1");
            var s2 = side.Probe("s2");
            s1.To(s2).On(Events[1]);
            s2.OnFinished(s1);
            side.Any(s2).On(Events[4]).Interrupt();
            s2.To(BrainBuilder.Back).On(Events[0]);

            var sub = work.SubBrain("Sub");
            var seen = sub.Local("seen", 0);
            var x = sub.Probe("x");
            var y = sub.Probe("y");
            x.OnSuccess(y).Add(seen, 1);
            y.OnSuccess(sub.Exit("Out"));
            y.OnFailure(sub.ExitFailure());
            sub.OnExit("Out", both);
            sub.To(both).On(Events[2]).Cooldown(2);
            both.OnSuccess(sub);
            both.To(sub).On(Events[2]).MaxFires(2, NpcFiresScope.Level);
            work.Start(both);

            var talk = b.Probe("talk");
            var shout = b.Probe("shout");
            var rest = b.Probe("rest");
            b.Any(talk).On(Events[2]).When(NpcWhen.Chance(0.5f)).Interrupt();
            b.Any(shout).On(Events[3]).When(NpcWhen.Chance(0.5f)).Interrupt().Force();
            talk.OnFinished(BrainBuilder.Back);
            shout.OnSuccess(BrainBuilder.Back);
            shout.OnFailure(rest);
            b.Any(rest).On(Events[4]).When(NpcWhen.Chance(0.2f));
            rest.OnSuccess(work);
            work.OnFinished(rest).Cooldown(1);
            b.Start(work);
            return b.Build();
        }

        private static string Drive(int seed)
        {
            var rig = new NpcRig((ulong)seed);
            var random = new Random(seed);
            var program = Tangle();
            var npcs = new List<NpcInstance> { rig.World.Spawn(program), rig.World.Spawn(program), rig.World.Spawn(program) };
            var history = new StringBuilder();
            string[] probes = { "m1", "m2", "i1", "i2", "s1", "s2", "x", "y", "talk", "shout", "rest" };
            for (var step = 0; step < 3000; step++)
            {
                for (var i = random.Next(3); i > 0; i--)
                {
                    var probe = probes[random.Next(probes.Length)];
                    if (random.Next(4) == 0) rig.Fail(probe);
                    else rig.Succeed(probe);
                }
                if (random.Next(3) == 0) npcs[random.Next(npcs.Count)].Send(Events[random.Next(Events.Length)]);
                if (random.Next(500) == 0) npcs[random.Next(npcs.Count)].Restart();
                if (random.Next(700) == 0)
                {
                    var gone = random.Next(npcs.Count);
                    rig.World.Remove(npcs[gone]);
                    npcs[gone] = rig.World.Spawn(program);
                }
                rig.Tick(random.NextDouble());
                history.Append(rig.Take()).Append('|');
            }
            foreach (var npc in npcs) rig.World.Remove(npc);
            history.Append(rig.Take());
            Assert.IsEmpty(rig.Errors, string.Join("\n", rig.Errors));

            // every state that was entered has been left
            var open = new Dictionary<string, int>();
            foreach (var token in history.ToString().Split(new[] { ' ', '|' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (token[0] != '+' && token[0] != '-' && token[0] != 'x') continue;
                // “x” alone is also the name of a probe: what leaves it is “xx” or “-x”
                if (token == "x") continue;
                var name = token.Substring(1);
                open.TryGetValue(name, out var count);
                open[name] = count + (token[0] == '+' ? 1 : -1);
            }
            foreach (var pair in open) Assert.AreEqual(0, pair.Value, pair.Key);
            return history.ToString();
        }

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        public void A_tangled_brain_driven_at_random_never_breaks_and_the_same_history_gives_the_same_run(int seed)
        {
            Assert.AreEqual(Drive(seed), Drive(seed));
        }
    }
}
