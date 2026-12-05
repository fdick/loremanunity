using System;
using System.Collections.Generic;
using System.Linq;
using Loreman.Quests;

namespace Loreman.Dialogues.Editor
{
    /// <summary>Why the Quest Monitor shows quests, or why it cannot.</summary>
    internal enum QuestMonitorStatus
    {
        NotPlaying,
        NoSystem,
        NotLoaded,
        Loading,
        LoadFailed,
        NoQuests,
        Ready,
    }

    /// <summary>A quest as the monitor lists it, with what its buttons would do now.</summary>
    internal sealed class QuestMonitorQuest
    {
        public QuestDefinition Quest { get; set; }

        public string Name { get; set; }

        public QuestState State { get; set; }

        /// <summary>What a locked quest waits for, or an empty string.</summary>
        public string WaitingFor { get; set; }

        public bool CanStart { get; set; }

        public bool CanComplete { get; set; }

        public bool CanFail { get; set; }
    }

    /// <summary>A chain as the monitor lists it. <see cref="Quests"/> are the ones that pass the filters; the counts are of all of them.</summary>
    internal sealed class QuestMonitorChain
    {
        public QuestChainDefinition Chain { get; set; }

        public string Name { get; set; }

        public QuestChainState State { get; set; }

        public List<QuestMonitorQuest> Quests { get; set; }

        public int Total { get; set; }

        /// <summary>The quests that are over: completed, failed or cancelled.</summary>
        public int Over { get; set; }

        public bool CanStart { get; set; }

        public bool CanFail { get; set; }

        public bool CanReset { get; set; }
    }

    internal sealed class QuestMonitorLogEntry
    {
        public QuestMonitorLogEntry(DateTime time, string text)
        {
            Time = time;
            Text = text;
        }

        public DateTime Time { get; }

        public string Text { get; }

        public override string ToString() => Time.ToString("HH:mm:ss") + "   " + Text;
    }

    /// <summary>
    /// What the Quest Monitor shows and does: which system, which chains and quests pass the filters, what each button would do, and what changed lately.
    /// It draws nothing, so it is tested without a window. It hears the events of the system it shows and raises <see cref="Changed"/>; it asks for nothing on its own.
    /// </summary>
    internal sealed class QuestMonitorModel : IDisposable
    {
        public const int LogLimit = 50;

        private readonly Func<DateTime> _clock;
        private readonly HashSet<QuestState> _hidden = new HashSet<QuestState>();
        private readonly List<QuestMonitorLogEntry> _log = new List<QuestMonitorLogEntry>();
        private QuestSystem _current;
        private bool _chosen;
        private string _search = string.Empty;
        private bool _onlyActive;

        public QuestMonitorModel(Func<DateTime> clock = null)
        {
            _clock = clock ?? (() => DateTime.Now);
        }

        /// <summary>Something that is shown is different.</summary>
        public event Action Changed;

        /// <summary>The system that is shown, or null.</summary>
        public QuestSystem Current => _current;

        /// <summary>The latest changes of the shown system, the newest first (at most <see cref="LogLimit"/>).</summary>
        public IReadOnlyList<QuestMonitorLogEntry> Log => _log;

        // ── which system ──

        /// <summary>
        /// The systems that are alive now. A system that was picked by <see cref="Choose"/> stays shown while it is alive; otherwise the shared one is shown,
        /// else the one shown so far, else a loaded one.
        /// </summary>
        public void Follow(IReadOnlyList<QuestSystem> alive, QuestSystem shared)
        {
            if (!_chosen || !alive.Contains(_current))
            {
                _chosen = false;
                var next = shared != null && alive.Contains(shared) ? shared
                    : alive.Contains(_current) ? _current
                    : alive.FirstOrDefault(s => s.IsReady) ?? alive.FirstOrDefault();
                Attach(next);
            }
            Notify();
        }

