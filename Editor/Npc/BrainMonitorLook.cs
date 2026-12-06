using Loreman.Npc;
using UnityEngine;

namespace Loreman.Dialogues.Editor
{
    /// <summary>The colours and short words the Brain Monitor puts on what a transition answered and what a state is doing. Kept apart from the window so that every answer is known to have both.</summary>
    internal static class BrainMonitorLook
    {
        public static Color Colour(NpcTransitionVerdict verdict)
        {
            switch (verdict)
            {
                case NpcTransitionVerdict.Fired: return new Color32(0x6f, 0xd1, 0x7a, 0xff);
                case NpcTransitionVerdict.ConditionFalse: return new Color32(0xa6, 0xb0, 0xc0, 0xff);
                case NpcTransitionVerdict.ConditionUnavailable: return new Color32(0xc9, 0x9c, 0xe0, 0xff);
                case NpcTransitionVerdict.NoEvent:
                case NpcTransitionVerdict.EventNotMatched: return new Color32(0xc9, 0xcd, 0xd4, 0xff);
                case NpcTransitionVerdict.BlockedByCooldown: return new Color32(0xf0, 0xb0, 0x5a, 0xff);
                case NpcTransitionVerdict.BlockedByMaxFires: return new Color32(0xf0, 0x90, 0x5a, 0xff);
                case NpcTransitionVerdict.BlockedByUninterruptible: return new Color32(0xff, 0x6b, 0x6b, 0xff);
                case NpcTransitionVerdict.OverBudget: return new Color32(0xe8, 0xd3, 0x5a, 0xff);
                case NpcTransitionVerdict.AlreadyThere:
                case NpcTransitionVerdict.InterruptBlocked:
                case NpcTransitionVerdict.StackFull: return new Color32(0xf0, 0x8a, 0x8a, 0xff);
                case NpcTransitionVerdict.KeepsState: return new Color32(0x5a, 0xb0, 0xff, 0xff);
                case NpcTransitionVerdict.Outranked:
                case NpcTransitionVerdict.FinishNotMatched: return new Color32(0x9a, 0x9f, 0xa8, 0xff);
                case NpcTransitionVerdict.Halted: return new Color32(0x80, 0x80, 0x80, 0xff);
                case NpcTransitionVerdict.Suspended: return new Color32(0x70, 0x78, 0x88, 0xff);
                default: return new Color32(0x55, 0x58, 0x5e, 0xff);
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
