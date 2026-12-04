using System;
using System.Collections.Generic;
using System.Linq;
using Loreman.Quests;
using NUnit.Framework;
using UnityEngine;

namespace Loreman.Dialogues.Tests
{
    public class QuestJournalTests
    {
        /// <summary>A chain written down in a test: quests by letter-like variables, links between them.</summary>
        private sealed class Graph
        {
            public readonly Guid Id;
            private readonly List<(Guid Id, bool Optional, QuestJoin Join, QuestStartMode Start)> _quests = new List<(Guid, bool, QuestJoin, QuestStartMode)>();
            private readonly List<(Guid From, Guid To, QuestLinkWhen When)> _links = new List<(Guid, Guid, QuestLinkWhen)>();

            public Graph(Guid? id = null)
            {
                Id = id ?? Guid.NewGuid();
            }

            public Guid Quest(bool optional = false, QuestJoin join = QuestJoin.All, bool manual = false, Guid? id = null)
            {
                var quest = id ?? Guid.NewGuid();
                _quests.Add((quest, optional, join, manual ? QuestStartMode.Manual : QuestStartMode.Auto));
                return quest;
            }

            public Graph Link(Guid from, Guid to, QuestLinkWhen when = QuestLinkWhen.Completed)
            {
                _links.Add((from, to, when));
                return this;
            }

            public Graph OnFailure(Guid from, Guid to) => Link(from, to, QuestLinkWhen.Failed);

            public QuestChainData Data()
            {
                var index = _quests.Select((q, i) => (q.Id, i)).ToDictionary(p => p.Id, p => p.i);
                return new QuestChainData(
                    Id, TextKey.None, TextKey.None, _quests.Select(q => new QuestData(q.Id, TextKey.None, TextKey.None, q.Optional, q.Join, q.Start)).ToList(),
                    _links.Select(l => new QuestLinkData(index[l.From], index[l.To], l.When)).ToList());
            }
        }

        private static QuestJournal Journal(params Graph[] graphs) => new QuestJournal(graphs.Select(g => g.Data()).ToList());

        private static QuestState[] States(QuestJournal journal, params Guid[] quests) => quests.Select(journal.StateOfQuest).ToArray();

        private const QuestState Locked = QuestState.Locked, Available = QuestState.Available, Active = QuestState.Active,
            Completed = QuestState.Completed, Failed = QuestState.Failed, Cancelled = QuestState.Cancelled;

        // ── calls that do not fit ──

        [Test]
        public void Before_a_chain_starts_everything_is_locked_and_calls_that_do_not_fit_return_false_and_change_nothing()
        {
            var g = new Graph();
            var a = g.Quest();
            var journal = Journal(g);
            var changes = 0;
            journal.QuestChanged += _ => changes++;
            journal.ChainChanged += _ => changes++;

            Assert.AreEqual(QuestChainState.NotStarted, journal.StateOfChain(g.Id));
            Assert.AreEqual(Locked, journal.StateOfQuest(a));
            Assert.IsFalse(journal.StartQuest(a));
            Assert.IsFalse(journal.CompleteQuest(a));
            Assert.IsFalse(journal.FailQuest(a));
            Assert.IsFalse(journal.FailChain(g.Id));
            journal.ResetChain(g.Id);

            var unknown = Guid.NewGuid();
            Assert.IsFalse(journal.StartChain(unknown));
            Assert.IsFalse(journal.StartChain(a), "a quest is not a chain");
            Assert.IsFalse(journal.StartQuest(unknown));
            Assert.IsFalse(journal.CompleteQuest(Guid.Empty));
            Assert.IsFalse(journal.FailQuest(unknown));
            Assert.IsFalse(journal.FailChain(unknown));
            journal.ResetChain(unknown);
            Assert.AreEqual(Locked, journal.StateOfQuest(unknown));
            Assert.AreEqual(QuestChainState.NotStarted, journal.StateOfChain(unknown));
            Assert.AreEqual(Guid.Empty, journal.ChainOf(unknown));
            Assert.AreEqual(g.Id, journal.ChainOf(a));
            Assert.AreEqual(0, changes);
        }

