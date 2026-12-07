using System;
using System.Collections.Generic;
using Loreman.Npc;
using UnityEngine;

namespace Loreman.Dialogues.Editor
{
    internal enum BrainGraphNodeKind : byte
    {
        /// <summary>A state with nothing inside: a block.</summary>
        State,

        /// <summary>A composite, a parallel or a sub-brain: a frame around what it holds.</summary>
        Frame,

        /// <summary>The “At any time” of a level: where the “any state” transitions start.</summary>
        AnyState,

        /// <summary>Where the transitions to “Back” of a level go.</summary>
        Back,
    }

    /// <summary>What a state is to the NPC now.</summary>
    internal enum BrainGraphMark : byte
    {
        None,
        Active,

        /// <summary>Active, with nothing active inside it: what the NPC does.</summary>
        Leaf,

        /// <summary>Put aside by an interrupt: it waits for its “Back”.</summary>
        Suspended,
    }

    /// <summary>How much of the words of a block is drawn at a zoom: the farther out, the less, so that what is left can be read.</summary>
    internal enum BrainGraphDetail : byte
    {
        /// <summary>Name, action and the line of what it does now.</summary>
        Full,

        /// <summary>Name (bigger) and the line of what it does now.</summary>
        Compact,

        /// <summary>The name only, as big as the block allows.</summary>
        Names,

        /// <summary>No words: the shape and colour. What the NPC does is named by a tag over the view.</summary>
        Shapes,
    }

    internal sealed class BrainGraphNode
    {
        public BrainGraphNodeKind Kind;

        /// <summary>The index of the state in the program; for “At any time” and “Back”, of the level they belong to.</summary>
        public int State;

        /// <summary>Where it is on the canvas.</summary>
        public Rect Rect;

        /// <summary>0 for the first level.</summary>
        public int Depth;

        public NpcStateKind StateKind;
        public bool ExitFails;
        public string Title = string.Empty;
        public string Subtitle = string.Empty;

        /// <summary>The arguments of its action, a line each, for the tooltip; empty without any.</summary>
        public string Details = string.Empty;

        // ── now ──

        public BrainGraphMark Mark;

        /// <summary>The time in the state and what it is doing; empty when the NPC is not in it.</summary>
        public string Live = string.Empty;

        public NpcFrameStatus Status;
        public bool Breakpoint;
        public bool Selected;

        /// <summary>An “At any time” or a “Back” whose arrows are all chips at their states: it is not drawn unless one of them is picked or pointed at.</summary>
        public bool Hidden;

        /// <summary>The NPC is in it, put it aside, can go to it from where it is, or the person picked it: what the focus does not dim.</summary>
        public bool Relevant;

        /// <summary>Goes up when something of it that is drawn changed.</summary>
        public int Version;

        public bool IsState => Kind == BrainGraphNodeKind.State || Kind == BrainGraphNodeKind.Frame;

        public override string ToString() => Kind + " " + Title;
    }

    /// <summary>
    /// A line of the graph: all the transitions from one block to another (the way back is a line of its own). Where it runs is found once for a program and its layout.
    /// </summary>
    internal sealed class BrainGraphLink
    {
        public BrainGraphNode From;
        public BrainGraphNode To;

        /// <summary>The level it is drawn in.</summary>
        public int Level;

        public readonly List<BrainGraphEdge> Edges = new List<BrainGraphEdge>(1);

        /// <summary>
        /// What is written on it: what it waits for; “×3” for three transitions drawn as one; the letter of its badge where there is no room (<see cref="Badge"/>); what its chip says.
        /// </summary>
        public string Words = string.Empty;

        /// <summary>Where its words are (the middle of them), on the line.</summary>
        public Vector2 LabelAt;

        /// <summary>How wide its words are; 0 without any.</summary>
        public float WordsWidth;

        public Rect WordsRect => Chip ? ChipRect : new Rect(LabelAt.x - WordsWidth * 0.5f, LabelAt.y - BrainGraphLattice.WordsHeight * 0.5f, WordsWidth, WordsWidth > 0 ? BrainGraphLattice.WordsHeight : 0);

        /// <summary>There was no room for its words: a letter stands on it, and the list of connections says which is which.</summary>
        public bool Badge;

        public string Letter = string.Empty;

        /// <summary>The ends and the corners of its way: runs across and upright only. For a chip they are found when it is first unfolded.</summary>
        public Vector2[] Corners;

