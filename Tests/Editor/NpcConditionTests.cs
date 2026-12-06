using System;
using System.Collections.Generic;
using Loreman.Npc;
using Loreman.Quests;
using NUnit.Framework;

namespace Loreman.Dialogues.Tests
{
    /// <summary>Conditions and memory.</summary>
    public class NpcConditionTests
    {
        /// <summary>A state that goes to “Yes” once the condition holds.</summary>
        private static bool Holds(NpcRig rig, Func<BrainBuilder, NpcWhen> condition, Action<NpcInstance> prepare = null)
        {
            var b = new BrainBuilder("b");
            var no = b.State("No");
            var yes = b.State("Yes");
            no.To(yes).When(condition(b));
            b.Start(no);
            var npc = rig.Spawn(b);
            prepare?.Invoke(npc);
            rig.Tick();
            return npc.IsActive("Yes");
        }

        [Test]
        public void Values_of_every_type_can_be_compared()
        {
            var id = Guid.NewGuid();
            Assert.IsTrue(Holds(new NpcRig(), b => NpcWhen.Equal(b.Memory("v", 3), 3)));
            Assert.IsTrue(Holds(new NpcRig(), b => NpcWhen.Less(b.Memory("v", 3), 3.5f)));
            Assert.IsTrue(Holds(new NpcRig(), b => NpcWhen.GreaterOrEqual(b.Memory("v", 3.5f), 3)));
            Assert.IsFalse(Holds(new NpcRig(), b => NpcWhen.Greater(b.Memory("v", 3), 3)));
            Assert.IsTrue(Holds(new NpcRig(), b => NpcWhen.NotEqual(b.Memory("v", "a"), "A")));
            Assert.IsTrue(Holds(new NpcRig(), b => NpcWhen.Equal(b.Memory("v", NpcValue.Quest(id)), NpcValue.Quest(id))));
            Assert.IsTrue(Holds(new NpcRig(), b => NpcWhen.LessOrEqual(b.Memory("v", NpcValue.Enum(1)), NpcValue.Enum(2))));
            Assert.IsTrue(Holds(new NpcRig(), b => NpcWhen.Equal(b.Memory("v", new NpcPosition(1, 2, 3)), new NpcPosition(1, 2, 3))));
            Assert.IsTrue(Holds(new NpcRig(), b => NpcWhen.Equal(b.Memory("v", NpcValue.Entity(null)), NpcValue.Entity(null))));
        }

        [Test]
        public void Conditions_are_joined_by_all_any_and_not()
        {
            var yes = NpcWhen.True(true);
            var no = NpcWhen.True(false);
            Assert.IsTrue(Holds(new NpcRig(), _ => NpcWhen.All(yes, yes)));
            Assert.IsFalse(Holds(new NpcRig(), _ => NpcWhen.All(yes, no)));
            Assert.IsTrue(Holds(new NpcRig(), _ => NpcWhen.Any(no, yes)));
            Assert.IsFalse(Holds(new NpcRig(), _ => NpcWhen.Any(no, no)));
            Assert.IsTrue(Holds(new NpcRig(), _ => NpcWhen.Not(no)));
            Assert.IsTrue(Holds(new NpcRig(), _ => NpcWhen.All(NpcWhen.Any(no, NpcWhen.Not(NpcWhen.All(yes, no))), yes)));
        }

        private static QuestJournal Journal(Guid chain, Guid quest) => new QuestJournal(new[]
        {
            new QuestChainData(chain, TextKey.None, TextKey.None, new[] { new QuestData(quest, TextKey.None, TextKey.None) }, new List<QuestLinkData>()),
        });

        [Test]
        public void The_state_of_a_quest_and_of_a_chain_can_be_asked()
        {
            Guid chain = Guid.NewGuid(), quest = Guid.NewGuid();
            var journal = Journal(chain, quest);
            journal.StartChain(chain);
            var rig = new NpcRig();
            rig.World.UseQuests(journal);
            Assert.IsTrue(Holds(rig, _ => NpcWhen.All(NpcWhen.Quest(quest, QuestState.Active), NpcWhen.Chain(chain, QuestChainState.Active))));
            Assert.IsFalse(Holds(rig, _ => NpcWhen.Quest(quest, QuestState.Completed)));
        }

