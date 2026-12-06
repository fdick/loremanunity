using System;
using System.Collections.Generic;

namespace Loreman.Npc
{
    /// <summary>Lays a brain that was built in code out flat. It reports what only the builder knows (names that lead nowhere); the structural rules are the program's.</summary>
    internal sealed class BrainCompiler
    {
        private readonly BrainBuilder _brain;
        private readonly List<string> _problems = new List<string>();

        private readonly List<NpcStateBuilder> _states = new List<NpcStateBuilder>();
        private readonly Dictionary<NpcStateBuilder, int> _stateIndex = new Dictionary<NpcStateBuilder, int>();
        private readonly List<BrainState> _flat = new List<BrainState>();
        private readonly List<BrainTransition> _transitions = new List<BrainTransition>();
        private readonly List<NpcConditionOp> _conditions = new List<NpcConditionOp>();
        private readonly List<NpcOperand> _operands = new List<NpcOperand>();
        private readonly List<NpcValue> _constants = new List<NpcValue>();
        private readonly List<NpcEffect> _effects = new List<NpcEffect>();
        private readonly List<NpcActionType> _actions = new List<NpcActionType>();
        private readonly List<NpcQueryType> _queries = new List<NpcQueryType>();
        private readonly List<NpcEventType> _events = new List<NpcEventType>();
        private readonly List<BrainVariable> _variables = new List<BrainVariable>();
        private readonly Dictionary<NpcVar, int> _variableIndex = new Dictionary<NpcVar, int>();
        private readonly Dictionary<string, int> _transitionIds = new Dictionary<string, int>(StringComparer.Ordinal);

        public BrainCompiler(BrainBuilder brain) { _brain = brain; }

        public BrainData Compile()
        {
            Lay();
            foreach (var v in _brain.Declared) Variable(v, 0);
            for (var i = 0; i < _states.Count; i++)
                foreach (var v in _states[i].Locals) Variable(v, i);
            CheckTargets();
            for (var i = 0; i < _states.Count; i++)
            {
                var source = _states[i];
                var state = _flat[i];
                if (source.ActionType != null) Action(source, state);
                state.Globals = Group(source.FromAny, NpcTransitionKind.Global);
                state.Locals = Group(source.Leaving, NpcTransitionKind.Local);
                state.Finishes = Group(source.Leaving, NpcTransitionKind.Finish);
            }
            if (_problems.Count > 0) throw new BrainProgramException(_brain.Name, _problems);
            return new BrainData
            {
                Name = _brain.Name,
                States = _flat.ToArray(),
                Transitions = _transitions.ToArray(),
                Conditions = _conditions.ToArray(),
                Operands = _operands.ToArray(),
                Constants = _constants.ToArray(),
                Effects = _effects.ToArray(),
                Actions = _actions.ToArray(),
                Queries = _queries.ToArray(),
                Events = _events.ToArray(),
                Variables = _variables.ToArray(),
            };
        }

        // ── states ──

        /// <summary>Breadth first, so the children of a state follow each other.</summary>
        private void Lay()
        {
            Place(_brain, -1);
            for (var i = 0; i < _states.Count; i++)
            {
                var source = _states[i];
                var state = _flat[i];
                state.FirstChild = _states.Count;
                state.ChildCount = source.Children.Count;
                foreach (var child in source.Children) Place(child, i);
                if ((source.Kind == NpcStateKind.Composite || source.Kind == NpcStateKind.SubBrain) && source.Children.Count > 0) state.StartChild = _stateIndex[StartOf(source)];
                if (state.ChildCount == 0) state.FirstChild = 0;
                if (_states.Count > NpcLimits.StatesPerProgram + 1) throw new BrainProgramException(_brain.Name, new[] { "A program has at most " + NpcLimits.StatesPerProgram + " states." });
            }
        }

