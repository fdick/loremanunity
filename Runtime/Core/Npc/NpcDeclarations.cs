using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;

namespace Loreman.Npc
{
    /// <summary>
    /// Stable numbers and ids made from text. The keys of states, transitions and variables are what a save will hold, so they depend on ids only, never on the order of
    /// anything in a program (<c>KeyId</c> of Documentation~/BUILD_FORMAT.md).
    /// </summary>
    public static class NpcKeys
    {
        public static long KeyId(string key)
        {
            var hash = Hash(key);
            long id = 0;
            for (var i = 7; i >= 0; i--) id = (id << 8) | hash[i];
            id &= long.MaxValue;
            return id == 0 ? 1 : id;
        }

        /// <summary>The id of a declaration made in code: the same name gives the same id.</summary>
        public static Guid IdFromName(string kind, string name)
        {
            var hash = Hash("npc:" + kind + ":" + name);
            var bytes = new byte[16];
            Array.Copy(hash, bytes, 16);
            return new Guid(bytes);
        }

        private static byte[] Hash(string text)
        {
            using (var sha = SHA256.Create()) return sha.ComputeHash(Encoding.UTF8.GetBytes(text));
        }
    }

    /// <summary>A parameter of an action or query, or a field of an event.</summary>
    public sealed class NpcParam
    {
        /// <param name="name">The name of it.</param>
        /// <param name="type">The type of it.</param>
        public NpcParam(string name, NpcValueType type)
        {
            if (string.IsNullOrEmpty(name)) throw new ArgumentException("A parameter needs a name.", nameof(name));
            if (!NpcValueTypes.IsDefined(type)) throw new ArgumentException("Unknown type.", nameof(type));
            Name = name;
            Type = type;
        }

        /// <summary>A parameter that may be left out.</summary>
        public NpcParam(string name, NpcValueType type, NpcValue defaultValue) : this(name, type)
        {
            if (!defaultValue.IsNone && type != NpcValueType.None) defaultValue = NpcValueTypes.Convert(defaultValue, type);
            Default = defaultValue;
        }

        /// <summary>A parameter the build declares, with its id in Loreman (the code generator pins the name of its property to it).</summary>
        public NpcParam(string name, NpcValueType type, NpcValue defaultValue, Guid id) : this(name, type, defaultValue)
        {
            Id = id;
        }

        /// <summary>The id of the parameter in Loreman; empty for one made in code. It does not change when the parameter is renamed.</summary>
        public Guid Id { get; }

        public string Name { get; }

        public NpcValueType Type { get; }

        /// <summary>None when the parameter is required.</summary>
        public NpcValue Default { get; }

        public bool IsRequired => Default.IsNone;
    }

    /// <summary>An action the game implements (an <see cref="NpcAction"/>), as a brain knows it: its name, parameters and named outcomes.</summary>
    public sealed class NpcActionType
    {
        public NpcActionType(string name, NpcParam[] parameters = null, string[] outcomes = null, Guid? id = null, long signature = 0, Guid[] outcomeIds = null)
        {
            if (string.IsNullOrEmpty(name)) throw new ArgumentException("An action needs a name.", nameof(name));
            Name = name;
            Params = Copy(parameters);
            Outcomes = Copy(outcomes);
            OutcomeIds = Copy(outcomeIds);
            if (OutcomeIds.Count != 0 && OutcomeIds.Count != Outcomes.Count) throw new ArgumentException("Every outcome needs an id, or none.", nameof(outcomeIds));
            Id = id ?? NpcKeys.IdFromName("action", name);
            Signature = signature;
            if (Params.Count > NpcLimits.ActionParams) throw new ArgumentException("An action has at most " + NpcLimits.ActionParams + " parameters.");
            if (Outcomes.Count > NpcLimits.ActionOutcomes) throw new ArgumentException("An action has at most " + NpcLimits.ActionOutcomes + " outcomes.");
        }

        public Guid Id { get; }

        public string Name { get; }

        public IReadOnlyList<NpcParam> Params { get; }

        /// <summary>Names that refine success; <c>Finish</c> transitions are drawn from them.</summary>
        public IReadOnlyList<string> Outcomes { get; }

        /// <summary>The ids of the outcomes in Loreman, in the order of <see cref="Outcomes"/>; empty for an action made in code.</summary>
        public IReadOnlyList<Guid> OutcomeIds { get; }

        /// <summary>Changes when the shape of the parameters or outcomes changes. 0: not checked (a declaration made in code).</summary>
        public long Signature { get; }

        public int IndexOfOutcome(string name)
        {
            for (var i = 0; i < Outcomes.Count; i++)
                if (string.Equals(Outcomes[i], name, StringComparison.Ordinal)) return i;
            return -1;
        }

        public override string ToString() => Name;

        internal static IReadOnlyList<T> Copy<T>(T[] items) => items == null || items.Length == 0 ? Array.Empty<T>() : (T[])items.Clone();
    }

