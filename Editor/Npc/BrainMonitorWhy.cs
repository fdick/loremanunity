using System;
using System.Collections.Generic;
using System.Linq;
using Loreman.Npc;

namespace Loreman.Dialogues.Editor
{
    /// <summary>What an answer of an arrow means for somebody who waits for it: it decides the colour of the badge.</summary>
    internal enum BrainTone
    {
        /// <summary>It was taken.</summary>
        Taken,

        /// <summary>It is ready, or holds the NPC where it is.</summary>
        Ready,

        /// <summary>It waits for something to happen.</summary>
        Waiting,

        /// <summary>Its condition says no.</summary>
        False,

        /// <summary>Something stops it.</summary>
        Blocked,

        /// <summary>It is not looked at now.</summary>
        Idle,
    }

    /// <summary>A line of the “why” panel: a header, or one arrow with what stops it.</summary>
    internal sealed class BrainWhyRow
    {
        public bool IsHeader;

        /// <summary>The words of a header, or of the arrow (“→ Rest”, “Walk → Rest”).</summary>
        public string Title = string.Empty;

        public BrainTone Tone = BrainTone.Idle;

        /// <summary>The word of the badge.</summary>
        public string Word = string.Empty;

        /// <summary>The one short thing the badge does not say (“go == true (now false)”, “waits Alarm”); may be empty.</summary>
        public string Fact = string.Empty;

        /// <summary>The whole of it, for the tooltip: the sentence, what the arrow waits for, the parts of the condition and the flags.</summary>
        public string Detail = string.Empty;

        public int Transition = -1;

        public override string ToString() => IsHeader ? Title : "[" + Word + "] " + Title + (Fact.Length > 0 ? "  " + Fact : string.Empty);
    }

    /// <summary>An answer of the panel: a heading, at most one short line, and the arrows behind it.</summary>
    internal sealed class BrainWhyReport
    {
        public string Title = string.Empty;

        /// <summary>The one thing that stands in the way, short; empty when the rows say it all.</summary>
        public string Summary = string.Empty;

        /// <summary>The same at length, with the rule of the engine behind it: for the tooltip.</summary>
        public string Detail = string.Empty;

        public readonly List<BrainWhyRow> Rows = new List<BrainWhyRow>();

        public void Header(string text, string detail = "") => Rows.Add(new BrainWhyRow { IsHeader = true, Title = text, Detail = detail });
    }

    /// <summary>A row of the list of connections: one transition in words.</summary>
    internal sealed class BrainConnectionRow
    {
        public int Transition;

        /// <summary>What marks it on the graph where its words are not: the letter of its badge, or the “×3” of a line it shares; empty else.</summary>
        public string Badge = string.Empty;

        /// <summary>“From → To · if …”.</summary>
        public string Text = string.Empty;

        public override string ToString() => (Badge.Length > 0 ? "[" + Badge + "] " : string.Empty) + Text;
    }

    /// <summary>A line of “In” or “Out” of the picked state: one arrow, the line over a group of inherited ones, or “—” for none.</summary>
    internal sealed class BrainLinkRow
    {
        /// <summary>The words of a line that is no arrow; empty for an arrow.</summary>
        public string Heading = string.Empty;

        public bool Inherited;
        public int Transition = -1;

        /// <summary>“← Walk”, “→ Back”.</summary>
        public string Title = string.Empty;

        /// <summary>“end: success”, “on Alarm”.</summary>
        public string Trigger = string.Empty;

        /// <summary>The word of the badge; empty when the arrow is not looked at now, which needs none.</summary>
        public string Word = string.Empty;

        public BrainTone Tone = BrainTone.Idle;

        /// <summary>The tooltip.</summary>
        public string Detail = string.Empty;

        /// <summary>The state at the other end, to walk to; -1 for none.</summary>
        public int Jump = -1;

        public string JumpName = string.Empty;

        public override string ToString() => Heading.Length > 0 ? Heading : Title + " · " + Trigger + (Word.Length > 0 ? " [" + Word + "]" : string.Empty);
    }

    internal sealed class BrainLinkSections
    {
        /// <summary>The state's own arrows: the inherited ones are not counted.</summary>
        public int InCount;

        public int OutCount;
        public readonly List<BrainLinkRow> In = new List<BrainLinkRow>();
        public readonly List<BrainLinkRow> Out = new List<BrainLinkRow>();

        /// <summary>The arrows of the states around it that apply to it too, under the lines that say why, into it first; folded away under “Also: N inherited”.</summary>
        public readonly List<BrainLinkRow> Inherited = new List<BrainLinkRow>();

        /// <summary>How many arrows <see cref="Inherited"/> has (its lines not counted).</summary>
        public int InheritedCount;
    }

    /// <summary>The head of a picked state in Info: what it is, whether the NPC is there, and when it is not, the one main reason.</summary>
    internal sealed class BrainStateHead
    {
        /// <summary>“Work › Carry home”.</summary>
        public string Title = string.Empty;

        /// <summary>“Action · Probe”, “Group”, “Sub-brain”, “Exit · success”.</summary>
        public string Kind = string.Empty;

        /// <summary>The arguments of the action, a line each: for the tooltip.</summary>
        public string KindDetail = string.Empty;

        /// <summary>“Now · 1.0 s”, “Put aside”, “Ended”; empty when the NPC is not there.</summary>
        public string Status = string.Empty;

