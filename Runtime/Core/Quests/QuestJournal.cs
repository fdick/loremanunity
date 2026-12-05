using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;

namespace Loreman.Quests
{
    /// <summary>
    /// The state of every quest and chain, and the rules that change it (Loreman's docs/QUESTS.md, “Runtime semantics”). Plain C#: no scene objects, no texts.
    /// <code>
    /// var journal = new QuestJournal(QuestsReader.Read(bytes).Chains);
    /// journal.QuestChanged += change => ...;
    /// journal.StartChain(chainId);
    /// journal.CompleteQuest(questId);
    /// </code>
    /// <para>
    /// A chain is completed once every quest that is not optional is over (the optional ones still open are cancelled). A chain with no such quest is completed only
    /// when every quest is over, and an empty chain at once.
    /// </para>
    /// <para>
    /// Events are raised after a call has changed everything it changes, in the order of the changes. A handler may call the journal again: the call takes effect at once,
    /// and its events follow the ones that are still waiting (a change tells what happened; ask the journal for how things are now).
    /// </para>
    /// </summary>
    public sealed class QuestJournal : IQuestActions
    {
        // more events than this from one call means handlers that undo and redo each other for ever: better an error than a frozen game
        private const int MaxNotices = 100000;

        private sealed class Chain
        {
            public QuestChainData Data;
            public QuestChainState State;
            public QuestState[] Quests;
            public int[] Order;
            public List<QuestLinkData>[] Incoming;
            public bool[] HandlesFailure;
            public bool HasRequired;
        }

        private readonly struct Slot
        {
            public Slot(Chain chain, int index)
            {
                Chain = chain;
                Index = index;
            }

            public Chain Chain { get; }

            public int Index { get; }
        }

        private enum NoticeKind { Quest, Chain, Restored }

        private readonly struct Notice
        {
            public Notice(NoticeKind kind, QuestStateChange quest = default, QuestChainStateChange chain = default)
            {
                Kind = kind;
                Quest = quest;
                Chain = chain;
            }

            public NoticeKind Kind { get; }

            public QuestStateChange Quest { get; }

            public QuestChainStateChange Chain { get; }
        }

        private enum Verdict { Wait, Unlock, Dead }

        private readonly List<QuestChainData> _data = new List<QuestChainData>();
        private readonly List<Chain> _chains = new List<Chain>();
        private readonly Dictionary<Guid, Chain> _byChain = new Dictionary<Guid, Chain>();
        private readonly Dictionary<Guid, Slot> _byQuest = new Dictionary<Guid, Slot>();
        private readonly Queue<Notice> _notices = new Queue<Notice>();
        private bool _delivering;

        /// <param name="chains">The chains as the build holds them. Of two chains with one id the first counts, and so for quests.</param>
        public QuestJournal(IEnumerable<QuestChainData> chains)
        {
            if (chains == null) throw new ArgumentNullException(nameof(chains));
            foreach (var data in chains)
            {
                if (data == null || _byChain.ContainsKey(data.Id)) continue;
                var chain = Build(data);
                _data.Add(data);
                _chains.Add(chain);
                _byChain[data.Id] = chain;
                for (var i = 0; i < data.Quests.Count; i++)
                    if (!_byQuest.ContainsKey(data.Quests[i].Id)) _byQuest[data.Quests[i].Id] = new Slot(chain, i);
            }
        }

        private static Chain Build(QuestChainData data)
        {
            var count = data.Quests.Count;
            foreach (var l in data.Links)
                if (l.From < 0 || l.From >= count || l.To < 0 || l.To >= count) throw new ArgumentException("A link of a quest chain joins quests that are not there.");
            var order = QuestGraph.Order(count, data.Links) ?? throw new ArgumentException("A quest chain leads back to itself.");
            var chain = new Chain
            {
                Data = data,
                Quests = new QuestState[count],
                Order = order,
                Incoming = new List<QuestLinkData>[count],
                HandlesFailure = new bool[count],
            };
            for (var i = 0; i < count; i++)
            {
                chain.Incoming[i] = new List<QuestLinkData>();
                if (!data.Quests[i].Optional) chain.HasRequired = true;
            }
            foreach (var l in data.Links)
            {
                chain.Incoming[l.To].Add(l);
                if (l.When == QuestLinkWhen.Failed) chain.HandlesFailure[l.From] = true;
            }
            return chain;
        }

