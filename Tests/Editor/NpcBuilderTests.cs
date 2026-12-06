using System;
using System.Linq;
using Loreman.Npc;
using NUnit.Framework;

namespace Loreman.Dialogues.Tests
{
    /// <summary>What <see cref="BrainBuilder"/> makes: the layout of a program, its keys and the structural rules.</summary>
    public class NpcBuilderTests
    {
        private static readonly NpcEventType Go = new NpcEventType("Go", new[] { new NpcParam("number", NpcValueType.Int) });

        private static string Problems(Action<BrainBuilder> brain)
        {
            var b = new BrainBuilder("broken");
            brain(b);
            var error = Assert.Throws<BrainProgramException>(() => b.Build());
            return string.Join("\n", error.Problems);
        }

        private static void Rejects(string part, Action<BrainBuilder> brain) => StringAssert.Contains(part, Problems(brain));

        [Test]
        public void A_program_is_flat_the_children_of_a_state_follow_each_other()
        {
            var b = new BrainBuilder("b");
            var work = b.Composite("Work");
            work.State("A");
            work.State("B");
            b.State("Rest");
            var program = b.Build();
            Assert.AreEqual(5, program.StateCount);
            var outer = program.State(program.FindState("Work"));
            Assert.AreEqual(2, outer.ChildCount);
            Assert.AreEqual("Work/B", program.State(outer.FirstChild + 1).Path);
            Assert.AreEqual(program.FindState("Work/A"), outer.StartChild);
            Assert.AreEqual(-1, program.FindState("Nothing"));
        }

        private static BrainProgram Keyed(bool moved, out long a, out long key, out long first, out long second)
        {
            var b = new BrainBuilder(moved ? "renamed" : "b");
            var count = b.Memory("count", 0);
            var work = b.Composite("Work");
            var level = moved ? b : work;
            var state = level.State("A");
            var other = level.State("Other");
            if (moved) work.State("Filler");
            state.To(other).On(Go).Add(count, 1);

            NpcStateBuilder Sub(string name)
            {
                var sub = b.SubBrain(name);
                sub.State("Inside");
                return sub;
            }

            Sub("One");
            Sub("Two");
            var program = b.Build();
            a = program.State(program.FindState("A")).Key;
            key = program.Variable(program.FindVariable(count.Key)).Key;
            first = program.State(program.FindState("One/Inside")).Key;
            second = program.State(program.FindState("Two/Inside")).Key;
            return program;
        }

        [Test]
        public void Keys_depend_on_ids_not_on_order_or_composites_and_differ_between_occurrences_of_a_sub_brain()
        {
            var before = Keyed(false, out var a, out var variable, out var first, out var second);
            var after = Keyed(true, out var movedA, out var movedVariable, out var movedFirst, out var movedSecond);
            Assert.AreEqual(a, movedA);
            Assert.AreEqual(variable, movedVariable);
            Assert.AreEqual(first, movedFirst);
            Assert.AreEqual(second, movedSecond);
            Assert.AreNotEqual(first, second);
            Assert.AreEqual(before.Transition(0).Key, after.Transition(0).Key);
            Assert.AreEqual(NpcKeys.KeyId("npc:state:/A"), a);
        }

        [Test]
        public void Twin_transitions_get_keys_of_their_own()
        {
            var b = new BrainBuilder("b");
            var a = b.State("A");
            var c = b.State("C");
            a.To(c).On(Go);
            a.To(c).On(Go);
            a.To(c).On(Go).Id("special");
            var program = b.Build();
            Assert.AreEqual(3, Enumerable.Range(0, 3).Select(i => program.Transition(i).Key).Distinct().Count());
        }

        [Test]
        public void States_of_one_brain_need_ids_of_their_own()
        {
            Rejects("two states with one id", b =>
            {
                b.Composite("X").State("Idle");
                b.Composite("Y").State("Idle");
            });
            var fine = new BrainBuilder("b");
            fine.Composite("X").State("Idle");
            fine.Composite("Y").State("Idle", "idle in Y");
            Assert.DoesNotThrow(() => fine.Build());
        }

        [Test]
        public void Transitions_keep_to_their_level()
        {
            Rejects("leads into another level", b => b.State("A").To(b.Composite("X").State("Deep")).On(Go));
            Rejects("leads into another level", b =>
            {
                var exit = b.ExitSuccess();
                b.SubBrain("Sub").State("A").To(exit).On(Go);
            });
            Rejects("leads into another level", b =>
            {
                var exit = b.ExitSuccess();
                var both = b.Parallel("Both");
                both.Branch("Main").State("A").To(exit).On(Go);
                both.Branch("Side").State("B");
            });
            Rejects("not a state of this brain", b => b.State("A").To(new BrainBuilder("other").State("Z")).On(Go));
        }

