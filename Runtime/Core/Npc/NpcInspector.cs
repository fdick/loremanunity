using System;
using System.Collections.Generic;
using System.Globalization;

namespace Loreman.Npc
{
    // What a tool (the NPC Monitor of the editor, a test, a debug screen in a game) may look at and do without knowing how an instance is made. Looking is read only: what a transition
    // answered the last time it was judged is *recorded* while an instance is observed (NpcInstance.Observe, NpcWorld.Debug) and handed out here; nothing is asked of the game again,
    // so no condition runs twice and no query, chance or inventory is touched by looking.

    /// <summary>What a transition answered the last time it was judged.</summary>
    public enum NpcTransitionVerdict : byte
    {
        /// <summary>Not judged yet (or nobody was recording when it was).</summary>
        NotJudged = 0,

        /// <summary>It was taken.</summary>
        Fired,

        /// <summary>It is ready, but its condition is false.</summary>
        ConditionFalse,

        /// <summary>Its condition could not be worked out (a quest that is gone, nobody to answer a query): false.</summary>
        ConditionUnavailable,

        /// <summary>It waits for an event and none was heard in the walk.</summary>
        NoEvent,

        /// <summary>It waits for an event, and the one that was heard is another.</summary>
        EventNotMatched,

        BlockedByCooldown,

        /// <summary>The limit of fires (<c>MaxFires</c>) is spent.</summary>
        BlockedByMaxFires,

        /// <summary>It would fire, but an uninterruptible state that has not finished holds it back (an event that waits for it is kept).</summary>
        BlockedByUninterruptible,

        /// <summary>It would fire, but the 8 transitions of the tick are spent: the walk goes on in the next tick.</summary>
        OverBudget,

        /// <summary>“Any state” transition whose target is the active state and that has no <c>Reenter</c>.</summary>
        AlreadyThere,

        /// <summary>An interrupt whose target is active, already put aside, or that already waits for its “Resume”.</summary>
        InterruptBlocked,

        /// <summary>An interrupt, and the stack of interrupts is full.</summary>
        StackFull,

        /// <summary>“Any state” transition whose condition still holds in its target: it keeps the transitions below it from taking the NPC elsewhere.</summary>
        KeepsState,

        /// <summary>Not looked at: a transition above it keeps the active state.</summary>
        Outranked,

        /// <summary>A transition that follows the end of a state, and the state ended with another result.</summary>
        FinishNotMatched,

        /// <summary>The NPC was being removed or restarted: nothing is begun.</summary>
        Halted,

        /// <summary>Said by the snapshot: the state is put aside by an interrupt, and its transitions are not checked.</summary>
        Suspended,
    }

    public enum NpcFrameStatus : byte
    {
        /// <summary>An action runs, or a level is active.</summary>
        Running = 0,

        /// <summary>A state without an action: it waits, and only a transition leaves it.</summary>
        Waiting,

        Succeeded,

        Failed,
    }

    public enum NpcHistoryKind : byte
    {
        /// <summary>The brain entered its start for the first time.</summary>
        Started = 0,

        /// <summary>The brain ended (success or failure) and began again from its start.</summary>
        Restarted,

        Transition,

        /// <summary>An interrupt: the path of the level was put aside.</summary>
        Interrupt,

        /// <summary>“Resume”: the path an interrupt put aside is back.</summary>
        Back,

        /// <summary>A tool entered the state (<see cref="NpcInspector.TryEnterState"/>).</summary>
        Forced,

        /// <summary>A saved state was given back (<c>world.Load</c>).</summary>
        Restored,

        /// <summary>A breakpoint stopped the world on entering the state.</summary>
        Breakpoint,
    }

    public enum NpcEventFate : byte
    {
        /// <summary>It is in the queue.</summary>
        Received = 0,

        /// <summary>A transition took it.</summary>
        Taken,

        /// <summary>Nobody took it and its time ran out.</summary>
        Expired,

        /// <summary>The queue was full and it was the oldest.</summary>
        Lost,
    }

    public enum NpcSetResult : byte
    {
        Ok = 0,
        NoSuchVariable,

        /// <summary>A parameter, or a variable that holds an object of the game: they are not set from outside.</summary>
        ReadOnly,

        WrongType,

        /// <summary>The text is no value of the type.</summary>
        BadText,

        /// <summary>The instance is gone, or the world is being ticked.</summary>
        Busy,
    }

    /// <summary>
    /// What a person calls the thing a value refers to: the name of a quest, a quest chain, an item, a dialogue, a speaker, a marker or an NPC, or the words of a line. The core knows no
    /// catalogs, so a tool that has them gives this to <see cref="NpcInspector"/>. Asked only for references and lines. Null or empty: not known, and the short id is shown.
    /// </summary>
    public delegate string NpcNameResolver(NpcValue value);

