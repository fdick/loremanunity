using System;
using UnityEngine;

namespace Loreman.Quests
{
    /// <summary>Who counts when something enters a zone: a tag, layers.</summary>
    [Serializable]
    public sealed class QuestZoneFilter
    {
        [Tooltip("Only objects with this tag (Player, say). Empty: any. The tag may be on the collider's object or on its rigidbody's.")]
        [SerializeField] private string requiredTag = string.Empty;

        [Tooltip("Only colliders on these layers.")]
        [SerializeField] private LayerMask layers = ~0;

        public string RequiredTag
        {
            get => requiredTag;
            set => requiredTag = value ?? string.Empty;
        }

        public LayerMask Layers
        {
            get => layers;
            set => layers = value;
        }

        /// <param name="entering">The object of the collider that came in.</param>
        /// <param name="body">The object of its rigidbody, when it has one.</param>
        public bool Matches(GameObject entering, GameObject body = null)
        {
            if (entering == null || (layers.value & (1 << entering.layer)) == 0) return false;
            return string.IsNullOrEmpty(requiredTag) || entering.CompareTag(requiredTag) || (body != null && body.CompareTag(requiredTag));
        }
    }
}