        [Test]
        public void A_parallel_has_two_to_four_branches_and_no_transitions_of_its_own()
        {
            Rejects("2 to 4 branches", b => b.Parallel("P").Branch("Only").State("A"));
            Rejects("no transitions between them", b =>
            {
                var p = b.Parallel("P");
                var one = p.Branch("One");
                var two = p.Branch("Two");
                one.State("A");
                two.State("B");
                one.To(two).On(Go);
            });
            Assert.Throws<InvalidOperationException>(() => new BrainBuilder("b").Parallel("P").State("A"));
        }

        [Test]
        public void Transitions_need_what_their_kind_needs()
        {
            Rejects("needs an event or a condition", b => b.State("A").To(b.State("B")));
            Rejects("cannot wait for an event", b => b.State("A").OnSuccess(b.State("B")).On(Go));
            Rejects("Only a global transition can interrupt", b => b.State("A").To(b.State("B")).On(Go).Interrupt());
            Rejects("An interrupt needs a state", b => b.Any(BrainBuilder.Back).On(Go).Interrupt());
            Rejects("Nothing leaves an exit", b => b.ExitSuccess().To(b.State("B")).On(Go));
            Rejects("waits for the exit", b => b.State("A").OnExit("x", b.State("B")));
            Rejects("which the action does not have", b => b.State("A").OnOutcome("Never", b.State("B")));
            Rejects("only a sub-brain has named exits", b => b.Exit("Fled"));
            Rejects("has no states", b => b.Composite("Empty"));
        }

        [Test]
        public void Values_must_fit()
        {
            Rejects("compares Int with Bool", b => b.State("A").To(b.State("B")).When(NpcWhen.Equal(b.Memory("n", 1), true)));
            Rejects("cannot put Bool in order", b => b.State("A").To(b.State("B")).When(NpcWhen.Less(b.Memory("f", true), true)));
            Rejects("writes to a parameter", b => b.State("A").SetMemory(b.Param("p", 1), 2));
            Rejects("needs Int, not Float", b => b.State("A").To(b.State("B")).On(Go).Set(b.Memory("n", 1), 1.5f));
            Rejects("adds to something that is no number", b => b.State("A").To(b.State("B")).On(Go).Add(b.Memory("f", true), 1));
            Rejects("an event it does not hear", b => b.State("A").To(b.State("B")).When(NpcWhen.Equal(NpcArg.Field("number"), 1)));
            Rejects("lacks the argument", b => b.State("A").Action(NpcBuiltins.Wait));
            Rejects("needs a marker, an object or a position", b => b.State("A").MoveTo(3));
            Rejects("needs Duration, not Text", b => b.State("A").Wait("long"));
        }

        [Test]
        public void A_local_variable_is_seen_only_inside_its_brain()
        {
            Rejects("cannot see the local variable", b =>
            {
                var sub = b.SubBrain("Sub");
                var own = sub.Local("own", false);
                sub.State("Inside");
                b.State("A").To(b.State("B")).When(NpcWhen.True(own));
            });
            Rejects("of another brain", b => b.State("A").To(b.State("B")).When(NpcWhen.True(new BrainBuilder("other").Memory("x", true))));
        }

        [Test]
        public void The_limits_of_the_format_hold()
        {
            Rejects("more than 4 effects", b =>
            {
                var n = b.Memory("n", 0);
                var t = b.State("A").To(b.State("B")).On(Go);
                for (var i = 0; i < 5; i++) t.Add(n, 1);
            });
            Rejects("deeper than 5", b =>
            {
                var condition = NpcWhen.True(true);
                for (var i = 0; i < 5; i++) condition = NpcWhen.Not(condition);
                b.State("A").To(b.State("B")).When(condition);
            });
            Rejects("more than 32 nodes", b => b.State("A").To(b.State("B")).When(NpcWhen.All(Enumerable.Repeat(NpcWhen.True(true), 32).ToArray())));
            Rejects("nested deeper than 6", b =>
            {
                NpcStateBuilder level = b;
                for (var i = 0; i < 6; i++) level = level.Composite("L" + i);
                level.State("Leaf");
            });
            Rejects("more than 150 states", b =>
            {
                for (var i = 0; i < 151; i++) b.State("S" + i);
            });
        }

        [Test]
        public void Every_problem_is_listed()
        {
            var problems = Problems(b =>
            {
                b.State("A").To(b.State("B"));
                b.Composite("Empty");
            });
            StringAssert.Contains("needs an event or a condition", problems);
            StringAssert.Contains("has no states", problems);
        }
    }
}