        /// <summary>The person picked this system.</summary>
        public void Choose(QuestSystem system)
        {
            _chosen = system != null;
            Attach(system);
            Notify();
        }

        // the log is of one system: another one starts it anew, losing the system (the end of Play Mode) leaves it to be read
        private void Attach(QuestSystem system)
        {
            if (ReferenceEquals(system, _current)) return;
            Detach();
            _current = system;
            if (system == null) return;
            _log.Clear();
            system.QuestChanged += OnQuestChanged;
            system.ChainChanged += OnChainChanged;
            system.Restored += OnRestored;
            system.TextsChanged += Notify;
        }

        private void Detach()
        {
            if (_current == null) return;
            _current.QuestChanged -= OnQuestChanged;
            _current.ChainChanged -= OnChainChanged;
            _current.Restored -= OnRestored;
            _current.TextsChanged -= Notify;
            _current = null;
        }

        public QuestMonitorStatus Status(bool playing)
        {
            if (!playing) return QuestMonitorStatus.NotPlaying;
            if (_current == null) return QuestMonitorStatus.NoSystem;
            if (_current.IsReady) return _current.Chains.Count == 0 ? QuestMonitorStatus.NoQuests : QuestMonitorStatus.Ready;
            var loading = _current.Initialization;
            if (loading == null) return QuestMonitorStatus.NotLoaded;
            return loading.IsFaulted || loading.IsCanceled ? QuestMonitorStatus.LoadFailed : QuestMonitorStatus.Loading;
        }

        /// <summary>Why the loading of the shown system failed, or an empty string.</summary>
        public string LoadError => _current?.Initialization?.Exception?.GetBaseException().Message ?? string.Empty;

        /// <summary>The name of a system in the list of systems.</summary>
        /// <param name="owner">The name of the object whose component uses a system of its own, or null.</param>
        public static string Label(QuestSystem system, QuestSystem shared, string owner = null)
        {
            var who = ReferenceEquals(system, shared) ? "Shared (LoremanQuests)"
                : string.IsNullOrEmpty(owner) ? "Quest system #" + system.RegistryNumber
                : "System #" + system.RegistryNumber + " of " + owner;
            string what;
            if (!system.IsReady) what = "not loaded";
            else
            {
                var projects = system.Chains.Select(c => c.Catalog.ProjectName).Where(n => !string.IsNullOrWhiteSpace(n)).Distinct().ToList();
                what = (projects.Count > 0 ? string.Join(", ", projects) + ", " : string.Empty) + system.Chains.Count + " chain(s)";
            }
            return who + " - " + what;
        }

        // ── the filters ──

        /// <summary>Words that must all be in the name of the quest or of its chain, in any order, ignoring case.</summary>
        public string Search
        {
            get => _search;
            set
            {
                value = value ?? string.Empty;
                if (value == _search) return;
                _search = value;
                Notify();
            }
        }

        /// <summary>Shows only the active quests, whatever the states picked (they are kept for afterwards).</summary>
        public bool OnlyActive
        {
            get => _onlyActive;
            set
            {
                if (value == _onlyActive) return;
                _onlyActive = value;
                Notify();
            }
        }

        public bool IsShown(QuestState state) => !_hidden.Contains(state);

        public void SetShown(QuestState state, bool shown)
        {
            if (shown ? _hidden.Remove(state) : _hidden.Add(state)) Notify();
        }

        public bool IsFiltering => _onlyActive || _hidden.Count > 0 || !string.IsNullOrWhiteSpace(_search);

        /// <summary>How many quests of the shown system are in this state (the filters do not change it).</summary>
        public int Count(QuestState state) => _current?.QuestsIn(state).Count ?? 0;

        // ── what is listed ──