    /// <summary>One argument of the action of a state, as the brain has it.</summary>
    public sealed class NpcArgumentInfo
    {
        internal NpcArgumentInfo() { }

        /// <summary>The name of the parameter.</summary>
        public string Name { get; internal set; } = string.Empty;

        /// <summary>The value when it is written into the brain; none when it comes from a variable or an event.</summary>
        public NpcValue Value { get; internal set; }

        /// <summary>What a person reads: the value (by name, when it refers to something that has one), or the variable it is read from.</summary>
        public string Text { get; internal set; } = string.Empty;

        public override string ToString() => Name + " = " + Text;
    }

    /// <summary>One comparison, query or check of a condition, with what it was when the condition was last worked out.</summary>
    public sealed class NpcConditionPartInfo
    {
        internal NpcConditionPartInfo() { }

        /// <summary>The part as the brain has it: “hour >= 22”.</summary>
        public string Text { get; internal set; } = string.Empty;

        /// <summary>What it looked at: “hour = 14”; empty when nothing was recorded or both sides are written into the brain.</summary>
        public string Values { get; internal set; } = string.Empty;

        /// <summary>What it came to; null when it was not looked at (an AND or an OR was already decided).</summary>
        public bool? Result { get; internal set; }

        public override string ToString() => Text + (Result.HasValue ? (Result.Value ? " true" : " false") : " ?") + (Values.Length > 0 ? " (" + Values + ")" : string.Empty);
    }

    /// <summary>One transition of a state, with what it answered when it was judged last.</summary>
    public sealed class NpcTransitionInfo
    {
        internal NpcTransitionInfo() { }

        public int Index { get; internal set; }

        public long Key { get; internal set; }

        public NpcTransitionKind Kind { get; internal set; }

        /// <summary>The state it leaves; -1 for “any state”.</summary>
        public int From { get; internal set; } = -1;

        /// <summary>The state it enters; -1 for “Resume”.</summary>
        public int To { get; internal set; } = -1;

        public string ToName { get; internal set; } = string.Empty;

        /// <summary>The event it waits for, or an empty string.</summary>
        public string EventName { get; internal set; } = string.Empty;

        public int Priority { get; internal set; }

        public bool IsInterrupt { get; internal set; }

        public bool IsForced { get; internal set; }

        public bool Reenters { get; internal set; }

        /// <summary>What the transition waits for when a state ends (“Success”, “Failure”, “any result”, an outcome), or an empty string.</summary>
        public string FinishOn { get; internal set; } = string.Empty;

        /// <summary>The condition as the brain has it, without values; empty when there is none.</summary>
        public string Condition { get; internal set; } = string.Empty;

        /// <summary>The condition with what each leaf was when it was last worked out and what it answered; empty when it was not worked out when the transition was judged last.</summary>
        public string ConditionResult { get; internal set; } = string.Empty;

        /// <summary>The parts of the condition, in the order they are written, with what each looked at; empty when the condition was not worked out when the transition was judged last.</summary>
        public IReadOnlyList<NpcConditionPartInfo> ConditionParts { get; internal set; } = Array.Empty<NpcConditionPartInfo>();

        public float Cooldown { get; internal set; }

        /// <summary>Seconds left of a running cooldown; positive infinity while it counts from leaving a target that is still active; 0 when ready.</summary>
        public double CooldownLeft { get; internal set; }

        /// <summary>0: no limit.</summary>
        public int MaxFires { get; internal set; }

        public int Fires { get; internal set; }

        /// <summary>The answer when it was judged last (<see cref="NpcTransitionVerdict.NotJudged"/>: never, or nobody recorded).</summary>
        public NpcTransitionVerdict Verdict { get; internal set; }

        /// <summary>Why, in words.</summary>
        public string Reason { get; internal set; } = string.Empty;

        /// <summary>It was judged in the most recent tick of the instance (the verdict is not left over from an earlier one).</summary>
        public bool Judged { get; internal set; }

        /// <summary>The number of the tick it was judged in (see <see cref="NpcSnapshot.TickCount"/>); 0: never.</summary>
        public long JudgedTick { get; internal set; }

        /// <summary>The time of the world when it was judged.</summary>
        public double JudgedAt { get; internal set; }

        /// <summary>The event that was heard when it was judged, or an empty string.</summary>
        public string HeardEvent { get; internal set; } = string.Empty;

        /// <summary>The condition was worked out when it was judged: true or false; null when it was not (nothing to ask, or an earlier check said no).</summary>
        public bool? ConditionHolds { get; internal set; }