        public BrainTone Tone = BrainTone.Idle;

        /// <summary>Why the NPC is not there, in one short line; empty while it is.</summary>
        public string Reason = string.Empty;

        /// <summary>The whole of it, for the tooltip of the line.</summary>
        public string ReasonDetail = string.Empty;

        public override string ToString() => Title + " | " + Kind + (Status.Length > 0 ? " | " + Status : string.Empty) + (Reason.Length > 0 ? " | " + Reason : string.Empty);
    }

    /// <summary>
    /// “Why does it not go there?” in few words, from what the NPC recorded (<see cref="NpcInspector"/>): nothing is worked out again. For the states the NPC is in: what can happen next, in the
    /// order it is checked. For any other state: the arrows that lead to it and what each of them waits for. What is shown is facts; the rules of the engine behind them are in the tooltips.
    /// </summary>
    internal static class BrainWhy
    {
        // ── one arrow ──

        /// <summary>An arrow of the graph in words, with the whole of what it waits for.</summary>
        public static BrainConnectionRow Connection(BrainProgram program, BrainGraphEdge edge, NpcTransitionInfo info)
        {
            var any = edge.From.Kind == BrainGraphNodeKind.AnyState;
            var back = edge.To.Kind == BrainGraphNodeKind.Back;
            var from = any ? "Any time" + (edge.From.State == 0 ? string.Empty : " in " + Name(program, edge.From.State)) : Name(program, edge.From.State);
            var pair = !any && !back ? Pair(program, edge.From.State, edge.To.State) : from + " → " + (back ? "Resume" : Name(program, edge.To.State));
            return new BrainConnectionRow
            {
                Transition = edge.Transition, Badge = edge.Link.Badge ? edge.Link.Letter : edge.Link.Edges.Count > 1 ? "×" + edge.Link.Edges.Count : string.Empty,
                Text = pair + (info == null ? string.Empty : " · " + When(info)),
            };
        }

        /// <summary>What the arrow waits for, short: “on Alarm”, “end: success” (the state has ended, and how; “end”: any way), “if hour >= 22”. As Loreman says it.</summary>
        public static string When(NpcTransitionInfo t)
        {
            var parts = new List<string>(2);
            if (t.EventName.Length > 0) parts.Add("on " + t.EventName);
            else if (t.FinishOn.Length > 0)
            {
                parts.Add(End(t.FinishOn));
            }
            if (t.Condition.Length > 0) parts.Add("if " + BrainWords.Compact(Bare(t.Condition)));
            return parts.Count == 0 ? "right away" : string.Join(", ", parts);
        }

        /// <summary>How a state ended, as an arrow waits for it: “end: success”, “end: Found”; “end” for any way. <paramref name="finishOn"/> is <see cref="NpcTransitionInfo.FinishOn"/>.</summary>
        public static string End(string finishOn)
        {
            switch (finishOn)
            {
                case "Success": return "end: success";
                case "Failure": return "end: failure";
                case "any result": return "end";
            }
            foreach (var lead in new[] { "outcome ", "exit " })
                if (finishOn.StartsWith(lead, StringComparison.Ordinal)) return "end: " + finishOn.Substring(lead.Length);
            return "end: " + finishOn;
        }

        // “(a AND b)” without the outer brackets
        private static string Bare(string condition)
        {
            if (condition.Length < 2 || condition[0] != '(' || condition[condition.Length - 1] != ')') return condition;
            var depth = 0;
            for (var i = 0; i < condition.Length - 1; i++)
            {
                if (condition[i] == '(') depth++;
                else if (condition[i] == ')') depth--;
                if (depth == 0) return condition;
            }
            return condition.Substring(1, condition.Length - 2);
        }

        private static string Name(BrainProgram program, int state) => state > 0 && state < program.StateCount ? BrainWords.Path(program.State(state).Path) : "the brain";

        // states side by side need not both say what is around them
        private static string Pair(BrainProgram program, int from, int to)
        {
            var side = from > 0 && to > 0 && program.State(from).Parent == program.State(to).Parent;
            return side ? program.State(from).Name + " → " + program.State(to).Name : Name(program, from) + " → " + Name(program, to);
        }

        private static string To(NpcTransitionInfo t) => t.To < 0 ? "Resume" : BrainWords.Path(t.ToName);

        /// <summary>What an arrow answers now: a badge, a fact, and the sentence behind it.</summary>
        /// <param name="owner">The frame the arrow is checked in (the state it leaves, or the level of an “any time” arrow); null when the NPC is not in it.</param>
        /// <param name="observed">The NPC records its answers.</param>
        public static BrainWhyRow Explain(BrainProgram program, NpcTransitionInfo t, NpcFrameInfo owner, bool observed)
        {
            var row = new BrainWhyRow { Transition = t.Index, Title = "→ " + To(t) };
            var from = Name(program, t.From >= 0 ? t.From : program.Transition(t.Index).Level);

            if (t.Verdict == NpcTransitionVerdict.Suspended) Say(row, BrainTone.Idle, "Put aside", When(t), "Not checked while " + from + " is put aside by an interrupt.");
            else if (owner == null) Say(row, BrainTone.Idle, "Not now", When(t), "Checked only while the NPC is in " + from + ".");
            else if (!observed) Say(row, BrainTone.Idle, "No data", When(t), "The answers are recorded from now on: they appear after the next tick.");
            else Judged(program, t, owner, from, row);

            var detail = new List<string> { row.Detail, "Arrow: " + When(t) };
            if (owner != null && t.Verdict != NpcTransitionVerdict.Suspended)
            {
                if (t.ConditionParts.Count > 0)
                    detail.AddRange(t.ConditionParts.Select(p => (p.Result.HasValue ? p.Result.Value ? "true:  " : "false: " : "not looked at: ") + p.Text + (p.Values.Length > 0 ? "   (" + p.Values + ")" : string.Empty)));
                var stale = !t.Judged && t.JudgedTick > 0 && t.Verdict != NpcTransitionVerdict.NotJudged;
                if (stale) detail.Add("This answer is from an earlier tick (tick " + t.JudgedTick + ").");
            }
            var flags = Flags(t);
            if (flags.Length > 0) detail.Add(flags);
            row.Detail = string.Join("\n", detail);
            return row;
        }

