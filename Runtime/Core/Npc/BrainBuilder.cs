using System;
using System.Collections.Generic;

namespace Loreman.Npc
{
    /// <summary>
    /// Builds a brain in code, into the same <see cref="BrainProgram"/> a build of Loreman holds.
    /// <code>
    /// var b = new BrainBuilder("Guard");
    /// var alarm = new NpcEventType("Alarm");
    /// var patrol = b.State("Patrol").MoveTo(NpcValue.Marker(gate));
    /// var rest = b.State("Rest").Wait(3f);
    /// var fight = b.State("Fight").Action(Fight);
    /// patrol.OnSuccess(rest);
    /// rest.OnSuccess(patrol);
    /// b.Any(fight).On(alarm);                    // from any state
    /// fight.OnFinished(patrol);
    /// BrainProgram program = b.Build();
    /// </code>
    /// <para>
    /// The first state added to a level is where it begins, unless it has transitions leading to it and another has none, or <see cref="NpcStateBuilder.Start"/> says otherwise.
    /// A sub-brain is a function that fills a <see cref="NpcStateBuilder.SubBrain"/> state: constants and variables of the caller are passed to it as arguments of the function.
    /// </para>
    /// <para>
    /// The id of a state is its name unless one is given; the ids of one brain must differ, and they make the keys a save will use. Renaming a state in code changes its key unless
    /// the id is given.
    /// </para>
    /// </summary>
    public sealed class BrainBuilder : NpcStateBuilder
    {
        internal readonly List<NpcVar> Declared = new List<NpcVar>();

        public BrainBuilder(string name) : base(name)
        {
            if (string.IsNullOrEmpty(name)) throw new ArgumentException("A brain needs a name.", nameof(name));
        }

        /// <summary>A parameter of the NPC: the brain reads it, the game gives it (<see cref="NpcSpawn.Set(NpcVar, NpcValue)"/>).</summary>
        public NpcVar Param(string name, NpcValue initial) => Declare(new NpcVar(name, NpcScope.Param, initial, false, this, "npc:var:/" + name));

        /// <summary>A variable of the instance. A sub-brain reaches it only when the handle is passed to it.</summary>
        public NpcVar Memory(string name, NpcValue initial) => Declare(new NpcVar(name, NpcScope.Npc, initial, false, this, "npc:var:/" + name));

        /// <summary>A variable of the whole world; brains that declare the same name share it.</summary>
        public NpcVar Shared(string name, NpcValue initial) => Declare(new NpcVar(name, NpcScope.Shared, initial, false, this, "npc:shared:" + name));

        private NpcVar Declare(NpcVar variable)
        {
            Declared.Add(variable);
            return variable;
        }

        /// <summary>Checks the brain and makes the program. Throws <see cref="BrainProgramException"/> with every problem it finds.</summary>
        public BrainProgram Build() => new BrainProgram(new BrainCompiler(this).Compile());
    }

    /// <summary>A state of a brain being built; a composite, a sub-brain, a branch and the brain itself are also levels that hold states.</summary>
    public class NpcStateBuilder
    {
        private static readonly NpcStateBuilder BackTarget = new NpcStateBuilder("Back");

        internal readonly List<NpcStateBuilder> Children = new List<NpcStateBuilder>();
        internal readonly List<NpcTransitionBuilder> Leaving = new List<NpcTransitionBuilder>();
        internal readonly List<NpcTransitionBuilder> FromAny = new List<NpcTransitionBuilder>();
        internal readonly List<NpcVar> Locals = new List<NpcVar>();
        internal readonly List<string> ExitNames = new List<string>();

        internal NpcStateBuilder Parent;
        internal NpcStateBuilder StartState;
        internal NpcStateKind Kind;
        internal NpcStateFlags Flags;
        internal NpcActionType ActionType;
        internal NpcArg[] Arguments = Array.Empty<NpcArg>();
        internal NpcEventType SentEvent;
        internal NpcStatus ExitStatus = NpcStatus.Success;
        internal string ExitName;
        private int _exits;

