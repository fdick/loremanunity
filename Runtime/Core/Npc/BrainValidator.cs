using System;
using System.Collections.Generic;

namespace Loreman.Npc
{
    /// <summary>A brain breaks the structural rules, so no program is made of it. Every problem found is listed.</summary>
    public sealed class BrainProgramException : Exception
    {
        public BrainProgramException(string brain, IReadOnlyList<string> problems)
            : base("The brain “" + brain + "” cannot be used:\n- " + string.Join("\n- ", problems))
        {
            Problems = problems;
        }

        public IReadOnlyList<string> Problems { get; }
    }

    /// <summary>
    /// The structural rules of Loreman's docs/NPC.ru.md §2.4, checked on the flat arrays, so they hold for a program however it was made. What the server only marks as unfinished
    /// (an unreachable state, a state without an action) is accepted here too.
    /// </summary>
    internal sealed class BrainValidator
    {
        private readonly BrainData _d;
        private readonly List<string> _problems = new List<string>();

        private BrainValidator(BrainData data) { _d = data; }

        public static void Validate(BrainData data)
        {
            var validator = new BrainValidator(data);
            // the later checks walk the tree and follow indices, so a broken shape stops them
            if (validator.Shape()) validator.Rules();
            if (validator._problems.Count > 0) throw new BrainProgramException(data.Name, validator._problems);
        }

        private bool Fail(string problem)
        {
            _problems.Add(problem);
            return false;
        }

        private string Name(int state) => state == 0 ? "the root" : "state “" + (_d.States[state].Path ?? _d.States[state].Name) + "”";

        private string Name(BrainTransition t) => "the " + t.Kind.ToString().ToLowerInvariant() + " transition " + (t.From >= 0 ? "from " + Name(t.From) : "of " + Name(t.Level)) +
                                                  (t.To >= 0 ? " to " + Name(t.To) : " to Resume");

        private static bool Inside(NpcRange r, int length) => r.Start >= 0 && r.Count >= 0 && r.Start <= length - r.Count;

        // ── the shape ──

        private bool Shape()
        {
            var states = _d.States;
            if (states.Length == 0 || states[0] == null || states[0].Kind != NpcStateKind.Composite || states[0].Parent != -1) return Fail("There is no root.");
            if (states.Length - 1 > NpcLimits.StatesPerProgram) return Fail("A program has at most " + NpcLimits.StatesPerProgram + " states; this one has " + (states.Length - 1) + ".");

            var childOf = new bool[states.Length];
            for (var i = 0; i < states.Length; i++)
            {
                var s = states[i];
                if (s == null) return Fail("A state is missing.");
                s.Index = i;
                if (i > 0 && (s.Parent < 0 || s.Parent >= i)) return Fail(Name(i) + " has no parent before it.");
                if (s.ChildCount < 0 || (s.ChildCount > 0 && (s.FirstChild <= i || s.FirstChild > states.Length - s.ChildCount))) return Fail(Name(i) + " has children that are not there.");
                for (var c = s.FirstChild; c < s.FirstChild + s.ChildCount; c++)
                {
                    if (states[c] == null || states[c].Parent != i || childOf[c]) return Fail(Name(i) + " and its children do not agree.");
                    childOf[c] = true;
                }
                if (!Inside(s.Globals, _d.Transitions.Length) || !Inside(s.Locals, _d.Transitions.Length) || !Inside(s.Finishes, _d.Transitions.Length) || !Inside(s.Args, _d.Operands.Length))
                    return Fail(Name(i) + " points outside the program.");
                if (s.ActionIndex < -1 || s.ActionIndex >= _d.Actions.Length) return Fail(Name(i) + " has an unknown action.");
            }
            for (var i = 1; i < states.Length; i++)
                if (!childOf[i]) return Fail(Name(i) + " is no child of its parent.");

            var owned = new bool[_d.Transitions.Length];
            for (var i = 0; i < _d.Transitions.Length; i++)
            {
                var t = _d.Transitions[i];
                if (t == null) return Fail("A transition is missing.");
                t.Index = i;
                if (t.Kind > NpcTransitionKind.Finish || t.Level < 0 || t.Level >= states.Length || t.From < -1 || t.From >= states.Length || t.To < -1 || t.To >= states.Length)
                    return Fail("A transition points outside the program.");
                if (!Inside(t.Condition, _d.Conditions.Length) || !Inside(t.Effects, _d.Effects.Length) || t.EventIndex < -1 || t.EventIndex >= _d.Events.Length)
                    return Fail("A transition points outside the program.");
                if (t.Kind == NpcTransitionKind.Global ? t.From != -1 : t.From <= 0 || states[t.From].Parent != t.Level) return Fail("A transition does not belong to the level it leaves.");
                t.Event = t.EventIndex < 0 ? null : _d.Events[t.EventIndex];
            }
            for (var i = 0; i < states.Length; i++)
            {
                if (!Owns(states[i].Globals, NpcTransitionKind.Global, i, owned) || !Owns(states[i].Locals, NpcTransitionKind.Local, i, owned) ||
                    !Owns(states[i].Finishes, NpcTransitionKind.Finish, i, owned)) return Fail("The transitions of " + Name(i) + " are grouped wrongly.");
            }
            if (Array.IndexOf(owned, false) >= 0) return Fail("A transition belongs to no state.");

            for (var i = 0; i < _d.Variables.Length; i++)
            {
                var v = _d.Variables[i];
                if (v == null) return Fail("A variable is missing.");
                v.Index = i;
                if (v.Owner < 0 || v.Owner >= states.Length) return Fail("The variable “" + v.Name + "” belongs to no brain.");
            }
            return true;
        }

