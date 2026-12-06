using System;
using System.Collections.Generic;
using Loreman.Npc;
using Loreman.Quests;

namespace Loreman.Dialogues.Tests
{
    /// <summary>
    /// Many NPCs that go on for ever, for measuring: no probes, nothing in the game's part that allocates. The rich brain goes through everything a tick can do (a parallel,
    /// a composite that resumes, interrupts, events with a payload, quest, query and time conditions, effects, instant actions, movement); the simple one is a guard that walks
    /// between two places and listens for an alarm.
    /// </summary>
    internal sealed class NpcCrowd : INpcLog
    {
        public const double Frame = 0.02;

        private static readonly NpcEventType Greet = new NpcEventType("Greet", new[] { new NpcParam("who", NpcValueType.Entity) });
        private static readonly NpcEventType Alarm = new NpcEventType("Alarm", new[] { new NpcParam("loudness", NpcValueType.Int) });
        private static readonly NpcEventType Noted = new NpcEventType("Noted", new[] { new NpcParam("count", NpcValueType.Int) });
        private static readonly NpcQueryType IsNight = new NpcQueryType("IsNight", NpcValueType.Bool);

        private readonly NpcEvent _greet = new NpcEvent(Greet);
        private readonly NpcEvent _alarm = new NpcEvent(Alarm);
        private NpcVar _visits;
        private NpcVar _noise;
        private long _frame;

        public readonly NpcWorld World;
        public int Complaints;

        public NpcCrowd(int count, bool rich, bool staggered)
        {
            Guid chain = Guid.NewGuid(), quest = Guid.NewGuid();
            var journal = new QuestJournal(new[]
            {
                new QuestChainData(chain, TextKey.None, TextKey.None, new[] { new QuestData(quest, TextKey.None, TextKey.None) }, new List<QuestLinkData>()),
            });
            journal.StartChain(chain);
            var registry = new NpcRegistry().Register(IsNight, (ctx, args) => NpcValue.Bool(false));
            World = new NpcWorld(registry, this, 1);
            World.UseQuests(journal);

            NpcVar pause = null;
            var program = rich ? Rich(quest, out pause) : Simple(out pause);
            var who = new object();
            _greet.Set("who", NpcValue.Entity(who));
            _alarm.Set("loudness", 3);
            for (var i = 0; i < count; i++)
                World.Spawn(program, new NpcSpawn { Movement = new Legs(World) }.Set(pause, 0.3f + (staggered ? i % 7 * 0.13f : 0f)));
        }

        public NpcInstance First => World.Instances[0];

        public int Visits => First.Get(_visits).AsInt;

        public int Noise => First.Get(_noise).AsInt;

        public void Run(int frames)
        {
            for (var i = 0; i < frames; i++)
            {
                _frame++;
                if (_frame % 100 == 0) Everyone(_greet);
                if (_frame % 170 == 0) Everyone(_alarm);
                World.Update(_frame * Frame);
            }
        }

        private void Everyone(NpcEvent message)
        {
            var all = World.Instances;
            for (var i = 0; i < all.Count; i++) World.Send(all[i], message);
        }

        private BrainProgram Rich(Guid quest, out NpcVar pause)
        {
            var b = new BrainBuilder("Townsman");
            pause = b.Param("pause", NpcValue.Duration(0.3f));
            _visits = b.Memory("visits", 0);
            _noise = b.Memory("noise", 0);
            var friend = b.Memory("friend", NpcValue.Entity(null));

            var duty = b.Parallel("Duty");
            var main = duty.Branch("Main");
            var patrol = main.Composite("Patrol").Resume();
            var gate = patrol.State("Gate").MoveTo(NpcValue.Marker(Guid.NewGuid()));
            var rest = patrol.State("Rest").Wait(pause);
            var well = patrol.State("Well").MoveTo(new NpcPosition(4, 0, 2), 2f);
            var count = patrol.State("Count").SetMemory(_noise, 0);
            gate.OnSuccess(rest);
            rest.OnSuccess(well);
            well.OnSuccess(count).Add(_visits, 1);
            count.OnSuccess(gate);
            patrol.Start(gate);
            patrol.To(main.State("Sleep")).When(NpcWhen.All(NpcWhen.Query(IsNight), NpcWhen.After(1f)));

            var side = duty.Branch("Eyes");
            var look = side.State("Look").Wait(0.25f);
            var note = side.State("Note").SendEvent(Noted, NpcSendTarget.Self, 1);
            look.OnSuccess(note);
            note.OnSuccess(look);
            side.Any(look).On(Noted).Reenter();
            side.Start(look);

            var chat = b.SubBrain("Chat");
            var turns = chat.Local("turns", 0);
            var listen = chat.State("Listen").Wait(0.2f);
            var answer = chat.State("Answer").Wait(0.2f);
            listen.OnSuccess(answer).Add(turns, 1);
            answer.OnSuccess(chat.ExitSuccess());
            chat.Start(listen);

            var alert = b.State("Alert").Wait(0.5f).Uninterruptible();
            b.Any(chat).On(Greet).Interrupt().Set(friend, NpcArg.Field("who"));
            chat.OnFinished(BrainBuilder.Back);
            b.Any(alert).On(Alarm).When(NpcWhen.All(NpcWhen.Quest(quest, QuestState.Active), NpcWhen.Not(NpcWhen.Chance(0f)), NpcWhen.Greater(NpcArg.Field("loudness"), 1)))
                .Add(_noise, NpcArg.Field("loudness"));
            b.Any(alert).When(NpcWhen.All(NpcWhen.Greater(_noise, 1000), NpcWhen.True(true))).Cooldown(1).MaxFires(3);
            alert.OnSuccess(duty);
            b.Start(duty);
            return b.Build();
        }

        private BrainProgram Simple(out NpcVar pause)
        {
            var b = new BrainBuilder("Guard");
            pause = b.Param("pause", NpcValue.Duration(0.3f));
            _visits = b.Memory("visits", 0);
            _noise = b.Memory("noise", 0);
            var gate = b.State("Gate").MoveTo(NpcValue.Marker(Guid.NewGuid()));
            var rest = b.State("Rest").Wait(pause);
            var well = b.State("Well").MoveTo(new NpcPosition(4, 0, 2));
            var alert = b.State("Alert").Wait(0.5f);
            gate.OnSuccess(rest);
            rest.OnSuccess(well);
            well.OnSuccess(gate).Add(_visits, 1);
            rest.To(alert).When(NpcWhen.Greater(_noise, 1000));
            b.Any(alert).On(Alarm).Add(_noise, 1);
            alert.OnSuccess(gate);
            b.Start(gate);
            return b.Build();
        }

        void INpcLog.Warning(string message) => Complaints++;

        void INpcLog.Error(string message, Exception exception) => Complaints++;

        /// <summary>A body that arrives a third of a second after it set off.</summary>
        private sealed class Legs : IMovement
        {
            private readonly NpcWorld _world;
            private long _asked;
            private double _arrives;

            public Legs(NpcWorld world) { _world = world; }

            public MoveHandle MoveTo(in MoveTarget target, in MoveOptions options)
            {
                _arrives = _world.Now + 0.33;
                return new MoveHandle(++_asked);
            }

            public MoveState StateOf(MoveHandle handle) => _world.Now >= _arrives ? MoveState.Arrived : MoveState.Moving;

            public void Stop(MoveHandle handle) { }
        }
    }
}
