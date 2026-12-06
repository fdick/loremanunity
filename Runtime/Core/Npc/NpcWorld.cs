using System;
using System.Collections.Generic;
using Loreman.Quests;

namespace Loreman.Npc
{
    /// <summary>What a new <see cref="NpcInstance"/> starts with. Everything may be left out.</summary>
    public sealed class NpcSpawn
    {
        internal readonly List<KeyValuePair<long, NpcValue>> ByKey = new List<KeyValuePair<long, NpcValue>>();
        internal readonly List<KeyValuePair<string, NpcValue>> ByName = new List<KeyValuePair<string, NpcValue>>();
        internal readonly List<KeyValuePair<NpcVar, NpcValue>> ByHandle = new List<KeyValuePair<NpcVar, NpcValue>>();

        /// <summary>The persistent id of the instance; “npc-1”, “npc-2”, ... when not given.</summary>
        public string Id { get; set; }

        /// <summary>The id of the NPC in Loreman, when the instance is one.</summary>
        public Guid NpcId { get; set; }

        /// <summary>The seed of its random numbers; made from the seed of the world and the order of spawning when not given.</summary>
        public ulong? Seed { get; set; }

        public IMovement Movement { get; set; }

        /// <summary>The class it is ticked in at first (<see cref="NpcInstance.TickClass"/>); null: Active. A <see cref="NpcSchedule.LodPolicy"/> may change it at once.</summary>
        public NpcTickClass? TickClass { get; set; }

        /// <summary>Whatever the game wants to find the instance's body by.</summary>
        public object UserData { get; set; }

        /// <summary>A value for a parameter or a variable before the brain starts. A local variable that is not kept is reset when its brain is entered.</summary>
        public NpcSpawn Set(string variable, NpcValue value)
        {
            ByName.Add(new KeyValuePair<string, NpcValue>(variable, value));
            return this;
        }

        public NpcSpawn Set(NpcVar variable, NpcValue value)
        {
            ByHandle.Add(new KeyValuePair<NpcVar, NpcValue>(variable, value));
            return this;
        }

        /// <summary>A value for a variable by its key (<see cref="BrainVariable.Key"/>): how the NPCs of a build give theirs. A key the program does not have is passed over.</summary>
        public NpcSpawn SetKey(long variableKey, NpcValue value)
        {
            ByKey.Add(new KeyValuePair<long, NpcValue>(variableKey, value));
            return this;
        }
    }

    /// <summary>
    /// The NPCs of a game: their instances, the memory they share and the clock. Plain C#, no scene objects: time comes from outside, so a test or a fast-forward needs no Unity.
    /// <code>
    /// var world = new NpcWorld(registry, log);
    /// var guard = world.Spawn(program);
    /// world.Update(time);                   // each frame
    /// world.Send(guard, new NpcEvent(alarm));
    /// </code>
    /// <para>
    /// Not thread safe: everything is called from one thread. <see cref="Update"/> ticks the instances that are due: with the defaults every instance is Active and is ticked on every update;
    /// see <see cref="Schedule"/> for Near, Far and Asleep, level of detail and the budget of a frame.
    /// </para>
    /// </summary>
    public sealed partial class NpcWorld
    {
        // one program as this world runs it: the classes found for its actions, the places of its shared variables
        internal sealed class Binding
        {
            public ActionPool[] Actions;
            public INpcQuery[] Queries;
            public int[] Shared;
            public bool WarnedCondition;
            public bool WarnedStack;
            public bool WarnedFailure;
        }

        internal sealed class ActionPool
        {
            public Func<NpcAction> Factory;
            public readonly Stack<NpcAction> Free = new Stack<NpcAction>();
        }

        private readonly NpcRegistry _registry;
        private readonly ulong _seed;
        private readonly List<NpcInstance> _instances = new List<NpcInstance>();
        private readonly Dictionary<BrainProgram, Binding> _bindings = new Dictionary<BrainProgram, Binding>();
        private readonly Dictionary<Guid, ActionPool> _pools = new Dictionary<Guid, ActionPool>();
        private readonly Dictionary<long, int> _sharedKeys = new Dictionary<long, int>();
        private readonly List<NpcValue> _shared = new List<NpcValue>();
        private readonly List<long> _sharedKeyOf = new List<long>();
        private readonly List<string> _sharedNames = new List<string>();
        private readonly Stack<NpcValue[]> _payloads = new Stack<NpcValue[]>();
        private ulong _spawned;
        private long _orderSequence;
        private bool _ticking;
        private bool _removed;