        private bool Owns(NpcRange range, NpcTransitionKind kind, int state, bool[] owned)
        {
            for (var i = range.Start; i < range.End; i++)
            {
                var t = _d.Transitions[i];
                if (owned[i] || t.Kind != kind || (kind == NpcTransitionKind.Global ? t.Level : t.From) != state) return false;
                owned[i] = true;
            }
            return true;
        }

        // ── the rules ──

        private void Rules()
        {
            States();
            Declarations();
            Variables();
            var perBrain = new Dictionary<int, int>();
            var keys = new HashSet<long>();
            foreach (var t in _d.Transitions)
            {
                Transition(t);
                if (!keys.Add(t.Key)) Fail(Name(t) + " has the key of another transition.");
                var brain = _d.States[t.Level].IsBrain ? t.Level : _d.States[t.Level].Brain;
                perBrain.TryGetValue(brain, out var count);
                perBrain[brain] = count + 1;
                if (count == NpcLimits.TransitionsPerBrain) Fail("The brain of " + Name(brain) + " has more than " + NpcLimits.TransitionsPerBrain + " transitions.");
            }
            foreach (var s in _d.States)
                if (s.ActionIndex >= 0) Arguments(s);
        }

        private void States()
        {
            var states = _d.States;
            var depth = new int[states.Length];
            var subBrains = new int[states.Length];
            var perBrain = new int[states.Length];
            var keys = new HashSet<long>();
            foreach (var s in states)
            {
                var i = s.Index;
                if (s.Kind > NpcStateKind.Exit) Fail(Name(i) + " is of an unknown kind.");
                if (!keys.Add(s.Key)) Fail(Name(i) + " has the key of another state (two states with one id in one brain?).");
                if (i > 0)
                {
                    var parent = states[s.Parent];
                    s.Brain = parent.IsBrain ? parent.Index : parent.Brain;
                    depth[i] = parent.IsBrain ? 1 : depth[parent.Index] + 1;
                    subBrains[i] = subBrains[parent.Index] + (s.Kind == NpcStateKind.SubBrain ? 1 : 0);
                    if (string.IsNullOrEmpty(s.Name) || s.Name.Length > NpcLimits.NameLength) Fail("A state needs a name of at most " + NpcLimits.NameLength + " characters: " + Name(i) + ".");
                    if (depth[i] > NpcLimits.NestingInBrain) Fail(Name(i) + " is nested deeper than " + NpcLimits.NestingInBrain + " levels.");
                    if (subBrains[i] > NpcLimits.SubBrainNesting) Fail(Name(i) + " nests more than " + NpcLimits.SubBrainNesting + " sub-brains.");
                    if (++perBrain[s.Brain] == NpcLimits.StatesPerBrain + 1) Fail("The brain of " + Name(s.Brain) + " has more than " + NpcLimits.StatesPerBrain + " states.");
                }

                if (s.Kind == NpcStateKind.Parallel)
                {
                    if (s.ChildCount < NpcLimits.MinBranches || s.ChildCount > NpcLimits.MaxBranches)
                        Fail(Name(i) + " is a parallel: it needs " + NpcLimits.MinBranches + " to " + NpcLimits.MaxBranches + " branches.");
                    for (var c = s.FirstChild; c < s.FirstChild + s.ChildCount; c++)
                        if (states[c].Kind != NpcStateKind.Composite) Fail("A branch of a parallel is a group: " + Name(c) + ".");
                    if (s.Globals.Count > 0) Fail(Name(i) + " is a parallel: it has no “Any time” transitions of its own.");
                }
                else if (s.IsContainer)
                {
                    if (s.ChildCount == 0) Fail(Name(i) + " has no states.");
                    else if (s.StartChild < s.FirstChild || s.StartChild >= s.FirstChild + s.ChildCount) Fail(Name(i) + " has no start.");
                }
                else if (s.ChildCount > 0 || s.Globals.Count > 0) Fail(Name(i) + " cannot hold states.");

                if (s.ActionIndex >= 0 && s.Kind != NpcStateKind.Action) Fail(Name(i) + " cannot have an action.");
                s.Action = s.ActionIndex < 0 ? null : _d.Actions[s.ActionIndex];
                if ((s.Flags & NpcStateFlags.Resume) != 0 && (s.Kind != NpcStateKind.Composite || i == 0)) Fail("Only a group can remember its step: " + Name(i) + ".");
                if ((s.Flags & NpcStateFlags.Uninterruptible) != 0 && (s.Kind == NpcStateKind.Exit || i == 0)) Fail(Name(i) + " cannot be uninterruptible.");
                if (s.Exits.Count > 0 && s.Kind != NpcStateKind.SubBrain) Fail("Only a sub-brain has named exits: " + Name(i) + ".");
                if (s.Kind == NpcStateKind.Exit)
                {
                    if (s.ExitStatus != NpcStatus.Success && s.ExitStatus != NpcStatus.Failure) Fail(Name(i) + " must end with success, failure or a named exit.");
                    if (s.ExitIndex >= 0)
                    {
                        if (s.ExitIndex >= states[s.Brain].Exits.Count) Fail(Name(i) + " leaves by an exit its brain does not have.");
                        if (s.ExitStatus != NpcStatus.Success) Fail("A named exit is a success: " + Name(i) + ".");
                    }
                }
                else if (s.ExitIndex >= 0) Fail(Name(i) + " is not an exit.");
            }
        }

