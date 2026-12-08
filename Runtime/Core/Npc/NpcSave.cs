using System;
using System.Collections.Generic;

namespace Loreman.Npc
{
    // Plain serializable classes (JsonUtility can write them, as it does QuestSave): public fields, lists, no dictionaries, no null where a value is needed. Ids are text and states,
    // transitions and variables are named by their stable keys (the ones the build compiler makes from ids), so a save does not depend on the order of anything in a build. Time is
    // always relative: how long ago, how long still; the clock of the world a save is loaded into is not the clock it was made on.

    /// <summary>The limits a save is held to when it is loaded: a damaged or hostile file cannot ask the game for more than these.</summary>
    public static class NpcSaveLimits
    {
        /// <summary>Instances (and records waiting for an instance) in one save; more are ignored.</summary>
        public const int Instances = 100000;

        /// <summary>States of a saved path: every state of an instance is in it at most once.</summary>
        public const int FramesPerInstance = NpcLimits.StatesPerProgram + 1;

        /// <summary>Interrupts that wait for their “Resume” in one instance (what the runtime allows).</summary>
        public const int StackDepth = NpcLimits.InterruptStack;

        /// <summary>Entries of a list that has no bound of its own in the program: variables, counters, cooldowns, shared variables.</summary>
        public const int Entries = 65536;

        /// <summary>Events waiting in one instance (what the runtime allows).</summary>
        public const int Events = NpcLimits.EventQueue;

        /// <summary>The bytes an action may write into a save with <see cref="NpcAction.Save"/>.</summary>
        public const int ActionDataBytes = 16384;

        /// <summary>The longest text of a save that is read (<c>NpcSaveJson.FromJson</c>): a longer one is refused before anything is made of it.</summary>
        public const int JsonChars = 64 * 1024 * 1024;
    }

    /// <summary>
    /// The state of the NPCs of a world, to keep in a save (<see cref="NpcWorld.Save"/>, <see cref="NpcWorld.Load"/>). It survives a new build of the game: see <see cref="NpcRestoreReport"/> for what
    /// is reset when the build no longer has what was saved.
    /// </summary>
    [Serializable]
    public sealed class NpcWorldSave
    {
        public const int CurrentVersion = 1;

        public int version = CurrentVersion;

        /// <summary>The variables of the whole world (<see cref="NpcScope.Shared"/>).</summary>
        public List<NpcVariableSave> shared = new List<NpcVariableSave>();

        /// <summary>One for each NPC: those in the world and those that wait for it (a save keeps what it could not give to anybody).</summary>
        public List<NpcInstanceSave> instances = new List<NpcInstanceSave>();
    }

    /// <summary>A value of a type, as text: a number in invariant form, an id as “D”, an object by the id the game's <see cref="INpcEntityResolver"/> gave it.</summary>
    [Serializable]
    public sealed class NpcValueSave
    {
        /// <summary>An <see cref="NpcValueType"/>.</summary>
        public int type;

        public string v = string.Empty;
    }

    /// <summary>A variable of an instance or of the world by its key.</summary>
    [Serializable]
    public sealed class NpcVariableSave
    {
        public long key;

        /// <summary>For people reading the file: the path of the variable. Never looked at when loading.</summary>
        public string name = string.Empty;

        /// <summary>The type it had: when the build gives it another one, the value is converted (<c>Int</c> and <c>Float</c>) or dropped.</summary>
        public int type;

        public string v = string.Empty;
    }

    /// <summary>One state that is active or put aside, with how long it has been active and what its action wrote.</summary>
    [Serializable]
    public sealed class NpcFrameSave
    {
        /// <summary>The key of the state (<see cref="BrainState.Key"/>).</summary>
        public long key;

        /// <summary>The index of the frame this one is in, in the list it is in; -1: it is a child of the brain itself. A parent comes before its children.</summary>
        public int parent = -1;

        /// <summary>For people reading the file.</summary>
        public string path = string.Empty;

        /// <summary>Seconds the state has been active; time spent aside does not count.</summary>
        public double elapsed;

        public bool finished;
        public int status;
        public int outcome = -1;
        public int exit = -1;

        /// <summary>The id of the action this state ran (<see cref="NpcActionType.Id"/>); empty when it ran none.</summary>
        public string action = string.Empty;

        /// <summary>The signature of that action at the time (<see cref="NpcActionType.Signature"/>).</summary>
        public long signature;

        /// <summary>What <see cref="NpcAction.Save"/> wrote, as base 64 (binary data inside a text).</summary>
        public string data = string.Empty;
    }