        [Test]
        public void When_a_leaf_cannot_be_worked_out_the_whole_condition_is_false_even_under_not_and_it_is_said_once()
        {
            var unknown = Guid.NewGuid();
            var rig = new NpcRig();
            rig.World.UseQuests(Journal(Guid.NewGuid(), Guid.NewGuid()));
            var b = new BrainBuilder("b");
            var no = b.State("No");
            var yes = b.State("Yes");
            no.To(yes).When(NpcWhen.Not(NpcWhen.Quest(unknown, QuestState.Active)));
            no.To(yes).When(NpcWhen.Any(NpcWhen.True(true), NpcWhen.Quest(unknown, QuestState.Active)));
            b.Start(no);
            var program = b.Build();
            var first = rig.World.Spawn(program);
            var second = rig.World.Spawn(program);
            rig.Tick();
            rig.Tick();
            Assert.IsTrue(first.IsActive("No"));
            Assert.IsTrue(second.IsActive("No"));
            Assert.AreEqual(1, rig.Warnings.Count);
        }

        [Test]
        public void Without_anyone_to_ask_a_condition_is_false()
        {
            var rig = new NpcRig();
            Assert.IsFalse(Holds(rig, _ => NpcWhen.Not(NpcWhen.Quest(Guid.NewGuid(), QuestState.Active))));
            Assert.IsFalse(Holds(rig, _ => NpcWhen.Not(NpcWhen.ItemCount(NpcItemOwner.Player, NpcValue.Item(Guid.NewGuid()), NpcCompare.Greater, 0))));
            var nobody = new NpcQueryType("IsNight", NpcValueType.Bool);
            Assert.IsFalse(Holds(rig, _ => NpcWhen.Not(NpcWhen.Query(nobody))));
            Assert.AreEqual(1, rig.Errors.Count); // the query without an answer is told of when the brain is first spawned
        }

        [Test]
        public void A_query_is_asked_with_its_arguments_and_its_answer_compared()
        {
            var rig = new NpcRig();
            var distance = new NpcQueryType("Distance", NpcValueType.Float, new[] { new NpcParam("to", NpcValueType.Text), new NpcParam("scale", NpcValueType.Float, 2f) });
            rig.Registry.Register(distance, (ctx, args) => NpcValue.Float(args.Text(0).Length * args.Float(1)));
            Assert.IsTrue(Holds(rig, _ => NpcWhen.Query(distance, NpcCompare.Equal, 8f, "gate")));
        }

        [Test]
        public void A_query_that_cannot_answer_or_throws_makes_the_condition_false()
        {
            var rig = new NpcRig();
            var silent = new NpcQueryType("Silent", NpcValueType.Bool);
            var broken = new NpcQueryType("Broken", NpcValueType.Bool);
            rig.Registry.Register(silent, (ctx, args) => default);
            rig.Registry.Register(broken, (ctx, args) => throw new InvalidOperationException("broken"));
            Assert.IsFalse(Holds(rig, _ => NpcWhen.Not(NpcWhen.Query(silent))));
            Assert.IsFalse(Holds(rig, _ => NpcWhen.Not(NpcWhen.Query(broken))));
            Assert.AreEqual(1, rig.Errors.Count);
        }

        private sealed class Torn : INpcQuestStates
        {
            public bool TryGetQuestState(Guid questId, out QuestState state) => throw new InvalidOperationException("torn");

            public bool TryGetChainState(Guid chainId, out QuestChainState state) => throw new InvalidOperationException("torn");
        }

