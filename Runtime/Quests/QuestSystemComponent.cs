using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Events;

namespace Loreman.Quests
{
    /// <summary>A Unity event that is given the name of a quest or a chain (to show in a message, say).</summary>
    [Serializable]
    public sealed class QuestNameEvent : UnityEvent<string> { }

    /// <summary>
    /// The quest system for a scene: other components find it here, its events can be wired in the inspector, and it saves and loads.
    /// It is a door to the shared system (<see cref="LoremanQuests"/>): the state of the quests does not live in the scene, so loading another scene does not lose it.
    /// <code>
    /// [SerializeField] private QuestSystemComponent quests;
    /// await quests.InitializeAsync();
    /// quests.Quests.CompleteQuest(findTheKey);
    /// quests.SaveToPlayerPrefs();        // and LoadFromPlayerPrefs(), or SaveToJson() / LoadFromJson(...)
    /// </code>
    /// </summary>
    [AddComponentMenu("Loreman/Quests/Quest System")]
    public sealed class QuestSystemComponent : MonoBehaviour, IQuestActions
    {
        [Tooltip("Chains that are started as soon as the quests are loaded (a chain that is already started is left as it is).")]
        [SerializeField] private List<QuestChainReference> startOnReady = new List<QuestChainReference>();

        [Tooltip("Load what was saved under the key below before the chains above are started.")]
        [SerializeField] private bool loadOnStart;

        [Tooltip("The PlayerPrefs key of SaveToPlayerPrefs and LoadFromPlayerPrefs.")]
        [SerializeField] private string saveKey = "Loreman.Quests";

        [Header("Events")]
        [SerializeField] private UnityEvent ready = new UnityEvent();
        [Tooltip("Anything is different: a state, a loaded save, the language. A quest log may simply draw itself again.")]
        [SerializeField] private UnityEvent changed = new UnityEvent();
        [SerializeField] private QuestNameEvent questActivated = new QuestNameEvent();
        [SerializeField] private QuestNameEvent questCompleted = new QuestNameEvent();
        [SerializeField] private QuestNameEvent questFailed = new QuestNameEvent();
        [SerializeField] private QuestNameEvent chainStarted = new QuestNameEvent();
        [SerializeField] private QuestNameEvent chainCompleted = new QuestNameEvent();
        [SerializeField] private QuestNameEvent chainFailed = new QuestNameEvent();

        private QuestSystem _system;
        private Task _initialization;
        private bool _attached;

        /// <summary>The quests are loaded.</summary>
        public event Action Ready;

        public bool IsReady => _attached;

        /// <summary>The quest system (null until it is ready).</summary>
        public QuestSystem Quests => _attached ? _system : null;

        /// <summary>The system given to <see cref="UseSystem"/> or the one attached to, ready or not; null before the shared one has arrived.</summary>
        internal QuestSystem AssignedSystem => _system;

        public UnityEvent OnReady => ready;
        public UnityEvent OnChanged => changed;
        public QuestNameEvent OnQuestActivated => questActivated;
        public QuestNameEvent OnQuestCompleted => questCompleted;
        public QuestNameEvent OnQuestFailed => questFailed;
        public QuestNameEvent OnChainStarted => chainStarted;
        public QuestNameEvent OnChainCompleted => chainCompleted;
        public QuestNameEvent OnChainFailed => chainFailed;

        /// <summary>Uses a quest system of your own (instead of the shared one). Call it before the component starts.</summary>
        public void UseSystem(QuestSystem system)
        {
            if (_initialization != null) throw new InvalidOperationException("Loreman: UseSystem must be called before the quest system component starts.");
            _system = system ?? throw new ArgumentNullException(nameof(system));
        }

        private async void Start()
        {
            try
            {
                await InitializeAsync();
            }
            catch (OperationCanceledException) { }
            catch (Exception e)
            {
                Debug.LogException(e, this);
            }
        }

        /// <summary>Waits for the quests (once; after a failure it tries again). Called by the component itself.</summary>
        public Task InitializeAsync()
        {
            if (_initialization == null || _initialization.IsFaulted || _initialization.IsCanceled) _initialization = InitializeCoreAsync();
            return _initialization;
        }