    /// <summary>One interrupt that waits for its “Resume”: the state that was put aside (and everything below it), and the transition that put it there.</summary>
    [Serializable]
    public sealed class NpcStackSave
    {
        /// <summary>The index of the state put aside in <see cref="NpcInstanceSave.frames"/>; the level it was put aside at is its parent.</summary>
        public int frame = -1;

        /// <summary>The key of the transition (<see cref="BrainTransition.Key"/>).</summary>
        public long transition;
    }

    [Serializable]
    public sealed class NpcFiresSave
    {
        public long transition;
        public int count;
    }

    [Serializable]
    public sealed class NpcCooldownSave
    {
        public long transition;

        /// <summary>Seconds still to wait.</summary>
        public double remaining;

        /// <summary>The cooldown counts from leaving the target, which is not left yet.</summary>
        public bool waiting;
    }

    /// <summary>A composite that continues where it was left (<see cref="NpcStateFlags.Resume"/>): the state it continues with.</summary>
    [Serializable]
    public sealed class NpcResumeSave
    {
        public long state;
        public long child;
    }

    /// <summary>An event that waits in the queue of an instance.</summary>
    [Serializable]
    public sealed class NpcEventSave
    {
        /// <summary>The id of the event (<see cref="NpcEventType.Id"/>).</summary>
        public string type = string.Empty;

        /// <summary>Seconds since it was sent; with the <c>keepFor</c> of the event this says how long it still stays.</summary>
        public double age;

        /// <summary>It was looked at by a tick already (and nothing took it): it waits for its <c>keepFor</c> to run out. One that was not is looked at in the next tick.</summary>
        public bool heard;

        public List<NpcValueSave> fields = new List<NpcValueSave>();
    }

    /// <summary>One NPC: where its brain is, its memory, counters, interrupts, events, generator, tick class and what its actions wrote.</summary>
    [Serializable]
    public sealed class NpcInstanceSave
    {
        /// <summary>The persistent id of the instance (<see cref="NpcInstance.Id"/>); what a restore finds it by.</summary>
        public string id = string.Empty;

        /// <summary>The id of the NPC in Loreman; empty when the instance is not one.</summary>
        public string npc = string.Empty;

        /// <summary>For people reading the file: the name of the brain.</summary>
        public string program = string.Empty;

        /// <summary>The state of the random generator, as a number in text.</summary>
        public string seed = "0";

        public int tickClass;

        /// <summary>Seconds until its next tick, as it was waiting in the schedule.</summary>
        public double nextTickIn;

        public float phase;
        public bool phasePending;

        /// <summary>The place in the order of spawning (it settles which of two NPCs due at one time goes first).</summary>
        public long order;

        public bool started;
        public bool rootFinished;
        public int rootStatus;
        public int rootExit = -1;

        /// <summary>It has been ticked at least once.</summary>
        public bool ticked;

        /// <summary>Seconds between its last tick and the moment of the save: the next <c>dt</c> goes on from it.</summary>
        public double sinceTick;

        public bool overBudget;

        /// <summary>The active states, branches of a parallel in their order, then what each interrupt put aside.</summary>
        public List<NpcFrameSave> frames = new List<NpcFrameSave>();

        /// <summary>The interrupts that wait, the first one first.</summary>
        public List<NpcStackSave> stack = new List<NpcStackSave>();

        /// <summary>The memory of the instance: local and NPC variables (parameters come from the build and the scene, shared ones are in <see cref="NpcWorldSave.shared"/>).</summary>
        public List<NpcVariableSave> variables = new List<NpcVariableSave>();

        public List<NpcFiresSave> fires = new List<NpcFiresSave>();
        public List<NpcCooldownSave> cooldowns = new List<NpcCooldownSave>();
        public List<NpcResumeSave> resumes = new List<NpcResumeSave>();
        public List<NpcEventSave> events = new List<NpcEventSave>();

        /// <summary>A save made in code (not read from text) may have a list that is null: it is an empty one.</summary>
        internal void Normalize()
        {
            frames = frames ?? new List<NpcFrameSave>();
            stack = stack ?? new List<NpcStackSave>();
            variables = variables ?? new List<NpcVariableSave>();
            fires = fires ?? new List<NpcFiresSave>();
            cooldowns = cooldowns ?? new List<NpcCooldownSave>();
            resumes = resumes ?? new List<NpcResumeSave>();
            events = events ?? new List<NpcEventSave>();
            foreach (var e in events)
                if (e != null && e.fields == null) e.fields = new List<NpcValueSave>();
        }
    }
}
