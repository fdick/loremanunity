using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Loreman.Quests;

namespace Loreman.Npc
{
    // Looking at an instance from outside (docs/NPC.ru.md §6.6, the NPC Monitor). While an instance is observed it writes down what its transitions answered, what its conditions were made of, which
    // transitions it made and what became of its events: into arrays made when the observing begins, so a tick of an observed instance allocates nothing either. While it is not observed every
    // hook is one test of a null field. Nothing is ever asked of the game for a tool: a condition is not worked out again (that would roll a chance twice, or ask a query that is not free), what was
    // answered in the tick is what is shown.
    public sealed partial class NpcInstance
    {
        private bool _observe;
        private Recorder _rec;

        // given by a tool for the time it looks (Inspect, InspectOne)
        private NpcNameResolver _names;

        /// <summary>
        /// Records what the transitions answered, the history and the events (<see cref="NpcInspector"/> shows it). Off by default; costs nothing while off. <see cref="NpcWorld.Debug"/> turns it on for every instance.
        /// What happened before it was turned on is not known: the verdicts are filled in by the next ticks.
        /// </summary>
        public bool Observe
        {
            get => _observe;
            set
            {
                _observe = value;
                RefreshObservation();
            }
        }

        /// <summary>The instance records now: <see cref="Observe"/> or <see cref="NpcWorld.Debug"/>.</summary>
        public bool IsObserved => _rec != null;

        /// <summary>
        /// A tool holds this instance: it is not ticked, neither by <see cref="NpcWorld.Update"/> nor by <see cref="NpcWorld.Tick(NpcInstance, double)"/> (its events still queue). The time of the world goes on for it, so what it does next sees all the time that passed in one longer tick;
        /// to stop all of them without that, use <see cref="NpcWorld.Paused"/>.
        /// </summary>
        public bool Paused { get; set; }

        internal void RefreshObservation()
        {
            var on = _observe || World.Debug;
            if (on && _rec == null) _rec = new Recorder(Program);
            else if (!on) _rec = null;
        }

        // ── what is written down ──

        private struct TransitionRecord
        {
            public long Tick;
            public double At;
            public NpcTransitionVerdict Verdict;
            public double Detail;
            public int Heard;
            public long ConditionTick;

            /// <summary>-1 not worked out, 0 false, 1 true, 2 could not be worked out.</summary>
            public sbyte Condition;
        }

        private struct LeafRecord
        {
            public bool Known;
            public bool Result;
            public bool HasValues;
            public NpcValue A;
            public NpcValue B;
        }

        private struct HistoryRecord
        {
            public double At;
            public long Tick;
            public NpcHistoryKind Kind;
            public int From;
            public int To;
            public int Transition;
            public int Event;
        }

        private struct EventRecord
        {
            public double At;
            public NpcEventFate Fate;
            public int Event;
            public int Transition;
        }

        private sealed class Recorder
        {
            public readonly TransitionRecord[] Transitions;
            public readonly LeafRecord[] Leaves;
            public readonly HistoryRecord[] History = new HistoryRecord[NpcInspector.HistoryCapacity];
            public int HistoryCount;
            public int HistoryNext;
            public long HistoryAdded;
            public readonly EventRecord[] Events = new EventRecord[NpcInspector.EventLogCapacity];
            public int EventsCount;
            public int EventsNext;

            public Recorder(BrainProgram program)
            {
                Transitions = new TransitionRecord[program.Transitions.Length];
                for (var i = 0; i < Transitions.Length; i++) Transitions[i].Condition = -1;
                Leaves = new LeafRecord[program.Conditions.Length];
            }

            public void Add(in HistoryRecord record)
            {
                History[HistoryNext] = record;
                HistoryAdded++;
                HistoryNext = (HistoryNext + 1) % History.Length;
                if (HistoryCount < History.Length) HistoryCount++;
            }

            public void AmendLastTo(int state)
            {
                if (HistoryCount > 0) History[(HistoryNext + History.Length - 1) % History.Length].To = state;
            }

            public void Add(in EventRecord record)
            {
                Events[EventsNext] = record;
                EventsNext = (EventsNext + 1) % Events.Length;
                if (EventsCount < Events.Length) EventsCount++;
            }

            /// <summary>What was judged before is not what was judged in the last tick (after a restore the counters of ticks start again).</summary>
            public void ForgetJudgements()
            {
                for (var i = 0; i < Transitions.Length; i++) Transitions[i] = new TransitionRecord { Condition = -1 };
                Array.Clear(Leaves, 0, Leaves.Length);
            }

            public void BeginCondition(BrainTransition t)
            {
                for (var i = t.Condition.Start; i < t.Condition.End; i++) Leaves[i] = default;
            }
        }