        private async Task InitializeCoreAsync()
        {
            if (_attached) return; // a handler of Ready threw: the component works, and must not listen twice
            var system = _system;
            if (system == null) system = await LoremanQuests.GetAsync();
            else await system.InitializeAsync();
            if (this == null) return; // destroyed while loading

            _system = system;
            _system.QuestChanged += HandleQuestChanged;
            _system.ChainChanged += HandleChainChanged;
            _system.Restored += HandleChanged;
            _system.TextsChanged += HandleChanged;
            _attached = true;
            Ready?.Invoke();
            ready.Invoke();
            if (loadOnStart) TryLoadFromPlayerPrefs();
            foreach (var chain in startOnReady)
            {
                if (!chain.IsSet) continue;
                if (!_system.TryGetChain(chain.Guid, out _)) Debug.LogWarning("Loreman: the quest chain " + chain + " of " + name + " is not in the project (deleted in Loreman?).", this);
                else _system.StartChain(chain);
            }
            changed.Invoke();
        }

        private void OnDestroy() => Detach();

        internal void Detach()
        {
            if (!_attached) return;
            _attached = false;
            _system.QuestChanged -= HandleQuestChanged;
            _system.ChainChanged -= HandleChainChanged;
            _system.Restored -= HandleChanged;
            _system.TextsChanged -= HandleChanged;
        }

        private void HandleQuestChanged(QuestChange change)
        {
            if (change.State == QuestState.Active) questActivated.Invoke(change.Quest.Name);
            else if (change.State == QuestState.Completed) questCompleted.Invoke(change.Quest.Name);
            else if (change.State == QuestState.Failed) questFailed.Invoke(change.Quest.Name);
            changed.Invoke();
        }

        private void HandleChainChanged(QuestChainChange change)
        {
            if (change.State == QuestChainState.Active) chainStarted.Invoke(change.Chain.Name);
            else if (change.State == QuestChainState.Completed) chainCompleted.Invoke(change.Chain.Name);
            else if (change.State == QuestChainState.Failed) chainFailed.Invoke(change.Chain.Name);
            changed.Invoke();
        }

        private void HandleChanged() => changed.Invoke();

        // ── actions (false until the quests are loaded) ──

        public bool StartChain(Guid chainId) => _attached && _system.StartChain(chainId);

        public bool StartQuest(Guid questId) => _attached && _system.StartQuest(questId);

        public bool CompleteQuest(Guid questId) => _attached && _system.CompleteQuest(questId);

        public bool FailQuest(Guid questId) => _attached && _system.FailQuest(questId);

        public bool FailChain(Guid chainId) => _attached && _system.FailChain(chainId);

        public void ResetChain(Guid chainId)
        {
            if (_attached) _system.ResetChain(chainId);
        }

        // ── saving ──

        public string SaveToJson() => Attached().SaveToJson();

        public void LoadFromJson(string json) => Attached().LoadFromJson(json);

        /// <summary>Keeps the state of the quests in PlayerPrefs (the key is set in the inspector). A button can call it.</summary>
        public void SaveToPlayerPrefs()
        {
            var json = SaveToJson();
            try
            {
                PlayerPrefs.SetString(saveKey, json);
                PlayerPrefs.Save();
            }
            catch (PlayerPrefsException e)
            {
                Debug.LogException(e, this);
            }
        }

        /// <summary>Loads what <see cref="SaveToPlayerPrefs"/> kept (does nothing when there is nothing). A button can call it.</summary>
        public void LoadFromPlayerPrefs() => TryLoadFromPlayerPrefs();

        /// <summary>False when there is nothing saved, or it cannot be read.</summary>
        public bool TryLoadFromPlayerPrefs()
        {
            var system = Attached();
            var json = PlayerPrefs.GetString(saveKey, string.Empty);
            if (string.IsNullOrEmpty(json)) return false;
            try
            {
                system.LoadFromJson(json);
                return true;
            }
            catch (ArgumentException e)
            {
                Debug.LogWarning("Loreman: the saved quests could not be read: " + e.Message, this);
                return false;
            }
        }

        private QuestSystem Attached() =>
            _attached ? _system : throw new InvalidOperationException("Loreman: the quests of " + name + " are not loaded yet. Wait for the Ready event, or await InitializeAsync().");
    }
}
