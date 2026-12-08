using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Loreman.Dialogues;

namespace Loreman.Npc
{
    /// <summary>How often an NPC is ticked (<see cref="NpcInstance.TickClass"/>, <see cref="NpcWorld.Schedule"/>); what Loreman's <c>tickClass</c> of an NPC says is its default.</summary>
    public enum NpcTickClass : byte
    {
        /// <summary>Every update.</summary>
        Active = 0,

        /// <summary>5 times a second by default.</summary>
        Near = 1,

        /// <summary>Once in 2 seconds by default.</summary>
        Far = 2,

        /// <summary>Not at all: an event, a timer or a change of class wakes it.</summary>
        Asleep = 3,
    }

    /// <summary>A place or object of the scene that Loreman names: the scene binds an object to it, an action that goes to a marker is given its id.</summary>
    public sealed class NpcMarkerDeclaration
    {
        internal NpcMarkerDeclaration(Guid id, string name)
        {
            Id = id;
            Name = name;
        }

        public Guid Id { get; }

        public string Name { get; }

        public override string ToString() => Name;
    }

    /// <summary>A variable of the whole world that Loreman declares. Its <see cref="Key"/> is the key of the variable in every program that reads it.</summary>
    public sealed class NpcSharedDeclaration
    {
        internal NpcSharedDeclaration(Guid id, long key, string name, NpcValueType type, NpcValue initial)
        {
            Id = id;
            Key = key;
            Name = name;
            Type = type;
            Default = initial;
        }

        public Guid Id { get; }

        public long Key { get; }

        public string Name { get; }

        public NpcValueType Type { get; }

        public NpcValue Default { get; }

        public override string ToString() => Name + " : " + Type;
    }

    /// <summary>A value an NPC gives to one of the variables of its program, named by the key of the variable (<see cref="BrainVariable.Key"/>).</summary>
    public readonly struct NpcValueSetting
    {
        public NpcValueSetting(long key, NpcValue value)
        {
            Key = key;
            Value = value;
        }

        public long Key { get; }

        public NpcValue Value { get; }
    }

    /// <summary>
    /// An NPC of Loreman as a build holds it: who it is, the program it runs (one program is shared by every NPC whose brain comes out the same) and the values it gives to the parameters and
    /// the memory of that program. What it says is in the string table of the build (<c>texts/{language}/npc.bin</c>), by <see cref="Name"/> and the other keys.
    /// </summary>
    public sealed class NpcDefinition
    {
        internal NpcDefinition(
            Guid id, TextKey name, TextKey description, Guid speakerId, TextKey speakerName, BrainProgram program, bool isTemplate, NpcTickClass? tickClass, IReadOnlyList<NpcValueSetting> values)
        {
            Id = id;
            Name = name;
            Description = description;
            SpeakerId = speakerId;
            SpeakerName = speakerName;
            Program = program;
            IsTemplate = isTemplate;
            TickClass = tickClass;
            Values = values;
        }

        /// <summary>The id of the NPC in Loreman (<see cref="NpcSpawn.NpcId"/>).</summary>
        public Guid Id { get; }

        public TextKey Name { get; }

        public TextKey Description { get; }

        /// <summary>The speaker of the NPC, or empty. The name of the speaker is <see cref="SpeakerName"/> in the table of the NPCs (it is not among the speakers of the dialogues).</summary>
        public Guid SpeakerId { get; }

        public TextKey SpeakerName { get; }

        public BrainProgram Program { get; }

        /// <summary>A profile to inherit from; there may be no one in the game who is it.</summary>
        public bool IsTemplate { get; }

        /// <summary>What the NPC (or its bases) names, or null: the game's default.</summary>
        public NpcTickClass? TickClass { get; }

        /// <summary>The values that differ from the defaults of the program (the NPC and its bases gave them), by the key of the variable.</summary>
        public IReadOnlyList<NpcValueSetting> Values { get; }