        // ── the graph ──

        [Test]
        public void Quests_in_a_row_unlock_one_after_another_and_the_chain_completes_with_the_last()
        {
            var g = new Graph();
            Guid a = g.Quest(), b = g.Quest(), c = g.Quest();
            g.Link(a, b).Link(b, c);
            var journal = Journal(g);

            Assert.IsTrue(journal.StartChain(g.Id));
            Assert.IsFalse(journal.StartChain(g.Id), "it is started");
            CollectionAssert.AreEqual(new[] { Active, Locked, Locked }, States(journal, a, b, c));
            Assert.IsFalse(journal.CompleteQuest(b));
            Assert.IsTrue(journal.CompleteQuest(a));
            Assert.IsFalse(journal.CompleteQuest(a));
            CollectionAssert.AreEqual(new[] { Completed, Active, Locked }, States(journal, a, b, c));
            journal.CompleteQuest(b);
            Assert.AreEqual(QuestChainState.Active, journal.StateOfChain(g.Id));
            journal.CompleteQuest(c);
            Assert.AreEqual(QuestChainState.Completed, journal.StateOfChain(g.Id));
            Assert.IsFalse(journal.FailChain(g.Id));
            Assert.IsFalse(journal.StartChain(g.Id));
        }

        [Test]
        public void A_fork_opens_parallel_quests_and_an_All_join_waits_for_every_one_of_them()
        {
            var g = new Graph();
            Guid a = g.Quest(), b = g.Quest(), c = g.Quest(), d = g.Quest();
            g.Link(a, b).Link(a, c).Link(b, d).Link(c, d);
            var journal = Journal(g);
            journal.StartChain(g.Id);
            journal.CompleteQuest(a);
            CollectionAssert.AreEqual(new[] { Active, Active, Locked }, States(journal, b, c, d));
            journal.CompleteQuest(c);
            Assert.AreEqual(Locked, journal.StateOfQuest(d));
            journal.CompleteQuest(b);
            Assert.AreEqual(Active, journal.StateOfQuest(d));
            journal.CompleteQuest(d);
            Assert.AreEqual(QuestChainState.Completed, journal.StateOfChain(g.Id));
        }

        [Test]
        public void An_Any_join_unlocks_with_the_first_satisfied_link()
        {
            var g = new Graph();
            Guid a = g.Quest(), b = g.Quest(), c = g.Quest(join: QuestJoin.Any);
            g.Link(a, c).Link(b, c);
            var journal = Journal(g);
            journal.StartChain(g.Id);
            CollectionAssert.AreEqual(new[] { Active, Active, Locked }, States(journal, a, b, c), "both entry quests are active");
            journal.CompleteQuest(b);
            Assert.AreEqual(Active, journal.StateOfQuest(c));
            journal.CompleteQuest(c);
            Assert.AreEqual(QuestChainState.Active, journal.StateOfChain(g.Id), "the other quest is not over");
            journal.CompleteQuest(a);
            Assert.AreEqual(Completed, journal.StateOfQuest(c));
            Assert.AreEqual(QuestChainState.Completed, journal.StateOfChain(g.Id));
        }

        [Test]
        public void An_Any_join_waits_while_a_link_can_still_be_satisfied_and_is_cancelled_when_all_are_dead()
        {
            var g = new Graph();
            Guid a = g.Quest(optional: true), b = g.Quest(optional: true), c = g.Quest(join: QuestJoin.Any);
            g.Link(a, c).Link(b, c);
            var journal = Journal(g);
            journal.StartChain(g.Id);
            journal.FailQuest(a);
            Assert.AreEqual(Locked, journal.StateOfQuest(c));
            journal.FailQuest(b);
            Assert.AreEqual(Cancelled, journal.StateOfQuest(c));
            Assert.AreEqual(QuestChainState.Completed, journal.StateOfChain(g.Id), "every quest that is not optional is over");
        }

