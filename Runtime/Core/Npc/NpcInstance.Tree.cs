using System;
using System.Collections.Generic;

namespace Loreman.Npc
{
    // The active states and the interrupt stack. A frame is one state that is active or suspended; the program says what a state is, the frame what it is doing here.
    public sealed partial class NpcInstance
    {
        private struct Frame
        {
            public int State;
            public int Parent;

            /// <summary>The active child of a level; the first branch of a parallel; -1 for none.</summary>
            public int Child;

            /// <summary>The next branch of a parallel, or the next free frame.</summary>
            public int Next;

            /// <summary>Tells this use of the frame from the others; 0 while it is free.</summary>
            public int Serial;

            public double EnteredAt;
            public double SuspendedAt;

            /// <summary>The tick in which a transition of this level fired: what is below it does not tick then.</summary>
            public long FiredTick;

            public bool Finished;
            public NpcStatus Status;
            public int Outcome;
            public int Exit;
            public NpcAction Action;
        }

        /// <summary>One interrupt that waits for its “Resume”.</summary>
        private struct Interruption
        {
            public int Level;

            /// <summary>The state that was put aside, with everything below it.</summary>
            public int Frame;

            public int Transition;
        }

        /// <summary>The transitions the root or a branch has made in a tick. Kept by state, not by frame: entering a parallel again gives nothing new.</summary>
        private struct Budget
        {
            public long Tick;
            public int Used;
        }

        private enum Verdict : byte
        {
            No = 0,
            Fire = 1,

            /// <summary>It would fire, but there is no room for it in this tick.</summary>
            OverBudget = 2,
        }

        private Frame[] _frames;
        private Budget[] _budgets;
        private int _free;
        private int _serials;
        private Interruption[] _stack;
        private int _stackCount;
        private double[] _cooldownReady;
        private int[] _fires;
        private int[] _resume;

        private bool _started;
        private bool _restartPending;
        private bool _busy;
        private bool _removeRequested;
        private bool _restartRequested;

        /// <summary>A transition has fired in the walk under way.</summary>
        private bool _moved;
        private double _lastTick;
        private long _tick;

        /// <summary>The instance was removed from its world.</summary>
        public bool IsRemoved { get; private set; }

        private void InitializeTree()
        {
            _frames = new Frame[Program.MaxFrames];
            _free = -1;
            for (var i = _frames.Length - 1; i > 0; i--)
            {
                _frames[i].Next = _free;
                _free = i;
            }
            // frame 0 is the root, for as long as the instance lives
            _frames[0] = new Frame { State = 0, Parent = -1, Child = -1, Next = -1, Serial = ++_serials };

            _stack = Array.Empty<Interruption>();
            foreach (var t in Program.Transitions)
            {
                if (!t.Has(NpcTransitionFlags.Interrupt)) continue;
                _stack = new Interruption[NpcLimits.InterruptStack];
                break;
            }
            _cooldownReady = Program.CooldownSlots == 0 ? Array.Empty<double>() : new double[Program.CooldownSlots];
            for (var i = 0; i < _cooldownReady.Length; i++) _cooldownReady[i] = double.NegativeInfinity;
            _fires = Program.CounterSlots == 0 ? Array.Empty<int>() : new int[Program.CounterSlots];
            _resume = Program.ResumeSlots == 0 ? Array.Empty<int>() : new int[Program.ResumeSlots];
            ForgetResume();
            _budgets = new Budget[Program.BudgetSlots];
        }

        private void ForgetResume()
        {
            for (var i = 0; i < _resume.Length; i++) _resume[i] = -1;
        }

        /// <summary>The instance was asked, during its tick, to go or to start again: nothing more is begun.</summary>
        private bool Halted => _removeRequested || _restartRequested;

        private bool Alive(int frame, int serial) => _frames[frame].Serial == serial;

        private int NewFrame(int state, int parent)
        {
            var i = _free;
            if (i < 0) throw new InvalidOperationException("Loreman: no room for another state; this is a fault of the package.");
            _free = _frames[i].Next;
            _frames[i] = new Frame { State = state, Parent = parent, Child = -1, Next = -1, Serial = ++_serials };
            return i;
        }

