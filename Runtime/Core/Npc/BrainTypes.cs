using System;
using System.Collections.Generic;

namespace Loreman.Npc
{
    /// <summary>What a state is (Loreman's docs/NPC.ru.md §2.1).</summary>
    public enum NpcStateKind : byte
    {
        /// <summary>Does one action; without one it waits, and only a transition leaves it.</summary>
        Action = 0,

        /// <summary>A graph of its own with a start.</summary>
        Composite = 1,

        /// <summary>2 to 4 branches, each a <see cref="Composite"/>. The first is the main one: when it ends, the parallel ends.</summary>
        Parallel = 2,

        /// <summary>A sub-brain put into the program: a composite with local memory and named exits of its own.</summary>
        SubBrain = 3,

        /// <summary>The end of its level: success, failure, or a named exit of the sub-brain.</summary>
        Exit = 4,
    }

    [Flags]
    public enum NpcStateFlags : byte
    {
        None = 0,

        /// <summary>While the state is not finished, what would leave or suspend it waits, unless the transition is forced.</summary>
        Uninterruptible = 1,

        /// <summary>“Remember step” in Loreman: a composite (a Group) that was left before it finished goes on with its last state when entered again.</summary>
        Resume = 2,
    }

    public enum NpcTransitionKind : byte
    {
        /// <summary>From a state, checked while the state is active.</summary>
        Local = 0,

        /// <summary>From “any state” of a level, checked while the level is active.</summary>
        Global = 1,

        /// <summary>From a state, followed when it has finished.</summary>
        Finish = 2,
    }

    /// <summary>The result a <see cref="NpcTransitionKind.Finish"/> transition waits for.</summary>
    public enum NpcFinishOn : byte
    {
        Success = 0,
        Failure = 1,
        Any = 2,

        /// <summary>One outcome of the action (a success with a name).</summary>
        Outcome = 3,

        /// <summary>One named exit of a sub-brain (a success with a name).</summary>
        Exit = 4,
    }

    /// <summary>From when the cooldown of a transition counts.</summary>
    public enum NpcCooldownFrom : byte
    {
        /// <summary>From entering the target (the moment the transition fires).</summary>
        Enter = 0,

        /// <summary>From leaving the target; while the game is still in it the transition waits.</summary>
        Exit = 1,
    }

    /// <summary>What the limit of fires of a transition counts over.</summary>
    public enum NpcFiresScope : byte
    {
        /// <summary>The whole life of the instance.</summary>
        Instance = 0,

        /// <summary>One activation of the level the transition belongs to.</summary>
        Level = 1,
    }

    [Flags]
    public enum NpcTransitionFlags : byte
    {
        None = 0,

        /// <summary>Global only: the path of the level is suspended, and a transition to “Resume” restores it.</summary>
        Interrupt = 1,

        /// <summary>Fires even through an uninterruptible state.</summary>
        Force = 2,

        /// <summary>Global only: fires although its target is already active, and enters it again.</summary>
        Reenter = 4,
    }

    /// <summary>Where a variable lives.</summary>
    public enum NpcScope : byte
    {
        /// <summary>A parameter of the NPC: transitions and actions only read it.</summary>
        Param = 0,

        /// <summary>Of one brain (each occurrence of a sub-brain has a copy of its own); reset when the brain is entered, unless it is kept.</summary>
        Local = 1,

        /// <summary>Of the instance, for as long as it lives.</summary>
        Npc = 2,

        /// <summary>One for the whole world.</summary>
        Shared = 3,
    }

    public enum NpcCompare : byte
    {
        Equal = 0,
        NotEqual = 1,
        Less = 2,
        LessOrEqual = 3,
        Greater = 4,
        GreaterOrEqual = 5,
    }

    public enum NpcEffectKind : byte
    {
        Set = 0,
        Add = 1,
    }

    // ── the flat parts of a program ──

    internal readonly struct NpcRange
    {
        public NpcRange(int start, int count)
        {
            Start = start;
            Count = count;
        }

        public int Start { get; }

        public int Count { get; }

        public int End => Start + Count;
    }