        public override string ToString() => (Kind == NpcTransitionKind.Global ? "Any time → " : From + " → ") + (To < 0 ? "Resume" : ToName) + ": " + Verdict + (Reason.Length > 0 ? " (" + Reason + ")" : string.Empty);
    }

    /// <summary>One state that is active (or put aside by an interrupt), with what it is doing.</summary>
    public sealed class NpcFrameInfo
    {
        internal NpcFrameInfo() { }

        public int State { get; internal set; }

        public long Key { get; internal set; }

        public string Name { get; internal set; } = string.Empty;

        public string Path { get; internal set; } = string.Empty;

        public NpcStateKind Kind { get; internal set; }

        /// <summary>0 for the first level under the root.</summary>
        public int Depth { get; internal set; }

        /// <summary>A branch of a parallel; the first is the main one (<see cref="IsMainBranch"/>).</summary>
        public bool IsBranch { get; internal set; }

        public bool IsMainBranch { get; internal set; }

        /// <summary>Put aside by an interrupt: it waits for its “Resume”, and its time stands still.</summary>
        public bool Suspended { get; internal set; }

        public bool Uninterruptible { get; internal set; }

        /// <summary>It is uninterruptible, not finished, and so holds back what would take the NPC out of it.</summary>
        public bool Protects { get; internal set; }

        /// <summary>Seconds in the state; time put aside does not count.</summary>
        public double TimeInState { get; internal set; }

        /// <summary>The declared action of the state, or an empty string.</summary>
        public string Action { get; internal set; } = string.Empty;

        /// <summary>The class that does the action, or an empty string (no action, or it is not running).</summary>
        public string ActionClass { get; internal set; } = string.Empty;

        public NpcFrameStatus Status { get; internal set; }

        public bool Finished { get; internal set; }

        /// <summary>The named outcome of the action it finished with, or the named exit of a sub-brain, or an empty string.</summary>
        public string Outcome { get; internal set; } = string.Empty;

        public NpcFrameInfo Parent { get; internal set; }

        /// <summary>The active child of a level; the branches of a parallel, in order.</summary>
        public IReadOnlyList<NpcFrameInfo> Children { get; internal set; } = Array.Empty<NpcFrameInfo>();

        /// <summary>The transitions that leave this state: the local ones, then those that follow its end.</summary>
        public IReadOnlyList<NpcTransitionInfo> Outgoing { get; internal set; } = Array.Empty<NpcTransitionInfo>();

        /// <summary>The “Any time” transitions of the level this state holds (the root, a composite, a branch, a sub-brain): checked while the level is active.</summary>
        public IReadOnlyList<NpcTransitionInfo> AnyState { get; internal set; } = Array.Empty<NpcTransitionInfo>();

        public override string ToString() => Path.Length == 0 ? "(root)" : Path;
    }

    /// <summary>One interrupt that waits for its “Resume”.</summary>
    public sealed class NpcInterruptInfo
    {
        internal NpcInterruptInfo() { }

        /// <summary>1 for the oldest.</summary>
        public int Depth { get; internal set; }

        /// <summary>The level that was interrupted (a state, 0 for the whole brain).</summary>
        public int Level { get; internal set; }

        public string LevelName { get; internal set; } = string.Empty;

        /// <summary>The transition that interrupted, or -1.</summary>
        public int Transition { get; internal set; } = -1;

        /// <summary>The state that handles the interrupt.</summary>
        public string Handler { get; internal set; } = string.Empty;

        /// <summary>What was put aside, as a tree.</summary>
        public NpcFrameInfo Suspended { get; internal set; }

        /// <summary>How long ago it was put aside, in seconds.</summary>
        public double Age { get; internal set; }
    }

    /// <summary>An event that waits in the queue of the instance.</summary>
    public sealed class NpcEventInfo
    {
        internal NpcEventInfo() { }

        public int Event { get; internal set; }

        public string Name { get; internal set; } = string.Empty;

        /// <summary>Seconds since it was sent.</summary>
        public double Age { get; internal set; }

        public float KeepFor { get; internal set; }

        /// <summary>Seconds it stays if nobody takes it; 0 when it goes at the end of the tick that sees it.</summary>
        public double Remaining { get; internal set; }

        /// <summary>It has been looked at by a tick.</summary>
        public bool Heard { get; internal set; }

        /// <summary>It was held back (the budget of the tick, an uninterruptible state) and has not had its chance.</summary>
        public bool Carried { get; internal set; }

        public IReadOnlyList<KeyValuePair<string, NpcValue>> Fields { get; internal set; } = Array.Empty<KeyValuePair<string, NpcValue>>();

        public override string ToString() => Name;
    }

    /// <summary>What happened to an event of the instance.</summary>
    public sealed class NpcEventLogInfo
    {
        internal NpcEventLogInfo() { }

        public double At { get; internal set; }