        private void FreeFrame(int i)
        {
            _frames[i] = new Frame { Next = _free, Child = -1 };
            _free = i;
        }

        // ── the tick ──

        internal void Tick()
        {
            if (IsRemoved) return;
            var now = World.Now;
            DeltaTime = _tick == 0 ? 0 : (float)Math.Max(0, now - _lastTick);
            _lastTick = now;
            _tick++;
            _busy = true;
            try
            {
                Step();
            }
            catch (Exception e) // user code is caught where it is called; this keeps the other NPCs going whatever happens
            {
                World.Log.Error("Loreman NPC " + Id + ": the tick failed.", e);
            }
            finally
            {
                _busy = false;
                Deferred();
            }
        }

        private void Step()
        {
            _overBudget = false;
            if (!_started || _restartPending)
            {
                var first = !_started;
                _started = true;
                _restartPending = false;
                _frames[0].Finished = false;
                _frames[0].FiredTick = _tick; // what has just been entered does not tick before the next tick
                Enter(0);
                if (_rec != null) RecordHistory(first ? NpcHistoryKind.Started : NpcHistoryKind.Restarted, -1, _frames[0].Child >= 0 ? _frames[_frames[0].Child].State : -1);
                SettleSubtree(0); // (what it makes follow is in the history after the start)
            }

            var waiting = _lastSerial;
            _heardUpTo = waiting;

            // 1. the events, one by one, in the order they came; each walk looks at the transitions that wait for none, too
            long done = 0;
            var looked = false;
            while (!Halted)
            {
                var at = NextEvent(done, waiting);
                if (at < 0) break;
                done = _events[at].Serial;
                if (_frames[0].Finished)
                {
                    _events[at].Carried = true; // nothing is active to hear it: it waits for the restart
                    continue;
                }
                var heard = Hear(at);
                _consumed = 0;
                do
                {
                    _carry = false;
                    _moved = false;
                    Walk(0, heard);
                    // a transition that waited for no event leaves the event where it is: what is active now may hear it
                } while (_moved && _consumed != heard.Serial && !Halted && !_frames[0].Finished);
                looked = !_moved;
                Array.Clear(heard.Fields, 0, Program.Events[heard.Event].Fields.Count);
                if (!_carry && !Halted && !_frames[0].Finished) continue;
                at = FindEvent(done);
                if (at >= 0) _events[at].Carried = true;
            }

            // 2. the transitions that wait for no event, unless a walk has looked at them since anything moved
            if (!looked) Walk(0, default);
            // 3. and 4. the actions and what their end brings
            TickLevel(0);
            Expire(done); // what a restart kept from being heard is left as it is
        }

        private void Deferred()
        {
            if (_removeRequested)
            {
                _removeRequested = false;
                Shutdown();
            }
            else if (_restartRequested)
            {
                _restartRequested = false;
                Abort();
            }
        }

        /// <summary>Starts the brain again from its start on the next tick: what is running is aborted. The memory of the NPC stays.</summary>
        public void Restart()
        {
            if (IsRemoved) return;
            if (_busy) _restartRequested = true;
            else Abort();
        }

        internal void Remove()
        {
            IsRemoved = true;
            if (_busy) _removeRequested = true;
            else Shutdown();
        }

        private void Abort()
        {
            _busy = true;
            try
            {
                LeaveAll();
                ForgetResume();
                _frames[0].Finished = true;
                _restartPending = _started;
            }
            finally
            {
                _busy = false;
            }
            Deferred(); // an action told of its end may have removed the instance
        }

        private void Shutdown()
        {
            _busy = true;
            try
            {
                LeaveAll();
                _frames[0].Finished = true;
                while (_eventCount > 0) RemoveEvent(_eventCount - 1);
            }
            finally
            {
                _busy = false;
                _removeRequested = false;
                _restartRequested = false;
            }
        }

        private void LeaveAll()
        {
            var child = _frames[0].Child;
            _frames[0].Child = -1;
            if (child >= 0) ExitSubtree(child);
            AbortInterrupts(0);
        }

        // ── entering and leaving ──

