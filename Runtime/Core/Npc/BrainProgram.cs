using System;
using System.Collections.Generic;

namespace Loreman.Npc
{
    /// <summary>
    /// A brain, expanded and flat: states, transitions, conditions and memory layout, all by index. It never changes and every <see cref="NpcInstance"/> that runs it shares it;
    /// what differs between NPCs is in the instance. Made by <see cref="BrainBuilder"/>.
    /// </summary>
    public sealed class BrainProgram
    {
        private const int Ambiguous = -2;

        internal readonly BrainState[] States;
        internal readonly BrainTransition[] Transitions;
        internal readonly NpcConditionOp[] Conditions;
        internal readonly NpcOperand[] Operands;
        internal readonly NpcValue[] Constants;
        internal readonly NpcEffect[] Effects;
        internal readonly NpcActionType[] Actions;
        internal readonly NpcQueryType[] Queries;
        internal readonly NpcEventType[] Events;
        internal readonly BrainVariable[] Variables;

        internal readonly int NumberSlots;
        internal readonly int ReferenceSlots;
        internal readonly int ObjectSlots;
        internal readonly int PointSlots;
        internal readonly int CooldownSlots;
        internal readonly int CounterSlots;
        internal readonly int ResumeSlots;
        internal readonly int BudgetSlots;

        /// <summary>The most states that can be active or suspended at once: the instance allocates them when it is made.</summary>
        internal readonly int MaxFrames;

        private readonly Dictionary<Guid, int> _events = new Dictionary<Guid, int>();
        private readonly Dictionary<long, int> _variableKeys = new Dictionary<long, int>();
        private readonly Dictionary<long, int> _stateKeys = new Dictionary<long, int>();
        private readonly Dictionary<long, int> _transitionKeys = new Dictionary<long, int>();
        private readonly Dictionary<string, int> _statePaths = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _stateNames = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _variablePaths = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _variableNames = new Dictionary<string, int>(StringComparer.Ordinal);

        internal BrainProgram(BrainData data)
        {
            BrainValidator.Validate(data); // also works out which brain each state belongs to
            Name = data.Name;
            States = data.States;
            Transitions = data.Transitions;
            Conditions = data.Conditions;
            Operands = data.Operands;
            Constants = data.Constants;
            Effects = data.Effects;
            Actions = data.Actions;
            Queries = data.Queries;
            Events = data.Events;
            Variables = data.Variables;

            for (var i = 0; i < Events.Length; i++) _events[Events[i].Id] = i;

            var resets = new List<int>[States.Length];
            var counters = new List<int>[States.Length];
            var cooldowns = new List<int>[States.Length];
            foreach (var v in Variables)
            {
                _variableKeys[v.Key] = v.Index;
                v.Path = v.Scope == NpcScope.Local && v.Owner > 0 ? States[v.Owner].Path + "/" + v.Name : v.Name;
                _variablePaths[v.Path] = v.Index;
                Remember(_variableNames, v.Name, v.Index);
                v.Storage = StorageOf(v.Type);
                if (v.Scope == NpcScope.Shared) continue;
                switch (v.Storage)
                {
                    case NpcStorage.Number: v.Slot = NumberSlots++; break;
                    case NpcStorage.Reference: v.Slot = ReferenceSlots++; break;
                    case NpcStorage.Object: v.Slot = ObjectSlots++; break;
                    default: v.Slot = PointSlots++; break;
                }
                if (v.Scope == NpcScope.Local && !v.Keep) Add(resets, v.Owner, v.Index);
            }

            foreach (var s in States) _stateKeys[s.Key] = s.Index;
            foreach (var t in Transitions)
            {
                _transitionKeys[t.Key] = t.Index;
                t.CanKeep = t.Kind == NpcTransitionKind.Global && t.EventIndex < 0 && !t.Has(NpcTransitionFlags.Reenter) && !Passes(t);
                if (t.Cooldown > 0)
                {
                    t.CooldownSlot = CooldownSlots++;
                    if (t.CooldownFrom == NpcCooldownFrom.Exit && t.To >= 0) Add(cooldowns, t.To, t.Index);
                }
                if (t.MaxFires > 0)
                {
                    t.CounterSlot = CounterSlots++;
                    if (t.FiresScope == NpcFiresScope.Level) Add(counters, t.Level, t.CounterSlot);
                }
            }

            foreach (var s in States)
            {
                s.IsBranch = s.Parent >= 0 && States[s.Parent].Kind == NpcStateKind.Parallel;
                if ((s.Flags & NpcStateFlags.Resume) != 0) s.ResumeSlot = ResumeSlots++;
                if (s.Index == 0 || s.IsBranch) s.BudgetSlot = BudgetSlots++;
                s.ResetVariables = resets[s.Index]?.ToArray() ?? Array.Empty<int>();
                s.LevelCounters = counters[s.Index]?.ToArray() ?? Array.Empty<int>();
                s.ExitCooldowns = cooldowns[s.Index]?.ToArray() ?? Array.Empty<int>();
                if (s.Index == 0) continue;
                _statePaths[s.Path] = s.Index;
                Remember(_stateNames, s.Name, s.Index);
            }

            MaxFrames = CountFrames();
        }