        /// <summary>The way of an arrow that comes out of frames, before it reaches the level it is drawn in.</summary>
        internal List<Vector2> Inner;

        /// <summary>Where it runs across over another line, and hops.</summary>
        public readonly List<Vector2> Hops = new List<Vector2>();

        /// <summary>A way was found around everything between its ends (always, unless states lie on each other).</summary>
        public bool Routed;

        /// <summary>It runs on another line somewhere: there was no other way.</summary>
        public bool Shares;

        /// <summary>The line from end to end would be long: a chip with a short arrow stands at the state instead (an “At any time” or a “Back”).</summary>
        public bool Chip;

        /// <summary>Where the chip is; empty without one.</summary>
        public Rect ChipRect;

        /// <summary>The short arrow between the chip and its state.</summary>
        public Vector2[] ChipLine;

        internal System.Func<Vector2[]> Unfold;
        private Vector2[] _path;

        /// <summary>The line from end to end as it is drawn. For a chip: the line it stands for, drawn when the arrow is picked or pointed at.</summary>
        public Vector2[] Path => _path ?? (_path = Unfold != null ? Unfold() : BrainGraphLattice.Drawn(Corners, Hops));

        /// <summary>The line that is always drawn.</summary>
        public Vector2[] Line => Chip ? ChipLine : Path;

        internal void Move(Vector2 by)
        {
            LabelAt += by;
            if (Corners != null)
                for (var i = 0; i < Corners.Length; i++) Corners[i] += by;
            if (!Chip) return;
            ChipRect = new Rect(ChipRect.position + by, ChipRect.size);
            for (var i = 0; i < ChipLine.Length; i++) ChipLine[i] += by;
        }

        /// <summary>The transition that speaks for the line now: the picked one, one just taken, one that is checked now, else the first.</summary>
        public BrainGraphEdge Shown
        {
            get
            {
                var best = Edges[0];
                var rank = Rank(best);
                for (var i = 1; i < Edges.Count; i++)
                {
                    var r = Rank(Edges[i]);
                    if (r <= rank) continue;
                    best = Edges[i];
                    rank = r;
                }
                return best;
            }
        }

        private static float Rank(BrainGraphEdge e) =>
            e.Selected ? 100 : e.Flash > 0 ? 50 + e.Flash : e.Current ? e.Verdict == NpcTransitionVerdict.Fired ? 30 : e.Verdict == NpcTransitionVerdict.ConditionFalse ? 12 : e.Verdict == NpcTransitionVerdict.NoEvent ? 11 : 20 : 0;

        public bool Selected => Shown.Selected;

        public bool Current
        {
            get
            {
                foreach (var e in Edges)
                    if (e.Current) return true;
                return false;
            }
        }

        public float Flash
        {
            get
            {
                var most = 0f;
                foreach (var e in Edges) most = Mathf.Max(most, e.Flash);
                return most;
            }
        }

        public bool Touches(BrainGraphNode node) => From == node || To == node;

        public override string ToString() => From?.Title + " → " + To?.Title + " (" + Words + ")";
    }

    /// <summary>What an arrow is to the state the person picked.</summary>
    internal enum BrainGraphRole : byte
    {
        None,
        In,
        Out,

        /// <summary>Inherited: it leads into a state around the picked one.</summary>
        AroundIn,

        /// <summary>Inherited: it leaves from around the picked one.</summary>
        AroundOut,
    }

    /// <summary>A transition. Where it is drawn is the line (<see cref="Link"/>) it shares with the others between the same blocks.</summary>
    internal sealed class BrainGraphEdge
    {
        public int Transition;
        public NpcTransitionKind Kind;
        public BrainGraphNode From;
        public BrainGraphNode To;
        public BrainGraphLink Link;

        /// <summary>The state it is checked in: the one it leaves, or the level of “any state”.</summary>
        public int Owner;

        /// <summary>What it waits for, short.</summary>
        public string Label = string.Empty;

        /// <inheritdoc cref="BrainGraphLink.Words"/>
        public string Words => Link.Words;

        /// <inheritdoc cref="BrainGraphLink.Path"/>
        public Vector2[] Path => Link.Path;

        public bool Routed => Link.Routed;

        public bool Chip => Link.Chip;

        public Rect ChipRect => Link.ChipRect;

        public Vector2[] ChipLine => Link.ChipLine;

        public Vector2 LabelAt => Link.LabelAt;

        // ── now ──