        private static string Flags(NpcTransitionInfo t)
        {
            var flags = new List<string>();
            if (t.IsInterrupt) flags.Add("interrupt: can Resume");
            if (t.IsForced) flags.Add("forced");
            if (t.Reenters) flags.Add("may re-enter");
            if (t.Priority != 0) flags.Add("priority " + t.Priority);
            if (t.Cooldown > 0) flags.Add("cooldown " + BrainMonitorLook.Seconds(t.Cooldown));
            if (t.MaxFires > 0) flags.Add("fired " + t.Fires + " of " + t.MaxFires);
            return string.Join(" · ", flags);
        }

        private static void Say(BrainWhyRow row, BrainTone tone, string word, string fact, string sentence)
        {
            row.Tone = tone;
            row.Word = word;
            row.Fact = fact;
            row.Detail = sentence;
        }

        private static void Judged(BrainProgram program, NpcTransitionInfo t, NpcFrameInfo owner, string from, BrainWhyRow row)
        {
            var target = To(t);
            switch (t.Verdict)
            {
                case NpcTransitionVerdict.NotJudged:
                    if (t.FinishOn.Length > 0 && !owner.Finished)
                    {
                        if (owner.Status == NpcFrameStatus.Waiting) Say(row, BrainTone.Waiting, "Waiting", from + " never ends: no action", from + " has no action, so it never finishes by itself.");
                        else Say(row, BrainTone.Waiting, "Waiting", When(t), "Waits for " + from + " to finish; it is still running.");
                    }
                    else Say(row, BrainTone.Idle, "Not checked", When(t), "Not checked yet: an arrow above it came first, or the next tick has not happened.");
                    break;
                case NpcTransitionVerdict.Fired:
                    Say(row, BrainTone.Taken, "Taken", t.HeardEvent.Length > 0 ? "on " + t.HeardEvent : string.Empty, t.HeardEvent.Length > 0 ? "Taken on the event " + t.HeardEvent + "." : "It was taken.");
                    break;
                case NpcTransitionVerdict.ConditionFalse:
                    var failing = Failing(program, t);
                    var came = t.EventName.Length > 0;
                    Say(row, BrainTone.False, "False", came ? t.EventName + " came; " + failing : failing,
                        (came ? "The event " + t.EventName + " came, but the condition is false: " : "Condition is false: ") + Bare(t.Condition) + ".");
                    break;
                case NpcTransitionVerdict.ConditionUnavailable:
                    Say(row, BrainTone.Blocked, "No answer", "quest gone or query unanswered", "The condition cannot be answered: a quest that is gone, or nobody answers the query.");
                    break;
                case NpcTransitionVerdict.NoEvent:
                    Say(row, BrainTone.Waiting, "Waiting", "waits " + t.EventName, "Waiting for the event " + t.EventName + ".");
                    break;
                case NpcTransitionVerdict.EventNotMatched:
                    Say(row, BrainTone.Waiting, "Waiting", "waits " + t.EventName, "Waiting for the event " + t.EventName + (t.HeardEvent.Length > 0 ? " (the last one was " + t.HeardEvent + ")." : "."));
                    break;
                case NpcTransitionVerdict.BlockedByCooldown:
                    if (double.IsPositiveInfinity(t.CooldownLeft)) Say(row, BrainTone.Blocked, "Cooldown", "starts on leaving " + target, "Cooling down: the time starts when the NPC leaves " + target + ".");
                    else if (t.CooldownLeft > 0) Say(row, BrainTone.Blocked, "Cooldown", BrainMonitorLook.Seconds(t.CooldownLeft) + " left", "It cannot be taken again before its cooldown is over.");
                    else Say(row, BrainTone.Ready, "Ready", "cooldown over", "It was cooling down at the last check; the cooldown is over now.");
                    break;
                case NpcTransitionVerdict.BlockedByMaxFires:
                    var transition = program.Transition(t.Index);
                    var level = transition.FiresScope == NpcFiresScope.Level;
                    var again = !level ? string.Empty : transition.Level == 0 ? "the brain starts again" : Name(program, transition.Level) + " is entered again";
                    var count = t.Fires + "/" + t.MaxFires;
                    Say(row, BrainTone.Blocked, "Used up", level ? count + " until " + again : count + ", for good",
                        "It has fired " + t.Fires + " of " + t.MaxFires + " times: " + (level ? "it can fire again after " + again : "it will not fire again for this NPC") + ".");
                    break;
                case NpcTransitionVerdict.BlockedByUninterruptible:
                    var guard = Quoted(t.Reason);
                    Say(row, BrainTone.Blocked, "Blocked", (guard.Length > 0 ? BrainWords.Path(guard) : "a state") + " can't be interrupted" + (t.EventName.Length > 0 ? "; event waits" : string.Empty), Sentence(t.Reason));
                    break;
                case NpcTransitionVerdict.InterruptBlocked:
                    // the three cases the engine tells apart
                    var why = t.Reason.EndsWith("the active state") ? "target already active" : t.Reason.Contains("already put aside") ? "target is put aside" : "earlier interrupt awaits Resume";
                    Say(row, BrainTone.Blocked, "Blocked", why, Sentence(t.Reason));
                    break;
                case NpcTransitionVerdict.StackFull:
                    Say(row, BrainTone.Blocked, "Blocked", NpcLimits.InterruptStack + " interrupts await Resume", Sentence(t.Reason));
                    break;
                case NpcTransitionVerdict.OverBudget:
                    Say(row, BrainTone.Ready, "Next tick", NpcLimits.TransitionsPerTick + "-transition limit hit", "Ready, but this tick already made " + NpcLimits.TransitionsPerTick + " transitions: it goes on in the next one.");
                    break;
                case NpcTransitionVerdict.AlreadyThere:
                    Say(row, BrainTone.Idle, "Already there", string.Empty, "The NPC is already in " + target + " (only a re-entering arrow enters it again).");
                    break;
                case NpcTransitionVerdict.KeepsState:
                    Say(row, BrainTone.Ready, "Holding", "blocks arrows below", "Its condition is true and the NPC is in " + target + " already: it keeps the arrows below from moving it.");
                    break;
                case NpcTransitionVerdict.Outranked:
                    Say(row, BrainTone.Idle, "Outranked", "by a holding arrow", "Not looked at: an arrow above it holds the NPC.");
                    break;
                case NpcTransitionVerdict.FinishNotMatched:
                    Say(row, BrainTone.False, "Other result", When(t), from + " ended with another result than this arrow waits for.");
                    break;
                default:
                    Say(row, BrainTone.Idle, "Not now", "NPC removed or restarting", Sentence(t.Reason));
                    break;
            }
        }

