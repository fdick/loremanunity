using System;

namespace Loreman.Npc
{
    // Conditions, in postfix order. Every leaf is worked out (no short cut): when one cannot be, the whole condition is false, even under “not”.
    public sealed partial class NpcInstance
    {
        private bool Holds(BrainTransition t, int child, in Heard heard)
        {
            var stack = World.ConditionStack;
            var top = 0;
            var rec = _rec;
            if (rec != null) rec.BeginCondition(t);
            for (var i = t.Condition.Start; i < t.Condition.End; i++)
            {
                var op = Program.Conditions[i];
                switch (op.Kind)
                {
                    case NpcConditionKind.Not:
                        stack[top - 1] = !stack[top - 1];
                        break;
                    case NpcConditionKind.All:
                    case NpcConditionKind.Any:
                        var any = op.Kind == NpcConditionKind.Any;
                        var result = !any;
                        for (var c = 0; c < op.Value; c++)
                        {
                            var value = stack[--top];
                            result = any ? result || value : result && value;
                        }
                        stack[top++] = result;
                        break;
                    default:
                        if (!TryLeaf(i, op, child, heard.Fields, out var leaf))
                        {
                            CannotWorkOut(t, op);
                            if (rec != null) EndCondition(rec, t, 2);
                            return false;
                        }
                        stack[top++] = leaf;
                        break;
                }
                if (rec != null)
                {
                    rec.Leaves[i].Known = true;
                    rec.Leaves[i].Result = stack[top - 1];
                }
            }
            if (rec != null) EndCondition(rec, t, (sbyte)(stack[0] ? 1 : 0));
            return stack[0];
        }

        /// <summary>What the condition of a transition came to, for a tool that looks at it later (it never works the condition out again).</summary>
        private void EndCondition(Recorder rec, BrainTransition t, sbyte answer)
        {
            rec.Transitions[t.Index].Condition = answer;
            rec.Transitions[t.Index].ConditionTick = _tick;
        }

        private bool TryLeaf(int at, in NpcConditionOp op, int child, NpcValue[] fields, out bool result)
        {
            result = false;
            switch (op.Kind)
            {
                case NpcConditionKind.Compare:
                    var left = Evaluate(op.A, fields);
                    var right = Evaluate(op.B, fields);
                    result = Compare(op.Compare, left, right);
                    if (_rec != null) Seen(at, left, right);
                    return true;

                case NpcConditionKind.Quest:
                case NpcConditionKind.Chain:
                    try
                    {
                        if (World.QuestStates == null || !TryState(op.Kind, Evaluate(op.A, fields).AsId, out var state)) return false;
                        result = (state == op.Value) == (op.Compare == NpcCompare.Equal);
                        if (_rec != null) Seen(at, NpcValue.Int(state), default);
                        return true;
                    }
                    catch (Exception e)
                    {
                        World.Log.Error("Loreman NPC " + Id + ": the quest states failed.", e);
                        return false;
                    }

                case NpcConditionKind.ItemCount:
                    try
                    {
                        if (World.Inventory == null || !World.Inventory.TryGetCount(this, (NpcItemOwner)op.Value, Evaluate(op.A, fields).AsId, out var count)) return false;
                        var wanted = Evaluate(op.B, fields);
                        result = Compare(op.Compare, NpcValue.Int(count), wanted);
                        if (_rec != null) Seen(at, NpcValue.Int(count), wanted);
                        return true;
                    }
                    catch (Exception e)
                    {
                        World.Log.Error("Loreman NPC " + Id + ": the inventory failed.", e);
                        return false;
                    }

                case NpcConditionKind.TimeInState:
                    var spent = NpcValue.Duration((float)(World.Now - _frames[child].EnteredAt));
                    var limit = Evaluate(op.B, fields);
                    result = Compare(op.Compare, spent, limit);
                    if (_rec != null) Seen(at, spent, limit);
                    return true;

                case NpcConditionKind.Chance:
                    var roll = _random.NextDouble();
                    var chance = Evaluate(op.A, fields);
                    result = roll < chance.AsDouble;
                    if (_rec != null) Seen(at, NpcValue.Float(roll), chance);
                    return true;

                case NpcConditionKind.Query:
                    var query = _binding.Queries[op.Value];
                    if (query == null) return false;
                    NpcValue answer;
                    try
                    {
                        var context = Context(child, Program.States[_frames[child].State]);
                        if (!query.TryEvaluate(context, new NpcArgs(this, op.Args), out answer)) return false;
                    }
                    catch (Exception e)
                    {
                        World.Log.Error("Loreman NPC " + Id + ": the query " + Program.Queries[op.Value].Name + " failed.", e);
                        return false;
                    }
                    if (!NpcValueTypes.Fits(Program.Queries[op.Value].Result, answer.Type)) return false;
                    var expected = Evaluate(op.B, fields);
                    result = Compare(op.Compare, answer, expected);
                    if (_rec != null) Seen(at, answer, expected);
                    return true;

                default:
                    return false;
            }
        }

        private bool TryState(NpcConditionKind kind, Guid id, out int state)
        {
            bool known;
            if (kind == NpcConditionKind.Quest)
            {
                known = World.QuestStates.TryGetQuestState(id, out var quest);
                state = (int)quest;
            }
            else
            {
                known = World.QuestStates.TryGetChainState(id, out var chain);
                state = (int)chain;
            }
            return known;
        }

        private static bool Compare(NpcCompare compare, in NpcValue a, in NpcValue b)
        {
            if (!NpcValueTypes.IsNumber(a.Type))
            {
                if (compare == NpcCompare.Equal) return a.Equals(b);
                if (compare == NpcCompare.NotEqual) return !a.Equals(b);
            }
            var x = a.AsDouble;
            var y = b.AsDouble;
            switch (compare)
            {
                case NpcCompare.Equal: return x == y;
                case NpcCompare.NotEqual: return x != y;
                case NpcCompare.Less: return x < y;
                case NpcCompare.LessOrEqual: return x <= y;
                case NpcCompare.Greater: return x > y;
                default: return x >= y;
            }
        }

        private void CannotWorkOut(BrainTransition t, in NpcConditionOp op)
        {
            if (_binding.WarnedCondition) return;
            _binding.WarnedCondition = true;
            var level = Program.States[t.Level];
            World.Log.Warning("Loreman: a condition of the brain “" + Program.Name + "” cannot be worked out (a " + op.Kind + " in the level " + level + ", NPC " + Id +
                              "): a missing quest, or nobody to answer. Such a condition is false. (Said once for a brain.)");
        }
    }
}
