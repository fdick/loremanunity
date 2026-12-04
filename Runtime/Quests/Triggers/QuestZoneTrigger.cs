// only where the project has the (built-in) 3D physics module
#if LOREMAN_PHYSICS
using UnityEngine;

namespace Loreman.Quests
{
    /// <summary>
    /// Sets off when something enters a 3D zone: put it on an object with a collider that has <i>Is Trigger</i> on. As with every Unity trigger, one of the two
    /// objects needs a Rigidbody (it may be kinematic) or a CharacterController.
    /// </summary>
    [AddComponentMenu("Loreman/Quests/Zone Trigger")]
    public sealed class QuestZoneTrigger : QuestTrigger
    {
        [SerializeField] private QuestZoneFilter filter = new QuestZoneFilter();

        public QuestZoneFilter Filter => filter;

        private void OnTriggerEnter(Collider other) =>
            HandleEnter(other.gameObject, other.attachedRigidbody != null ? other.attachedRigidbody.gameObject : null);

        internal bool HandleEnter(GameObject entering, GameObject body = null) => filter.Matches(entering, body) && TryFire();
    }
}
#endif