        [Test]
        public void An_All_join_is_cancelled_as_soon_as_one_link_is_dead()
        {
            var g = new Graph();
            Guid a = g.Quest(optional: true), b = g.Quest(), c = g.Quest(), d = g.Quest();
            g.Link(a, c).Link(b, c).Link(c, d);
            var journal = Journal(g);
            journal.StartChain(g.Id);
            journal.FailQuest(a);
            CollectionAssert.AreEqual(new[] { Active, Cancelled, Cancelled }, States(journal, b, c, d), "and what follows it is cancelled with it");
        }

        [Test]
        public void A_quest_with_a_manual_start_waits_until_it_is_started()
        {
            var g = new Graph();
            Guid a = g.Quest(manual: true), b = g.Quest(manual: true);
            g.Link(a, b);
            var journal = Journal(g);
            journal.StartChain(g.Id);
            Assert.AreEqual(Available, journal.StateOfQuest(a));
            Assert.IsFalse(journal.CompleteQuest(a));
            Assert.IsFalse(journal.FailQuest(a));
            Assert.IsFalse(journal.StartQuest(b));
            Assert.IsTrue(journal.StartQuest(a));
            Assert.IsFalse(journal.StartQuest(a));
            journal.CompleteQuest(a);
            Assert.AreEqual(Available, journal.StateOfQuest(b));
        }

        // ── completing the chain ──

        [Test]
        public void A_chain_completes_when_every_quest_that_is_not_optional_is_over_and_the_open_optional_ones_are_cancelled()
        {
            var g = new Graph();
            Guid main = g.Quest(), active = g.Quest(optional: true), available = g.Quest(optional: true, manual: true), locked = g.Quest(optional: true);
            g.Link(active, locked);
            var journal = Journal(g);
            journal.StartChain(g.Id);
            CollectionAssert.AreEqual(new[] { Active, Active, Available, Locked }, States(journal, main, active, available, locked));
            journal.CompleteQuest(main);
            Assert.AreEqual(QuestChainState.Completed, journal.StateOfChain(g.Id));
            CollectionAssert.AreEqual(new[] { Completed, Cancelled, Cancelled, Cancelled }, States(journal, main, active, available, locked));
        }

        [Test]
        public void A_chain_of_optional_quests_only_completes_when_every_one_of_them_is_over()
        {
            var g = new Graph();
            Guid a = g.Quest(optional: true), b = g.Quest(optional: true), c = g.Quest(optional: true);
            g.Link(b, c);
            var journal = Journal(g);
            journal.StartChain(g.Id);
            Assert.AreEqual(QuestChainState.Active, journal.StateOfChain(g.Id));
            journal.CompleteQuest(a);
            journal.FailQuest(b);
            Assert.AreEqual(Cancelled, journal.StateOfQuest(c));
            Assert.AreEqual(QuestChainState.Completed, journal.StateOfChain(g.Id));
        }

        [Test]
        public void An_empty_chain_is_completed_as_it_starts()
        {
            var g = new Graph();
            var journal = Journal(g);
            var log = new List<string>();
            journal.ChainChanged += c => log.Add(c.Previous + ">" + c.State);
            Assert.IsTrue(journal.StartChain(g.Id));
            Assert.AreEqual(QuestChainState.Completed, journal.StateOfChain(g.Id));
            CollectionAssert.AreEqual(new[] { "NotStarted>Active", "Active>Completed" }, log);
        }

        // ── failing ──

        [Test]
        public void A_failed_optional_quest_never_fails_the_chain_and_closes_the_way_after_it()
        {
            var g = new Graph();
            Guid main = g.Quest(), side = g.Quest(optional: true), after = g.Quest(optional: true);
            g.Link(side, after);
            var journal = Journal(g);
            journal.StartChain(g.Id);
            Assert.IsTrue(journal.FailQuest(side));
            Assert.AreEqual(QuestChainState.Active, journal.StateOfChain(g.Id));
            CollectionAssert.AreEqual(new[] { Active, Failed, Cancelled }, States(journal, main, side, after));
        }