        public NpcTransitionVerdict Verdict;

        /// <summary>The state it is checked in is active.</summary>
        public bool Current;

        /// <summary>The person picked this arrow.</summary>
        public bool Selected;

        public BrainGraphRole Role;

        /// <summary>1 right after the NPC took it, going down to 0.</summary>
        public float Flash;

        public int Version;

        /// <summary>The line that is always drawn.</summary>
        public Vector2[] Line => Link.Line;

        /// <summary>A point of <see cref="Line"/>: 0 its start, 1 its end, by length.</summary>
        public Vector2 PointAt(float t) => Along(Line, t);

        public static float Length(Vector2[] line)
        {
            var length = 0f;
            for (var i = 1; i < line.Length; i++) length += Vector2.Distance(line[i - 1], line[i]);
            return length;
        }

        private static Vector2 Along(Vector2[] line, float t)
        {
            var left = Length(line) * Mathf.Clamp01(t);
            for (var i = 1; i < line.Length; i++)
            {
                var step = Vector2.Distance(line[i - 1], line[i]);
                if (left <= step && step > 0) return Vector2.Lerp(line[i - 1], line[i], left / step);
                left -= step;
            }
            return line[line.Length - 1];
        }

        public override string ToString() => From?.Title + " → " + To?.Title + " (" + Label + ")";
    }

    /// <summary>The dot and short arrow into the state a level begins with.</summary>
    internal readonly struct BrainGraphStart
    {
        public BrainGraphStart(int level, int state, Vector2 from, Vector2 to)
        {
            Level = level;
            State = state;
            From = from;
            To = to;
        }

        public int Level { get; }

        public int State { get; }

        public Vector2 From { get; }

        public Vector2 To { get; }
    }

    /// <summary>
    /// The brain of an NPC as a graph: where every block, frame and arrow is, and what each shows now. The places are those of Loreman's graph editor when the build brought them (each level is
    /// a canvas of its own there: here a composite is a frame around its level); a level without places (a brain written in code, an older build) is arranged in columns from its start. States
    /// are moved apart, keeping their order, rows and columns, as far as the arrows and their words need (<c>BrainGraphLayout.cs</c>; the arrows run on <see cref="BrainGraphLattice"/>). It
    /// draws nothing (<see cref="BrainGraphView"/> does), and reads what the NPC recorded; it asks nothing of the game.
    /// </summary>
    internal sealed partial class BrainGraphModel
    {
        // the sizes are whole steps of the lattice the arrows run on, near those of Loreman's graph editor
        public const float CardWidth = 256;
        public const float CardHeight = 80;
        public const float ExitWidth = 160;
        public const float ExitHeight = 48;
        public const float FramePadding = 16;
        public const float FrameHeader = 64;
        public const float AnyWidth = 160;
        public const float BackWidth = 128;
        public const float MarkerHeight = 48;

        // where Loreman's editor puts “At any time” and “Back” beside the states of a level
        private const float AnyOffset = 304;
        private const float BackGap = 96;

        private const float Margin = 48;
        private const float StartLength = 26;
        private const float ColumnGap = 128;
        private const float RowGap = 48;
        private const int ColumnsInABand = 8;
        private const int RowsInAColumn = 10;
        private const int LabelLength = 24;

        // a name is why the label is read: it gets more room than an id would
        private const int NamedLabelLength = 34;

        // an “At any time” or “Back” arrow that would be longer than this becomes a chip
        private const float NearLength = 260;

        private const double FlashSeconds = 1.2;

        private BrainGraphNode[] _states;
        private NpcNameResolver _names;
        private readonly Dictionary<int, BrainGraphNode> _any = new Dictionary<int, BrainGraphNode>();
        private readonly Dictionary<int, BrainGraphNode> _back = new Dictionary<int, BrainGraphNode>();
        private BrainGraphEdge[] _edges;
        private double[] _flashUntil;
        private long _seen = -1;
        private BrainGraphRole[] _roles;
        private int _rolesOf = -1;

        public BrainProgram Program { get; private set; }

        /// <summary>A state is picked: the arrows say whether they lead into it or out of it.</summary>
        public bool ShowsRoles => _rolesOf > 0;

        /// <summary>The places the graph was made with (null: none).</summary>
        public IReadOnlyDictionary<long, Vector2> Places { get; private set; }

        /// <summary>The frames, outer before inner.</summary>
        public List<BrainGraphNode> Frames { get; } = new List<BrainGraphNode>();