        /// <summary>What a new instance starts with: its id and values. Add to it (a movement, an id of the instance, more values) before <see cref="NpcWorld.Spawn"/>.</summary>
        public NpcSpawn NewSpawn()
        {
            var spawn = new NpcSpawn { NpcId = Id };
            foreach (var value in Values) spawn.SetKey(value.Key, value.Value);
            return spawn;
        }

        /// <summary>
        /// The markers (their ids) the NPC is sent to or is given: its marker parameters and memory with the values this NPC gives them, and the markers named in its brain. What a scene has
        /// to have a place for. Made anew on each call.
        /// </summary>
        /// <param name="overrides">Values an instance gives to variables (by key) instead of the ones of the NPC, or null.</param>
        public IReadOnlyList<Guid> FindMarkers(IReadOnlyDictionary<long, NpcValue> overrides = null)
        {
            var found = new List<Guid>();
            foreach (var variable in Program.Variables)
            {
                if (variable.Type != NpcValueType.Marker) continue;
                var value = variable.Default;
                foreach (var setting in Values)
                    if (setting.Key == variable.Key) value = setting.Value;
                if (overrides != null && overrides.TryGetValue(variable.Key, out var given)) value = given;
                if (value.AsId != Guid.Empty && !found.Contains(value.AsId)) found.Add(value.AsId);
            }
            foreach (var constant in Program.Constants)
                if (constant.Type == NpcValueType.Marker && constant.AsId != Guid.Empty && !found.Contains(constant.AsId)) found.Add(constant.AsId);
            return found;
        }

        /// <summary>A new instance of the NPC in the world.</summary>
        public NpcInstance Spawn(NpcWorld world) => (world ?? throw new ArgumentNullException(nameof(world))).Spawn(Program, NewSpawn());

        public override string ToString() => Program.Name + " " + Id.ToString("D");
    }

    /// <summary>
    /// What <c>npc/npc.bin</c> of a build holds: the declarations (what the game implements: its actions, queries, events and markers), the programs and the NPCs that run them. Made by
    /// <see cref="NpcBuildReader"/>.
    /// </summary>
    public sealed class NpcBuildData
    {
        private readonly Dictionary<Guid, NpcActionType> _actions = new Dictionary<Guid, NpcActionType>();
        private readonly Dictionary<Guid, NpcQueryType> _queries = new Dictionary<Guid, NpcQueryType>();
        private readonly Dictionary<Guid, NpcEventType> _events = new Dictionary<Guid, NpcEventType>();

        internal NpcBuildData(
            IReadOnlyList<NpcActionType> actions, IReadOnlyList<NpcQueryType> queries, IReadOnlyList<NpcEventType> events, IReadOnlyList<NpcMarkerDeclaration> markers,
            IReadOnlyList<NpcSharedDeclaration> shared, IReadOnlyList<BrainProgram> programs, IReadOnlyList<NpcDefinition> npcs)
        {
            Actions = actions;
            Queries = queries;
            Events = events;
            Markers = markers;
            Shared = shared;
            Programs = programs;
            Npcs = npcs;
            foreach (var a in actions) _actions[a.Id] = a;
            foreach (var q in queries) _queries[q.Id] = q;
            foreach (var e in events) _events[e.Id] = e;
        }

        /// <summary>The actions of the project, in the order of their ids. Built-in actions are not among them.</summary>
        public IReadOnlyList<NpcActionType> Actions { get; }

        public IReadOnlyList<NpcQueryType> Queries { get; }

        public IReadOnlyList<NpcEventType> Events { get; }

        public IReadOnlyList<NpcMarkerDeclaration> Markers { get; }

        public IReadOnlyList<NpcSharedDeclaration> Shared { get; }

        public IReadOnlyList<BrainProgram> Programs { get; }

        public IReadOnlyList<NpcDefinition> Npcs { get; }

        public NpcActionType FindAction(Guid id) => _actions.TryGetValue(id, out var action) ? action : null;