        // scratch of the instance being ticked: one is ticked at a time
        internal readonly bool[] ConditionStack = new bool[NpcLimits.ConditionNodes];
        internal readonly NpcValue[] EventFields = new NpcValue[NpcLimits.EventFields];
        internal readonly NpcValue[] SentFields = new NpcValue[NpcLimits.EventFields];

        public NpcWorld(NpcRegistry registry, INpcLog log, ulong seed = 0)
        {
            _registry = registry ?? throw new ArgumentNullException(nameof(registry));
            Log = log ?? throw new ArgumentNullException(nameof(log));
            _seed = seed;
            Schedule = new NpcSchedule();
            Schedule.PolicyGiven += () => _failedPolicy = null;
        }

        internal INpcLog Log { get; }

        /// <summary>What the quest actions call.</summary>
        public IQuestActions Quests { get; set; }

        /// <summary>What conditions on quests ask.</summary>
        public INpcQuestStates QuestStates { get; set; }

        public INpcInventory Inventory { get; set; }

        /// <summary>The time given to the last <see cref="Update"/> or <see cref="Tick"/>, in seconds.</summary>
        public double Now { get; private set; }

        /// <summary>The instances, in the order they were spawned.</summary>
        public IReadOnlyList<NpcInstance> Instances => _instances;

        /// <summary>Quest actions and quest conditions work on this journal.</summary>
        public void UseQuests(QuestJournal journal)
        {
            QuestStates = new NpcQuestJournalStates(journal);
            Quests = journal;
        }

        /// <summary>A new instance of a brain. It enters its start on its first tick, in the next update (also when it is Asleep: it has to be started to sleep).</summary>
        public NpcInstance Spawn(BrainProgram program, NpcSpawn spawn = null)
        {
            if (program == null) throw new ArgumentNullException(nameof(program));
            var binding = Bind(program);
            var number = ++_spawned;
            var seed = spawn?.Seed ?? NpcRandom.Mix(_seed + number * 0x9E3779B97F4A7C15UL);
            var instance = new NpcInstance(this, program, binding, spawn?.Id ?? "npc-" + number, seed);
            if (spawn != null)
            {
                instance.NpcId = spawn.NpcId;
                instance.Movement = spawn.Movement;
                instance.UserData = spawn.UserData;
                foreach (var pair in spawn.ByKey) instance.SetKey(pair.Key, pair.Value);
                foreach (var pair in spawn.ByName) instance.Set(pair.Key, pair.Value);
                foreach (var pair in spawn.ByHandle) instance.Set(pair.Key, pair.Value);
            }
            _instances.Add(instance);
            if (_debug) instance.RefreshObservation();
            Enroll(instance, ++_orderSequence, spawn?.TickClass ?? NpcTickClass.Active); // (the place in the order: apart from the number of the id and the seed, which a load leaves alone)
            if (_pending.Count > 0) RestorePending(instance); // a load kept a record for this id: it is given back now
            return instance;
        }

        /// <summary>Takes an instance away: its running actions are told they are aborted. During its own tick it happens when the tick is over.</summary>
        public bool Remove(NpcInstance instance)
        {
            if (instance == null || instance.World != this || instance.IsRemoved) return false;
            instance.Remove();
            Unenroll(instance);
            if (_breakpoints.Count > 0) DropBreakpointsOf(instance);
            if (_ticking) _removed = true;
            else _instances.Remove(instance);
            return true;
        }

        /// <summary>
        /// Ticks the instances that are due (see <see cref="Schedule"/>); each is ticked at most once. With every instance Active that is all of them, in the order they were spawned. Instances
        /// spawned while it runs are ticked from the next update on.
        /// </summary>
        /// <param name="now">The time of the game, in seconds; it never goes back.</param>
        public void Update(double now)
        {
            if (!Advance(now, out var effective)) return; // a paused world: its clock stands still (see Paused)
            Begin(effective);
            try
            {
                AskLod(Now);
                TickDue(Now);
            }
            finally
            {
                End();
            }
        }