        public string Name { get; internal set; } = string.Empty;

        public NpcEventFate Fate { get; internal set; }

        /// <summary>The transition that took it, as text; empty for the other fates.</summary>
        public string TakenBy { get; internal set; } = string.Empty;

        public override string ToString() => Name + " " + Fate + (TakenBy.Length > 0 ? " by " + TakenBy : string.Empty);
    }

    /// <summary>One entry of the history of what the brain did.</summary>
    public sealed class NpcHistoryInfo
    {
        internal NpcHistoryInfo() { }

        /// <summary>The number of the entry since the instance began recording, from 1: an entry with a higher number than any seen before is new.</summary>
        public long Sequence { get; internal set; }

        public double At { get; internal set; }

        public long Tick { get; internal set; }

        public NpcHistoryKind Kind { get; internal set; }

        /// <summary>The state that was left, or -1.</summary>
        public int From { get; internal set; } = -1;

        public string FromName { get; internal set; } = string.Empty;

        public long FromKey { get; internal set; }

        /// <summary>The state that was entered, or -1.</summary>
        public int To { get; internal set; } = -1;

        public string ToName { get; internal set; } = string.Empty;

        public long ToKey { get; internal set; }

        /// <summary>The transition, or -1.</summary>
        public int Transition { get; internal set; } = -1;

        /// <summary>The event that triggered it, or an empty string.</summary>
        public string Event { get; internal set; } = string.Empty;

        /// <summary>What triggered it, in words: “event Alarm”, “condition”, “the state finished”, “forced by a tool”.</summary>
        public string Trigger { get; internal set; } = string.Empty;

        public override string ToString() => Kind + " " + (FromName.Length > 0 ? FromName + " → " : string.Empty) + ToName + (Trigger.Length > 0 ? " (" + Trigger + ")" : string.Empty);
    }

    /// <summary>A parameter or a variable with its value.</summary>
    public sealed class NpcVariableInfo
    {
        internal NpcVariableInfo() { }

        public int Index { get; internal set; }

        public long Key { get; internal set; }

        public string Name { get; internal set; } = string.Empty;

        /// <summary>The name after the sub-brain that declares it: “Rounds/count”.</summary>
        public string Path { get; internal set; } = string.Empty;

        public NpcScope Scope { get; internal set; }

        public NpcValueType Type { get; internal set; }

        public NpcValue Value { get; internal set; }

        public NpcValue Default { get; internal set; }

        /// <summary>The value as text (<see cref="NpcInspector.Format"/>).</summary>
        public string Text { get; internal set; } = string.Empty;

        /// <summary>The value as a person reads it (<see cref="NpcInspector.Describe"/>): a reference by its name or its short id. Not to be read back: that is <see cref="Text"/>.</summary>
        public string Display { get; internal set; } = string.Empty;

        /// <summary>It may be set from outside (<see cref="NpcInspector.TrySetVariable(NpcInstance, int, NpcValue)"/>): not a parameter, not an object of the game.</summary>
        public bool Editable { get; internal set; }

        public override string ToString() => Scope + " " + Path + " = " + Text;
    }

    /// <summary>
    /// Everything about one instance at one moment, as plain data: nothing in it changes afterwards and nothing in it leads back into the instance. Made by <see cref="NpcInspector.Snapshot"/>.
    /// </summary>
    public sealed class NpcSnapshot
    {
        internal NpcSnapshot() { }

        public string InstanceId { get; internal set; } = string.Empty;

        public Guid NpcId { get; internal set; }

        public BrainProgram Program { get; internal set; }

        public string ProgramName { get; internal set; } = string.Empty;

        /// <summary>The time of the world when the snapshot was made.</summary>
        public double WorldTime { get; internal set; }

        /// <summary>Transitions, events and history are being recorded (<see cref="NpcInstance.Observe"/> or <see cref="NpcWorld.Debug"/>). Without it the verdicts and the history are empty.</summary>
        public bool Observed { get; internal set; }

        public bool WorldPaused { get; internal set; }

        public bool InstancePaused { get; internal set; }

        public bool IsRemoved { get; internal set; }

        /// <summary>The brain has entered its start (it is ticked at least once).</summary>
        public bool Started { get; internal set; }

        /// <summary>The brain ended and begins again on the next tick.</summary>
        public bool Restarting { get; internal set; }

        public NpcTickClass TickClass { get; internal set; }

        /// <summary>The instance has a next tick planned (an instance that is Asleep and waits for an event has none).</summary>
        public bool Scheduled { get; internal set; }

        /// <summary>The time of the world of the next tick, or positive infinity when none is planned.</summary>
        public double NextTickAt { get; internal set; } = double.PositiveInfinity;

