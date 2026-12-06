using System;

namespace Loreman.Npc
{
    /// <summary>Who gets an event that an NPC sends.</summary>
    public enum NpcSendTarget : byte
    {
        /// <summary>The instance itself.</summary>
        Self = 0,

        /// <summary>Every other instance of the world.</summary>
        Others = 1,

        /// <summary>Every instance of one NPC of Loreman (<see cref="NpcInstance.NpcId"/>).</summary>
        Profile = 2,

        /// <summary>The instance a variable holds: the <see cref="NpcInstance"/> itself, or its <see cref="NpcInstance.UserData"/>.</summary>
        Entity = 3,
    }

    /// <summary>The actions every brain has without declaring them (Loreman's docs/NPC.ru.md §2.1). Every <see cref="NpcRegistry"/> holds them already.</summary>
    public static class NpcBuiltins
    {
        /// <summary>Succeeds after <c>seconds</c> of the state being active.</summary>
        public static readonly NpcActionType Wait = Declare("Wait", new NpcParam("seconds", NpcValueType.Duration));

        /// <summary>Writes <c>value</c> into <c>variable</c> and succeeds.</summary>
        public static readonly NpcActionType SetMemory = Declare("SetMemory", new NpcParam("variable", NpcValueType.None), new NpcParam("value", NpcValueType.None));

        /// <summary>Sends an event and succeeds. Its arguments depend on the event, so it is made with <see cref="NpcStateBuilder.SendEvent"/>.</summary>
        public static readonly NpcActionType SendEvent = Declare("SendEvent");

        /// <summary>Moves to a marker, object or position through <see cref="IMovement"/>: succeeds on arrival, fails when the way fails.</summary>
        public static readonly NpcActionType MoveTo = Declare("MoveTo", new NpcParam("target", NpcValueType.None), new NpcParam("speed", NpcValueType.Float, 0f));

        /// <summary>Stops the last movement <see cref="MoveTo"/> asked for.</summary>
        public static readonly NpcActionType StopMoving = Declare("StopMoving");

        public static readonly NpcActionType StartChain = Declare("StartChain", new NpcParam("chain", NpcValueType.QuestChain));
        public static readonly NpcActionType StartQuest = Declare("StartQuest", new NpcParam("quest", NpcValueType.Quest));
        public static readonly NpcActionType CompleteQuest = Declare("CompleteQuest", new NpcParam("quest", NpcValueType.Quest));
        public static readonly NpcActionType FailQuest = Declare("FailQuest", new NpcParam("quest", NpcValueType.Quest));

        public static readonly NpcActionType GiveItem = Declare("GiveItem", Items());
        public static readonly NpcActionType TakeItem = Declare("TakeItem", Items());

        private static NpcActionType Declare(string name, params NpcParam[] parameters) => new NpcActionType(name, parameters, null, NpcKeys.IdFromName("builtin", name));

        private static NpcParam[] Items() => new[]
        {
            new NpcParam("item", NpcValueType.Item),
            new NpcParam("count", NpcValueType.Int, 1),
            new NpcParam("owner", NpcValueType.Enum, NpcValue.Enum((int)NpcItemOwner.Player)),
        };

        internal static void Register(NpcRegistry registry)
        {
            registry.Register(Wait, () => new WaitAction());
            registry.Register(SetMemory, () => new SetMemoryAction());
            registry.Register(SendEvent, () => new SendEventAction());
            registry.Register(MoveTo, () => new MoveToAction());
            registry.Register(StopMoving, () => new StopMovingAction());
            registry.Register(StartChain, () => new QuestAction(QuestCall.StartChain));
            registry.Register(StartQuest, () => new QuestAction(QuestCall.StartQuest));
            registry.Register(CompleteQuest, () => new QuestAction(QuestCall.CompleteQuest));
            registry.Register(FailQuest, () => new QuestAction(QuestCall.FailQuest));
            registry.Register(GiveItem, () => new ItemAction(true));
            registry.Register(TakeItem, () => new ItemAction(false));
        }

        private abstract class Instant : NpcAction
        {
            public sealed override NpcStatus OnEnter(NpcContext ctx) => Do(ctx) ? NpcStatus.Success : NpcStatus.Failure;

            public sealed override NpcStatus OnTick(NpcContext ctx, float dt) => NpcStatus.Failure; // never runs: OnEnter has finished

            protected abstract bool Do(NpcContext ctx);
        }

        private sealed class WaitAction : NpcAction
        {
            // the sum of many frames falls a hair short of the round number it stands for
            private const double Slack = 1e-5;

            private double _elapsed;

            public override NpcStatus OnEnter(NpcContext ctx)
            {
                _elapsed = 0;
                return Status();
            }

            public override NpcStatus OnTick(NpcContext ctx, float dt)
            {
                _elapsed += dt;
                return Status();
            }

            public override float SecondsToWake(NpcContext ctx) => (float)Math.Max(0.0, Args.Float(0) - _elapsed);