        internal NpcStateBuilder(string name)
        {
            Name = name;
            Id = name;
            Kind = NpcStateKind.Composite;
        }

        public string Name { get; }

        public string Id { get; private set; }

        /// <summary>“Resume” in Loreman: the target of a transition that ends an interrupt and restores what it put aside. Outside an interrupt it ends the level with success.</summary>
        public static NpcStateBuilder Back => BackTarget;

        private bool IsLevel => Kind == NpcStateKind.Composite || Kind == NpcStateKind.SubBrain;

        /// <summary>The brain this level belongs to: the nearest sub-brain, or the brain itself.</summary>
        internal NpcStateBuilder Brain => Parent == null || Kind == NpcStateKind.SubBrain ? this : Parent.Brain;

        /// <summary>The ids of the sub-brains around the states of a brain: what makes their keys differ from one occurrence to another.</summary>
        internal string Chain => Parent == null ? string.Empty : Kind == NpcStateKind.SubBrain ? Parent.Brain.Chain + "/" + Id : Parent.Brain.Chain;

        // ── states ──

        /// <summary>An action state; without an action (<see cref="Action"/>) it waits until a transition leaves it.</summary>
        public NpcStateBuilder State(string name, string id = null) => AddState(name, id, NpcStateKind.Action);

        public NpcStateBuilder Composite(string name, string id = null) => AddState(name, id, NpcStateKind.Composite);

        /// <summary>A parallel; add 2 to 4 <see cref="Branch"/>es, the main one first.</summary>
        public NpcStateBuilder Parallel(string name, string id = null) => AddState(name, id, NpcStateKind.Parallel);

        public NpcStateBuilder Branch(string name, string id = null)
        {
            if (Kind != NpcStateKind.Parallel) throw new InvalidOperationException("Only a parallel has branches.");
            return Add(new NpcStateBuilder(name) { Kind = NpcStateKind.Composite, Id = id ?? Id + "/" + name });
        }

        /// <summary>A sub-brain: a level with local variables and named exits of its own.</summary>
        public NpcStateBuilder SubBrain(string name, string id = null) => AddState(name, id, NpcStateKind.SubBrain);

        /// <summary>An end of the level with a named exit of the sub-brain it is in.</summary>
        public NpcStateBuilder Exit(string exitName, string id = null)
        {
            if (string.IsNullOrEmpty(exitName)) throw new ArgumentException("An exit needs a name.", nameof(exitName));
            var exit = AddExit(exitName, id);
            exit.ExitName = exitName;
            Brain.DeclareExit(exitName);
            return exit;
        }

        public NpcStateBuilder ExitSuccess(string name = "Success", string id = null) => AddExit(name, id);

        public NpcStateBuilder ExitFailure(string name = "Failure", string id = null)
        {
            var exit = AddExit(name, id);
            exit.ExitStatus = NpcStatus.Failure;
            return exit;
        }

        /// <summary>Names an exit of this sub-brain (<see cref="Exit"/> does it too); the order of declaring is the order of the exits.</summary>
        public NpcStateBuilder DeclareExit(string exitName)
        {
            if (!ExitNames.Contains(exitName)) ExitNames.Add(exitName);
            return this;
        }

        private NpcStateBuilder AddExit(string name, string id)
        {
            var brain = IsLevel ? Brain : throw new InvalidOperationException(Name + " cannot hold states.");
            return AddState(name, id ?? "exit:" + name + ":" + ++brain._exits, NpcStateKind.Exit);
        }

        private NpcStateBuilder AddState(string name, string id, NpcStateKind kind)
        {
            if (!IsLevel) throw new InvalidOperationException(Name + " cannot hold states" + (Kind == NpcStateKind.Parallel ? ": add a branch." : "."));
            return Add(new NpcStateBuilder(name) { Kind = kind, Id = id ?? name });
        }