        [Test]
        public void A_quest_that_fails_without_a_failure_link_fails_the_chain_and_cancels_what_is_not_over()
        {
            var g = new Graph();
            Guid a = g.Quest(), b = g.Quest(), c = g.Quest(optional: true, manual: true), d = g.Quest(), done = g.Quest();
            g.Link(a, b).Link(d, c);
            var journal = Journal(g);
            journal.StartChain(g.Id);
            journal.CompleteQuest(done);
            Assert.IsTrue(journal.FailQuest(a));
            Assert.AreEqual(QuestChainState.Failed, journal.StateOfChain(g.Id));
            CollectionAssert.AreEqual(new[] { Failed, Cancelled, Cancelled, Cancelled, Completed }, States(journal, a, b, c, d, done));
            Assert.IsFalse(journal.CompleteQuest(d));
        }

        [Test]
        public void A_handled_failure_goes_down_the_failure_branch_and_cancels_the_success_branch()
        {
            var g = new Graph();
            Guid a = g.Quest(), success = g.Quest(), further = g.Quest(), apology = g.Quest();
            g.Link(a, success).Link(success, further).OnFailure(a, apology);
            var journal = Journal(g);
            journal.StartChain(g.Id);
            journal.FailQuest(a);
            Assert.AreEqual(QuestChainState.Active, journal.StateOfChain(g.Id));
            CollectionAssert.AreEqual(new[] { Failed, Cancelled, Cancelled, Active }, States(journal, a, success, further, apology));
            journal.CompleteQuest(apology);
            Assert.AreEqual(QuestChainState.Completed, journal.StateOfChain(g.Id));
        }

        [Test]
        public void A_completed_quest_cancels_its_failure_branch()
        {
            var g = new Graph();
            Guid a = g.Quest(), pay = g.Quest(), apology = g.Quest(), both = g.Quest(join: QuestJoin.Any);
            g.Link(a, pay).OnFailure(a, apology).Link(pay, both).Link(apology, both);
            var journal = Journal(g);
            journal.StartChain(g.Id);
            journal.CompleteQuest(a);
            CollectionAssert.AreEqual(new[] { Active, Cancelled, Locked }, States(journal, pay, apology, both));
            journal.CompleteQuest(pay);
            Assert.AreEqual(Active, journal.StateOfQuest(both), "one way of the two is enough");
        }

        [Test]
        public void A_chain_can_be_failed_by_hand()
        {
            var g = new Graph();
            Guid a = g.Quest(), b = g.Quest();
            g.Link(a, b);
            var journal = Journal(g);
            journal.StartChain(g.Id);
            Assert.IsTrue(journal.FailChain(g.Id));
            Assert.IsFalse(journal.FailChain(g.Id));
            Assert.AreEqual(QuestChainState.Failed, journal.StateOfChain(g.Id));
            CollectionAssert.AreEqual(new[] { Cancelled, Cancelled }, States(journal, a, b));
        }

        [Test]
        public void Resetting_a_chain_locks_every_quest_and_the_chain_can_start_again()
        {
            var g = new Graph();
            Guid a = g.Quest(), b = g.Quest();
            g.Link(a, b);
            var other = new Graph();
            var c = other.Quest();
            var journal = Journal(g, other);
            journal.StartChain(g.Id);
            journal.StartChain(other.Id);
            journal.CompleteQuest(a);
            journal.CompleteQuest(b);
            var log = new List<string>();
            journal.QuestChanged += q => log.Add(q.Previous + ">" + q.State);
            journal.ChainChanged += x => log.Add("chain " + x.Previous + ">" + x.State);

            journal.ResetChain(g.Id);
            Assert.AreEqual(QuestChainState.NotStarted, journal.StateOfChain(g.Id));
            CollectionAssert.AreEqual(new[] { Locked, Locked }, States(journal, a, b));
            CollectionAssert.AreEqual(new[] { "Completed>Locked", "Completed>Locked", "chain Completed>NotStarted" }, log);
            Assert.AreEqual(Active, journal.StateOfQuest(c), "the other chain is left alone");
            Assert.IsTrue(journal.StartChain(g.Id));
            Assert.AreEqual(Active, journal.StateOfQuest(a));
        }

