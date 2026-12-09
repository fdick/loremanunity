using System.Collections.Generic;
using System.Linq;
using Loreman.Npc;

namespace Loreman.Dialogues.Editor
{
    /// <summary>One transition as seen from a state.</summary>
    internal readonly struct BrainStateArrow
    {
        public BrainStateArrow(int transition, int anchor, int other)
        {
            Transition = transition;
            Anchor = anchor;
            Other = other;
        }

        public int Transition { get; }

        /// <summary>The state the arrow is told from (the picked one, or one around it): what is beside it needs no path.</summary>
        public int Anchor { get; }

        /// <summary>The state at the other end; -1 for “Any time” and “Resume”.</summary>
        public int Other { get; }
    }

    /// <summary>Arrows that are not the state's own, under a line that says why they count. A group without arrows is only that line.</summary>
    internal sealed class BrainStateGroup
    {
        public string Label = string.Empty;
        public string Detail = string.Empty;

        /// <summary>Arrows of the states around it (or into them), which apply to this one too: not about this state itself, so they are shown apart, folded away.</summary>
        public bool Inherited;

        public readonly List<BrainStateArrow> Arrows = new List<BrainStateArrow>();
    }

    /// <summary>
    /// What leads into a state and out of it: its own transitions, one by one, and apart from them those of the states around it that apply to it too. From the program alone.
    /// </summary>
    internal sealed class BrainStateLinks
    {
        public readonly List<BrainStateArrow> In = new List<BrainStateArrow>();
        public readonly List<BrainStateArrow> Out = new List<BrainStateArrow>();
        public readonly List<BrainStateGroup> InAround = new List<BrainStateGroup>();
        public readonly List<BrainStateGroup> OutAround = new List<BrainStateGroup>();

        public static BrainStateLinks Of(BrainProgram program, int state)
        {
            var links = new BrainStateLinks();
            if (state <= 0 || state >= program.StateCount) return links;
            for (var i = 0; i < program.TransitionCount; i++)
            {
                var t = program.Transition(i);
                var global = t.Kind == NpcTransitionKind.Global;
                if (t.To == state) links.In.Add(new BrainStateArrow(i, state, global ? -1 : t.From));
                if (!global && t.From == state) links.Out.Add(new BrainStateArrow(i, state, t.To));
            }
            links.Entries(program, state);
            if (program.State(state).Kind == NpcStateKind.Exit) links.AfterExit(program, state);
            else links.Around(program, state);
            return links;
        }

        private static string Name(BrainProgram program, int state) => BrainWords.Path(program.State(state).Path);

        // entering a state around it enters it too: when it is where that one begins (or may have been left)
        private void Entries(BrainProgram program, int state)
        {
            var level = program.State(program.State(state).Parent);
            if (level.Kind != NpcStateKind.Parallel && level.StartChild == state)
                InAround.Add(new BrainStateGroup
                {
                    Label = "Start of " + (level.Index == 0 ? "the brain" : Name(program, level.Index)),
                    Detail = "The NPC is here when " + (level.Index == 0 ? "the brain" : Name(program, level.Index)) + " is entered or starts again: no arrow is needed.",
                });

            for (var child = state; program.State(child).Parent > 0; child = program.State(child).Parent)
            {
                var around = program.State(program.State(child).Parent);
                string how;
                if (around.Kind == NpcStateKind.Parallel) how = "runs this branch";
                else if (around.StartChild == child) how = "starts here";
                else if ((around.Flags & NpcStateFlags.Resume) != 0) how = "remembers its step";
                else break;
                var group = new BrainStateGroup
                {
                    Label = "Into " + Name(program, around.Index) + " (" + how + ")", Inherited = true,
                    Detail = "These lead into " + Name(program, around.Index) + ", around this state, which " + how + ".",
                };
                for (var i = 0; i < program.TransitionCount; i++)
                {
                    var t = program.Transition(i);
                    if (t.To == around.Index) group.Arrows.Add(new BrainStateArrow(i, around.Index, t.Kind == NpcTransitionKind.Global ? -1 : t.From));
                }
                if (group.Arrows.Count > 0) InAround.Add(group);
            }
        }