        public NpcActionType FindAction(string name) => Find(Actions, name, a => a.Name);

        public NpcQueryType FindQuery(Guid id) => _queries.TryGetValue(id, out var query) ? query : null;

        public NpcQueryType FindQuery(string name) => Find(Queries, name, q => q.Name);

        public NpcEventType FindEvent(Guid id) => _events.TryGetValue(id, out var type) ? type : null;

        public NpcEventType FindEvent(string name) => Find(Events, name, e => e.Name);

        public NpcMarkerDeclaration FindMarker(string name) => Find(Markers, name, m => m.Name);

        /// <summary>The NPC with this id in Loreman, or null.</summary>
        public NpcDefinition FindNpc(Guid id)
        {
            foreach (var npc in Npcs)
                if (npc.Id == id) return npc;
            return null;
        }

        private static T Find<T>(IReadOnlyList<T> list, string name, Func<T, string> nameOf) where T : class
        {
            foreach (var item in list)
                if (string.Equals(nameOf(item), name, StringComparison.Ordinal)) return item;
            return null;
        }
    }

    /// <summary>
    /// Reads <c>npc/npc.bin</c> of a build into <see cref="NpcBuildData"/>: the programs are made through the same checks as one built in code, so a program that breaks a rule of the core is
    /// refused here, as damaged data. The layout is in Documentation~/BUILD_FORMAT.md. Every record is prefixed by its length, so fields a later version adds at the end of one are skipped.
    /// </summary>
    public static class NpcBuildReader
    {
        public const byte SupportedVersion = 1;

        private static readonly byte[] Magic = { (byte)'L', (byte)'N', (byte)'P', (byte)'C' };

        // The smallest a record can be: a damaged count cannot ask for a list longer than the data could hold.
        private const int MinRecordBytes = 2;

        /// <summary>Named exits of a sub-brain (Loreman's limit).</summary>
        private const int MaxExits = 8;

        private const byte NoTickClass = 255;
        private const byte TemplateFlag = 1;

        // The kinds of declarations (the numbers of Loreman's NpcDeclarationKind)
        private const byte KindAction = 0, KindQuery = 1, KindEvent = 2, KindMarker = 4;

        public static NpcBuildData Read(byte[] data)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            try
            {
                using (var stream = new MemoryStream(data, false))
                using (var reader = new BinaryReader(stream, Encoding.UTF8))
                {
                    var result = ReadAll(reader);
                    if (stream.Position != stream.Length) throw new DialogueFormatException("The NPC data has bytes left over.");
                    return result;
                }
            }
            catch (IOException e) // the end came too early, or the length of a string is nonsense
            {
                throw new DialogueFormatException("The NPC data ends too early or is damaged.", e);
            }
            catch (FormatException e)
            {
                throw new DialogueFormatException("The NPC data is damaged.", e);
            }
            catch (ArgumentException e) // a type, a name or a number the core does not take
            {
                throw new DialogueFormatException("The NPC data is damaged: " + e.Message, e);
            }
            catch (OverflowException e) // a number that is no int
            {
                throw new DialogueFormatException("The NPC data holds a number that is too big.", e);
            }
        }

