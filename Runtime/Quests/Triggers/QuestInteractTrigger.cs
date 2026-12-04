using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

namespace Loreman.Quests
{
    /// <summary>
    /// Sets off when the player interacts with something: call <see cref="Interact"/> from your input (a key, a button, a click; the package reads no input itself).
    /// With <b>Require Range</b> it works only while somebody is in a trigger collider (3D or 2D) of this object, and <c>Range Entered</c> / <c>Range Exited</c>
    /// are the moments to show and hide a prompt.
    /// </summary>
    [AddComponentMenu("Loreman/Quests/Interact Trigger")]
    public sealed class QuestInteractTrigger : QuestTrigger
    {
        [Tooltip("Interact only while somebody is in a trigger collider of this object.")]
        [SerializeField] private bool requireRange;

        [SerializeField] private QuestZoneFilter filter = new QuestZoneFilter();

        [SerializeField] private UnityEvent rangeEntered = new UnityEvent();
        [SerializeField] private UnityEvent rangeExited = new UnityEvent();

        private readonly HashSet<Component> _inside = new HashSet<Component>();

        public bool RequireRange
        {
            get => requireRange;
            set => requireRange = value;
        }

        public QuestZoneFilter Filter => filter;

        public UnityEvent OnRangeEntered => rangeEntered;
        public UnityEvent OnRangeExited => rangeExited;

        /// <summary>Somebody who passes the filter is in the zone.</summary>
        public bool IsInRange
        {
            get
            {
                // an object that is destroyed or switched off inside a zone never leaves it
                _inside.RemoveWhere(c => c == null || !c.gameObject.activeInHierarchy);
                return _inside.Count > 0;
            }
        }

        /// <summary>Interacting now would do something: for a prompt, a greyed out button.</summary>
        public bool CanInteract => enabled && (!requireRange || IsInRange) && CanFire && Command.CanApply(Quests);

        public void Interact() => TryInteract();

        /// <summary>Interacts and tells whether the command changed something.</summary>
        public bool TryInteract() => (!requireRange || IsInRange) && TryFire();

#if LOREMAN_PHYSICS
        private void OnTriggerEnter(Collider other) => HandleEnter(other, other.attachedRigidbody != null ? other.attachedRigidbody.gameObject : null);

        private void OnTriggerExit(Collider other) => HandleExit(other);
#endif

#if LOREMAN_PHYSICS2D
        private void OnTriggerEnter2D(Collider2D other) => HandleEnter(other, other.attachedRigidbody != null ? other.attachedRigidbody.gameObject : null);

        private void OnTriggerExit2D(Collider2D other) => HandleExit(other);
#endif

        internal void HandleEnter(Component occupant, GameObject body = null)
        {
            if (!filter.Matches(occupant.gameObject, body)) return;
            var wasInRange = IsInRange;
            _inside.Add(occupant);
            if (!wasInRange) rangeEntered.Invoke();
        }

        internal void HandleExit(Component occupant)
        {
            if (_inside.Remove(occupant) && !IsInRange) rangeExited.Invoke();
        }
    }
}