    /// <summary>A question to the game (an <see cref="INpcQuery"/>) that a condition may ask. It returns a value and has no side effects.</summary>
    public sealed class NpcQueryType
    {
        public NpcQueryType(string name, NpcValueType result, NpcParam[] parameters = null, Guid? id = null, long signature = 0)
        {
            if (string.IsNullOrEmpty(name)) throw new ArgumentException("A query needs a name.", nameof(name));
            if (result == NpcValueType.None || !NpcValueTypes.IsDefined(result)) throw new ArgumentException("A query returns a value.", nameof(result));
            Name = name;
            Result = result;
            Params = NpcActionType.Copy(parameters);
            Id = id ?? NpcKeys.IdFromName("query", name);
            Signature = signature;
            if (Params.Count > NpcLimits.ActionParams) throw new ArgumentException("A query has at most " + NpcLimits.ActionParams + " parameters.");
        }

        public Guid Id { get; }

        public string Name { get; }

        public NpcValueType Result { get; }

        public IReadOnlyList<NpcParam> Params { get; }

        /// <summary>Changes when the shape of the parameters or of the result changes. 0: not checked.</summary>
        public long Signature { get; }

        public override string ToString() => Name;
    }

    /// <summary>A message to an NPC with a typed payload. Two programs mean the same event when the id is the same.</summary>
    public sealed class NpcEventType
    {
        /// <param name="name">The name of the event.</param>
        /// <param name="fields">The payload.</param>
        /// <param name="keepFor">Seconds an event that no transition has taken stays in the queue. 0: it goes at the end of the tick that saw it.</param>
        /// <param name="id">The id in Loreman; made from the name when it is not given.</param>
        public NpcEventType(string name, NpcParam[] fields = null, float keepFor = 0, Guid? id = null, long signature = 0)
        {
            if (string.IsNullOrEmpty(name)) throw new ArgumentException("An event needs a name.", nameof(name));
            Name = name;
            Fields = NpcActionType.Copy(fields);
            KeepFor = Math.Max(0, keepFor);
            Id = id ?? NpcKeys.IdFromName("event", name);
            Signature = signature;
            if (Fields.Count > NpcLimits.EventFields) throw new ArgumentException("An event has at most " + NpcLimits.EventFields + " fields.");
            foreach (var field in Fields)
                if (field.Type == NpcValueType.None) throw new ArgumentException("A field of an event needs a type.", nameof(fields));
        }

        public Guid Id { get; }

        public string Name { get; }

        public IReadOnlyList<NpcParam> Fields { get; }

        public float KeepFor { get; }

        /// <summary>Changes when the shape of the fields changes. 0: not checked.</summary>
        public long Signature { get; }

        public int IndexOfField(string name)
        {
            for (var i = 0; i < Fields.Count; i++)
                if (string.Equals(Fields[i].Name, name, StringComparison.Ordinal)) return i;
            return -1;
        }

        public override string ToString() => Name;
    }

    /// <summary>
    /// An event with its payload, filled in and given to <see cref="NpcWorld.Send(NpcInstance, NpcEvent)"/>. Sending copies it, so one object may be kept and reused: sending then
    /// allocates nothing.
    /// </summary>
    public sealed class NpcEvent
    {
        internal readonly NpcValue[] Values;

        public NpcEvent(NpcEventType type)
        {
            Type = type ?? throw new ArgumentNullException(nameof(type));
            Values = type.Fields.Count == 0 ? Array.Empty<NpcValue>() : new NpcValue[type.Fields.Count];
            Reset();
        }

        public NpcEventType Type { get; }

        public NpcEvent Set(int field, NpcValue value)
        {
            Values[field] = NpcValueTypes.Convert(value, Type.Fields[field].Type);
            return this;
        }

        public NpcEvent Set(string field, NpcValue value)
        {
            var index = Type.IndexOfField(field);
            if (index < 0) throw new ArgumentException("The event " + Type.Name + " has no field " + field + ".", nameof(field));
            return Set(index, value);
        }

        public NpcValue Get(int field) => Values[field];

        /// <summary>Every field back to its default.</summary>
        public void Reset()
        {
            for (var i = 0; i < Values.Length; i++)
            {
                var field = Type.Fields[i];
                Values[i] = field.IsRequired ? NpcValue.Zero(field.Type) : field.Default;
            }
        }
    }

    /// <summary>The events the package knows by itself.</summary>
    public static class NpcBuiltinEvents
    {
        /// <summary>A quest changed its state: <c>quest</c>, <c>state</c> (the number of a <see cref="Loreman.Quests.QuestState"/>).</summary>
        public static readonly NpcEventType QuestChanged = new NpcEventType("QuestChanged", new[] { new NpcParam("quest", NpcValueType.Quest), new NpcParam("state", NpcValueType.Enum) });

        /// <summary>A dialogue is over: <c>dialogue</c>, <c>completed</c>.</summary>
        public static readonly NpcEventType DialogueEnded = new NpcEventType("DialogueEnded", new[] { new NpcParam("dialogue", NpcValueType.Dialogue), new NpcParam("completed", NpcValueType.Bool) });
    }
}