        /// <summary>How many times the instance was ticked.</summary>
        public long TickCount { get; internal set; }

        /// <summary>The time of the world of the last tick; negative infinity before the first.</summary>
        public double LastTickAt { get; internal set; } = double.NegativeInfinity;

        /// <summary>Seconds the last tick was given.</summary>
        public float LastDelta { get; internal set; }

        /// <summary>The last tick spent the transitions of its budget and goes on in the next.</summary>
        public bool OverBudget { get; internal set; }

        /// <summary>The root of the active tree: the brain itself (its “any state” transitions are here). Null before the brain is started.</summary>
        public NpcFrameInfo Root { get; internal set; }

        /// <summary>The active leaves, in order (one for each branch of a parallel); each leads to the root through <see cref="NpcFrameInfo.Parent"/>.</summary>
        public IReadOnlyList<NpcFrameInfo> Leaves { get; internal set; } = Array.Empty<NpcFrameInfo>();

        /// <summary>Every active state, outer before inner, branches in order (the root is not in it).</summary>
        public IReadOnlyList<NpcFrameInfo> Frames { get; internal set; } = Array.Empty<NpcFrameInfo>();

        /// <summary>Every transition of the active states and levels, with its last verdict, each once.</summary>
        public IReadOnlyList<NpcTransitionInfo> Transitions { get; internal set; } = Array.Empty<NpcTransitionInfo>();

        public IReadOnlyList<NpcInterruptInfo> Interrupts { get; internal set; } = Array.Empty<NpcInterruptInfo>();

        public int InterruptDepth => Interrupts.Count;

        public IReadOnlyList<NpcEventInfo> Events { get; internal set; } = Array.Empty<NpcEventInfo>();

        public IReadOnlyList<NpcVariableInfo> Variables { get; internal set; } = Array.Empty<NpcVariableInfo>();

        /// <summary>The transitions the brain made, the oldest first (at most <see cref="NpcInspector.HistoryCapacity"/>).</summary>
        public IReadOnlyList<NpcHistoryInfo> History { get; internal set; } = Array.Empty<NpcHistoryInfo>();

        /// <summary>What happened to events, the oldest first (at most <see cref="NpcInspector.EventLogCapacity"/>).</summary>
        public IReadOnlyList<NpcEventLogInfo> EventLog { get; internal set; } = Array.Empty<NpcEventLogInfo>();

        /// <summary>What the last restore from a save did not give back as it was; null when it was never restored.</summary>
        public NpcRestoreReport LastRestore { get; internal set; }

        public string RestoreSummary { get; internal set; } = string.Empty;

        public NpcTransitionInfo FindTransition(int index)
        {
            foreach (var t in Transitions)
                if (t.Index == index) return t;
            return null;
        }

        public NpcFrameInfo FindFrame(int state)
        {
            foreach (var f in Frames)
                if (f.State == state) return f;
            return null;
        }

        public NpcVariableInfo FindVariable(string pathOrName)
        {
            foreach (var v in Variables)
                if (v.Path == pathOrName) return v;
            foreach (var v in Variables)
                if (v.Name == pathOrName) return v;
            return null;
        }

        /// <summary>The active leaves as paths, as <see cref="NpcInstance.DescribeActive"/> says them.</summary>
        public string DescribeActive()
        {
            var text = new System.Text.StringBuilder();
            foreach (var leaf in Leaves)
            {
                if (text.Length > 0) text.Append(" | ");
                text.Append(leaf.Path);
            }
            return text.ToString();
        }
    }

    /// <summary>Looking at an instance and doing things to it, for tools. The calls that change something refuse (and say why) instead of throwing, and are made between ticks.</summary>
    public static class NpcInspector
    {
        /// <summary>How many transitions the history of an instance remembers.</summary>
        public const int HistoryCapacity = 64;

        /// <summary>How many events the log of an instance remembers.</summary>
        public const int EventLogCapacity = 32;

        /// <summary>Everything about the instance now. Allocates: for a window, not for a tick. Records are filled only while the instance is observed.</summary>
        public static NpcSnapshot Snapshot(NpcInstance instance) => Snapshot(instance, null);

        /// <summary>The same, with the conditions and values naming what they refer to instead of its id.</summary>
        public static NpcSnapshot Snapshot(NpcInstance instance, NpcNameResolver names)
        {
            if (instance == null) throw new ArgumentNullException(nameof(instance));
            return instance.Inspect(names);
        }

        /// <summary>
        /// What one transition of the program answered the last time it was judged, whether or not its state is active now (the snapshot lists the transitions of the active states only).
        /// <see cref="NpcTransitionVerdict.NotJudged"/> when it never was, nobody recorded, or there is no such transition. Allocates nothing.
        /// </summary>
        public static NpcTransitionVerdict LastVerdict(NpcInstance instance, int transition)
        {
            if (instance == null) throw new ArgumentNullException(nameof(instance));
            return instance.LastVerdictOf(transition);
        }

