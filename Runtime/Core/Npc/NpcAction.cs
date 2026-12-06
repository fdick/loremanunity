using System;
using Loreman.Quests;

namespace Loreman.Npc
{
    public enum NpcStatus : byte
    {
        Running = 0,
        Success = 1,
        Failure = 2,
    }

    public enum NpcExitReason : byte
    {
        /// <summary>The action had returned success or failure.</summary>
        Finished = 0,

        /// <summary>The state was left while the action was running or suspended.</summary>
        Aborted = 1,
    }

    /// <summary>
    /// What one state does, written by the game. An object serves one active state at a time and goes back to a pool when the state is left, so <see cref="OnEnter"/> must set every
    /// field it relies on. <see cref="OnEnter"/> may finish the action at once (return success or failure); otherwise <see cref="OnTick"/> runs on later ticks until it does.
    /// An exception is logged and the state counts as failed.
    /// </summary>
    public abstract class NpcAction
    {
        /// <summary>The arguments the state gives the action. Read them when they are needed: a variable behind an argument is read live.</summary>
        protected internal NpcArgs Args { get; internal set; }

        public virtual NpcStatus OnEnter(NpcContext ctx) => NpcStatus.Running;

        /// <param name="ctx">The instance and the world.</param>
        /// <param name="dt">Seconds since the last tick of the instance.</param>
        public abstract NpcStatus OnTick(NpcContext ctx, float dt);

        /// <summary>The state is left, after the action finished or while it was still going.</summary>
        public virtual void OnExit(NpcContext ctx, NpcExitReason reason) { }

        /// <summary>An interrupt puts the state aside; the action was running.</summary>
        public virtual void OnSuspend(NpcContext ctx) { }

        /// <summary>The interrupt is over and the action goes on.</summary>
        public virtual void OnResume(NpcContext ctx) { }

        /// <summary>
        /// For an instance that is <see cref="NpcTickClass.Asleep"/>: in how many seconds, counted from the last tick, the action needs one without anybody waking the instance. Positive infinity (the
        /// default) says it does not: a sleeping instance is not ticked, and the time it did not run is given to <see cref="OnTick"/> as one longer <c>dt</c>. <c>Wait</c> says when it ends.
        /// </summary>
        public virtual float SecondsToWake(NpcContext ctx) => float.PositiveInfinity;

        /// <summary>
        /// The world is being saved (<see cref="NpcWorld.Save"/>) while the action runs: write what it needs to go on where it was (a count, a time, a target), one value after another, at most
        /// <see cref="NpcSaveLimits.ActionDataBytes"/> bytes. What <see cref="NpcAction.OnEnter"/> sets up again from the state's arguments need not be written. Not called for an action that finished.
        /// </summary>
        public virtual void Save(INpcStateWriter writer) { }

        /// <summary>
        /// The world is loaded and this state was active: <see cref="OnEnter"/> has been called with <see cref="NpcContext.IsRestore"/> true and has not finished the action, then this reads what
        /// <see cref="Save"/> wrote, in the same order (<see cref="INpcStateReader.TryRead"/> is false when there is no more). It is not called when the build changed the action or its shape
        /// (<see cref="NpcActionType.Signature"/>), and what <see cref="Save"/> wrote is then not given to anybody.
        /// </summary>
        public virtual void Load(INpcStateReader reader) { }
    }

    /// <summary>Takes the data of an action into a save, one value after another. An object of the game (<see cref="NpcValueType.Entity"/>) goes through the <see cref="INpcEntityResolver"/> of the save.</summary>
    public interface INpcStateWriter
    {
        void Write(NpcValue value);
    }

    /// <summary>Gives the data of an action back in the order it was written. <see cref="NpcStateExtensions"/> has <c>TryReadInt</c>, <c>TryReadFloat</c>, <c>TryReadBool</c> and <c>TryReadText</c>.</summary>
    public interface INpcStateReader
    {
        /// <summary>False when there is nothing more to read (or what is left is damaged).</summary>
        bool TryRead(out NpcValue value);
    }

    /// <summary>Why <see cref="NpcAction.OnEnter"/> is called.</summary>
    public enum NpcEnterReason : byte
    {
        /// <summary>The state was entered: a transition, the start of the brain.</summary>
        Entered = 0,

