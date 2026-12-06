using System;
using System.Collections.Generic;
using System.Linq;
using Loreman.Npc;
using NUnit.Framework;
using static Loreman.Dialogues.Tests.NpcCodegenFixture;

namespace Loreman.Dialogues.Tests
{
    /// <summary>
    /// How the classes of the game are put behind the declarations of a build (<see cref="NpcBinder"/>): by id and shape; what happens when a class is missing or made for another shape (one
    /// error, the states fail, the game goes on); the fallback by name and shape for a copy of a project.
    /// </summary>
    public class NpcBindingTests
    {
        private sealed class Log : INpcLog
        {
            public readonly List<string> Warnings = new List<string>();
            public readonly List<string> Errors = new List<string>();

            public void Warning(string message) => Warnings.Add(message);

            public void Error(string message, Exception exception) => Errors.Add(message);
        }

        private sealed class Doing : NpcAction
        {
            public static int Entered;

            public override NpcStatus OnEnter(NpcContext ctx)
            {
                Entered++;
                return NpcStatus.Success;
            }

            public override NpcStatus OnTick(NpcContext ctx, float dt) => NpcStatus.Success;
        }

        private sealed class Answering : NpcQuery
        {
            protected override bool TryAnswer(NpcContext ctx, out NpcValue result)
            {
                result = NpcValue.Bool(true);
                return true;
            }
        }

        private static NpcActionBinding Row(NpcActionType t, long? signature = null, Guid? id = null, string name = null, string shape = null, Func<NpcAction> factory = null) =>
            new NpcActionBinding((id ?? t.Id).ToString("D"), signature ?? t.Signature, name ?? t.Name, shape ?? NpcShape.Of(t), factory ?? (() => new Doing()), t.Name + "Action");

        private static NpcQueryBinding Row(NpcQueryType t, long? signature = null, Guid? id = null, string name = null) =>
            new NpcQueryBinding((id ?? t.Id).ToString("D"), signature ?? t.Signature, name ?? t.Name, NpcShape.Of(t), () => new Answering(), t.Name + "Query");

        private static List<NpcActionBinding> Actions(NpcBuildData d) => d.Actions.Select(a => Row(a)).ToList();

        private static List<NpcQueryBinding> Queries(NpcBuildData d) => d.Queries.Select(q => Row(q)).ToList();

        // ── by id ──

        [Test]
        public void A_class_with_the_id_and_the_shape_of_the_declaration_is_registered_and_the_NPC_runs_it()
        {
            var data = Data();
            var registry = new NpcRegistry();
            var log = new Log();
            var report = NpcBinder.Bind(registry, data.Actions, data.Queries, Actions(data), Queries(data), log);
            Assert.IsTrue(report.IsComplete);
            Assert.AreEqual(5, report.Count(NpcBindStatus.Ready));
            Assert.IsTrue(registry.TryGetAction(Sleep, out _));
            Assert.IsEmpty(log.Errors);
            Assert.IsEmpty(log.Warnings);

            Doing.Entered = 0;
            var world = new NpcWorld(registry, log);
            var beggar = data.FindNpc(new Guid("0197a000-0000-7000-8000-000000000404"));
            world.Spawn(beggar.Program, beggar.NewSpawn());
            world.Update(1);
            world.Update(6);
            Assert.Greater(Doing.Entered, 0, "the beggar says a line: the class of Say was entered");
        }

        [Test]
        public void A_declaration_without_a_class_is_told_once_at_load_and_its_states_fail_without_a_crash()
        {
            var data = Data();
            var registry = new NpcRegistry();
            var log = new Log();
            var report = NpcBinder.Bind(registry, data.Actions, data.Queries, Actions(data).Where(r => r.Id != Say).ToList(), Queries(data), log);
            Assert.IsFalse(report.IsComplete);
            var row = report.Rows.Single(r => r.Status == NpcBindStatus.Missing);
            Assert.AreEqual("Say", row.Name);
            Assert.IsNull(row.ClassName);
            Assert.AreEqual(1, log.Errors.Count);
            StringAssert.Contains("There is no class for the action Say", log.Errors[0]);

            var world = new NpcWorld(registry, log);
            var beggar = data.FindNpc(new Guid("0197a000-0000-7000-8000-000000000404"));
            var npc = world.Spawn(beggar.Program, beggar.NewSpawn());
            for (var i = 0; i < 12; i++) world.Update(i * 3);
            Assert.AreEqual(1, log.Errors.Count, "the world does not say it again for every program that uses it");
            Assert.IsFalse(npc.IsRemoved);
        }

