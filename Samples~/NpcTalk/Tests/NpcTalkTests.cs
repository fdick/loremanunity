using System;
using System.Collections.Generic;
using Loreman.Npc;
using Loreman.Quests;
using NUnit.Framework;

namespace Loreman.Dialogues.Samples.NpcTalkExample.Tests
{
    /// <summary>Runs the villager's brain without a scene: the world and the body are driven by hand, 0.1 s a tick, and the game's events (what the adapters send) are sent by the test.</summary>
    public class NpcTalkTests
    {
        private static readonly Guid Chain = new Guid("11111111-0000-0000-0000-000000000001");
        private static readonly Guid Quest = new Guid("11111111-0000-0000-0000-000000000002");
        private static readonly Guid Dialogue = new Guid("11111111-0000-0000-0000-000000000003");
        private static readonly NpcPosition A = new NpcPosition(5, 0, 0), B = new NpcPosition(5, 0, 5);

        private sealed class Silent : INpcLog
        {
            public void Warning(string message) => Assert.Fail(message);

            public void Error(string message, Exception exception) => Assert.Fail(message + " " + exception);
        }

        // a body on a line: it goes to the point at 5 units a second, and stands still when it is stopped
        private sealed class Legs : IMovement
        {
            public NpcPosition At;
            public int Stops;
            private NpcPosition _to;
            private long _last;
            private MoveState _state = MoveState.Arrived;

            public MoveHandle MoveTo(in MoveTarget target, in MoveOptions options)
            {
                _to = target.Position;
                _state = MoveState.Moving;
                return new MoveHandle(++_last);
            }

            public MoveState StateOf(MoveHandle handle) => handle.Id == _last ? _state : MoveState.Failed;

            public void Stop(MoveHandle handle)
            {
                if (handle.Id != _last || _state != MoveState.Moving) return;
                _state = MoveState.Failed;
                Stops++;
            }

            public void Step(float dt)
            {
                if (_state != MoveState.Moving) return;
                var dx = _to.X - At.X;
                var dz = _to.Z - At.Z;
                var left = (float)Math.Sqrt(dx * dx + dz * dz);
                if (left <= 5f * dt)
                {
                    At = _to;
                    _state = MoveState.Arrived;
                    return;
                }
                At = new NpcPosition(At.X + dx / left * 5f * dt, 0, At.Z + dz / left * 5f * dt);
            }
        }

        private QuestJournal _journal;
        private NpcWorld _world;
        private NpcInstance _npc;
        private Legs _legs;
        private double _time;

        [SetUp]
        public void SetUp()
        {
            _journal = new QuestJournal(new[]
            {
                new QuestChainData(Chain, TextKey.None, TextKey.None, new[] { new QuestData(Quest, TextKey.None, TextKey.None) }, new List<QuestLinkData>()),
            });
            _world = new NpcWorld(new NpcRegistry(), new Silent());
            _world.UseQuests(_journal);
            // what NpcQuestAdapter does: a change of a quest reaches the NPCs as the event QuestChanged
            _journal.QuestChanged += change =>
            {
                var told = new NpcEvent(NpcBuiltinEvents.QuestChanged);
                told.Set(0, NpcValue.Quest(change.QuestId));
                told.Set(1, NpcValue.Enum((int)change.State));
                _world.Broadcast(told);
            };
            _legs = new Legs { At = new NpcPosition(-5, 0, 0) };
            _npc = _world.Spawn(NpcTalkBrain.Build(A, B, Chain), new NpcSpawn { Movement = _legs });
        }

        // One tick of the game; false when the state was not reached in the given number of ticks.
        private bool RunUntil(string state, int maxTicks = 600)
        {
            for (var i = 0; i < maxTicks && !_npc.IsActive(state); i++) Tick();
            return _npc.IsActive(state);
        }

        private void Tick(int times = 1)
        {
            for (var i = 0; i < times; i++)
            {
                _time += 0.1;
                _world.Update(_time);
                _legs.Step(0.1f);
            }
        }

        // what NpcDialogueAdapter does when the DialoguePlayer is done
        private void DialogueEnds(bool completed)
        {
            var ended = new NpcEvent(NpcBuiltinEvents.DialogueEnded);
            ended.Set(0, NpcValue.Dialogue(Dialogue));
            ended.Set(1, NpcValue.Bool(completed));
            _world.Broadcast(ended);
        }