        private NpcStateBuilder Add(NpcStateBuilder child)
        {
            child.Parent = this;
            Children.Add(child);
            return child;
        }

        /// <summary>Where this level begins.</summary>
        public NpcStateBuilder Start(NpcStateBuilder child)
        {
            if (child == null || child.Parent != this) throw new ArgumentException("A level starts with a state of its own.", nameof(child));
            StartState = child;
            return this;
        }

        /// <summary>A local variable of this brain or sub-brain; reset each time it is entered, unless <paramref name="keep"/>.</summary>
        public NpcVar Local(string name, NpcValue initial, bool keep = false)
        {
            if (Parent != null && Kind != NpcStateKind.SubBrain) throw new InvalidOperationException("Local variables belong to a brain or a sub-brain.");
            var variable = new NpcVar(name, NpcScope.Local, initial, keep, this, "npc:var:" + Chain + "/" + name);
            Locals.Add(variable);
            return variable;
        }

        // ── flags ──

        /// <summary>Until the state is finished, nothing leaves or suspends it except a forced transition.</summary>
        public NpcStateBuilder Uninterruptible()
        {
            Flags |= NpcStateFlags.Uninterruptible;
            return this;
        }

        /// <summary>“Remember step” in Loreman: a composite (a Group) that is left unfinished goes on with its last state next time.</summary>
        public NpcStateBuilder Resume()
        {
            Flags |= NpcStateFlags.Resume;
            return this;
        }

        // ── actions ──

        /// <summary>What the state does. Arguments are given by position; those left out at the end take their defaults.</summary>
        public NpcStateBuilder Action(NpcActionType type, params NpcArg[] arguments)
        {
            if (Kind != NpcStateKind.Action) throw new InvalidOperationException("Only an action state has an action: " + Name + ".");
            ActionType = type ?? throw new ArgumentNullException(nameof(type));
            Arguments = arguments == null ? Array.Empty<NpcArg>() : (NpcArg[])arguments.Clone();
            SentEvent = null;
            return this;
        }

        public NpcStateBuilder Wait(NpcArg seconds) => Action(NpcBuiltins.Wait, seconds);

        /// <summary>Moves to a marker, an object or a position.</summary>
        public NpcStateBuilder MoveTo(NpcArg target) => Action(NpcBuiltins.MoveTo, target);

        public NpcStateBuilder MoveTo(NpcArg target, NpcArg speed) => Action(NpcBuiltins.MoveTo, target, speed);

        public NpcStateBuilder StopMoving() => Action(NpcBuiltins.StopMoving);

        public NpcStateBuilder SetMemory(NpcVar variable, NpcArg value) => Action(NpcBuiltins.SetMemory, variable, value);

        /// <summary>Sends an event to the instance itself or to all others; fields are given by position.</summary>
        public NpcStateBuilder SendEvent(NpcEventType type, NpcSendTarget to, params NpcArg[] fields)
        {
            if (to != NpcSendTarget.Self && to != NpcSendTarget.Others) throw new ArgumentException("Give the NPC or the object: SendEventToNpc, SendEventTo.", nameof(to));
            return Sending(type, to, default(NpcValue), fields);
        }

        /// <summary>Sends an event to every instance of an NPC of Loreman.</summary>
        public NpcStateBuilder SendEventToNpc(NpcArg npc, NpcEventType type, params NpcArg[] fields) => Sending(type, NpcSendTarget.Profile, npc, fields);

        /// <summary>Sends an event to the instance behind an object (a variable of type Entity).</summary>
        public NpcStateBuilder SendEventTo(NpcArg entity, NpcEventType type, params NpcArg[] fields) => Sending(type, NpcSendTarget.Entity, entity, fields);

