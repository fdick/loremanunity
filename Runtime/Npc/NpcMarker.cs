using System;
using System.Collections.Generic;
using UnityEngine;

namespace Loreman.Npc
{
    /// <summary>
    /// A marker of the project picked in the inspector (a list of the markers Loreman declares). It keeps only the id of the marker, which does not change when it is renamed.
    /// </summary>
    [Serializable]
    public struct NpcMarkerReference
    {
        [SerializeField] private string id;

        public NpcMarkerReference(Guid markerId)
        {
            id = markerId == Guid.Empty ? string.Empty : markerId.ToString("D");
        }

        public NpcMarkerReference(NpcMarkerId marker) : this(marker.Id)
        {
        }

        public bool IsSet => Guid != Guid.Empty;

        public Guid Guid => System.Guid.TryParse(id, out var guid) ? guid : System.Guid.Empty;

        public static implicit operator Guid(NpcMarkerReference reference) => reference.Guid;

        public static implicit operator NpcMarkerId(NpcMarkerReference reference) => new NpcMarkerId(reference.Guid);

        public static implicit operator NpcMarkerReference(NpcMarkerId marker) => new NpcMarkerReference(marker);

        public override string ToString() => IsSet ? id : "(no marker)";
    }

    /// <summary>
    /// A place in the scene that a marker of Loreman stands for, for every NPC: put it on the object (a door, a forge, a bed) and pick the marker. An NPC that is sent to the marker goes to the nearest
    /// of the enabled <see cref="NpcMarker"/>s that have it, unless its own <see cref="NpcBrain"/> binds the marker to an object (then that one is the place, for that NPC only).
    /// </summary>
    [AddComponentMenu("Loreman/NPC/NPC Marker")]
    [ExecuteAlways] // it only keeps a list: also in the editor, so that a scene can be checked without playing it
    public sealed class NpcMarker : MonoBehaviour
    {
        // the enabled markers by id; a few of each, so a list is enough
        private static readonly Dictionary<Guid, List<NpcMarker>> Enabled = new Dictionary<Guid, List<NpcMarker>>();

        [Tooltip("The marker of Loreman this object is. Several objects may be the same marker: an NPC goes to the nearest.")]
        [SerializeField] private NpcMarkerReference marker;

        private Guid _registered;
        private bool _isEnabled;

        public NpcMarkerReference Marker
        {
            get => marker;
            set
            {
                if (marker.Guid == value.Guid) return;
                if (_isEnabled) Unregister();
                marker = value;
                if (_isEnabled) Register();
            }
        }

        public Guid Id => marker.Guid;

        /// <summary>The enabled marker with this id (any one of them), or false.</summary>
        public static bool TryFind(Guid id, out NpcMarker found)
        {
            found = null;
            if (!Enabled.TryGetValue(id, out var list)) return false;
            for (var i = 0; i < list.Count; i++)
            {
                if (list[i] == null) continue;
                found = list[i];
                return true;
            }
            return false;
        }

        /// <summary>The enabled marker with this id that is nearest to a point, or false.</summary>
        public static bool TryFindNearest(Guid id, Vector3 from, out NpcMarker found)
        {
            found = null;
            if (!Enabled.TryGetValue(id, out var list)) return false;
            var best = float.PositiveInfinity;
            for (var i = 0; i < list.Count; i++)
            {
                if (list[i] == null) continue;
                var distance = (list[i].transform.position - from).sqrMagnitude;
                if (distance >= best) continue;
                best = distance;
                found = list[i];
            }
            return found != null;
        }

        /// <summary>Whether some enabled marker has this id.</summary>
        public static bool Exists(Guid id) => TryFind(id, out _);

        private void OnEnable()
        {
            _isEnabled = true;
            Register();
        }

        private void OnDisable()
        {
            _isEnabled = false;
            Unregister();
        }

        // an edit in the inspector changes the id of an enabled marker: it is listed under the new one
        private void OnValidate()
        {
            if (!_isEnabled || _registered == marker.Guid) return;
            Unregister();
            Register();
        }

        private void Register()
        {
            if (!marker.IsSet) return;
            _registered = marker.Guid;
            if (!Enabled.TryGetValue(_registered, out var list)) Enabled[_registered] = list = new List<NpcMarker>();
            if (!list.Contains(this)) list.Add(this);
        }

        private void Unregister()
        {
            if (_registered == Guid.Empty) return;
            if (Enabled.TryGetValue(_registered, out var list))
            {
                list.Remove(this);
                if (list.Count == 0) Enabled.Remove(_registered);
            }
            _registered = Guid.Empty;
        }

        // Without a domain reload on entering Play Mode what the last run had registered would still be here.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ForgetMarkers() => Enabled.Clear();
    }
}
