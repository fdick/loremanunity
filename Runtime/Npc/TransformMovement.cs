using System;
using UnityEngine;

namespace Loreman.Npc
{
    /// <summary>
    /// The simplest body for an NPC: it slides the transform in a straight line to where the brain says (a marker, an object, a point). No NavMesh, no animation: for a start, a prototype, or an NPC that
    /// walks in the open. Put it next to an <see cref="NpcBrain"/>; the brain finds it. For a body with a NavMeshAgent or an animator write another <see cref="IMovement"/> the same way (three methods).
    /// <para>It has an <c>Update</c> only while it moves (it switches itself off when it has arrived), so an NPC that stands still costs nothing.</para>
    /// <para>
    /// It tells how long the way will take (<see cref="INpcMovementEstimate"/>), so an NPC that is Asleep is woken when it should have arrived: a body that moves by itself has to do that for
    /// the NPCs that sleep, or nothing wakes them to see that it has. (Following a moving object it cannot say, and an NPC that sleeps then does not notice.)
    /// </para>
    /// </summary>
    [AddComponentMenu("Loreman/NPC/Transform Movement")]
    public sealed class TransformMovement : MonoBehaviour, IMovement, INpcLocated, INpcMovementEstimate
    {
        [Tooltip("Units a second, when the brain does not say another speed.")]
        [SerializeField] private float speed = 3f;

        [Tooltip("The movement is over when the NPC is this close to the place.")]
        [SerializeField] private float stoppingDistance = 0.05f;

        [Tooltip("Turn to face where it goes (turning around the vertical axis only).")]
        [SerializeField] private bool faceMovement = true;

        [Tooltip("Degrees a second it can turn.")]
        [SerializeField] private float turnSpeed = 540f;

        [Tooltip("Keep the height of the NPC: only the ground distance counts. Off: it goes up and down to the place as well.")]
        [SerializeField] private bool keepHeight;

        private NpcBrain _brain;
        private long _last;
        private MoveState _state = MoveState.Arrived;
        private Vector3 _destination;
        private Transform _follow;
        private float _currentSpeed;
        private Guid _warned;

        public float Speed
        {
            get => speed;
            set => speed = Mathf.Max(0f, value);
        }

        public bool IsMoving => _state == MoveState.Moving;

        private void Awake()
        {
            _brain = GetComponent<NpcBrain>();
            enabled = false; // switched on by a movement, off by its end
        }

        public MoveHandle MoveTo(in MoveTarget target, in MoveOptions options)
        {
            var handle = new MoveHandle(++_last);
            _follow = null;
            if (!TryResolve(target, out _destination, out _follow))
            {
                _state = MoveState.Failed;
                return handle;
            }
            _currentSpeed = options.Speed > 0f ? options.Speed : speed;
            _state = MoveState.Moving;
            if (this != null) enabled = true;
            return handle;
        }

        public MoveState StateOf(MoveHandle handle) => handle.Id == _last ? _state : MoveState.Failed;

        public void Stop(MoveHandle handle)
        {
            if (handle.Id != _last || _state != MoveState.Moving) return;
            _state = MoveState.Failed; // stopped before it arrived
            if (this != null) enabled = false; // (the object may be gone already when the scene is torn down)
        }

        public float SecondsLeft(MoveHandle handle)
        {
            if (handle.Id != _last || _state != MoveState.Moving || _follow != null || _currentSpeed <= 0f || this == null) return float.PositiveInfinity;
            var here = transform.position;
            var goal = keepHeight ? new Vector3(_destination.x, here.y, _destination.z) : _destination;
            return Mathf.Max(0f, (goal - here).magnitude - Mathf.Max(stoppingDistance, 1e-4f)) / _currentSpeed;
        }

        public bool TryGetPosition(out NpcPosition position)
        {
            if (this == null)
            {
                position = default;
                return false;
            }
            position = transform.position.ToNpc();
            return true;
        }

        private void Update() => Step(Time.deltaTime);

        /// <summary>One step of the movement (what <c>Update</c> does with the time of the frame).</summary>
        internal void Step(float deltaTime)
        {
            if (_state != MoveState.Moving)
            {
                enabled = false;
                return;
            }
            if (_follow != null) _destination = _follow.position; // a target that moves is followed
            var here = transform.position;
            var goal = keepHeight ? new Vector3(_destination.x, here.y, _destination.z) : _destination;
            var next = Vector3.MoveTowards(here, goal, _currentSpeed * deltaTime);
            var left = (goal - next).magnitude;
            if (faceMovement && turnSpeed > 0f)
            {
                var way = new Vector3(goal.x - here.x, 0f, goal.z - here.z);
                if (way.sqrMagnitude > 1e-6f)
                    transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(way), turnSpeed * deltaTime);
            }
            transform.position = next;
            if (left <= Mathf.Max(stoppingDistance, 1e-4f))
            {
                _state = MoveState.Arrived;
                enabled = false;
            }
        }

        private bool TryResolve(in MoveTarget target, out Vector3 destination, out Transform follow)
        {
            destination = default;
            follow = null;
            switch (target.Kind)
            {
                case MoveTargetKind.Position:
                    destination = target.Position.ToVector3();
                    return true;

                case MoveTargetKind.Marker:
                    if (_brain == null) _brain = GetComponent<NpcBrain>();
                    Transform place;
                    if (_brain != null && _brain.TryResolveMarker(target.Marker, out place)) return Found(place, out destination);
                    if (NpcMarker.TryFindNearest(target.Marker, transform.position, out var marker)) return Found(marker.transform, out destination);
                    Warn(target.Marker, "The marker " + target.Marker.ToString("D") + " is neither bound on the NPC " + name + " nor on an NpcMarker in the scene: it stays where it is.");
                    return false;

                default:
                    var entity = target.Entity;
                    place = entity is Transform t ? t : entity is Component c ? c.transform : entity is GameObject g ? g.transform : null;
                    if (place == null)
                    {
                        Warn(Guid.Empty, "The NPC " + name + " was sent to an object that is not a Transform, a component or a GameObject (" + (entity == null ? "nothing" : entity.GetType().Name) + ").");
                        return false;
                    }
                    follow = place;
                    destination = place.position;
                    return true;
            }
        }

        private static bool Found(Transform place, out Vector3 destination)
        {
            destination = place.position;
            return true;
        }

        // said once for what it is about, not on every try
        private void Warn(Guid about, string message)
        {
            if (about != Guid.Empty && _warned == about) return;
            _warned = about;
            Debug.LogWarning("Loreman: " + message, this);
        }
    }
}
