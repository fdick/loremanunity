using Loreman.Quests;
using UnityEngine;

namespace Loreman.Dialogues.Samples.QuestsExample
{
    /// <summary>
    /// Walks round the town by itself, so the sample needs no input: from place to place, through the zones that move the quests on.
    /// It is a kinematic Rigidbody with a collider and the tag Player, which is all a zone trigger asks of whoever enters it.
    /// </summary>
    [RequireComponent(typeof(Rigidbody), typeof(Collider))]
    public sealed class QuestWalker : MonoBehaviour
    {
        [SerializeField] private QuestSystemComponent quests;
        [Tooltip("The places, in the order they are visited. The walk begins at the first and goes round.")]
        [SerializeField] private Transform[] route;
        [SerializeField] private float speed = 3f;
        [Tooltip("The rest at each place, in seconds.")]
        [SerializeField] private float rest = 1f;

        private Rigidbody _body;
        private int _next = 1;
        private float _resting;

        public bool IsStopped { get; set; }

        private void Awake() => _body = GetComponent<Rigidbody>();

        private void FixedUpdate()
        {
            if (IsStopped || !quests.IsReady || route.Length < 2) return;
            if (_resting > 0f)
            {
                _resting -= Time.fixedDeltaTime;
                return;
            }
            var target = OnTheGround(route[_next]);
            var position = Vector3.MoveTowards(_body.position, target, speed * Time.fixedDeltaTime);
            _body.MovePosition(position);
            if ((position - target).sqrMagnitude > 0.0001f) return;
            _next = (_next + 1) % route.Length;
            _resting = rest;
        }

        /// <summary>Starts the walk over. The collider is switched off and on, so the zone the walker is put into sees it come in.</summary>
        public void BackToStart()
        {
            var body = GetComponent<Collider>();
            body.enabled = false;
            _body.position = OnTheGround(route[0]);
            transform.position = _body.position;
            body.enabled = true;
            _next = 1;
            _resting = rest;
        }

        private Vector3 OnTheGround(Transform place) => new Vector3(place.position.x, _body.position.y, place.position.z);
    }
}
