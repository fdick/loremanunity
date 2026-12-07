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

        // ── now ──

        public BrainGraphMark Mark;

        /// <summary>The time in the state and what it is doing; empty when the NPC is not in it.</summary>
        public string Live = string.Empty;

        public NpcFrameStatus Status;
        public bool Breakpoint;
        public bool Selected;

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

        public string Label = string.Empty;

        /// <summary>The curve (a cubic Bézier) and where its words stand.</summary>
        public Vector2 P0, P1, P2, P3, LabelAt;

        // ── now ──

        public NpcTransitionVerdict Verdict;

        /// <summary>The state it is checked in is active.</summary>
        public bool Current;

        /// <summary>The person picked this arrow.</summary>
        public bool Selected;

        /// <summary>1 right after the NPC took it, going down to 0.</summary>
        public float Flash;

        public int Version;

        public Vector2 PointAt(float t)
        {
            var u = 1 - t;
            return u * u * u * P0 + 3 * u * u * t * P1 + 3 * u * t * t * P2 + t * t * t * P3;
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
        private const double FlashSeconds = 1.2;

        private BrainGraphNode[] _states;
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
            if (edge.Label.Length == 0) return false;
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
        public static BrainGraphModel Build(BrainProgram program, IReadOnlyDictionary<long, Vector2> places = null, Func<int, string> conditionOf = null)
        {
            if (program == null) throw new ArgumentNullException(nameof(program));
            var model = new BrainGraphModel { Program = program, Places = places };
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

        private void Connect(Func<int, string> conditionOf)
        {
            var edges = new List<BrainGraphEdge>(Program.TransitionCount);
            var lanes = new Dictionary<(BrainGraphNode, BrainGraphNode), int>();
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
                Route(edge, lane);
                edges.Add(edge);
            }
            _edges = edges.ToArray();
            _flashUntil = new double[Program.TransitionCount];
            PlaceLabels();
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
                text = string.IsNullOrEmpty(condition) ? "if …" : "if " + condition;
            }
            else text = string.Empty;
            return text.Length > LabelLength ? text.Substring(0, LabelLength - 1) + "…" : text;
        }

        // near the name of a state; the two directions between a pair leave it a little above and a little below (a marker is too low for that)
        private static float AnchorY(Rect r, float aside) => r.yMin + Mathf.Min(r.height * 0.5f, CardHeight * 0.5f) + (r.height >= CardHeight ? aside : 0);

        private static void Route(BrainGraphEdge e, int lane)
        {
            var s = e.From.Rect;
            var t = e.To.Rect;
            var spread = lane * 15f;
            if (e.From == e.To)
            {
                e.P0 = new Vector2(s.center.x + 34 + spread, s.yMin);
                e.P3 = new Vector2(s.center.x - 34 - spread, s.yMin);
                e.P1 = e.P0 + new Vector2(34, -52 - spread);
                e.P2 = e.P3 + new Vector2(-34, -52 - spread);
            }
            else if (t.xMin >= s.xMax - 8) // to the right
            {
                e.P0 = new Vector2(s.xMax, AnchorY(s, -8) + spread);
                e.P3 = new Vector2(t.xMin, AnchorY(t, -8) + spread);
                var k = Mathf.Clamp((e.P3.x - e.P0.x) * 0.5f, 40, 220);
                e.P1 = e.P0 + new Vector2(k, 0);
                e.P2 = e.P3 - new Vector2(k, 0);
            }
            else if (t.xMax <= s.xMin + 8) // to the left
            {
                e.P0 = new Vector2(s.xMin, AnchorY(s, 12) + spread);
                e.P3 = new Vector2(t.xMax, AnchorY(t, 12) + spread);
                var k = Mathf.Clamp((e.P0.x - e.P3.x) * 0.5f, 40, 220);
                e.P1 = e.P0 - new Vector2(k, 0);
                e.P2 = e.P3 + new Vector2(k, 0);
            }
            else // above or below: the two directions between a pair take two sides of the middle
            {
                var down = t.center.y >= s.center.y;
                var middle = (Mathf.Max(s.xMin, t.xMin) + Mathf.Min(s.xMax, t.xMax)) * 0.5f;
                var x = middle + (down ? -1 : 1) * (26 + spread);
                e.P0 = new Vector2(Mathf.Clamp(x, s.xMin + 10, s.xMax - 10), down ? s.yMax : s.yMin);
                e.P3 = new Vector2(Mathf.Clamp(x, t.xMin + 10, t.xMax - 10), down ? t.yMin : t.yMax);
                var k = Mathf.Clamp(Mathf.Abs(e.P3.y - e.P0.y) * 0.5f, 24, 150) * (down ? 1 : -1);
                e.P1 = e.P0 + new Vector2(0, k);
                e.P2 = e.P3 - new Vector2(0, k);
            }
        }

        /// <summary>Roughly how big the words of a label are.</summary>
        public static Vector2 LabelSize(string label) => new Vector2(label.Length * 6.6f + 12, 18);

        // Words go where they cover the fewest blocks and other words: along the curve, a little above or below it.
        private void PlaceLabels()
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
                        foreach (var other in list)
                        {
                            var w = Mathf.Min(r.xMax, other.xMax) - Mathf.Max(r.xMin, other.xMin);
                            var h = Mathf.Min(r.yMax, other.yMax) - Mathf.Max(r.yMin, other.yMin);
                            if (w > 0 && h > 0) area += w * h;
                        }
                    }
                return area;
            }

            foreach (var block in Blocks) Add(block.Rect);
            foreach (var frame in Frames) Add(new Rect(frame.Rect.x, frame.Rect.y, frame.Rect.width, FrameHeader));

            float[] along = { 0.5f, 0.38f, 0.62f, 0.26f, 0.74f };
            float[] aside = { 0, -13, 13, -28, 28 };
            foreach (var edge in _edges)
            {
                edge.LabelAt = edge.PointAt(0.5f);
                if (edge.Label.Length == 0) continue;
                var size = LabelSize(edge.Label);
                var least = float.MaxValue;
                foreach (var t in along)
                {
                    var p = edge.PointAt(t);
                    foreach (var dy in aside)
                    {
                        var centre = p + new Vector2(0, dy);
                        var covered = Covered(new Rect(centre - size * 0.5f, size));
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
                targets.Add(edge.To.Kind == BrainGraphNodeKind.Frame ? new Rect(edge.To.Rect.position, new Vector2(CardWidth, CardHeight)) : edge.To.Rect);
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
                if (edge.Current && edge.From.Kind == BrainGraphNodeKind.AnyState) any = Union(Union(any, edge.From.Rect), edge.To.Kind == BrainGraphNodeKind.Frame ? new Rect(edge.To.Rect.position, new Vector2(CardWidth, CardHeight)) : edge.To.Rect);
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

        /// <summary>Around both ends of an arrow (a frame counts with its header only).</summary>
        public Rect AreaOf(BrainGraphEdge edge)
        {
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
                if (e.Label.Length == 0 || (drawn != null && !drawn(e))) continue;
                var size = LabelSize(e.Label);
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
                if (point.x < Mathf.Min(e.P0.x, e.P1.x, e.P2.x, e.P3.x) - radius || point.x > Mathf.Max(e.P0.x, e.P1.x, e.P2.x, e.P3.x) + radius) continue;
                if (point.y < Mathf.Min(e.P0.y, e.P1.y, e.P2.y, e.P3.y) - radius || point.y > Mathf.Max(e.P0.y, e.P1.y, e.P2.y, e.P3.y) + radius) continue;
                var a = e.P0;
                for (var i = 1; i <= 24; i++)
                {
                    var b = e.PointAt(i / 24f);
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