        /// <summary>The blocks and markers.</summary>
        public List<BrainGraphNode> Blocks { get; } = new List<BrainGraphNode>();

        public IReadOnlyList<BrainGraphEdge> Edges => _edges;

        public List<BrainGraphStart> Starts { get; } = new List<BrainGraphStart>();

        /// <summary>The size of the canvas: everything lies between (0, 0) and it.</summary>
        public Vector2 Size { get; private set; }

        /// <summary>How many levels were drawn by Loreman's places, and how many had to be arranged.</summary>
        public int PlacedLevels { get; private set; }

        public int ArrangedLevels { get; private set; }

        /// <summary>The NPC is in some state, so there is something to focus on.</summary>
        public bool HasActive => ActiveSignature.Length > 0;

        /// <summary>The detail the blocks are drawn with at a zoom.</summary>
        public static BrainGraphDetail DetailAt(float zoom) =>
            zoom >= 0.72f ? BrainGraphDetail.Full : zoom >= 0.48f ? BrainGraphDetail.Compact : zoom >= 0.24f ? BrainGraphDetail.Names : BrainGraphDetail.Shapes;

        /// <summary>Whether the words of an arrow are drawn. With focus (and an NPC that is somewhere) only the arrows that can fire now, one just taken and the picked one speak; the others say theirs when hovered.</summary>
        public bool ShowsLabel(BrainGraphEdge edge, float zoom, bool focus)
        {
            var link = edge.Link;
            if (link.Chip) return zoom >= (link.Selected ? 0.24f : 0.3f); // the chip is the arrow
            if (link.WordsWidth <= 0) return false;
            if (link.Selected) return zoom >= 0.24f;
            if (!focus || !HasActive) return zoom >= 0.5f;
            return zoom >= 0.4f && (link.Current || link.Flash > 0);
        }

        /// <summary>The block or marker at a point of the canvas, or the frame whose header is there; null for none.</summary>
        public BrainGraphNode NodeAt(Vector2 point)
        {
            foreach (var node in Blocks)
                if (!node.Hidden && node.Rect.Contains(point)) return node;
            for (var i = Frames.Count - 1; i >= 0; i--) // the inner ones come later
                if (new Rect(Frames[i].Rect.position, new Vector2(Frames[i].Rect.width, FrameHeader)).Contains(point)) return Frames[i];
            return null;
        }

        /// <summary>Changes when the NPC is in other states than before.</summary>
        public string ActiveSignature { get; private set; } = string.Empty;

        /// <summary>The block of a state (null for the root, state 0).</summary>
        public BrainGraphNode Node(int state) => state > 0 && state < _states.Length ? _states[state] : null;

        public BrainGraphNode AnyState(int level) => _any.TryGetValue(level, out var node) ? node : null;

        public BrainGraphNode Back(int level) => _back.TryGetValue(level, out var node) ? node : null;

        // ── making it ──

        /// <param name="places">The places of the states by their keys, as the build brought them, or null.</param>
        /// <param name="conditionOf">The condition of a transition in words, for the label of one that waits for nothing else; null: “if …”.</param>
        /// <param name="names">What the arguments of the actions are named by; null: by their short ids.</param>
        public static BrainGraphModel Build(BrainProgram program, IReadOnlyDictionary<long, Vector2> places = null, Func<int, string> conditionOf = null, NpcNameResolver names = null)
        {
            if (program == null) throw new ArgumentNullException(nameof(program));
            var model = new BrainGraphModel { Program = program, Places = places, _names = names };
            model.MakeNodes();
            model.MakeEdges(conditionOf);
            model.LayOut();
            return model;
        }

        private BrainGraphNode Marker(BrainGraphNodeKind kind, int level, Rect rect, int depth, string title)
        {
            var node = new BrainGraphNode { Kind = kind, State = level, Rect = rect, Depth = depth, Title = title };
            Blocks.Add(node);
            return node;
        }

