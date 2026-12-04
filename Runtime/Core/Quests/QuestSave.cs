using System;
using System.Collections.Generic;

namespace Loreman.Quests
{
    // Plain serializable classes (JsonUtility can write them): ids as text, so a save does not depend on the order of anything in a build.

    /// <summary>The state of the quests, to keep in a save (<see cref="QuestJournal.Save"/>, <see cref="QuestJournal.Load"/>).</summary>
    [Serializable]
    public sealed class QuestSave
    {
        public const int CurrentVersion = 1;

        public int version = CurrentVersion;

        /// <summary>The chains that have been started; one that is not here is not started.</summary>
        public List<QuestChainSave> chains = new List<QuestChainSave>();
    }

    [Serializable]
    public sealed class QuestChainSave
    {
        public string id;
        public QuestChainState state;

        /// <summary>The quests that are not locked.</summary>
        public List<QuestEntrySave> quests = new List<QuestEntrySave>();
    }

    [Serializable]
    public sealed class QuestEntrySave
    {
        public string id;
        public QuestState state;
    }
}