        /// <summary>One transition of the program with its last answer, the reason and what its condition was made of; null when there is no such transition. Allocates: for a tooltip.</summary>
        public static NpcTransitionInfo Transition(NpcInstance instance, int transition) => Transition(instance, transition, null);

        /// <summary>The same, with the condition naming what it refers to.</summary>
        public static NpcTransitionInfo Transition(NpcInstance instance, int transition, NpcNameResolver names)
        {
            if (instance == null) throw new ArgumentNullException(nameof(instance));
            return instance.InspectOne(transition, names);
        }

        /// <summary>The arguments of the action of a state, in the order the action declares them; empty for a state without an action.</summary>
        public static IReadOnlyList<NpcArgumentInfo> Arguments(BrainProgram program, int state, NpcNameResolver names = null)
        {
            if (program == null) throw new ArgumentNullException(nameof(program));
            if (state <= 0 || state >= program.StateCount) return Array.Empty<NpcArgumentInfo>();
            var s = program.States[state];
            if (s.Action == null || s.Args.Count == 0) return Array.Empty<NpcArgumentInfo>();
            var list = new List<NpcArgumentInfo>(s.Args.Count);

            void Add(string name, int at)
            {
                var operand = program.Operands[s.Args.Start + at];
                var info = new NpcArgumentInfo { Name = name };
                switch (operand.Kind)
                {
                    case NpcOperandKind.Constant:
                        info.Value = program.Constants[operand.Index];
                        info.Text = InWords(info.Value, names);
                        break;
                    case NpcOperandKind.Variable: info.Text = program.Variables[operand.Index].Path; break;
                    case NpcOperandKind.EventField: info.Text = "event field " + operand.Index.ToString(CultureInfo.InvariantCulture); break;
                    default: return;
                }
                list.Add(info);
            }

            if (s.Action.Id != NpcBuiltins.SendEvent.Id)
            {
                for (var p = 0; p < s.Args.Count; p++)
                {
                    var name = p < s.Action.Params.Count ? s.Action.Params[p].Name : "argument " + (p + 1);
                    // the owner of an item is a number only because a parameter has no type of its own for it
                    if (name == "owner" && (s.Action.Id == NpcBuiltins.GiveItem.Id || s.Action.Id == NpcBuiltins.TakeItem.Id)
                        && program.Operands[s.Args.Start + p].Kind == NpcOperandKind.Constant)
                    {
                        var owner = program.Constants[program.Operands[s.Args.Start + p].Index];
                        list.Add(new NpcArgumentInfo { Name = name, Value = owner, Text = ((NpcItemOwner)owner.AsInt).ToString() });
                        continue;
                    }
                    Add(name, p);
                }
                return list;
            }

            // SendEvent: the event, who gets it, the one it is for, then the fields of the event
            var type = program.Events[program.Constants[program.Operands[s.Args.Start].Index].AsInt];
            var to = (NpcSendTarget)program.Constants[program.Operands[s.Args.Start + 1].Index].AsInt;
            list.Add(new NpcArgumentInfo { Name = "event", Text = type.Name });
            list.Add(new NpcArgumentInfo { Name = "to", Text = to.ToString() });
            if (to == NpcSendTarget.Profile) Add("npc", 2);
            else if (to == NpcSendTarget.Entity) Add("object", 2);
            for (var f = 0; f < type.Fields.Count && 3 + f < s.Args.Count; f++) Add(type.Fields[f].Name, 3 + f);
            return list;
        }

        /// <summary>Sets a parameter-free memory variable (<c>Local</c>, <c>Npc</c> or <c>Shared</c>) by its index in the program. A value of another type is refused (an Int fits a Float).</summary>
        public static NpcSetResult TrySetVariable(NpcInstance instance, int variable, NpcValue value)
        {
            if (instance == null) throw new ArgumentNullException(nameof(instance));
            return instance.SetFromOutside(variable, value);
        }

        /// <summary>The same, from text typed by a person: <paramref name="text"/> is read as the type of the variable (<see cref="TryParse"/>).</summary>
        public static NpcSetResult TrySetVariable(NpcInstance instance, int variable, string text, out string message)
        {
            if (instance == null) throw new ArgumentNullException(nameof(instance));
            message = null;
            if (variable < 0 || variable >= instance.Program.VariableCount)
            {
                message = "There is no such variable.";
                return NpcSetResult.NoSuchVariable;
            }
            var v = instance.Program.Variable(variable);
            if (!TryParse(v.Type, text, out var value))
            {
                message = "“" + text + "” is no " + v.Type + ".";
                return NpcSetResult.BadText;
            }
            var result = instance.SetFromOutside(variable, value);
            message = Explain(result, v);
            return result;
        }

