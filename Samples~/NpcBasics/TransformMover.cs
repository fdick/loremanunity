using Loreman.Npc;
using UnityEngine;

namespace Loreman.Dialogues.Samples.NpcBasicsExample
{
    /// <summary>
    /// The body of an NPC: the brain says "go there", this class does it. Here it simply slides a Transform in a straight line (no NavMesh).
    /// A game with a NavMeshAgent or an animator writes its own IMovement the same way: three methods.
    /// </summary>
    public sealed class TransformMover : IMovement
    {
        private readonly Transform _body;
        private readonly float _speed;
        private Vector3 _target;
        private long _lastHandle;
        private MoveState _state = MoveState.Arrived;

        public TransformMover(Transform body, float speed)
        {
            _body = body;
            _speed = speed;
        }

        // The brain asks to go somewhere; the handle is a ticket it uses to ask how it is going.
        public MoveHandle MoveTo(in MoveTarget target, in MoveOptions options)
        {
            var p = target.Position;
            _target = new Vector3(p.X, p.Y, p.Z);
            _state = target.Kind == MoveTargetKind.Position ? MoveState.Moving : MoveState.Failed; // markers and entities are not used in this sample
            return new MoveHandle(++_lastHandle);
        }

        public MoveState StateOf(MoveHandle handle) => handle.Id == _lastHandle ? _state : MoveState.Failed;

        public void Stop(MoveHandle handle)
        {
            if (handle.Id == _lastHandle && _state == MoveState.Moving) _state = MoveState.Failed;
        }

        /// <summary>Call every frame: moves the body a little.</summary>
        public void Step(float deltaTime)
        {
            if (_state != MoveState.Moving) return;
            _body.position = Vector3.MoveTowards(_body.position, _target, _speed * deltaTime);
            if (_body.position == _target) _state = MoveState.Arrived;
        }
    }
}
