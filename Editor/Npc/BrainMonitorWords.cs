using System;
using System.Collections.Generic;
using System.Linq;
using Loreman.Npc;
using UnityEngine;

namespace Loreman.Dialogues.Editor
{
    // What the Brain Monitor says in words and how it arranges itself. All of it decides from plain data and draws nothing, so it is tested without a window.

    /// <summary>How an NPC is, for the colour of the “now” banner.</summary>
    internal enum BrainNowTone
    {
        Running,
        Waiting,
        Paused,
        Trouble,
    }

    /// <summary>What an NPC is doing right now, as a person says it: the state, what happens in it, and what led there.</summary>
    internal sealed class BrainNow
    {
        /// <summary>The state (“Patrol › Rest”); the states of the branches of a parallel with “+” between.</summary>
        public string Title = string.Empty;

        /// <summary>“Talk running · 3.0 s”.</summary>
        public string Doing = string.Empty;

        /// <summary>One word for the badge.</summary>
        public string Badge = string.Empty;

        public BrainNowTone Tone;

        /// <summary>What is worth knowing besides, one sentence each, the most urgent first.</summary>
        public readonly List<string> Notes = new List<string>();

        public static BrainNow Of(NpcSnapshot snap)
        {
            var now = new BrainNow { Tone = BrainNowTone.Running, Badge = "Running" };
            if (!snap.Started)
            {
                now.Title = "Not started yet";
                now.Doing = "It enters its first state on its first tick.";
                now.Badge = "Waiting";
                now.Tone = BrainNowTone.Waiting;
            }
            else
            {
                now.Title = snap.Leaves.Count == 0 ? "(no state)" : string.Join("  +  ", snap.Leaves.Select(l => BrainWords.Path(l.Path)));
                if (snap.Leaves.Count == 1) now.Doing = DoingOf(snap.Leaves[0]);
                else now.Doing = string.Join("   |   ", snap.Leaves.Select(l => l.Name + ": " + DoingOf(l)));
                if (snap.Leaves.Any(l => l.Status == NpcFrameStatus.Failed))
                {
                    now.Badge = "Failed";
                    now.Tone = BrainNowTone.Trouble;
                }
                else if (snap.Leaves.Count > 0 && snap.Leaves.All(l => l.Status == NpcFrameStatus.Waiting))
                {
                    now.Badge = "Waiting";
                    now.Tone = BrainNowTone.Waiting;
                }
                else if (snap.Leaves.Count > 0 && snap.Leaves.All(l => l.Status == NpcFrameStatus.Succeeded))
                {
                    now.Badge = "Done";
                    now.Tone = BrainNowTone.Waiting;
                }
            }

            if (snap.WorldPaused)
            {
                now.Badge = "Paused";
                now.Tone = BrainNowTone.Paused;
                now.Notes.Add("The world is paused. Step lets it think once, Resume lets it run.");
            }
            if (snap.InstancePaused)
            {
                now.Badge = "Held";
                now.Tone = BrainNowTone.Paused;
                now.Notes.Add("A tool holds this NPC: it does not tick (NpcInstance.Paused).");
            }
            if (!snap.Observed) now.Notes.Add("Reasons are not recorded yet: they appear after its next tick.");
            if (snap.OverBudget)
            {
                now.Badge = "Looping?";
                now.Tone = BrainNowTone.Trouble;
                now.Notes.Add("The last tick used all " + NpcLimits.TransitionsPerTick + " transitions: look for states that hand over to each other at once.");
            }
            if (snap.Interrupts.Count > 0)
            {
                var last = snap.Interrupts[snap.Interrupts.Count - 1];
                var aside = new List<string>();
                Leaves(last.Suspended, aside);
                var more = snap.Interrupts.Count - 1;
                now.Notes.Add("Interrupted " + string.Join(" + ", aside) + ": it goes back there on “Back”" + (more > 0 ? " (" + more + " more waiting)" : string.Empty) + ".");
            }
            var came = CameBy(snap);
            if (came.Length > 0) now.Notes.Add(came);
            if (snap.Started && snap.TickClass == NpcTickClass.Asleep && !snap.Scheduled) now.Notes.Add("Asleep: only an event (or a timer of its brain) wakes it.");
            if (snap.RestoreSummary.Length > 0) now.Notes.Add("Restored from a save: " + snap.RestoreSummary.Replace('\n', ' '));
            return now;
        }

