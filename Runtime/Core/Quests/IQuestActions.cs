using System;

namespace Loreman.Quests
{
    /// <summary>
    /// What a game does with its quests. A call that does not fit the current state returns false and changes nothing; it never throws (an unknown id is the same).
    /// </summary>
    public interface IQuestActions
    {
        /// <summary>A chain that is not started becomes active, and its entry quests unlock.</summary>
        bool StartChain(Guid chainId);

        /// <summary>An available quest (one with a manual start) becomes active.</summary>
        bool StartQuest(Guid questId);

        /// <summary>An active quest is completed, and the links after it are followed.</summary>
        bool CompleteQuest(Guid questId);

        /// <summary>An active quest fails: its failure branch goes on, or (a quest that is not optional and has none) the chain fails.</summary>
        bool FailQuest(Guid questId);

        /// <summary>An active chain fails; the quests that are not over are cancelled.</summary>
        bool FailChain(Guid chainId);

        /// <summary>Any chain goes back to not started, every quest of it locked.</summary>
        void ResetChain(Guid chainId);
    }
}