        /// <param name="along">The states from the first level down to a state a tool wants to be in (<see cref="ForceEnter"/>): each level on the way enters the next of them instead of its start. Null for a state that is entered as always.</param>
        /// <param name="at">The place of this state in <paramref name="along"/>.</param>
        private void Enter(int i, int[] along = null, int at = 0)
        {
            if (Halted) return;
            var state = Program.States[_frames[i].State];
            _frames[i].EnteredAt = World.Now;
            RaiseEntered(_frames[i].State);
            foreach (var variable in state.ResetVariables) Write(variable, Program.Variables[variable].Default);
            foreach (var counter in state.LevelCounters) _fires[counter] = 0;

            switch (state.Kind)
            {
                case NpcStateKind.Action:
                    if (state.ActionIndex >= 0) StartAction(i, state);
                    break;
                case NpcStateKind.Exit:
                    _frames[i].Finished = true;
                    _frames[i].Status = state.ExitStatus;
                    _frames[i].Outcome = -1;
                    _frames[i].Exit = state.ExitIndex;
                    break;
                case NpcStateKind.Parallel:
                    var previous = -1;
                    for (var c = state.FirstChild; c < state.FirstChild + state.ChildCount; c++)
                    {
                        var branch = NewFrame(c, i);
                        if (previous < 0) _frames[i].Child = branch;
                        else _frames[previous].Next = branch;
                        previous = branch;
                        Enter(branch, along != null && at + 1 < along.Length && along[at + 1] == c ? along : null, at + 1);
                    }
                    break;
                default:
                    var onTheWay = along != null && at + 1 < along.Length;
                    var start = onTheWay ? along[at + 1] : state.ResumeSlot >= 0 && _resume[state.ResumeSlot] >= 0 ? _resume[state.ResumeSlot] : state.StartChild;
                    var child = NewFrame(start, i);
                    _frames[i].Child = child;
                    Enter(child, onTheWay ? along : null, at + 1);
                    break;
            }
        }

        /// <summary>Leaves a state and everything under it, inner first. The caller unlinks it from its level.</summary>
        private void ExitSubtree(int i)
        {
            var state = Program.States[_frames[i].State];
            if (state.ResumeSlot >= 0) _resume[state.ResumeSlot] = _frames[i].Finished ? -1 : ToResume(i);

            var child = _frames[i].Child;
            _frames[i].Child = -1;
            while (child >= 0)
            {
                var next = state.Kind == NpcStateKind.Parallel ? _frames[child].Next : -1;
                ExitSubtree(child);
                child = next;
            }
            AbortInterrupts(i);

            var action = _frames[i].Action;
            if (action != null) EndAction(i, state, action);

            // a cooldown that counts from leaving its target starts now
            foreach (var t in state.ExitCooldowns)
            {
                var transition = Program.Transitions[t];
                if (double.IsPositiveInfinity(_cooldownReady[transition.CooldownSlot])) _cooldownReady[transition.CooldownSlot] = World.Now + transition.Cooldown;
            }
            FreeFrame(i);
        }

        /// <summary>The child a composite that is left unfinished goes on with: where it was before any interrupt.</summary>
        private int ToResume(int level)
        {
            var child = _frames[level].Child;
            for (var k = 0; k < _stackCount; k++)
            {
                if (_stack[k].Level != level) continue;
                child = _stack[k].Frame;
                break;
            }
            if (child < 0) return -1;
            var state = _frames[child].State;
            return Program.States[state].Kind == NpcStateKind.Exit ? -1 : state;
        }

        // ── interrupts ──

        private int TopInterrupt(int level)
        {
            for (var k = _stackCount - 1; k >= 0; k--)
                if (_stack[k].Level == level) return k;
            return -1;
        }

        private void RemoveInterrupt(int k)
        {
            for (var i = k + 1; i < _stackCount; i++) _stack[i - 1] = _stack[i];
            _stackCount--;
        }

        /// <summary>Gives up the interrupts of a level, the last first: what they had put aside is aborted.</summary>
        private void AbortInterrupts(int level)
        {
            for (var k = TopInterrupt(level); k >= 0; k = TopInterrupt(level))
            {
                var frame = _stack[k].Frame;
                RemoveInterrupt(k);
                ExitSubtree(frame);
            }
        }

        private bool SuspendedAt(int level, int state)
        {
            for (var k = 0; k < _stackCount; k++)
                if (_stack[k].Level == level && _frames[_stack[k].Frame].State == state) return true;
            return false;
        }

