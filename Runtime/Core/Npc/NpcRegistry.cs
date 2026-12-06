using System;
using System.Collections.Generic;

namespace Loreman.Npc
{
    /// <summary>
    /// The code behind the declarations of brains: which class does each action, who answers each query. The built-in actions are there from the start. Fill it before the first
    /// <see cref="NpcWorld.Spawn"/>: a world reads it once for each program.
    /// </summary>
    public sealed class NpcRegistry
    {
        internal readonly struct ActionEntry
        {
            public ActionEntry(NpcActionType type, Func<NpcAction> factory)
            {
                Type = type;
                Factory = factory;
            }

            public NpcActionType Type { get; }

            public Func<NpcAction> Factory { get; }
        }

        private readonly Dictionary<Guid, ActionEntry> _actions = new Dictionary<Guid, ActionEntry>();
        private readonly Dictionary<Guid, INpcQuery> _queries = new Dictionary<Guid, INpcQuery>();
        private readonly HashSet<Guid> _reported = new HashSet<Guid>();

        public NpcRegistry()
        {
            NpcBuiltins.Register(this);
        }

        /// <summary>The class of an action. A second registration of the same id replaces the first.</summary>
        public NpcRegistry Register(NpcActionType type, Func<NpcAction> factory)
        {
            if (type == null) throw new ArgumentNullException(nameof(type));
            _actions[type.Id] = new ActionEntry(type, factory ?? throw new ArgumentNullException(nameof(factory)));
            return this;
        }

        public NpcRegistry Register<T>(NpcActionType type) where T : NpcAction, new() => Register(type, () => new T());

        public NpcRegistry Register(NpcQueryType type, INpcQuery query)
        {
            if (type == null) throw new ArgumentNullException(nameof(type));
            _queries[type.Id] = query ?? throw new ArgumentNullException(nameof(query));
            return this;
        }

        /// <summary>A query as a function; returning <c>default</c> means that it cannot be answered.</summary>
        public NpcRegistry Register(NpcQueryType type, Func<NpcContext, NpcArgs, NpcValue> query) =>
            Register(type, new FunctionQuery(query ?? throw new ArgumentNullException(nameof(query))));

        /// <summary>
        /// A declaration whose missing or out-of-date class was told already (by <see cref="NpcBinder"/>, when the game loaded): a world does not say it again for every program that uses it.
        /// </summary>
        public NpcRegistry MarkReported(Guid declaration)
        {
            _reported.Add(declaration);
            return this;
        }

        internal bool WasReported(Guid declaration) => _reported.Contains(declaration);

        internal bool TryGetAction(Guid id, out ActionEntry entry) => _actions.TryGetValue(id, out entry);

        internal INpcQuery FindQuery(Guid id) => _queries.TryGetValue(id, out var query) ? query : null;

        private sealed class FunctionQuery : INpcQuery
        {
            private readonly Func<NpcContext, NpcArgs, NpcValue> _function;

            public FunctionQuery(Func<NpcContext, NpcArgs, NpcValue> function) { _function = function; }

            public bool TryEvaluate(NpcContext ctx, NpcArgs args, out NpcValue result)
            {
                result = _function(ctx, args);
                return !result.IsNone;
            }
        }
    }
}