        // The last answer of a tick is the one that counts, except that a transition which waits for an event and was judged for it (its condition said no, it was blocked) keeps that answer when a walk
        // for another event, or for none, comes after it in the same tick: “no event” would hide why it did not fire.
        private static bool Trivial(NpcTransitionVerdict verdict) =>
            verdict == NpcTransitionVerdict.NotJudged || verdict == NpcTransitionVerdict.NoEvent || verdict == NpcTransitionVerdict.EventNotMatched;

        private void Note(BrainTransition t, NpcTransitionVerdict verdict, in Heard heard, double detail = 0)
        {
            var rec = _rec;
            if (rec == null) return;
            ref var r = ref rec.Transitions[t.Index];
            if (r.Tick == _tick && Trivial(verdict) && !Trivial(r.Verdict)) return;
            r.Tick = _tick;
            r.At = World.Now;
            r.Verdict = verdict;
            r.Detail = detail;
            r.Heard = heard.Serial != 0 && (t.EventIndex >= 0 || verdict == NpcTransitionVerdict.EventNotMatched) ? heard.Event : -1;
        }

        /// <summary>Answers “no” for a transition, and writes down why.</summary>
        private Verdict Skip(BrainTransition t, in Heard heard, NpcTransitionVerdict why, double detail = 0)
        {
            if (_rec != null) Note(t, why, heard, detail);
            return Verdict.No;
        }

        private NpcTransitionVerdict ConditionVerdict(BrainTransition t)
        {
            var rec = _rec;
            return rec != null && rec.Transitions[t.Index].ConditionTick == _tick && rec.Transitions[t.Index].Condition == 2 ? NpcTransitionVerdict.ConditionUnavailable : NpcTransitionVerdict.ConditionFalse;
        }

        private void NoteNotReady(BrainTransition t, in Heard heard)
        {
            if (t.CooldownSlot >= 0 && World.Now < _cooldownReady[t.CooldownSlot])
                Note(t, NpcTransitionVerdict.BlockedByCooldown, heard, _cooldownReady[t.CooldownSlot] - World.Now);
            else Note(t, NpcTransitionVerdict.BlockedByMaxFires, heard, t.CounterSlot >= 0 ? _fires[t.CounterSlot] : 0);
        }

        private void NoteInterruptBlocked(BrainTransition t, int level, int child, in Heard heard)
        {
            var why = t.To == _frames[child].State ? 0 : SuspendedAt(level, t.To) ? 1 : 2;
            Note(t, NpcTransitionVerdict.InterruptBlocked, heard, why);
        }

        private void RecordHistory(NpcHistoryKind kind, int from, int to, int transition = -1, int eventIndex = -1)
        {
            var rec = _rec;
            if (rec == null) return;
            rec.Add(new HistoryRecord { At = World.Now, Tick = _tick, Kind = kind, From = from, To = to, Transition = transition, Event = eventIndex });
        }

        private void RecordEvent(NpcEventFate fate, int eventIndex, int transition = -1)
        {
            var rec = _rec;
            if (rec == null) return;
            rec.Add(new EventRecord { At = World.Now, Fate = fate, Event = eventIndex, Transition = transition });
        }

        private void RecordFire(BrainTransition t, int target, in Heard heard)
        {
            var old = _frames[target].Child;
            var from = old >= 0 ? _frames[old].State : -1;
            var kind = t.To < 0 ? NpcHistoryKind.Back : t.Has(NpcTransitionFlags.Interrupt) ? NpcHistoryKind.Interrupt : NpcHistoryKind.Transition;
            var eventIndex = heard.Serial != 0 ? heard.Event : -1;
            RecordHistory(kind, from, t.To, t.Index, eventIndex);
            if (eventIndex >= 0) RecordEvent(NpcEventFate.Taken, eventIndex, t.Index);
        }

        /// <summary>A leaf of a condition has been worked out: what it compared, and what it came to.</summary>
        private void Seen(int at, in NpcValue a, in NpcValue b)
        {
            var rec = _rec;
            if (rec == null) return;
            rec.Leaves[at].HasValues = true;
            rec.Leaves[at].A = a;
            rec.Leaves[at].B = b;
        }

        internal void NoteBreakpoint(int state) => RecordHistory(NpcHistoryKind.Breakpoint, -1, state);

        // ── how it is, at a glance (for the list of a tool; allocates nothing) ──

        /// <summary>A transition of the last tick would have fired but the budget of transitions was spent.</summary>
        internal bool SpentTransitionBudget => _overBudget;

        /// <summary>An active state has finished with a failure and nothing has taken the NPC out of it.</summary>
        internal bool HasFailedState() => !IsRemoved && _started && FailedBelow(0);

        private bool FailedBelow(int frame)
        {
            var parallel = Program.States[_frames[frame].State].Kind == NpcStateKind.Parallel;
            for (var c = _frames[frame].Child; c >= 0; c = parallel ? _frames[c].Next : -1)
                if ((_frames[c].Finished && _frames[c].Status == NpcStatus.Failure) || FailedBelow(c)) return true;
            return false;
        }