        private bool InStack(int transition)
        {
            for (var k = 0; k < _stackCount; k++)
                if (_stack[k].Transition == transition) return true;
            return false;
        }

        private void Suspend(int i)
        {
            var state = Program.States[_frames[i].State];
            for (var child = _frames[i].Child; child >= 0; child = state.Kind == NpcStateKind.Parallel ? _frames[child].Next : -1) Suspend(child);
            _frames[i].SuspendedAt = World.Now;
            if (_frames[i].Action != null && !_frames[i].Finished) CallSuspend(i, state);
        }

        private void Resume(int i)
        {
            var state = Program.States[_frames[i].State];
            _frames[i].EnteredAt += World.Now - _frames[i].SuspendedAt; // time spent aside is not time in the state
            if (!Halted && _frames[i].Action != null && !_frames[i].Finished) CallResume(i, state);
            for (var child = _frames[i].Child; child >= 0; child = state.Kind == NpcStateKind.Parallel ? _frames[child].Next : -1) Resume(child);
        }

        // ── transitions ──

        /// <summary>The frame of the level the target of a transition is in: the level of the transition, or (an exit further out) one above it.</summary>
        private int TargetLevel(BrainTransition t, int level)
        {
            if (t.To < 0) return level;
            var parent = Program.States[t.To].Parent;
            while (_frames[level].State != parent) level = _frames[level].Parent;
            return level;
        }

        /// <summary>The budget of the root or of the branch of a parallel a level is in: what counts the transitions of a tick.</summary>
        private int BudgetOf(int level)
        {
            while (level != 0 && !Program.States[_frames[level].State].IsBranch) level = _frames[level].Parent;
            return Program.States[_frames[level].State].BudgetSlot;
        }

        private bool Ready(BrainTransition t) =>
            (t.CooldownSlot < 0 || World.Now >= _cooldownReady[t.CooldownSlot]) && (t.CounterSlot < 0 || _fires[t.CounterSlot] < t.MaxFires);

        private Verdict Judge(BrainTransition t, int level, int child, in Heard heard)
        {
            if (Halted) return Skip(t, heard, NpcTransitionVerdict.Halted);
            if (t.EventIndex >= 0 && t.EventIndex != heard.Event) return Skip(t, heard, heard.Serial == 0 ? NpcTransitionVerdict.NoEvent : NpcTransitionVerdict.EventNotMatched);
            if (t.Kind == NpcTransitionKind.Global && t.To == _frames[child].State && !t.Has(NpcTransitionFlags.Reenter)) return Skip(t, heard, NpcTransitionVerdict.AlreadyThere);
            if (!Ready(t))
            {
                if (_rec != null) NoteNotReady(t, heard);
                return Verdict.No;
            }
            var interrupt = t.Has(NpcTransitionFlags.Interrupt);
            if (interrupt && (t.To == _frames[child].State || SuspendedAt(level, t.To) || InStack(t.Index)))
            {
                if (_rec != null) NoteInterruptBlocked(t, level, child, heard);
                return Verdict.No;
            }
            if (t.Condition.Count > 0 && !Holds(t, child, heard)) return Skip(t, heard, ConditionVerdict(t));

            // it would be made: what holds it back now decides whether the event waits
            var target = TargetLevel(t, level);
            if (t.Kind != NpcTransitionKind.Finish && !t.Has(NpcTransitionFlags.Force))
            {
                var guard = Guard(_frames[target].Child);
                if (guard >= 0)
                {
                    if (t.EventIndex >= 0) _carry = true; // heard again each tick, for as long as this is what holds it back
                    return Skip(t, heard, NpcTransitionVerdict.BlockedByUninterruptible, _frames[guard].State);
                }
            }
            if (interrupt && _stackCount >= NpcLimits.InterruptStack)
            {
                StackIsFull();
                return Skip(t, heard, NpcTransitionVerdict.StackFull);
            }
            var budget = _budgets[BudgetOf(target)];
            if (budget.Tick != _tick || budget.Used < NpcLimits.TransitionsPerTick)
            {
                if (_rec != null) Note(t, NpcTransitionVerdict.Fired, heard);
                return Verdict.Fire;
            }
            if (heard.Serial != 0) _carry = true; // the event is heard again on the next tick
            _overBudget = true; // so is the rest of the walk, an event or not: an instance that sleeps must not wait for something else to wake it
            if (_rec != null) Note(t, NpcTransitionVerdict.OverBudget, heard);
            return Verdict.OverBudget;
        }

