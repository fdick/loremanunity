using System;
using UnityEngine;

namespace Loreman.Quests
{
    /// <summary>
    /// A quest picked in the inspector: use it as a field of a component and choose the quest from a list with a search box (the list is what the importer made).
    /// It keeps only the id of the quest in Loreman, which does not change when the quest is renamed or moved.
    /// <code>[SerializeField] private QuestReference findTheKey;      // then: quests.CompleteQuest(findTheKey)</code>
    /// </summary>
    [Serializable]
    public struct QuestReference
    {
        [SerializeField] private string id;

        public QuestReference(Guid questId)
        {
            id = questId == Guid.Empty ? string.Empty : questId.ToString("D");
        }

        public QuestReference(QuestDefinition quest) : this(quest == null ? Guid.Empty : quest.Id)
        {
        }

        public bool IsSet => Guid != Guid.Empty;

        public Guid Guid => System.Guid.TryParse(id, out var guid) ? guid : System.Guid.Empty;

        public static implicit operator Guid(QuestReference reference) => reference.Guid;

        public static implicit operator QuestReference(QuestDefinition quest) => new QuestReference(quest);

        public override string ToString() => IsSet ? id : "(no quest)";
    }
}