        /// <summary>Ticks one instance now, whatever its class (a game that chooses which NPCs to tick, and how often). The time of the world moves to <paramref name="now"/>.</summary>
        public void Tick(NpcInstance instance, double now)
        {
            if (instance == null || instance.World != this) throw new ArgumentException("The instance is not of this world.", nameof(instance));
            if (instance.Paused) return; // held by a tool: nothing moves, not even the clock
            Begin(now - _shift);
            try
            {
                TickOne(instance);
            }
            finally
            {
                End();
            }
        }

        private void Begin(double now)
        {
            if (_ticking) throw new InvalidOperationException("Loreman: the world is being ticked already. An action cannot tick it.");
            if (double.IsNaN(now) || double.IsInfinity(now)) throw new ArgumentOutOfRangeException(nameof(now));
            if (now > Now) Now = now;
            _ticking = true;
        }

        private void End()
        {
            _ticking = false;
            FinishRound();
            if (!_removed) return;
            _removed = false;
            for (var i = _instances.Count - 1; i >= 0; i--)
                if (_instances[i].IsRemoved) _instances.RemoveAt(i);
        }

        public NpcInstance Find(string id)
        {
            foreach (var instance in _instances)
                if (!instance.IsRemoved && instance.Id == id) return instance;
            return null;
        }

        // ── events ──

        /// <summary>Puts an event into the queue of an instance, for its next tick. False when its brain does not listen to the event at all.</summary>
        public bool Send(NpcInstance instance, NpcEvent message)
        {
            if (instance == null || message == null || instance.World != this || instance.IsRemoved) return false;
            return instance.Enqueue(message.Type.Id, message.Values, message.Values.Length);
        }

        /// <summary>An event without a payload (the fields of the type, if it has any, take their defaults).</summary>
        public bool Send(NpcInstance instance, NpcEventType type)
        {
            if (instance == null || type == null || instance.World != this || instance.IsRemoved) return false;
            return instance.Enqueue(type.Id, null, 0);
        }

        /// <summary>A typed event of the generated code (<c>world.Send(npc, new PlayerTalksEvent(player))</c>): it writes its fields straight into the queue, nothing is allocated.</summary>
        public bool Send<TEvent>(NpcInstance instance, in TEvent message) where TEvent : struct, INpcEvent
        {
            if (instance == null || instance.World != this || instance.IsRemoved) return false;
            var fields = SentFields;
            var count = 0;
            try
            {
                count = message.Write(fields);
                return instance.Enqueue(message.EventId, fields, count);
            }
            finally
            {
                Array.Clear(fields, 0, Math.Max(count, 0)); // the scratch must not keep an object of the game alive
            }
        }

        /// <summary>A typed event to every instance the filter lets through. Returns how many took it.</summary>
        public int Broadcast<TEvent>(in TEvent message, Func<NpcInstance, bool> filter = null) where TEvent : struct, INpcEvent
        {
            var sent = 0;
            for (var i = 0; i < _instances.Count; i++)
                if ((filter == null || filter(_instances[i])) && Send(_instances[i], in message)) sent++;
            return sent;
        }

        /// <summary>Sends an event to every instance the filter lets through (which NPCs hear it is the business of the game). Returns how many took it.</summary>
        public int Broadcast(NpcEvent message, Func<NpcInstance, bool> filter = null)
        {
            if (message == null) throw new ArgumentNullException(nameof(message));
            var sent = 0;
            for (var i = 0; i < _instances.Count; i++)
                if ((filter == null || filter(_instances[i])) && Send(_instances[i], message)) sent++;
            return sent;
        }

        internal NpcValue[] RentPayload() => _payloads.Count > 0 ? _payloads.Pop() : new NpcValue[NpcLimits.EventFields];

        internal void ReturnPayload(NpcValue[] payload)
        {
            if (payload == null) return;
            Array.Clear(payload, 0, payload.Length); // a payload must not keep an object of the game alive
            _payloads.Push(payload);
        }