        /// <summary>
        /// A condition of “any state” that still wants the active state. What ranks below it must not take the NPC elsewhere: it would be pulled straight back.
        /// </summary>
        private bool Keeps(BrainTransition t, int child) => t.CanKeep && t.To == _frames[child].State && Ready(t) && Holds(t, child, default);

        /// <summary>The first state under here (itself included) that is uninterruptible and not finished, as a frame; -1 for none. Of a parallel only the main branch counts: the others may be cut short.</summary>
        private int Guard(int i)
        {
            // the child of a parallel is its main branch
            for (; i >= 0 && !_frames[i].Finished; i = _frames[i].Child)
            {
                var state = Program.States[_frames[i].State];
                if ((state.Flags & NpcStateFlags.Uninterruptible) != 0 && (state.IsContainer || _frames[i].Action != null)) return i;
            }
            return -1;
        }

        private void StackIsFull()
        {
            if (_binding.WarnedStack) return;
            _binding.WarnedStack = true;
            World.Log.Warning("Loreman NPC " + Id + ": the brain “" + Program.Name + "” cannot interrupt while " + NpcLimits.InterruptStack +
                              " interrupts wait for their “Resume”; the transition does nothing. (Said once for a brain.)");
        }

        /// <summary>True when the walk of this level is over: a transition has fired, or the budget of the tick has refused one.</summary>
        private bool TryFire(NpcRange range, int level, int child, in Heard heard)
        {
            var kept = false;
            for (var i = range.Start; i < range.End; i++)
            {
                var t = Program.Transitions[i];
                if (kept && t.To != _frames[child].State)
                {
                    if (_rec != null) Note(t, NpcTransitionVerdict.Outranked, heard);
                    continue;
                }
                if (Keeps(t, child))
                {
                    kept = true;
                    if (_rec != null) Note(t, NpcTransitionVerdict.KeepsState, heard);
                    continue;
                }
                var verdict = Judge(t, level, child, heard);
                if (verdict == Verdict.No) continue;
                if (verdict == Verdict.Fire) Fire(t, level, t.EventIndex < 0 ? default : heard); // only who waits for the event takes it
                return true;
            }
            return false;
        }

        private void Fire(BrainTransition t, int level, in Heard heard)
        {
            var target = TargetLevel(t, level);
            var budget = BudgetOf(target);
            if (_budgets[budget].Tick != _tick) _budgets[budget] = new Budget { Tick = _tick };
            _budgets[budget].Used++;
            _moved = true;
            _frames[target].FiredTick = _tick;
            if (t.CounterSlot >= 0) _fires[t.CounterSlot]++;
            if (_rec != null) RecordFire(t, target, heard);

            for (var e = t.Effects.Start; e < t.Effects.End; e++)
            {
                var effect = Program.Effects[e];
                var value = Evaluate(effect.Value, heard.Fields);
                if (effect.Kind == NpcEffectKind.Set) Write(effect.Variable, value);
                else Add(effect.Variable, value);
            }
            if (heard.Serial != 0)
            {
                _consumed = heard.Serial; // one transition takes an event: no other branch hears it
                var at = FindEvent(heard.Serial);
                if (at >= 0) RemoveEvent(at);
            }

            if (t.To < 0) GoBack(t, target);
            else if (t.Has(NpcTransitionFlags.Interrupt)) Interrupt(t, target);
            else Move(t, target);
        }

        private void StartCooldown(BrainTransition t, bool entersAgain)
        {
            if (t.CooldownSlot < 0) return;
            // from leaving the target: wait until it is left; a transition that enters its own target again has just left it
            var waits = t.CooldownFrom == NpcCooldownFrom.Exit && t.To >= 0 && !entersAgain;
            _cooldownReady[t.CooldownSlot] = waits ? double.PositiveInfinity : World.Now + t.Cooldown;
        }