        private static BrainGraphNode Make(BrainState state, Rect rect, int depth)
        {
            var node = new BrainGraphNode
            {
                Kind = state.ChildCount > 0 ? BrainGraphNodeKind.Frame : BrainGraphNodeKind.State,
                State = state.Index, StateKind = state.Kind, Rect = rect, Depth = depth, Title = state.Name ?? string.Empty,
                ExitFails = state.Kind == NpcStateKind.Exit && state.ExitStatus == NpcStatus.Failure,
            };
            switch (state.Kind)
            {
                case NpcStateKind.Composite: node.Subtitle = "composite"; break;
                case NpcStateKind.Parallel: node.Subtitle = "parallel"; break;
                case NpcStateKind.SubBrain: node.Subtitle = "sub-brain"; break;
                case NpcStateKind.Exit: node.Subtitle = state.ExitIndex >= 0 ? "named exit" : node.ExitFails ? "exit: failure" : "exit: success"; break;
                default: node.Subtitle = state.Action != null ? state.Action.Name : "waits"; break;
            }
            if ((state.Flags & NpcStateFlags.Uninterruptible) != 0) node.Subtitle += " · uninterruptible";
            return node;
        }

        // ── now ──

        /// <summary>The graph was not looked at for a while: what the NPC did meanwhile is not news, and the next <see cref="Apply"/> flashes none of it.</summary>
        public void CatchUp() => _seen = -1;

        /// <summary>Forgets what was shown of an NPC (another one with the same brain is drawn on the same graph).</summary>
        public void Reset()
        {
            _seen = -1;
            if (_flashUntil != null) Array.Clear(_flashUntil, 0, _flashUntil.Length);
            foreach (var node in Blocks) Clear(node);
            foreach (var node in Frames) Clear(node);
            foreach (var edge in _edges)
            {
                edge.Verdict = NpcTransitionVerdict.NotJudged;
                edge.Current = false;
                edge.Flash = 0;
                edge.Selected = false;
                edge.Role = BrainGraphRole.None;
                edge.Version++;
            }
            _roles = null;
            _rolesOf = -1;
            ActiveSignature = string.Empty;
        }

        private void PickRoles(int state)
        {
            if (state <= 0 || state >= Program.StateCount) state = -1;
            if (_roles != null && state == _rolesOf) return;
            _rolesOf = state;
            _roles = new BrainGraphRole[Program.TransitionCount];
            if (state < 0) return;
            var links = BrainStateLinks.Of(Program, state);
            foreach (var group in links.InAround)
                foreach (var arrow in group.Arrows) _roles[arrow.Transition] = BrainGraphRole.AroundIn;
            foreach (var group in links.OutAround)
                foreach (var arrow in group.Arrows) _roles[arrow.Transition] = BrainGraphRole.AroundOut;
            // its own say last: an arrow from the state to itself is drawn as a way out
            foreach (var arrow in links.In) _roles[arrow.Transition] = BrainGraphRole.In;
            foreach (var arrow in links.Out) _roles[arrow.Transition] = BrainGraphRole.Out;
        }

        private static void Clear(BrainGraphNode node)
        {
            node.Mark = BrainGraphMark.None;
            node.Live = string.Empty;
            node.Breakpoint = false;
            node.Selected = false;
            node.Relevant = false;
            node.Version++;
        }

        private struct NodeNow
        {
            public BrainGraphMark Mark;
            public NpcFrameStatus Status;
            public string Live;
        }