    internal enum NpcOperandKind : byte
    {
        None = 0,
        Constant = 1,
        Variable = 2,
        EventField = 3,
    }

    /// <summary>Where a value comes from: a constant of the program, a variable, or a field of the event at hand.</summary>
    internal readonly struct NpcOperand
    {
        public NpcOperand(NpcOperandKind kind, int index)
        {
            Kind = kind;
            Index = index;
        }

        public NpcOperandKind Kind { get; }

        public int Index { get; }
    }

    internal enum NpcConditionKind : byte
    {
        Compare = 0,
        Quest = 1,
        Chain = 2,
        ItemCount = 3,
        TimeInState = 4,
        Chance = 5,
        Query = 6,
        All = 7,
        Any = 8,
        Not = 9,
    }

    /// <summary>One step of a condition, written in postfix order: leaves push a value, <c>All</c> / <c>Any</c> / <c>Not</c> take theirs.</summary>
    internal struct NpcConditionOp
    {
        public NpcConditionKind Kind;
        public NpcCompare Compare;

        /// <summary>The left side; the quest, chain, item or probability.</summary>
        public NpcOperand A;

        /// <summary>The right side.</summary>
        public NpcOperand B;

        /// <summary>The quest or chain state, the item owner, the index of the query, or the number of children.</summary>
        public int Value;

        /// <summary>The arguments of a query (operands).</summary>
        public NpcRange Args;
    }

    internal readonly struct NpcEffect
    {
        public NpcEffect(NpcEffectKind kind, int variable, NpcOperand value)
        {
            Kind = kind;
            Variable = variable;
            Value = value;
        }

        public NpcEffectKind Kind { get; }

        public int Variable { get; }

        public NpcOperand Value { get; }
    }

    /// <summary>One state of a program. Shared by every instance, and never changed.</summary>
    public sealed class BrainState
    {
        internal BrainState() { }

        public int Index { get; internal set; }

        /// <summary>The stable key a save will name the state by.</summary>
        public long Key { get; internal set; }

        public string Name { get; internal set; }

        /// <summary>The names from the root down, joined by “/”. Empty for the root.</summary>
        public string Path { get; internal set; }

        public NpcStateKind Kind { get; internal set; }

        public NpcStateFlags Flags { get; internal set; }

        /// <summary>The state whose graph holds this one; -1 for the root (state 0).</summary>
        public int Parent { get; internal set; } = -1;

        /// <summary>Children follow each other in the program.</summary>
        public int FirstChild { get; internal set; }

        public int ChildCount { get; internal set; }

        /// <summary>The child a composite begins with; -1 for other kinds.</summary>
        public int StartChild { get; internal set; } = -1;

        /// <summary>The action of an <see cref="NpcStateKind.Action"/> state; null for one that only waits.</summary>
        public NpcActionType Action { get; internal set; }

        /// <summary>The result of an <see cref="NpcStateKind.Exit"/> state.</summary>
        public NpcStatus ExitStatus { get; internal set; } = NpcStatus.Success;

        /// <summary>The named exits of a sub-brain.</summary>
        public IReadOnlyList<string> Exits { get; internal set; } = Array.Empty<string>();

        /// <summary>The named exit an <see cref="NpcStateKind.Exit"/> state leaves by: its number in the exits of its brain, or -1.</summary>
        public int ExitIndex { get; internal set; } = -1;

        internal int ActionIndex = -1;
        internal NpcRange Args;
        internal NpcRange Globals;
        internal NpcRange Locals;
        internal NpcRange Finishes;

        // worked out by the program
        internal int Brain;
        internal int ResumeSlot = -1;
        internal int BudgetSlot = -1;
        internal bool IsBranch;
        internal int[] LevelCounters = Array.Empty<int>();
        internal int[] ExitCooldowns = Array.Empty<int>();
        internal int[] ResetVariables = Array.Empty<int>();

        internal bool IsContainer => Kind == NpcStateKind.Composite || Kind == NpcStateKind.SubBrain || Kind == NpcStateKind.Parallel;

        internal bool IsBrain => Index == 0 || Kind == NpcStateKind.SubBrain;