        // ── acting from outside ──

        internal NpcSetResult SetFromOutside(int index, NpcValue value)
        {
            if (index < 0 || index >= Program.Variables.Length) return NpcSetResult.NoSuchVariable;
            if (IsRemoved || _busy || World.IsTicking) return NpcSetResult.Busy;
            var v = Program.Variables[index];
            if (v.Scope == NpcScope.Param || v.Type == NpcValueType.Entity || v.Type == NpcValueType.None) return NpcSetResult.ReadOnly;
            if (value.IsNone || !NpcValueTypes.Fits(v.Type, value.Type)) return NpcSetResult.WrongType;
            Write(index, value);
            return NpcSetResult.Ok;
        }

        private int ChildFrame(int level, int state)
        {
            var parallel = Program.States[_frames[level].State].Kind == NpcStateKind.Parallel;
            for (var c = _frames[level].Child; c >= 0; c = parallel ? _frames[c].Next : -1)
                if (_frames[c].State == state) return c;
            return -1;
        }

        internal bool ForceEnter(int state, out string error)
        {
            error = null;
            if (IsRemoved)
            {
                error = "The NPC is gone.";
                return false;
            }
            if (state <= 0 || state >= Program.States.Length)
            {
                error = "The brain has no such state.";
                return false;
            }
            if (_busy || World.IsTicking)
            {
                error = "The world is being ticked: do it from outside a tick.";
                return false;
            }
            if (!_started || _restartPending || _frames[0].Finished)
            {
                error = "The brain has not started (or starts again): wait for its next tick.";
                return false;
            }

            // the states from the first level down to the target; the part that is active already is walked, the rest is entered on the way
            var chain = new List<int>();
            for (var s = state; s > 0; s = Program.States[s].Parent) chain.Add(s);
            chain.Reverse();
            var along = chain.ToArray();
            var level = 0;
            var k = 0;
            var missing = false;
            for (; k < along.Length; k++)
            {
                var next = ChildFrame(level, along[k]);
                if (next < 0 || k == along.Length - 1)
                {
                    missing = next < 0;
                    break;
                }
                level = next;
            }
            if (missing && Program.States[_frames[level].State].Kind == NpcStateKind.Parallel)
            {
                // a parallel whose branches are gone has ended (its main branch finished): it is entered again as a whole
                level = _frames[level].Parent;
                k--;
            }
            else if (Program.States[_frames[level].State].Kind == NpcStateKind.Parallel)
            {
                error = "That state is a branch of a parallel that is running: enter the parallel itself, or a state inside a branch.";
                return false;
            }

            var from = -1;
            _busy = true;
            try
            {
                var old = _frames[level].Child;
                if (old >= 0) from = _frames[old].State;
                _frames[level].Child = -1;
                if (old >= 0) ExitSubtree(old);
                AbortInterrupts(level); // the person who forces a state has left whatever waited for its “Back”
                // the levels on the way were walked, not entered: one that had finished (a side branch that ended, a composite that waits for the transition after it) is running again
                for (var f = level; f >= 0; f = _frames[f].Parent)
                {
                    _frames[f].Finished = false;
                    _frames[f].Status = NpcStatus.Running;
                    _frames[f].Outcome = -1;
                    _frames[f].Exit = -1;
                }
                var child = NewFrame(along[k], level);
                _frames[level].Child = child;
                RecordHistory(NpcHistoryKind.Forced, from, state);
                Enter(child, along, k);
                SettleSubtree(child);
            }
            finally
            {
                _busy = false;
            }
            Deferred();
            World.Wake(this);
            return true;
        }

        // ── one transition, active or not ──

        internal NpcTransitionVerdict LastVerdictOf(int transition)
        {
            var rec = _rec;
            return rec == null || transition < 0 || transition >= rec.Transitions.Length ? NpcTransitionVerdict.NotJudged : rec.Transitions[transition].Verdict;
        }

        internal NpcTransitionInfo InspectOne(int transition, NpcNameResolver names)
        {
            if (transition < 0 || transition >= Program.Transitions.Length) return null;
            var t = Program.Transitions[transition];
            // the state it leaves (its level, for “any state”) as it is while active; one that is not has not finished
            var state = t.From >= 0 ? t.From : t.Level;
            var frame = _started && !IsRemoved ? FindActive(0, state) : -1;
            _names = names;
            try
            {
                return InspectTransition(t, false, frame >= 0 ? _frames[frame] : new Frame { State = state });
            }
            finally
            {
                _names = null;
            }
        }

        // ── the snapshot ──

        private sealed class InspectLists
        {
            public readonly List<NpcFrameInfo> Frames = new List<NpcFrameInfo>();
            public readonly List<NpcFrameInfo> Leaves = new List<NpcFrameInfo>();
            public readonly List<NpcTransitionInfo> Transitions = new List<NpcTransitionInfo>();
            public readonly NpcFrameInfo[] ByFrame;