        private NpcStateBuilder Sending(NpcEventType type, NpcSendTarget to, NpcArg target, NpcArg[] fields)
        {
            if (type == null) throw new ArgumentNullException(nameof(type));
            var arguments = new NpcArg[2 + (fields?.Length ?? 0)];
            arguments[0] = NpcValue.Enum((int)to);
            arguments[1] = target;
            if (fields != null) Array.Copy(fields, 0, arguments, 2, fields.Length);
            Action(NpcBuiltins.SendEvent, arguments);
            SentEvent = type;
            return this;
        }

        public NpcStateBuilder StartChain(Guid chain) => Action(NpcBuiltins.StartChain, NpcValue.QuestChain(chain));
        public NpcStateBuilder StartQuest(Guid quest) => Action(NpcBuiltins.StartQuest, NpcValue.Quest(quest));
        public NpcStateBuilder CompleteQuest(Guid quest) => Action(NpcBuiltins.CompleteQuest, NpcValue.Quest(quest));
        public NpcStateBuilder FailQuest(Guid quest) => Action(NpcBuiltins.FailQuest, NpcValue.Quest(quest));

        public NpcStateBuilder GiveItem(Guid item, int count = 1, NpcItemOwner owner = NpcItemOwner.Player) =>
            Action(NpcBuiltins.GiveItem, NpcValue.Item(item), count, NpcValue.Enum((int)owner));

        public NpcStateBuilder TakeItem(Guid item, int count = 1, NpcItemOwner owner = NpcItemOwner.Player) =>
            Action(NpcBuiltins.TakeItem, NpcValue.Item(item), count, NpcValue.Enum((int)owner));

        // ── transitions ──

        /// <summary>A local transition: it needs an event (<see cref="NpcTransitionBuilder.On"/>) or a condition (<see cref="NpcTransitionBuilder.When"/>).</summary>
        public NpcTransitionBuilder To(NpcStateBuilder target) => Transition(NpcTransitionKind.Local, target, NpcFinishOn.Any, null);

        public NpcTransitionBuilder OnSuccess(NpcStateBuilder target) => Transition(NpcTransitionKind.Finish, target, NpcFinishOn.Success, null);

        public NpcTransitionBuilder OnFailure(NpcStateBuilder target) => Transition(NpcTransitionKind.Finish, target, NpcFinishOn.Failure, null);

        /// <summary>When the state has finished, however it did.</summary>
        public NpcTransitionBuilder OnFinished(NpcStateBuilder target) => Transition(NpcTransitionKind.Finish, target, NpcFinishOn.Any, null);

        /// <summary>When the action succeeded with one of its named outcomes.</summary>
        public NpcTransitionBuilder OnOutcome(string outcome, NpcStateBuilder target) => Transition(NpcTransitionKind.Finish, target, NpcFinishOn.Outcome, outcome);

        /// <summary>When a sub-brain (or a composite in one) ended by a named exit.</summary>
        public NpcTransitionBuilder OnExit(string exitName, NpcStateBuilder target) => Transition(NpcTransitionKind.Finish, target, NpcFinishOn.Exit, exitName);

        /// <summary>A global transition of this level: from any of its states.</summary>
        public NpcTransitionBuilder Any(NpcStateBuilder target)
        {
            var transition = new NpcTransitionBuilder(NpcTransitionKind.Global, this, target ?? throw new ArgumentNullException(nameof(target)), NpcFinishOn.Any, null);
            FromAny.Add(transition);
            return transition;
        }

        private NpcTransitionBuilder Transition(NpcTransitionKind kind, NpcStateBuilder target, NpcFinishOn on, string name)
        {
            var transition = new NpcTransitionBuilder(kind, this, target ?? throw new ArgumentNullException(nameof(target)), on, name);
            Leaving.Add(transition);
            return transition;
        }

        public override string ToString() => Name;
    }

    /// <summary>A transition of a brain being built.</summary>
    public sealed class NpcTransitionBuilder
    {
        internal readonly NpcTransitionKind Kind;