        /// <summary>A quest went from one state to another.</summary>
        public event Action<QuestStateChange> QuestChanged;

        /// <summary>A chain went from one state to another. The quests of the call that changed it are already told of.</summary>
        public event Action<QuestChainStateChange> ChainChanged;

        /// <summary>A save was loaded: everything may be different, so draw it again. The changes the build made to what was saved follow as ordinary events.</summary>
        public event Action Restored;

        public IReadOnlyList<QuestChainData> Chains => _data;

        public bool ContainsChain(Guid chainId) => _byChain.ContainsKey(chainId);

        public bool ContainsQuest(Guid questId) => _byQuest.ContainsKey(questId);

        /// <summary>The state of a chain; <see cref="QuestChainState.NotStarted"/> for one the journal does not know.</summary>
        public QuestChainState StateOfChain(Guid chainId) => _byChain.TryGetValue(chainId, out var chain) ? chain.State : QuestChainState.NotStarted;

        /// <summary>The state of a quest; <see cref="QuestState.Locked"/> for one the journal does not know.</summary>
        public QuestState StateOfQuest(Guid questId) => _byQuest.TryGetValue(questId, out var slot) ? slot.Chain.Quests[slot.Index] : QuestState.Locked;

        /// <summary>The chain a quest belongs to, or <see cref="Guid.Empty"/>.</summary>
        public Guid ChainOf(Guid questId) => _byQuest.TryGetValue(questId, out var slot) ? slot.Chain.Data.Id : Guid.Empty;

        // ── actions ──

        public bool StartChain(Guid chainId)
        {
            if (!_byChain.TryGetValue(chainId, out var chain) || chain.State != QuestChainState.NotStarted) return false;
            SetChain(chain, QuestChainState.Active);
            Advance(chain);
            Deliver();
            return true;
        }

        public bool StartQuest(Guid questId)
        {
            if (!_byQuest.TryGetValue(questId, out var slot) || slot.Chain.Quests[slot.Index] != QuestState.Available) return false;
            SetQuest(slot.Chain, slot.Index, QuestState.Active);
            Deliver();
            return true;
        }

        public bool CompleteQuest(Guid questId)
        {
            if (!_byQuest.TryGetValue(questId, out var slot) || slot.Chain.Quests[slot.Index] != QuestState.Active) return false;
            SetQuest(slot.Chain, slot.Index, QuestState.Completed);
            Advance(slot.Chain);
            Deliver();
            return true;
        }

        public bool FailQuest(Guid questId)
        {
            if (!_byQuest.TryGetValue(questId, out var slot) || slot.Chain.Quests[slot.Index] != QuestState.Active) return false;
            var chain = slot.Chain;
            SetQuest(chain, slot.Index, QuestState.Failed);
            if (!chain.Data.Quests[slot.Index].Optional && !chain.HandlesFailure[slot.Index]) End(chain, QuestChainState.Failed);
            else Advance(chain);
            Deliver();
            return true;
        }

        public bool FailChain(Guid chainId)
        {
            if (!_byChain.TryGetValue(chainId, out var chain) || chain.State != QuestChainState.Active) return false;
            End(chain, QuestChainState.Failed);
            Deliver();
            return true;
        }

        public void ResetChain(Guid chainId)
        {
            if (!_byChain.TryGetValue(chainId, out var chain)) return;
            foreach (var i in chain.Order) SetQuest(chain, i, QuestState.Locked);
            SetChain(chain, QuestChainState.NotStarted);
            Deliver();
        }

        // ── the rules ──

        /// <summary>Follows the links of an active chain. In topological order one pass is enough: a cancellation reaches everything after it.</summary>
        private void Advance(Chain chain)
        {
            if (chain.State != QuestChainState.Active) return;
            foreach (var i in chain.Order)
            {
                if (chain.Quests[i] != QuestState.Locked) continue;
                switch (Judge(chain, chain.Quests, i))
                {
                    case Verdict.Unlock:
                        SetQuest(chain, i, chain.Data.Quests[i].Start == QuestStartMode.Auto ? QuestState.Active : QuestState.Available);
                        break;
                    case Verdict.Dead:
                        SetQuest(chain, i, QuestState.Cancelled);
                        break;
                }
            }
            if (IsDone(chain, chain.Quests)) End(chain, QuestChainState.Completed);
        }

