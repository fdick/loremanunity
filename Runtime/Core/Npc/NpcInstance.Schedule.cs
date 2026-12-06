using System;

namespace Loreman.Npc
{
    // What the scheduler of the world knows of an instance, and what the instance can tell it: where it is, and when it needs a tick even though nobody sends it anything.
    public sealed partial class NpcInstance
    {
        private NpcTickClass _tickClass;

        // timers go off this much late, so that a comparison made with the sum of the same numbers in a different order cannot fall a hair short
        private const double Slack = 1e-6;

        // the scheduler's (NpcWorld.Schedule.cs)
        internal double NextTick;
        internal int HeapIndex = -1;
        internal long Order;
        internal float Phase;
        internal bool PhasePending;

        /// <summary>The instance is being ticked in this update (or was made in it): the world puts it in its place when the update is over.</summary>
        internal bool HoldsSchedule;

        /// <summary>The events up to this one were there when the last tick began: later ones have not been looked at.</summary>
        private long _heardUpTo;

        /// <summary>A transition would have fired in the last tick and the budget of transitions of a tick (<see cref="NpcLimits.TransitionsPerTick"/>) was spent: the next tick goes on.</summary>
        private bool _overBudget;

        /// <summary>
        /// How often the instance is ticked (<see cref="NpcWorld.Schedule"/>). Active, Near and Far differ in the interval; an Asleep instance is not ticked at all, until an event is sent to it, a
        /// timer runs out (see <see cref="NextWake"/>) or its class is changed. A <see cref="NpcSchedule.LodPolicy"/> of the world sets it by itself.
        /// </summary>
        public NpcTickClass TickClass
        {
            get => _tickClass;
            set
            {
                if (value > NpcTickClass.Asleep) throw new ArgumentOutOfRangeException(nameof(value));
                if (value == _tickClass) return;
                _tickClass = value;
                World.Reclassify(this);
            }
        }

        internal void SetTickClass(NpcTickClass value) => _tickClass = value;

        /// <summary>The instance enters a state (not the root). The index is that of <see cref="BrainProgram.State"/>. Raised while the instance is ticked: do not tick the world from it.</summary>
        public event Action<NpcInstance, int> StateEntered;

        private void RaiseEntered(int state)
        {
            if (state == 0) return;
            if (World.HasBreakpoints) World.CheckBreakpoint(this, state);
            if (StateEntered == null) return;
            try
            {
                StateEntered(this, state);
            }
            catch (Exception e)
            {
                World.Log.Error("Loreman NPC " + Id + ": a handler of StateEntered failed.", e);
            }
        }

        /// <summary>Where the instance is, when its movement or its body (<see cref="UserData"/>) can say (<see cref="INpcLocated"/>).</summary>
        public bool TryGetPosition(out NpcPosition position)
        {
            if (Movement is INpcLocated byMovement && byMovement.TryGetPosition(out position)) return true;
            if (UserData is INpcLocated byBody && byBody.TryGetPosition(out position)) return true;
            position = default;
            return false;
        }

        /// <summary>
        /// When the instance needs a tick although nothing is sent to it: the time of the first thing a timer waits for, or positive infinity when nothing is. Looked at: the first tick (it has not entered
        /// its start), events that came since the last tick, the end of a <c>Wait</c> or of another action that says (<see cref="NpcAction.SecondsToWake"/>), the cooldown of a transition
        /// that waits on the active path, and a condition on the time in the state. What is not timed (a quest, a query, a chance) is not looked at while the instance sleeps: tell it with an event.
        /// </summary>
        public double NextWake(double now)
        {
            if (IsRemoved) return double.PositiveInfinity;
            if (!_started || _restartPending || _frames[0].Finished || _lastSerial > _heardUpTo || _overBudget) return now;
            var wake = double.PositiveInfinity;
            WakeLevel(0, now, ref wake);
            WakeEvents(now, ref wake);
            return wake;
        }

        /// <summary>An event that was heard and not taken stays for its <c>keepFor</c>: the tick that removes it is a tick like any other (it must not outlive its time because nobody woke the instance).</summary>
        private void WakeEvents(double now, ref double wake)
        {
            for (var i = 0; i < _eventCount; i++)
            {
                if (_events[i].Serial > _heardUpTo) continue;
                var keep = Program.Events[_events[i].Event].KeepFor;
                if (keep <= 0) continue;
                var at = _events[i].SentAt + keep + Slack;
                if (at > now && at < wake) wake = at;
            }
        }

        private void WakeLevel(int level, double now, ref double wake)
        {
            if (_frames[level].Finished) return;
            var child = _frames[level].Child;
            if (child < 0) return;
            var state = Program.States[_frames[child].State];
            WakeRange(Program.States[_frames[level].State].Globals, child, now, ref wake);
            WakeRange(state.Locals, child, now, ref wake);
            if (_frames[child].Finished)
            {
                WakeRange(state.Finishes, child, now, ref wake);
                return;
            }
            switch (state.Kind)
            {
                case NpcStateKind.Action:
                    if (_frames[child].Action != null) WakeAction(child, state, ref wake);
                    break;
                case NpcStateKind.Parallel:
                    for (var branch = _frames[child].Child; branch >= 0; branch = _frames[branch].Next) WakeLevel(branch, now, ref wake);
                    break;
                default:
                    WakeLevel(child, now, ref wake);
                    break;
            }
        }

        private void WakeRange(NpcRange range, int child, double now, ref double wake)
        {
            for (var i = range.Start; i < range.End; i++)
            {
                var t = Program.Transitions[i];
                if (t.CooldownSlot >= 0)
                {
                    var ready = _cooldownReady[t.CooldownSlot];
                    if (ready > now && !double.IsPositiveInfinity(ready) && ready < wake) wake = ready;
                }
                for (var c = t.Condition.Start; c < t.Condition.End; c++)
                {
                    var op = Program.Conditions[c];
                    if (op.Kind != NpcConditionKind.TimeInState) continue;
                    var at = _frames[child].EnteredAt + Late(Evaluate(op.B, null).AsDouble); // a hair late: "at least 3 seconds" must hold when it is looked at
                    if (at > now && at < wake) wake = at;
                }
            }
        }

        /// <summary>
        /// The condition compares the time in the state as a <c>float</c>, so a second more or less is lost in it for a long time: the instance is woken two floats after the time, which a time of
        /// 3 seconds or of an hour tells from the time itself (and so does a strict comparison).
        /// </summary>
        private static double Late(double seconds)
        {
            var f = (float)seconds;
            return Math.Max(seconds + Slack, NextFloat(NextFloat(f)));
        }

        private static float NextFloat(float f)
        {
            if (float.IsNaN(f) || float.IsInfinity(f)) return f;
            var bits = BitConverter.SingleToInt32Bits(f);
            return BitConverter.Int32BitsToSingle(f >= 0 ? bits + 1 : bits - 1);
        }

        private void WakeAction(int i, BrainState state, ref double wake)
        {
            try
            {
                var seconds = _frames[i].Action.SecondsToWake(Context(i, state));
                if (float.IsNaN(seconds) || float.IsPositiveInfinity(seconds)) return;
                var at = _lastTick + Math.Max(0f, seconds) + Slack; // the action has been told about time up to the last tick
                if (at < wake) wake = at;
            }
            catch (Exception e)
            {
                World.Log.Error("Loreman NPC " + Id + ": SecondsToWake of " + state.Action.Name + " (" + state.Path + ") failed.", e);
            }
        }
    }
}