        /// <summary>
        /// Takes what the NPC is now: the active and put-aside states, the last answer of every transition, the transitions it took since the last call (they flash for a moment), the breakpoints
        /// and the state the person picked. Only what changed gets a new <see cref="BrainGraphNode.Version"/>.
        /// </summary>
        /// <param name="verdictOf">The last answer of a transition (<see cref="NpcInspector.LastVerdict"/>).</param>
        /// <param name="now">A clock in seconds, for the flash.</param>
        /// <param name="selectedTransition">The arrow the person picked; -1 for none.</param>
        public void Apply(NpcSnapshot snap, Func<int, NpcTransitionVerdict> verdictOf, Func<int, bool> breakpoint, int selected, double now, int selectedTransition = -1)
        {
            if (snap == null || !ReferenceEquals(snap.Program, Program)) return;
            var states = new NodeNow[_states.Length];
            foreach (var frame in snap.Frames) states[frame.State] = new NodeNow { Mark = BrainGraphMark.Active, Status = frame.Status, Live = BrainMonitorLook.Seconds(frame.TimeInState) };
            var signature = new System.Text.StringBuilder();
            foreach (var leaf in snap.Leaves)
            {
                var live = BrainMonitorLook.Seconds(leaf.TimeInState) + " · " + BrainMonitorLook.Word(leaf.Status);
                if (leaf.Outcome.Length > 0) live += " → " + leaf.Outcome;
                states[leaf.State].Mark = BrainGraphMark.Leaf;
                states[leaf.State].Live = live;
                signature.Append(leaf.State).Append(',');
            }
            foreach (var interrupt in snap.Interrupts) PutAside(interrupt.Suspended, states);
            ActiveSignature = signature.ToString();

            foreach (var node in Blocks) Update(node, states, breakpoint, selected);
            foreach (var node in Frames) Update(node, states, breakpoint, selected);
            Flash(snap, now);
            PickRoles(selected);

            foreach (var edge in _edges)
            {
                var owner = edge.Owner == 0 ? (snap.Started ? BrainGraphMark.Active : BrainGraphMark.None) : states[edge.Owner].Mark;
                var verdict = owner == BrainGraphMark.Suspended ? NpcTransitionVerdict.Suspended : verdictOf?.Invoke(edge.Transition) ?? NpcTransitionVerdict.NotJudged;
                var current = owner == BrainGraphMark.Active || owner == BrainGraphMark.Leaf;
                var left = _flashUntil[edge.Transition] - now;
                var flash = left <= 0 ? 0f : (float)Math.Min(1, left / FlashSeconds);
                var picked = edge.Transition == selectedTransition;
                var role = _roles[edge.Transition];
                if (verdict == edge.Verdict && current == edge.Current && picked == edge.Selected && role == edge.Role && Mathf.Approximately(flash, edge.Flash)) continue;
                edge.Role = role;
                edge.Verdict = verdict;
                edge.Current = current;
                edge.Selected = picked;
                edge.Flash = flash;
                edge.Version++;
            }
            MarkRelevant();
        }

        private readonly HashSet<BrainGraphNode> _relevant = new HashSet<BrainGraphNode>();

        private void MarkRelevant()
        {
            _relevant.Clear();
            foreach (var edge in _edges)
            {
                if (!edge.Current && !edge.Selected) continue;
                _relevant.Add(edge.To);
                _relevant.Add(edge.From);
            }
            foreach (var node in Blocks) Mark(node);
            foreach (var node in Frames) Mark(node);
        }

        private void Mark(BrainGraphNode node)
        {
            var relevant = node.Mark != BrainGraphMark.None || node.Selected || _relevant.Contains(node);
            // what lies inside a state that can be gone to is seen with it
            for (var s = node.IsState ? Program.State(node.State).Parent : node.State; !relevant && s > 0; s = Program.State(s).Parent)
            {
                var around = _states[s];
                relevant = around.Mark == BrainGraphMark.None && (around.Selected || _relevant.Contains(around));
            }
            if (node.Relevant == relevant) return;
            node.Relevant = relevant;
            node.Version++;
        }

        /// <summary>Lets the flashes fade. True while one is still to be seen.</summary>
        public bool Fade(double now)
        {
            var burning = false;
            foreach (var edge in _edges)
            {
                if (edge.Flash <= 0) continue;
                var left = _flashUntil[edge.Transition] - now;
                edge.Flash = left <= 0 ? 0f : (float)Math.Min(1, left / FlashSeconds);
                edge.Version++;
                burning |= edge.Flash > 0;
            }
            return burning;
        }

        // the history is a ring with numbered entries: what is numbered higher than the last one seen is new
        private void Flash(NpcSnapshot snap, double now)
        {
            var last = snap.History.Count == 0 ? 0 : snap.History[snap.History.Count - 1].Sequence;
            // the first look at an NPC (or its recording began again): what it did before is not news
            if (_seen >= 0 && last >= _seen)
                foreach (var entry in snap.History)
                    if (entry.Sequence > _seen && entry.Transition >= 0 && entry.Transition < _flashUntil.Length) _flashUntil[entry.Transition] = now + FlashSeconds;
            _seen = last;
        }

        private static void PutAside(NpcFrameInfo frame, NodeNow[] states)
        {
            if (frame == null) return;
            if (frame.State > 0) states[frame.State] = new NodeNow { Mark = BrainGraphMark.Suspended, Status = frame.Status, Live = "put aside · " + BrainMonitorLook.Seconds(frame.TimeInState) };
            foreach (var child in frame.Children) PutAside(child, states);
        }