            public InspectLists(int frames) { ByFrame = new NpcFrameInfo[frames]; }
        }

        internal NpcSnapshot Inspect(NpcNameResolver names)
        {
            _names = names;
            try
            {
                return Inspect();
            }
            finally
            {
                _names = null;
            }
        }

        private NpcSnapshot Inspect()
        {
            var now = World.Now;
            var snap = new NpcSnapshot
            {
                InstanceId = Id,
                NpcId = NpcId,
                Program = Program,
                ProgramName = Program.Name,
                WorldTime = now,
                Observed = _rec != null,
                WorldPaused = World.Paused,
                InstancePaused = Paused,
                IsRemoved = IsRemoved,
                Started = _started,
                Restarting = _restartPending,
                TickClass = _tickClass,
                TickCount = _tick,
                LastDelta = DeltaTime,
                OverBudget = _overBudget,
                LastRestore = LastRestore,
                RestoreSummary = LastRestore == null ? string.Empty : LastRestore.Summary(),
                Scheduled = HeapIndex >= 0,
                NextTickAt = HeapIndex >= 0 ? NextTick : double.PositiveInfinity,
            };
            if (_tick > 0) snap.LastTickAt = _lastTick;

            var variables = new List<NpcVariableInfo>(Program.Variables.Length);
            foreach (var v in Program.Variables)
            {
                var value = Read(v.Index);
                variables.Add(new NpcVariableInfo
                {
                    Index = v.Index, Key = v.Key, Name = v.Name, Path = v.Path, Scope = v.Scope, Type = v.Type, Value = value, Default = v.Default,
                    Text = NpcInspector.Format(value), Display = NpcInspector.Describe(value, _names), Editable = v.Scope != NpcScope.Param && v.Type != NpcValueType.Entity && v.Type != NpcValueType.None,
                });
            }
            snap.Variables = variables;

            var events = new List<NpcEventInfo>(_eventCount);
            for (var i = 0; i < _eventCount; i++)
            {
                var slot = _events[i];
                var type = Program.Events[slot.Event];
                var fields = new List<KeyValuePair<string, NpcValue>>(type.Fields.Count);
                for (var f = 0; f < type.Fields.Count; f++) fields.Add(new KeyValuePair<string, NpcValue>(type.Fields[f].Name, slot.Fields != null ? slot.Fields[f] : default));
                events.Add(new NpcEventInfo
                {
                    Event = slot.Event, Name = type.Name, Age = Math.Max(0, now - slot.SentAt), KeepFor = type.KeepFor,
                    Remaining = type.KeepFor <= 0 ? 0 : Math.Max(0, slot.SentAt + type.KeepFor - now), Heard = slot.Serial <= _heardUpTo, Carried = slot.Carried, Fields = fields,
                });
            }
            snap.Events = events;

            if (_started && !IsRemoved) InspectTree(snap, now);
            InspectRecords(snap);
            return snap;
        }

        private void InspectTree(NpcSnapshot snap, double now)
        {
            var lists = new InspectLists(_frames.Length);
            snap.Root = InspectFrame(0, null, false, now, lists);

            // each interrupt's put-aside states, the last first: a level may be inside what a later interrupt put aside
            var suspended = new NpcFrameInfo[_stackCount];
            for (var k = _stackCount - 1; k >= 0; k--)
            {
                var level = _stack[k].Level;
                var parent = lists.ByFrame[level];
                var tree = InspectFrame(_stack[k].Frame, parent, true, now, lists, parent == null ? 0 : parent.Depth + 1);
                suspended[k] = tree;
            }
            var interrupts = new List<NpcInterruptInfo>(_stackCount);
            for (var k = 0; k < _stackCount; k++)
            {
                var t = _stack[k].Transition >= 0 ? Program.Transitions[_stack[k].Transition] : null;
                var level = _frames[_stack[k].Level].State;
                interrupts.Add(new NpcInterruptInfo
                {
                    Depth = k + 1, Level = level, LevelName = level == 0 ? Program.Name : Program.States[level].Path, Transition = t == null ? -1 : t.Index,
                    Handler = t == null || t.To < 0 ? string.Empty : Program.States[t.To].Path, Suspended = suspended[k], Age = Math.Max(0, now - _frames[_stack[k].Frame].SuspendedAt),
                });
            }
            snap.Interrupts = interrupts;
            snap.Leaves = lists.Leaves;
            snap.Frames = lists.Frames;
            snap.Transitions = lists.Transitions;
        }

