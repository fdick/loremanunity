using System;
using UnityEngine;

namespace Loreman.Quests
{
    /// <summary>What a trigger does with the quests (the calls of <see cref="IQuestActions"/>).</summary>
    public enum QuestAction
    {
        StartChain = 0,
        StartQuest = 1,
        Complete = 2,
        Fail = 3,
        FailChain = 4,
        ResetChain = 5,
    }

    /// <summary>An action and what it is done to, as picked in the inspector: a chain for the chain actions, a quest for the others.</summary>
    [Serializable]
    public struct QuestCommand
    {
        [SerializeField] private QuestAction action;
        [SerializeField] private QuestChainReference chain;
        [SerializeField] private QuestReference quest;

        private QuestCommand(QuestAction action, QuestChainReference chain, QuestReference quest)
        {
            this.action = action;
            this.chain = chain;
            this.quest = quest;
        }

        public static QuestCommand StartChain(Guid chainId) => ForChain(QuestAction.StartChain, chainId);

        public static QuestCommand StartQuest(Guid questId) => ForQuest(QuestAction.StartQuest, questId);

        public static QuestCommand Complete(Guid questId) => ForQuest(QuestAction.Complete, questId);

        public static QuestCommand Fail(Guid questId) => ForQuest(QuestAction.Fail, questId);

        public static QuestCommand FailChain(Guid chainId) => ForChain(QuestAction.FailChain, chainId);

        public static QuestCommand ResetChain(Guid chainId) => ForChain(QuestAction.ResetChain, chainId);

        private static QuestCommand ForChain(QuestAction action, Guid id) => new QuestCommand(action, new QuestChainReference(id), default);

        private static QuestCommand ForQuest(QuestAction action, Guid id) => new QuestCommand(action, default, new QuestReference(id));

        public QuestAction Action => action;

        public QuestChainReference Chain => chain;

        public QuestReference Quest => quest;

        /// <summary>The action is done to a chain, not to a quest.</summary>
        public bool TargetsChain => IsChainAction(action);

        public static bool IsChainAction(QuestAction action) => action == QuestAction.StartChain || action == QuestAction.FailChain || action == QuestAction.ResetChain;

        /// <summary>The id of the chain or the quest the action is done to (empty when none is picked).</summary>
        public Guid Target => TargetsChain ? chain.Guid : quest.Guid;

        public bool IsSet => Target != Guid.Empty;

        /// <summary>The action would change something now: a chain to start is not started, a quest to complete is active, and so on.</summary>
        public bool CanApply(QuestSystem quests)
        {
            if (quests == null || !quests.IsReady || !IsSet) return false;
            switch (action)
            {
                case QuestAction.StartChain: return quests.TryGetChain(Target, out _) && quests.StateOfChain(Target) == QuestChainState.NotStarted;
                case QuestAction.StartQuest: return quests.StateOf(Target) == QuestState.Available;
                case QuestAction.Complete:
                case QuestAction.Fail: return quests.StateOf(Target) == QuestState.Active;
                case QuestAction.FailChain: return quests.StateOfChain(Target) == QuestChainState.Active;
                case QuestAction.ResetChain: return quests.StateOfChain(Target) != QuestChainState.NotStarted;
                default: return false;
            }
        }

        /// <summary>Does it. False when it does not fit the state (nothing changed).</summary>
        public bool Apply(QuestSystem quests)
        {
            if (quests == null) throw new ArgumentNullException(nameof(quests));
            switch (action)
            {
                case QuestAction.StartChain: return quests.StartChain(Target);
                case QuestAction.StartQuest: return quests.StartQuest(Target);
                case QuestAction.Complete: return quests.CompleteQuest(Target);
                case QuestAction.Fail: return quests.FailQuest(Target);
                case QuestAction.FailChain: return quests.FailChain(Target);
                case QuestAction.ResetChain:
                    var started = quests.StateOfChain(Target) != QuestChainState.NotStarted;
                    quests.ResetChain(Target);
                    return started;
                default: return false;
            }
        }

        public override string ToString() => action + " " + (TargetsChain ? chain.ToString() : quest.ToString());
    }
}