        /// <summary>The chains in the order of the build. While filtering, a chain with no quest that passes is left out.</summary>
        public List<QuestMonitorChain> Chains()
        {
            var list = new List<QuestMonitorChain>();
            if (_current == null || !_current.IsReady) return list;
            var words = _search.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            foreach (var chain in _current.Chains)
            {
                var chainName = Name(chain.Name);
                var quests = new List<QuestMonitorQuest>();
                var over = 0;
                foreach (var quest in chain.Quests)
                {
                    var state = _current.StateOf(quest);
                    if (state.IsFinal()) over++;
                    if (_onlyActive ? state != QuestState.Active : _hidden.Contains(state)) continue;
                    var name = Name(quest.Name);
                    if (!words.All(w => Contains(name, w) || Contains(chainName, w))) continue;
                    quests.Add(new QuestMonitorQuest
                    {
                        Quest = quest,
                        Name = name,
                        State = state,
                        WaitingFor = WaitingFor(_current, quest),
                        CanStart = QuestCommand.StartQuest(quest.Id).CanApply(_current),
                        CanComplete = QuestCommand.Complete(quest.Id).CanApply(_current),
                        CanFail = QuestCommand.Fail(quest.Id).CanApply(_current),
                    });
                }
                if (quests.Count == 0 && IsFiltering) continue;
                list.Add(new QuestMonitorChain
                {
                    Chain = chain,
                    Name = chainName,
                    State = _current.StateOf(chain),
                    Quests = quests,
                    Total = chain.Quests.Count,
                    Over = over,
                    CanStart = QuestCommand.StartChain(chain.Id).CanApply(_current),
                    CanFail = QuestCommand.FailChain(chain.Id).CanApply(_current),
                    CanReset = QuestCommand.ResetChain(chain.Id).CanApply(_current),
                });
            }
            return list;
        }

        /// <summary>What a locked quest waits for: “waits for: Find the key (completed)”. Empty for a quest that is not locked.</summary>
        public static string WaitingFor(QuestSystem system, QuestDefinition quest)
        {
            if (system.StateOf(quest) != QuestState.Locked) return string.Empty;
            if (quest.Predecessors.Count == 0)
                return system.StateOf(quest.Chain) == QuestChainState.NotStarted ? "waits for: the chain to start" : string.Empty;
            // a link that is satisfied is not waited for, and neither is one that can no longer be
            var open = quest.Predecessors
                .Where(p => system.StateOf(p.Quest) is var state && !QuestJournal.Satisfies(p.When, state) && !state.IsFinal())
                .Select(p => Name(p.Quest.Name) + (p.When == QuestLinkWhen.Completed ? " (completed)" : " (failed)"))
                .ToList();
            if (open.Count == 0) return string.Empty;
            var any = quest.Join == QuestJoin.Any && open.Count > 1;
            return (any ? "waits for any of: " : "waits for: ") + string.Join(", ", open);
        }

        public static string Name(string name) => string.IsNullOrEmpty(name) ? "(unnamed)" : name;

        private static bool Contains(string text, string word) => text.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0;

        // ── acting ──

        /// <summary>Does what a button of the monitor asks, on the shown system. False when it would change nothing.</summary>
        public bool Run(QuestCommand command) => command.CanApply(_current) && command.Apply(_current);

        // ── what changed ──

        public void ClearLog()
        {
            if (_log.Count == 0) return;
            _log.Clear();
            Notify();
        }

        private void OnQuestChanged(QuestChange change) =>
            Add(Name(change.Quest.Name) + "  [" + Name(change.Quest.Chain.Name) + "]:  " + change.Previous + " → " + change.State);

        private void OnChainChanged(QuestChainChange change) =>
            Add("Chain " + Name(change.Chain.Name) + ":  " + change.Previous + " → " + change.State);

        private void OnRestored() => Add("A save was loaded");

        private void Add(string text)
        {
            _log.Insert(0, new QuestMonitorLogEntry(_clock(), text));
            if (_log.Count > LogLimit) _log.RemoveRange(LogLimit, _log.Count - LogLimit);
            Notify();
        }

        private void Notify() => Changed?.Invoke();

        public void Dispose() => Detach();
    }
}