        // ── shared memory ──

        /// <summary>A shared variable; <c>default</c> when no brain spawned here has it and it was never set.</summary>
        public NpcValue GetShared(NpcVar variable)
        {
            if (variable == null) throw new ArgumentNullException(nameof(variable));
            return _sharedKeys.TryGetValue(variable.Key, out var slot) ? _shared[slot] : default;
        }

        public void SetShared(NpcVar variable, NpcValue value)
        {
            if (variable == null || variable.Scope != NpcScope.Shared) throw new ArgumentException("That is no shared variable.", nameof(variable));
            var slot = SharedSlot(variable.Key, variable.Name, variable.Default);
            _shared[slot] = NpcValueTypes.Convert(value, _shared[slot].Type);
        }

        /// <summary>A shared variable by its key (<see cref="NpcVarKey{T}"/>); false when no brain spawned here has it.</summary>
        internal bool TryGetSharedValue(long key, out NpcValue value)
        {
            if (_sharedKeys.TryGetValue(key, out var slot))
            {
                value = _shared[slot];
                return true;
            }
            value = default;
            return false;
        }

        internal bool TrySetSharedValue(long key, NpcValue value)
        {
            if (!_sharedKeys.TryGetValue(key, out var slot)) return false;
            _shared[slot] = NpcValueTypes.Convert(value, _shared[slot].Type);
            return true;
        }

        internal NpcValue ReadShared(int slot) => _shared[slot];

        internal void WriteShared(int slot, NpcValue value) => _shared[slot] = value;

        private int SharedSlot(long key, string name, NpcValue initial)
        {
            if (_sharedKeys.TryGetValue(key, out var slot))
            {
                if (_shared[slot].Type != initial.Type) throw new InvalidOperationException("Loreman: the shared variable “" + name + "” is " + _shared[slot].Type + " in one brain and " + initial.Type + " in another.");
                return slot;
            }
            _sharedKeys[key] = _shared.Count;
            _shared.Add(initial);
            _sharedKeyOf.Add(key);
            _sharedNames.Add(name);
            if (_pendingShared.Count > 0) TakePendingShared(key, _shared.Count - 1); // a load kept a value for a variable no brain had yet
            return _shared.Count - 1;
        }

        // ── programs ──

        private Binding Bind(BrainProgram program)
        {
            if (_bindings.TryGetValue(program, out var binding)) return binding;

            var shared = new int[program.Variables.Length];
            foreach (var v in program.Variables) shared[v.Index] = v.Scope == NpcScope.Shared ? SharedSlot(v.Key, v.Name, v.Default) : -1;

            binding = new Binding { Shared = shared, Actions = new ActionPool[program.Actions.Length], Queries = new INpcQuery[program.Queries.Length] };
            for (var i = 0; i < program.Actions.Length; i++)
            {
                var type = program.Actions[i];
                if (!_registry.TryGetAction(type.Id, out var entry))
                {
                    if (!_registry.WasReported(type.Id))
                        Log.Error("Loreman: the brain “" + program.Name + "” uses the action " + type.Name + ", and no class is registered for it. Its states will fail.", null);
                }
                else if (type.Signature != 0 && entry.Type.Signature != type.Signature)
                    Log.Error("Loreman: the class of the action " + type.Name + " was made for another shape of it than the brain “" + program.Name + "” has. Its states will fail.", null);
                else
                {
                    if (!_pools.TryGetValue(type.Id, out var pool)) _pools[type.Id] = pool = new ActionPool { Factory = entry.Factory };
                    binding.Actions[i] = pool;
                }
            }
            for (var i = 0; i < program.Queries.Length; i++)
            {
                binding.Queries[i] = _registry.FindQuery(program.Queries[i].Id);
                if (binding.Queries[i] == null && !_registry.WasReported(program.Queries[i].Id))
                    Log.Error("Loreman: the brain “" + program.Name + "” asks " + program.Queries[i].Name + ", and nobody is registered to answer. Its conditions will be false.", null);
            }
            _bindings[program] = binding;
            return binding;
        }
    }
}
