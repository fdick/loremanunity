using System;
using System.Collections.Generic;
using Loreman.Dialogues;

namespace Loreman.Quests
{
    /// <summary>When a quest with several incoming links unlocks: once all of them are satisfied, or once one is.</summary>
    public enum QuestJoin
    {
        All = 0,
        Any = 1,
    }

    /// <summary>What an unlocked quest does: it becomes active by itself, or waits for the game to start it (<see cref="IQuestActions.StartQuest"/>).</summary>
    public enum QuestStartMode
    {
        Auto = 0,
        Manual = 1,
    }

    /// <summary>The outcome of the quest a link leaves that satisfies the link.</summary>
    public enum QuestLinkWhen
    {
        Completed = 0,
        Failed = 1,
    }

    /// <summary>One quest, as the build holds it. The words are not here, only their keys.</summary>
    public sealed class QuestData
    {
        public QuestData(Guid id, TextKey name, TextKey description, bool optional = false, QuestJoin join = QuestJoin.All, QuestStartMode start = QuestStartMode.Auto, string note = "")
        {
            Id = id;
            Name = name;
            Description = description;
            Optional = optional;
            Join = join;
            Start = start;
            Note = note ?? string.Empty;
        }

        /// <summary>The id of the quest in Loreman. It never changes, so a save may keep it.</summary>
        public Guid Id { get; }

        /// <summary>None when the quest has no name.</summary>
        public TextKey Name { get; }

        /// <summary>None when the quest has no description.</summary>
        public TextKey Description { get; }

        /// <summary>Not needed to complete the chain; failing it never fails the chain.</summary>
        public bool Optional { get; }

        public QuestJoin Join { get; }

        public QuestStartMode Start { get; }

        /// <summary>The note of the designer, as typed. It is not translated; the package does not read it, a game may.</summary>
        public string Note { get; }
    }

    /// <summary>An arrow from a quest to the quest it leads to. Quests are named by their index in <see cref="QuestChainData.Quests"/>.</summary>
    public readonly struct QuestLinkData
    {
        public QuestLinkData(int from, int to, QuestLinkWhen when = QuestLinkWhen.Completed)
        {
            From = from;
            To = to;
            When = when;
        }

        public int From { get; }

        public int To { get; }

        public QuestLinkWhen When { get; }
    }

    /// <summary>One quest chain: a graph of quests without cycles.</summary>
    public sealed class QuestChainData
    {
        public QuestChainData(Guid id, TextKey name, TextKey description, IReadOnlyList<QuestData> quests, IReadOnlyList<QuestLinkData> links)
        {
            Id = id;
            Name = name;
            Description = description;
            Quests = quests ?? Array.Empty<QuestData>();
            Links = links ?? Array.Empty<QuestLinkData>();
        }

        public Guid Id { get; }

        public TextKey Name { get; }

        /// <summary>None when the chain has no description.</summary>
        public TextKey Description { get; }

        public IReadOnlyList<QuestData> Quests { get; }

        public IReadOnlyList<QuestLinkData> Links { get; }
    }

    /// <summary>Everything the quests of one build are: read from <c>quests/quests.bin</c> (see <see cref="QuestsReader"/>).</summary>
    public sealed class QuestsData
    {
        public QuestsData(IReadOnlyList<QuestChainData> chains)
        {
            Chains = chains ?? Array.Empty<QuestChainData>();
        }

        public IReadOnlyList<QuestChainData> Chains { get; }
    }
}
