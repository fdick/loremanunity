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

    /// <summary>A line of the “why” panel: a header, a note, or one arrow with what stops it.</summary>
    internal sealed class BrainWhyRow
    {
        public bool IsHeader;

        /// <summary>The words of a header, or of the arrow (“→ Rest”).</summary>
        public string Title = string.Empty;

        /// <summary>What the arrow waits for, as it is drawn: “on Alarm”, “if hour >= 22”.</summary>
        public string When = string.Empty;

        public BrainTone Tone = BrainTone.Idle;

        /// <summary>The word of the badge.</summary>
        public string Word = string.Empty;

        /// <summary>Why it has not (or has) fired, as a sentence.</summary>
        public string Sentence = string.Empty;

        /// <summary>The parts of the condition and the flags of the arrow; may be empty.</summary>
        public string Detail = string.Empty;

        public int Transition = -1;

        public override string ToString() => IsHeader ? Title : "[" + Word + "] " + Title + " " + When + ": " + Sentence;
    }

    /// <summary>An answer of the panel: the question, the answer in a sentence or two, and the arrows behind it.</summary>
    internal sealed class BrainWhyReport
    {
        public string Title = string.Empty;
        public string Summary = string.Empty;
        public readonly List<BrainWhyRow> Rows = new List<BrainWhyRow>();

        public void Header(string text) => Rows.Add(new BrainWhyRow { IsHeader = true, Title = text });
    }

    /// <summary>A row of the list of connections: one transition in words.</summary>
    internal sealed class BrainConnectionRow
    {
        public int Transition;

        /// <summary>What marks it on the graph where its words are not: the letter of its badge, or the “×3” of a line it shares; empty else.</summary>
        public string Badge = string.Empty;

        /// <summary>“From → To · when …”.</summary>
        public string Text = string.Empty;

        public override string ToString() => (Badge.Length > 0 ? "[" + Badge + "] " : string.Empty) + Text;
    }

    /// <summary>
    /// “Why does it not go there?” in sentences, from what the NPC recorded (<see cref="NpcInspector"/>): nothing is worked out again. For the states the NPC is in: what can happen next, in the
    /// order it is checked. For any other state: the arrows that lead to it and what each of them waits for.
    /// </summary>
    internal static class BrainWhy
    {
        // ── one arrow ──

        /// <summary>An arrow of the graph in words, with the whole of what it waits for.</summary>
        public static BrainConnectionRow Connection(BrainProgram program, BrainGraphEdge edge, NpcTransitionInfo info)
        {
            var from = edge.From.Kind == BrainGraphNodeKind.AnyState ? "At any time" + (edge.From.State == 0 ? string.Empty : " in " + Name(program, edge.From.State)) : Name(program, edge.From.State);
            var to = edge.To.Kind == BrainGraphNodeKind.Back ? "Back" : Name(program, edge.To.State);
            return new BrainConnectionRow
            {
                Transition = edge.Transition, Badge = edge.Link.Badge ? edge.Link.Letter : edge.Link.Edges.Count > 1 ? "×" + edge.Link.Edges.Count : string.Empty,
                Text = from + " → " + to + (info == null ? string.Empty : " · " + When(info)),
            };
        }

        /// <summary>What the arrow waits for, as the designer drew it.</summary>
        public static string When(NpcTransitionInfo t)
        {
            var parts = new List<string>(2);
            if (t.EventName.Length > 0) parts.Add("on " + t.EventName);
            else if (t.FinishOn.Length > 0)
            {
                switch (t.FinishOn)
                {
                    case "Success": parts.Add("when it succeeds"); break;
                    case "Failure": parts.Add("when it fails"); break;
                    case "any result": parts.Add("when it finishes"); break;
                    default: parts.Add("when it ends with " + t.FinishOn); break;
                }
            }
            if (t.Condition.Length > 0) parts.Add("if " + Bare(t.Condition));
            return parts.Count == 0 ? "right away" : string.Join(", ", parts);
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

        private static string To(NpcTransitionInfo t) => t.To < 0 ? "Back" : BrainWords.Path(t.ToName);

        /// <summary>What an arrow answers now, in a sentence.</summary>
        /// <param name="owner">The frame the arrow is checked in (the state it leaves, or the level of an “any time” arrow); null when the NPC is not in it.</param>
        /// <param name="observed">The NPC records its answers.</param>
        public static BrainWhyRow Explain(BrainProgram program, NpcTransitionInfo t, NpcFrameInfo owner, bool observed)
        {
            var row = new BrainWhyRow { Transition = t.Index, Title = "→ " + To(t), When = When(t) };
            var from = Name(program, t.From >= 0 ? t.From : program.Transition(t.Index).Level);

            if (t.Verdict == NpcTransitionVerdict.Suspended) Say(row, BrainTone.Idle, "Put aside", "Not checked while " + from + " is put aside by an interrupt.");
            else if (owner == null) Say(row, BrainTone.Idle, "Not now", "Checked only while the NPC is in " + from + ".");
            else if (!observed) Say(row, BrainTone.Idle, "No data", "The answers are recorded from now on: they appear after the next tick.");
            else Judged(program, t, owner, from, row);

            var detail = new List<string>();
            if (owner != null && t.Verdict != NpcTransitionVerdict.Suspended)
            {
                if (t.ConditionParts.Count > 1)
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
            if (t.IsInterrupt) flags.Add("interrupt: can come Back");
            if (t.IsForced) flags.Add("forced");
            if (t.Reenters) flags.Add("may re-enter");
            if (t.Priority != 0) flags.Add("priority " + t.Priority);
            if (t.Cooldown > 0) flags.Add("cooldown " + BrainMonitorLook.Seconds(t.Cooldown));
            if (t.MaxFires > 0) flags.Add("fired " + t.Fires + " of " + t.MaxFires);
            return string.Join(" · ", flags);
        }

        private static void Say(BrainWhyRow row, BrainTone tone, string word, string sentence)
        {
            row.Tone = tone;
            row.Word = word;
            row.Sentence = sentence;
        }

        private static void Judged(BrainProgram program, NpcTransitionInfo t, NpcFrameInfo owner, string from, BrainWhyRow row)
        {
            var target = To(t);
            switch (t.Verdict)
            {
                case NpcTransitionVerdict.NotJudged:
                    if (t.FinishOn.Length > 0 && !owner.Finished)
                        Say(row, BrainTone.Waiting, "Waiting", owner.Status == NpcFrameStatus.Waiting
                            ? from + " has no action, so it never finishes by itself."
                            : "Waits for " + from + " to finish; it is still running.");
                    else Say(row, BrainTone.Idle, "Not checked", "Not checked yet: an arrow above it came first, or the next tick has not happened.");
                    break;
                case NpcTransitionVerdict.Fired:
                    Say(row, BrainTone.Taken, "Taken", t.HeardEvent.Length > 0 ? "Taken on the event " + t.HeardEvent + "." : "It was taken.");
                    break;
                case NpcTransitionVerdict.ConditionFalse:
                    var one = t.ConditionParts.Count == 1 ? t.ConditionParts[0] : null;
                    var lead = t.EventName.Length > 0 ? "The event " + t.EventName + " came, but the condition is false" : "Condition is false";
                    // the whole condition, not its only part: a NOT around it would be lost
                    Say(row, BrainTone.False, "False", one != null ? lead + ": " + Bare(t.Condition) + (one.Values.Length > 0 ? " (" + one.Values + ")" : string.Empty) + "." : lead + ".");
                    break;
                case NpcTransitionVerdict.ConditionUnavailable:
                    Say(row, BrainTone.Blocked, "No answer", "The condition cannot be answered: a quest that is gone, or nobody answers the query.");
                    break;
                case NpcTransitionVerdict.NoEvent:
                    Say(row, BrainTone.Waiting, "Waiting", "Waiting for the event " + t.EventName + ".");
                    break;
                case NpcTransitionVerdict.EventNotMatched:
                    Say(row, BrainTone.Waiting, "Waiting", "Waiting for the event " + t.EventName + (t.HeardEvent.Length > 0 ? " (the last one was " + t.HeardEvent + ")." : "."));
                    break;
                case NpcTransitionVerdict.BlockedByCooldown:
                    if (double.IsPositiveInfinity(t.CooldownLeft)) Say(row, BrainTone.Blocked, "Cooldown", "Cooling down: the time starts when the NPC leaves " + target + ".");
                    else if (t.CooldownLeft > 0) Say(row, BrainTone.Blocked, "Cooldown", "Cooldown: " + BrainMonitorLook.Seconds(t.CooldownLeft) + " left.");
                    else Say(row, BrainTone.Ready, "Ready", "It was cooling down at the last check; the cooldown is over now.");
                    break;
                case NpcTransitionVerdict.BlockedByMaxFires:
                    var transition = program.Transition(t.Index);
                    var until = transition.FiresScope != NpcFiresScope.Level ? "it will not fire again for this NPC"
                        : "it can fire again after " + (transition.Level == 0 ? "the brain starts again" : Name(program, transition.Level) + " is entered again");
                    Say(row, BrainTone.Blocked, "Used up", "It has fired " + t.Fires + " of " + t.MaxFires + " times: " + until + ".");
                    break;
                case NpcTransitionVerdict.BlockedByUninterruptible:
                case NpcTransitionVerdict.InterruptBlocked:
                case NpcTransitionVerdict.StackFull:
                    Say(row, BrainTone.Blocked, "Blocked", Sentence(t.Reason));
                    break;
                case NpcTransitionVerdict.OverBudget:
                    Say(row, BrainTone.Ready, "Next tick", "Ready, but this tick already made " + NpcLimits.TransitionsPerTick + " transitions: it goes on in the next one.");
                    break;
                case NpcTransitionVerdict.AlreadyThere:
                    Say(row, BrainTone.Idle, "Already there", "The NPC is already in " + target + " (only a re-entering arrow enters it again).");
                    break;
                case NpcTransitionVerdict.KeepsState:
                    Say(row, BrainTone.Ready, "Holding", "Its condition is true and the NPC is in " + target + " already: it keeps the arrows below from moving it.");
                    break;
                case NpcTransitionVerdict.Outranked:
                    Say(row, BrainTone.Idle, "Outranked", "Not looked at: an arrow above it holds the NPC.");
                    break;
                case NpcTransitionVerdict.FinishNotMatched:
                    Say(row, BrainTone.False, "Other result", from + " ended with another result than this arrow waits for.");
                    break;
                default:
                    Say(row, BrainTone.Idle, "Not now", Sentence(t.Reason));
                    break;
            }
        }

        private static string Sentence(string reason)
        {
            if (string.IsNullOrEmpty(reason)) return string.Empty;
            var text = char.ToUpperInvariant(reason[0]) + reason.Substring(1);
            return text.EndsWith(".") ? text : text + ".";
        }

        // ── what can happen next ──

        /// <summary>The arrows of what the NPC is in now, in the order they are checked.</summary>
        public static BrainWhyReport Next(NpcSnapshot snap)
        {
            var report = new BrainWhyReport { Title = "What can happen next" };
            if (snap.Root == null)
            {
                report.Summary = "The brain has not started: it enters its first state on its first tick.";
                return report;
            }
            Add(report, snap, snap.Root);
            report.Summary = report.Rows.Count > 0
                ? "Checked from top to bottom, the first arrow that is ready wins (one that waits for a state to finish: when it does). Click a state in the graph to ask why it is not there."
                : snap.Leaves.All(l => l.Status == NpcFrameStatus.Waiting)
                    ? "No arrow leaves what it is doing, and a state with no action never finishes: it stays until a tool or a saved game moves it."
                    : "No arrow leaves what it is doing. When it finishes, what is around it ends with the same result (at the top the brain starts again).";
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
            AnyTime(report, snap, frame, "At any time");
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
                Say(row, BrainTone.Idle, "Put aside", "Checked again when the NPC is back in " + Name(snap.Program, source) + ".");
            var from = global ? "Any time" + (transition.Level == 0 ? string.Empty : " in " + Name(snap.Program, transition.Level)) : Name(snap.Program, transition.From);
            row.Title = from + " → " + To(info);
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
                    report.Title = name + " has ended";
                    report.Summary = "This side branch is over: it runs again when " + Name(program, program.State(state).Parent) + " is entered again.";
                    return report;
                }
                report.Title = "It is in " + name + " now";
                var path = new List<NpcFrameInfo>();
                for (var frame = active; frame != null; frame = frame.Parent) path.Add(frame);
                path.Reverse(); // the outermost is checked first
                foreach (var frame in path)
                {
                    if (frame.Outgoing.Count > 0)
                    {
                        report.Header("Ways out of " + BrainWords.Path(frame.Path));
                        foreach (var t in frame.Outgoing) report.Rows.Add(Explain(program, t, frame, snap.Observed));
                    }
                    // the “any time” arrows inside the state itself move it within; they do not take it out
                    if (frame != active) AnyTime(report, snap, frame, "Ways out: at any time");
                }
                report.Summary = report.Rows.Count == 0 ? "No arrow leads out of it." : "What would take it elsewhere, and what each of these waits for:";
                return report;
            }

            var aside = PutAside(snap, state);
            if (aside != null)
            {
                report.Title = name + " is put aside";
                report.Summary = "An interrupt put it aside. The NPC goes on from there " + WayBack(program, aside) + ".";
                return report;
            }

            report.Title = "Why is it not in " + name + "?";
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
                report.Summary = entry + " is put aside by an interrupt: the NPC goes back into it " + WayBack(program, around) + ". Then it still has to get to " + program.State(state).Name + ".";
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

            var summary = new List<string>();
            if (first != state) summary.Add("First it has to enter " + entry + ".");
            var isStart = levelState.Kind != NpcStateKind.Parallel && levelState.StartChild == first;
            if (levelState.Kind == NpcStateKind.Parallel) summary.Add(entry + " is a branch of " + Name(program, level) + " that has ended: it runs again when " + Name(program, level) + " is entered again.");
            else if (level > 0 && Ended(FrameOf(snap, level))) summary.Add(Name(program, level) + " has finished: the arrows inside it are not checked until it is entered again.");
            else if (arrows.Count == 0)
                summary.Add(!isStart ? "No arrow leads to " + entry + ". Only “Go to state” or a saved game can put the NPC there."
                    : Resumes(levelState) ? Name(program, level) + " goes on where it was left. It begins at " + entry + " only the first time, or after it finished."
                    : entry + " is where " + Name(program, level) + " begins: the NPC is there when that is entered or starts again.");
            else if (here.Count > 0)
            {
                summary.Add(here.Count == 1 ? here[0].Sentence : here.Count + " arrows lead there from where it is. See below what each waits for.");
            }
            else if (Into(program, first).Select(i => program.Transition(i)).Where(t => t.Kind != NpcTransitionKind.Global).Select(t => t.From).FirstOrDefault(s => PutAside(snap, s) != null) is int waiting && waiting > 0)
                summary.Add("The way there starts in " + Name(program, waiting) + ", which an interrupt has put aside: that arrow is checked again " + WayBack(program, PutAside(snap, waiting)) + ".");
            else
            {
                var sources = Into(program, first).Select(i => program.Transition(i)).Select(t => t.Kind == NpcTransitionKind.Global ? Name(program, t.Level) : Name(program, t.From)).Distinct().Take(3).ToList();
                summary.Add("No arrow leads there from where it is now: first it has to be in " + string.Join(" or ", sources) + ".");
            }
            report.Summary = string.Join(" ", summary);

            if (here.Count > 0)
            {
                report.Header("From where it is now");
                report.Rows.AddRange(here);
            }
            if (elsewhere.Count > 0)
            {
                report.Header("From other states");
                report.Rows.AddRange(elsewhere);
            }
            Deeper(report, snap, chain, k + 1, infoOf);
            return report;
        }

        // the handler may have moved on: what counts is an arrow to Back in the level that was interrupted
        private static string WayBack(BrainProgram program, NpcInterruptInfo interrupt) =>
            "when an arrow to Back is taken" + (interrupt.Level == 0 ? string.Empty : " in " + Name(program, interrupt.Level))
            + " (an “at any time” arrow that is no interrupt gives the return up)";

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
                if (parent.Kind == NpcStateKind.Parallel || (start && !Resumes(parent)))
                {
                    report.Header("Then " + Name(program, chain[j]) + " is entered right away (it is where " + parent.Name + " begins)");
                    continue;
                }
                report.Header(start
                    ? "Then " + parent.Name + " goes on where it was left (at " + program.State(chain[j]).Name + " the first time, or after it finished); otherwise it has to get there"
                    : "Then, inside " + Name(program, chain[j - 1]) + ", it has to reach " + program.State(chain[j]).Name);
                foreach (var i in Into(program, chain[j])) report.Rows.Add(Arrow(snap, infoOf(i)));
            }
        }

        /// <summary>The answer for an arrow the person picked (in the graph, in a list or in the history).</summary>
        public static BrainWhyReport ForArrow(NpcSnapshot snap, int transition, Func<int, NpcTransitionInfo> infoOf)
        {
            var report = new BrainWhyReport();
            if (transition < 0 || transition >= snap.Program.TransitionCount) return report;
            var row = Arrow(snap, infoOf(transition));
            report.Title = row.Title;
            report.Summary = "The arrow you picked:";
            report.Rows.Add(row);
            return report;
        }
    }
}
