using System;
using System.Collections.Generic;
using Loreman.Npc;

namespace Loreman.Dialogues.Tests
{
    /// <summary>
    /// A world for a test, with an action that writes down what happens to it: <c>+A</c> entered, <c>A</c> ticked, <c>-A</c> left after it finished, <c>xA</c> aborted,
    /// <c>~A</c> suspended, <c>^A</c> resumed.
    /// </summary>
    internal sealed class NpcRig : INpcLog
    {
        public static readonly NpcActionType ProbeType = new NpcActionType("Probe", new[] { new NpcParam("name", NpcValueType.Text) }, new[] { "Refused", "NoPath" });

        public readonly List<string> Trace = new List<string>();
        public readonly List<string> Warnings = new List<string>();
        public readonly List<string> Errors = new List<string>();

        /// <summary>What a probe answers on its next tick: a status, or the number of an outcome.</summary>
        private readonly Dictionary<string, (NpcStatus Status, int Outcome)> _next = new Dictionary<string, (NpcStatus, int)>();

        public readonly Dictionary<string, NpcStatus> OnEnter = new Dictionary<string, NpcStatus>();

        /// <summary>Probes named here throw from the call named (“Enter”, “Tick”, “Exit”).</summary>
        public readonly Dictionary<string, string> Throws = new Dictionary<string, string>();

        public Action<string, NpcContext> Ticking;

        /// <summary>Called from OnEnter, OnExit and OnSuspend of a probe, after the call is written down.</summary>
        public Action<string, NpcContext> Entering, Exiting, Suspending;

        public NpcRig(ulong seed = 1)
        {
            Registry = new NpcRegistry().Register(ProbeType, () => new Probe(this));
            World = new NpcWorld(Registry, this, seed);
        }

        public NpcRegistry Registry { get; }

        public NpcWorld World { get; }

        public double Now { get; private set; }

        public void Succeed(string probe) => _next[probe] = (NpcStatus.Success, -1);

        public void Fail(string probe) => _next[probe] = (NpcStatus.Failure, -1);

        public void Outcome(string probe, int outcome) => _next[probe] = (NpcStatus.Success, outcome);

        public NpcInstance Spawn(BrainBuilder brain, NpcSpawn spawn = null) => World.Spawn(brain.Build(), spawn);

        /// <summary>Spawns and runs the first tick, which enters the start; the trace is emptied.</summary>
        public NpcInstance Start(BrainBuilder brain, NpcSpawn spawn = null)
        {
            var npc = Spawn(brain, spawn);
            Tick();
            Trace.Clear();
            return npc;
        }

        public void Tick(double seconds = 1)
        {
            Now += seconds;
            World.Update(Now);
        }

        /// <summary>One tick, and what the probes saw in it.</summary>
        public string Step(double seconds = 1)
        {
            Trace.Clear();
            Tick(seconds);
            return Take();
        }

        public string Take()
        {
            var text = string.Join(" ", Trace);
            Trace.Clear();
            return text;
        }

        void INpcLog.Warning(string message) => Warnings.Add(message);

        void INpcLog.Error(string message, Exception exception) => Errors.Add(message + (exception == null ? string.Empty : " " + exception.Message));

        private sealed class Probe : NpcAction
        {
            private readonly NpcRig _rig;
            private string _name;

            public Probe(NpcRig rig) { _rig = rig; }

            public override NpcStatus OnEnter(NpcContext ctx)
            {
                _name = Args.Text(0);
                _rig.Trace.Add("+" + _name);
                _rig.Entering?.Invoke(_name, ctx);
                Throw("Enter");
                return _rig.OnEnter.TryGetValue(_name, out var status) ? status : NpcStatus.Running;
            }

            public override NpcStatus OnTick(NpcContext ctx, float dt)
            {
                _rig.Trace.Add(_name);
                Throw("Tick");
                _rig.Ticking?.Invoke(_name, ctx);
                if (!_rig._next.TryGetValue(_name, out var answer)) return NpcStatus.Running;
                _rig._next.Remove(_name);
                return answer.Outcome >= 0 ? ctx.Succeed(answer.Outcome) : answer.Status;
            }

            public override void OnExit(NpcContext ctx, NpcExitReason reason)
            {
                _rig.Trace.Add((reason == NpcExitReason.Finished ? "-" : "x") + _name);
                _rig.Exiting?.Invoke(_name, ctx);
                Throw("Exit");
            }

            public override void OnSuspend(NpcContext ctx)
            {
                _rig.Trace.Add("~" + _name);
                _rig.Suspending?.Invoke(_name, ctx);
            }

            public override void OnResume(NpcContext ctx) => _rig.Trace.Add("^" + _name);

            private void Throw(string call)
            {
                if (_rig.Throws.TryGetValue(_name, out var where) && where == call) throw new InvalidOperationException("broken " + call);
            }
        }
    }

    internal static class NpcTestBrains
    {
        /// <summary>A state that runs a probe of its own name.</summary>
        public static NpcStateBuilder Probe(this NpcStateBuilder level, string name, string id = null) => level.State(name, id).Action(NpcRig.ProbeType, name);
    }
}