        // the engine names the state that holds an arrow back in “quotes”
        private static string Quoted(string text)
        {
            var from = text.IndexOf('“');
            var to = text.LastIndexOf('”');
            return from >= 0 && to > from ? text.Substring(from + 1, to - from - 1) : string.Empty;
        }

        private static string Sentence(string reason)
        {
            if (string.IsNullOrEmpty(reason)) return string.Empty;
            var text = char.ToUpperInvariant(reason[0]) + reason.Substring(1);
            return text.EndsWith(".") ? text : text + ".";
        }

        // ── which part of a condition says no ──

        private sealed class Cond
        {
            public NpcConditionKind Kind;
            public Cond[] Of = Array.Empty<Cond>();
            public NpcConditionPartInfo Leaf;
            public bool? Value;
            public string Text;
        }

        private const int Alternatives = 3;

        /// <summary>The comparisons that make a condition false, each with what it looked at; the whole condition when that was not recorded.</summary>
        private static string Failing(BrainProgram program, NpcTransitionInfo t)
        {
            var range = program.Transition(t.Index).Condition;
            var stack = new List<Cond>();
            var leaf = 0;
            for (var i = range.Start; i < range.End; i++)
            {
                var op = program.Conditions[i];
                var node = new Cond { Kind = op.Kind };
                if (op.Kind == NpcConditionKind.Not || op.Kind == NpcConditionKind.All || op.Kind == NpcConditionKind.Any)
                {
                    var count = op.Kind == NpcConditionKind.Not ? 1 : op.Value;
                    node.Of = stack.GetRange(stack.Count - count, count).ToArray();
                    stack.RemoveRange(stack.Count - count, count);
                    if (op.Kind == NpcConditionKind.Not)
                    {
                        node.Value = !node.Of[0].Value;
                        node.Text = "NOT " + node.Of[0].Text;
                    }
                    else
                    {
                        // one false decides an AND and one true an OR, whether or not the other parts have an answer
                        var all = op.Kind == NpcConditionKind.All;
                        node.Value = node.Of.Any(c => c.Value == !all) ? !all : node.Of.All(c => c.Value == all) ? all : (bool?)null;
                        node.Text = "(" + string.Join(all ? " AND " : " OR ", node.Of.Select(c => c.Text)) + ")";
                    }
                }
                else
                {
                    if (leaf >= t.ConditionParts.Count) return BrainWords.Compact(Bare(t.Condition));
                    node.Leaf = t.ConditionParts[leaf++];
                    node.Value = node.Leaf.Result;
                    node.Text = BrainWords.Compact(node.Leaf.Text);
                }
                stack.Add(node);
            }
            var found = new List<string>();
            if (stack.Count == 1) Blame(stack[0], true, found);
            return found.Count > 0 ? string.Join(", ", found) : BrainWords.Compact(Bare(t.Condition));
        }