        private void Declarations()
        {
            var ids = new HashSet<Guid>();
            foreach (var a in _d.Actions)
                if (a == null || !ids.Add(a.Id)) Fail("Two actions have one id.");
            ids.Clear();
            foreach (var q in _d.Queries)
                if (q == null || !ids.Add(q.Id)) Fail("Two queries have one id.");
            ids.Clear();
            foreach (var e in _d.Events)
                if (e == null || !ids.Add(e.Id)) Fail("Two events have one id.");
        }

        private void Variables()
        {
            var keys = new HashSet<long>();
            var perBrain = new Dictionary<int, int>();
            var parameters = 0;
            foreach (var v in _d.Variables)
            {
                if (string.IsNullOrEmpty(v.Name) || v.Name.Length > NpcLimits.NameLength) Fail("A variable needs a name of at most " + NpcLimits.NameLength + " characters.");
                if (v.Type == NpcValueType.None || !NpcValueTypes.IsDefined(v.Type)) Fail("The variable “" + v.Name + "” has no type.");
                if (v.Scope > NpcScope.Shared) Fail("The variable “" + v.Name + "” has an unknown scope.");
                if (v.Default.Type != v.Type) Fail("The default of the variable “" + v.Name + "” is not of its type.");
                if (!keys.Add(v.Key)) Fail("Two variables have the key of “" + v.Name + "” (two with one name in one brain?).");
                if (v.Scope == NpcScope.Local ? !_d.States[v.Owner].IsBrain : v.Owner != 0) Fail("The variable “" + v.Name + "” belongs to no brain.");
                if (v.Keep && v.Scope != NpcScope.Local) Fail("Only a local variable can be kept: “" + v.Name + "”.");
                if (v.Scope == NpcScope.Param)
                {
                    if (++parameters == NpcLimits.ParamsPerBrain + 1) Fail("A brain has at most " + NpcLimits.ParamsPerBrain + " parameters.");
                }
                else if (v.Scope != NpcScope.Shared)
                {
                    perBrain.TryGetValue(v.Owner, out var count);
                    perBrain[v.Owner] = count + 1;
                    if (count == NpcLimits.VariablesPerBrain) Fail("A brain has at most " + NpcLimits.VariablesPerBrain + " variables.");
                }
            }
        }