        private NpcFrameInfo InspectFrame(int i, NpcFrameInfo parent, bool suspended, double now, InspectLists lists, int depth = -2)
        {
            var f = _frames[i];
            var state = Program.States[f.State];
            var parentFrame = f.Parent;
            var info = new NpcFrameInfo
            {
                State = f.State,
                Key = state.Key,
                Name = f.State == 0 ? Program.Name : state.Name,
                Path = state.Path,
                Kind = state.Kind,
                Depth = depth != -2 ? depth : parent == null ? -1 : parent.Depth + 1,
                IsBranch = f.State != 0 && state.IsBranch,
                Suspended = suspended,
                Uninterruptible = (state.Flags & NpcStateFlags.Uninterruptible) != 0,
                TimeInState = Math.Max(0, (suspended ? f.SuspendedAt : now) - f.EnteredAt),
                Action = state.Action == null ? string.Empty : state.Action.Name,
                ActionClass = f.Action == null ? string.Empty : f.Action.GetType().Name,
                Finished = f.Finished,
                Parent = parent,
            };
            info.IsMainBranch = info.IsBranch && parentFrame >= 0 && _frames[parentFrame].Child == i;
            info.Protects = info.Uninterruptible && !f.Finished && !suspended && (state.IsContainer || f.Action != null);
            if (f.Finished) info.Status = f.Status == NpcStatus.Success ? NpcFrameStatus.Succeeded : NpcFrameStatus.Failed;
            else info.Status = state.Kind == NpcStateKind.Action && state.ActionIndex < 0 ? NpcFrameStatus.Waiting : NpcFrameStatus.Running;
            if (f.Finished)
            {
                if (state.Action != null && f.Outcome >= 0 && f.Outcome < state.Action.Outcomes.Count) info.Outcome = state.Action.Outcomes[f.Outcome];
                else if (f.Exit >= 0 && f.Exit < state.Exits.Count) info.Outcome = state.Exits[f.Exit];
            }

            lists.ByFrame[i] = info;
            if (!suspended && f.State != 0) lists.Frames.Add(info);

            var outgoing = new List<NpcTransitionInfo>();
            if (f.State != 0)
            {
                for (var t = state.Locals.Start; t < state.Locals.End; t++) outgoing.Add(InspectTransition(Program.Transitions[t], suspended, f));
                for (var t = state.Finishes.Start; t < state.Finishes.End; t++) outgoing.Add(InspectTransition(Program.Transitions[t], suspended, f));
            }
            var any = new List<NpcTransitionInfo>();
            for (var t = state.Globals.Start; t < state.Globals.End; t++) any.Add(InspectTransition(Program.Transitions[t], suspended, f));
            info.Outgoing = outgoing;
            info.AnyState = any;
            if (!suspended)
            {
                lists.Transitions.AddRange(any);
                lists.Transitions.AddRange(outgoing);
            }

            var children = new List<NpcFrameInfo>();
            var parallel = state.Kind == NpcStateKind.Parallel;
            for (var c = f.Child; c >= 0; c = parallel ? _frames[c].Next : -1) children.Add(InspectFrame(c, info, suspended, now, lists));
            info.Children = children;
            if (children.Count == 0 && f.State != 0 && !suspended) lists.Leaves.Add(info);
            return info;
        }

        private NpcTransitionInfo InspectTransition(BrainTransition t, bool suspended, in Frame owner)
        {
            var now = World.Now;
            var info = new NpcTransitionInfo
            {
                Index = t.Index, Key = t.Key, Kind = t.Kind, From = t.From, To = t.To,
                ToName = t.To < 0 ? "Resume" : Program.States[t.To].Path,
                EventName = t.Event == null ? string.Empty : t.Event.Name,
                Priority = t.Priority, IsInterrupt = t.Has(NpcTransitionFlags.Interrupt), IsForced = t.Has(NpcTransitionFlags.Force), Reenters = t.Has(NpcTransitionFlags.Reenter),
                FinishOn = t.Kind == NpcTransitionKind.Finish ? FinishText(t, owner.State) : string.Empty,
                Condition = t.Condition.Count == 0 ? string.Empty : ConditionText(t, false),
                Cooldown = t.Cooldown, MaxFires = t.MaxFires,
            };
            if (t.CooldownSlot >= 0)
            {
                var ready = _cooldownReady[t.CooldownSlot];
                info.CooldownLeft = double.IsPositiveInfinity(ready) ? double.PositiveInfinity : Math.Max(0, ready - now);
            }
            if (t.CounterSlot >= 0) info.Fires = _fires[t.CounterSlot];

            if (suspended)
            {
                info.Verdict = NpcTransitionVerdict.Suspended;
                info.Reason = "its state is put aside by an interrupt: its transitions are not checked";
                return info;
            }
            var rec = _rec;
            if (rec == null || rec.Transitions[t.Index].Verdict == NpcTransitionVerdict.NotJudged)
            {
                info.Reason = rec == null ? "not recorded: turn on Observe" : t.Kind == NpcTransitionKind.Finish && !owner.Finished ? "waits for the state to finish" : "not judged yet";
                return info;
            }
            var r = rec.Transitions[t.Index];
            info.Verdict = r.Verdict;
            info.Judged = r.Tick == _tick;
            info.JudgedTick = r.Tick;
            info.JudgedAt = r.At;
            info.HeardEvent = r.Heard >= 0 && r.Heard < Program.Events.Length ? Program.Events[r.Heard].Name : string.Empty;
            if (r.ConditionTick == r.Tick && r.Condition >= 0)
            {
                info.ConditionHolds = r.Condition == 1;
                info.ConditionResult = ConditionText(t, true) + "  =>  " + (r.Condition == 1 ? "true" : r.Condition == 2 ? "false (cannot be worked out)" : "false");
                info.ConditionParts = ConditionPartsOf(t);
            }
            info.Reason = ReasonOf(t, r);
            return info;
        }