        private void Place(NpcStateBuilder source, int parent)
        {
            var index = _states.Count;
            _states.Add(source);
            _stateIndex[source] = index;
            var path = parent < 0 ? string.Empty : parent == 0 ? source.Name : _flat[parent].Path + "/" + source.Name;
            var state = new BrainState
            {
                Index = index,
                Key = NpcKeys.KeyId(parent < 0 ? "npc:state:" : "npc:state:" + source.Parent.Brain.Chain + "/" + source.Id),
                Name = source.Name,
                Path = path,
                Kind = source.Kind,
                Flags = source.Flags,
                Parent = parent,
                ExitStatus = source.ExitStatus,
                Exits = source.Kind == NpcStateKind.SubBrain ? source.ExitNames.ToArray() : (IReadOnlyList<string>)Array.Empty<string>(),
            };
            if (source.ExitName != null)
            {
                var brain = source.Parent.Brain;
                if (brain.Parent == null) _problems.Add("The exit “" + source.ExitName + "” of “" + path + "” is named: only a sub-brain has named exits.");
                else state.ExitIndex = brain.ExitNames.IndexOf(source.ExitName);
            }
            _flat.Add(state);
        }

        /// <summary>The chosen start; else the first state that no local or finish transition of the level leads to; else the first.</summary>
        private static NpcStateBuilder StartOf(NpcStateBuilder level)
        {
            if (level.StartState != null) return level.StartState;
            var entered = new HashSet<NpcStateBuilder>();
            foreach (var state in level.Children)
                foreach (var t in state.Leaving)
                    if (t.Target != state) entered.Add(t.Target);
            foreach (var state in level.Children)
                if (!entered.Contains(state)) return state;
            return level.Children[0];
        }

        private void CheckTargets()
        {
            foreach (var state in _states)
            {
                foreach (var t in state.Leaving) Check(t);
                foreach (var t in state.FromAny) Check(t);
            }

            void Check(NpcTransitionBuilder t)
            {
                if (t.Target != NpcStateBuilder.Back && !_stateIndex.ContainsKey(t.Target))
                    _problems.Add("A transition of “" + t.Source.Name + "” leads to “" + t.Target.Name + "”, which is not a state of this brain.");
            }
        }

        // ── variables, declarations, values ──

        private void Variable(NpcVar source, int owner)
        {
            if (_variableIndex.ContainsKey(source)) return;
            _variableIndex[source] = _variables.Count;
            _variables.Add(new BrainVariable
            {
                Index = _variables.Count,
                Key = source.Key,
                Name = source.Name,
                Type = source.Type,
                Scope = source.Scope,
                Default = source.Default,
                Keep = source.Keep,
                Owner = owner,
            });
        }

        private int VariableOf(NpcVar variable, string where)
        {
            if (_variableIndex.TryGetValue(variable, out var index)) return index;
            if (variable.Scope == NpcScope.Shared)
            {
                // a shared variable belongs to the world: the handle of another builder will do
                for (var i = 0; i < _variables.Count; i++)
                    if (_variables[i].Key == variable.Key && _variables[i].Type == variable.Type) return i;
                Variable(variable, 0);
                return _variableIndex[variable];
            }
            _problems.Add(where + " uses the variable “" + variable.Name + "” of another brain.");
            return 0;
        }

        private NpcOperand Operand(NpcArg arg, NpcEventType heard, string where)
        {
            if (arg.Variable != null) return new NpcOperand(NpcOperandKind.Variable, VariableOf(arg.Variable, where));
            if (arg.FieldName != null)
            {
                var field = heard?.IndexOfField(arg.FieldName) ?? -1;
                if (field >= 0) return new NpcOperand(NpcOperandKind.EventField, field);
                _problems.Add(where + " reads the field “" + arg.FieldName + "” of an event it does not hear.");
                return default;
            }
            if (arg.Value.IsNone) return default;
            _constants.Add(arg.Value);
            return new NpcOperand(NpcOperandKind.Constant, _constants.Count - 1);
        }

        private int Declaration<T>(List<T> list, T item, Func<T, Guid> id, string name) where T : class
        {
            for (var i = 0; i < list.Count; i++)
            {
                if (ReferenceEquals(list[i], item)) return i;
                if (id(list[i]) != id(item)) continue;
                _problems.Add("There are two different declarations of “" + name + "”: declare it once.");
                return i;
            }
            list.Add(item);
            return list.Count - 1;
        }