        private static string Explain(NpcSetResult result, BrainVariable v)
        {
            switch (result)
            {
                case NpcSetResult.Ok: return null;
                case NpcSetResult.ReadOnly: return v.Scope == NpcScope.Param ? "A parameter is only read by the brain: it is not set from outside." : "A " + v.Type + " cannot be set from outside.";
                case NpcSetResult.WrongType: return "The variable is a " + v.Type + ".";
                case NpcSetResult.Busy: return "The world is being ticked, or the NPC is gone.";
                default: return "There is no such variable.";
            }
        }

        /// <summary>Sends the event named so (as the brain names it) with values for some of its fields; the fields not given take their defaults. False, with the reason, when the brain does not listen to it or a value does not fit.</summary>
        public static bool TrySend(NpcInstance instance, string eventName, IReadOnlyDictionary<string, NpcValue> fields, out string error)
        {
            if (instance == null) throw new ArgumentNullException(nameof(instance));
            error = null;
            if (instance.IsRemoved)
            {
                error = "The NPC is gone.";
                return false;
            }
            NpcEventType type = null;
            var events = instance.Program.EventTypes;
            for (var i = 0; i < events.Count && type == null; i++)
                if (events[i].Name == eventName) type = events[i];
            if (type == null)
            {
                error = "The brain “" + instance.Program.Name + "” does not listen to an event named “" + eventName + "”.";
                return false;
            }
            var message = new NpcEvent(type);
            if (fields != null)
            {
                foreach (var pair in fields)
                {
                    var index = type.IndexOfField(pair.Key);
                    if (index < 0)
                    {
                        error = "The event " + type.Name + " has no field “" + pair.Key + "”.";
                        return false;
                    }
                    var field = type.Fields[index];
                    if (pair.Value.IsNone || !NpcValueTypes.Fits(field.Type, pair.Value.Type))
                    {
                        error = "The field " + field.Name + " of " + type.Name + " is a " + field.Type + ".";
                        return false;
                    }
                    message.Set(index, pair.Value);
                }
            }
            if (!instance.World.Send(instance, message))
            {
                error = "The event was not taken.";
                return false;
            }
            return true;
        }

        /// <summary>Makes the NPC enter a state now, by its stable key (<see cref="BrainState.Key"/>): the state it leaves is left, the states above it that are not active are entered on the way, and the interrupts of its level are given up. Not while the world ticks.</summary>
        public static bool TryEnterState(NpcInstance instance, long stateKey, out string error)
        {
            if (instance == null) throw new ArgumentNullException(nameof(instance));
            var index = instance.Program.FindStateByKey(stateKey);
            if (index <= 0)
            {
                error = "The brain has no state with this key.";
                return false;
            }
            return instance.ForceEnter(index, out error);
        }

        public static bool TryEnterState(NpcInstance instance, int state, out string error)
        {
            if (instance == null) throw new ArgumentNullException(nameof(instance));
            return instance.ForceEnter(state, out error);
        }

        // ── values as text ──

        // the words of a line that are shown are not a page of it
        private const int LineLength = 48;

        /// <summary>The value as a person reads it: what it refers to by name (<paramref name="names"/>), else the first characters of its id; a line by its words, else its number; the rest as <see cref="Format"/>.</summary>
        public static string Describe(NpcValue value, NpcNameResolver names = null)
        {
            if (NpcValueTypes.IsReference(value.Type)) return value.AsId == Guid.Empty ? "(none)" : NameOf(value, names) ?? ShortId(value.AsId);
            if (value.Type == NpcValueType.Line) return NameOf(value, names) ?? Format(value);
            return Format(value);
        }

        // the value inside a sentence (a condition, an argument): what kind of thing it is, then its name in quotes or its short id
        internal static string InWords(NpcValue value, NpcNameResolver names)
        {
            switch (value.Type)
            {
                case NpcValueType.Text: return "\"" + value.AsText + "\"";
                case NpcValueType.None: return "?";
                case NpcValueType.Float:
                case NpcValueType.Duration: return value.AsDouble.ToString("0.###", CultureInfo.InvariantCulture);
                case NpcValueType.Line:
                    var words = NameOf(value, names);
                    return words == null ? Format(value) : "“" + words + "”";
                default:
                    if (!NpcValueTypes.IsReference(value.Type)) return Format(value);
                    if (value.AsId == Guid.Empty) return "(none)";
                    var name = NameOf(value, names);
                    if (name == null) return value.Type + " " + ShortId(value.AsId);
                    return (value.Type == NpcValueType.QuestChain ? "Quest chain" : value.Type.ToString()) + " “" + name + "”";
            }
        }