        private string FinishText(BrainTransition t, int state)
        {
            switch (t.On)
            {
                case NpcFinishOn.Success: return "Success";
                case NpcFinishOn.Failure: return "Failure";
                case NpcFinishOn.Any: return "any result";
                case NpcFinishOn.Outcome:
                    var action = Program.States[state].Action;
                    return action != null && t.OnIndex >= 0 && t.OnIndex < action.Outcomes.Count ? "outcome " + action.Outcomes[t.OnIndex] : "an outcome";
                default:
                    var exits = Program.States[state].Exits;
                    return t.OnIndex >= 0 && t.OnIndex < exits.Count ? "exit " + exits[t.OnIndex] : "a named exit";
            }
        }

        private string ReasonOf(BrainTransition t, in TransitionRecord r)
        {
            var wanted = t.Event == null ? string.Empty : t.Event.Name;
            var heard = r.Heard >= 0 && r.Heard < Program.Events.Length ? Program.Events[r.Heard].Name : string.Empty;
            switch (r.Verdict)
            {
                case NpcTransitionVerdict.Fired:
                    return heard.Length > 0 ? "fired on the event " + heard : t.Kind == NpcTransitionKind.Finish ? "fired: the state finished" : "fired";
                case NpcTransitionVerdict.ConditionFalse: return "its condition is false";
                case NpcTransitionVerdict.ConditionUnavailable: return "its condition cannot be worked out (a quest that is gone, nobody to answer a query): false";
                case NpcTransitionVerdict.NoEvent: return "waits for the event " + wanted + "; none came";
                case NpcTransitionVerdict.EventNotMatched: return "waits for the event " + wanted + "; the one that came is " + heard;
                case NpcTransitionVerdict.BlockedByCooldown:
                    return double.IsPositiveInfinity(r.Detail) ? "cooldown: it counts from leaving the target, which is still active" : "cooldown: " + r.Detail.ToString("0.##", CultureInfo.InvariantCulture) + " s left";
                case NpcTransitionVerdict.BlockedByMaxFires:
                    return "the limit of fires is spent (" + ((int)r.Detail).ToString(CultureInfo.InvariantCulture) + " of " + t.MaxFires + (t.FiresScope == NpcFiresScope.Level ? ", counted for one activation of its level)" : ", counted for the life of the NPC)");
                case NpcTransitionVerdict.BlockedByUninterruptible:
                    var guard = r.Detail >= 0 && r.Detail < Program.States.Length ? Program.States[(int)r.Detail].Path : "a state";
                    return "held back by the uninterruptible state “" + guard + "”, which has not finished" + (t.EventIndex >= 0 ? " (the event waits)" : string.Empty);
                case NpcTransitionVerdict.OverBudget: return "would fire, but the " + NpcLimits.TransitionsPerTick + " transitions of the tick are spent: the walk goes on in the next tick";
                case NpcTransitionVerdict.AlreadyThere: return "its target is the active state (the flag Reenter would enter it again)";
                case NpcTransitionVerdict.InterruptBlocked:
                    return r.Detail == 0 ? "interrupt: its target is the active state" : r.Detail == 1 ? "interrupt: its target is already put aside by an interrupt" : "interrupt: this transition has an interrupt that waits for its “Resume”";
                case NpcTransitionVerdict.StackFull: return "interrupt: " + NpcLimits.InterruptStack + " interrupts wait for their “Resume”: no room for another";
                case NpcTransitionVerdict.KeepsState: return "its condition holds in its target: it keeps the transitions below it from taking the NPC elsewhere";
                case NpcTransitionVerdict.Outranked: return "not looked at: a transition above it keeps the active state";
                case NpcTransitionVerdict.FinishNotMatched: return "waits for another result than the state ended with";
                case NpcTransitionVerdict.Halted: return "the NPC is being removed or restarted: nothing is begun";
                default: return string.Empty;
            }
        }

