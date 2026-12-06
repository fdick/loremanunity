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
                        if (!TryLeaf(op, child, heard.Fields, out var leaf))
                        {
                            CannotWorkOut(t, op);
                            return false;
                        }
                        stack[top++] = leaf;
                        break;
                }
            }
            return stack[0];
        }

        private bool TryLeaf(in NpcConditionOp op, int child, NpcValue[] fields, out bool result)
        {
            result = false;
            switch (op.Kind)
            {
                case NpcConditionKind.Compare:
                    result = Compare(op.Compare, Evaluate(op.A, fields), Evaluate(op.B, fields));
                    return true;

                case NpcConditionKind.Quest:
                case NpcConditionKind.Chain:
                    try
                    {
                        if (World.QuestStates == null || !TryState(op.Kind, Evaluate(op.A, fields).AsId, out var state)) return false;
                        result = (state == op.Value) == (op.Compare == NpcCompare.Equal);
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
                        result = Compare(op.Compare, NpcValue.Int(count), Evaluate(op.B, fields));
                        return true;
                    }
                    catch (Exception e)
                    {
                        World.Log.Error("Loreman NPC " + Id + ": the inventory failed.", e);
                        return false;
                    }

                case NpcConditionKind.TimeInState:
                    result = Compare(op.Compare, NpcValue.Duration((float)(World.Now - _frames[child].EnteredAt)), Evaluate(op.B, fields));
                    return true;

                case NpcConditionKind.Chance:
                    result = _random.NextDouble() < Evaluate(op.A, fields).AsDouble;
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
                    result = Compare(op.Compare, answer, Evaluate(op.B, fields));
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