        public override string ToString() => Index == 0 ? "(root)" : Path;
    }

    /// <summary>One transition of a program.</summary>
    public sealed class BrainTransition
    {
        internal BrainTransition() { }

        public int Index { get; internal set; }

        public long Key { get; internal set; }

        public NpcTransitionKind Kind { get; internal set; }

        /// <summary>The state whose graph the transition belongs to.</summary>
        public int Level { get; internal set; }

        /// <summary>The state it leaves; -1 for a global transition.</summary>
        public int From { get; internal set; } = -1;

        /// <summary>The state it enters; -1 for “Resume”.</summary>
        public int To { get; internal set; } = -1;

        /// <summary>The event it waits for, or null.</summary>
        public NpcEventType Event { get; internal set; }

        /// <summary>Of the transitions of one place, a higher priority is checked first; equal ones in the order they are listed.</summary>
        public int Priority { get; internal set; }

        public float Cooldown { get; internal set; }

        public NpcCooldownFrom CooldownFrom { get; internal set; }

        /// <summary>0: no limit.</summary>
        public int MaxFires { get; internal set; }

        public NpcFiresScope FiresScope { get; internal set; }

        public NpcTransitionFlags Flags { get; internal set; }

        public NpcFinishOn On { get; internal set; }

        /// <summary>The number of the outcome or named exit for <see cref="NpcFinishOn.Outcome"/> / <see cref="NpcFinishOn.Exit"/>.</summary>
        public int OnIndex { get; internal set; }

        internal int EventIndex = -1;
        internal NpcRange Condition;
        internal NpcRange Effects;
        internal int CooldownSlot = -1;
        internal int CounterSlot = -1;

        /// <summary>Of “any state”, waiting for no event: while its condition holds in its target it keeps what ranks below it out.</summary>
        internal bool CanKeep;

        internal bool Has(NpcTransitionFlags flag) => (Flags & flag) != 0;

        public override string ToString() => Kind + " " + From + " -> " + (To < 0 ? "Resume" : To.ToString());
    }

    internal enum NpcStorage : byte
    {
        Number = 0,
        Reference = 1,
        Object = 2,
        Point = 3,
    }

    /// <summary>One variable of a program: a parameter or a piece of memory.</summary>
    public sealed class BrainVariable
    {
        internal BrainVariable() { }

        public int Index { get; internal set; }

        public long Key { get; internal set; }

        public string Name { get; internal set; }

        /// <summary>The name, after the path of the sub-brain that declares it.</summary>
        public string Path { get; internal set; }

        public NpcValueType Type { get; internal set; }

        public NpcScope Scope { get; internal set; }

        public NpcValue Default { get; internal set; }

        /// <summary>A local variable that is not reset when its brain is entered again.</summary>
        public bool Keep { get; internal set; }

        /// <summary>The brain (the root or a sub-brain state) that declares a local variable; 0 otherwise.</summary>
        public int Owner { get; internal set; }

        internal NpcStorage Storage;
        internal int Slot = -1;

        public override string ToString() => Scope + " " + Path + " : " + Type;
    }

    /// <summary>The flat arrays a program is made of: what <see cref="BrainBuilder"/> writes (and, later, the reader of a build).</summary>
    internal sealed class BrainData
    {
        public string Name = string.Empty;
        public BrainState[] States = Array.Empty<BrainState>();
        public BrainTransition[] Transitions = Array.Empty<BrainTransition>();
        public NpcConditionOp[] Conditions = Array.Empty<NpcConditionOp>();
        public NpcOperand[] Operands = Array.Empty<NpcOperand>();
        public NpcValue[] Constants = Array.Empty<NpcValue>();
        public NpcEffect[] Effects = Array.Empty<NpcEffect>();
        public NpcActionType[] Actions = Array.Empty<NpcActionType>();
        public NpcQueryType[] Queries = Array.Empty<NpcQueryType>();
        public NpcEventType[] Events = Array.Empty<NpcEventType>();
        public BrainVariable[] Variables = Array.Empty<BrainVariable>();
    }
}