        private static string DoingOf(NpcFrameInfo leaf)
        {
            var time = BrainMonitorLook.Seconds(leaf.TimeInState);
            var action = leaf.Action.Length > 0 ? leaf.Action : "its action";
            var outcome = leaf.Outcome.Length > 0 ? " (" + leaf.Outcome + ")" : string.Empty;
            switch (leaf.Status)
            {
                case NpcFrameStatus.Waiting: return "waiting for an arrow · " + time;
                case NpcFrameStatus.Succeeded: return action + " succeeded" + outcome + ", no arrow has taken it further · " + time;
                case NpcFrameStatus.Failed: return action + " failed" + outcome + ", no arrow has taken it further · " + time;
                default: return (leaf.Action.Length > 0 ? leaf.Action + " running" : "running") + " · " + time;
            }
        }

        private static void Leaves(NpcFrameInfo frame, List<string> into)
        {
            if (frame == null) return;
            if (frame.Children.Count == 0) into.Add(BrainWords.Path(frame.Path));
            foreach (var child in frame.Children) Leaves(child, into);
        }

        // the last thing in the history that moved the NPC
        private static string CameBy(NpcSnapshot snap)
        {
            for (var i = snap.History.Count - 1; i >= 0; i--)
            {
                var h = snap.History[i];
                if (h.Kind == NpcHistoryKind.Breakpoint) continue;
                var ago = BrainWords.Ago(snap.WorldTime, h.At);
                switch (h.Kind)
                {
                    case NpcHistoryKind.Started: return "Started " + ago + ".";
                    case NpcHistoryKind.Restarted: return "The brain ended and started again " + ago + ".";
                    case NpcHistoryKind.Forced: return "Put there by a tool " + ago + ".";
                    case NpcHistoryKind.Restored: return "Given back by a saved game " + ago + ".";
                    case NpcHistoryKind.Back: return "Went back to what it did before " + ago + ".";
                    default:
                        var from = h.FromName.Length > 0 ? "Left " + BrainWords.Path(h.FromName) : "Moved";
                        return from + " " + ago + BrainWords.Because(h) + ".";
                }
            }
            return string.Empty;
        }
    }

    /// <summary>Small words used in several places.</summary>
    internal static class BrainWords
    {
        /// <summary>“Patrol/Rest” as a person reads it: “Patrol › Rest”.</summary>
        public static string Path(string path) => string.IsNullOrEmpty(path) ? string.Empty : path.Replace("/", " › ");

        public static string Ago(double now, double at)
        {
            var seconds = Math.Max(0, now - at);
            return seconds < 0.05 ? "just now" : BrainMonitorLook.Seconds(seconds) + " ago";
        }

        /// <summary>“ on event Alarm”, “ when its action finished” (with a space before), or nothing.</summary>
        public static string Because(NpcHistoryInfo h)
        {
            if (h.Event.Length > 0) return " on event " + h.Event;
            switch (h.Trigger)
            {
                case "the state finished": return " because the state finished";
                case "condition": return " because its condition became true";
                default: return string.Empty;
            }
        }

        /// <summary>The action of a state with what it acts on: “StartChain “The lost ring””; the name alone when it is about nothing of the project, empty without an action.</summary>
        public static string Action(BrainProgram program, int state, NpcNameResolver names)
        {
            var action = program.State(state).Action;
            if (action == null) return string.Empty;
            var text = action.Name;
            foreach (var argument in NpcInspector.Arguments(program, state, names))
            {
                if (argument.Value.AsId == Guid.Empty) continue;
                var shown = NpcInspector.Describe(argument.Value, names);
                // a name in quotes; a short id, which is all there is without the catalog, as it is
                text += " " + (shown == NpcInspector.Describe(argument.Value) ? shown : "“" + shown + "”");
            }
            return text;
        }

        /// <summary>Every argument of the action of a state, a line each, with the full ids; empty without arguments.</summary>
        public static string Arguments(BrainProgram program, int state, NpcNameResolver names) =>
            string.Join("\n", NpcInspector.Arguments(program, state, names).Select(a => a.Name + " = " + a.Text + (a.Value.AsId == Guid.Empty ? string.Empty : "   (id " + a.Value.AsId.ToString("D") + ")")));

