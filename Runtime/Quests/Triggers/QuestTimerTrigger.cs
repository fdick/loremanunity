using UnityEngine;

namespace Loreman.Quests
{
    /// <summary>
    /// Sets off after a time: “fail the quest after 60 seconds”. With <b>Only When Active</b> the time runs only while the command would change something (the quest is
    /// active) and starts over when that quest or chain changes. With it off the time runs from the moment the trigger is enabled, again and again unless <b>Once</b>.
    /// The time that has passed is not part of the save of the quests.
    /// </summary>
    [AddComponentMenu("Loreman/Quests/Timer Trigger")]
    public sealed class QuestTimerTrigger : QuestTrigger
    {
        [Min(0f)]
        [SerializeField] private float seconds = 30f;

        [Tooltip("Count real time: the timer runs on while the game is paused with Time.timeScale.")]
        [SerializeField] private bool unscaledTime;

        private float _elapsed;

        public float Seconds
        {
            get => seconds;
            set => seconds = Mathf.Max(0f, value);
        }

        public float Elapsed => _elapsed;

        public float Remaining => Mathf.Max(0f, seconds - _elapsed);

        /// <summary>The time is running.</summary>
        public bool IsRunning => enabled && CanFire;

        /// <summary>Starts the time over.</summary>
        public void Restart() => _elapsed = 0f;

        private void Update() => Tick(unscaledTime ? Time.unscaledDeltaTime : Time.deltaTime);

        internal void Tick(float deltaTime)
        {
            if (!CanFire) return;
            _elapsed += deltaTime;
            if (_elapsed < seconds) return;
            _elapsed = 0f;
            TryFire();
        }

        protected override void OnActivated() => Restart();

        protected override void OnTargetChanged() => Restart();
    }
}