        private static NpcBuildData ReadAll(BinaryReader r)
        {
            if (!BinaryFormat.ReadMagic(r, Magic)) throw new DialogueFormatException("This is not the catalog of the NPCs of a build.");
            var version = r.ReadByte();
            if (version < 1 || version > SupportedVersion)
                throw new DialogueFormatException($"The NPC data is of version {version}; this package reads version {SupportedVersion}. Update the package or build the project again.");

            var actions = new List<NpcActionType>();
            var queries = new List<NpcQueryType>();
            var events = new List<NpcEventType>();
            var markers = new List<NpcMarkerDeclaration>();
            var types = new Dictionary<Guid, NpcActionType>();
            var queryTypes = new Dictionary<Guid, NpcQueryType>();
            var eventTypes = new Dictionary<Guid, NpcEventType>();
            foreach (var action in Builtin.Actions) types[action.Id] = action;
            foreach (var type in Builtin.Events) eventTypes[type.Id] = type;

            foreach (var record in Records(r, "declarations"))
            {
                using (var d = record)
                {
                    var id = ReadGuid(d);
                    var kind = d.ReadByte();
                    var name = d.ReadString();
                    var signature = d.ReadInt64();
                    var parameters = new List<NpcParam>();
                    for (var n = Count(d, 19, "parameters"); n > 0; n--) parameters.Add(ReadParam(d));
                    var outcomes = new List<string>();
                    var outcomeIds = new List<Guid>();
                    for (var n = Count(d, 17, "outcomes"); n > 0; n--)
                    {
                        outcomeIds.Add(ReadGuid(d));
                        outcomes.Add(d.ReadString());
                    }
                    var result = (NpcValueType)d.ReadByte();
                    var keepFor = d.ReadSingle();
                    switch (kind)
                    {
                        case KindAction:
                            var action = new NpcActionType(name, parameters.ToArray(), outcomes.ToArray(), id, signature, outcomeIds.ToArray());
                            actions.Add(action);
                            types[id] = action;
                            break;
                        case KindQuery:
                            var query = new NpcQueryType(name, result, parameters.ToArray(), id, signature);
                            queries.Add(query);
                            queryTypes[id] = query;
                            break;
                        case KindEvent:
                            var type = new NpcEventType(name, parameters.ToArray(), keepFor, id, signature);
                            events.Add(type);
                            eventTypes[id] = type;
                            break;
                        case KindMarker:
                            markers.Add(new NpcMarkerDeclaration(id, name));
                            break;
                        default:
                            throw new DialogueFormatException("The NPC data declares something this package does not know (kind " + kind + ").");
                    }
                }
            }

            var shared = new List<NpcSharedDeclaration>();
            foreach (var record in Records(r, "shared variables"))
            {
                using (var s = record)
                {
                    var id = ReadGuid(s);
                    var key = s.ReadInt64();
                    var name = s.ReadString();
                    var type = (NpcValueType)s.ReadByte();
                    shared.Add(new NpcSharedDeclaration(id, key, name, type, ReadValue(s)));
                }
            }

            var programs = new List<BrainProgram>();
            foreach (var record in Records(r, "programs"))
            {
                using (var p = record) programs.Add(ReadProgram(p, types, queryTypes, eventTypes));
            }

            var npcs = new List<NpcDefinition>();
            foreach (var record in Records(r, "NPCs"))
            {
                using (var n = record)
                {
                    var id = ReadGuid(n);
                    var name = new TextKey(n.ReadInt64());
                    var description = new TextKey(n.ReadInt64());
                    var speaker = ReadGuid(n);
                    var speakerName = new TextKey(n.ReadInt64());
                    var program = BinaryFormat.ReadVarInt(n) - 1;
                    if (program < 0 || program >= programs.Count) throw new DialogueFormatException("An NPC of the NPC data runs a program that is not there.");
                    var flags = n.ReadByte();
                    var tick = n.ReadByte();
                    if (tick != NoTickClass && tick > (byte)NpcTickClass.Asleep) throw new DialogueFormatException("An NPC of the NPC data has an update rate this package does not know.");
                    var values = new NpcValueSetting[Count(n, 9, "values")];
                    for (var i = 0; i < values.Length; i++) values[i] = new NpcValueSetting(n.ReadInt64(), ReadValue(n));
                    // a value is for a variable the program has, of the type it has, that an instance may be given (not one of the world: the NPC does not own it)
                    foreach (var setting in values)
                    {
                        var index = programs[program].FindVariable(setting.Key);
                        if (index < 0 || programs[program].Variable(index).Scope == NpcScope.Shared || programs[program].Variable(index).Type != setting.Value.Type)
                            throw new DialogueFormatException("An NPC of the NPC data gives a value to a variable its program does not have, or of another type.");
                    }
                    // what is left was added by a later version
                    npcs.Add(new NpcDefinition(
                        id, name, description, speaker, speakerName, programs[program], (flags & TemplateFlag) != 0, tick == NoTickClass ? (NpcTickClass?)null : (NpcTickClass)tick, values));
                }
            }
            var seen = new HashSet<Guid>();
            foreach (var npc in npcs)
                if (!seen.Add(npc.Id)) throw new DialogueFormatException("An NPC appears twice in the NPC data.");
            return new NpcBuildData(actions, queries, events, markers, shared, programs, npcs);
        }