        private static void Update(BrainGraphNode node, NodeNow[] states, Func<int, bool> breakpoint, int selected)
        {
            var mark = BrainGraphMark.None;
            var status = NpcFrameStatus.Running;
            var live = string.Empty;
            var stop = false;
            var picked = false;
            if (node.IsState)
            {
                var now = states[node.State];
                mark = now.Mark;
                status = now.Status;
                live = now.Live ?? string.Empty;
                stop = breakpoint != null && breakpoint(node.State);
                picked = node.State == selected;
            }
            else if (node.State > 0 && states[node.State].Mark != BrainGraphMark.None) mark = states[node.State].Mark == BrainGraphMark.Suspended ? BrainGraphMark.Suspended : BrainGraphMark.Active;

            if (node.Mark == mark && node.Status == status && node.Live == live && node.Breakpoint == stop && node.Selected == picked) return;
            node.Mark = mark;
            node.Status = status;
            node.Live = live;
            node.Breakpoint = stop;
            node.Selected = picked;
            node.Version++;
        }

        // ── looking things up ──

        /// <summary>Around the states the NPC is doing; null when it is in none.</summary>
        public Rect? ActiveArea()
        {
            Rect? area = null;
            void Take(List<BrainGraphNode> nodes)
            {
                foreach (var node in nodes)
                {
                    if (!node.IsState || node.Mark != BrainGraphMark.Leaf) continue;
                    area = area.HasValue ? Union(area.Value, node.Rect) : node.Rect;
                }
            }
            Take(Blocks);
            Take(Frames);
            return area;
        }

        /// <summary>
        /// What is worth seeing of the NPC now, the most first: what it does with what an interrupt put aside, where its arrows can take it and the “At any time” they start from; less of that;
        /// down to what it does alone (always with the headers of the frames around). Empty when it is in no state.
        /// </summary>
        public List<Rect> AreasOfInterest()
        {
            var list = new List<Rect>(4);
            var area = ActiveArea();
            if (!area.HasValue) return list;
            var active = Framed(area.Value);
            var aside = active;
            foreach (var node in Blocks)
                if (node.IsState && node.Mark == BrainGraphMark.Suspended) aside = Union(aside, Framed(node.Rect));
            var targets = new List<Rect>();
            foreach (var edge in _edges)
            {
                // the “any time” arrows of the brain lead anywhere: they do not say where to look
                if (!edge.Current || edge.From.Kind == BrainGraphNodeKind.AnyState) continue;
                targets.Add(Goal(edge));
            }
            var all = aside;
            var next = active;
            foreach (var target in targets)
            {
                all = Union(all, target);
                next = Union(next, target);
            }
            var any = all;
            foreach (var edge in _edges)
                if (edge.Current && edge.From.Kind == BrainGraphNodeKind.AnyState) any = Union(Union(any, edge.Chip ? edge.ChipRect : edge.From.Rect), Goal(edge));
            list.Add(any);
            list.Add(all);
            list.Add(aside);
            list.Add(next);
            list.Add(active);
            return list;
        }

        // a state with the top left corners of the frames it is in: their names say where it is
        private Rect Framed(Rect rect)
        {
            var all = rect;
            foreach (var frame in Frames)
                if (frame.Rect.Contains(rect.center) && frame.Mark != BrainGraphMark.None) all = Union(all, new Rect(frame.Rect.position, new Vector2(CardWidth * 0.5f, FrameHeader)));
            return all;
        }

        // where an arrow takes the NPC, as far as it is worth seeing: a “Back” that is a chip is the chip
        private static Rect Goal(BrainGraphEdge edge) =>
            edge.Chip && edge.To.Kind == BrainGraphNodeKind.Back ? edge.ChipRect
            : edge.To.Kind == BrainGraphNodeKind.Frame ? new Rect(edge.To.Rect.position, new Vector2(CardWidth, CardHeight)) : edge.To.Rect;

        /// <summary>Around both ends of an arrow (a frame counts with its header only); for a chip, around it and its state.</summary>
        public Rect AreaOf(BrainGraphEdge edge)
        {
            if (edge.Chip)
            {
                var node = edge.From.Kind == BrainGraphNodeKind.AnyState ? edge.To : edge.From;
                return Union(edge.ChipRect, node.Kind == BrainGraphNodeKind.Frame ? new Rect(node.Rect.position, new Vector2(node.Rect.width, FrameHeader)) : node.Rect);
            }
            var from = edge.From.Kind == BrainGraphNodeKind.Frame ? new Rect(edge.From.Rect.position, new Vector2(edge.From.Rect.width, FrameHeader)) : edge.From.Rect;
            var to = edge.To.Kind == BrainGraphNodeKind.Frame ? new Rect(edge.To.Rect.position, new Vector2(edge.To.Rect.width, FrameHeader)) : edge.To.Rect;
            return Union(from, to);
        }