        private void Move(BrainTransition t, int level)
        {
            var old = _frames[level].Child;
            var again = old >= 0 && _frames[old].State == t.To;
            _frames[level].Child = -1;
            if (old >= 0) ExitSubtree(old);
            // a handler may move on by itself and keep the way back; “any state” taking over, or going to what waits there, gives it up
            if (t.Kind == NpcTransitionKind.Global || SuspendedAt(level, t.To)) AbortInterrupts(level);
            StartCooldown(t, again);
            EnterChild(level, t.To);
        }

        private void Interrupt(BrainTransition t, int level)
        {
            var old = _frames[level].Child;
            _frames[level].Child = -1;
            Suspend(old);
            _stack[_stackCount++] = new Interruption { Level = level, Frame = old, Transition = t.Index };
            StartCooldown(t, false);
            EnterChild(level, t.To);
        }

        private void EnterChild(int level, int state)
        {
            var child = NewFrame(state, level);
            _frames[level].Child = child;
            Enter(child);
            SettleSubtree(child);
        }

        private void GoBack(BrainTransition t, int level)
        {
            var old = _frames[level].Child;
            _frames[level].Child = -1;
            if (old >= 0) ExitSubtree(old);
            StartCooldown(t, false);
            var k = TopInterrupt(level);
            if (k < 0)
            {
                FinishLevel(level, NpcStatus.Success, -1); // “Back” outside an interrupt is the exit with success
                return;
            }
            var frame = _stack[k].Frame;
            if (_rec != null) _rec.AmendLastTo(_frames[frame].State);
            RemoveInterrupt(k);
            _frames[level].Child = frame;
            Resume(frame);
            SettleSubtree(frame);
        }

        // ── finishing ──

        /// <summary>Follows what has finished at once, under a state that was just entered or resumed.</summary>
        private void SettleSubtree(int i)
        {
            if (Halted) return;
            var state = Program.States[_frames[i].State];
            if (_frames[i].Finished)
            {
                if (i != 0 && !state.IsBranch) Settle(i);
                return;
            }
            if (state.Kind != NpcStateKind.Parallel)
            {
                if (_frames[i].Child >= 0) SettleSubtree(_frames[i].Child);
                return;
            }
            var serial = _frames[i].Serial;
            for (var branch = _frames[i].Child; branch >= 0;)
            {
                var next = _frames[branch].Next;
                SettleSubtree(branch);
                if (!Alive(i, serial) || _frames[i].Finished) return;
                branch = next;
            }
        }

        /// <summary>A state has finished: follow one of its <c>Finish</c> transitions, or end its level with the same result.</summary>
        private void Settle(int i)
        {
            if (Halted || !_frames[i].Finished) return;
            var state = Program.States[_frames[i].State];
            var level = _frames[i].Parent;
            if (state.Kind == NpcStateKind.Exit)
            {
                FinishLevel(level, _frames[i].Status, _frames[i].Exit);
                return;
            }

            var awaited = false;
            for (var f = state.Finishes.Start; f < state.Finishes.End; f++)
            {
                var t = Program.Transitions[f];
                if (!Matches(t, i))
                {
                    if (_rec != null) Note(t, NpcTransitionVerdict.FinishNotMatched, default);
                    continue;
                }
                awaited = true;
                var verdict = Judge(t, level, i, default);
                if (verdict == Verdict.No) continue;
                if (verdict == Verdict.Fire) Fire(t, level, default);
                return;
            }
            // a transition that waits for this result but cannot fire yet keeps the state finished; it is tried again on later ticks
            if (awaited) return;
            // outcomes belong to the action and the exits of a sub-brain to its state; the exits of this brain travel on to the sub-brain around it
            var travels = state.Kind == NpcStateKind.Composite || state.Kind == NpcStateKind.Parallel;
            FinishLevel(level, _frames[i].Status, travels ? _frames[i].Exit : -1);
        }

        private bool Matches(BrainTransition t, int i)
        {
            switch (t.On)
            {
                case NpcFinishOn.Any: return true;
                case NpcFinishOn.Success: return _frames[i].Status == NpcStatus.Success;
                case NpcFinishOn.Failure: return _frames[i].Status == NpcStatus.Failure;
                case NpcFinishOn.Outcome: return _frames[i].Status == NpcStatus.Success && _frames[i].Outcome == t.OnIndex;
                default: return _frames[i].Status == NpcStatus.Success && _frames[i].Exit == t.OnIndex;
            }
        }