        private int Event(NpcEventType type) => Declaration(_events, type, e => e.Id, type.Name);

        private void Action(NpcStateBuilder source, BrainState state)
        {
            var type = source.ActionType;
            state.ActionIndex = Declaration(_actions, type, a => a.Id, type.Name);
            var where = "The action of “" + state.Path + "”";
            var start = _operands.Count;
            var given = source.Arguments;
            if (source.SentEvent != null)
            {
                // event, kind of the target, the target, then every field
                var sent = source.SentEvent;
                var values = new NpcOperand[3 + sent.Fields.Count];
                values[0] = Operand(NpcValue.Int(Event(sent)), null, where);
                values[1] = Operand(given[0], null, where);
                values[2] = Operand(given[1], null, where);
                if (given.Length - 2 > sent.Fields.Count) _problems.Add(where + " gives " + sent.Name + " more values than it has fields.");
                for (var f = 0; f < sent.Fields.Count; f++)
                {
                    var field = sent.Fields[f];
                    var value = f + 2 < given.Length ? given[f + 2] : (NpcArg)(field.IsRequired ? NpcValue.Zero(field.Type) : field.Default);
                    values[3 + f] = Operand(value, null, where);
                }
                _operands.AddRange(values);
            }
            else if (type.Id == NpcBuiltins.SendEvent.Id) _problems.Add(where + ": make it with SendEvent.");
            else
            {
                if (given.Length > type.Params.Count) _problems.Add(where + " has more arguments than " + type.Name + " has parameters.");
                var values = new NpcOperand[type.Params.Count];
                for (var p = 0; p < values.Length; p++)
                {
                    var parameter = type.Params[p];
                    if (p < given.Length) values[p] = Operand(given[p], null, where);
                    else if (!parameter.IsRequired) values[p] = Operand(parameter.Default, null, where);
                    else _problems.Add(where + " lacks the argument “" + parameter.Name + "” of " + type.Name + ".");
                }
                _operands.AddRange(values);
            }
            state.Args = new NpcRange(start, _operands.Count - start);
        }

        // ── transitions ──

        private NpcRange Group(List<NpcTransitionBuilder> from, NpcTransitionKind kind)
        {
            var chosen = new List<(NpcTransitionBuilder Builder, int Order)>();
            for (var i = 0; i < from.Count; i++)
                if (from[i].Kind == kind) chosen.Add((from[i], i));
            // the order they are checked in: a named result before success or failure before “any”, then priority, then the order of adding
            chosen.Sort((a, b) =>
            {
                var rank = kind == NpcTransitionKind.Finish ? Rank(a.Builder.FinishOn).CompareTo(Rank(b.Builder.FinishOn)) : 0;
                if (rank != 0) return rank;
                var priority = b.Builder.PriorityValue.CompareTo(a.Builder.PriorityValue);
                return priority != 0 ? priority : a.Order.CompareTo(b.Order);
            });
            var start = _transitions.Count;
            foreach (var c in chosen) Transition(c.Builder);
            return new NpcRange(start, _transitions.Count - start);
        }

        private static int Rank(NpcFinishOn on) => on == NpcFinishOn.Any ? 2 : on == NpcFinishOn.Success || on == NpcFinishOn.Failure ? 1 : 0;

