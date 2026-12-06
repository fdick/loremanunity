using System;
using System.Collections.Generic;
using Loreman.Npc;

namespace Loreman.Dialogues.Tests
{
    /// <summary>
    /// A world for the tests of saving, with a clock of its own. The action <c>Saver</c> writes down what happens to it: <c>+A</c> entered, <c>+A!</c> entered by a load, <c>A#3</c> its third tick,
    /// <c>-A</c> left after it finished, <c>xA</c> aborted, <c>~A</c> suspended, <c>^A</c> resumed, <c>load A 3</c> it was given its data. It saves the number of its ticks, a tag and, when told to, an object.
    /// </summary>
    internal sealed class SaveWorld : INpcLog
    {
        public static readonly Guid SaverId = new Guid("5a5a0000-0000-4000-8000-000000000001");
        public static readonly Guid OtherId = new Guid("5a5a0000-0000-4000-8000-000000000002");

        public static readonly NpcParam[] NameParam = { new NpcParam("name", NpcValueType.Text) };

        /// <summary>The action the tests use: a name for an argument.</summary>
        public static readonly NpcActionType Saver = new NpcActionType("Saver", NameParam, null, SaverId, 1);

        /// <summary>The same declaration after its parameters changed: the same id, another signature.</summary>
        public static readonly NpcActionType SaverV2 = new NpcActionType("Saver", NameParam, null, SaverId, 2);

        /// <summary>Another action, for a state that came to do something else.</summary>
        public static readonly NpcActionType Other = new NpcActionType("Other", NameParam, null, OtherId, 1);

        public readonly List<string> Journal = new List<string>();
        public readonly List<string> Problems = new List<string>();

        /// <summary>After how many ticks a saver of a name succeeds; one that is not here never does.</summary>
        public readonly Dictionary<string, int> FinishAfter = new Dictionary<string, int>();

        /// <summary>What a saver saves next to its ticks, or null.</summary>
        public object Entity;

        /// <summary>What a saver writes in addition, to test the limits of the data of an action.</summary>
        public int ExtraBytes;

        public NpcWorld World { get; }

        public double Now { get; private set; }

        public SaveWorld(params NpcActionType[] actions)
        {
            var registry = new NpcRegistry();
            foreach (var type in actions.Length == 0 ? new[] { Saver } : actions) registry.Register(type, () => new SaverAction(this));
            World = new NpcWorld(registry, this, 1);
        }

        public NpcInstance Spawn(BrainProgram program, string id, NpcTickClass tickClass = NpcTickClass.Active, Guid npc = default, ulong seed = 7)
        {
            return World.Spawn(program, new NpcSpawn { Id = id, TickClass = tickClass, NpcId = npc, Seed = seed });
        }

        public void Tick(double seconds = 1)
        {
            Now += seconds;
            World.Update(Now);
        }

        public string Take()
        {
            var text = string.Join(" ", Journal);
            Journal.Clear();
            return text;
        }

        public bool Said(string part)
        {
            foreach (var problem in Problems)
                if (problem.Contains(part)) return true;
            return false;
        }

        void INpcLog.Warning(string message) => Problems.Add(message);

        void INpcLog.Error(string message, Exception exception) => Problems.Add(message + (exception == null ? string.Empty : " " + exception.Message));

        private sealed class SaverAction : NpcAction
        {
            private readonly SaveWorld _world;
            private string _name;
            private int _ticks;

            public SaverAction(SaveWorld world) { _world = world; }

            public override NpcStatus OnEnter(NpcContext ctx)
            {
                _name = Args.Text(0);
                _ticks = 0;
                _world.Journal.Add("+" + _name + (ctx.IsRestore ? "!" : string.Empty));
                return NpcStatus.Running;
            }

            public override NpcStatus OnTick(NpcContext ctx, float dt)
            {
                _ticks++;
                _world.Journal.Add(_name + "#" + _ticks);
                return _world.FinishAfter.TryGetValue(_name, out var limit) && _ticks >= limit ? NpcStatus.Success : NpcStatus.Running;
            }

            public override void OnExit(NpcContext ctx, NpcExitReason reason) => _world.Journal.Add((reason == NpcExitReason.Finished ? "-" : "x") + _name);

            public override void OnSuspend(NpcContext ctx) => _world.Journal.Add("~" + _name);

            public override void OnResume(NpcContext ctx) => _world.Journal.Add("^" + _name);

            public override void Save(INpcStateWriter writer)
            {
                writer.Write(_ticks);
                writer.Write("tag-" + _name);
                if (_world.Entity != null) writer.Write(NpcValue.Entity(_world.Entity));
                for (var i = 0; i < _world.ExtraBytes / 4; i++) writer.Write(i);
            }

            public override void Load(INpcStateReader reader)
            {
                var ticks = reader.TryReadInt(out var t) ? t : -1;
                var tag = reader.TryReadText(out var text) ? text : "?";
                if (_world.Entity != null && reader.TryRead(out var entity)) tag += entity.AsEntity == null ? "/no-object" : "/" + entity.AsEntity;
                if (ticks >= 0) _ticks = ticks;
                _world.Journal.Add("load " + _name + " " + ticks + " " + tag);
            }
        }
    }

    /// <summary>Objects of a game by ids, for the tests of entities in a save.</summary>
    internal sealed class SaveObjects : INpcEntityResolver
    {
        public readonly Dictionary<string, object> ById = new Dictionary<string, object>();
        public bool Throws;

        public bool TryGetId(object entity, out string id)
        {
            if (Throws) throw new InvalidOperationException("no ids today");
            foreach (var pair in ById)
            {
                if (!ReferenceEquals(pair.Value, entity)) continue;
                id = pair.Key;
                return true;
            }
            id = null;
            return false;
        }

        public object Resolve(string id)
        {
            if (Throws) throw new InvalidOperationException("no objects today");
            return ById.TryGetValue(id, out var found) ? found : null;
        }
    }
}