        // the order of the engine, from the outermost in: the “any time” arrows of a level, then those of its state
        private void Around(BrainProgram program, int state)
        {
            var path = new List<int>();
            for (var s = state; s > 0; s = program.State(s).Parent) path.Add(s);
            path.Reverse();
            var level = 0;
            foreach (var child in path)
            {
                var any = new BrainStateGroup
                {
                    Label = "Any time" + (level == 0 ? string.Empty : " in " + Name(program, level)), Inherited = true,
                    Detail = "“Any time” arrows of " + (level == 0 ? "the brain" : Name(program, level)) + ": checked while the NPC is in this state too.",
                };
                for (var i = 0; i < program.TransitionCount; i++)
                {
                    var t = program.Transition(i);
                    // one that leads to this very state is listed as a way in
                    if (t.Kind == NpcTransitionKind.Global && t.Level == level && t.To != state) any.Arrows.Add(new BrainStateArrow(i, child, t.To));
                }
                if (any.Arrows.Count > 0) OutAround.Add(any);
                if (child == state) break;

                var of = new BrainStateGroup
                {
                    Label = "From " + Name(program, child), Inherited = true,
                    Detail = "Arrows of " + Name(program, child) + ", around this state: they leave this state with it.",
                };
                for (var i = 0; i < program.TransitionCount; i++)
                {
                    var t = program.Transition(i);
                    if (t.Kind != NpcTransitionKind.Global && t.From == child) of.Arrows.Add(new BrainStateArrow(i, child, t.To));
                }
                if (of.Arrows.Count > 0) OutAround.Add(of);
                level = child;
            }
        }

        // nothing leaves an exit: it ends the level it was entered in, and what waits for that result goes on
        private void AfterExit(BrainProgram program, int state)
        {
            var exit = program.State(state);
            // an exit further out ends the level the arrow to it belongs to, not its own
            var levels = In.Select(a => program.Transition(a.Transition).Level).Distinct().ToList();
            if (levels.Count == 0) levels.Add(exit.Parent);
            foreach (var level in levels)
            {
                var named = exit.ExitIndex;
                var at = level;
                while (true)
                {
                    if (at == 0)
                    {
                        Ending("Then the brain starts again", "The exit ends the brain: it begins anew at its start.");
                        break;
                    }
                    var node = at;
                    var around = program.State(program.State(at).Parent);
                    if (around.Kind == NpcStateKind.Parallel)
                    {
                        if (around.FirstChild != at)
                        {
                            Ending("Ends the side branch " + Name(program, at) + ": it only stops", "Only the main branch ends " + Name(program, around.Index) + ".");
                            break;
                        }
                        node = around.Index;
                    }
                    var then = new BrainStateGroup { Label = "Ends " + Name(program, node) + ", then", Detail = "The exit ends " + Name(program, node) + ": these wait for that result." };
                    for (var i = 0; i < program.TransitionCount; i++)
                    {
                        var t = program.Transition(i);
                        if (t.Kind == NpcTransitionKind.Finish && t.From == node && Matches(t, exit.ExitStatus, named)) then.Arrows.Add(new BrainStateArrow(i, node, t.To));
                    }
                    if (then.Arrows.Count > 0)
                    {
                        if (OutAround.All(g => g.Label != then.Label)) OutAround.Add(then);
                        break;
                    }
                    // a named exit travels on through composites and parallels, not out of a sub-brain
                    var kind = program.State(node).Kind;
                    if (kind != NpcStateKind.Composite && kind != NpcStateKind.Parallel) named = -1;
                    at = program.State(node).Parent;
                }
            }
        }

        private void Ending(string label, string detail)
        {
            if (OutAround.All(g => g.Label != label)) OutAround.Add(new BrainStateGroup { Label = label, Detail = detail });
        }

        private static bool Matches(BrainTransition t, NpcStatus status, int named)
        {
            switch (t.On)
            {
                case NpcFinishOn.Any: return true;
                case NpcFinishOn.Success: return status == NpcStatus.Success;
                case NpcFinishOn.Failure: return status == NpcStatus.Failure;
                case NpcFinishOn.Exit: return status == NpcStatus.Success && named == t.OnIndex;
                default: return false; // outcomes belong to actions, and an exit has none
            }
        }
    }
}