        // ── the pieces ──

        /// <summary>The bytes that are left: what a count may ask for is bounded by them, not by the size of the whole file.</summary>
        private static long Remaining(BinaryReader r) => r.BaseStream.Length - r.BaseStream.Position;

        private static int Count(BinaryReader r, int minBytes, string what)
        {
            var count = BinaryFormat.ReadVarInt(r);
            if (count < 0 || count > Remaining(r) / minBytes) throw new DialogueFormatException("The NPC data says it has more " + what + " than it can hold.");
            return count;
        }

        private static Guid ReadGuid(BinaryReader r)
        {
            var bytes = r.ReadBytes(16);
            if (bytes.Length != 16) throw new DialogueFormatException("The NPC data ends too early.");
            return new Guid(bytes);
        }

        /// <summary>A count and then that many records, each with its length; the reader of a record reads the fields it knows and what comes after them is left unread.</summary>
        private static List<BinaryReader> Records(BinaryReader r, string what)
        {
            var count = Count(r, MinRecordBytes, what);
            var list = new List<BinaryReader>(count);
            for (var i = 0; i < count; i++)
            {
                var size = BinaryFormat.ReadVarInt(r);
                if (size < 0 || size > Remaining(r)) throw new DialogueFormatException("A record of the NPC data is longer than the data.");
                var bytes = r.ReadBytes(size);
                if (bytes.Length != size) throw new DialogueFormatException("The NPC data ends too early.");
                list.Add(new BinaryReader(new MemoryStream(bytes, false), Encoding.UTF8));
            }
            return list;
        }

        private static long ReadZigZag(BinaryReader r)
        {
            var zigzag = BinaryFormat.ReadVarULong(r);
            return (long)(zigzag >> 1) ^ -(long)(zigzag & 1);
        }

        private static NpcValue ReadValue(BinaryReader r)
        {
            var type = (NpcValueType)r.ReadByte();
            if (!NpcValueTypes.IsDefined(type)) throw new DialogueFormatException("The NPC data holds a value of a type this package does not know.");
            switch (type)
            {
                case NpcValueType.None: return default;
                case NpcValueType.Bool: return NpcValue.Bool(r.ReadByte() != 0);
                case NpcValueType.Int: return NpcValue.Int(checked((int)ReadZigZag(r)));
                case NpcValueType.Enum: return NpcValue.Enum(checked((int)ReadZigZag(r)));
                case NpcValueType.Float: return NpcValue.Float(r.ReadSingle());
                case NpcValueType.Duration: return NpcValue.Duration(r.ReadSingle());
                case NpcValueType.Text: return NpcValue.Text(r.ReadString());
                case NpcValueType.Line: return NpcValue.Line(new TextKey(r.ReadInt64()));
                case NpcValueType.Entity:
                case NpcValueType.Position: return NpcValue.Zero(type);
                default: return NpcValue.Ref(type, ReadGuid(r));
            }
        }

        private static NpcParam ReadParam(BinaryReader r)
        {
            var id = ReadGuid(r); // (the code generator pins the name of the property of a parameter to it)
            var name = r.ReadString();
            var type = (NpcValueType)r.ReadByte();
            return r.ReadByte() == 1 ? new NpcParam(name, type, ReadValue(r), id) : new NpcParam(name, type, default, id);
        }

