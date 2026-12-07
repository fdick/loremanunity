using Loreman.Npc;
using UnityEngine;

namespace Loreman.Dialogues.Editor
{
    /// <summary>The colours and short words the Brain Monitor puts on what a transition answered and what a state is doing. Kept apart from the window so that every answer is known to have both.</summary>
    internal static class BrainMonitorLook
    {
        // the colours of the six things an answer can mean to somebody who waits for it (the badges of the window are tinted the same)
        public static readonly Color Taken = new Color32(0x6f, 0xd1, 0x7a, 0xff);
        public static readonly Color Ready = new Color32(0x5a, 0xb0, 0xff, 0xff);
        public static readonly Color Waiting = new Color32(0xc9, 0xcd, 0xd4, 0xff);
        public static readonly Color False = new Color32(0xf0, 0xa0, 0x4a, 0xff);
        public static readonly Color Blocked = new Color32(0xff, 0x6b, 0x6b, 0xff);
        public static readonly Color Idle = new Color32(0x80, 0x86, 0x92, 0xff);

        public static Color Colour(NpcTransitionVerdict verdict)
        {
            switch (verdict)
            {
                case NpcTransitionVerdict.Fired: return Taken;
                case NpcTransitionVerdict.KeepsState:
                case NpcTransitionVerdict.OverBudget: return Ready;
                case NpcTransitionVerdict.NoEvent:
                case NpcTransitionVerdict.EventNotMatched: return Waiting;
                case NpcTransitionVerdict.ConditionFalse:
                case NpcTransitionVerdict.FinishNotMatched: return False;
                case NpcTransitionVerdict.ConditionUnavailable:
                case NpcTransitionVerdict.BlockedByCooldown:
                case NpcTransitionVerdict.BlockedByMaxFires:
                case NpcTransitionVerdict.BlockedByUninterruptible:
                case NpcTransitionVerdict.InterruptBlocked:
                case NpcTransitionVerdict.StackFull: return Blocked;
                default: return Idle;
            }
        }

        public static string Word(NpcTransitionVerdict verdict)
        {
            switch (verdict)
            {
                case NpcTransitionVerdict.Fired: return "fired";
                case NpcTransitionVerdict.ConditionFalse: return "false";
                case NpcTransitionVerdict.ConditionUnavailable: return "no answer";
                case NpcTransitionVerdict.NoEvent: return "no event";
                case NpcTransitionVerdict.EventNotMatched: return "other event";
                case NpcTransitionVerdict.BlockedByCooldown: return "cooldown";
                case NpcTransitionVerdict.BlockedByMaxFires: return "max fires";
                case NpcTransitionVerdict.BlockedByUninterruptible: return "protected";
                case NpcTransitionVerdict.OverBudget: return "over budget";
                case NpcTransitionVerdict.AlreadyThere: return "already there";
                case NpcTransitionVerdict.InterruptBlocked: return "blocked";
                case NpcTransitionVerdict.StackFull: return "stack full";
                case NpcTransitionVerdict.KeepsState: return "keeps";
                case NpcTransitionVerdict.Outranked: return "outranked";
                case NpcTransitionVerdict.FinishNotMatched: return "other result";
                case NpcTransitionVerdict.Halted: return "halted";
                case NpcTransitionVerdict.Suspended: return "put aside";
                default: return "not judged";
            }
        }

        public static Color Colour(NpcFrameStatus status)
        {
            switch (status)
            {
                case NpcFrameStatus.Running: return new Color32(0x5a, 0xb0, 0xff, 0xff);
                case NpcFrameStatus.Waiting: return new Color32(0xe8, 0xc1, 0x5a, 0xff);
                case NpcFrameStatus.Succeeded: return new Color32(0x6f, 0xd1, 0x7a, 0xff);
                default: return new Color32(0xff, 0x6b, 0x6b, 0xff);
            }
        }

        public static string Word(NpcFrameStatus status) => status == NpcFrameStatus.Waiting ? "waiting" : status == NpcFrameStatus.Succeeded ? "succeeded" : status == NpcFrameStatus.Failed ? "failed" : "running";

        public static Color Colour(NpcScope scope)
        {
            switch (scope)
            {
                case NpcScope.Param: return new Color32(0xb4, 0x9c, 0xc4, 0xff);
                case NpcScope.Local: return new Color32(0x9a, 0xc8, 0xe8, 0xff);
                case NpcScope.Npc: return new Color32(0x9a, 0xe8, 0xb0, 0xff);
                default: return new Color32(0xe8, 0xc1, 0x5a, 0xff);
            }
        }

        public static string Word(NpcScope scope) => scope == NpcScope.Param ? "param" : scope == NpcScope.Local ? "local" : scope == NpcScope.Npc ? "npc" : "shared";

        public static Color Colour(NpcProblemSeverity severity) =>
            severity == NpcProblemSeverity.Error ? (Color)new Color32(0xff, 0x6b, 0x6b, 0xff) : severity == NpcProblemSeverity.Warning ? new Color32(0xe8, 0xc1, 0x5a, 0xff) : new Color32(0x9a, 0xc8, 0xe8, 0xff);

        /// <summary>Seconds as a person reads them: “0.4 s”, “2 min 5 s”.</summary>
        public static string Seconds(double seconds)
        {
            if (double.IsPositiveInfinity(seconds)) return "never";
            if (double.IsNegativeInfinity(seconds)) return "-";
            if (seconds < 0) seconds = 0;
            if (seconds < 100) return seconds.ToString("0.0#", System.Globalization.CultureInfo.InvariantCulture) + " s";
            var minutes = (int)(seconds / 60);
            return minutes + " min " + ((int)(seconds - minutes * 60)) + " s";
        }
    }
}