        private void Transition(BrainTransition t)
        {
            var states = _d.States;
            var level = states[t.Level];
            if (level.Kind == NpcStateKind.Parallel) Fail("The branches of a parallel have no transitions between them: " + Name(t) + ".");
            else if (!level.IsContainer) Fail(Name(t) + " belongs to a state that is no level.");
            if (t.From >= 0 && states[t.From].Kind == NpcStateKind.Exit) Fail("Nothing leaves an exit: " + Name(t) + ".");

            if (t.To == 0) Fail("Nothing leads to the root.");
            else if (t.To > 0 && states[t.To].Parent != t.Level && !LeadsToOuterExit(t)) Fail(Name(t) + " leads into another level (only an exit of an outer level of the same brain may).");

            if (t.Kind == NpcTransitionKind.Finish)
            {
                if (t.EventIndex >= 0) Fail(Name(t) + " waits for the state to finish; it cannot wait for an event.");
                if (t.From >= 0) FinishOn(t);
            }
            else if (t.EventIndex < 0 && t.Condition.Count == 0) Fail(Name(t) + " needs an event or a condition.");

            if (t.Has(NpcTransitionFlags.Interrupt))
            {
                if (t.Kind != NpcTransitionKind.Global) Fail("Only a global transition can interrupt: " + Name(t) + ".");
                if (t.To < 0 || states[t.To].Kind == NpcStateKind.Exit) Fail("An interrupt needs a state to go to: " + Name(t) + ".");
            }
            if (t.Has(NpcTransitionFlags.Reenter) && t.Kind != NpcTransitionKind.Global) Fail("Only a global transition needs leave to enter an active state again: " + Name(t) + ".");
            if (t.Has(NpcTransitionFlags.Force) && t.Kind == NpcTransitionKind.Finish) Fail("A finished state needs no force: " + Name(t) + ".");
            if (!(t.Cooldown >= 0) || float.IsInfinity(t.Cooldown) || t.CooldownFrom > NpcCooldownFrom.Exit) Fail(Name(t) + " has a wrong cooldown.");
            if (t.MaxFires < 0 || t.FiresScope > NpcFiresScope.Level) Fail(Name(t) + " has a wrong limit of fires.");

            Condition(t);
            if (t.Effects.Count > NpcLimits.Effects) Fail(Name(t) + " has more than " + NpcLimits.Effects + " effects.");
            for (var i = t.Effects.Start; i < t.Effects.End; i++) Effect(t, _d.Effects[i]);
        }

