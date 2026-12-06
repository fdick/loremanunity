using System;
using Loreman.Quests;

namespace Loreman.Npc
{
    // What a brain needs from the game. Everything is optional: an action whose service is missing fails, a condition that cannot be worked out is false.

    /// <summary>One movement that was asked for, as the game numbers them.</summary>
    public readonly struct MoveHandle : IEquatable<MoveHandle>
    {
        public static readonly MoveHandle None = default;

        public MoveHandle(long id) { Id = id; }

        /// <summary>0 for no movement.</summary>
        public long Id { get; }

        public bool IsNone => Id == 0;

        public bool Equals(MoveHandle other) => Id == other.Id;
        public override bool Equals(object obj) => obj is MoveHandle other && Equals(other);
        public override int GetHashCode() => Id.GetHashCode();
        public override string ToString() => IsNone ? "none" : Id.ToString();
    }

    public enum MoveState : byte
    {
        Moving = 0,
        Arrived = 1,
        Failed = 2,
    }

    public enum MoveTargetKind : byte
    {
        Marker = 0,
        Entity = 1,
        Position = 2,
    }

    /// <summary>Where to go: a marker of Loreman (the game knows where it is), an object of the game, or a point.</summary>
    public readonly struct MoveTarget
    {
        private MoveTarget(MoveTargetKind kind, Guid marker, object entity, NpcPosition position)
        {
            Kind = kind;
            Marker = marker;
            Entity = entity;
            Position = position;
        }

        public MoveTargetKind Kind { get; }

        public Guid Marker { get; }

        public object Entity { get; }

        public NpcPosition Position { get; }

        public static MoveTarget From(NpcValue value)
        {
            switch (value.Type)
            {
                case NpcValueType.Marker: return new MoveTarget(MoveTargetKind.Marker, value.AsId, null, default);
                case NpcValueType.Entity: return new MoveTarget(MoveTargetKind.Entity, default, value.AsEntity, default);
                case NpcValueType.Position: return new MoveTarget(MoveTargetKind.Position, default, null, value.AsPosition);
                default: throw new ArgumentException("A target is a marker, an object or a position, not " + value.Type + ".", nameof(value));
            }
        }
    }

    public readonly struct MoveOptions
    {
        public MoveOptions(float speed) { Speed = speed; }

        /// <summary>0: whatever is usual for this NPC.</summary>
        public float Speed { get; }
    }

    /// <summary>The body of one NPC, as the built-in actions <c>MoveTo</c> and <c>StopMoving</c> see it (<see cref="NpcInstance.Movement"/>).</summary>
    public interface IMovement
    {
        MoveHandle MoveTo(in MoveTarget target, in MoveOptions options);

        MoveState StateOf(MoveHandle handle);

        /// <summary>Stops the movement; one that is over is left alone.</summary>
        void Stop(MoveHandle handle);
    }

    public enum NpcItemOwner : byte
    {
        Npc = 0,
        Player = 1,
    }

    /// <summary>The items of NPCs and of the player. A method that cannot answer or do it returns false.</summary>
    public interface INpcInventory
    {
        bool TryGetCount(NpcInstance npc, NpcItemOwner owner, Guid itemId, out int count);

        /// <summary>All of them or none.</summary>
        bool TryGive(NpcInstance npc, NpcItemOwner owner, Guid itemId, int count);

        /// <summary>All of them or none.</summary>
        bool TryTake(NpcInstance npc, NpcItemOwner owner, Guid itemId, int count);
    }

    /// <summary>Where the quests are, for conditions. False when the quest or chain is not known.</summary>
    public interface INpcQuestStates
    {
        bool TryGetQuestState(Guid questId, out QuestState state);

        bool TryGetChainState(Guid chainId, out QuestChainState state);
    }

    /// <summary>The quest states of a <see cref="QuestJournal"/>.</summary>
    public sealed class NpcQuestJournalStates : INpcQuestStates
    {
        private readonly QuestJournal _journal;

        public NpcQuestJournalStates(QuestJournal journal)
        {
            _journal = journal ?? throw new ArgumentNullException(nameof(journal));
        }

        public bool TryGetQuestState(Guid questId, out QuestState state)
        {
            state = _journal.StateOfQuest(questId);
            return _journal.ContainsQuest(questId);
        }

        public bool TryGetChainState(Guid chainId, out QuestChainState state)
        {
            state = _journal.StateOfChain(chainId);
            return _journal.ContainsChain(chainId);
        }
    }

    /// <summary>The answer of the game to a question a condition asks. It must change nothing. One object serves every instance.</summary>
    public interface INpcQuery
    {
        /// <summary>False when it cannot be answered: then the whole condition is false.</summary>
        bool TryEvaluate(NpcContext ctx, NpcArgs args, out NpcValue result);
    }

    /// <summary>Where the core says what went wrong (it knows no console of its own).</summary>
    public interface INpcLog
    {
        void Warning(string message);

        void Error(string message, Exception exception);
    }
}