        private void FinishLevel(int level, NpcStatus status, int exit)
        {
            var child = _frames[level].Child;
            _frames[level].Child = -1;
            if (child >= 0) ExitSubtree(child);
            AbortInterrupts(level);

            _frames[level].Finished = true;
            _frames[level].Status = status;
            _frames[level].Outcome = -1;
            _frames[level].Exit = exit;
            if (level == 0)
            {
                _restartPending = true;
                if (status != NpcStatus.Failure) return;
                ForgetResume();
                if (_binding.WarnedFailure) return;
                _binding.WarnedFailure = true;
                World.Log.Warning("Loreman NPC " + Id + ": the brain “" + Program.Name + "” ended with a failure; it starts again. (Said once for a brain.)");
                return;
            }

            var parent = _frames[level].Parent;
            if (Program.States[_frames[parent].State].Kind != NpcStateKind.Parallel)
            {
                Settle(level);
                return;
            }
            if (_frames[parent].Child != level) return; // a side branch that ends only stops

            // the main branch ends the parallel; the others are aborted
            var branch = _frames[parent].Child;
            _frames[parent].Child = -1;
            while (branch >= 0)
            {
                var next = _frames[branch].Next;
                ExitSubtree(branch);
                branch = next;
            }
            _frames[parent].Finished = true;
            _frames[parent].Status = status;
            _frames[parent].Outcome = -1;
            _frames[parent].Exit = exit;
            Settle(parent);
        }

        // ── walking the active path ──

        /// <summary>
        /// From a level inwards: its global transitions, then those of its active state, those of the event and those that wait for none alike. The first that fits fires
        /// and nothing deeper is looked at; one the budget refuses ends the walk there too.
        /// </summary>
        private void Walk(int level, in Heard heard)
        {
            if (Halted || _frames[level].Finished) return;
            var child = _frames[level].Child;
            if (child < 0) return;
            var state = Program.States[_frames[child].State];
            if (TryFire(Program.States[_frames[level].State].Globals, level, child, heard)) return;
            if (TryFire(state.Locals, level, child, heard)) return;
            if (_frames[child].Finished) return;

            if (state.Kind == NpcStateKind.Parallel)
            {
                var serial = _frames[child].Serial;
                for (var branch = _frames[child].Child; branch >= 0;)
                {
                    var next = _frames[branch].Next;
                    Walk(branch, heard);
                    if (!Alive(child, serial) || _frames[child].Finished || (heard.Serial != 0 && heard.Serial == _consumed)) return;
                    branch = next;
                }
            }
            else if (state.IsContainer) Walk(child, heard);
        }

        private void TickLevel(int level)
        {
            if (Halted || _frames[level].FiredTick == _tick || _frames[level].Finished) return;
            var child = _frames[level].Child;
            if (child < 0) return;
            if (_frames[child].Finished)
            {
                Settle(child); // it waited for a transition that could not fire; the action does not tick again
                return;
            }
            var state = Program.States[_frames[child].State];
            switch (state.Kind)
            {
                case NpcStateKind.Action:
                    if (_frames[child].Action != null) TickAction(child, state);
                    break;
                case NpcStateKind.Parallel:
                    var serial = _frames[child].Serial;
                    for (var branch = _frames[child].Child; branch >= 0;)
                    {
                        var next = _frames[branch].Next;
                        TickLevel(branch);
                        if (!Alive(child, serial) || _frames[child].Finished) return;
                        branch = next;
                    }
                    break;
                default:
                    TickLevel(child);
                    break;
            }
        }

        // ── calling the actions ──

        private NpcContext Context(int i, BrainState state)
        {
            _context.State = state;
            _context.TimeInState = (float)(World.Now - _frames[i].EnteredAt);
            _context.Outcome = -1;
            _context.EnterReason = NpcEnterReason.Entered; // only the call of OnEnter that a load makes says otherwise
            return _context;
        }