        public string Name { get; }

        /// <summary>State 0 is the root: the graph of the brain itself.</summary>
        public int StateCount => States.Length;

        public int TransitionCount => Transitions.Length;

        public int VariableCount => Variables.Length;

        public BrainState State(int index) => States[index];

        public BrainTransition Transition(int index) => Transitions[index];

        public BrainVariable Variable(int index) => Variables[index];

        public IReadOnlyList<NpcEventType> EventTypes => Events;

        public IReadOnlyList<NpcActionType> ActionTypes => Actions;

        public IReadOnlyList<NpcQueryType> QueryTypes => Queries;

        /// <summary>A state by its path (“Combat/Attack”), or by its name when only one state has it; -1 when there is none or the name is not enough.</summary>
        public int FindState(string pathOrName) => Find(_statePaths, _stateNames, pathOrName);

        /// <summary>A variable by its path (“Rounds/count”), or by its name when only one has it; -1 when there is none or the name is not enough.</summary>
        public int FindVariable(string pathOrName) => Find(_variablePaths, _variableNames, pathOrName);

        public int FindVariable(long key) => _variableKeys.TryGetValue(key, out var index) ? index : -1;

        /// <summary>A state by its stable key (<see cref="BrainState.Key"/>: what a save names it by); -1 when this program has none.</summary>
        public int FindStateByKey(long key) => _stateKeys.TryGetValue(key, out var index) ? index : -1;

        /// <summary>A transition by its stable key (<see cref="BrainTransition.Key"/>); -1 when this program has none.</summary>
        public int FindTransitionByKey(long key) => _transitionKeys.TryGetValue(key, out var index) ? index : -1;

        internal int FindEvent(Guid id) => _events.TryGetValue(id, out var index) ? index : -1;

        private static int Find(Dictionary<string, int> paths, Dictionary<string, int> names, string text)
        {
            if (text == null) return -1;
            if (paths.TryGetValue(text, out var index)) return index;
            return names.TryGetValue(text, out index) && index != Ambiguous ? index : -1;
        }

        /// <summary>The condition asks for a chance (a roll, not something that holds) or the time in the active state (zero again in whatever comes next).</summary>
        private bool Passes(BrainTransition t)
        {
            for (var i = t.Condition.Start; i < t.Condition.End; i++)
                if (Conditions[i].Kind == NpcConditionKind.Chance || Conditions[i].Kind == NpcConditionKind.TimeInState) return true;
            return false;
        }

        private static void Remember(Dictionary<string, int> names, string name, int index) => names[name] = names.ContainsKey(name) ? Ambiguous : index;

        private static void Add(List<int>[] lists, int at, int value) => (lists[at] ?? (lists[at] = new List<int>())).Add(value);

        internal static NpcStorage StorageOf(NpcValueType type)
        {
            if (NpcValueTypes.IsReference(type)) return NpcStorage.Reference;
            if (type == NpcValueType.Text || type == NpcValueType.Entity) return NpcStorage.Object;
            return type == NpcValueType.Position ? NpcStorage.Point : NpcStorage.Number;
        }

        private int CountFrames()
        {
            var size = new int[States.Length];
            for (var i = States.Length - 1; i >= 0; i--) // children come after their parent
            {
                var s = States[i];
                var below = 0;
                for (var c = s.FirstChild; c < s.FirstChild + s.ChildCount; c++) below = s.Kind == NpcStateKind.Parallel ? below + size[c] : Math.Max(below, size[c]);
                size[i] = 1 + below;
            }
            var suspendable = 0;
            foreach (var t in Transitions)
            {
                if (!t.Has(NpcTransitionFlags.Interrupt)) continue;
                var level = States[t.Level];
                for (var c = level.FirstChild; c < level.FirstChild + level.ChildCount; c++) suspendable = Math.Max(suspendable, size[c]);
            }
            return size[0] + NpcLimits.InterruptStack * suspendable;
        }
    }
}