        public BrainGraphEdge EdgeOf(int transition)
        {
            foreach (var edge in _edges)
                if (edge.Transition == transition) return edge;
            return null;
        }

        private static Rect Union(Rect a, Rect b) => Rect.MinMaxRect(Mathf.Min(a.xMin, b.xMin), Mathf.Min(a.yMin, b.yMin), Mathf.Max(a.xMax, b.xMax), Mathf.Max(a.yMax, b.yMax));

        /// <summary>The arrow whose words cover a point of the canvas; null for none.</summary>
        /// <param name="drawn">Which arrows have their words drawn; null: all.</param>
        public BrainGraphEdge LabelUnder(Vector2 point, Func<BrainGraphEdge, bool> drawn = null)
        {
            // the last one is drawn on top
            for (var i = _links.Count - 1; i >= 0; i--)
            {
                var link = _links[i];
                if (!link.WordsRect.Contains(point)) continue;
                var edge = link.Shown;
                if (drawn == null || drawn(edge)) return edge;
            }
            return null;
        }

        /// <summary>The arrow that passes closest to a point of the canvas, within <paramref name="radius"/>; null for none.</summary>
        public BrainGraphEdge EdgeAt(Vector2 point, float radius)
        {
            BrainGraphLink best = null;
            var least = radius * radius;
            foreach (var link in _links)
            {
                // the whole line of a picked chip is drawn too
                var line = link.Chip && link.Selected ? link.Path : link.Line;
                var a = line[0];
                for (var i = 1; i < line.Length; i++)
                {
                    var b = line[i];
                    var ab = b - a;
                    var t = ab.sqrMagnitude <= 0 ? 0 : Mathf.Clamp01(Vector2.Dot(point - a, ab) / ab.sqrMagnitude);
                    var distance = (a + ab * t - point).sqrMagnitude;
                    if (distance <= least)
                    {
                        least = distance;
                        best = link;
                    }
                    a = b;
                }
            }
            return best?.Shown;
        }

        /// <summary>What hovering an arrow says: where it leads, what it answered last and why, and its condition with what each part was.</summary>
        public static string Describe(BrainProgram program, BrainGraphEdge edge, NpcTransitionInfo info)
        {
            var from = edge.From.Kind == BrainGraphNodeKind.AnyState ? "At any time" + (edge.From.State == 0 ? string.Empty : " in " + program.State(edge.From.State).Path) : program.State(edge.From.State).Path;
            var to = edge.To.Kind == BrainGraphNodeKind.Back ? "Back" : program.State(edge.To.State).Path;
            var text = new System.Text.StringBuilder(from).Append(" → ").Append(to);
            if (info == null) return text.ToString();

            if (info.EventName.Length > 0) text.Append("\non the event ").Append(info.EventName);
            if (info.FinishOn.Length > 0) text.Append("\nwhen finished: ").Append(info.FinishOn);
            var suspended = edge.Verdict == NpcTransitionVerdict.Suspended;
            text.Append("\n").Append(BrainMonitorLook.Word(edge.Verdict)).Append(": ").Append(suspended ? "its state is put aside by an interrupt: its transitions are not checked" : info.Reason);
            if (!suspended && !edge.Current && info.Verdict != NpcTransitionVerdict.NotJudged) text.Append("  (judged when its state was last active)");
            if (info.Condition.Length > 0) text.Append("\nif ").Append(info.Condition);
            if (!suspended && info.ConditionResult.Length > 0) text.Append("\n").Append(info.ConditionResult);

            var flags = new List<string>();
            if (info.IsInterrupt) flags.Add("interrupt");
            if (info.IsForced) flags.Add("forced");
            if (info.Reenters) flags.Add("reenters");
            if (info.Priority != 0) flags.Add("priority " + info.Priority);
            if (info.Cooldown > 0) flags.Add("cooldown " + BrainMonitorLook.Seconds(info.Cooldown) + (info.CooldownLeft > 0 ? " (" + BrainMonitorLook.Seconds(info.CooldownLeft) + " left)" : string.Empty));
            if (info.MaxFires > 0) flags.Add("fired " + info.Fires + "/" + info.MaxFires);
            if (flags.Count > 0) text.Append("\n[").Append(string.Join(", ", flags)).Append("]");
            return text.ToString();
        }
    }
}
