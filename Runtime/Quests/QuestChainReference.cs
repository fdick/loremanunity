using System;
using UnityEngine;

namespace Loreman.Quests
{
    /// <summary>
    /// A quest chain picked in the inspector, from a list with a search box. It keeps only the id of the chain in Loreman.
    /// <code>[SerializeField] private QuestChainReference mainStory;      // then: quests.StartChain(mainStory)</code>
    /// </summary>
    [Serializable]
    public struct QuestChainReference
    {
        [SerializeField] private string id;

        public QuestChainReference(Guid chainId)
        {
            id = chainId == Guid.Empty ? string.Empty : chainId.ToString("D");
        }

        public QuestChainReference(QuestChainDefinition chain) : this(chain == null ? Guid.Empty : chain.Id)
        {
        }

        public bool IsSet => Guid != Guid.Empty;

        public Guid Guid => System.Guid.TryParse(id, out var guid) ? guid : System.Guid.Empty;

        public static implicit operator Guid(QuestChainReference reference) => reference.Guid;

        public static implicit operator QuestChainReference(QuestChainDefinition chain) => new QuestChainReference(chain);

        public override string ToString() => IsSet ? id : "(no quest chain)";
    }
}