        // why this part is not what is wanted of it (a NOT turns what is wanted around)
        private static void Blame(Cond c, bool wanted, List<string> into)
        {
            if (!c.Value.HasValue || c.Value.Value == wanted) return;
            if (c.Leaf != null) into.Add((wanted ? string.Empty : "NOT ") + Looked(c));
            else if (c.Kind == NpcConditionKind.Not) Blame(c.Of[0], !wanted, into);
            else if ((c.Kind == NpcConditionKind.All) == wanted)
            {
                foreach (var child in c.Of) Blame(child, wanted, into); // those that decided it
            }
            else if (!wanted) into.Add("NOT " + c.Text); // all of an AND are true, and it should not be
            else
            {
                // an OR with nothing true: any of them would do
                var any = new List<string>();
                foreach (var child in c.Of.Take(Alternatives))
                {
                    var one = new List<string>();
                    if (child.Leaf != null || child.Kind == NpcConditionKind.Not) Blame(child, true, one);
                    any.Add(one.Count == 1 ? one[0] : child.Text);
                }
                into.Add(string.Join(" or ", any) + (c.Of.Length > Alternatives ? " or …" : string.Empty));
            }
        }

        // “hour >= 22 (now 14)”
        private static string Looked(Cond c)
        {
            var values = c.Leaf.Values;
            if (values.Length == 0) return c.Text;
            var equals = values.IndexOf(" = ", StringComparison.Ordinal);
            // the value of the left side needs no name; “a = 1, b = 2” does
            if (equals > 0 && values.IndexOf(", ", StringComparison.Ordinal) < 0 && c.Leaf.Text.StartsWith(values.Substring(0, equals) + " ", StringComparison.Ordinal))
                values = "now " + values.Substring(equals + 3);
            return c.Text + " (" + BrainWords.Compact(values) + ")";
        }

        // ── in and out of a state ──

        private const string Nothing = "—";

        /// <summary>The arrows into and out of a state, each with what it waits for and, when it is looked at now, what it answered.</summary>
        public static BrainLinkSections Sections(NpcSnapshot snap, int state, Func<int, NpcTransitionInfo> infoOf)
        {
            var links = BrainStateLinks.Of(snap.Program, state);
            var sections = new BrainLinkSections { InCount = links.In.Count, OutCount = links.Out.Count };
            Side(sections, sections.In, snap, links.In, links.InAround, true, infoOf);
            Side(sections, sections.Out, snap, links.Out, links.OutAround, false, infoOf);
            return sections;
        }

        // what is about the state itself (its own arrows, where it starts, what an exit ends) is listed; what it inherits from around it goes apart
        private static void Side(BrainLinkSections sections, List<BrainLinkRow> into, NpcSnapshot snap, List<BrainStateArrow> own, List<BrainStateGroup> around, bool incoming, Func<int, NpcTransitionInfo> infoOf)
        {
            if (own.Count == 0) into.Add(new BrainLinkRow { Heading = Nothing });
            foreach (var arrow in own) into.Add(LinkRow(snap, arrow, incoming, infoOf));
            foreach (var group in around)
            {
                var list = group.Inherited ? sections.Inherited : into;
                list.Add(new BrainLinkRow { Heading = group.Inherited ? (incoming ? "In · " : "Out · ") + group.Label : group.Label, Detail = group.Detail, Inherited = true });
                foreach (var arrow in group.Arrows)
                {
                    var row = LinkRow(snap, arrow, incoming, infoOf);
                    row.Inherited = true;
                    list.Add(row);
                    if (group.Inherited) sections.InheritedCount++;
                }
            }
        }

        private static BrainLinkRow LinkRow(NpcSnapshot snap, BrainStateArrow arrow, bool incoming, Func<int, NpcTransitionInfo> infoOf)
        {
            var program = snap.Program;
            var info = infoOf(arrow.Transition);
            var t = program.Transition(arrow.Transition);
            var why = Arrow(snap, info);
            string end;
            if (incoming && t.Kind == NpcTransitionKind.Global)
                end = "Any time" + (t.Level == 0 || t.Level == program.State(arrow.Anchor).Parent ? string.Empty : " in " + Name(program, t.Level));
            else if (arrow.Other < 0) end = "Resume";
            else
            {
                var beside = program.State(arrow.Other).Parent == program.State(arrow.Anchor).Parent;
                end = beside ? program.State(arrow.Other).Name : Name(program, arrow.Other);
                if (!incoming && program.State(arrow.Other).Kind == NpcStateKind.Exit) end = "exit " + end;
            }
            return new BrainLinkRow
            {
                Transition = arrow.Transition, Title = (incoming ? "← " : "→ ") + end, Trigger = When(info),
                Tone = why.Tone, Word = why.Tone == BrainTone.Idle ? string.Empty : why.Word,
                Detail = why.Title + "\n" + why.Detail,
                Jump = arrow.Other > 0 ? arrow.Other : -1, JumpName = arrow.Other > 0 ? Name(program, arrow.Other) : string.Empty,
            };
        }

        // ── what can happen next ──

        private const string Order = "Arrows in the order they are checked: the first ready one wins (one that waits for a state to finish: when it does).\nClick a state in the graph to ask why it is not there.";