        // ── events ──

        [Test]
        public void Events_come_in_the_order_of_the_changes_with_the_chain_after_its_quests()
        {
            var g = new Graph();
            Guid a = g.Quest(), side = g.Quest(optional: true);
            var journal = Journal(g);
            var log = new List<string>();
            string Name(Guid id) => id == a ? "a" : "side";
            journal.QuestChanged += q =>
            {
                Assert.AreEqual(g.Id, q.ChainId);
                log.Add(Name(q.QuestId) + " " + q.State);
            };
            journal.ChainChanged += x => log.Add("chain " + x.State);
            journal.StartChain(g.Id);
            journal.CompleteQuest(a);
            CollectionAssert.AreEqual(new[] { "chain Active", "a Active", "side Active", "a Completed", "side Cancelled", "chain Completed" }, log);
        }

        [Test]
        public void A_handler_may_act_on_the_journal_and_the_events_do_not_nest()
        {
            var g = new Graph();
            Guid a = g.Quest(), b = g.Quest(), side = g.Quest(optional: true);
            g.Link(a, b);
            var journal = Journal(g);
            var log = new List<string>();
            var depth = 0;
            journal.QuestChanged += q =>
            {
                Assert.AreEqual(0, depth, "an event is not raised inside another one");
                depth++;
                if (q.State == Active && q.QuestId != side)
                {
                    Assert.IsTrue(journal.CompleteQuest(q.QuestId), "completed from inside its own event");
                    Assert.AreEqual(Completed, journal.StateOfQuest(q.QuestId), "at once");
                }
                log.Add((q.QuestId == a ? "a " : q.QuestId == b ? "b " : "side ") + q.State);
                depth--;
            };
            journal.ChainChanged += x => log.Add("chain " + x.State);

            journal.StartChain(g.Id);

            Assert.AreEqual(QuestChainState.Completed, journal.StateOfChain(g.Id));
            CollectionAssert.AreEqual(new[] { "chain Active", "a Active", "side Active", "a Completed", "b Active", "b Completed", "side Cancelled", "chain Completed" }, log);
        }

        [Test]
        public void A_handler_may_start_the_next_chain_or_the_same_one_again()
        {
            var first = new Graph();
            var a = first.Quest();
            var second = new Graph();
            var b = second.Quest();
            var journal = Journal(first, second);
            var rounds = 0;
            journal.ChainChanged += x =>
            {
                if (x.State != QuestChainState.Completed || x.ChainId != first.Id) return;
                journal.StartChain(second.Id);
                if (rounds++ == 0)
                {
                    journal.ResetChain(first.Id);
                    journal.StartChain(first.Id);
                }
            };
            journal.StartChain(first.Id);
            journal.CompleteQuest(a);
            Assert.AreEqual(Active, journal.StateOfQuest(a));
            Assert.AreEqual(Active, journal.StateOfQuest(b));
        }

        [Test]
        public void Handlers_that_undo_each_other_for_ever_are_stopped_with_an_error_and_the_journal_goes_on()
        {
            var g = new Graph();
            var a = g.Quest();
            var journal = Journal(g);
            var loop = true;
            journal.ChainChanged += x =>
            {
                if (!loop) return;
                if (x.State == QuestChainState.Active) journal.ResetChain(g.Id);
                else if (x.State == QuestChainState.NotStarted) journal.StartChain(g.Id);
            };
            Assert.Throws<InvalidOperationException>(() => journal.StartChain(g.Id));
            loop = false;
            journal.ResetChain(g.Id);
            Assert.IsTrue(journal.StartChain(g.Id));
            Assert.AreEqual(Active, journal.StateOfQuest(a));
        }