        private static Verdict Judge(Chain chain, QuestState[] states, int quest)
        {
            var incoming = chain.Incoming[quest];
            if (incoming.Count == 0) return Verdict.Unlock;
            var satisfied = 0;
            var dead = 0;
            foreach (var l in incoming)
            {
                var from = states[l.From];
                if (Satisfies(l.When, from)) satisfied++;
                else if (from.IsFinal()) dead++;
            }
            if (chain.Data.Quests[quest].Join == QuestJoin.Any)
                return satisfied > 0 ? Verdict.Unlock : dead == incoming.Count ? Verdict.Dead : Verdict.Wait;
            return dead > 0 ? Verdict.Dead : satisfied == incoming.Count ? Verdict.Unlock : Verdict.Wait;
        }

        /// <summary>A link is satisfied once the quest it leaves has reached the outcome it waits for.</summary>
        internal static bool Satisfies(QuestLinkWhen when, QuestState from) => from == (when == QuestLinkWhen.Completed ? QuestState.Completed : QuestState.Failed);

        private static bool IsDone(Chain chain, QuestState[] states)
        {
            for (var i = 0; i < states.Length; i++)
                if (!states[i].IsFinal() && (!chain.HasRequired || !chain.Data.Quests[i].Optional)) return false;
            return true;
        }

        /// <summary>The chain is over: what is still open is cancelled.</summary>
        private void End(Chain chain, QuestChainState state)
        {
            foreach (var i in chain.Order)
                if (!chain.Quests[i].IsFinal()) SetQuest(chain, i, QuestState.Cancelled);
            SetChain(chain, state);
        }

        private void SetQuest(Chain chain, int index, QuestState state)
        {
            var previous = chain.Quests[index];
            if (previous == state) return;
            chain.Quests[index] = state;
            _notices.Enqueue(new Notice(NoticeKind.Quest, new QuestStateChange(chain.Data.Id, chain.Data.Quests[index].Id, previous, state)));
        }

        private void SetChain(Chain chain, QuestChainState state)
        {
            var previous = chain.State;
            if (previous == state) return;
            chain.State = state;
            _notices.Enqueue(new Notice(NoticeKind.Chain, chain: new QuestChainStateChange(chain.Data.Id, previous, state)));
        }

        // ── events ──

        /// <summary>Raises what is waiting. A call made by a handler only adds to the queue: the outermost call delivers, so events never nest and keep their order.</summary>
        private void Deliver()
        {
            if (_delivering) return;
            _delivering = true;
            ExceptionDispatchInfo failure = null;
            try
            {
                var delivered = 0;
                while (_notices.Count > 0)
                {
                    if (++delivered > MaxNotices)
                    {
                        _notices.Clear();
                        throw new InvalidOperationException("Loreman: the handlers of the quest events keep changing the quests. Does one reset and start a chain for ever?");
                    }
                    var notice = _notices.Dequeue();
                    switch (notice.Kind)
                    {
                        case NoticeKind.Quest:
                            Raise(QuestChanged, notice.Quest, ref failure);
                            break;
                        case NoticeKind.Chain:
                            Raise(ChainChanged, notice.Chain, ref failure);
                            break;
                        default:
                            RaiseRestored(ref failure);
                            break;
                    }
                }
            }
            finally
            {
                _delivering = false;
            }
            failure?.Throw(); // a handler that threw does not keep the others from hearing, but its error is not swallowed
        }