        private void Transition(NpcTransitionBuilder source)
        {
            var global = source.Kind == NpcTransitionKind.Global;
            if (!_stateIndex.TryGetValue(source.Source, out var origin)) return;
            var level = global ? origin : _flat[origin].Parent;
            if (level < 0)
            {
                _problems.Add("Nothing leaves the root: use Any(target) for a transition from any state.");
                return;
            }
            var to = -1;
            if (source.Target != NpcStateBuilder.Back && !_stateIndex.TryGetValue(source.Target, out to)) return;
            var where = "A " + source.Kind.ToString().ToLowerInvariant() + " transition of “" + (source.Source.Parent == null ? "the root" : _flat[origin].Path) + "”";

            var transition = new BrainTransition
            {
                Index = _transitions.Count,
                Kind = source.Kind,
                Level = level,
                From = global ? -1 : origin,
                To = to,
                Priority = source.PriorityValue,
                Cooldown = source.CooldownSeconds,
                CooldownFrom = source.CooldownStart,
                MaxFires = source.Fires,
                FiresScope = source.Scope,
                Flags = source.Flags,
                On = source.FinishOn,
            };
            if (source.Event != null) transition.EventIndex = Event(source.Event);

            if (source.FinishOn == NpcFinishOn.Outcome)
            {
                transition.OnIndex = source.Source.ActionType?.IndexOfOutcome(source.ResultName) ?? -1;
                if (transition.OnIndex < 0) _problems.Add(where + " waits for the outcome “" + source.ResultName + "”, which the action does not have.");
            }
            else if (source.FinishOn == NpcFinishOn.Exit)
            {
                var brain = source.Source.Kind == NpcStateKind.SubBrain ? source.Source : source.Source.Parent?.Brain;
                transition.OnIndex = brain?.ExitNames.IndexOf(source.ResultName) ?? -1;
                if (transition.OnIndex < 0) _problems.Add(where + " waits for the exit “" + source.ResultName + "”, which is not there.");
            }

            var start = _conditions.Count;
            if (source.Condition != null) Condition(source.Condition, source.Event, where);
            transition.Condition = new NpcRange(start, _conditions.Count - start);

            start = _effects.Count;
            foreach (var effect in source.Effects)
                _effects.Add(new NpcEffect(effect.Kind, VariableOf(effect.Variable, where), Operand(effect.Value, source.Event, where)));
            transition.Effects = new NpcRange(start, _effects.Count - start);

            transition.Key = Key(source, level);
            _transitions.Add(transition);
        }

        private long Key(NpcTransitionBuilder source, int level)
        {
            var chain = _states[level].Brain.Chain;
            if (source.ExplicitId != null) return NpcKeys.KeyId("npc:transition:" + chain + "/" + source.ExplicitId);
            // made of what it joins, so adding or moving other transitions keeps it; twins are told apart by their order
            var id = chain + "/" + source.Kind + ":" + source.Source.Id + ">" + (source.Target == NpcStateBuilder.Back ? "(back)" : source.Target.Id) +
                     ":" + source.Event?.Name + ":" + source.FinishOn + ":" + source.ResultName;
            _transitionIds.TryGetValue(id, out var twins);
            _transitionIds[id] = twins + 1;
            return NpcKeys.KeyId("npc:transition:" + id + "#" + twins);
        }

        private void Condition(NpcWhen node, NpcEventType heard, string where)
        {
            if (_conditions.Count > 4 * NpcLimits.StatesPerProgram * NpcLimits.ConditionNodes) throw new BrainProgramException(_brain.Name, new[] { "The conditions are too large." });
            if (node.Children != null)
            {
                foreach (var child in node.Children) Condition(child, heard, where);
                _conditions.Add(new NpcConditionOp { Kind = node.Kind, Value = node.Children.Length });
                return;
            }
            var op = new NpcConditionOp { Kind = node.Kind, Compare = node.Compare, Value = node.Value };
            op.A = Operand(node.A, heard, where);
            op.B = Operand(node.B, heard, where);
            if (node.Kind == NpcConditionKind.Query)
            {
                op.Value = Declaration(_queries, node.QueryType, q => q.Id, node.QueryType.Name);
                var values = new NpcOperand[node.Arguments.Length];
                for (var i = 0; i < values.Length; i++) values[i] = Operand(node.Arguments[i], heard, where);
                var list = new List<NpcOperand>(values);
                // the arguments a query lets be left out
                for (var p = values.Length; p < node.QueryType.Params.Count; p++)
                {
                    var parameter = node.QueryType.Params[p];
                    if (!parameter.IsRequired) list.Add(Operand(parameter.Default, null, where));
                }
                op.Args = new NpcRange(_operands.Count, list.Count);
                _operands.AddRange(list);
            }
            _conditions.Add(op);
        }
    }
}
