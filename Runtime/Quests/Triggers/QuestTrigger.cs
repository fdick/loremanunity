using System;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Events;

namespace Loreman.Quests
{
    internal static class QuestSystemSource
    {
        /// <summary>The quest system a component of a scene works with, loaded: its own, the one of the scene component it points at, or the shared one.</summary>
        public static async Task<QuestSystem> ResolveAsync(QuestSystem own, QuestSystemComponent component)
        {
            if (own != null)
            {
                await own.InitializeAsync();
                return own;
            }
            if (component != null)
            {
                await component.InitializeAsync();
                return component.Quests;
            }
            return await LoremanQuests.GetAsync();
        }
    }

    /// <summary>
    /// Something in a scene that acts on the quests: it has a command (what to do, with which quest or chain) and a way of being set off, which the subclasses give.
    /// <para>
    /// <b>Only When Active</b> (on by default): the trigger reacts only while its command would change something, so for Complete and Fail only while the quest is
    /// active. With it off the trigger reacts every time (the command is still refused when it does not fit). <b>Once</b>: it reacts a single time; loading a save arms it again.
    /// </para>
    /// <para>The quests are loaded on their own time: a trigger that is set off before they are there does its work as soon as they are.</para>
    /// To make a trigger of your own, derive from this class and call <see cref="Fire"/>.
    /// </summary>
    public abstract class QuestTrigger : MonoBehaviour
    {
        [Tooltip("The quest system of the scene. Empty: the shared one (LoremanQuests).")]
        [SerializeField] private QuestSystemComponent questSystem;

        [SerializeField] private QuestCommand command;

        [Tooltip("React a single time.")]
        [SerializeField] private bool once;

        [Tooltip("React only while the command would change something: for Complete and Fail, while the quest is active.")]
        [SerializeField] private bool onlyWhenActive = true;

        [Tooltip("Raised when the trigger has reacted.")]
        [SerializeField] private UnityEvent fired = new UnityEvent();

        private QuestSystem _ownSystem;
        private QuestSystem _quests;
        private bool _started;
        private bool _active;
        private int _generation;
        private bool _pending;
        private bool _spent;
        private bool _warned;

        /// <summary>The trigger has reacted.</summary>
        public event Action<QuestTrigger> Fired;

        public QuestCommand Command
        {
            get => command;
            set => command = value;
        }

        public bool Once
        {
            get => once;
            set => once = value;
        }

        public bool OnlyWhenActive
        {
            get => onlyWhenActive;
            set => onlyWhenActive = value;
        }

        public UnityEvent OnFired => fired;

        /// <summary>The quest system the trigger works with (null until it is loaded).</summary>
        public QuestSystem Quests => _quests;

        /// <summary>It has reacted since it was armed (the last load of a save, or <see cref="Rearm"/>).</summary>
        public bool HasFired => _spent;

        /// <summary>Set off now, it would react.</summary>
        public bool CanFire => _quests != null && !(once && _spent) && (!onlyWhenActive || command.CanApply(_quests));

        /// <summary>Uses a quest system of your own instead of the one of the scene or the shared one.</summary>
        public void UseSystem(QuestSystem system)
        {
            _ownSystem = system ?? throw new ArgumentNullException(nameof(system));
            if (!_active) return;
            Disconnect();
            Connect();
        }

        /// <summary>A trigger that reacts once can react again.</summary>
        public void Rearm() => _spent = false;

        /// <summary>Sets the trigger off. For a UnityEvent, a Timeline signal, an animation event or your code.</summary>
        public void Fire() => TryFire();

        /// <summary>Sets the trigger off and tells whether its command changed something.</summary>
        public bool TryFire()
        {
            if (!enabled || !gameObject.activeInHierarchy) return false;
            if (!command.IsSet)
            {
                if (!_warned) Debug.LogWarning("Loreman: the quest trigger of " + name + " has no " + (command.TargetsChain ? "quest chain" : "quest") + " picked.", this);
                _warned = true;
                return false;
            }
            if (_quests == null)
            {
                _pending = true; // done when the quests are loaded
                return false;
            }
            if (!CanFire) return false;
            _spent = true; // before the command: its events may set this trigger off again
            var applied = command.Apply(_quests);
            fired.Invoke();
            Fired?.Invoke(this);
            return applied;
        }

        // Listening starts in Start, not in the first OnEnable: a game may still give its own quest system in an Awake.
        protected virtual void Start()
        {
            _started = true;
            Activate();
        }

        protected virtual void OnEnable()
        {
            if (_started) Activate();
        }

        protected virtual void OnDisable() => Deactivate();

        protected virtual void OnDestroy() => Deactivate();

        internal void Activate()
        {
            if (_active) return;
            _active = true;
            OnActivated();
            Connect();
        }

        internal void Deactivate()
        {
            if (!_active) return;
            _active = false;
            _pending = false;
            Disconnect();
            OnDeactivated();
        }

        /// <summary>The trigger begins to listen (the quests may not be loaded yet).</summary>
        protected virtual void OnActivated() { }

        protected virtual void OnDeactivated() { }

        /// <summary>The state of the quest or chain of the command changed, or a save was loaded.</summary>
        protected virtual void OnTargetChanged() { }

        /// <summary>Something of the quests changed, or they have just become available.</summary>
        protected virtual void OnQuestsChanged() { }

        /// <summary>A save was loaded.</summary>
        protected virtual void OnRestored() { }

        private async void Connect()
        {
            var generation = ++_generation;
            try
            {
                var quests = await QuestSystemSource.ResolveAsync(_ownSystem, questSystem);
                if (generation != _generation || this == null || quests == null) return;
                _quests = quests;
                _quests.QuestChanged += HandleQuestChanged;
                _quests.ChainChanged += HandleChainChanged;
                _quests.Restored += HandleRestored;
                OnQuestsChanged();
                if (!_pending || generation != _generation) return;
                _pending = false;
                TryFire();
            }
            catch (OperationCanceledException) { }
            catch (Exception e)
            {
                Debug.LogException(e, this);
            }
        }

        private void Disconnect()
        {
            _generation++;
            if (_quests == null) return;
            _quests.QuestChanged -= HandleQuestChanged;
            _quests.ChainChanged -= HandleChainChanged;
            _quests.Restored -= HandleRestored;
            _quests = null;
        }

        private void HandleQuestChanged(QuestChange change)
        {
            if (_quests == null) return;
            if (!command.TargetsChain && change.Quest.Id == command.Target) OnTargetChanged();
            OnQuestsChanged();
        }

        private void HandleChainChanged(QuestChainChange change)
        {
            if (_quests == null) return;
            if (command.TargetsChain && change.Chain.Id == command.Target) OnTargetChanged();
            OnQuestsChanged();
        }

        private void HandleRestored()
        {
            if (_quests == null) return;
            _spent = false;
            OnRestored();
            OnTargetChanged();
            OnQuestsChanged();
        }
    }
}