        private static string ShortId(Guid id) => id.ToString("N").Substring(0, 8);

        // null when nobody knows; one line, and not a long one
        private static string NameOf(NpcValue value, NpcNameResolver names)
        {
            var name = names?.Invoke(value);
            if (string.IsNullOrWhiteSpace(name)) return null;
            name = name.Replace("\r", string.Empty).Replace('\n', ' ').Trim();
            return value.Type == NpcValueType.Line && name.Length > LineLength ? name.Substring(0, LineLength - 1) + "…" : name;
        }

        /// <summary>The value as a person writes it (what <see cref="TryParse"/> reads back).</summary>
        public static string Format(NpcValue value)
        {
            switch (value.Type)
            {
                case NpcValueType.Text: return value.AsText;
                case NpcValueType.Position: return value.AsPosition.X.ToString(CultureInfo.InvariantCulture) + ", " + value.AsPosition.Y.ToString(CultureInfo.InvariantCulture) + ", " + value.AsPosition.Z.ToString(CultureInfo.InvariantCulture);
                case NpcValueType.Entity: return value.AsEntity == null ? "(none)" : value.AsEntity.ToString();
                case NpcValueType.None: return "(none)";
                default:
                    if (NpcValueTypes.IsReference(value.Type)) return value.AsId == Guid.Empty ? string.Empty : value.AsId.ToString("D");
                    return value.ToString();
            }
        }

        /// <summary>Reads text as a value of a type: <c>true</c>/<c>false</c>/<c>1</c>/<c>0</c>, whole numbers, real numbers with a point (a comma is read too), a position as “x, y, z”, an id as a guid (empty: none). False for a type that has no text (an object of the game).</summary>
        /// <param name="optionCount">For an <see cref="NpcValueType.Enum"/>: how many options it has, when that is known (0: not known, any whole number from 0 is read). A text keeps its spaces.</param>
        public static bool TryParse(NpcValueType type, string text, out NpcValue value, int optionCount = 0)
        {
            value = default;
            if (type == NpcValueType.Text)
            {
                value = NpcValue.Text(text ?? string.Empty);
                return true;
            }
            text = text?.Trim() ?? string.Empty;
            var style = NumberStyles.Float;
            var culture = CultureInfo.InvariantCulture;
            switch (type)
            {
                case NpcValueType.Bool:
                    if (text.Equals("true", StringComparison.OrdinalIgnoreCase) || text == "1" || text.Equals("on", StringComparison.OrdinalIgnoreCase) || text.Equals("yes", StringComparison.OrdinalIgnoreCase)) value = NpcValue.Bool(true);
                    else if (text.Equals("false", StringComparison.OrdinalIgnoreCase) || text == "0" || text.Equals("off", StringComparison.OrdinalIgnoreCase) || text.Equals("no", StringComparison.OrdinalIgnoreCase)) value = NpcValue.Bool(false);
                    else return false;
                    return true;
                case NpcValueType.Int:
                    if (!int.TryParse(text, NumberStyles.Integer, culture, out var whole)) return false;
                    value = NpcValue.Int(whole);
                    return true;
                case NpcValueType.Enum:
                    if (!int.TryParse(text, NumberStyles.Integer, culture, out var option) || option < 0 || (optionCount > 0 && option >= optionCount)) return false;
                    value = NpcValue.Enum(option);
                    return true;
                case NpcValueType.Line:
                    if (!long.TryParse(text, NumberStyles.Integer, culture, out var line) || line < 0) return false;
                    value = NpcValue.Line(new Loreman.Dialogues.TextKey(line));
                    return true;
                case NpcValueType.Float:
                case NpcValueType.Duration:
                    if (!double.TryParse(text.Replace(',', '.'), style, culture, out var real) || double.IsNaN(real) || double.IsInfinity(real)) return false;
                    value = type == NpcValueType.Float ? NpcValue.Float(real) : NpcValue.Duration(real);
                    return true;
                case NpcValueType.Position:
                    var parts = text.Trim('(', ')').Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length != 3) return false;
                    if (!float.TryParse(parts[0], style, culture, out var x) || !float.TryParse(parts[1], style, culture, out var y) || !float.TryParse(parts[2], style, culture, out var z)) return false;
                    value = NpcValue.Position(x, y, z);
                    return true;
                case NpcValueType.Entity:
                case NpcValueType.None:
                    return false;
                default:
                    if (text.Length == 0)
                    {
                        value = NpcValue.Zero(type);
                        return true;
                    }
                    if (!Guid.TryParse(text, out var id)) return false;
                    value = NpcValue.Ref(type, id);
                    return true;
            }
        }
    }
}