        /// <summary>The arrows of what the NPC is in now, in the order they are checked. The heading is the group when there is only one, else empty: the picker above already says “Next”.</summary>
        public static BrainWhyReport Next(NpcSnapshot snap)
        {
            var report = new BrainWhyReport { Detail = Order };
            if (snap.Root == null)
            {
                report.Summary = "Not started: begins on its first tick";
                return report;
            }
            Add(report, snap, snap.Root);
            if (report.Rows.Count == 0)
            {
                if (snap.Leaves.All(l => l.Status == NpcFrameStatus.Waiting))
                {
                    report.Summary = "No arrows and no action: it stays here";
                    report.Detail = "No arrow leaves what it is doing, and a state with no action never finishes: it stays until a tool or a saved game moves it.";
                }
                else
                {
                    report.Summary = snap.Leaves.Count == 1 && snap.Leaves[0].Parent == snap.Root ? "No arrows: when it ends, the brain starts again" : "No arrows: when it ends, the level around ends";
                    report.Detail = "No arrow leaves what it is doing. When it finishes, what is around it ends with the same result (at the top the brain starts again).";
                }
            }
            // one group is the heading itself
            else if (report.Rows.Count(r => r.IsHeader) == 1)
            {
                report.Title = report.Rows[0].Title;
                report.Rows.RemoveAt(0);
            }
            else
            {
                foreach (var header in report.Rows.Where(r => r.IsHeader)) header.Detail = Order;
            }
            return report;
        }

        // the order of the engine: the arrows that leave a state are checked before those inside it
        private static void Add(BrainWhyReport report, NpcSnapshot snap, NpcFrameInfo frame)
        {
            if (frame.Outgoing.Count > 0)
            {
                report.Header("From " + BrainWords.Path(frame.Path));
                foreach (var t in frame.Outgoing) report.Rows.Add(Explain(snap.Program, t, frame, snap.Observed));
            }
            if (Ended(frame)) return; // nothing inside it is checked any more
            AnyTime(report, snap, frame, "Any time");
            foreach (var child in frame.Children) Add(report, snap, child);
        }

        private static void AnyTime(BrainWhyReport report, NpcSnapshot snap, NpcFrameInfo frame, string lead)
        {
            if (frame.AnyState.Count == 0) return;
            report.Header(frame.Parent == null ? lead : lead + " in " + BrainWords.Path(frame.Path));
            foreach (var t in frame.AnyState) report.Rows.Add(Explain(snap.Program, t, frame, snap.Observed));
        }

        private static bool Ended(NpcFrameInfo frame) => frame != null && frame.Parent != null && frame.Finished;

        // ── why is it not in a state ──

        private static NpcFrameInfo FrameOf(NpcSnapshot snap, int state) => state == 0 ? snap.Root : snap.FindFrame(state);

        private static bool Holds(NpcFrameInfo frame, int state) => frame != null && (frame.State == state || frame.Children.Any(c => Holds(c, state)));

        // the interrupt that has put a state aside; null for none
        private static NpcInterruptInfo PutAside(NpcSnapshot snap, int state) => snap.Interrupts.FirstOrDefault(i => Holds(i.Suspended, state));

        private static BrainWhyRow Arrow(NpcSnapshot snap, NpcTransitionInfo info)
        {
            var transition = snap.Program.Transition(info.Index);
            var global = transition.Kind == NpcTransitionKind.Global;
            var source = global ? transition.Level : transition.From;
            var owner = FrameOf(snap, source);
            var row = Explain(snap.Program, info, owner, snap.Observed);
            if (owner == null && source > 0 && PutAside(snap, source) != null)
            {
                row.Word = "Put aside";
                row.Detail = "Checked again when the NPC is back in " + Name(snap.Program, source) + ".\nArrow: " + When(info);
            }
            if (global) row.Title = "Any time" + (transition.Level == 0 ? string.Empty : " in " + Name(snap.Program, transition.Level)) + " → " + To(info);
            else row.Title = info.To < 0 ? Name(snap.Program, transition.From) + " → Resume" : Pair(snap.Program, transition.From, info.To);
            return row;
        }

        private static List<int> Into(BrainProgram program, int state)
        {
            var list = new List<int>();
            for (var i = 0; i < program.TransitionCount; i++)
                if (program.Transition(i).To == state) list.Add(i);
            return list;
        }