        [Test]
        public void The_state_of_an_action_without_a_class_fails_and_the_brain_takes_the_way_it_has_for_a_failure()
        {
            var dance = new NpcActionType("Dance");
            var b = new BrainBuilder("dancer");
            var dancing = b.State("Dancing").Action(dance);
            var sulking = b.State("Sulking");
            var cheering = b.State("Cheering");
            dancing.OnFailure(sulking);
            dancing.OnSuccess(cheering);
            b.Start(dancing);
            var program = b.Build();

            var log = new Log();
            var registry = new NpcRegistry();
            var missing = NpcBinder.Bind(registry, new[] { dance }, null, new List<NpcActionBinding>(), null, log);
            Assert.AreEqual(NpcBindStatus.Missing, missing.Rows.Single().Status);
            var world = new NpcWorld(registry, log);
            var npc = world.Spawn(program);
            world.Update(0);
            world.Update(1);
            Assert.IsTrue(npc.IsActive("Sulking"), npc.DescribeActive());
            Assert.AreEqual(1, log.Errors.Count);

            // and with a class that succeeds, the other way
            var registry2 = new NpcRegistry();
            NpcBinder.Bind(registry2, new[] { dance }, null, new List<NpcActionBinding> { Row(dance) }, null, log);
            var npc2 = new NpcWorld(registry2, log).Spawn(program);
            npc2.World.Update(0);
            npc2.World.Update(1);
            Assert.IsTrue(npc2.IsActive("Cheering"), npc2.DescribeActive());
        }

        [Test]
        public void A_class_made_for_another_shape_of_the_declaration_is_refused_with_one_error()
        {
            var data = Data();
            var registry = new NpcRegistry();
            var log = new Log();
            var actions = data.Actions.Select(a => a.Id == Sleep ? Row(a, a.Signature + 1) : Row(a)).ToList();
            var report = NpcBinder.Bind(registry, data.Actions, data.Queries, actions, Queries(data), log);
            var row = report.Rows.Single(r => r.Status == NpcBindStatus.SignatureChanged);
            Assert.AreEqual("Sleep", row.Name);
            Assert.AreEqual("SleepAction", row.ClassName);
            Assert.IsFalse(row.Works);
            Assert.AreEqual(1, log.Errors.Count);
            StringAssert.Contains("another shape", log.Errors[0]);
            Assert.IsFalse(registry.TryGetAction(Sleep, out _), "its states fail");
            Assert.IsTrue(registry.TryGetAction(Say, out _));
        }

        [Test]
        public void A_build_that_does_not_say_the_shape_does_not_check_it()
        {
            var data = Data();
            var noSignature = With(data, data.Actions.Select(a => a.Id == Sleep ? Changed(a, signature: 0) : a));
            var report = NpcBinder.Bind(new NpcRegistry(), noSignature.Actions, noSignature.Queries, Actions(data), Queries(data));
            Assert.AreEqual(NpcBindStatus.Ready, report.Rows.Single(r => r.Name == "Sleep").Status);
        }

        [Test]
        public void A_class_with_no_declaration_in_the_build_is_listed_as_unused()
        {
            var data = Data();
            var extra = Row(new NpcActionType("Dance"), id: Guid.NewGuid());
            var report = NpcBinder.Bind(new NpcRegistry(), data.Actions, data.Queries, Actions(data).Concat(new[] { extra }).ToList(), Queries(data));
            var unused = report.Rows.Single(r => r.Status == NpcBindStatus.Unused);
            Assert.AreEqual("Dance", unused.Name);
            Assert.AreEqual(Guid.Empty, unused.Declaration);
            Assert.IsTrue(report.IsComplete, "a class nobody needs is no problem for the game");
        }

        [Test]
        public void The_check_makes_no_class_of_the_game_and_registers_nothing()
        {
            var data = Data();
            var made = 0;
            var actions = data.Actions.Select(a => Row(a, factory: () => { made++; return new Doing(); })).ToList();
            var report = NpcBinder.Check(data.Actions, data.Queries, actions, Queries(data));
            Assert.AreEqual(0, made);
            Assert.IsTrue(report.IsComplete);
        }

        [Test]
        public void With_no_table_every_declaration_has_no_class()
        {
            var data = Data();
            var report = NpcBinder.Check(data.Actions, data.Queries, null, null);
            Assert.AreEqual(5, report.Count(NpcBindStatus.Missing));
            Assert.IsFalse(report.IsComplete);
        }

        // ── a copy of a project ──

        [Test]
        public void A_copy_of_a_project_has_new_ids_and_its_declarations_are_found_by_name_and_shape_with_a_warning()
        {
            var original = Data();
            var copy = Copied(original);
            var registry = new NpcRegistry();
            var log = new Log();
            var report = NpcBinder.Bind(registry, copy.Actions, copy.Queries, Actions(original), Queries(original), log);
            Assert.AreEqual(5, report.Count(NpcBindStatus.Rebound));
            Assert.IsTrue(report.IsComplete);
            Assert.AreEqual(5, log.Warnings.Count);
            StringAssert.Contains("Rebind ids", log.Warnings[0]);
            Assert.IsEmpty(log.Errors);
            Assert.IsTrue(registry.TryGetAction(copy.FindAction("Sleep").Id, out _), "registered under the id the build has");
            Assert.IsFalse(registry.TryGetAction(Sleep, out _));
            Assert.IsTrue(report.Rows.All(r => r.Works));
        }

