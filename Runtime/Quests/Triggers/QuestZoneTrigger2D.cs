// only where the project has the (built-in) 2D physics module
#if LOREMAN_PHYSICS2D
using UnityEngine;

namespace Loreman.Quests
{
    /// <summary>
    /// Sets off when something enters a 2D zone: put it on an object with a 2D collider that has <i>Is Trigger</i> on. As with every Unity trigger, one of the two
    /// objects needs a Rigidbody2D (it may be kinematic).
    /// </summary>
    [AddComponentMenu("Loreman/Quests/Zone Trigger 2D")]
    public sealed class QuestZoneTrigger2D : QuestTrigger
    {
        [SerializeField] private QuestZoneFilter filter = new QuestZoneFilter();

        public QuestZoneFilter Filter => filter;

        private void OnTriggerEnter2D(Collider2D other) =>
            HandleEnter(other.gameObject, other.attachedRigidbody != null ? other.attachedRigidbody.gameObject : null);

        internal bool HandleEnter(GameObject entering, GameObject body = null) => filter.Matches(entering, body) && TryFire();
    }
}
#endif