        /// <summary>The answer for a state the person picked.</summary>
        /// <param name="infoOf">One transition of the NPC (<see cref="NpcInspector.Transition"/>).</param>
        public static BrainWhyReport Target(NpcSnapshot snap, int state, Func<int, NpcTransitionInfo> infoOf)
        {
            var program = snap.Program;
            var name = Name(program, state);
            var report = new BrainWhyReport();
            if (state <= 0 || state >= program.StateCount) return report;

            var active = snap.FindFrame(state);
            if (active != null)
            {
                if (active.IsBranch && Ended(active))
                {
                    var parent = Name(program, program.State(state).Parent);
                    report.Title = name + " has ended";
                    report.Summary = "Runs again when " + parent + " is entered again";
                    report.Detail = "This side branch is over: it runs again when " + parent + " is entered again.";
                    return report;
                }
                report.Title = "In " + name + " now";
                report.Detail = "The ways out, in the order they are checked.";
                var path = new List<NpcFrameInfo>();
                for (var frame = active; frame != null; frame = frame.Parent) path.Add(frame);
                path.Reverse(); // the outermost is checked first
                foreach (var frame in path)
                {
                    if (frame.Outgoing.Count > 0)
                    {
                        report.Header("From " + BrainWords.Path(frame.Path));
                        foreach (var t in frame.Outgoing) report.Rows.Add(Explain(program, t, frame, snap.Observed));
                    }
                    // the “any time” arrows inside the state itself move it within; they do not take it out
                    if (frame != active) AnyTime(report, snap, frame, "Any time");
                }
                if (report.Rows.Count == 0) report.Summary = "No arrow leads out";
                else if (report.Rows.Count(r => r.IsHeader) == 1 && report.Rows[0].Title == "From " + name) report.Rows.RemoveAt(0);
                return report;
            }

            var aside = PutAside(snap, state);
            if (aside != null)
            {
                report.Title = name + " is put aside";
                report.Summary = "Returns " + OnBack(program, aside);
                report.Detail = "An interrupt put it aside. The NPC goes on from there " + WayBack(program, aside) + ".";
                return report;
            }

            report.Title = "Not in " + name;
            var chain = new List<int>();
            for (var s = state; s > 0; s = program.State(s).Parent) chain.Add(s);
            chain.Reverse();
            var k = 0;
            while (k < chain.Count - 1 && snap.FindFrame(chain[k]) != null) k++;
            var first = chain[k];
            var level = program.State(first).Parent;
            var levelState = program.State(level);
            var entry = Name(program, first);

            var around = PutAside(snap, first);
            if (around != null)
            {
                report.Summary = entry + " is put aside; returns " + OnBack(program, around);
                report.Detail = entry + " is put aside by an interrupt: the NPC goes back into it " + WayBack(program, around) + ". Then it still has to get to " + program.State(state).Name + ".";
                Deeper(report, snap, chain, k + 1, infoOf);
                return report;
            }

            var arrows = Into(program, first).Select(i => Arrow(snap, infoOf(i))).ToList();
            var here = new List<BrainWhyRow>();
            var elsewhere = new List<BrainWhyRow>();
            foreach (var row in arrows)
            {
                var t = program.Transition(row.Transition);
                var source = t.Kind == NpcTransitionKind.Global ? t.Level : t.From;
                (FrameOf(snap, source) != null ? here : elsewhere).Add(row);
            }

            void Because(string line, string detail)
            {
                report.Summary = line;
                report.Detail = ((first != state ? "First it has to enter " + entry + ". " : string.Empty) + detail).Trim();
            }

            var isStart = levelState.Kind != NpcStateKind.Parallel && levelState.StartChild == first;
            var outer = Name(program, level);
            if (levelState.Kind == NpcStateKind.Parallel)
                Because(entry + " ended; runs again when " + outer + " is re-entered", entry + " is a branch of " + outer + " that has ended: it runs again when " + outer + " is entered again.");
            else if (level > 0 && Ended(FrameOf(snap, level)))
                Because(outer + " has finished; re-enter it first", outer + " has finished: the arrows inside it are not checked until it is entered again.");
            else if (arrows.Count == 0)
            {
                if (!isStart) Because("No arrow leads to " + entry, "No arrow leads to " + entry + ". Only “Go there” or a saved game can put the NPC there.");
                else if (Resumes(levelState)) Because(outer + " remembers its step", outer + " goes on with the state it was in. It begins at " + entry + " only the first time, or after it finished.");
                else Because(entry + " is the start of " + outer, entry + " is where " + outer + " begins: the NPC is there when that is entered or starts again.");
            }
            else if (here.Count > 0)
            {
                // the rows say what stands in the way
                if (first != state) Because("Enter " + entry + " first", string.Empty);
            }
            else if (Into(program, first).Select(i => program.Transition(i)).Where(t => t.Kind != NpcTransitionKind.Global).Select(t => t.From).FirstOrDefault(s => PutAside(snap, s) != null) is int waiting && waiting > 0)
            {
                var from = Name(program, waiting);
                Because("Way in starts at " + from + ", put aside until Resume",
                    "The way there starts in " + from + ", which an interrupt has put aside: that arrow is checked again " + WayBack(program, PutAside(snap, waiting)) + ".");
            }
            else
            {
                var all = Into(program, first).Select(i => program.Transition(i)).Select(t => t.Kind == NpcTransitionKind.Global ? Name(program, t.Level) : Name(program, t.From)).Distinct().ToList();
                var sources = string.Join(" or ", all.Take(3)) + (all.Count > 3 ? " or …" : string.Empty);
                Because("Needs " + sources + " first", "No arrow leads there from where it is now: first it has to be in " + sources + ".");
            }

            report.Rows.AddRange(here);
            report.Rows.AddRange(elsewhere);
            Deeper(report, snap, chain, k + 1, infoOf);
            return report;
        }

        private static string OnBack(BrainProgram program, NpcInterruptInfo interrupt) => interrupt.Level == 0 ? "on Resume" : "on Resume in " + Name(program, interrupt.Level);

        // the handler may have moved on: what counts is an arrow to Back in the level that was interrupted
        private static string WayBack(BrainProgram program, NpcInterruptInfo interrupt) =>
            "when an arrow to Resume is taken" + (interrupt.Level == 0 ? string.Empty : " in " + Name(program, interrupt.Level))
            + " (an “Any time” arrow that is no interrupt gives the return up)";

        private static bool Resumes(BrainState state) => (state.Flags & NpcStateFlags.Resume) != 0;

