using System;
using System.Collections.Generic;

namespace Loreman.Npc
{
    /// <summary>A stop on entering a state: the world pauses when an instance enters the state (<see cref="NpcWorld.AddBreakpoint"/>).</summary>
    public sealed class NpcBreakpoint
    {
        internal NpcBreakpoint(long stateKey, NpcInstance only)
        {
            StateKey = stateKey;
            Instance = only;
        }

        /// <summary>The stable key of the state (<see cref="BrainState.Key"/>): every instance whose brain has the state is stopped, unless <see cref="Instance"/> says one.</summary>
        public long StateKey { get; }

        /// <summary>Only this instance stops at the breakpoint; null: any.</summary>
        public NpcInstance Instance { get; }

        /// <summary>How many times it stopped the world.</summary>
        public int Hits { get; internal set; }
    }

    // What a tool does to the world as a whole (docs/NPC.ru.md §6.6): turns recording on, stops and steps the clock, stops it where a state is entered, and sends events by name. None of it costs anything
    // while it is not used: a flag, an empty list.
    public sealed partial class NpcWorld
    {
        private readonly List<NpcBreakpoint> _breakpoints = new List<NpcBreakpoint>();
        private bool _debug;
        private bool _paused;
        private int _steps;
        private bool _stopUpdate;
        private double _shift;
        private double _externalAt = double.NaN;

        /// <summary>
        /// Every instance records what its transitions answered, its history and its events (<see cref="NpcInstance.Observe"/> does it for one) so that a tool can show them. Off by default.
        /// It is not free: a recording instance keeps arrays the size of its program and writes into them while it ticks; nothing is allocated by a tick, but this is for debugging.
        /// </summary>
        public bool Debug
        {
            get => _debug;
            set
            {
                if (_debug == value) return;
                _debug = value;
                foreach (var instance in _instances) instance.RefreshObservation();
            }
        }

        /// <summary>
        /// The clock of the world stands still: <see cref="Update"/> ticks nothing, and the time that passes meanwhile is not the world's, so what goes on after <c>Paused = false</c> sees no jump (a
        /// <c>Wait</c> does not end because the person was looking). Events can still be sent and are heard after the pause or at a step. The game's own <see cref="Tick(NpcInstance, double)"/> of one instance is not held by this (it is by <see cref="NpcInstance.Paused"/>).
        /// </summary>
        public bool Paused
        {
            get => _paused;
            set
            {
                _paused = value;
                if (!value) _steps = 0;
            }
        }

        /// <summary>The world is paused (it is, if it was not) and the next <see cref="Update"/> ticks the instances that are due once, going forward by <see cref="StepSeconds"/>, then it stands still again.</summary>
        public void StepOnce()
        {
            _paused = true;
            if (_steps < 1000) _steps++;
        }

        /// <summary>How much time a step (<see cref="StepOnce"/>) lets pass; 0 (the default): what the game's clock moved since the last update, the length of a frame.</summary>
        public double StepSeconds { get; set; }

        /// <summary>A breakpoint stopped the world (<see cref="Paused"/> is on): the instance and the state it entered (an index of <see cref="BrainProgram.State"/>). Raised in the middle of the tick: do not tick the world from it.</summary>
        public event Action<NpcInstance, int> BreakpointHit;

        /// <summary>The stops that are set.</summary>
        public IReadOnlyList<NpcBreakpoint> Breakpoints => _breakpoints;

        /// <summary>The world is being ticked now (<see cref="Update"/> or <see cref="Tick(NpcInstance, double)"/> is running).</summary>
        public bool IsTicking => _ticking;

        internal bool HasBreakpoints => _breakpoints.Count > 0;

        /// <summary>Stops the world when an instance enters the state with this key (the same breakpoint again gives the one that is there). With <paramref name="only"/>, only that instance stops it.</summary>
        public NpcBreakpoint AddBreakpoint(long stateKey, NpcInstance only = null)
        {
            var found = FindBreakpoint(stateKey, only);
            if (found != null) return found;
            found = new NpcBreakpoint(stateKey, only);
            _breakpoints.Add(found);
            return found;
        }

        public bool RemoveBreakpoint(long stateKey, NpcInstance only = null)
        {
            var found = FindBreakpoint(stateKey, only);
            return found != null && _breakpoints.Remove(found);
        }

        public bool HasBreakpoint(long stateKey, NpcInstance only = null) => FindBreakpoint(stateKey, only) != null;

        public void ClearBreakpoints() => _breakpoints.Clear();

        private NpcBreakpoint FindBreakpoint(long stateKey, NpcInstance only)
        {
            for (var i = 0; i < _breakpoints.Count; i++)
                if (_breakpoints[i].StateKey == stateKey && ReferenceEquals(_breakpoints[i].Instance, only)) return _breakpoints[i];
            return null;
        }

        private void DropBreakpointsOf(NpcInstance instance)
        {
            for (var i = _breakpoints.Count - 1; i >= 0; i--)
                if (ReferenceEquals(_breakpoints[i].Instance, instance)) _breakpoints.RemoveAt(i);
        }

        internal void CheckBreakpoint(NpcInstance instance, int state)
        {
            var key = instance.Program.States[state].Key;
            for (var i = 0; i < _breakpoints.Count; i++)
            {
                var stop = _breakpoints[i];
                if (stop.StateKey != key || (stop.Instance != null && !ReferenceEquals(stop.Instance, instance))) continue;
                stop.Hits++;
                _paused = true;
                _stopUpdate = true; // the instances that were still due in this update wait: they are ticked when the world goes on
                instance.NoteBreakpoint(state);
                try
                {
                    BreakpointHit?.Invoke(instance, state);
                }
                catch (Exception e)
                {
                    Log.Error("Loreman: a handler of BreakpointHit failed.", e);
                }
                return;
            }
        }

        /// <summary>
        /// What the clock of the world does with the time the game gives: it goes on, or (paused) it stands still and what passed is taken off, or (a step) it moves by one step. False: nothing is to be ticked.
        /// </summary>
        private bool Advance(double external, out double effective)
        {
            if (_ticking) throw new InvalidOperationException("Loreman: the world is being ticked already. An action cannot tick it.");
            if (double.IsNaN(external) || double.IsInfinity(external)) throw new ArgumentOutOfRangeException("now");
            var delta = double.IsNaN(_externalAt) ? 0 : Math.Max(0, external - _externalAt);
            _externalAt = external;
            _stopUpdate = false;
            if (!_paused)
            {
                effective = external - _shift;
                return true;
            }
            if (_steps > 0)
            {
                _steps--;
                effective = Now + (StepSeconds > 0 ? StepSeconds : delta);
                _shift = external - effective;
                return true;
            }
            _shift = external - Now;
            effective = Now;
            LastTicked = 0;
            LastDeferred = 0;
            return false;
        }

        // ── events by name ──

        /// <summary>
        /// Sends the event the brain of the instance knows by this name, with values for some of its fields (the others take their defaults): what a tool does. False when the brain does not listen to
        /// such an event, a field is unknown or of another type, or the instance is gone; <see cref="NpcInspector.TrySend"/> says why.
        /// </summary>
        public bool Send(NpcInstance instance, string eventName, IReadOnlyDictionary<string, NpcValue> fields = null)
        {
            if (instance == null || instance.World != this) return false;
            return NpcInspector.TrySend(instance, eventName, fields, out _);
        }
    }
}