        private void InspectRecords(NpcSnapshot snap)
        {
            var rec = _rec;
            if (rec == null) return;
            var history = new List<NpcHistoryInfo>(rec.HistoryCount);
            for (var n = 0; n < rec.HistoryCount; n++)
            {
                var h = rec.History[(rec.HistoryNext - rec.HistoryCount + n + rec.History.Length * 2) % rec.History.Length];
                var entry = new NpcHistoryInfo { Sequence = rec.HistoryAdded - rec.HistoryCount + n + 1, At = h.At, Tick = h.Tick, Kind = h.Kind, From = h.From, To = h.To, Transition = h.Transition };
                if (h.From >= 0) { entry.FromName = StateName(h.From); entry.FromKey = Program.States[h.From].Key; }
                if (h.To >= 0) { entry.ToName = StateName(h.To); entry.ToKey = Program.States[h.To].Key; }
                else if (h.Kind == NpcHistoryKind.Back) entry.ToName = "Resume";
                if (h.Event >= 0 && h.Event < Program.Events.Length) entry.Event = Program.Events[h.Event].Name;
                entry.Trigger = TriggerText(h);
                history.Add(entry);
            }
            snap.History = history;

            var log = new List<NpcEventLogInfo>(rec.EventsCount);
            for (var n = 0; n < rec.EventsCount; n++)
            {
                var e = rec.Events[(rec.EventsNext - rec.EventsCount + n + rec.Events.Length * 2) % rec.Events.Length];
                var by = string.Empty;
                if (e.Transition >= 0 && e.Transition < Program.Transitions.Length)
                {
                    var t = Program.Transitions[e.Transition];
                    by = (t.From >= 0 ? StateName(t.From) : "Any time") + " → " + (t.To < 0 ? "Resume" : StateName(t.To));
                }
                log.Add(new NpcEventLogInfo { At = e.At, Name = e.Event >= 0 && e.Event < Program.Events.Length ? Program.Events[e.Event].Name : "?", Fate = e.Fate, TakenBy = by });
            }
            snap.EventLog = log;
        }

        private string StateName(int state) => state == 0 ? "(brain)" : Program.States[state].Path;

        private string TriggerText(in HistoryRecord h)
        {
            switch (h.Kind)
            {
                case NpcHistoryKind.Started: return "the brain starts";
                case NpcHistoryKind.Restarted: return "the brain ended and starts again";
                case NpcHistoryKind.Forced: return "entered by a tool";
                case NpcHistoryKind.Restored: return "a saved state was given back";
                case NpcHistoryKind.Breakpoint: return "breakpoint";
            }
            if (h.Transition < 0 || h.Transition >= Program.Transitions.Length) return string.Empty;
            var t = Program.Transitions[h.Transition];
            if (h.Event >= 0 && h.Event < Program.Events.Length) return "event " + Program.Events[h.Event].Name;
            if (t.Kind == NpcTransitionKind.Finish) return "the state finished";
            return t.Condition.Count > 0 ? "condition" : "no trigger";
        }

        // ── conditions as text ──

        private string ConditionText(BrainTransition t, bool withValues)
        {
            var rec = _rec;
            var stack = new List<string>();
            for (var i = t.Condition.Start; i < t.Condition.End; i++)
            {
                var op = Program.Conditions[i];
                switch (op.Kind)
                {
                    case NpcConditionKind.Not:
                        var inner = stack[stack.Count - 1];
                        stack[stack.Count - 1] = "NOT " + inner;
                        break;
                    case NpcConditionKind.All:
                    case NpcConditionKind.Any:
                        var parts = new string[op.Value];
                        for (var c = op.Value - 1; c >= 0; c--)
                        {
                            parts[c] = stack[stack.Count - 1];
                            stack.RemoveAt(stack.Count - 1);
                        }
                        stack.Add("(" + string.Join(op.Kind == NpcConditionKind.All ? " AND " : " OR ", parts) + ")");
                        break;
                    default:
                        var text = LeafText(op, t, withValues && rec != null && rec.Leaves[i].HasValues ? rec.Leaves[i] : default, withValues && rec != null && rec.Leaves[i].HasValues);
                        if (withValues && rec != null) text += rec.Leaves[i].Known ? (rec.Leaves[i].Result ? " [true]" : " [false]") : " [?]";
                        stack.Add(text);
                        break;
                }
            }
            return stack.Count == 0 ? string.Empty : stack[stack.Count - 1];
        }