        // what is still to be done once the outer state is entered
        private static void Deeper(BrainWhyReport report, NpcSnapshot snap, List<int> chain, int from, Func<int, NpcTransitionInfo> infoOf)
        {
            var program = snap.Program;
            for (var j = from; j < chain.Count; j++)
            {
                if (PutAside(snap, chain[j]) != null) continue; // it was there: it goes on there
                var parent = program.State(chain[j - 1]);
                var start = parent.StartChild == chain[j];
                var name = program.State(chain[j]).Name;
                if (parent.Kind == NpcStateKind.Parallel || (start && !Resumes(parent)))
                {
                    report.Header("Then " + name + " by itself", Name(program, chain[j]) + " is entered right away: it is where " + parent.Name + " begins.");
                    continue;
                }
                var into = Into(program, chain[j]);
                if (start) report.Header("Then " + parent.Name + " remembers its step", parent.Name + " goes on with the state it was in (at " + name + " the first time, or after it finished); otherwise it has to get there.");
                else report.Header("Then in " + Name(program, chain[j - 1]) + (into.Count == 0 ? ": no arrow to " + name : string.Empty), "Once inside " + Name(program, chain[j - 1]) + " it still has to reach " + name + ".");
                foreach (var i in into) report.Rows.Add(Arrow(snap, infoOf(i)));
            }
        }

        /// <summary>What a picked state is and whether the NPC is there; when it is not, the main reason in one line (the rest in its tooltip). Nothing about other states.</summary>
        public static BrainStateHead Head(NpcSnapshot snap, int state, Func<int, NpcTransitionInfo> infoOf, NpcNameResolver names = null)
        {
            var program = snap.Program;
            var head = new BrainStateHead();
            if (state <= 0 || state >= program.StateCount) return head;
            var s = program.State(state);
            head.Title = Name(program, state);
            head.Kind = KindOf(program, state, names);
            head.KindDetail = s.Action != null ? BrainWords.Arguments(program, state, names) : string.Empty;

            var report = Target(snap, state, infoOf);
            var frame = snap.FindFrame(state);
            if (frame != null && !(frame.IsBranch && Ended(frame)))
            {
                head.Status = "Now · " + BrainMonitorLook.Seconds(frame.TimeInState);
                head.Tone = BrainTone.Ready;
                return head;
            }
            if (frame != null)
            {
                head.Status = "Ended";
                head.Reason = report.Summary;
                head.ReasonDetail = report.Detail;
                return head;
            }
            if (PutAside(snap, state) != null)
            {
                head.Status = "Put aside";
                head.Tone = BrainTone.Waiting;
                head.Reason = report.Summary;
                head.ReasonDetail = report.Detail;
                return head;
            }
            var first = report.Rows.FirstOrDefault(r => !r.IsHeader);
            head.Reason = report.Summary.Length > 0 ? report.Summary : first != null ? first.Title + ": " + Phrase(first) : "No way there from where it is";
            var lines = new List<string>();
            if (report.Detail.Length > 0) lines.Add(report.Detail);
            foreach (var row in report.Rows) lines.Add(row.IsHeader ? row.Title : "• " + row.Title + ": " + Phrase(row));
            if (first != null && report.Summary.Length == 0 && first.Detail.Length > 0) lines.Add("\n" + first.Detail);
            head.ReasonDetail = string.Join("\n", lines);
            return head;
        }

        // what an answer says, in a few words after the arrow
        private static string Phrase(BrainWhyRow row)
        {
            switch (row.Tone)
            {
                case BrainTone.False: return row.Fact.Length > 0 ? row.Fact : "condition false";
                case BrainTone.Waiting: return row.Fact.StartsWith("waits", StringComparison.Ordinal) || row.Fact.Contains("never ends") ? row.Fact : row.Fact.Length > 0 ? "waits for " + row.Fact : "waiting";
                default: return row.Word.ToLowerInvariant() + (row.Fact.Length > 0 ? ", " + row.Fact : string.Empty);
            }
        }

        /// <summary>“Action · Probe “The lost ring””, “Group”, “Waits (no action)”, “Exit · failure”; “ · uninterruptible” after it when it is.</summary>
        public static string KindOf(BrainProgram program, int state, NpcNameResolver names = null)
        {
            var s = program.State(state);
            string kind;
            switch (s.Kind)
            {
                case NpcStateKind.Composite: kind = "Group"; break;
                case NpcStateKind.Parallel: kind = "Parallel"; break;
                case NpcStateKind.SubBrain: kind = "Sub-brain"; break;
                case NpcStateKind.Exit: kind = "Exit · " + (s.ExitIndex >= 0 ? "named" : s.ExitStatus == NpcStatus.Failure ? "failure" : "success"); break;
                default: kind = s.Action != null ? "Action · " + BrainWords.Action(program, state, names) : "Waits (no action)"; break;
            }
            if ((s.Flags & NpcStateFlags.Uninterruptible) != 0) kind += " · uninterruptible";
            return kind;
        }

        /// <summary>The answer for an arrow the person picked (in the graph, in a list or in the history).</summary>
        public static BrainWhyReport ForArrow(NpcSnapshot snap, int transition, Func<int, NpcTransitionInfo> infoOf)
        {
            var report = new BrainWhyReport();
            if (transition < 0 || transition >= snap.Program.TransitionCount) return report;
            report.Title = "Picked arrow";
            report.Rows.Add(Arrow(snap, infoOf(transition)));
            return report;
        }
    }
}