        private bool LeadsToOuterExit(BrainTransition t)
        {
            var states = _d.States;
            if (states[t.To].Kind != NpcStateKind.Exit) return false;
            // up from the level to the level of the exit, without leaving the brain or the branch of a parallel
            for (var x = t.Level; x > 0; x = states[x].Parent)
            {
                if (x == states[t.To].Parent) return true;
                if (states[x].Kind == NpcStateKind.SubBrain || states[x].Kind == NpcStateKind.Parallel) return false;
            }
            return states[t.To].Parent == 0;
        }

        private void FinishOn(BrainTransition t)
        {
            var from = _d.States[t.From];
            switch (t.On)
            {
                case NpcFinishOn.Success:
                case NpcFinishOn.Failure:
                case NpcFinishOn.Any:
                    break;
                case NpcFinishOn.Outcome:
                    if (from.ActionIndex < 0 || t.OnIndex < 0 || t.OnIndex >= _d.Actions[from.ActionIndex].Outcomes.Count) Fail(Name(t) + " waits for an outcome the action does not have.");
                    break;
                case NpcFinishOn.Exit:
                    if (from.Kind == NpcStateKind.Action || from.Kind == NpcStateKind.Exit) Fail(Name(t) + " waits for a named exit, but the state has none.");
                    else if (t.OnIndex < 0 || t.OnIndex >= _d.States[from.Kind == NpcStateKind.SubBrain ? from.Index : from.Brain].Exits.Count)
                        Fail(Name(t) + " waits for a named exit that is not there.");
                    break;
                default:
                    Fail(Name(t) + " waits for an unknown result.");
                    break;
            }
        }

        // ── values ──

        /// <summary>The type an operand gives, seen from <paramref name="at"/> (a state) and with the event of the transition; false, with a problem, when it gives none.</summary>
        private bool TypeOf(NpcOperand o, int at, NpcEventType heard, string where, out NpcValueType type)
        {
            type = NpcValueType.None;
            switch (o.Kind)
            {
                case NpcOperandKind.Constant:
                    if (o.Index < 0 || o.Index >= _d.Constants.Length) return Fail(where + " has a constant that is not there.");
                    type = _d.Constants[o.Index].Type;
                    return type != NpcValueType.None || Fail(where + " has an empty constant.");
                case NpcOperandKind.Variable:
                    if (o.Index < 0 || o.Index >= _d.Variables.Length) return Fail(where + " names a variable that is not there.");
                    var v = _d.Variables[o.Index];
                    if (v.Scope == NpcScope.Local && !IsWithin(at, v.Owner)) return Fail(where + " cannot see the local variable “" + v.Name + "” of another brain.");
                    type = v.Type;
                    return true;
                case NpcOperandKind.EventField:
                    if (heard == null || o.Index < 0 || o.Index >= heard.Fields.Count) return Fail(where + " reads a field of an event it does not have.");
                    type = heard.Fields[o.Index].Type;
                    return true;
                default:
                    return Fail(where + " lacks a value.");
            }
        }

        private bool IsWithin(int state, int ancestor)
        {
            for (var x = state; x >= 0; x = _d.States[x].Parent)
                if (x == ancestor) return true;
            return false;
        }

        private void Expect(NpcOperand o, NpcValueType expected, int at, NpcEventType heard, string where)
        {
            if (TypeOf(o, at, heard, where, out var type) && !NpcValueTypes.Fits(expected, type)) Fail(where + " needs " + expected + ", not " + type + ".");
        }

