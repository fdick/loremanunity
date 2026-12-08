using System;
using System.Collections.Generic;
using System.Text;

namespace Loreman.Npc
{
    /// <summary>
    /// One NPC that runs a <see cref="BrainProgram"/>: which states are active, its memory, counters, interrupts, waiting events and random generator. Made by
    /// <see cref="NpcWorld.Spawn"/>; the program is shared, everything here is its own.
    /// </summary>
    public sealed partial class NpcInstance
    {
        private readonly NpcWorld.Binding _binding;
        private readonly NpcContext _context;

        // the memory, an array for each kind of storage
        private readonly long[] _numbers;
        private readonly Guid[] _references;
        private readonly object[] _objects;
        private readonly NpcPosition[] _points;

        private NpcRandom _random;

        internal NpcInstance(NpcWorld world, BrainProgram program, NpcWorld.Binding binding, string id, ulong seed)
        {
            World = world;
            Program = program;
            _binding = binding;
            Id = id;
            _random = new NpcRandom(seed);
            _context = new NpcContext(this);

            _numbers = program.NumberSlots == 0 ? Array.Empty<long>() : new long[program.NumberSlots];
            _references = program.ReferenceSlots == 0 ? Array.Empty<Guid>() : new Guid[program.ReferenceSlots];
            _objects = program.ObjectSlots == 0 ? Array.Empty<object>() : new object[program.ObjectSlots];
            _points = program.PointSlots == 0 ? Array.Empty<NpcPosition>() : new NpcPosition[program.PointSlots];
            foreach (var v in program.Variables)
                if (v.Scope != NpcScope.Shared) Write(v.Index, v.Default);

            InitializeTree();
            _events = program.Events.Length == 0 ? Array.Empty<EventSlot>() : new EventSlot[NpcLimits.EventQueue];
        }

        public NpcWorld World { get; }

        public BrainProgram Program { get; }

        public string Id { get; }

        /// <summary>The id of the NPC in Loreman, when the game gave one.</summary>
        public Guid NpcId { get; set; }

        /// <summary>Whatever the game keeps with the instance: its body, its GameObject.</summary>
        public object UserData { get; set; }

        /// <summary>What moves the NPC. An instance needs no body at all: what moving means for one is up to the game's implementation.</summary>
        public IMovement Movement { get; set; }

        /// <summary>Seconds between the last two ticks.</summary>
        internal float DeltaTime { get; private set; }

        internal MoveHandle CurrentMove { get; set; }

        internal double NextRandom() => _random.NextDouble();

        // ── memory ──

        /// <summary>A parameter or a variable, by its name or path (<see cref="BrainProgram.FindVariable(string)"/>).</summary>
        public NpcValue Get(string variable) => Read(Index(variable));

        public NpcValue Get(NpcVar variable)
        {
            if (variable == null) throw new ArgumentNullException(nameof(variable));
            var index = Program.FindVariable(variable.Key);
            if (index >= 0) return Read(index);
            if (variable.Scope == NpcScope.Shared) return World.GetShared(variable);
            throw new ArgumentException("The brain “" + Program.Name + "” has no variable " + variable.Name + ".", nameof(variable));
        }

        /// <summary>Writes a parameter or a variable. A value of another type is refused (an Int fits a Float).</summary>
        public void Set(string variable, NpcValue value) => Write(Index(variable), value);

        public void Set(NpcVar variable, NpcValue value)
        {
            if (variable == null) throw new ArgumentNullException(nameof(variable));
            var index = Program.FindVariable(variable.Key);
            if (index >= 0) Write(index, value);
            else if (variable.Scope == NpcScope.Shared) World.SetShared(variable, value);
            else throw new ArgumentException("The brain “" + Program.Name + "” has no variable " + variable.Name + ".", nameof(variable));
        }

        /// <summary>Writes a variable by its key; a program that has no such variable (the build changed) is passed over.</summary>
        internal void SetKey(long key, NpcValue value)
        {
            var index = Program.FindVariable(key);
            if (index >= 0) Write(index, value);
        }

        private int Index(string variable)
        {
            var index = Program.FindVariable(variable);
            if (index < 0) throw new ArgumentException("The brain “" + Program.Name + "” has no variable " + variable + " (or several have the name: give the path).", nameof(variable));
            return index;
        }