            // what is left of the wait goes into a save: the time the state has been active is the same, but this is the time the action has been told about
            public override void Save(INpcStateWriter writer) => writer.Write(NpcValue.Float(_elapsed));

            public override void Load(INpcStateReader reader)
            {
                if (reader.TryReadDouble(out var elapsed) && !double.IsNaN(elapsed) && !double.IsInfinity(elapsed) && elapsed >= 0) _elapsed = elapsed;
            }

            private NpcStatus Status() => _elapsed + Slack >= Args.Float(0) ? NpcStatus.Success : NpcStatus.Running;
        }

        private sealed class SetMemoryAction : Instant
        {
            protected override bool Do(NpcContext ctx)
            {
                ctx.Instance.Write(Args.Operand(0).Index, Args.Get(1));
                return true;
            }
        }

        private sealed class SendEventAction : Instant
        {
            protected override bool Do(NpcContext ctx) => ctx.Instance.SendFrom(Args);
        }

        private sealed class MoveToAction : NpcAction
        {
            private IMovement _movement;
            private MoveHandle _handle;

            public override NpcStatus OnEnter(NpcContext ctx)
            {
                _handle = MoveHandle.None;
                _movement = ctx.Movement;
                if (_movement == null)
                {
                    ctx.World.Log.Warning("Loreman NPC " + ctx.Instance.Id + ": MoveTo needs NpcInstance.Movement, and there is none.");
                    return NpcStatus.Failure;
                }
                Go(ctx);
                return Look();
            }

            public override NpcStatus OnTick(NpcContext ctx, float dt) => Look();

            public override void OnExit(NpcContext ctx, NpcExitReason reason)
            {
                if (reason == NpcExitReason.Aborted) Halt();
                _movement = null;
            }

            public override void OnSuspend(NpcContext ctx) => Halt();

            public override void OnResume(NpcContext ctx) => Go(ctx);

            // a movement that can tell how long it will take lets an NPC that sleeps be woken when it arrives
            public override float SecondsToWake(NpcContext ctx) => _movement is INpcMovementEstimate estimate ? estimate.SecondsLeft(_handle) : float.PositiveInfinity;

            private void Go(NpcContext ctx)
            {
                _handle = _movement.MoveTo(MoveTarget.From(Args.Get(0)), new MoveOptions(Args.Float(1)));
                ctx.Instance.CurrentMove = _handle;
            }

            private NpcStatus Look()
            {
                switch (_movement.StateOf(_handle))
                {
                    case MoveState.Moving: return NpcStatus.Running;
                    case MoveState.Arrived: return NpcStatus.Success;
                    default: return NpcStatus.Failure;
                }
            }

            private void Halt()
            {
                if (_handle.IsNone) return;
                _movement.Stop(_handle);
                _handle = MoveHandle.None;
            }
        }

        private sealed class StopMovingAction : Instant
        {
            protected override bool Do(NpcContext ctx)
            {
                if (ctx.Movement == null) return false;
                if (!ctx.Instance.CurrentMove.IsNone) ctx.Movement.Stop(ctx.Instance.CurrentMove);
                ctx.Instance.CurrentMove = MoveHandle.None;
                return true;
            }
        }

        private enum QuestCall { StartChain, StartQuest, CompleteQuest, FailQuest }

        private sealed class QuestAction : Instant
        {
            private readonly QuestCall _call;

            public QuestAction(QuestCall call) { _call = call; }

            /// <summary>Failure when the call does not fit the state of the quest, as <see cref="Loreman.Quests.IQuestActions"/> says by returning false.</summary>
            protected override bool Do(NpcContext ctx)
            {
                var quests = ctx.Quests;
                if (quests == null)
                {
                    ctx.World.Log.Warning("Loreman NPC " + ctx.Instance.Id + ": " + ctx.State.Action.Name + " needs NpcWorld.Quests, and there is none.");
                    return false;
                }
                var id = Args.Id(0);
                switch (_call)
                {
                    case QuestCall.StartChain: return quests.StartChain(id);
                    case QuestCall.StartQuest: return quests.StartQuest(id);
                    case QuestCall.CompleteQuest: return quests.CompleteQuest(id);
                    default: return quests.FailQuest(id);
                }
            }
        }

        private sealed class ItemAction : Instant
        {
            private readonly bool _give;

            public ItemAction(bool give) { _give = give; }

            protected override bool Do(NpcContext ctx)
            {
                var inventory = ctx.Inventory;
                if (inventory == null)
                {
                    ctx.World.Log.Warning("Loreman NPC " + ctx.Instance.Id + ": " + ctx.State.Action.Name + " needs NpcWorld.Inventory, and there is none.");
                    return false;
                }
                var count = Args.Int(1);
                if (count <= 0) return false;
                var owner = (NpcItemOwner)Args.Int(2);
                return _give ? inventory.TryGive(ctx.Instance, owner, Args.Id(0), count) : inventory.TryTake(ctx.Instance, owner, Args.Id(0), count);
            }
        }
    }
}