        [Test]
        public void The_brain_builds_and_the_villager_patrols_between_the_points()
        {
            Assert.AreEqual("Villager", NpcTalkBrain.Build(default, default, Chain).Name);
            Assert.IsTrue(RunUntil("WaitA"));
            Assert.AreEqual(A, _legs.At);
            Assert.IsTrue(RunUntil("WaitB"));
            Assert.AreEqual(B, _legs.At);
            Assert.IsTrue(RunUntil("WaitA"), "and it goes round again");
        }

        [Test]
        public void A_talk_interrupts_the_walk_and_a_dialogue_cut_short_gives_it_back_without_a_quest()
        {
            Assert.IsTrue(RunUntil("GoToB"));
            Tick(3);
            var where = _legs.At;
            _world.Send(_npc, NpcTalkBrain.PlayerTalks);
            Assert.IsTrue(RunUntil("Talk", 5));
            Assert.IsTrue(_npc.IsSuspended("GoToB"), "the walk is put aside, not dropped");
            Assert.AreEqual(1, _legs.Stops, "the body stands");
            Tick(10);
            Assert.AreEqual(where, _legs.At, "it did not move while it talked");
            Assert.IsTrue(_npc.IsActive("Talk"), "it waits for the dialogue to end");

            DialogueEnds(false);
            Tick(2);
            Assert.IsTrue(_npc.IsActive("GoToB"), "back to the interrupted walk");
            Assert.AreEqual(0, _npc.InterruptDepth);
            Assert.AreEqual(QuestChainState.NotStarted, _journal.StateOfChain(Chain), "a talk that was cut short gives nothing");
            Assert.IsTrue(RunUntil("WaitB"));
            Assert.AreEqual(B, _legs.At, "and the walk ended where it was going");
        }

        [Test]
        public void A_dialogue_heard_to_the_end_gives_the_quest_once_and_the_villager_goes_back_to_its_rest()
        {
            Assert.IsTrue(RunUntil("WaitA"));
            _world.Send(_npc, NpcTalkBrain.PlayerTalks);
            Assert.IsTrue(RunUntil("Talk", 5));
            Assert.IsTrue(_npc.IsSuspended("WaitA"));

            DialogueEnds(true);
            Tick(3);
            Assert.AreEqual(QuestChainState.Active, _journal.StateOfChain(Chain), "the quest was given");
            Assert.AreEqual(QuestState.Active, _journal.StateOfQuest(Quest));
            Assert.IsTrue(_npc.IsActive("WaitA"));
            Assert.AreEqual(0, _npc.InterruptDepth);

            // the second talk gives nothing more (the chain is not new any more), and it still goes back
            _world.Send(_npc, NpcTalkBrain.PlayerTalks);
            Assert.IsTrue(RunUntil("Talk", 5));
            DialogueEnds(true);
            Tick(3);
            Assert.AreEqual(QuestState.Active, _journal.StateOfQuest(Quest));
            Assert.IsTrue(_npc.IsActive("WaitA"));
        }

        [Test]
        public void When_the_quest_is_done_the_villager_thanks_the_player_and_goes_back()
        {
            Assert.IsTrue(RunUntil("GoToB"));
            _world.Send(_npc, NpcTalkBrain.PlayerTalks);
            Assert.IsTrue(RunUntil("Talk", 5));
            DialogueEnds(true);
            Tick(3);
            Assert.IsTrue(_npc.IsActive("GoToB"));

            _journal.CompleteQuest(Quest);
            Assert.IsTrue(RunUntil("Thanks", 5));
            Assert.IsTrue(_npc.IsSuspended("GoToB"));
            Assert.IsTrue(RunUntil("GoToB", 60), "after two seconds it is back on its way");
            Assert.AreEqual(0, _npc.InterruptDepth);
        }

        [Test]
        public void A_dialogue_that_never_ends_does_not_hold_the_villager_for_ever()
        {
            Assert.IsTrue(RunUntil("WaitA"));
            _world.Send(_npc, NpcTalkBrain.PlayerTalks);
            Assert.IsTrue(RunUntil("Talk", 5));
            Tick((int)(NpcTalkBrain.TalkTimeout * 10) - 10);
            Assert.IsTrue(_npc.IsActive("Talk"), "not yet");
            Tick(30);
            Assert.IsFalse(_npc.IsActive("Talk"));
            Assert.AreEqual(0, _npc.InterruptDepth);
            Assert.IsTrue(_npc.IsActive("WaitA") || _npc.IsActive("GoToB"), "it is back on its patrol");
        }
    }
}