        private static NpcRange ReadRange(BinaryReader r) => new NpcRange(BinaryFormat.ReadVarInt(r), BinaryFormat.ReadVarInt(r));

        private static NpcOperand ReadOperand(BinaryReader r)
        {
            var kind = r.ReadByte();
            if (kind > (byte)NpcOperandKind.EventField) throw new DialogueFormatException("The NPC data holds an operand this package does not know.");
            return new NpcOperand((NpcOperandKind)kind, BinaryFormat.ReadVarInt(r));
        }

        private static int Ref(BinaryReader r) => BinaryFormat.ReadVarInt(r) - 1;

        // ── a program ──

        private static BrainProgram ReadProgram(
            BinaryReader r, Dictionary<Guid, NpcActionType> actionTypes, Dictionary<Guid, NpcQueryType> queryTypes, Dictionary<Guid, NpcEventType> eventTypes)
        {
            r.ReadInt64(); // (the key of a program is for the tools that look at the file: the game finds a program by the NPC that runs it)
            var data = new BrainData { Name = r.ReadString() };

            var states = new List<BrainState>();
            foreach (var record in Records(r, "states"))
            {
                using (var s = record) states.Add(ReadState(s, states, data.Name));
            }
            data.States = states.ToArray();

            var transitions = new List<BrainTransition>();
            foreach (var record in Records(r, "transitions"))
            {
                using (var t = record) transitions.Add(ReadTransition(t));
            }
            data.Transitions = transitions.ToArray();

            var conditions = new NpcConditionOp[Count(r, 8, "conditions")];
            for (var i = 0; i < conditions.Length; i++)
            {
                var op = new NpcConditionOp { Kind = (NpcConditionKind)r.ReadByte(), Compare = (NpcCompare)r.ReadByte(), A = ReadOperand(r), B = ReadOperand(r) };
                op.Value = checked((int)ReadZigZag(r));
                op.Args = ReadRange(r);
                conditions[i] = op;
            }
            data.Conditions = conditions;

            var operands = new NpcOperand[Count(r, 2, "operands")];
            for (var i = 0; i < operands.Length; i++) operands[i] = ReadOperand(r);
            data.Operands = operands;

            var constants = new NpcValue[Count(r, 1, "constants")];
            for (var i = 0; i < constants.Length; i++) constants[i] = ReadValue(r);
            data.Constants = constants;

            var effects = new NpcEffect[Count(r, 4, "effects")];
            for (var i = 0; i < effects.Length; i++) effects[i] = new NpcEffect((NpcEffectKind)r.ReadByte(), BinaryFormat.ReadVarInt(r), ReadOperand(r));
            data.Effects = effects;

            data.Actions = Declared(r, actionTypes, "action");
            data.Queries = Declared(r, queryTypes, "query");
            data.Events = Declared(r, eventTypes, "event");

            var variables = new BrainVariable[Count(r, 12, "variables")];
            for (var i = 0; i < variables.Length; i++)
            {
                variables[i] = new BrainVariable
                {
                    Key = r.ReadInt64(), Name = r.ReadString(), Type = (NpcValueType)r.ReadByte(), Scope = (NpcScope)r.ReadByte(), Default = ReadValue(r), Keep = r.ReadByte() != 0,
                    Owner = BinaryFormat.ReadVarInt(r),
                };
            }
            data.Variables = variables;

            // the names of the paths of states: the names from the first level down, joined by “/” (children come after their parents)
            for (var i = 1; i < data.States.Length; i++)
            {
                var s = data.States[i];
                var parent = s.Parent;
                s.Path = parent <= 0 || parent >= i ? s.Name : data.States[parent].Path + "/" + s.Name;
            }

            try
            {
                return new BrainProgram(data);
            }
            catch (BrainProgramException e)
            {
                throw new DialogueFormatException("The program “" + data.Name + "” of the NPC data breaks a rule of the NPC core: " + string.Join(" ", e.Problems), e);
            }
        }