        private static void Raise<T>(Action<T> handlers, T value, ref ExceptionDispatchInfo failure)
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
                    failure = failure ?? ExceptionDispatchInfo.Capture(e);
                }
            }
        }

        private void RaiseRestored(ref ExceptionDispatchInfo failure)
        {
            if (Restored == null) return;
            foreach (var handler in Restored.GetInvocationList())
            {
                try
                {
                    ((Action)handler)();
                }
                catch (Exception e)
                {
                    failure = failure ?? ExceptionDispatchInfo.Capture(e);
                }
            }
        }

        // ── save and load ──

        /// <summary>The state of every chain that is started, to be given back to <see cref="Load"/>.</summary>
        public QuestSave Save()
        {
            var save = new QuestSave();
            foreach (var chain in _chains)
            {
                if (chain.State == QuestChainState.NotStarted) continue;
                var saved = new QuestChainSave { id = chain.Data.Id.ToString("D"), state = chain.State };
                for (var i = 0; i < chain.Quests.Length; i++)
                    if (chain.Quests[i] != QuestState.Locked) saved.quests.Add(new QuestEntrySave { id = chain.Data.Quests[i].Id.ToString("D"), state = chain.Quests[i] });
                save.chains.Add(saved);
            }
            return save;
        }

        /// <summary>
        /// Replaces the whole state with a saved one, which may come from an older build. Chains and quests the build no longer has are ignored.
        /// <para>
        /// What the player did is kept: a completed or failed quest stays so, and so does a chain that had ended (what was added to it since is cancelled).
        /// A running chain is worked out again over the links as they are now: which quests are locked, available, active or cancelled, and whether the chain is over.
        /// </para>
        /// <see cref="Restored"/> is raised, then an event for each quest or chain that this build puts in another state than the save had.
        /// </summary>
        public void Load(QuestSave save)
        {
            if (save == null) throw new ArgumentNullException(nameof(save));
            var chainStates = new Dictionary<Guid, QuestChainState>();
            var questStates = new Dictionary<Guid, QuestState>();
            foreach (var c in save.chains ?? new List<QuestChainSave>())
            {
                if (c == null || !Guid.TryParse(c.id, out var chainId) || !Enum.IsDefined(typeof(QuestChainState), c.state)) continue;
                chainStates[chainId] = c.state;
                foreach (var q in c.quests ?? new List<QuestEntrySave>())
                    if (q != null && Guid.TryParse(q.id, out var questId) && Enum.IsDefined(typeof(QuestState), q.state)) questStates[questId] = q.state;
            }

            _notices.Clear(); // a load made by a handler: what was waiting is about a state that is gone
            _notices.Enqueue(new Notice(NoticeKind.Restored));
            foreach (var chain in _chains)
            {
                chainStates.TryGetValue(chain.Data.Id, out var savedChain);
                Array.Clear(chain.Quests, 0, chain.Quests.Length);
                chain.State = QuestChainState.NotStarted;
                if (savedChain == QuestChainState.NotStarted) continue;

                var saved = new QuestState[chain.Quests.Length];
                for (var i = 0; i < saved.Length; i++) questStates.TryGetValue(chain.Data.Quests[i].Id, out saved[i]);
                var states = Restore(chain, savedChain, saved, out var state);

                // the changes are told as if the save had been the state before
                Array.Copy(saved, chain.Quests, saved.Length);
                chain.State = savedChain;
                foreach (var i in chain.Order) SetQuest(chain, i, states[i]);
                SetChain(chain, state);
            }
            Deliver();
        }

        private static QuestState[] Restore(Chain chain, QuestChainState savedChain, QuestState[] saved, out QuestChainState state)
        {
            var states = new QuestState[saved.Length];
            var chainFailed = false;
            foreach (var i in chain.Order)
            {
                if (saved[i] == QuestState.Completed || saved[i] == QuestState.Failed)
                {
                    states[i] = saved[i];
                    if (saved[i] == QuestState.Failed && !chain.Data.Quests[i].Optional && !chain.HandlesFailure[i]) chainFailed = true;
                }
                else if (savedChain != QuestChainState.Active)
                {
                    states[i] = QuestState.Cancelled;
                }
                else
                {
                    var verdict = Judge(chain, states, i);
                    if (verdict == Verdict.Dead) states[i] = QuestState.Cancelled;
                    else if (verdict == Verdict.Wait) states[i] = QuestState.Locked;
                    else if (saved[i] == QuestState.Active || chain.Data.Quests[i].Start == QuestStartMode.Auto) states[i] = QuestState.Active;
                    else states[i] = QuestState.Available;
                }
            }

            state = savedChain;
            if (savedChain != QuestChainState.Active) return states;
            if (chainFailed) state = QuestChainState.Failed;
            else if (IsDone(chain, states)) state = QuestChainState.Completed;
            if (state != QuestChainState.Active)
                for (var i = 0; i < states.Length; i++)
                    if (!states[i].IsFinal()) states[i] = QuestState.Cancelled;
            return states;
        }
    }
}