        internal NpcValue Read(int variable)
        {
            var v = Program.Variables[variable];
            if (v.Scope == NpcScope.Shared) return World.ReadShared(_binding.Shared[variable]);
            switch (v.Storage)
            {
                case NpcStorage.Number: return new NpcValue(v.Type, _numbers[v.Slot], default, null, default);
                case NpcStorage.Reference: return new NpcValue(v.Type, 0, _references[v.Slot], null, default);
                case NpcStorage.Object: return new NpcValue(v.Type, 0, default, _objects[v.Slot], default);
                default: return new NpcValue(v.Type, 0, default, null, _points[v.Slot]);
            }
        }

        internal void Write(int variable, NpcValue value)
        {
            var v = Program.Variables[variable];
            value = NpcValueTypes.Convert(value, v.Type);
            if (v.Scope == NpcScope.Shared)
            {
                World.WriteShared(_binding.Shared[variable], value);
                return;
            }
            switch (v.Storage)
            {
                case NpcStorage.Number: _numbers[v.Slot] = value.Number; break;
                case NpcStorage.Reference: _references[v.Slot] = value.Reference; break;
                case NpcStorage.Object: _objects[v.Slot] = value.Target; break;
                default: _points[v.Slot] = value.Point; break;
            }
        }

        private void Add(int variable, NpcValue amount)
        {
            var v = Program.Variables[variable];
            var value = Read(variable);
            Write(variable, v.Type == NpcValueType.Int ? NpcValue.Int(unchecked(value.AsInt + amount.AsInt))
                : new NpcValue(v.Type, BitConverter.DoubleToInt64Bits(value.AsDouble + amount.AsDouble), default, null, default));
        }

        internal NpcValue Evaluate(NpcOperand operand, NpcValue[] eventFields)
        {
            switch (operand.Kind)
            {
                case NpcOperandKind.Constant: return Program.Constants[operand.Index];
                case NpcOperandKind.Variable: return Read(operand.Index);
                case NpcOperandKind.EventField: return eventFields == null ? default : eventFields[operand.Index];
                default: return default;
            }
        }

        // ── looking inside ──

        /// <summary>The state is active now (a suspended one is not). By name or path.</summary>
        public bool IsActive(string state) => IsActive(Program.FindState(state));

        public bool IsActive(int state) => state >= 0 && FindActive(0, state) >= 0;

        /// <summary>The state waits in the interrupt stack, or inside a state that does.</summary>
        public bool IsSuspended(string state)
        {
            var index = Program.FindState(state);
            if (index < 0) return false;
            for (var k = 0; k < _stackCount; k++)
                if (FindActive(_stack[k].Frame, index) >= 0) return true;
            return false;
        }

        /// <summary>The indices of the active states, outer before inner and branches in their order; the root is not listed.</summary>
        public void GetActiveStates(List<int> into)
        {
            if (into == null) throw new ArgumentNullException(nameof(into));
            into.Clear();
            if (_frames[0].Child >= 0) Collect(_frames[0].Child, into);
        }

        /// <summary>The active leaves, as paths: “Patrol/Walk”, or “Guard/Main/Walk | Guard/Side/Look” in a parallel. For people (it allocates).</summary>
        public string DescribeActive()
        {
            var list = new List<int>();
            GetActiveStates(list);
            var text = new StringBuilder();
            foreach (var state in list)
            {
                var found = FindActive(0, state);
                if (_frames[found].Child >= 0) continue;
                if (text.Length > 0) text.Append(" | ");
                text.Append(Program.States[state].Path);
            }
            return text.ToString();
        }

        /// <summary>How many interrupts wait for their “Resume”.</summary>
        public int InterruptDepth => _stackCount;

        /// <summary>Events that wait for a tick (or for their time to run out).</summary>
        public int PendingEvents => _eventCount;
    }

    /// <summary>SplitMix64: a small generator whose whole state is one number, so it can be saved.</summary>
    internal struct NpcRandom
    {
        public ulong State;

        public NpcRandom(ulong seed) { State = seed; }

        public static ulong Mix(ulong z)
        {
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }

        public double NextDouble()
        {
            State += 0x9E3779B97F4A7C15UL;
            return (Mix(State) >> 11) * (1.0 / (1UL << 53));
        }
    }
}