        private void Condition(BrainTransition t)
        {
            if (t.Condition.Count == 0) return;
            if (t.Condition.Count > NpcLimits.ConditionNodes)
            {
                Fail(Name(t) + " has a condition of more than " + NpcLimits.ConditionNodes + " nodes.");
                return;
            }
            var where = "The condition of " + Name(t);
            var depths = new Stack<int>();
            for (var i = t.Condition.Start; i < t.Condition.End; i++)
            {
                var op = _d.Conditions[i];
                if (op.Compare > NpcCompare.GreaterOrEqual) Fail(where + " compares in an unknown way.");
                if (op.Kind >= NpcConditionKind.All)
                {
                    var children = op.Kind == NpcConditionKind.Not ? 1 : op.Value;
                    if (op.Kind > NpcConditionKind.Not || children < 1 || children > depths.Count)
                    {
                        Fail(where + " is broken.");
                        return;
                    }
                    var deepest = 0;
                    for (var c = 0; c < children; c++) deepest = Math.Max(deepest, depths.Pop());
                    depths.Push(deepest + 1);
                    continue;
                }
                depths.Push(1);
                switch (op.Kind)
                {
                    case NpcConditionKind.Compare:
                        if (TypeOf(op.A, t.Level, t.Event, where, out var a) && TypeOf(op.B, t.Level, t.Event, where, out var b)) Compared(op.Compare, a, b, where);
                        break;
                    case NpcConditionKind.Quest:
                        Expect(op.A, NpcValueType.Quest, t.Level, t.Event, where);
                        break;
                    case NpcConditionKind.Chain:
                        Expect(op.A, NpcValueType.QuestChain, t.Level, t.Event, where);
                        break;
                    case NpcConditionKind.ItemCount:
                        Expect(op.A, NpcValueType.Item, t.Level, t.Event, where);
                        Expect(op.B, NpcValueType.Int, t.Level, t.Event, where);
                        if (op.Value < 0 || op.Value > (int)NpcItemOwner.Player) Fail(where + " counts the items of nobody.");
                        break;
                    case NpcConditionKind.TimeInState:
                        Expect(op.B, NpcValueType.Duration, t.Level, t.Event, where);
                        break;
                    case NpcConditionKind.Chance:
                        Expect(op.A, NpcValueType.Float, t.Level, t.Event, where);
                        break;
                    case NpcConditionKind.Query:
                        if (op.Value < 0 || op.Value >= _d.Queries.Length || !Inside(op.Args, _d.Operands.Length))
                        {
                            Fail(where + " asks an unknown query.");
                            break;
                        }
                        var query = _d.Queries[op.Value];
                        if (op.Args.Count != query.Params.Count) Fail(where + " gives " + query.Name + " a wrong number of arguments.");
                        else
                            for (var p = 0; p < query.Params.Count; p++) Expect(_d.Operands[op.Args.Start + p], query.Params[p].Type, t.Level, t.Event, where);
                        if (TypeOf(op.B, t.Level, t.Event, where, out var other)) Compared(op.Compare, query.Result, other, where);
                        break;
                }
            }
            if (depths.Count != 1) Fail(where + " is broken.");
            else if (depths.Peek() > NpcLimits.ConditionDepth) Fail(where + " is deeper than " + NpcLimits.ConditionDepth + ".");
        }

        private void Compared(NpcCompare compare, NpcValueType a, NpcValueType b, string where)
        {
            if (!NpcValueTypes.Comparable(a, b)) Fail(where + " compares " + a + " with " + b + ".");
            else if (compare >= NpcCompare.Less && !NpcValueTypes.Ordered(a)) Fail(where + " cannot put " + a + " in order.");
        }