        [Test]
        public void A_handler_that_throws_does_not_keep_the_others_from_hearing_and_its_error_is_not_swallowed()
        {
            var g = new Graph();
            var a = g.Quest();
            var journal = Journal(g);
            var heard = new List<QuestState>();
            journal.QuestChanged += _ => throw new InvalidOperationException("boom");
            journal.QuestChanged += q => heard.Add(q.State);
            var error = Assert.Throws<InvalidOperationException>(() => journal.StartChain(g.Id));
            Assert.AreEqual("boom", error.Message);
            Assert.AreEqual(Active, journal.StateOfQuest(a));
            CollectionAssert.AreEqual(new[] { Active }, heard);
            Assert.Throws<InvalidOperationException>(() => journal.CompleteQuest(a));
            CollectionAssert.AreEqual(new[] { Active, Completed }, heard);
        }

        // ── save and load ──

        private static (Graph Graph, Guid A, Guid B, Guid C, Guid D, Guid E) Story(Guid chain)
        {
            var g = new Graph(chain);
            Guid a = g.Quest(id: Id(1)), b = g.Quest(id: Id(2)), c = g.Quest(manual: true, id: Id(3)), d = g.Quest(id: Id(4)), e = g.Quest(id: Id(5));
            g.Link(a, b).Link(a, c).Link(b, d).Link(c, d).OnFailure(a, e);
            return (g, a, b, c, d, e);
        }

        private static Guid Id(int n) => new Guid("00000000-0000-4000-8000-" + n.ToString("D12"));

        [Test]
        public void A_save_brings_back_the_same_state_through_json_and_says_nothing_but_that_it_was_restored()
        {
            var story = Story(Id(100));
            var ended = new Graph();
            Guid x = ended.Quest(), y = ended.Quest(optional: true);
            var untouched = new Graph();
            untouched.Quest();
            var journal = Journal(story.Graph, ended, untouched);
            journal.StartChain(story.Graph.Id);
            journal.CompleteQuest(story.A);
            journal.StartQuest(story.C);
            journal.StartChain(ended.Id);
            journal.CompleteQuest(x);

            var save = journal.Save();
            Assert.AreEqual(2, save.chains.Count, "a chain that is not started is not saved");
            var json = JsonUtility.ToJson(save);

            var loaded = Journal(story.Graph, ended, untouched);
            loaded.StartChain(untouched.Id); // a load replaces the whole state
            var log = new List<string>();
            loaded.Restored += () => log.Add("restored");
            loaded.QuestChanged += q => log.Add("quest " + q);
            loaded.ChainChanged += c => log.Add("chain " + c);
            loaded.Load(JsonUtility.FromJson<QuestSave>(json));

            CollectionAssert.AreEqual(new[] { "restored" }, log);
            CollectionAssert.AreEqual(new[] { Completed, Active, Active, Locked, Cancelled }, States(loaded, story.A, story.B, story.C, story.D, story.E));
            Assert.AreEqual(QuestChainState.Active, loaded.StateOfChain(story.Graph.Id));
            Assert.AreEqual(QuestChainState.Completed, loaded.StateOfChain(ended.Id));
            CollectionAssert.AreEqual(new[] { Completed, Cancelled }, States(loaded, x, y));
            Assert.AreEqual(QuestChainState.NotStarted, loaded.StateOfChain(untouched.Id));
            Assert.AreEqual(JsonUtility.ToJson(save), JsonUtility.ToJson(loaded.Save()));
        }

        [Test]
        public void A_failed_chain_and_an_available_quest_survive_a_save()
        {
            var g = new Graph();
            Guid a = g.Quest(), b = g.Quest(manual: true);
            var failed = new Graph();
            var x = failed.Quest();
            var journal = Journal(g, failed);
            journal.StartChain(g.Id);
            journal.StartChain(failed.Id);
            journal.FailQuest(x);
            var loaded = Journal(g, failed);
            loaded.Load(journal.Save());
            CollectionAssert.AreEqual(new[] { Active, Available, Failed }, States(loaded, a, b, x));
            Assert.AreEqual(QuestChainState.Failed, loaded.StateOfChain(failed.Id));
        }