        /// <summary>A saved game is loaded and this is the state the NPC was in: it is going on, not starting. <see cref="NpcAction.Load"/> follows.</summary>
        Restore = 1,
    }

    /// <summary>The arguments of an action or a query, by position.</summary>
    public readonly struct NpcArgs
    {
        private readonly NpcInstance _instance;
        private readonly NpcRange _range;

        internal NpcArgs(NpcInstance instance, NpcRange range)
        {
            _instance = instance;
            _range = range;
        }

        public int Count => _range.Count;

        public NpcValue Get(int index) => _instance.Evaluate(Operand(index), null);

        public bool Bool(int index) => Get(index).AsBool;
        public int Int(int index) => Get(index).AsInt;

        /// <summary>A Float, a Duration or an Int.</summary>
        public float Float(int index) => Get(index).AsFloat;

        public string Text(int index) => Get(index).AsText;

        /// <summary>The id of a reference: a quest, an item, a marker, ...</summary>
        public Guid Id(int index) => Get(index).AsId;

        /// <summary>The marker of the project an argument names: the scene binds an object to it.</summary>
        public NpcMarkerId Marker(int index) => new NpcMarkerId(Get(index).AsId);

        /// <summary>A line of the project's words: the NpcDatabase of the game (Loreman.Npc, Runtime) turns it into the text of the language the player has.</summary>
        public Loreman.Dialogues.TextKey Line(int index) => Get(index).AsLine;

        public object Entity(int index) => Get(index).AsEntity;
        public NpcPosition Position(int index) => Get(index).AsPosition;

        internal NpcOperand Operand(int index)
        {
            if (index < 0 || index >= _range.Count) throw new ArgumentOutOfRangeException(nameof(index), "There are " + _range.Count + " arguments.");
            return _instance.Program.Operands[_range.Start + index];
        }
    }

    /// <summary>
    /// What an action or a query is told. One object for each instance, refilled for every call: do not keep it.
    /// </summary>
    public sealed class NpcContext
    {
        internal NpcContext(NpcInstance instance)
        {
            Instance = instance;
        }

        public NpcInstance Instance { get; }

        public NpcWorld World => Instance.World;

        /// <summary>The time of the world.</summary>
        public double Now => Instance.World.Now;

        /// <summary>Seconds since the last tick of the instance.</summary>
        public float DeltaTime => Instance.DeltaTime;

        /// <summary>The state the action belongs to; for a query, the state whose transitions are being checked.</summary>
        public BrainState State { get; internal set; }

        /// <summary>Seconds the state has been active; time it spent suspended does not count.</summary>
        public float TimeInState { get; internal set; }

        public IMovement Movement => Instance.Movement;

        public IQuestActions Quests => Instance.World.Quests;

        public INpcInventory Inventory => Instance.World.Inventory;

        internal int Outcome;

        /// <summary>What <see cref="NpcAction.OnEnter"/> is for: a state that is entered, or one that is given back by a load (<see cref="NpcEnterReason.Restore"/>).</summary>
        public NpcEnterReason EnterReason { get; internal set; }

        /// <summary>The state is being given back by a load of a saved game: set up the action as it is when it runs, do not start what only a new entry does (a sound, a hello).</summary>
        public bool IsRestore => EnterReason == NpcEnterReason.Restore;

        /// <summary><c>return ctx.Succeed(outcome);</c> — success with one of the named outcomes of the action.</summary>
        public NpcStatus Succeed(int outcome)
        {
            var action = State.Action;
            if (action == null || outcome < 0 || outcome >= action.Outcomes.Count) throw new ArgumentOutOfRangeException(nameof(outcome), "The action has no such outcome.");
            Outcome = outcome;
            return NpcStatus.Success;
        }

        public NpcStatus Succeed(string outcome)
        {
            var index = State.Action?.IndexOfOutcome(outcome) ?? -1;
            if (index < 0) throw new ArgumentException("The action has no outcome " + outcome + ".", nameof(outcome));
            Outcome = index;
            return NpcStatus.Success;
        }

        /// <summary>A number in [0, 1) from the generator of the instance: the same seed and the same history give the same numbers.</summary>
        public double Random() => Instance.NextRandom();
    }
}