        /// <summary>A condition short enough for the words of an arrow: the kind of a named thing is left out and a long name is cut.</summary>
        public static string Compact(string condition)
        {
            if (string.IsNullOrEmpty(condition) || condition.IndexOf('“') < 0) return condition;
            foreach (var kind in new[] { "Quest chain “", "Quest “", "Item “", "Dialogue “", "Speaker “", "Marker “", "Npc “" }) condition = condition.Replace(kind, "“");
            var text = new System.Text.StringBuilder(condition.Length);
            for (var i = 0; i < condition.Length; i++)
            {
                var end = condition[i] == '“' ? condition.IndexOf('”', i + 1) : -1;
                if (end < 0)
                {
                    text.Append(condition[i]);
                    continue;
                }
                var name = condition.Substring(i + 1, end - i - 1);
                text.Append('“').Append(name.Length > ShortName ? name.Substring(0, ShortName - 1).TrimEnd() + "…" : name).Append('”');
                i = end;
            }
            return text.ToString();
        }

        private const int ShortName = 16;

        /// <summary>What happened, without when: “Rest → Chat”.</summary>
        public static string Moment(NpcHistoryInfo h)
        {
            var from = Path(h.FromName);
            var to = Path(h.ToName);
            switch (h.Kind)
            {
                case NpcHistoryKind.Started: return "started in " + to;
                case NpcHistoryKind.Restarted: return "started again" + (to.Length > 0 ? " in " + to : string.Empty);
                case NpcHistoryKind.Forced: return "you put it in " + to;
                case NpcHistoryKind.Restored: return "restored" + (to.Length > 0 ? " to " + to : string.Empty);
                case NpcHistoryKind.Breakpoint: return "breakpoint at " + to;
                case NpcHistoryKind.Back: return (from.Length > 0 ? from + " → " : string.Empty) + "back";
                default: return (from.Length > 0 ? from + " → " : "→ ") + to;
            }
        }

        /// <summary>What triggered it, short: “on Alarm”, “finished”, “condition”.</summary>
        public static string Why(NpcHistoryInfo h)
        {
            if (h.Event.Length > 0) return "on " + h.Event;
            if (h.Kind != NpcHistoryKind.Transition && h.Kind != NpcHistoryKind.Interrupt && h.Kind != NpcHistoryKind.Back) return string.Empty;
            return h.Trigger == "the state finished" ? "finished" : h.Trigger == "condition" ? "condition" : string.Empty;
        }
    }

    /// <summary>What an empty part of the window says: what is going on, and what to do about it.</summary>
    internal sealed class BrainMonitorEmpty
    {
        public string Title = string.Empty;
        public string Body = string.Empty;

        /// <summary>The words of a button that gets the person further; empty: none.</summary>
        public string Action = string.Empty;

        public const string Play = "Enter Play Mode";

        public static BrainMonitorEmpty NotPlaying(int sceneBrains, int sceneProblems)
        {
            var scene = sceneProblems > 0 ? "Below: what is wrong in the open scene(s). Click a row to select the object, and fix it before you press Play."
                : sceneBrains > 0 ? "No problem found in the " + sceneBrains + " NPC Brain(s) of the open scene(s)."
                : "The open scene(s) have no NPC Brain yet: select an object, then Add Component → Loreman → NPC → NPC Brain.";
            return new BrainMonitorEmpty { Title = "Press Play to see what your NPCs think", Body = "While the game runs you see here what each NPC does, why it does not do something else, and what just happened.\n" + scene, Action = Play };
        }

        public static BrainMonitorEmpty For(BrainMonitorStatus status, bool selectionLost)
        {
            switch (status)
            {
                case BrainMonitorStatus.NoWorld:
                    return new BrainMonitorEmpty
                    {
                        Title = "Waiting for the first NPC",
                        Body = "No world of NPCs exists yet. One is made when an object with an NPC Brain starts.\nDo you make your own NpcWorld in code? Call NpcWorlds.Watch(world) to see it here.",
                    };
                case BrainMonitorStatus.NoNpcs:
                    return new BrainMonitorEmpty
                    {
                        Title = "This world has no NPCs yet",
                        Body = "Still loading? They appear here by themselves.\nOtherwise add an NPC Brain with an NPC picked to an object of the scene, or call world.Spawn(...). Stop the game to see what the scene check says.",
                    };
                default:
                    return selectionLost
                        ? new BrainMonitorEmpty { Title = "That NPC is gone", Body = "It was taken out of the world (its object was disabled or destroyed). Pick another in the list." }
                        : new BrainMonitorEmpty { Title = "Pick an NPC", Body = "Click one in the list on the left, or select its object in the Hierarchy." };
            }
        }
    }

