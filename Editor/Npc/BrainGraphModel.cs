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

    internal sealed class BrainGraphEdge
    {
        public int Transition;
        public NpcTransitionKind Kind;
        public BrainGraphNode From;
        public BrainGraphNode To;

        /// <summary>The state it is checked in: the one it leaves, or the level of “any state”.</summary>
        public int Owner;

        /// <summary>What it waits for, short.</summary>
        public string Label = string.Empty;

        /// <summary>What is written on it: the label, or what its chip says.</summary>
        public string Words = string.Empty;

        /// <summary>The line from end to end, as points. For a chip: the line it stands for, drawn when the arrow is picked or pointed at.</summary>
        public Vector2[] Path;

        /// <summary>A way found around what stands between the ends (else a plain curve).</summary>
        public bool Routed;

        /// <summary>The line from end to end would be long: a chip with a short arrow stands at the state instead (an “At any time” or a “Back”).</summary>
        public bool Chip;

        /// <summary>Where the chip is; empty without one.</summary>
        public Rect ChipRect;

        /// <summary>The short arrow between the chip and its state.</summary>
        public Vector2[] ChipLine;

        /// <summary>How many times bigger the words of the chip may be drawn when zoomed out before they cover another chip.</summary>
        public float ChipRoom = 1;

        /// <summary>Where its words stand (the middle of them).</summary>
        public Vector2 LabelAt;

        // ── now ──

        public NpcTransitionVerdict Verdict;

        /// <summary>The state it is checked in is active.</summary>
        public bool Current;

        /// <summary>The person picked this arrow.</summary>
        public bool Selected;

        /// <summary>1 right after the NPC took it, going down to 0.</summary>
        public float Flash;

        public int Version;

        /// <summary>The line that is always drawn.</summary>
        public Vector2[] Line => Chip ? ChipLine : Path;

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
    /// a canvas of its own there: here a composite is a frame around its level, and what lies right of or below a frame moves over by as much as the frame is bigger than the card Loreman draws);
    /// a level without places (a brain written in code, an older build) is arranged in columns from its start. It draws nothing (<see cref="BrainGraphView"/> does), and reads what the NPC
    /// recorded; it asks nothing of the game.
    /// </summary>
    internal sealed class BrainGraphModel
    {
        // the width of a card in Loreman's graph editor, so that what was drawn side by side stays side by side
        public const float CardWidth = 248;
        public const float CardHeight = 72;
        public const float ExitWidth = 160;
        public const float ExitHeight = 40;
        public const float FramePadding = 22;
        public const float FrameHeader = 50;
        public const float AnyWidth = 150;
        public const float BackWidth = 120;
        public const float MarkerHeight = 36;

        // where Loreman's editor puts “At any time” and “Back” beside the states of a level
        private const float AnyOffset = 300;
        private const float BackGap = 70;

        private const float Margin = 40;
        private const float StartLength = 26;
        private const float ColumnGap = 130;
        private const float RowGap = 44;
        private const int ColumnsInABand = 8;
        private const int RowsInAColumn = 10;
        private const int LabelLength = 24;

        // a name is why the label is read: it gets more room than an id would
        private const int NamedLabelLength = 34;

        // an “At any time” or “Back” arrow longer than this, or with more bends, becomes a chip
        private const float NearLength = 260;
        private const int NearBends = 2;

        // the chip and the arrow between it and its state
        private const float ChipArrow = 18;
        private const float ChipHeight = 18;

        // the search for ways is bounded: past these the arrows are plain curves, as they all once were
        private const int SearchSteps = 1500000;
        private const int RoutedLevelSize = 220;
        private const float CornerRadius = 12;
        private const float Bow = 22;
        private const double FlashSeconds = 1.2;

        private BrainGraphNode[] _states;
        private NpcNameResolver _names;
        private readonly Dictionary<int, BrainGraphNode> _any = new Dictionary<int, BrainGraphNode>();
        private readonly Dictionary<int, BrainGraphNode> _back = new Dictionary<int, BrainGraphNode>();
        private BrainGraphEdge[] _edges;
        private double[] _flashUntil;
        private long _seen = -1;

        public BrainProgram Program { get; private set; }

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
            if (edge.Chip) return zoom >= (edge.Selected ? 0.24f : 0.3f); // the chip is the arrow
            if (edge.Words.Length == 0) return false;
            if (edge.Selected) return zoom >= 0.24f;
            if (!focus || !HasActive) return zoom >= 0.5f;
            return zoom >= 0.4f && (edge.Current || edge.Flash > 0);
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
            model.PlaceEverything();
            model.Connect(conditionOf);
            return model;
        }

        private sealed class Level
        {
            // places of the children and the markers, from the top left of what the level holds
            public Vector2[] Children;
            public Vector2? Any;
            public Vector2? Back;
            public Vector2 Size;
        }

        private void PlaceEverything()
        {
            var count = Program.StateCount;
            _states = new BrainGraphNode[count];
            var sizes = new Vector2[count];
            var levels = new Level[count];

            var goesBack = new bool[count];
            for (var i = 0; i < Program.TransitionCount; i++)
            {
                var t = Program.Transition(i);
                if (t.To < 0) goesBack[t.Level] = true;
            }

            // the children come after their parent in a program, so going backwards every size is known when it is needed
            for (var i = count - 1; i >= 0; i--)
            {
                var state = Program.State(i);
                if (state.ChildCount == 0)
                {
                    sizes[i] = BaseSize(state);
                    continue;
                }
                levels[i] = Lay(state, sizes, goesBack[i]);
                sizes[i] = new Vector2(Mathf.Max(CardWidth, levels[i].Size.x + 2 * FramePadding), FrameHeader + levels[i].Size.y + FramePadding);
            }

            for (var i = 0; i < count; i++)
            {
                var level = levels[i];
                if (level == null) continue;
                var state = Program.State(i);
                var origin = i == 0 ? new Vector2(Margin, Margin) : _states[i].Rect.position + new Vector2(FramePadding, FrameHeader);
                var depth = i == 0 ? 0 : _states[i].Depth + 1;
                for (var c = 0; c < state.ChildCount; c++)
                {
                    var index = state.FirstChild + c;
                    var node = Make(Program.State(index), new Rect(origin + level.Children[c], sizes[index]), depth);
                    if (Program.State(index).Action != null)
                    {
                        // before “uninterruptible”, which Make appends
                        node.Subtitle = BrainWords.Action(Program, index, _names) + node.Subtitle.Substring(Program.State(index).Action.Name.Length);
                        node.Details = BrainWords.Arguments(Program, index, _names);
                    }
                    _states[index] = node;
                    (node.Kind == BrainGraphNodeKind.Frame ? Frames : Blocks).Add(node);
                }
                if (level.Any.HasValue) _any[i] = Marker(BrainGraphNodeKind.AnyState, i, new Rect(origin + level.Any.Value, new Vector2(AnyWidth, MarkerHeight)), depth, "At any time");
                if (level.Back.HasValue) _back[i] = Marker(BrainGraphNodeKind.Back, i, new Rect(origin + level.Back.Value, new Vector2(BackWidth, MarkerHeight)), depth, "Back");
                if (state.Kind != NpcStateKind.Parallel && state.StartChild >= 0 && _states[state.StartChild] != null)
                {
                    var start = _states[state.StartChild].Rect;
                    var to = new Vector2(start.xMin, start.yMin + Mathf.Min(start.height, CardHeight) * 0.78f);
                    Starts.Add(new BrainGraphStart(i, state.StartChild, to - new Vector2(StartLength, 0), to));
                }
            }

            if (levels[0] != null) Size = levels[0].Size + new Vector2(2 * Margin, 2 * Margin);
            else Size = new Vector2(2 * Margin, 2 * Margin);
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

        // what Loreman draws for the state: the room the designer gave it
        private static Vector2 BaseSize(BrainState state) =>
            state.Kind == NpcStateKind.Exit ? new Vector2(ExitWidth, ExitHeight) : new Vector2(CardWidth, CardHeight);

        private Level Lay(BrainState level, Vector2[] sizes, bool goesBack)
        {
            var count = level.ChildCount;
            var at = new Vector2[count];
            if (Drawn(level, sizes, at)) PlacedLevels++;
            else
            {
                Arrange(level, sizes, at);
                ArrangedLevels++;
            }

            var min = new Vector2(float.MaxValue, float.MaxValue);
            var max = new Vector2(float.MinValue, float.MinValue);
            for (var c = 0; c < count; c++)
            {
                min = Vector2.Min(min, at[c]);
                max = Vector2.Max(max, at[c] + sizes[level.FirstChild + c]);
            }

            var result = new Level { Children = at };
            var low = min;
            var high = max;
            if (level.Kind != NpcStateKind.Parallel && level.StartChild >= 0) low.x = Mathf.Min(low.x, at[level.StartChild - level.FirstChild].x - StartLength - 6);
            if (level.Kind != NpcStateKind.Parallel && level.Globals.Count > 0)
            {
                result.Any = new Vector2(min.x - AnyOffset, min.y);
                low = Vector2.Min(low, result.Any.Value);
                high.y = Mathf.Max(high.y, result.Any.Value.y + MarkerHeight);
            }
            if (goesBack)
            {
                result.Back = new Vector2(max.x + BackGap, min.y);
                high.x = Mathf.Max(high.x, result.Back.Value.x + BackWidth);
                high.y = Mathf.Max(high.y, result.Back.Value.y + MarkerHeight);
            }

            for (var c = 0; c < count; c++) at[c] -= low;
            if (result.Any.HasValue) result.Any -= low;
            if (result.Back.HasValue) result.Back -= low;
            result.Size = high - low;
            return result;
        }

        /// <summary>The places of Loreman, with room made for frames. False: the level has none (no build, or every state in one spot) and is to be arranged.</summary>
        private bool Drawn(BrainState level, Vector2[] sizes, Vector2[] at)
        {
            if (Places == null) return false;
            var count = level.ChildCount;
            var place = new Vector2[count];
            var has = new bool[count];
            var found = 0;
            var together = true;
            var first = default(Vector2);
            var bottom = float.MinValue;
            var left = float.MaxValue;
            for (var c = 0; c < count; c++)
            {
                if (!Places.TryGetValue(Program.State(level.FirstChild + c).Key, out var p)) continue;
                place[c] = p;
                has[c] = true;
                if (found++ == 0) first = p;
                else if (p != first) together = false;
                bottom = Mathf.Max(bottom, p.y);
                left = Mathf.Min(left, p.x);
            }
            if (found == 0 || (found > 1 && together)) return false;

            // a state the layout does not know goes in a row below the ones it does
            var next = 0;
            for (var c = 0; c < count; c++)
                if (!has[c]) place[c] = new Vector2(left + next++ * (CardWidth + RowGap), bottom + CardHeight + 2 * RowGap);

            Spread(level, sizes, place, at, 0);
            Spread(level, sizes, place, at, 1);
            return true;
        }

        // Along one axis: a state moves over by what the ones wholly before it grew beyond the card Loreman drew (the most along any chain of them), so what did not overlap there does not here,
        // and states drawn in one column or row stay in one.
        private void Spread(BrainState level, Vector2[] sizes, Vector2[] place, Vector2[] at, int axis)
        {
            var count = level.ChildCount;
            var order = new int[count];
            for (var i = 0; i < count; i++) order[i] = i;
            Array.Sort(order, (a, b) => place[a][axis] != place[b][axis] ? place[a][axis].CompareTo(place[b][axis]) : a.CompareTo(b));

            var shift = new float[count];
            var done = new float[count]; // the end of a state: where it ends in Loreman, and by how much what follows must move
            var push = new float[count];
            for (var n = 0; n < count; n++)
            {
                var i = order[n];
                var p = place[i][axis];
                var moved = 0f;
                for (var m = 0; m < n; m++)
                {
                    var j = order[m];
                    if (done[j] <= p && push[j] > moved) moved = push[j];
                }
                shift[i] = moved;
                var state = Program.State(level.FirstChild + i);
                var card = BaseSize(state)[axis];
                done[i] = p + card;
                push[i] = moved + Mathf.Max(0, sizes[level.FirstChild + i][axis] - card);
            }
            for (var i = 0; i < count; i++) at[i][axis] = place[i][axis] + shift[i];
        }

        /// <summary>Columns from the start along the transitions, as Loreman's “Arrange” does; the branches of a parallel one below the other.</summary>
        private void Arrange(BrainState level, Vector2[] sizes, Vector2[] at)
        {
            var count = level.ChildCount;
            var column = new int[count];
            for (var i = 0; i < count; i++) column[i] = -1;

            if (level.Kind == NpcStateKind.Parallel)
            {
                var y = 0f;
                for (var i = 0; i < count; i++)
                {
                    at[i] = new Vector2(0, y);
                    y += sizes[level.FirstChild + i].y + RowGap;
                }
                return;
            }

            var next = new List<int>[count];
            for (var t = 0; t < Program.TransitionCount; t++)
            {
                var transition = Program.Transition(t);
                if (transition.Level != level.Index || transition.From < 0 || transition.To < 0) continue;
                var from = transition.From - level.FirstChild;
                var to = transition.To - level.FirstChild;
                if (from < 0 || from >= count || to < 0 || to >= count) continue;
                (next[from] ?? (next[from] = new List<int>())).Add(to);
            }

            var queue = new Queue<int>();
            void Walk(int root, int depth)
            {
                if (column[root] >= 0) return;
                column[root] = depth;
                queue.Enqueue(root);
                while (queue.Count > 0)
                {
                    var i = queue.Dequeue();
                    if (next[i] == null) continue;
                    foreach (var j in next[i])
                    {
                        if (column[j] >= 0) continue;
                        column[j] = column[i] + 1;
                        queue.Enqueue(j);
                    }
                }
            }
            if (level.StartChild >= 0) Walk(level.StartChild - level.FirstChild, 0);
            for (var t = level.Globals.Start; t < level.Globals.End; t++)
            {
                var to = Program.Transition(t).To - level.FirstChild;
                if (to >= 0 && to < count) Walk(to, 1);
            }
            for (var i = 0; i < count; i++) Walk(i, 0);

            var columns = new SortedDictionary<int, List<List<int>>>();
            for (var i = 0; i < count; i++)
            {
                if (!columns.TryGetValue(column[i], out var parts)) columns[column[i]] = parts = new List<List<int>> { new List<int>() };
                if (parts[parts.Count - 1].Count >= RowsInAColumn) parts.Add(new List<int>());
                parts[parts.Count - 1].Add(i);
            }

            var x = 0f;
            var top = 0f;
            var tallest = 0f;
            var inBand = 0;
            foreach (var pair in columns)
                foreach (var part in pair.Value)
                {
                    if (inBand == ColumnsInABand)
                    {
                        top += tallest + 2 * RowGap;
                        x = 0;
                        tallest = 0;
                        inBand = 0;
                    }
                    var y = top;
                    var width = 0f;
                    foreach (var i in part)
                    {
                        var size = sizes[level.FirstChild + i];
                        at[i] = new Vector2(x, y);
                        y += size.y + RowGap;
                        width = Mathf.Max(width, size.x);
                    }
                    tallest = Mathf.Max(tallest, y - RowGap - top);
                    x += width + ColumnGap;
                    inBand++;
                }
        }

        // ── the arrows ──

        // what the arrows of one level (or from a level to an exit around it) must go around
        private sealed class Scope
        {
            public readonly List<BrainGraphNode> Nodes = new List<BrainGraphNode>();
            public Rect Bounds;
            public readonly List<BrainGraphEdge> Edges = new List<BrainGraphEdge>();
        }

        private void Connect(Func<int, string> conditionOf)
        {
            var edges = new List<BrainGraphEdge>(Program.TransitionCount);
            var lanes = new Dictionary<(BrainGraphNode, BrainGraphNode), int>();
            var laneOf = new Dictionary<BrainGraphEdge, int>();
            for (var i = 0; i < Program.TransitionCount; i++)
            {
                var t = Program.Transition(i);
                var from = t.Kind == NpcTransitionKind.Global ? AnyState(t.Level) : Node(t.From);
                var to = t.To < 0 ? Back(t.Level) : Node(t.To);
                if (from == null || to == null) continue;
                lanes.TryGetValue((from, to), out var lane);
                lanes[(from, to)] = lane + 1;
                var edge = new BrainGraphEdge
                {
                    Transition = i, Kind = t.Kind, From = from, To = to, Owner = t.Kind == NpcTransitionKind.Global ? t.Level : t.From, Label = LabelOf(t, conditionOf),
                };
                edge.Words = edge.Label;
                laneOf[edge] = lane;
                edges.Add(edge);
            }
            _edges = edges.ToArray();
            _flashUntil = new double[Program.TransitionCount];
            var scopes = Scopes();
            var budget = new BrainGraphRouter.Budget(SearchSteps);
            ChooseChips(scopes, laneOf, budget);
            var chips = PlaceChips(scopes);
            Lines(scopes, laneOf, chips, budget);
            PlaceLabels(scopes);
        }

        private List<Scope> Scopes()
        {
            var scopes = new Dictionary<(int, int), Scope>();
            var list = new List<Scope>();
            foreach (var edge in _edges)
            {
                var t = Program.Transition(edge.Transition);
                var inner = t.Level;
                var outer = t.To > 0 ? Program.State(t.To).Parent : inner;
                if (!scopes.TryGetValue((inner, outer), out var scope))
                {
                    scopes[(inner, outer)] = scope = new Scope();
                    list.Add(scope);
                    var skip = -1;
                    for (var level = inner; level >= 0; level = Program.State(level).Parent)
                    {
                        var state = Program.State(level);
                        for (var c = state.FirstChild; c < state.FirstChild + state.ChildCount; c++)
                            if (c != skip) scope.Nodes.Add(_states[c]);
                        if (_any.TryGetValue(level, out var any)) scope.Nodes.Add(any);
                        if (_back.TryGetValue(level, out var back)) scope.Nodes.Add(back);
                        if (level == outer) break;
                        skip = level; // the frame around the arrows is no obstacle of theirs
                    }
                    // inside the frame of the level, under its name
                    var frame = outer == 0 ? new Rect(Vector2.zero, Size) : _states[outer].Rect;
                    scope.Bounds = outer == 0 ? frame : Rect.MinMaxRect(frame.xMin + 3, frame.yMin + FrameHeader - 18, frame.xMax - 3, frame.yMax - 3);
                }
                scope.Edges.Add(edge);
            }
            return list;
        }

        // a marker whose arrows would be long gives each of them a chip; one with only near ones keeps its lines
        private void ChooseChips(List<Scope> scopes, Dictionary<BrainGraphEdge, int> laneOf, BrainGraphRouter.Budget budget)
        {
            var far = new HashSet<BrainGraphNode>();
            var marked = new List<(BrainGraphEdge Edge, BrainGraphNode Marker)>();
            var kept = new HashSet<BrainGraphNode>();
            var none = new List<Rect>();
            foreach (var scope in scopes)
            {
                BrainGraphRouter router = null;
                foreach (var edge in scope.Edges)
                {
                    var any = edge.From.Kind == BrainGraphNodeKind.AnyState;
                    var back = edge.To.Kind == BrainGraphNodeKind.Back;
                    if (!any && !back) continue;
                    var bends = Line(scope, edge, laneOf[edge], none, ref router, budget, out var corners);
                    if (corners != null) edge.Path = BrainGraphRouter.Rounded(corners, CornerRadius);
                    if (any && back)
                    {
                        // from one marker to the other: there is no state to put a chip at
                        kept.Add(edge.From);
                        kept.Add(edge.To);
                        continue;
                    }
                    var marker = any ? edge.From : edge.To;
                    marked.Add((edge, marker));
                    if (bends > NearBends || BrainGraphEdge.Length(edge.Path) > NearLength) far.Add(marker);
                }
            }
            foreach (var (edge, marker) in marked)
            {
                if (!far.Contains(marker)) continue;
                edge.Chip = true;
                var label = edge.Label;
                edge.Words = edge.From.Kind == BrainGraphNodeKind.AnyState
                    ? label.Length > 0 ? "Any time: " + label : "Any time"
                    : label.Length > 0 ? label + " → Back" : "→ Back";
                marker.Hidden = !kept.Contains(marker);
            }
        }

        // Chips stand where they cover the least: beside their state when there is room, else above or below it. Several of one state are stacked.
        private List<Rect> PlaceChips(List<Scope> scopes)
        {
            var chips = new List<Rect>();
            foreach (var scope in scopes)
            {
                foreach (var edge in scope.Edges)
                {
                    if (!edge.Chip) continue;
                    var incoming = edge.From.Kind == BrainGraphNodeKind.AnyState;
                    var node = incoming ? edge.To : edge.From;
                    var size = new Vector2(LabelSize(edge.Words).x, ChipHeight);
                    var best = float.MaxValue;
                    // left, above, below, right for what comes in; right, below, above, left for what goes out
                    var sides = incoming ? new[] { 2, 3, 1, 0 } : new[] { 0, 1, 3, 2 };
                    for (var k = 0; k < 6 && best > 0; k++)
                        for (var s = 0; s < sides.Length && best > 0; s++)
                        {
                            var (chip, nearBlock, nearChip) = ChipAt(node.Rect, size, sides[s], k);
                            // a later side or a higher stack only wins by covering less
                            var cost = Cover(scope, node, chip, chips) + (Cover(scope, node, Around(nearChip, nearBlock), chips) > 0 ? 200 : 0);
                            if (cost > 0) cost += s + k * 4;
                            if (cost >= best) continue;
                            best = cost;
                            edge.ChipRect = chip;
                            edge.ChipLine = incoming ? new[] { nearChip, nearBlock } : new[] { nearBlock, nearChip };
                        }
                    edge.LabelAt = edge.ChipRect.center;
                    chips.Add(edge.ChipRect);
                }
            }
            foreach (var edge in _edges)
            {
                if (!edge.Chip) continue;
                var near = new Rect(edge.ChipRect.x - 30, edge.ChipRect.y - ChipHeight, edge.ChipRect.width + 60, ChipHeight * 3);
                var crowded = 0;
                foreach (var chip in chips)
                    if (chip.Overlaps(near)) crowded++;
                edge.ChipRoom = crowded > 1 ? 1.15f : 2;
            }
            return chips;
        }

        // side: 0 right, 1 below, 2 left, 3 above; k: its place in the stack
        private static (Rect Chip, Vector2 NearBlock, Vector2 NearChip) ChipAt(Rect block, Vector2 size, int side, int k)
        {
            var step = k * (ChipHeight + 3);
            var anchor = block.yMin + Mathf.Min(block.height * 0.5f, CardHeight * 0.5f);
            // under or over the block: from a quarter in, the line at the left of the chip
            var x = block.xMin + Mathf.Min(24, block.width * 0.25f);
            switch (side)
            {
                case 0:
                {
                    var y = anchor + step;
                    return (new Rect(block.xMax + ChipArrow, y - size.y * 0.5f, size.x, size.y), new Vector2(block.xMax, y), new Vector2(block.xMax + ChipArrow, y));
                }
                case 2:
                {
                    var y = anchor + step;
                    return (new Rect(block.xMin - ChipArrow - size.x, y - size.y * 0.5f, size.x, size.y), new Vector2(block.xMin, y), new Vector2(block.xMin - ChipArrow, y));
                }
                case 1:
                    return (new Rect(x - 12, block.yMax + ChipArrow + step, size.x, size.y), new Vector2(x, block.yMax), new Vector2(x, block.yMax + ChipArrow + step));
                default:
                    return (new Rect(x - 12, block.yMin - ChipArrow - size.y - step, size.x, size.y), new Vector2(x, block.yMin), new Vector2(x, block.yMin - ChipArrow - step));
            }
        }

        private static Rect Around(Vector2 a, Vector2 b) => Rect.MinMaxRect(Mathf.Min(a.x, b.x) - 3, Mathf.Min(a.y, b.y) + 1, Mathf.Max(a.x, b.x) + 3, Mathf.Max(a.y, b.y) - 1);

        private float Cover(Scope scope, BrainGraphNode node, Rect rect, List<Rect> chips)
        {
            if (rect.width <= 0 || rect.height <= 0) return 0;
            var area = 0f;
            foreach (var other in scope.Nodes)
                if (other != node && !other.Hidden) area += Overlap(rect, other.Rect);
            area += Overlap(rect, node.Rect);
            foreach (var chip in chips) area += Overlap(rect, chip);
            foreach (var start in Starts) area += Overlap(rect, new Rect(start.From.x - 6, start.From.y - 6, start.To.x - start.From.x + 6, 12));
            // the names of the frames around
            foreach (var frame in Frames) area += Overlap(rect, new Rect(frame.Rect.x, frame.Rect.y, Mathf.Min(150, frame.Rect.width), 38));
            // out of the frame of the level costs more than anything in it
            var outside = rect.width * rect.height - Overlap(rect, scope.Bounds);
            if (outside > 1) area += outside * 4; // (less is the rounding of the sum)
            return area;
        }

        private static float Overlap(Rect a, Rect b)
        {
            var w = Mathf.Min(a.xMax, b.xMax) - Mathf.Max(a.xMin, b.xMin);
            var h = Mathf.Min(a.yMax, b.yMax) - Mathf.Max(a.yMin, b.yMin);
            return w > 0 && h > 0 ? w * h : 0;
        }

        // The plain curve where it hits nothing; else a way around, whose corners are given back (it is rounded after the ways are set apart). Returns the number of bends of a way, 0 for a curve.
        private int Line(Scope scope, BrainGraphEdge edge, int lane, List<Rect> chips, ref BrainGraphRouter router, BrainGraphRouter.Budget budget, out List<Vector2> corners)
        {
            corners = null;
            edge.Routed = false;
            if (edge.From == edge.To)
            {
                edge.Path = Loop(scope, edge.From, lane, chips);
                return 0;
            }
            edge.Path = Curve(edge.From.Rect, edge.To.Rect, lane);
            if (Clear(scope, edge, edge.Path, chips) || scope.Nodes.Count > RoutedLevelSize) return 0;
            if (router == null)
            {
                var obstacles = new List<Rect>(scope.Nodes.Count + chips.Count);
                foreach (var node in scope.Nodes) obstacles.Add(node.Hidden ? new Rect(node.Rect.center, Vector2.zero) : node.Rect);
                obstacles.AddRange(chips);
                router = new BrainGraphRouter(obstacles, scope.Bounds, budget);
            }
            var way = router.Find(scope.Nodes.IndexOf(edge.From), scope.Nodes.IndexOf(edge.To));
            if (way == null) return 0;
            corners = way;
            edge.Routed = true;
            return way.Count - 2;
        }

        private static bool Clear(Scope scope, BrainGraphEdge edge, Vector2[] path, List<Rect> chips)
        {
            foreach (var node in scope.Nodes)
            {
                if (node.Hidden) continue;
                var own = node == edge.From || node == edge.To;
                var margin = own ? -2 : 5;
                if (BrainGraphRouter.Crosses(path, new Rect(node.Rect.x - margin, node.Rect.y - margin, node.Rect.width + 2 * margin, node.Rect.height + 2 * margin))) return false;
            }
            foreach (var chip in chips)
                if (BrainGraphRouter.Crosses(path, chip)) return false;
            // nor out of the frame of the level
            foreach (var p in path)
                if (p.x < scope.Bounds.xMin || p.x > scope.Bounds.xMax || p.y < scope.Bounds.yMin - 24 || p.y > scope.Bounds.yMax) return false;
            return true;
        }

        private void Lines(List<Scope> scopes, Dictionary<BrainGraphEdge, int> laneOf, List<Rect> chips, BrainGraphRouter.Budget budget)
        {
            foreach (var scope in scopes)
            {
                BrainGraphRouter router = null;
                var ways = new List<List<Vector2>>();
                var ends = new List<(int, int)>();
                var routed = new List<BrainGraphEdge>();
                foreach (var edge in scope.Edges)
                {
                    if (edge.Chip) continue; // the line it stands for was made when it was chosen
                    Line(scope, edge, laneOf[edge], chips, ref router, budget, out var corners);
                    if (corners == null) continue;
                    ways.Add(corners);
                    ends.Add((scope.Nodes.IndexOf(edge.From), scope.Nodes.IndexOf(edge.To)));
                    routed.Add(edge);
                }
                router?.Separate(ways, ends);
                for (var i = 0; i < routed.Count; i++) routed[i].Path = BrainGraphRouter.Rounded(ways[i], CornerRadius);
            }
        }

        private string LabelOf(BrainTransition t, Func<int, string> conditionOf)
        {
            string text;
            if (t.Kind == NpcTransitionKind.Finish)
            {
                var state = Program.State(t.From);
                switch (t.On)
                {
                    case NpcFinishOn.Success: text = "success"; break;
                    case NpcFinishOn.Failure: text = "failure"; break;
                    case NpcFinishOn.Outcome: text = state.Action != null && t.OnIndex >= 0 && t.OnIndex < state.Action.Outcomes.Count ? state.Action.Outcomes[t.OnIndex] : "outcome"; break;
                    case NpcFinishOn.Exit: text = t.OnIndex >= 0 && t.OnIndex < state.Exits.Count ? state.Exits[t.OnIndex] : "exit"; break;
                    default: text = "done"; break;
                }
                if (t.Condition.Count > 0) text += ", if";
            }
            else if (t.Event != null) text = t.Event.Name + (t.Condition.Count > 0 ? ", if" : string.Empty);
            else if (t.Condition.Count > 0)
            {
                var condition = conditionOf?.Invoke(t.Index);
                text = string.IsNullOrEmpty(condition) ? "if …" : "if " + BrainWords.Compact(condition);
            }
            else text = string.Empty;
            var most = text.IndexOf('“') >= 0 ? NamedLabelLength : LabelLength;
            return text.Length > most ? text.Substring(0, most - 1) + "…" : text;
        }

        // near the name of a state; the two directions between a pair leave it a little above and a little below (a marker is too low for that)
        private static float AnchorY(Rect r, float aside) => r.yMin + Mathf.Min(r.height * 0.5f, CardHeight * 0.5f) + (r.height >= CardHeight ? aside : 0);

        // the plain arrow: a cubic Bézier from side to side, as points
        private static Vector2[] Curve(Rect s, Rect t, int lane)
        {
            var spread = lane * 15f;
            Vector2 p0, p1, p2, p3;
            if (t.xMin >= s.xMax - 8) // to the right
            {
                p0 = new Vector2(s.xMax, AnchorY(s, -8) + spread);
                p3 = new Vector2(t.xMin, AnchorY(t, -8) + spread);
                var k = Mathf.Clamp((p3.x - p0.x) * 0.5f, 40, 220);
                // a steep one bows to the side, so that the way there and the way back are two lines
                var bow = Mathf.Abs(p3.y - p0.y) > Mathf.Abs(p3.x - p0.x) ? Bow : 0;
                p1 = p0 + new Vector2(k + bow, 0);
                p2 = p3 - new Vector2(k - bow, 0);
            }
            else if (t.xMax <= s.xMin + 8) // to the left
            {
                p0 = new Vector2(s.xMin, AnchorY(s, 12) + spread);
                p3 = new Vector2(t.xMax, AnchorY(t, 12) + spread);
                var k = Mathf.Clamp((p0.x - p3.x) * 0.5f, 40, 220);
                var bow = Mathf.Abs(p3.y - p0.y) > Mathf.Abs(p3.x - p0.x) ? Bow : 0;
                p1 = p0 - new Vector2(k + bow, 0);
                p2 = p3 + new Vector2(k - bow, 0);
            }
            else // above or below: the two directions between a pair take two sides of the middle
            {
                var down = t.center.y >= s.center.y;
                var middle = (Mathf.Max(s.xMin, t.xMin) + Mathf.Min(s.xMax, t.xMax)) * 0.5f;
                var x = middle + (down ? -1 : 1) * (26 + spread);
                p0 = new Vector2(Mathf.Clamp(x, s.xMin + 10, s.xMax - 10), down ? s.yMax : s.yMin);
                p3 = new Vector2(Mathf.Clamp(x, t.xMin + 10, t.xMax - 10), down ? t.yMin : t.yMax);
                var k = Mathf.Clamp(Mathf.Abs(p3.y - p0.y) * 0.5f, 24, 150) * (down ? 1 : -1);
                p1 = p0 + new Vector2(0, k);
                p2 = p3 - new Vector2(0, k);
            }
            return Bezier(p0, p1, p2, p3);
        }

        private static Vector2[] Bezier(Vector2 p0, Vector2 p1, Vector2 p2, Vector2 p3)
        {
            var points = new Vector2[25];
            for (var i = 0; i < points.Length; i++)
            {
                var t = i / (float)(points.Length - 1);
                var u = 1 - t;
                points[i] = u * u * u * p0 + 3 * u * u * t * p1 + 3 * u * t * t * p2 + t * t * t * p3;
            }
            return points;
        }

        // from a state to itself: over it, or under it, whichever has room
        private static Vector2[] Loop(Scope scope, BrainGraphNode node, int lane, List<Rect> chips)
        {
            var s = node.Rect;
            var spread = lane * 15f;
            Vector2[] Make(float edge, float up, float height)
            {
                var p0 = new Vector2(s.center.x + 34 + spread, edge);
                var p3 = new Vector2(s.center.x - 34 - spread, edge);
                return Bezier(p0, p0 + new Vector2(34, up * height), p3 + new Vector2(-34, up * height), p3);
            }
            foreach (var path in new[] { Make(s.yMin, -1, 52 + spread), Make(s.yMax, 1, 52 + spread), Make(s.yMin, -1, 24), Make(s.yMax, 1, 24) })
            {
                var free = true;
                foreach (var other in scope.Nodes)
                    free &= other == node || other.Hidden || !BrainGraphRouter.Crosses(path, other.Rect);
                foreach (var chip in chips) free &= !BrainGraphRouter.Crosses(path, chip);
                if (free) return path;
            }
            return Make(s.yMin, -1, 24);
        }

        /// <summary>Roughly how big the words of a label are.</summary>
        public static Vector2 LabelSize(string label) => new Vector2(label.Length * 6.6f + 12, 18);

        // Words go where they cover the fewest blocks, frames and other words: along the line, on it or a little beside it.
        private void PlaceLabels(List<Scope> scopes)
        {
            const float cell = 260;
            var grid = new Dictionary<(int, int), List<Rect>>();
            void Add(Rect r)
            {
                for (var x = (int)(r.xMin / cell); x <= (int)(r.xMax / cell); x++)
                    for (var y = (int)(r.yMin / cell); y <= (int)(r.yMax / cell); y++)
                    {
                        if (!grid.TryGetValue((x, y), out var list)) grid[(x, y)] = list = new List<Rect>();
                        list.Add(r);
                    }
            }
            float Covered(Rect r)
            {
                var area = 0f;
                for (var x = (int)(r.xMin / cell); x <= (int)(r.xMax / cell); x++)
                    for (var y = (int)(r.yMin / cell); y <= (int)(r.yMax / cell); y++)
                    {
                        if (!grid.TryGetValue((x, y), out var list)) continue;
                        foreach (var other in list) area += Overlap(r, other);
                    }
                return area;
            }

            foreach (var block in Blocks)
                if (!block.Hidden) Add(block.Rect);
            foreach (var frame in Frames) Add(new Rect(frame.Rect.x, frame.Rect.y, frame.Rect.width, FrameHeader));
            foreach (var edge in _edges)
                if (edge.Chip) Add(edge.ChipRect);

            float[] along = { 0.5f, 0.38f, 0.62f, 0.26f, 0.74f, 0.14f, 0.86f };
            foreach (var scope in scopes)
                foreach (var edge in scope.Edges)
                {
                    if (edge.Chip) continue;
                    edge.LabelAt = edge.PointAt(0.5f);
                    if (edge.Words.Length == 0) continue;
                    var size = LabelSize(edge.Words);
                    var beside = size.x * 0.5f + 4;
                    // far above and below last: words longer than the gap between two blocks go over or under them
                    var aside = new[] { Vector2.zero, new Vector2(0, -13), new Vector2(0, 13), new Vector2(beside, 0), new Vector2(-beside, 0), new Vector2(0, -28), new Vector2(0, 28), new Vector2(0, -48), new Vector2(0, 48) };
                    var least = float.MaxValue;
                    foreach (var t in along)
                    {
                        var p = edge.PointAt(t);
                        foreach (var off in aside)
                        {
                            var centre = p + off;
                            var rect = new Rect(centre - size * 0.5f, size);
                            var covered = Covered(rect);
                            // a frame the arrow only passes by
                            foreach (var node in scope.Nodes)
                                if (node.Kind == BrainGraphNodeKind.Frame) covered += Overlap(rect, node.Rect);
                            if (covered >= least) continue;
                            least = covered;
                            edge.LabelAt = centre;
                            if (covered <= 0) break;
                        }
                        if (least <= 0) break;
                    }
                    Add(new Rect(edge.LabelAt - size * 0.5f, size));
                }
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
                edge.Version++;
            }
            ActiveSignature = string.Empty;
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

            foreach (var edge in _edges)
            {
                var owner = edge.Owner == 0 ? (snap.Started ? BrainGraphMark.Active : BrainGraphMark.None) : states[edge.Owner].Mark;
                var verdict = owner == BrainGraphMark.Suspended ? NpcTransitionVerdict.Suspended : verdictOf?.Invoke(edge.Transition) ?? NpcTransitionVerdict.NotJudged;
                var current = owner == BrainGraphMark.Active || owner == BrainGraphMark.Leaf;
                var left = _flashUntil[edge.Transition] - now;
                var flash = left <= 0 ? 0f : (float)Math.Min(1, left / FlashSeconds);
                var picked = edge.Transition == selectedTransition;
                if (verdict == edge.Verdict && current == edge.Current && picked == edge.Selected && Mathf.Approximately(flash, edge.Flash)) continue;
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
            for (var i = _edges.Length - 1; i >= 0; i--)
            {
                var e = _edges[i];
                if (e.Words.Length == 0 || (drawn != null && !drawn(e))) continue;
                var size = LabelSize(e.Words);
                if (new Rect(e.LabelAt - size * 0.5f, size).Contains(point)) return e;
            }
            return null;
        }

        /// <summary>The arrow that passes closest to a point of the canvas, within <paramref name="radius"/>; null for none.</summary>
        public BrainGraphEdge EdgeAt(Vector2 point, float radius)
        {
            BrainGraphEdge best = null;
            var least = radius * radius;
            foreach (var e in _edges)
            {
                // the whole line of a picked chip is drawn too
                var line = e.Chip && e.Selected ? e.Path : e.Line;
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
                        best = e;
                    }
                    a = b;
                }
            }
            return best;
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
