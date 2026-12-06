using System;
using Loreman.Quests;

namespace Loreman.Npc
{
    /// <summary>A parameter or a variable of a brain being built (<see cref="BrainBuilder"/>), and the handle to it in the game.</summary>
    public sealed class NpcVar
    {
        internal NpcVar(string name, NpcScope scope, NpcValue initial, bool keep, NpcStateBuilder owner, string key)
        {
            if (string.IsNullOrEmpty(name)) throw new ArgumentException("A variable needs a name.", nameof(name));
            if (initial.IsNone) throw new ArgumentException("A variable needs a default: it also says its type (NpcValue.Zero(type) for an empty one).", nameof(initial));
            Name = name;
            Scope = scope;
            Default = initial;
            Keep = keep;
            Owner = owner;
            Key = NpcKeys.KeyId(key);
        }

        public string Name { get; }

        public NpcValueType Type => Default.Type;

        public NpcScope Scope { get; }

        public NpcValue Default { get; }

        public bool Keep { get; }

        /// <summary>The stable key a save will name the variable by.</summary>
        public long Key { get; }

        internal NpcStateBuilder Owner { get; }

        public override string ToString() => Scope + " " + Name;
    }

    /// <summary>A value given in a brain being built: a constant, a variable, or a field of the event of the transition.</summary>
    public readonly struct NpcArg
    {
        private NpcArg(NpcValue value, NpcVar variable, string field)
        {
            Value = value;
            Variable = variable;
            FieldName = field;
        }

        internal NpcValue Value { get; }

        internal NpcVar Variable { get; }

        internal string FieldName { get; }

        /// <summary>A field of the event the transition waits for.</summary>
        public static NpcArg Field(string name) => new NpcArg(default, null, name ?? throw new ArgumentNullException(nameof(name)));

        public static implicit operator NpcArg(NpcValue value) => new NpcArg(value, null, null);
        public static implicit operator NpcArg(NpcVar variable) => new NpcArg(default, variable ?? throw new ArgumentNullException(nameof(variable)), null);
        public static implicit operator NpcArg(bool value) => new NpcArg(NpcValue.Bool(value), null, null);
        public static implicit operator NpcArg(int value) => new NpcArg(NpcValue.Int(value), null, null);
        public static implicit operator NpcArg(float value) => new NpcArg(NpcValue.Float(value), null, null);
        public static implicit operator NpcArg(string value) => new NpcArg(NpcValue.Text(value), null, null);
        public static implicit operator NpcArg(NpcPosition value) => new NpcArg(NpcValue.Position(value), null, null);
    }

    /// <summary>
    /// A condition of a transition being built: a tree of data, no code. Every leaf is worked out each time; when one cannot be (a quest that is not there, nobody to answer a
    /// query) the whole condition is false, also under <see cref="Not"/>.
    /// </summary>
    public sealed class NpcWhen
    {
        internal NpcConditionKind Kind;
        internal NpcCompare Compare;
        internal NpcArg A;
        internal NpcArg B;
        internal int Value;
        internal NpcQueryType QueryType;
        internal NpcArg[] Arguments;
        internal NpcWhen[] Children;

        private NpcWhen() { }

        private static NpcWhen Leaf(NpcConditionKind kind, NpcCompare compare, NpcArg a, NpcArg b, int value = 0) => new NpcWhen { Kind = kind, Compare = compare, A = a, B = b, Value = value };

        private static NpcWhen Group(NpcConditionKind kind, NpcWhen[] children)
        {
            if (children == null || children.Length == 0 || Array.IndexOf(children, null) >= 0) throw new ArgumentException("A group of conditions needs conditions.", nameof(children));
            return new NpcWhen { Kind = kind, Children = (NpcWhen[])children.Clone() };
        }

        /// <summary>Two values compared.</summary>
        public static NpcWhen Is(NpcArg a, NpcCompare compare, NpcArg b) => Leaf(NpcConditionKind.Compare, compare, a, b);

        public static NpcWhen Equal(NpcArg a, NpcArg b) => Is(a, NpcCompare.Equal, b);
        public static NpcWhen NotEqual(NpcArg a, NpcArg b) => Is(a, NpcCompare.NotEqual, b);
        public static NpcWhen Less(NpcArg a, NpcArg b) => Is(a, NpcCompare.Less, b);
        public static NpcWhen LessOrEqual(NpcArg a, NpcArg b) => Is(a, NpcCompare.LessOrEqual, b);
        public static NpcWhen Greater(NpcArg a, NpcArg b) => Is(a, NpcCompare.Greater, b);
        public static NpcWhen GreaterOrEqual(NpcArg a, NpcArg b) => Is(a, NpcCompare.GreaterOrEqual, b);

        /// <summary>A Bool variable or event field is true.</summary>
        public static NpcWhen True(NpcArg value) => Equal(value, true);

        public static NpcWhen All(params NpcWhen[] conditions) => Group(NpcConditionKind.All, conditions);

        public static NpcWhen Any(params NpcWhen[] conditions) => Group(NpcConditionKind.Any, conditions);

        public static NpcWhen Not(NpcWhen condition) => Group(NpcConditionKind.Not, new[] { condition });

        public static NpcWhen Quest(NpcArg quest, QuestState state) => Leaf(NpcConditionKind.Quest, NpcCompare.Equal, quest, default, (int)state);

        public static NpcWhen Quest(Guid quest, QuestState state) => Quest(NpcValue.Quest(quest), state);

        public static NpcWhen Chain(NpcArg chain, QuestChainState state) => Leaf(NpcConditionKind.Chain, NpcCompare.Equal, chain, default, (int)state);

        public static NpcWhen Chain(Guid chain, QuestChainState state) => Chain(NpcValue.QuestChain(chain), state);

        public static NpcWhen ItemCount(NpcItemOwner owner, NpcArg item, NpcCompare compare, NpcArg count) => Leaf(NpcConditionKind.ItemCount, compare, item, count, (int)owner);

        /// <summary>How long the state has been active: the state the transition leaves, and for a global one the active state of its level.</summary>
        public static NpcWhen TimeInState(NpcCompare compare, NpcArg seconds) => Leaf(NpcConditionKind.TimeInState, compare, default, seconds);

        /// <summary>The state has been active for at least this long.</summary>
        public static NpcWhen After(NpcArg seconds) => TimeInState(NpcCompare.GreaterOrEqual, seconds);

        /// <summary>True with this probability (0 to 1), drawn from the generator of the instance each time the condition is checked.</summary>
        public static NpcWhen Chance(NpcArg probability) => Leaf(NpcConditionKind.Chance, NpcCompare.Equal, probability, default);

        public static NpcWhen Query(NpcQueryType query, NpcCompare compare, NpcArg value, params NpcArg[] arguments)
        {
            var leaf = Leaf(NpcConditionKind.Query, compare, default, value);
            leaf.QueryType = query ?? throw new ArgumentNullException(nameof(query));
            leaf.Arguments = arguments ?? Array.Empty<NpcArg>();
            return leaf;
        }

        /// <summary>A Bool query answers true.</summary>
        public static NpcWhen Query(NpcQueryType query, params NpcArg[] arguments) => Query(query, NpcCompare.Equal, true, arguments);
    }
}