        // the leaves of a condition one by one, for a tool that says which of them said no
        private IReadOnlyList<NpcConditionPartInfo> ConditionPartsOf(BrainTransition t)
        {
            var rec = _rec;
            var parts = new List<NpcConditionPartInfo>();
            for (var i = t.Condition.Start; i < t.Condition.End; i++)
            {
                var op = Program.Conditions[i];
                if (op.Kind == NpcConditionKind.Not || op.Kind == NpcConditionKind.All || op.Kind == NpcConditionKind.Any) continue;
                var leaf = rec == null ? default : rec.Leaves[i];
                var values = new List<string>(2);
                if (leaf.HasValues)
                {
                    switch (op.Kind)
                    {
                        case NpcConditionKind.Compare:
                            Looked(values, op.A, t, leaf.A);
                            Looked(values, op.B, t, leaf.B);
                            break;
                        case NpcConditionKind.TimeInState:
                            values.Add("time in state = " + Show(leaf.A) + " s");
                            break;
                        case NpcConditionKind.Quest:
                            values.Add("now " + (QuestState)leaf.A.AsInt);
                            break;
                        case NpcConditionKind.Chain:
                            values.Add("now " + (QuestChainState)leaf.A.AsInt);
                            break;
                        case NpcConditionKind.ItemCount:
                            values.Add("count = " + Show(leaf.A));
                            break;
                        case NpcConditionKind.Chance:
                            values.Add("rolled " + Show(leaf.A));
                            break;
                        case NpcConditionKind.Query:
                            values.Add(Program.Queries[op.Value].Name + " = " + Show(leaf.A));
                            break;
                    }
                }
                parts.Add(new NpcConditionPartInfo { Text = LeafText(op, t, default, false), Values = string.Join(", ", values), Result = leaf.Known ? leaf.Result : (bool?)null });
            }
            return parts;
        }

        private void Looked(List<string> into, NpcOperand side, BrainTransition t, in NpcValue value)
        {
            if (side.Kind == NpcOperandKind.Variable || side.Kind == NpcOperandKind.EventField) into.Add(Side(side, t, false, default) + " = " + Show(value));
        }

        private string LeafText(in NpcConditionOp op, BrainTransition t, in LeafRecord leaf, bool values)
        {
            var compare = CompareText(op.Compare);
            switch (op.Kind)
            {
                case NpcConditionKind.Compare:
                    return Side(op.A, t, values, leaf.A) + " " + compare + " " + Side(op.B, t, values, leaf.B);
                case NpcConditionKind.TimeInState:
                    return "time in state" + (values ? "(" + Show(leaf.A) + ")" : string.Empty) + " " + compare + " " + Side(op.B, t, values, leaf.B);
                case NpcConditionKind.Quest:
                    return Side(op.A, t, false, default) + (op.Compare == NpcCompare.Equal ? " is " : " is not ") + ((QuestState)op.Value) + (values ? " (now: " + (QuestState)leaf.A.AsInt + ")" : string.Empty);
                case NpcConditionKind.Chain:
                    return Side(op.A, t, false, default) + (op.Compare == NpcCompare.Equal ? " is " : " is not ") + ((QuestChainState)op.Value) + (values ? " (now: " + (QuestChainState)leaf.A.AsInt + ")" : string.Empty);
                case NpcConditionKind.ItemCount:
                    return "count of " + Side(op.A, t, false, default) + " (" + (NpcItemOwner)op.Value + ")" + (values ? "(" + Show(leaf.A) + ")" : string.Empty) + " " + compare + " " + Side(op.B, t, values, leaf.B);
                case NpcConditionKind.Chance:
                    return "chance " + Side(op.A, t, false, default) + (values ? " (rolled " + Show(leaf.A) + ")" : string.Empty);
                case NpcConditionKind.Query:
                    var query = Program.Queries[op.Value];
                    var args = new string[op.Args.Count];
                    for (var a = 0; a < args.Length; a++) args[a] = Side(Program.Operands[op.Args.Start + a], t, false, default);
                    return query.Name + "(" + string.Join(", ", args) + ")" + (values ? "(" + Show(leaf.A) + ")" : string.Empty) + " " + compare + " " + Side(op.B, t, values, leaf.B);
                default:
                    return op.Kind.ToString();
            }
        }

        private string Side(NpcOperand o, BrainTransition t, bool values, in NpcValue recorded)
        {
            string name;
            switch (o.Kind)
            {
                case NpcOperandKind.Constant: return Show(Program.Constants[o.Index]);
                case NpcOperandKind.Variable: name = Program.Variables[o.Index].Path; break;
                case NpcOperandKind.EventField: name = "event." + (t.Event != null && o.Index < t.Event.Fields.Count ? t.Event.Fields[o.Index].Name : "field" + o.Index); break;
                default: return "(none)";
            }
            return values ? name + "(" + Show(recorded) + ")" : name;
        }

        private string Show(NpcValue value) => NpcInspector.InWords(value, _names);

        private static string CompareText(NpcCompare compare)
        {
            switch (compare)
            {
                case NpcCompare.Equal: return "==";
                case NpcCompare.NotEqual: return "!=";
                case NpcCompare.Less: return "<";
                case NpcCompare.LessOrEqual: return "<=";
                case NpcCompare.Greater: return ">";
                default: return ">=";
            }
        }
    }
}