        /// <summary>The state it leaves; for a global transition, the level.</summary>
        internal readonly NpcStateBuilder Source;

        internal readonly NpcStateBuilder Target;
        internal readonly NpcFinishOn FinishOn;
        internal readonly string ResultName;
        internal readonly List<(NpcEffectKind Kind, NpcVar Variable, NpcArg Value)> Effects = new List<(NpcEffectKind, NpcVar, NpcArg)>();
        internal NpcEventType Event;
        internal NpcWhen Condition;
        internal int PriorityValue;
        internal float CooldownSeconds;
        internal NpcCooldownFrom CooldownStart;
        internal int Fires;
        internal NpcFiresScope Scope;
        internal NpcTransitionFlags Flags;
        internal string ExplicitId;

        internal NpcTransitionBuilder(NpcTransitionKind kind, NpcStateBuilder source, NpcStateBuilder target, NpcFinishOn on, string resultName)
        {
            Kind = kind;
            Source = source;
            Target = target;
            FinishOn = on;
            ResultName = resultName;
        }

        /// <summary>Waits for an event; the transition that fires takes it.</summary>
        public NpcTransitionBuilder On(NpcEventType type)
        {
            Event = type ?? throw new ArgumentNullException(nameof(type));
            return this;
        }

        /// <summary>A condition; given again, all of them must hold.</summary>
        public NpcTransitionBuilder When(NpcWhen condition)
        {
            if (condition == null) throw new ArgumentNullException(nameof(condition));
            Condition = Condition == null ? condition : NpcWhen.All(Condition, condition);
            return this;
        }

        /// <summary>A higher priority is checked first; equal ones in the order they were added. 0 unless set.</summary>
        public NpcTransitionBuilder Priority(int priority)
        {
            PriorityValue = priority;
            return this;
        }

        /// <summary>Not again for a time, counted from leaving the target or from entering it.</summary>
        public NpcTransitionBuilder Cooldown(float seconds, NpcCooldownFrom from = NpcCooldownFrom.Exit)
        {
            CooldownSeconds = seconds;
            CooldownStart = from;
            return this;
        }

        /// <summary>At most this many times, in the life of the instance or in one activation of the level.</summary>
        public NpcTransitionBuilder MaxFires(int times, NpcFiresScope scope = NpcFiresScope.Instance)
        {
            Fires = times;
            Scope = scope;
            return this;
        }

        /// <summary>Global only: the path of the level is suspended, and a transition to <see cref="NpcStateBuilder.Back"/> restores it.</summary>
        public NpcTransitionBuilder Interrupt() => With(NpcTransitionFlags.Interrupt);

        /// <summary>Fires even through an uninterruptible state.</summary>
        public NpcTransitionBuilder Force() => With(NpcTransitionFlags.Force);

        /// <summary>Global only: enters its target again although it is active.</summary>
        public NpcTransitionBuilder Reenter() => With(NpcTransitionFlags.Reenter);

        private NpcTransitionBuilder With(NpcTransitionFlags flag)
        {
            Flags |= flag;
            return this;
        }

        /// <summary>When it fires, a variable is written (a constant, a variable or a field of the event).</summary>
        public NpcTransitionBuilder Set(NpcVar variable, NpcArg value)
        {
            Effects.Add((NpcEffectKind.Set, variable ?? throw new ArgumentNullException(nameof(variable)), value));
            return this;
        }

        /// <summary>When it fires, a number is added to a variable.</summary>
        public NpcTransitionBuilder Add(NpcVar variable, NpcArg amount)
        {
            Effects.Add((NpcEffectKind.Add, variable ?? throw new ArgumentNullException(nameof(variable)), amount));
            return this;
        }

        /// <summary>An id for the key of the transition; without one the key is made of what the transition joins.</summary>
        public NpcTransitionBuilder Id(string id)
        {
            ExplicitId = id;
            return this;
        }
    }
}
