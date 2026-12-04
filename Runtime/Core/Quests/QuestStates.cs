using System;

namespace Loreman.Quests
{
    /// <summary>Where a quest is. <see cref="Completed"/>, <see cref="Failed"/> and <see cref="Cancelled"/> are final.</summary>
    public enum QuestState
    {
        /// <summary>The chain has not started, or the quests before this one are not done.</summary>
        Locked = 0,

        /// <summary>Unlocked, and waits for <see cref="IQuestActions.StartQuest"/> (a quest with a manual start).</summary>
        Available = 1,

        Active = 2,
        Completed = 3,
        Failed = 4,

        /// <summary>It will not happen: its way is closed, or its chain ended without it.</summary>
        Cancelled = 5,
    }

    public enum QuestChainState
    {
        NotStarted = 0,
        Active = 1,
        Completed = 2,
        Failed = 3,
    }

    public static class QuestStateExtensions
    {
        /// <summary>The quest is over: completed, failed or cancelled.</summary>
        public static bool IsFinal(this QuestState state) => state == QuestState.Completed || state == QuestState.Failed || state == QuestState.Cancelled;
    }

    /// <summary>A quest went from one state to another.</summary>
    public readonly struct QuestStateChange
    {
        public QuestStateChange(Guid chainId, Guid questId, QuestState previous, QuestState state)
        {
            ChainId = chainId;
            QuestId = questId;
            Previous = previous;
            State = state;
        }

        public Guid ChainId { get; }

        public Guid QuestId { get; }

        public QuestState Previous { get; }

        public QuestState State { get; }

        public override string ToString() => QuestId + ": " + Previous + " -> " + State;
    }

    /// <summary>A quest chain went from one state to another.</summary>
    public readonly struct QuestChainStateChange
    {
        public QuestChainStateChange(Guid chainId, QuestChainState previous, QuestChainState state)
        {
            ChainId = chainId;
            Previous = previous;
            State = state;
        }

        public Guid ChainId { get; }

        public QuestChainState Previous { get; }

        public QuestChainState State { get; }

        public override string ToString() => ChainId + ": " + Previous + " -> " + State;
    }
}