        [Test]
        public void Nothing_is_guessed_when_two_classes_would_do_or_the_shape_is_another()
        {
            var original = Data();
            var sleep = original.FindAction("Sleep");
            var copy = new NpcActionType("Sleep", sleep.Params.ToArray(), sleep.Outcomes.ToArray(), Guid.NewGuid(), 5);
            var twins = new List<NpcActionBinding> { Row(sleep, id: Guid.NewGuid()), Row(sleep, id: Guid.NewGuid()) };
            var report = NpcBinder.Bind(new NpcRegistry(), new[] { copy }, null, twins, null);
            Assert.AreEqual(NpcBindStatus.Missing, report.Rows.Single(r => r.Declaration == copy.Id).Status);

            var otherShape = new NpcActionType("Sleep", new[] { new NpcParam("hours", NpcValueType.Int) }, sleep.Outcomes.ToArray(), Guid.NewGuid(), 5);
            report = NpcBinder.Bind(new NpcRegistry(), new[] { otherShape }, null, new List<NpcActionBinding> { Row(sleep, id: Guid.NewGuid()) }, null);
            Assert.AreEqual(NpcBindStatus.Missing, report.Rows.Single(r => r.Declaration == otherShape.Id).Status);
            Assert.AreEqual(NpcBindStatus.Unused, report.Rows.Single(r => r.Declaration == Guid.Empty).Status);
        }

        [Test]
        public void A_class_that_belongs_to_another_declaration_by_id_is_not_taken_by_name()
        {
            // Sleep was renamed to Rest in Loreman, and a new action took the name Sleep: the class of the old Sleep is Rest's by id
            var original = Data();
            var sleep = original.FindAction("Sleep");
            var rest = Changed(sleep, "Rest");
            var newcomer = new NpcActionType("Sleep", sleep.Params.ToArray(), sleep.Outcomes.ToArray(), Guid.NewGuid(), 5);
            var report = NpcBinder.Bind(new NpcRegistry(), new[] { newcomer, rest }, null, new List<NpcActionBinding> { Row(sleep) }, null);
            Assert.AreEqual(NpcBindStatus.Ready, report.Rows.Single(r => r.Declaration == sleep.Id).Status);
            Assert.AreEqual(NpcBindStatus.Missing, report.Rows.Single(r => r.Declaration == newcomer.Id).Status);
        }

        // ── queries ──

        [Test]
        public void A_query_without_a_class_is_told_once_and_the_condition_that_asks_is_false()
        {
            var data = Data();
            var registry = new NpcRegistry();
            var log = new Log();
            var report = NpcBinder.Bind(registry, data.Actions, data.Queries, Actions(data), Queries(data).Where(q => q.Id != IsNight).ToList(), log);
            Assert.AreEqual(NpcBindStatus.Missing, report.Rows.Single(r => r.IsQuery && r.Name == "IsNight").Status);
            Assert.AreEqual(1, log.Errors.Count);

            var guard = data.FindNpc(new Guid("0197a000-0000-7000-8000-000000000401"));
            var world = new NpcWorld(registry, log);
            world.Spawn(guard.Program, guard.NewSpawn());
            for (var i = 0; i < 5; i++) world.Update(i);
            Assert.AreEqual(1, log.Errors.Count, "told when the code was bound, not again by the world");
        }

        [Test]
        public void A_query_class_that_cannot_be_made_is_a_failed_row_and_the_rest_is_bound()
        {
            var data = Data();
            var queries = data.Queries.Select(q => q.Id == IsNight ? new NpcQueryBinding(q.Id.ToString("D"), q.Signature, q.Name, NpcShape.Of(q), () => throw new InvalidOperationException("the game is not ready"), "IsNightQuery") : Row(q)).ToList();
            var registry = new NpcRegistry();
            var log = new Log();
            var report = NpcBinder.Bind(registry, data.Actions, data.Queries, Actions(data), queries, log);
            var failed = report.Rows.Single(r => r.Status == NpcBindStatus.Failed);
            Assert.AreEqual("IsNight", failed.Name);
            Assert.IsFalse(failed.Works);
            Assert.IsFalse(report.IsComplete);
            StringAssert.Contains("the game is not ready", failed.Message);
            Assert.AreEqual(1, log.Errors.Count);
            Assert.AreEqual(4, report.Count(NpcBindStatus.Ready), "the other four are bound");
            Assert.IsNull(registry.FindQuery(IsNight));
            Assert.IsNotNull(registry.FindQuery(data.Queries.Single(q => q.Id != IsNight).Id));

            // the check of the window makes no class of the game, so it cannot fail this way
            Assert.IsTrue(NpcBinder.Check(data.Actions, data.Queries, Actions(data), queries).IsComplete);
        }

        [Test]
        public void A_query_of_another_shape_is_refused()
        {
            var data = Data();
            var queries = data.Queries.Select(q => q.Id == IsNight ? Row(q, q.Signature + 3) : Row(q)).ToList();
            var log = new Log();
            var report = NpcBinder.Bind(new NpcRegistry(), data.Actions, data.Queries, Actions(data), queries, log);
            Assert.AreEqual(NpcBindStatus.SignatureChanged, report.Rows.Single(r => r.IsQuery && r.Name == "IsNight").Status);
            Assert.AreEqual(1, log.Errors.Count);
        }
    }
}
