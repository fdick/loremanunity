using System;
using UnityEngine;
using UnityEngine.Events;

namespace Loreman.Quests
{
    /// <summary>
    /// Makes the scene follow a quest (or a chain): a marker that shows while a quest is active, a gate that stays open once it is done. The event of the state the
    /// quest is in is raised when the component is enabled (and the quests are loaded) and after a save is loaded, and then at every change.
    /// Do not switch off the object of the listener itself with one of its events: it would not hear anything after that.
    /// </summary>
    [AddComponentMenu("Loreman/Quests/State Listener")]
    public sealed class QuestStateListener : MonoBehaviour
    {
        private enum Shown { Nothing, Inactive, Active, Completed, Failed }

        [Tooltip("The quest system of the scene. Empty: the shared one (LoremanQuests).")]
        [SerializeField] private QuestSystemComponent questSystem;

        [Tooltip("The quest to follow. Empty: the chain below.")]
        [SerializeField] private QuestReference quest;

        [Tooltip("The chain to follow, when no quest is picked.")]
        [SerializeField] private QuestChainReference chain;

        [SerializeField] private UnityEvent onActive = new UnityEvent();
        [SerializeField] private UnityEvent onCompleted = new UnityEvent();
        [SerializeField] private UnityEvent onFailed = new UnityEvent();

        [Tooltip("Any other state: locked, available, cancelled (a chain: not started).")]
        [SerializeField] private UnityEvent onInactive = new UnityEvent();

        private QuestSystem _ownSystem;
        private QuestSystem _quests;
        private Shown _shown;
        private bool _started;
        private bool _active;
        private int _generation;

        public QuestReference Quest
        {
            get => quest;
            set => quest = value;
        }

        public QuestChainReference Chain
        {
            get => chain;
            set => chain = value;
        }

        public UnityEvent OnActive => onActive;
        public UnityEvent OnCompleted => onCompleted;
        public UnityEvent OnFailed => onFailed;
        public UnityEvent OnInactive => onInactive;

        /// <summary>Uses a quest system of your own instead of the one of the scene or the shared one.</summary>
        public void UseSystem(QuestSystem system)
        {
            _ownSystem = system ?? throw new ArgumentNullException(nameof(system));
            if (!_active) return;
            Deactivate();
            Activate();
        }

        private void Start()
        {
            _started = true;
            Activate();
        }

        private void OnEnable()
        {
            if (_started) Activate();
        }

        private void OnDisable() => Deactivate();

        private void OnDestroy() => Deactivate();

        internal async void Activate()
        {
            if (_active) return;
            _active = true;
            _shown = Shown.Nothing;
            var generation = ++_generation;
            try
            {
                var quests = await QuestSystemSource.ResolveAsync(_ownSystem, questSystem);
                if (generation != _generation || this == null || quests == null) return;
                _quests = quests;
                _quests.QuestChanged += HandleQuestChanged;
                _quests.ChainChanged += HandleChainChanged;
                _quests.Restored += HandleRestored;
                ApplyCurrent();
            }
            catch (OperationCanceledException) { }
            catch (Exception e)
            {
                Debug.LogException(e, this);
            }
        }

        internal void Deactivate()
        {
            if (!_active) return;
            _active = false;
            _generation++;
            if (_quests == null) return;
            _quests.QuestChanged -= HandleQuestChanged;
            _quests.ChainChanged -= HandleChainChanged;
            _quests.Restored -= HandleRestored;
            _quests = null;
        }

        private void HandleQuestChanged(QuestChange change)
        {
            if (_quests != null && quest.IsSet && change.Quest.Id == quest.Guid) Apply(Of(change.State));
        }

        private void HandleChainChanged(QuestChainChange change)
        {
            if (_quests != null && !quest.IsSet && change.Chain.Id == chain.Guid) Apply(Of(change.State));
        }

        private void HandleRestored()
        {
            if (_quests == null) return;
            _shown = Shown.Nothing; // after a load the scene may show anything: say it again
            ApplyCurrent();
        }

        private void ApplyCurrent()
        {
            if (quest.IsSet) Apply(Of(_quests.StateOf(quest.Guid)));
            else if (chain.IsSet) Apply(Of(_quests.StateOfChain(chain.Guid)));
        }

        private static Shown Of(QuestState state) =>
            state == QuestState.Active ? Shown.Active : state == QuestState.Completed ? Shown.Completed : state == QuestState.Failed ? Shown.Failed : Shown.Inactive;

        private static Shown Of(QuestChainState state) =>
            state == QuestChainState.Active ? Shown.Active : state == QuestChainState.Completed ? Shown.Completed : state == QuestChainState.Failed ? Shown.Failed : Shown.Inactive;

        private void Apply(Shown state)
        {
            if (state == _shown) return;
            _shown = state;
            switch (state)
            {
                case Shown.Active: onActive.Invoke(); break;
                case Shown.Completed: onCompleted.Invoke(); break;
                case Shown.Failed: onFailed.Invoke(); break;
                case Shown.Inactive: onInactive.Invoke(); break;
            }
        }
    }
}
