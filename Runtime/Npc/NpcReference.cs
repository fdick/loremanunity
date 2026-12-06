using System;
using UnityEngine;

namespace Loreman.Npc
{
    /// <summary>
    /// An NPC of Loreman picked in the inspector: use it as a field of a component and choose the NPC from a list with a search box (the list is what the importer made).
    /// It keeps only the id of the NPC in Loreman, which does not change when the NPC is renamed.
    /// <code>[SerializeField] private NpcReference guard;      // then: (await LoremanNpcs.GetAsync()).Get(guard).Spawn(world)</code>
    /// </summary>
    [Serializable]
    public struct NpcReference
    {
        [SerializeField] private string id;

        public NpcReference(Guid npcId)
        {
            id = npcId == Guid.Empty ? string.Empty : npcId.ToString("D");
        }

        public NpcReference(NpcDefinition npc) : this(npc == null ? Guid.Empty : npc.Id)
        {
        }

        public bool IsSet => Guid != Guid.Empty;

        public Guid Guid => System.Guid.TryParse(id, out var guid) ? guid : System.Guid.Empty;

        public static implicit operator Guid(NpcReference reference) => reference.Guid;

        public static implicit operator NpcReference(NpcDefinition npc) => new NpcReference(npc);

        public override string ToString() => IsSet ? id : "(no NPC)";
    }
}
