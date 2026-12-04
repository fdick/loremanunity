using System;
using System.Collections.Generic;
using Loreman.Dialogues;

namespace Loreman.Quests
{
    /// <summary>One end of a link as seen from a quest: the quest at the other end, and the outcome the link waits for.</summary>
    public readonly struct QuestConnection
    {
        public QuestConnection(QuestDefinition quest, QuestLinkWhen when)
        {
            Quest = quest;
            When = when;
        }

        public QuestDefinition Quest { get; }

        /// <summary>The outcome of the earlier quest of the two that satisfies the link.</summary>
        public QuestLinkWhen When { get; }

        public override string ToString() => When + ": " + Quest;
    }

    /// <summary>
    /// A quest as Loreman knows it, in the current language. It does not change while the game runs; where the quest is now is asked of the
    /// <see cref="QuestSystem"/> (<c>quests.StateOf(quest)</c>).
    /// </summary>
    public sealed class QuestDefinition
    {
        private readonly QuestDatabase _database;
        private readonly QuestData _data;
        internal readonly List<QuestConnection> Incoming = new List<QuestConnection>();
        internal readonly List<QuestConnection> Outgoing = new List<QuestConnection>();

        internal QuestDefinition(QuestDatabase database, QuestChainDefinition chain, QuestData data)
        {
            _database = database;
            _data = data;
            Chain = chain;
        }

        /// <summary>The id of the quest in Loreman. It never changes (not when the quest is renamed or moved), so a save may keep it.</summary>
        public Guid Id => _data.Id;

        public QuestChainDefinition Chain { get; }

        /// <summary>The name in the language the player has now (the language of the project where there is no translation); empty for a quest without one.</summary>
        public string Name => _database.Text(Chain.Catalog, _data.Name);

        /// <summary>The description, or an empty string.</summary>
        public string Description => _database.Text(Chain.Catalog, _data.Description);

        /// <summary>The note of the designer, as typed in Loreman (not translated). The package does not read it; your game may.</summary>
        public string Note => _data.Note;

        /// <summary>Not needed to complete the chain; failing it never fails the chain.</summary>
        public bool IsOptional => _data.Optional;

        public QuestJoin Join => _data.Join;

        public QuestStartMode Start => _data.Start;

        /// <summary>The quests that lead to this one.</summary>
        public IReadOnlyList<QuestConnection> Predecessors => Incoming;

        /// <summary>The quests this one leads to.</summary>
        public IReadOnlyList<QuestConnection> Successors => Outgoing;

        public override string ToString() => Name;
    }

    /// <summary>A quest chain as Loreman knows it, in the current language.</summary>
    public sealed class QuestChainDefinition
    {
        private readonly QuestDatabase _database;
        internal readonly List<QuestDefinition> QuestList = new List<QuestDefinition>();

        internal QuestChainDefinition(QuestDatabase database, QuestCatalog catalog, QuestChainData data)
        {
            _database = database;
            Catalog = catalog;
            Data = data;
        }

        internal QuestCatalog Catalog { get; }

        internal QuestChainData Data { get; }

        /// <summary>The id of the chain in Loreman. It never changes.</summary>
        public Guid Id => Data.Id;

        /// <summary>The Loreman project the chain belongs to.</summary>
        public Guid ProjectId => Catalog.ProjectGuid;

        public string Name => _database.Text(Catalog, Data.Name);

        /// <summary>The description, or an empty string.</summary>
        public string Description => _database.Text(Catalog, Data.Description);

        /// <summary>The quests in the order of the build: a quest comes after every quest that leads to it.</summary>
        public IReadOnlyList<QuestDefinition> Quests => QuestList;

        public override string ToString() => Name;
    }
}