        private void Effect(BrainTransition t, NpcEffect effect)
        {
            var where = "An effect of " + Name(t);
            if (effect.Kind > NpcEffectKind.Add)
            {
                Fail(where + " is of an unknown kind.");
                return;
            }
            if (!Writable(new NpcOperand(NpcOperandKind.Variable, effect.Variable), t.Level, where, out var target)) return;
            if (effect.Kind == NpcEffectKind.Add && !NpcValueTypes.IsNumber(target)) Fail(where + " adds to something that is no number.");
            Expect(effect.Value, target, t.Level, t.Event, where);
        }

        private bool Writable(NpcOperand o, int at, string where, out NpcValueType type)
        {
            type = NpcValueType.None;
            if (o.Kind != NpcOperandKind.Variable) return Fail(where + " needs a variable to write to.");
            if (!TypeOf(o, at, null, where, out type)) return false;
            return _d.Variables[o.Index].Scope != NpcScope.Param || Fail(where + " writes to a parameter.");
        }

        private void Arguments(BrainState s)
        {
            var action = _d.Actions[s.ActionIndex];
            var where = "The action " + action.Name + " of " + Name(s.Index);
            // actions are seen from the level of their state, and from no event
            var at = s.Parent;
            if (action.Id == NpcBuiltins.SendEvent.Id)
            {
                SendEvent(s, at, where);
                return;
            }
            if (s.Args.Count != action.Params.Count)
            {
                Fail(where + " has " + s.Args.Count + " arguments for " + action.Params.Count + " parameters.");
                return;
            }
            for (var p = 0; p < action.Params.Count; p++)
            {
                var operand = _d.Operands[s.Args.Start + p];
                if (action.Params[p].Type != NpcValueType.None) Expect(operand, action.Params[p].Type, at, null, where);
                else TypeOf(operand, at, null, where, out _);
            }
            if (action.Id == NpcBuiltins.SetMemory.Id)
            {
                if (Writable(_d.Operands[s.Args.Start], at, where, out var target)) Expect(_d.Operands[s.Args.Start + 1], target, at, null, where);
            }
            else if (action.Id == NpcBuiltins.MoveTo.Id)
            {
                if (TypeOf(_d.Operands[s.Args.Start], at, null, where, out var target) &&
                    target != NpcValueType.Marker && target != NpcValueType.Entity && target != NpcValueType.Position) Fail(where + " needs a marker, an object or a position, not " + target + ".");
            }
        }

        private void SendEvent(BrainState s, int at, string where)
        {
            // event, kind of the target, the target, then a value for each field
            if (s.Args.Count < 3 || !Constant(_d.Operands[s.Args.Start], NpcValueType.Int, out var heard) || heard.AsInt < 0 || heard.AsInt >= _d.Events.Length ||
                !Constant(_d.Operands[s.Args.Start + 1], NpcValueType.Enum, out var kind) || kind.AsInt < 0 || kind.AsInt > (int)NpcSendTarget.Entity)
            {
                Fail(where + " is broken.");
                return;
            }
            var target = _d.Operands[s.Args.Start + 2];
            if ((NpcSendTarget)kind.AsInt == NpcSendTarget.Profile) Expect(target, NpcValueType.Npc, at, null, where);
            else if ((NpcSendTarget)kind.AsInt == NpcSendTarget.Entity) Expect(target, NpcValueType.Entity, at, null, where);
            var type = _d.Events[heard.AsInt];
            if (s.Args.Count != 3 + type.Fields.Count)
            {
                Fail(where + " needs a value for each field of " + type.Name + ".");
                return;
            }
            for (var f = 0; f < type.Fields.Count; f++) Expect(_d.Operands[s.Args.Start + 3 + f], type.Fields[f].Type, at, null, where);
        }

        private bool Constant(NpcOperand o, NpcValueType type, out NpcValue value)
        {
            value = default;
            if (o.Kind != NpcOperandKind.Constant || o.Index < 0 || o.Index >= _d.Constants.Length || _d.Constants[o.Index].Type != type) return false;
            value = _d.Constants[o.Index];
            return true;
        }
    }
}