    /// <summary>Where the “why” panel goes: beside the graph, below it, or instead of it (a tab).</summary>
    internal enum BrainMonitorLayout
    {
        Beside,
        Below,
        Tabs,
    }

    internal enum BrainShortcut
    {
        None,
        Pause,
        Step,
        FrameCurrent,
        FrameAll,
        Back,
    }

    internal enum BrainRowMarker
    {
        None,
        Interrupted,
        Held,
        Looping,
        Failed,
    }

    internal static class BrainMonitorRules
    {
        public const float BesideWidth = 760;
        public const float BelowHeight = 620;

        /// <summary>By the room the selected NPC has (not the whole window). Unknown sizes count as wide.</summary>
        public static BrainMonitorLayout LayoutFor(float width, float height)
        {
            if (float.IsNaN(width) || width <= 0) return BrainMonitorLayout.Beside;
            if (width >= BesideWidth) return BrainMonitorLayout.Beside;
            return !float.IsNaN(height) && height >= BelowHeight ? BrainMonitorLayout.Below : BrainMonitorLayout.Tabs;
        }

        /// <summary>The width of the panel beside the graph.</summary>
        public static float PanelWidth(float width) => float.IsNaN(width) ? 340 : Mathf.Clamp(width * 0.32f, 300, 440);

        /// <param name="typing">The keyboard is in a text field.</param>
        /// <param name="onControl">A button or a toggle has the focus: Space is its own.</param>
        public static BrainShortcut ShortcutFor(KeyCode key, bool modifiers, bool typing, bool onControl)
        {
            if (modifiers || typing) return BrainShortcut.None;
            switch (key)
            {
                case KeyCode.Space: return onControl ? BrainShortcut.None : BrainShortcut.Pause;
                case KeyCode.S: return BrainShortcut.Step;
                case KeyCode.F: return BrainShortcut.FrameCurrent;
                case KeyCode.A: return BrainShortcut.FrameAll;
                case KeyCode.Escape: return BrainShortcut.Back;
                default: return BrainShortcut.None;
            }
        }

        /// <summary>What in the list is worth a look about an NPC. Cheap: asked for the rows that are drawn.</summary>
        public static BrainRowMarker MarkerOf(NpcInstance instance)
        {
            if (instance.IsRemoved) return BrainRowMarker.None;
            if (instance.HasFailedState()) return BrainRowMarker.Failed;
            if (instance.SpentTransitionBudget) return BrainRowMarker.Looping;
            if (instance.Paused) return BrainRowMarker.Held;
            return instance.InterruptDepth > 0 ? BrainRowMarker.Interrupted : BrainRowMarker.None;
        }

        public static string Word(BrainRowMarker marker)
        {
            switch (marker)
            {
                case BrainRowMarker.Failed: return "failed";
                case BrainRowMarker.Looping: return "looping?";
                case BrainRowMarker.Held: return "held";
                case BrainRowMarker.Interrupted: return "interrupted";
                default: return string.Empty;
            }
        }

        public static string Explain(BrainRowMarker marker)
        {
            switch (marker)
            {
                case BrainRowMarker.Failed: return "An action failed and no arrow has taken the NPC out of that state.";
                case BrainRowMarker.Looping: return "Its last tick used all the transitions a tick may make.";
                case BrainRowMarker.Held: return "A tool holds it: it does not tick.";
                case BrainRowMarker.Interrupted: return "Something interrupted it: what it did before waits for “Back”.";
                default: return string.Empty;
            }
        }

        /// <summary>The memory grouped as a person thinks of it: of this NPC, of the brain, of all NPCs, then the parameters (read only). Stable within a group.</summary>
        public static List<NpcVariableInfo> ByScope(IReadOnlyList<NpcVariableInfo> variables) => variables.OrderBy(v => Rank(v.Scope)).ThenBy(v => v.Index).ToList();

        private static int Rank(NpcScope scope) => scope == NpcScope.Npc ? 0 : scope == NpcScope.Local ? 1 : scope == NpcScope.Shared ? 2 : 3;

        public static string GroupOf(NpcScope scope)
        {
            switch (scope)
            {
                case NpcScope.Npc: return "This NPC";
                case NpcScope.Local: return "This brain (local)";
                case NpcScope.Shared: return "Shared by all NPCs";
                default: return "Parameters (read only)";
            }
        }
    }
}