        [Test]
        public void Quest_states_that_throw_make_the_condition_false_and_the_brain_goes_on()
        {
            var rig = new NpcRig();
            rig.World.QuestStates = new Torn();
            var b = new BrainBuilder("b");
            var no = b.State("No");
            var yes = b.State("Yes");
            var other = b.State("Other");
            no.To(yes).When(NpcWhen.Not(NpcWhen.Quest(Guid.NewGuid(), QuestState.Active)));
            no.To(yes).When(NpcWhen.Not(NpcWhen.Chain(Guid.NewGuid(), QuestChainState.Active)));
            no.To(other).When(NpcWhen.True(true));
            b.Start(no);
            var npc = rig.Spawn(b);
            rig.Tick();
            Assert.IsTrue(npc.IsActive("Other"));
            Assert.AreEqual(2, rig.Errors.Count);
            Assert.IsTrue(rig.Errors[0].Contains("torn"));
        }

        private sealed class Bag : INpcInventory
        {
            public readonly Dictionary<(NpcItemOwner, Guid), int> Items = new Dictionary<(NpcItemOwner, Guid), int>();

            public bool TryGetCount(NpcInstance npc, NpcItemOwner owner, Guid itemId, out int count)
            {
                Items.TryGetValue((owner, itemId), out count);
                return true;
            }

            public bool TryGive(NpcInstance npc, NpcItemOwner owner, Guid itemId, int count)
            {
                Items.TryGetValue((owner, itemId), out var have);
                Items[(owner, itemId)] = have + count;
                return true;
            }

            public bool TryTake(NpcInstance npc, NpcItemOwner owner, Guid itemId, int count)
            {
                Items.TryGetValue((owner, itemId), out var have);
                if (have < count) return false;
                Items[(owner, itemId)] = have - count;
                return true;
            }
        }

        [Test]
        public void Items_are_counted_given_and_taken()
        {
            var coin = Guid.NewGuid();
            var rig = new NpcRig();
            var bag = new Bag();
            rig.World.Inventory = bag;
            var b = new BrainBuilder("b");
            var give = b.State("Give").GiveItem(coin, 3);
            var take = b.State("Take").TakeItem(coin, 1);
            var tooMuch = b.State("TooMuch").TakeItem(coin, 10);
            var rich = b.State("Rich");
            var poor = b.State("Poor");
            give.OnSuccess(take);
            take.OnSuccess(tooMuch);
            tooMuch.OnFailure(poor);
            poor.To(rich).When(NpcWhen.ItemCount(NpcItemOwner.Player, NpcValue.Item(coin), NpcCompare.Equal, 2));
            b.Start(give);
            var npc = rig.Spawn(b);
            rig.Tick();
            Assert.IsTrue(npc.IsActive("Rich"));
            Assert.AreEqual(2, bag.Items[(NpcItemOwner.Player, coin)]);
        }

        [Test]
        public void Chance_comes_from_the_generator_of_the_instance_so_a_seed_repeats_the_history()
        {
            var b = new BrainBuilder("b");
            var count = b.Memory("count", 0);
            var a = b.State("A");
            var c = b.State("B");
            a.To(c).When(NpcWhen.Chance(0.5f)).Add(count, 1);
            c.To(a).When(NpcWhen.Chance(0.5f));
            b.Start(a);
            var program = b.Build();

            string History(ulong worldSeed, ulong? seed = null)
            {
                var rig = new NpcRig(worldSeed);
                var npcs = new[] { rig.World.Spawn(program, new NpcSpawn { Seed = seed }), rig.World.Spawn(program) };
                var text = new System.Text.StringBuilder();
                for (var i = 0; i < 200; i++)
                {
                    rig.Tick();
                    foreach (var npc in npcs) text.Append(npc.IsActive("A") ? 'a' : 'b').Append(npc.Get(count).AsInt).Append(' ');
                }
                return text.ToString();
            }

            Assert.AreEqual(History(7), History(7));
            Assert.AreNotEqual(History(7), History(8));
            Assert.AreEqual(History(7, 42), History(7, 42));
            Assert.AreNotEqual(History(7), History(7, 42));
            Assert.IsFalse(Holds(new NpcRig(), _ => NpcWhen.Chance(0f)));
            Assert.IsTrue(Holds(new NpcRig(), _ => NpcWhen.Chance(1f)));
        }