        /// <param name="restored">Given by a load: <c>OnEnter</c> is told so, and when it leaves the action running the reader is given to <c>Load</c> (null: there is no data to give).</param>
        private void StartAction(int i, BrainState state, bool restore = false, NpcStateReader restored = null)
        {
            var pool = _binding.Actions[state.ActionIndex];
            NpcAction action = null;
            if (pool != null)
            {
                try
                {
                    action = pool.Free.Count > 0 ? pool.Free.Pop() : pool.Factory();
                }
                catch (Exception e)
                {
                    World.Log.Error("Loreman NPC " + Id + ": the action " + state.Action.Name + " could not be made.", e);
                }
            }
            if (action == null)
            {
                Fail(i);
                return;
            }
            action.Args = new NpcArgs(this, state.Args);
            _frames[i].Action = action;
            try
            {
                var context = Context(i, state);
                if (restore) context.EnterReason = NpcEnterReason.Restore;
                Report(i, action.OnEnter(context));
                context.EnterReason = NpcEnterReason.Entered;
            }
            catch (Exception e)
            {
                Broken(i, state, "OnEnter", e);
                return;
            }
            if (restored == null || _frames[i].Finished) return;
            try
            {
                action.Load(restored);
            }
            catch (Exception e)
            {
                Broken(i, state, "Load", e);
            }
        }

        private void TickAction(int i, BrainState state)
        {
            try
            {
                var context = Context(i, state);
                Report(i, _frames[i].Action.OnTick(context, DeltaTime));
            }
            catch (Exception e)
            {
                Broken(i, state, "OnTick", e);
            }
            if (_frames[i].Finished) Settle(i);
        }

        private void CallSuspend(int i, BrainState state)
        {
            try
            {
                _frames[i].Action.OnSuspend(Context(i, state));
            }
            catch (Exception e)
            {
                Broken(i, state, "OnSuspend", e);
            }
        }

        private void CallResume(int i, BrainState state)
        {
            try
            {
                _frames[i].Action.OnResume(Context(i, state));
            }
            catch (Exception e)
            {
                Broken(i, state, "OnResume", e);
            }
        }

        private void EndAction(int i, BrainState state, NpcAction action)
        {
            _frames[i].Action = null;
            try
            {
                action.OnExit(Context(i, state), _frames[i].Finished ? NpcExitReason.Finished : NpcExitReason.Aborted);
            }
            catch (Exception e)
            {
                World.Log.Error("Loreman NPC " + Id + ": OnExit of " + state.Action.Name + " (" + state.Path + ") failed.", e);
                return; // an action that threw is not used again
            }
            action.Args = default;
            _binding.Actions[state.ActionIndex].Free.Push(action);
        }

        private void Report(int i, NpcStatus status)
        {
            if (status == NpcStatus.Running) return;
            _frames[i].Finished = true;
            _frames[i].Status = status == NpcStatus.Success ? NpcStatus.Success : NpcStatus.Failure;
            _frames[i].Outcome = status == NpcStatus.Success ? _context.Outcome : -1;
            _frames[i].Exit = -1;
        }

        private void Fail(int i)
        {
            _frames[i].Finished = true;
            _frames[i].Status = NpcStatus.Failure;
            _frames[i].Outcome = -1;
            _frames[i].Exit = -1;
        }

        private void Broken(int i, BrainState state, string call, Exception e)
        {
            World.Log.Error("Loreman NPC " + Id + ": " + call + " of " + state.Action.Name + " (" + state.Path + ") failed.", e);
            _frames[i].Action = null; // it is in no known shape: neither told of its exit nor used again
            Fail(i);
        }

        // ── looking inside ──

        private int FindActive(int i, int state)
        {
            if (_frames[i].State == state) return i;
            var parallel = Program.States[_frames[i].State].Kind == NpcStateKind.Parallel;
            for (var child = _frames[i].Child; child >= 0; child = parallel ? _frames[child].Next : -1)
            {
                var found = FindActive(child, state);
                if (found >= 0) return found;
            }
            return -1;
        }

        private void Collect(int i, List<int> into)
        {
            into.Add(_frames[i].State);
            var parallel = Program.States[_frames[i].State].Kind == NpcStateKind.Parallel;
            for (var child = _frames[i].Child; child >= 0; child = parallel ? _frames[child].Next : -1) Collect(child, into);
        }
    }
}