        private static T[] Declared<T>(BinaryReader r, Dictionary<Guid, T> known, string what) where T : class
        {
            var list = new T[Count(r, 16, what + "s")];
            for (var i = 0; i < list.Length; i++)
            {
                var id = ReadGuid(r);
                if (!known.TryGetValue(id, out var declared)) throw new DialogueFormatException("A program of the NPC data uses an " + what + " the NPC data does not declare (" + id.ToString("D") + ").");
                list[i] = declared;
            }
            return list;
        }

        private static BrainState ReadState(BinaryReader r, List<BrainState> before, string brain)
        {
            var index = before.Count;
            var state = new BrainState { Index = index, Key = r.ReadInt64() };
            var kind = r.ReadByte();
            if (kind > (byte)NpcStateKind.Exit) throw new DialogueFormatException("The program “" + brain + "” holds a state of a kind this package does not know.");
            state.Kind = (NpcStateKind)kind;
            state.Parent = Ref(r);
            state.FirstChild = BinaryFormat.ReadVarInt(r);
            state.ChildCount = BinaryFormat.ReadVarInt(r);
            state.StartChild = Ref(r);
            state.ActionIndex = Ref(r);
            state.Args = ReadRange(r);
            state.Locals = ReadRange(r);
            state.Globals = ReadRange(r);
            state.Finishes = ReadRange(r);
            state.Flags = (NpcStateFlags)r.ReadByte();
            state.ExitStatus = r.ReadByte() == 1 ? NpcStatus.Failure : NpcStatus.Success;
            state.ExitIndex = Ref(r);
            state.Name = r.ReadString();
            var exitCount = BinaryFormat.ReadVarInt(r);
            if (exitCount < 0 || exitCount > MaxExits) throw new DialogueFormatException("A state of the NPC data has more exits than a sub-brain may have.");
            var exits = new string[exitCount];
            for (var i = 0; i < exits.Length; i++) exits[i] = r.ReadString();
            state.Exits = exits;
            return state;
        }

        private static BrainTransition ReadTransition(BinaryReader r)
        {
            var transition = new BrainTransition { Key = r.ReadInt64() };
            var kind = r.ReadByte();
            if (kind > (byte)NpcTransitionKind.Finish) throw new DialogueFormatException("The NPC data holds a transition of a kind this package does not know.");
            transition.Kind = (NpcTransitionKind)kind;
            transition.Level = BinaryFormat.ReadVarInt(r);
            transition.From = Ref(r);
            transition.To = Ref(r);
            transition.EventIndex = Ref(r);
            transition.Condition = ReadRange(r);
            transition.Effects = ReadRange(r);
            transition.Priority = checked((int)ReadZigZag(r));
            transition.Cooldown = r.ReadSingle();
            transition.CooldownFrom = (NpcCooldownFrom)r.ReadByte();
            transition.MaxFires = BinaryFormat.ReadVarInt(r);
            transition.FiresScope = (NpcFiresScope)r.ReadByte();
            transition.Flags = (NpcTransitionFlags)r.ReadByte();
            transition.On = (NpcFinishOn)r.ReadByte();
            transition.OnIndex = BinaryFormat.ReadVarInt(r);
            return transition;
        }

        /// <summary>The declarations every build has without declaring them: the built-in actions and events, which a program names by their ids.</summary>
        private static class Builtin
        {
            public static readonly NpcActionType[] Actions =
            {
                NpcBuiltins.Wait, NpcBuiltins.SetMemory, NpcBuiltins.SendEvent, NpcBuiltins.MoveTo, NpcBuiltins.StopMoving, NpcBuiltins.StartChain, NpcBuiltins.StartQuest,
                NpcBuiltins.CompleteQuest, NpcBuiltins.FailQuest, NpcBuiltins.GiveItem, NpcBuiltins.TakeItem,
            };

            public static readonly NpcEventType[] Events = { NpcBuiltinEvents.QuestChanged, NpcBuiltinEvents.DialogueEnded };
        }
    }
}
