using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace Loreman.Quests
{
    /// <summary>A quest went from one state to another.</summary>
    public readonly struct QuestChange
    {
        public QuestChange(QuestDefinition quest, QuestState previous, QuestState state)
        {
            Quest = quest;
            Previous = previous;
            State = state;
        }

        public QuestDefinition Quest { get; }

        public QuestState Previous { get; }

        public QuestState State { get; }

        public override string ToString() => Quest + ": " + Previous + " -> " + State;
    }

    /// <summary>A quest chain went from one state to another.</summary>
    public readonly struct QuestChainChange
    {
        public QuestChainChange(QuestChainDefinition chain, QuestChainState previous, QuestChainState state)
        {
            Chain = chain;
            Previous = previous;
            State = state;
        }

        public QuestChainDefinition Chain { get; }

        public QuestChainState Previous { get; }

        public QuestChainState State { get; }

        public override string ToString() => Chain + ": " + Previous + " -> " + State;
    }

    /// <summary>
    /// The quests of a running game: what they are (<see cref="QuestDatabase"/>) and where the player is in them (<see cref="QuestJournal"/>).
    /// <code>
    /// var quests = await LoremanQuests.GetAsync();                 // the shared system, loaded the first time
    /// quests.QuestChanged += change => Log(change.Quest.Name + ": " + change.State);
    /// quests.StartChain(mainStory);                                // a QuestChainReference field of a component
    /// quests.CompleteQuest(quests.Find("Meet the guard").Id);
    /// foreach (var quest in quests.ActiveQuests) ...               // for a quest log
    /// PlayerPrefs.SetString("quests", quests.SaveToJson());        // and quests.LoadFromJson(...)
    /// </code>
    /// The actions follow <see cref="IQuestActions"/>: a call that does not fit returns false (so does any call before the quests are loaded).
    /// An exception thrown by a handler of the events is written to the Console; it keeps nobody else from hearing.
    /// </summary>
    public sealed class QuestSystem : IQuestActions, IDisposable
    {
        private readonly QuestDatabase _database;
        private QuestJournal _journal;
        private Task _initialization;
        private bool _disposed;

        /// <param name="database">The quests. It is disposed with the system.</param>
        public QuestSystem(QuestDatabase database)
        {
            _database = database ?? throw new ArgumentNullException(nameof(database));
#if UNITY_EDITOR
            QuestSystemRegistry.Add(this);
#endif
        }

#if UNITY_EDITOR
        /// <summary>Tells the systems of a run apart in the Quest Monitor.</summary>
        internal int RegistryNumber { get; set; }
#endif

        /// <summary>The loading, or null while nobody has called <see cref="InitializeAsync"/>.</summary>
        internal Task Initialization => _initialization;

        /// <summary>A system that reads Addressables and Unity Localization (what the importer made).</summary>
        public static QuestSystem CreateDefault() => new QuestSystem(QuestDatabase.CreateDefault());

        public bool IsReady => _journal != null;

        public QuestDatabase Database => _database;

        /// <summary>The state machine under the system (null until it is ready).</summary>
        public QuestJournal Journal => _journal;

        /// <summary>A quest went from one state to another.</summary>
        public event Action<QuestChange> QuestChanged;

        /// <summary>A chain was started, completed, failed or reset.</summary>
        public event Action<QuestChainChange> ChainChanged;

        /// <summary>A save was loaded: draw everything again. The changes the build made to what was saved follow as ordinary events.</summary>
        public event Action Restored;

        /// <summary>The player changed the language: read the names and descriptions again.</summary>
        public event Action TextsChanged;

        /// <summary>Loads the quests (once; later calls give the same task, unless it failed: then it is tried again).</summary>
        public Task InitializeAsync(CancellationToken cancellationToken = default)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(QuestSystem));
            if (_initialization == null || _initialization.IsFaulted || _initialization.IsCanceled) _initialization = InitializeCoreAsync(cancellationToken);
            return _initialization;
        }

        private async Task InitializeCoreAsync(CancellationToken cancellationToken)
        {
#if UNITY_EDITOR
            try
            {
                await LoadQuestsAsync(cancellationToken);
            }
            finally
            {
                QuestSystemRegistry.Notify(); // loaded or not: the monitor shows it, and listens before the code that awaits goes on
            }
#else
            await LoadQuestsAsync(cancellationToken);
#endif
        }

        private async Task LoadQuestsAsync(CancellationToken cancellationToken)
        {
            await _database.InitializeAsync(cancellationToken);
            if (_disposed) throw new OperationCanceledException("Loreman: the quest system was disposed while it was loading.");
            var journal = new QuestJournal(_database.ChainData);
            journal.QuestChanged += OnQuestChanged;
            journal.ChainChanged += OnChainChanged;
            journal.Restored += OnRestored;
            _database.TextsChanged += OnTextsChanged;
            _journal = journal;
        }

        // ── asking ──

        public IReadOnlyList<QuestChainDefinition> Chains => _database.Chains;

        public IReadOnlyList<QuestDefinition> Quests => _database.Quests;

        /// <summary>The quests that are active now.</summary>
        public IReadOnlyList<QuestDefinition> ActiveQuests => QuestsIn(QuestState.Active);

        /// <summary>The quests that are in this state now, in the order of <see cref="Quests"/> (a new list each time; empty before the quests are loaded).</summary>
        public IReadOnlyList<QuestDefinition> QuestsIn(QuestState state) =>
            _journal == null ? new List<QuestDefinition>() : _database.Quests.Where(q => StateOf(q) == state).ToList();

        /// <summary>The chains that are in this state now, in the order of <see cref="Chains"/> (a new list each time; empty before the quests are loaded).</summary>
        public IReadOnlyList<QuestChainDefinition> ChainsIn(QuestChainState state) =>
            _journal == null ? new List<QuestChainDefinition>() : _database.Chains.Where(c => StateOf(c) == state).ToList();

        public bool TryGet(Guid questId, out QuestDefinition quest) => _database.TryGet(questId, out quest);

        public bool TryGetChain(Guid chainId, out QuestChainDefinition chain) => _database.TryGetChain(chainId, out chain);

        /// <summary>The quest with this id. Throws when there is none: use <see cref="TryGet"/> to ask.</summary>
        public QuestDefinition Get(Guid questId) => _database.Get(questId);

        public QuestDefinition Get(QuestReference reference) => _database.Get(reference.Guid);

        public QuestChainDefinition Get(QuestChainReference reference) => _database.GetChain(reference.Guid);

        public QuestChainDefinition GetChain(Guid chainId) => _database.GetChain(chainId);

        /// <summary>The first quest with this name in the current language (case does not matter), or null.</summary>
        public QuestDefinition Find(string name) => _database.Find(name);

        /// <summary>The first chain with this name in the current language (case does not matter), or null.</summary>
        public QuestChainDefinition FindChain(string name) => _database.FindChain(name);

        /// <summary>The state of a quest; <see cref="QuestState.Locked"/> for one the project does not have.</summary>
        public QuestState StateOf(Guid questId) => _journal?.StateOfQuest(questId) ?? QuestState.Locked;

        public QuestState StateOf(QuestReference reference) => StateOf(reference.Guid);

        public QuestState StateOf(QuestDefinition quest) => StateOf((quest ?? throw new ArgumentNullException(nameof(quest))).Id);

        /// <summary>The state of a chain; <see cref="QuestChainState.NotStarted"/> for one the project does not have.</summary>
        public QuestChainState StateOfChain(Guid chainId) => _journal?.StateOfChain(chainId) ?? QuestChainState.NotStarted;

        public QuestChainState StateOf(QuestChainReference reference) => StateOfChain(reference.Guid);

        public QuestChainState StateOf(QuestChainDefinition chain) => StateOfChain((chain ?? throw new ArgumentNullException(nameof(chain))).Id);

        // ── acting ──

        public bool StartChain(Guid chainId) => _journal != null && _journal.StartChain(chainId);

        public bool StartQuest(Guid questId) => _journal != null && _journal.StartQuest(questId);

        public bool CompleteQuest(Guid questId) => _journal != null && _journal.CompleteQuest(questId);

        public bool FailQuest(Guid questId) => _journal != null && _journal.FailQuest(questId);

        public bool FailChain(Guid chainId) => _journal != null && _journal.FailChain(chainId);

        public void ResetChain(Guid chainId) => _journal?.ResetChain(chainId);

        // ── saving ──

        /// <summary>The state of the quests, to keep in a save. Only once the system is ready.</summary>
        public QuestSave Save() => Ready().Save();

        /// <summary>Replaces the state with a saved one (see <see cref="QuestJournal.Load"/>: a save of an older build is worked out again).</summary>
        public void Load(QuestSave save) => Ready().Load(save);

        public string SaveToJson() => JsonUtility.ToJson(Save());

        public void LoadFromJson(string json)
        {
            if (string.IsNullOrEmpty(json)) throw new ArgumentException("There is nothing to load.", nameof(json));
            var save = JsonUtility.FromJson<QuestSave>(json) ?? throw new ArgumentException("This is not a saved state of the quests.", nameof(json));
            if (save.version > QuestSave.CurrentVersion) throw new ArgumentException("The save was made by a newer version of the Loreman package.", nameof(json));
            Load(save);
        }

        // saving or loading before the quests are there would quietly lose the player's progress, so it is an error
        private QuestJournal Ready() =>
            _journal ?? throw new InvalidOperationException("Loreman: the quests are not loaded yet. Await InitializeAsync().");

        // ── events ──

        private void OnQuestChanged(QuestStateChange change)
        {
            if (_database.TryGet(change.QuestId, out var quest)) Raise(QuestChanged, new QuestChange(quest, change.Previous, change.State));
        }

        private void OnChainChanged(QuestChainStateChange change)
        {
            if (_database.TryGetChain(change.ChainId, out var chain)) Raise(ChainChanged, new QuestChainChange(chain, change.Previous, change.State));
        }

        private void OnRestored() => Raise(Restored);

        private void OnTextsChanged() => Raise(TextsChanged);

        private static void Raise<T>(Action<T> handlers, T value)
        {
            if (handlers == null) return;
            foreach (var handler in handlers.GetInvocationList())
            {
                try
                {
                    ((Action<T>)handler)(value);
                }
                catch (Exception e)
                {
                    Debug.LogException(e);
                }
            }
        }

        private static void Raise(Action handlers)
        {
            if (handlers == null) return;
            foreach (var handler in handlers.GetInvocationList())
            {
                try
                {
                    ((Action)handler)();
                }
                catch (Exception e)
                {
                    Debug.LogException(e);
                }
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_journal != null)
            {
                _journal.QuestChanged -= OnQuestChanged;
                _journal.ChainChanged -= OnChainChanged;
                _journal.Restored -= OnRestored;
                _journal = null;
            }
            _database.TextsChanged -= OnTextsChanged;
            _database.Dispose();
#if UNITY_EDITOR
            QuestSystemRegistry.Remove(this);
#endif
        }
    }
}