        [Test]
        public void A_running_chain_of_an_older_build_is_worked_out_again_over_the_links_as_they_are_now()
        {
            var old = Story(Id(100));
            var journal = Journal(old.Graph);
            journal.StartChain(old.Graph.Id);
            journal.CompleteQuest(old.A);
            journal.CompleteQuest(old.B); // C is still available
            var save = journal.Save();

            // the new build: A leads to a new quest N too, and N to a new W; C starts by itself; D follows B alone; E is gone
            var g = new Graph(old.Graph.Id);
            Guid a = g.Quest(id: old.A), n = g.Quest(id: Id(9)), b = g.Quest(id: old.B), c = g.Quest(id: old.C), d = g.Quest(id: old.D), w = g.Quest(id: Id(10));
            g.Link(a, n).Link(a, b).Link(a, c).Link(b, d).Link(n, w);
            var now = Journal(g);
            var log = new List<string>();
            var names = new Dictionary<Guid, string> { [a] = "a", [n] = "n", [b] = "b", [c] = "c", [d] = "d", [w] = "w" };
            now.Restored += () => log.Add("restored");
            now.QuestChanged += q => log.Add(names[q.QuestId] + " " + q.Previous + ">" + q.State);
            now.ChainChanged += x => log.Add("chain " + x.State);
            now.Load(save);

            CollectionAssert.AreEqual(new[] { Completed, Active, Completed, Active, Active, Locked }, States(now, a, n, b, c, d, w));
            CollectionAssert.AreEquivalent(new[] { "restored", "n Locked>Active", "c Available>Active", "d Locked>Active" }, log);
            Assert.AreEqual("restored", log[0]);
        }

        [Test]
        public void An_active_quest_goes_back_to_locked_when_a_new_quest_now_leads_to_it_and_a_manual_one_that_was_started_stays_active()
        {
            var old = new Graph(Id(100));
            Guid a = old.Quest(id: Id(1)), b = old.Quest(id: Id(2));
            var journal = Journal(old);
            journal.StartChain(old.Id);
            var save = journal.Save();

            var g = new Graph(old.Id);
            g.Quest(id: a, manual: true); // it was active: it stays so
            var before = g.Quest(id: Id(3));
            g.Quest(id: b);
            g.Link(before, b);
            var now = Journal(g);
            now.Load(save);
            CollectionAssert.AreEqual(new[] { Active, Active, Locked }, States(now, a, before, b));
        }

        [Test]
        public void A_running_chain_completes_on_load_when_the_new_build_leaves_nothing_to_do_and_says_so()
        {
            var old = new Graph(Id(100));
            Guid a = old.Quest(id: Id(1)), b = old.Quest(id: Id(2));
            old.Link(a, b);
            var journal = Journal(old);
            journal.StartChain(old.Id);
            journal.CompleteQuest(a);

            var g = new Graph(old.Id);
            g.Quest(id: a);
            var extra = g.Quest(optional: true, id: Id(3));
            var now = Journal(g);
            var chains = new List<string>();
            now.ChainChanged += x => chains.Add(x.Previous + ">" + x.State);
            now.Load(journal.Save());
            Assert.AreEqual(QuestChainState.Completed, now.StateOfChain(g.Id));
            Assert.AreEqual(Cancelled, now.StateOfQuest(extra));
            CollectionAssert.AreEqual(new[] { "Active>Completed" }, chains);
        }

        [Test]
        public void A_failure_that_the_new_build_no_longer_handles_fails_the_running_chain()
        {
            var old = new Graph(Id(100));
            Guid a = old.Quest(id: Id(1)), apology = old.Quest(id: Id(2));
            old.OnFailure(a, apology);
            var journal = Journal(old);
            journal.StartChain(old.Id);
            journal.FailQuest(a);

            var g = new Graph(old.Id);
            g.Quest(id: a);
            g.Quest(id: apology);
            var now = Journal(g);
            now.Load(journal.Save());
            Assert.AreEqual(QuestChainState.Failed, now.StateOfChain(g.Id));
            CollectionAssert.AreEqual(new[] { Failed, Cancelled }, States(now, a, apology));
        }