        // ── memory ──

        /// <summary>A sub-brain written as a function: it counts its entries in a local variable and adds to one the caller passes in.</summary>
        private static NpcStateBuilder Counting(NpcStateBuilder level, string name, NpcVar total, bool keep, out NpcVar own)
        {
            var sub = level.SubBrain(name);
            own = sub.Local("own", 0, keep);
            var count = sub.State("Count").SetMemory(total, 0);
            var idle = sub.State("Idle");
            count.OnSuccess(idle).Add(own, 1).Add(total, 1);
            idle.OnFinished(sub.ExitSuccess());
            sub.Start(count);
            return sub;
        }

        [Test]
        public void Each_occurrence_of_a_sub_brain_has_its_own_locals_reset_on_entry_unless_kept()
        {
            var next = new NpcEventType("Next");
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var total = b.Memory("total", 0);
            var fresh = Counting(b, "Fresh", total, false, out var forgotten);
            var kept = Counting(b, "Kept", total, true, out var remembered);
            fresh.To(kept).On(next);
            kept.To(fresh).On(next);
            b.Start(fresh);
            var npc = rig.Spawn(b);
            Assert.AreNotEqual(forgotten.Key, remembered.Key);
            rig.Tick();
            Assert.AreEqual(1, npc.Get("Fresh/own").AsInt);
            Assert.AreEqual(0, npc.Get("Kept/own").AsInt);

            for (var i = 0; i < 4; i++)
            {
                npc.Send(next);
                rig.Tick();
            }
            Assert.AreEqual(1, npc.Get(forgotten).AsInt);
            Assert.AreEqual(2, npc.Get(remembered).AsInt);
        }

        [Test]
        public void The_memory_of_the_npc_stays_parameters_come_from_the_game_and_shared_memory_is_one_for_all()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var speed = b.Param("speed", 1f);
            var seen = b.Memory("seen", 0);
            var alarm = b.Shared("alarm", false);
            var idle = b.State("Idle");
            var run = b.State("Run");
            idle.To(run).When(NpcWhen.All(NpcWhen.True(alarm), NpcWhen.Greater(speed, 2f))).Add(seen, 1);
            var program = b.Build();
            var slow = rig.World.Spawn(program);
            var fast = rig.World.Spawn(program, new NpcSpawn().Set("speed", 5));

            var other = new BrainBuilder("other");
            var sharedAgain = other.Shared("alarm", false);
            other.State("Shout").SetMemory(sharedAgain, true);
            rig.Tick();
            Assert.IsFalse(fast.IsActive("Run"));
            rig.Spawn(other);
            rig.Tick();
            Assert.IsTrue(rig.World.GetShared(alarm).AsBool);
            rig.Tick();
            Assert.IsTrue(slow.IsActive("Idle"));
            Assert.IsTrue(fast.IsActive("Run"));
            Assert.IsTrue(slow.Get(alarm).AsBool);
            fast.Restart();
            rig.Tick();
            Assert.AreEqual(2, fast.Get(seen).AsInt);
            Assert.AreEqual(0, slow.Get(seen).AsInt);
        }

        [Test]
        public void A_value_of_another_type_is_refused()
        {
            var rig = new NpcRig();
            var b = new BrainBuilder("b");
            var count = b.Memory("count", 0);
            var speed = b.Memory("speed", 0f);
            b.State("Idle");
            var npc = rig.Spawn(b);
            npc.Set(speed, 3);
            Assert.AreEqual(3f, npc.Get(speed).AsFloat);
            Assert.Throws<ArgumentException>(() => npc.Set(count, 1.5f));
            Assert.Throws<ArgumentException>(() => npc.Set("nothing", 1));
        }
    }
}