        [Test]
        public void A_chain_that_had_ended_stays_ended_and_what_was_added_to_it_is_cancelled()
        {
            var old = new Graph(Id(100));
            var a = old.Quest(id: Id(1));
            var journal = Journal(old);
            journal.StartChain(old.Id);
            journal.CompleteQuest(a);

            var g = new Graph(old.Id);
            g.Quest(id: a);
            var added = g.Quest(id: Id(2));
            g.Link(a, added);
            var now = Journal(g);
            now.Load(journal.Save());
            Assert.AreEqual(QuestChainState.Completed, now.StateOfChain(g.Id));
            CollectionAssert.AreEqual(new[] { Completed, Cancelled }, States(now, a, added));
        }

        [Test]
        public void What_the_build_no_longer_knows_is_ignored_and_so_is_nonsense_in_a_save()
        {
            var g = new Graph();
            var a = g.Quest();
            var journal = Journal(g);
            var save = new QuestSave
            {
                chains = new List<QuestChainSave>
                {
                    new QuestChainSave { id = Guid.NewGuid().ToString("D"), state = QuestChainState.Active, quests = { new QuestEntrySave { id = a.ToString("D"), state = Completed } } },
                    new QuestChainSave { id = "garbage", state = QuestChainState.Active },
                    null,
                    new QuestChainSave { id = g.Id.ToString("D"), state = (QuestChainState)42 },
                },
            };
            journal.StartChain(g.Id);
            journal.Load(save);
            Assert.AreEqual(QuestChainState.NotStarted, journal.StateOfChain(g.Id));
            Assert.AreEqual(Locked, journal.StateOfQuest(a));

            journal.Load(new QuestSave
            {
                chains = new List<QuestChainSave>
                {
                    new QuestChainSave
                    {
                        id = g.Id.ToString("D"), state = QuestChainState.Active,
                        quests = new List<QuestEntrySave> { new QuestEntrySave { id = Guid.NewGuid().ToString("D"), state = Completed }, new QuestEntrySave { id = a.ToString("D"), state = (QuestState)42 }, null },
                    },
                },
            });
            Assert.AreEqual(Active, journal.StateOfQuest(a));
            journal.Load(new QuestSave { chains = null });
            Assert.AreEqual(QuestChainState.NotStarted, journal.StateOfChain(g.Id));
            Assert.Throws<ArgumentNullException>(() => journal.Load(null));
        }

        [Test]
        public void A_handler_of_a_loaded_save_may_act_on_the_journal()
        {
            var g = new Graph();
            Guid a = g.Quest(), b = g.Quest();
            g.Link(a, b);
            var journal = Journal(g);
            journal.StartChain(g.Id);
            var save = journal.Save();
            journal.ResetChain(g.Id);
            journal.Restored += () => journal.CompleteQuest(a);
            journal.Load(save);
            CollectionAssert.AreEqual(new[] { Completed, Active }, States(journal, a, b));
        }

        // ── the data ──

        [Test]
        public void A_chain_with_a_cycle_or_a_link_to_nowhere_is_refused_and_the_order_of_the_quests_does_not_matter()
        {
            var cycle = new Graph();
            Guid a = cycle.Quest(), b = cycle.Quest();
            cycle.Link(a, b).Link(b, a);
            Assert.Throws<ArgumentException>(() => Journal(cycle));
            Assert.Throws<ArgumentException>(() => new QuestJournal(new[]
            {
                new QuestChainData(Guid.NewGuid(), TextKey.None, TextKey.None, new QuestData[0], new[] { new QuestLinkData(0, 1) }),
            }));

            var backwards = new Graph();
            Guid last = backwards.Quest(), middle = backwards.Quest(), first = backwards.Quest(optional: true);
            backwards.Link(first, middle).Link(middle, last);
            var journal = Journal(backwards);
            journal.StartChain(backwards.Id);
            journal.FailQuest(first);
            CollectionAssert.AreEqual(new[] { Failed, Cancelled, Cancelled }, States(journal, first, middle, last));
            Assert.AreEqual(QuestChainState.Completed, journal.StateOfChain(backwards.Id));
        }
    }
}
