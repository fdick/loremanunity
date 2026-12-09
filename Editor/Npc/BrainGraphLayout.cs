using System;
using System.Collections.Generic;
using Loreman.Npc;
using UnityEngine;

namespace Loreman.Dialogues.Editor
{
    // Where everything goes. Each level is laid out on its own, the innermost first: its states are placed as drawn in Loreman (moved apart where arrows and their words need the room),
    // its arrows are routed on a lattice, and the frame around it is made as big as all of that is. The outer level then treats the frame as one block.
    internal sealed partial class BrainGraphModel
    {
        private const float Cell = BrainGraphLattice.Cell;

        // the sizes of what Loreman draws for a state, which its places are measured in
        private const float LoremanWidth = 248;
        private const float LoremanHeight = 72;
        private const float LoremanExitHeight = 40;

        // a gap in a drawing wider than this is drawn this wide: a place that is far off by a mistake does not make a canvas of millions
        private const float WidestGap = 640;

        // a level that would need a lattice of more points than this is arranged instead
        private const int MostPoints = 900000;

        // the search for ways is bounded: past this the rest are found by a quick, greedy search that keeps to the same rules
        private const int SearchSteps = 1500000;

        private sealed class LevelPlan
        {
            public int Level;
            public Vector2 Size;
            public readonly List<BrainGraphLink> Links = new List<BrainGraphLink>();

            /// <summary>Arrows that go out of this level to an exit further out: where each leaves the frame around it, below the top of the frame.</summary>
            public readonly Dictionary<BrainGraphLink, float> Leaving = new Dictionary<BrainGraphLink, float>();

            public readonly Dictionary<BrainGraphLink, List<Vector2>> LeavingCorners = new Dictionary<BrainGraphLink, List<Vector2>>();

            // what the unfolded line of a chip goes around
            public readonly List<Rect> Obstacles = new List<Rect>();
        }

        private readonly List<BrainGraphLink> _links = new List<BrainGraphLink>();
        private LevelPlan[] _plans;
        private int _searched;

        /// <summary>The arrows as they are drawn: the transitions from one block to another are one line.</summary>
        public IReadOnlyList<BrainGraphLink> Links => _links;

        // ── the blocks and the arrows, before they have places ──

        private void MakeNodes()
        {
            var count = Program.StateCount;
            _states = new BrainGraphNode[count];
            var goesBack = new bool[count];
            for (var i = 0; i < Program.TransitionCount; i++)
            {
                var t = Program.Transition(i);
                if (t.To < 0) goesBack[t.Level] = true;
            }
            var depth = new int[count];
            for (var i = 0; i < count; i++)
            {
                var state = Program.State(i);
                if (state.ChildCount == 0) continue;
                for (var index = state.FirstChild; index < state.FirstChild + state.ChildCount; index++)
                {
                    depth[index] = i == 0 ? 0 : depth[i] + 1;
                    var node = Make(Program.State(index), new Rect(Vector2.zero, BaseSize(Program.State(index))), depth[index]);
                    if (Program.State(index).Action != null)
                    {
                        // before “uninterruptible”, which Make appends
                        node.Subtitle = BrainWords.Action(Program, index, _names) + node.Subtitle.Substring(Program.State(index).Action.Name.Length);
                        node.Details = BrainWords.Arguments(Program, index, _names);
                    }
                    _states[index] = node;
                    (node.Kind == BrainGraphNodeKind.Frame ? Frames : Blocks).Add(node);
                }
                var inner = i == 0 ? 0 : depth[i] + 1;
                if (state.Kind != NpcStateKind.Parallel && state.Globals.Count > 0) _any[i] = Marker(BrainGraphNodeKind.AnyState, i, new Rect(0, 0, AnyWidth, MarkerHeight), inner, "Any time");
                if (goesBack[i]) _back[i] = Marker(BrainGraphNodeKind.Back, i, new Rect(0, 0, BackWidth, MarkerHeight), inner, "Resume");
            }
        }

        private void MakeEdges(Func<int, string> conditionOf)
        {
            var edges = new List<BrainGraphEdge>(Program.TransitionCount);
            var between = new Dictionary<(BrainGraphNode, BrainGraphNode), BrainGraphLink>();
            for (var i = 0; i < Program.TransitionCount; i++)
            {
                var t = Program.Transition(i);
                var from = t.Kind == NpcTransitionKind.Global ? AnyState(t.Level) : Node(t.From);
                var to = t.To < 0 ? Back(t.Level) : Node(t.To);
                if (from == null || to == null) continue;
                if (!between.TryGetValue((from, to), out var link))
                {
                    between[(from, to)] = link = new BrainGraphLink { From = from, To = to, Level = t.To > 0 ? Program.State(t.To).Parent : t.Level };
                    _links.Add(link);
                }
                var edge = new BrainGraphEdge
                {
                    Transition = i, Kind = t.Kind, From = from, To = to, Owner = t.Kind == NpcTransitionKind.Global ? t.Level : t.From, Label = LabelOf(t, conditionOf), Link = link,
                };
                link.Edges.Add(edge);
                edges.Add(edge);
            }
            _edges = edges.ToArray();
            _flashUntil = new double[Program.TransitionCount];
            foreach (var link in _links) link.Words = link.Edges.Count > 1 ? "×" + link.Edges.Count : link.Edges[0].Label.Length > 0 ? link.Edges[0].Label : "right away";
        }

        private string LabelOf(BrainTransition t, Func<int, string> conditionOf)
        {
            string text;
            if (t.Kind == NpcTransitionKind.Finish)
            {
                var state = Program.State(t.From);
                switch (t.On)
                {
                    // as Loreman says it: the state has ended, and how
                    case NpcFinishOn.Success: text = "end: success"; break;
                    case NpcFinishOn.Failure: text = "end: failure"; break;
                    case NpcFinishOn.Outcome: text = "end: " + (state.Action != null && t.OnIndex >= 0 && t.OnIndex < state.Action.Outcomes.Count ? state.Action.Outcomes[t.OnIndex] : "outcome"); break;
                    case NpcFinishOn.Exit: text = "end: " + (t.OnIndex >= 0 && t.OnIndex < state.Exits.Count ? state.Exits[t.OnIndex] : "exit"); break;
                    default: text = "end"; break;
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

        /// <summary>Roughly how big the words of an arrow are (with room to spare: they are cut off where it is not enough).</summary>
        public static Vector2 LabelSize(string label)
        {
            var width = 12f;
            foreach (var c in label)
                width += "il.,:;'|!jI ".IndexOf(c) >= 0 ? 3.6f : "()[]ftr/-1".IndexOf(c) >= 0 ? 5f : "mwMW@→×".IndexOf(c) >= 0 ? 10.4f : c == '…' ? 11f : char.IsUpper(c) || "<>=+".IndexOf(c) >= 0 ? 8.2f : 6.7f;
            return new Vector2(Mathf.Ceil(width), BrainGraphLattice.WordsHeight);
        }

        // ── sizes ──

        private static float Up(float value) => Mathf.Ceil(value / Cell - 0.001f) * Cell;

        private static float Near(float value) => Mathf.Round(value / Cell) * Cell;

        // what Loreman draws for the state: the room the designer gave it
        private static Vector2 BaseSize(BrainState state) =>
            state.Kind == NpcStateKind.Exit ? new Vector2(ExitWidth, ExitHeight) : new Vector2(CardWidth, CardHeight);

        // a block with many arrows grows, so that each has a port of its own on the side it comes to
        private static Vector2 Sized(BrainState state, int arrows)
        {
            var size = BaseSize(state);
            var height = Mathf.Min(14, (arrows + 1) / 2 + 1) * Cell;
            return new Vector2(size.x, Mathf.Max(size.y, height));
        }

        // ── laying out ──

        private void LayOut()
        {
            var count = Program.StateCount;
            _plans = new LevelPlan[count];
            var degree = new Dictionary<BrainGraphNode, int>();
            void Count(BrainGraphNode node)
            {
                degree.TryGetValue(node, out var n);
                degree[node] = n + 1;
            }
            foreach (var link in _links)
            {
                Count(link.From);
                Count(link.To);
            }

            // the children come after their parent in a program, so going backwards every size is known when it is needed
            for (var i = count - 1; i >= 0; i--)
                if (Program.State(i).ChildCount > 0)
                    _plans[i] = new LevelPlan { Level = i };
            foreach (var link in _links) _plans[link.Level].Links.Add(link);
            for (var i = count - 1; i >= 0; i--)
                if (_plans[i] != null)
                    LayLevel(_plans[i], degree);

            Settle();
        }

        private void LayLevel(LevelPlan plan, Dictionary<BrainGraphNode, int> degree)
        {
            var level = Program.State(plan.Level);
            var count = level.ChildCount;
            var nodes = new BrainGraphNode[count];
            var size = new Vector2[count];
            for (var c = 0; c < count; c++)
            {
                var state = Program.State(level.FirstChild + c);
                nodes[c] = _states[state.Index];
                degree.TryGetValue(nodes[c], out var arrows);
                size[c] = state.ChildCount > 0 ? nodes[c].Rect.size : Sized(state, arrows);
            }

            var drawn = new Vector2[count]; // the places in the drawing
            var card = new Vector2[count]; // and the size each had in it
            var placed = Drawn(level, drawn, card);
            if (!placed)
            {
                Arrange(level, size, drawn);
                size.CopyTo(card, 0);
            }

            var at = Spread(plan, nodes, drawn, card, size, degree, 1);
            if (placed && Points(at, size) > MostPoints)
            {
                // scattered so widely that it could not be routed: arranged, as a brain without places is
                placed = false;
                Arrange(level, size, drawn);
                size.CopyTo(card, 0);
                at = Spread(plan, nodes, drawn, card, size, degree, 1);
            }
            if (placed) PlacedLevels++;
            else ArrangedLevels++;

            for (var c = 0; c < count; c++) nodes[c].Rect = new Rect(at[c], size[c]);
            ChooseChips(plan, nodes);
            var again = HasChips(plan); // once more, with room for the chips beside their states
            var air = 1f;
            for (var attempt = 0; ; attempt++)
            {
                if (again)
                {
                    at = Spread(plan, nodes, drawn, card, size, degree, air);
                    for (var c = 0; c < count; c++) nodes[c].Rect = new Rect(at[c], size[c]);
                }
                PlaceMarkers(plan, nodes);
                if (Route(plan, level, nodes, attempt == 2)) return;
                // not every arrow found a way of its own: the same again with wider gaps
                again = true;
                air *= 1.5f;
            }
        }

        private static float Points(Vector2[] at, Vector2[] size)
        {
            var max = Vector2.zero;
            for (var i = 0; i < at.Length; i++) max = Vector2.Max(max, at[i] + size[i]);
            return (max.x / Cell + 40) * (max.y / Cell + 40);
        }

        /// <summary>The places of Loreman. False: the level has none (no build, or every state in one spot) and is to be arranged.</summary>
        private bool Drawn(BrainState level, Vector2[] place, Vector2[] card)
        {
            if (Places == null) return false;
            var count = level.ChildCount;
            var has = new bool[count];
            var found = 0;
            var together = true;
            var first = default(Vector2);
            var bottom = float.MinValue;
            var left = float.MaxValue;
            for (var c = 0; c < count; c++)
            {
                var state = Program.State(level.FirstChild + c);
                card[c] = new Vector2(state.Kind == NpcStateKind.Exit ? ExitWidth : LoremanWidth, state.Kind == NpcStateKind.Exit ? LoremanExitHeight : LoremanHeight);
                if (!Places.TryGetValue(state.Key, out var p)) continue;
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
                if (!has[c]) place[c] = new Vector2(left + next++ * (LoremanWidth + RowGap), bottom + LoremanHeight + 2 * RowGap);
            return true;
        }

        // Moves the states apart where arrows need room, without changing their order: along each axis a state moves over by as much as what is wholly before it must be further from it, and
        // never less than what is before it did. States drawn in one column or row stay in one.
        /// <param name="air">1 as a rule; more where the arrows of the level did not all find a way.</param>
        private Vector2[] Spread(LevelPlan plan, BrainGraphNode[] nodes, Vector2[] drawn, Vector2[] card, Vector2[] size, Dictionary<BrainGraphNode, int> degree, float air)
        {
            var count = nodes.Length;
            var index = new Dictionary<BrainGraphNode, int>(count);
            for (var c = 0; c < count; c++) index[nodes[c]] = c;

            var linked = new Dictionary<(int, int), (float Words, int Arrows)>();
            var chipLeft = new float[count];
            var chipRight = new float[count];
            foreach (var link in plan.Links)
            {
                if (link.Chip)
                {
                    var incoming = link.From.Kind == BrainGraphNodeKind.AnyState;
                    if (!index.TryGetValue(incoming ? link.To : link.From, out var state)) continue;
                    var side = incoming ? chipLeft : chipRight;
                    side[state] = Mathf.Max(side[state], LabelSize(link.Words).x + 2 * Cell);
                    continue;
                }
                if (!index.TryGetValue(link.From, out var a) || !index.TryGetValue(link.To, out var b) || a == b) continue;
                var key = a < b ? (a, b) : (b, a);
                linked.TryGetValue(key, out var so);
                linked[key] = (Mathf.Max(so.Words, LabelSize(link.Words).x), so.Arrows + 1);
            }

            var original = (Vector2[])drawn.Clone();
            for (var axis = 0; axis < 2; axis++) Close(original, card, axis);

            var channel = Channels(linked, original, card);

            var result = new Vector2[count];
            for (var axis = 0; axis < 2; axis++)
            {
                var other = 1 - axis;
                var wide = channel[axis] > 3 || air > 1 ? Up((Mathf.Max(channel[axis], 4) + 3) * Cell * air) : 0;
                var order = new int[count];
                for (var i = 0; i < count; i++) order[i] = i;
                Array.Sort(order, (a, b) => original[a][axis] != original[b][axis] ? original[a][axis].CompareTo(original[b][axis]) : a.CompareTo(b));

                var start = new float[count];
                var shift = new float[count];
                var least = 0f;
                var n = 0;
                while (n < count)
                {
                    // what was drawn at one coordinate stays at one
                    var end = n + 1;
                    while (end < count && original[order[end]][axis] - original[order[n]][axis] < 4) end++;
                    var p = Near(original[order[n]][axis]);
                    for (var m = n; m < end; m++)
                    {
                        var j = order[m];
                        start[j] = p;
                        for (var k = 0; k < n; k++)
                        {
                            var i = order[k];
                            var gap = original[j][axis] - original[i][axis] - card[i][axis];
                            if (gap < -0.5f) continue; // not wholly before it
                            var level = original[i][other] < original[j][other] + card[j][other] && original[j][other] < original[i][other] + card[i][other];
                            linked.TryGetValue(i < j ? (i, j) : (j, i), out var joined);
                            var need = 0f;
                            if (joined.Arrows > 0 || level)
                            {
                                degree.TryGetValue(nodes[i], out var di);
                                degree.TryGetValue(nodes[j], out var dj);
                                // a lane for every other arrow that may turn in the gap
                                var lanes = Mathf.Clamp((di + dj - 2 * joined.Arrows) / 4, 0, 4) * Cell;
                                if (axis == 0)
                                {
                                    // the words with a cell before them and the head of the arrow after
                                    need = (joined.Arrows > 0 ? Up(joined.Words) + 3 * Cell : 4 * Cell) + lanes;
                                    need = Mathf.Max(need, Up(chipRight[i] + chipLeft[j]) + 3 * Cell);
                                }
                                else need = (joined.Arrows > 0 ? 5 * Cell : 4 * Cell) + lanes;
                            }
                            need = Mathf.Max(Mathf.Max(need, wide), Up(Mathf.Max(0, gap)));
                            least = Mathf.Max(least, shift[i] + start[i] + size[i][axis] + need - p);
                        }
                    }
                    for (var m = n; m < end; m++) shift[order[m]] = least;
                    n = end;
                }
                for (var i = 0; i < count; i++) result[i][axis] = start[i] + shift[i];
            }
            PullApart(result, size);
            return result;
        }

        // How many lanes each gap between columns (0) and between rows (1) should have in a crowded level: the arrows that must get across the busiest line through it, shared among the gaps
        // they can take. A level with few arrows needs none of it.
        private static Vector2 Channels(Dictionary<(int, int), (float Words, int Arrows)> linked, Vector2[] place, Vector2[] card)
        {
            var count = place.Length;
            var bands = new int[2]; // columns, rows: states whose projections touch are one
            var cut = new int[2];
            for (var axis = 0; axis < 2; axis++)
            {
                var order = new int[count];
                for (var i = 0; i < count; i++) order[i] = i;
                Array.Sort(order, (a, b) => place[a][axis] != place[b][axis] ? place[a][axis].CompareTo(place[b][axis]) : a.CompareTo(b));
                var band = new int[count];
                var end = float.MinValue;
                var n = -1;
                foreach (var i in order)
                {
                    if (place[i][axis] > end) n++;
                    end = Mathf.Max(end, place[i][axis] + card[i][axis]);
                    band[i] = n;
                }
                bands[axis] = n + 1;
                var across = new int[n + 2];
                foreach (var pair in linked)
                {
                    var a = band[pair.Key.Item1];
                    var b = band[pair.Key.Item2];
                    if (a == b) continue;
                    across[Math.Min(a, b)] += pair.Value.Arrows;
                    across[Math.Max(a, b)] -= pair.Value.Arrows;
                }
                var so = 0;
                for (var k = 0; k <= n; k++)
                {
                    so += across[k];
                    cut[axis] = Math.Max(cut[axis], so);
                }
            }
            // what crosses from column to column goes along the gaps between the rows, and the other way round
            return new Vector2(Mathf.Min(24, cut[1] / (float)(bands[0] + 1)), Mathf.Min(24, cut[0] / (float)(bands[1] + 1)));
        }

        private static void Close(Vector2[] place, Vector2[] card, int axis)
        {
            var order = new int[place.Length];
            for (var i = 0; i < order.Length; i++) order[i] = i;
            Array.Sort(order, (a, b) => place[a][axis] != place[b][axis] ? place[a][axis].CompareTo(place[b][axis]) : a.CompareTo(b));
            var end = float.MinValue;
            var cut = 0f;
            foreach (var i in order)
            {
                var at = place[i][axis] - cut;
                if (end > float.MinValue && at > end + WidestGap) cut += at - end - WidestGap;
                place[i][axis] -= cut;
                end = Mathf.Max(end, place[i][axis] + card[i][axis]);
            }
        }

        // states drawn on top of each other could have no arrows: they go down until each is seen
        private static void PullApart(Vector2[] at, Vector2[] size)
        {
            var order = new int[at.Length];
            for (var i = 0; i < order.Length; i++) order[i] = i;
            Array.Sort(order, (a, b) => at[a].y != at[b].y ? at[a].y.CompareTo(at[b].y) : at[a].x != at[b].x ? at[a].x.CompareTo(at[b].x) : a.CompareTo(b));
            for (var n = 1; n < order.Length; n++)
            {
                var i = order[n];
                var moved = true;
                while (moved)
                {
                    moved = false;
                    for (var m = 0; m < n; m++)
                    {
                        var j = order[m];
                        const float apart = 2 * Cell - 1;
                        if (at[i].x >= at[j].x + size[j].x + apart || at[j].x >= at[i].x + size[i].x + apart || at[i].y >= at[j].y + size[j].y + apart || at[j].y >= at[i].y + size[i].y + apart) continue;
                        at[i].y = at[j].y + size[j].y + 4 * Cell;
                        moved = true;
                    }
                }
            }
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
                    y += sizes[i].y + RowGap;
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
                        var size = sizes[i];
                        at[i] = new Vector2(x, y);
                        y += size.y + RowGap;
                        width = Mathf.Max(width, size.x);
                    }
                    tallest = Mathf.Max(tallest, y - RowGap - top);
                    x += width + ColumnGap;
                    inBand++;
                }
        }

        // ── “At any time”, “Back” and their chips ──

        private static Rect BoundsOf(BrainGraphNode[] nodes)
        {
            var area = nodes[0].Rect;
            foreach (var node in nodes) area = Union(area, node.Rect);
            return area;
        }

        // a marker whose arrows would be long gives each of them a chip; one with only near ones keeps its lines
        private void ChooseChips(LevelPlan plan, BrainGraphNode[] nodes)
        {
            PlaceMarkers(plan, nodes);
            var far = new HashSet<BrainGraphNode>();
            var kept = new HashSet<BrainGraphNode>();
            var marked = new List<(BrainGraphLink Link, BrainGraphNode Marker)>();
            foreach (var link in plan.Links)
            {
                var any = link.From.Kind == BrainGraphNodeKind.AnyState;
                var back = link.To.Kind == BrainGraphNodeKind.Back;
                if (!any && !back) continue;
                if (any && back)
                {
                    // from one marker to the other: there is no state to put a chip at
                    kept.Add(link.From);
                    kept.Add(link.To);
                    continue;
                }
                var marker = any ? link.From : link.To;
                var state = any ? link.To : link.From;
                marked.Add((link, marker));
                var a = marker.Rect;
                var b = state.Rect;
                var near = new Vector2(Mathf.Clamp(a.center.x, b.xMin, b.xMax), Mathf.Clamp(a.center.y, b.yMin, b.yMax));
                var from = new Vector2(Mathf.Clamp(near.x, a.xMin, a.xMax), Mathf.Clamp(near.y, a.yMin, a.yMax));
                var distant = Mathf.Abs(near.x - from.x) + Mathf.Abs(near.y - from.y) > NearLength;
                var between = Rect.MinMaxRect(Mathf.Min(near.x, from.x) - 1, Mathf.Min(near.y, from.y) - 1, Mathf.Max(near.x, from.x) + 1, Mathf.Max(near.y, from.y) + 1);
                foreach (var node in nodes)
                    distant |= node != state && node.Rect.Overlaps(between);
                if (distant) far.Add(marker);
            }
            foreach (var (link, marker) in marked)
            {
                if (!far.Contains(marker)) continue;
                link.Chip = true;
                var any = link.From.Kind == BrainGraphNodeKind.AnyState;
                var label = link.Edges[0].Label;
                if (link.Edges.Count > 1) link.Words = any ? "Any time ×" + link.Edges.Count : "×" + link.Edges.Count + " → Resume";
                else if (any) link.Words = label.Length > 0 ? "Any time: " + label : "Any time";
                else link.Words = label.Length > 0 ? label + " → Resume" : "→ Resume";
                marker.Hidden = !kept.Contains(marker);
            }
        }

        private static bool HasChips(LevelPlan plan)
        {
            foreach (var link in plan.Links)
                if (link.Chip) return true;
            return false;
        }

        private void PlaceMarkers(LevelPlan plan, BrainGraphNode[] nodes)
        {
            var area = BoundsOf(nodes);
            if (_any.TryGetValue(plan.Level, out var any))
            {
                var gap = any.Hidden ? AnyWidth + 4 * Cell : AnyOffset;
                any.Rect = new Rect(Near(area.xMin - gap), Near(area.yMin), AnyWidth, MarkerHeight);
            }
            if (_back.TryGetValue(plan.Level, out var back)) back.Rect = new Rect(Near(area.xMax + BackGap), Near(area.yMin), BackWidth, MarkerHeight);
        }

        // ── the ways ──

        private static Func<int, Vector2, float> Toward(Rect self, Rect other)
        {
            var right = other.xMin >= self.xMax;
            var left = other.xMax <= self.xMin;
            var below = other.yMin >= self.yMax;
            var above = other.yMax <= self.yMin;
            var name = self.yMin + Mathf.Min(self.height * 0.5f, CardHeight * 0.5f);
            var across = Mathf.Clamp(other.center.x, self.xMin + 2 * Cell, self.xMax - 2 * Cell);
            return (side, point) =>
            {
                var cost = side == 0 ? right ? 0f : left ? 96 : 32
                    : side == 2 ? left ? 0f : right ? 96 : 32
                    : side == 1 ? below ? right || left ? 20 : 0f : above ? 96 : 40
                    : above ? right || left ? 20 : 0f : below ? 96 : 40;
                return cost + ((side & 1) == 0 ? Mathf.Abs(point.y - name) * 0.2f : Mathf.Abs(point.x - across) * 0.08f);
            };
        }

        private static float Round(BrainGraphNode node) => !node.IsState || node.StateKind == NpcStateKind.Exit ? node.Rect.height * 0.5f : 0;

        private sealed class Job
        {
            public BrainGraphLink Link;
            public int Id;
            public BrainGraphLattice.Request Request;
            public BrainGraphLattice.Way Way;
            public float Width; // of its words
            public float Length;
            public bool Leaving; // out of this level: no words here
        }

        /// <returns>False (and nothing is kept) when an arrow found no way of its own and this is not the last try.</returns>
        private bool Route(LevelPlan plan, BrainState level, BrainGraphNode[] nodes, bool last)
        {
            var obstacles = new List<BrainGraphNode>(nodes);
            if (_any.TryGetValue(plan.Level, out var any) && !any.Hidden) obstacles.Add(any);
            if (_back.TryGetValue(plan.Level, out var back) && !back.Hidden) obstacles.Add(back);

            var area = BoundsOf(nodes);
            if (any != null && !any.Hidden) area = Union(area, any.Rect);
            if (back != null && !back.Hidden) area = Union(area, back.Rect);

            // arrows from further in that go on to an exit further out
            var leaving = new List<BrainGraphLink>();
            foreach (var link in _links)
                if (link.Level != plan.Level && link.From.IsState && link.From.State != plan.Level && Inside(link.From.State, plan.Level) && Inside(plan.Level, link.Level))
                    leaving.Add(link);

            var chipLeft = 0f;
            var chipRight = 0f;
            foreach (var link in plan.Links)
            {
                if (!link.Chip) continue;
                var w = LabelSize(link.Words).x;
                if (link.From.Kind == BrainGraphNodeKind.AnyState) chipLeft = Mathf.Max(chipLeft, w);
                else chipRight = Mathf.Max(chipRight, w);
            }
            var margin = 6 + Mathf.Min(14, plan.Links.Count / 6);
            var lattice = BrainGraphLattice.Around(area, margin + Mathf.CeilToInt(chipLeft / Cell), margin, margin + Mathf.CeilToInt(chipRight / Cell), margin);
            foreach (var node in obstacles) lattice.BlockWithPorts(node.Rect);

            var content = area;
            var startsAt = Starts.Count;
            if (level.Kind != NpcStateKind.Parallel && level.StartChild >= 0 && _states[level.StartChild] != null)
            {
                var start = _states[level.StartChild].Rect;
                var to = new Vector2(start.xMin, start.yMin + Mathf.Min(start.height, CardHeight) - Cell);
                var from = to - new Vector2(StartLength, 0);
                lattice.Take(to, to - new Vector2(2 * Cell, 0), -1);
                lattice.Block(new Rect(to.x - 2 * Cell, to.y, Cell, 0));
                Starts.Add(new BrainGraphStart(plan.Level, level.StartChild, from, to));
                content = Union(content, new Rect(from.x - 6, from.y - 6, StartLength + 6, 12));
            }

            var id = 0;
            foreach (var link in plan.Links)
                if (link.Chip)
                {
                    PlaceChip(lattice, link, ++id);
                    content = Union(content, link.ChipRect);
                    content = Union(content, Around(link.ChipLine[0], link.ChipLine[1]));
                }

            var jobs = new List<Job>();
            foreach (var link in leaving)
            {
                var source = Source(link, plan.Level, lattice, out var ports);
                jobs.Add(new Job { Link = link, Id = ++id, Leaving = true, Request = new BrainGraphLattice.Request { From = ports, Target = source }, Length = 0 });
            }
            foreach (var link in plan.Links)
            {
                if (link.Chip) continue;
                var source = Source(link, plan.Level, lattice, out var ports);
                var to = link.To.Rect;
                List<BrainGraphLattice.Port> targets;
                if (link.From == link.To)
                {
                    // out on the right of the top, back in on the left of it
                    var middle = to.center.x;
                    ports = lattice.PortsOf(to, (side, p) => side == 3 && p.x > middle + Cell ? p.x - middle : side == 1 && p.x > middle + Cell ? 100 + p.x - middle : 100000);
                    targets = lattice.PortsOf(to, (side, p) => side == 3 && p.x < middle - Cell ? middle - p.x : side == 1 && p.x < middle - Cell ? 100 + middle - p.x : 100000);
                    ports.RemoveAll(p => p.Penalty >= 100000);
                    targets.RemoveAll(p => p.Penalty >= 100000);
                }
                else targets = lattice.PortsOf(to, Toward(to, source), Round(link.To));
                var gap = Mathf.Abs(source.center.x - to.center.x) + Mathf.Abs(source.center.y - to.center.y);
                jobs.Add(new Job
                {
                    Link = link, Id = ++id, Request = new BrainGraphLattice.Request { From = ports, To = targets, Target = to },
                    Width = LabelSize(link.Words).x, Length = link.From == link.To ? 1 : 1 + gap,
                });
            }
            // the shortest first: they have the least choice
            jobs.Sort((a, b) => a.Length != b.Length ? a.Length.CompareTo(b.Length) : a.Id.CompareTo(b.Id));

            foreach (var job in jobs)
            {
                Search(lattice, job);
                if (last || (job.Way != null && !job.Way.Shares)) continue;
                Starts.RemoveRange(startsAt, Starts.Count - startsAt);
                return false;
            }
            // once more, now that all are there: each may find a way that crosses less
            foreach (var job in jobs)
            {
                if (_searched > SearchSteps || job.Way == null || job.Way.Shares) continue;
                lattice.Unmark(job.Way, job.Id);
                var was = job.Way;
                job.Way = null;
                Search(lattice, job);
                if (job.Way == null || job.Way.Shares)
                {
                    job.Way = was;
                    lattice.Mark(was, job.Id);
                }
            }

            foreach (var job in jobs)
            {
                var link = job.Link;
                if (job.Way == null)
                {
                    // nowhere to go at all (it would take a layout nothing can be read of): a straight line says what it joins
                    var a = link.From.Rect.center;
                    var b = link.To.Rect.center;
                    var straight = new List<Vector2> { a, new Vector2(b.x, a.y), b };
                    link.Corners = straight.ToArray();
                    link.LabelAt = b;
                    link.Routed = false;
                    continue;
                }
                var corners = lattice.CornersOf(job.Way);
                foreach (var point in corners) content = Union(content, new Rect(point, Vector2.zero));
                if (job.Leaving)
                {
                    plan.LeavingCorners[link] = corners;
                    continue;
                }
                link.Corners = corners.ToArray();
                link.Routed = true;
                link.Shares = job.Way.Shares;
                // (where there is not even room for a badge, it goes on the middle of the line all the same: no arrow is left without one)
                link.Badge = !job.Way.HasWords || job.Way.WordsWidth < job.Width;
                link.LabelAt = job.Way.HasWords ? job.Way.WordsAt : lattice.PointOf(job.Way.Nodes[job.Way.Nodes.Count / 2]);
                link.WordsWidth = job.Way.HasWords ? job.Way.WordsWidth : BrainGraphLattice.BadgeWidth;
                content = Union(content, new Rect(link.LabelAt.x - link.WordsWidth * 0.5f, link.LabelAt.y - 8, link.WordsWidth, 16));
            }

            if (any != null && any.Hidden) content = Tuck(lattice, any, content, false);
            if (back != null && back.Hidden) content = Tuck(lattice, back, content, true);

            // the size of the level, and everything measured from its top left
            var min = new Vector2(Mathf.Floor(content.xMin / Cell) * Cell, Mathf.Floor(content.yMin / Cell) * Cell);
            plan.Size = new Vector2(Up(content.xMax) - min.x, Up(content.yMax) - min.y);
            foreach (var node in obstacles) plan.Obstacles.Add(Moved(node.Rect, -min));
            foreach (var node in nodes) node.Rect = Moved(node.Rect, -min);
            if (any != null) any.Rect = Moved(any.Rect, -min);
            if (back != null) back.Rect = Moved(back.Rect, -min);
            for (var s = startsAt; s < Starts.Count; s++) Starts[s] = new BrainGraphStart(Starts[s].Level, Starts[s].State, Starts[s].From - min, Starts[s].To - min);
            foreach (var link in plan.Links) link.Move(-min);

            var frameWidth = plan.Level == 0 ? plan.Size.x : Mathf.Max(CardWidth, plan.Size.x + 2 * FramePadding);
            foreach (var pair in plan.LeavingCorners)
            {
                var corners = pair.Value;
                for (var i = 0; i < corners.Count; i++) corners[i] += new Vector2(FramePadding, FrameHeader) - min;
                // straight on to the side of the frame
                var end = new Vector2(frameWidth, corners[corners.Count - 1].y);
                corners.Add(end);
                plan.Leaving[pair.Key] = end.y;
            }
            if (plan.Level > 0) _states[plan.Level].Rect = new Rect(0, 0, frameWidth, FrameHeader + plan.Size.y + FramePadding);
            return true;
        }

        private int LevelOf(BrainGraphNode node) => node.IsState ? Program.State(node.State).Parent : node.State;

        // A marker that is only seen when a chip unfolds takes no room of its own: it goes where nothing is, or above everything when there is no such place.
        private static Rect Tuck(BrainGraphLattice lattice, BrainGraphNode marker, Rect content, bool fromRight)
        {
            var size = marker.Rect.size;
            var top = Up(content.yMin);
            var left = Up(content.xMin);
            var across = Mathf.FloorToInt((content.xMax - size.x - left) / Cell);
            for (var y = top; y + size.y <= content.yMax; y += Cell)
                for (var i = 0; i <= across; i++)
                {
                    var place = new Rect(left + (fromRight ? across - i : i) * Cell, y, size.x, size.y);
                    if (!lattice.Clear(new Rect(place.x - Cell, place.y - Cell, place.width + 2 * Cell, place.height + 2 * Cell))) continue;
                    marker.Rect = place;
                    return content;
                }
            marker.Rect = new Rect(fromRight ? Near(content.xMax - size.x) : left, Near(content.yMin - size.y - 2 * Cell), size.x, size.y);
            return Union(content, marker.Rect);
        }

        // is a state inside a level (or the level itself)
        private bool Inside(int state, int level)
        {
            for (var s = state; s > 0; s = Program.State(s).Parent)
                if (s == level) return true;
            return level == 0;
        }

        // where an arrow starts in a level: its block, or the point of the side of the frame it comes out of
        private Rect Source(BrainGraphLink link, int level, BrainGraphLattice lattice, out List<BrainGraphLattice.Port> ports)
        {
            var from = link.From;
            if (!from.IsState || Program.State(from.State).Parent == level)
            {
                ports = lattice.PortsOf(from.Rect, Toward(from.Rect, LevelOf(link.To) == level ? link.To.Rect : new Rect(from.Rect.xMax + 1000, from.Rect.y, 1, 1)), Round(from));
                return from.Rect;
            }
            var s = from.State;
            while (Program.State(s).Parent != level) s = Program.State(s).Parent;
            var frame = _states[s].Rect;
            ports = new List<BrainGraphLattice.Port>();
            if (_plans[s].Leaving.TryGetValue(link, out var down))
            {
                var node = lattice.NodeAt(new Vector2(frame.xMax, frame.yMin + down));
                if (node >= 0) ports.Add(new BrainGraphLattice.Port(node, 0, 0));
            }
            if (ports.Count == 0) ports = lattice.PortsOf(frame, (side, p) => side == 0 ? 0 : 100);
            return frame;
        }

        private void Search(BrainGraphLattice lattice, Job job)
        {
            var request = job.Request;
            var greedy = _searched > SearchSteps;
            request.Relaxed = false;
            request.WordsWidth = greedy || job.Leaving ? 0 : job.Width;
            request.Quick = greedy;
            request.Weight = greedy ? 1.6f : 1.1f;
            // one arrow does not eat the budget of the others
            request.Limit = greedy ? int.MaxValue : 150000;
            request.Looked = 0;
            var way = lattice.Find(request);
            if (way == null && !greedy)
            {
                request.WordsWidth = 0;
                request.Quick = true;
                request.Weight = 1.6f;
                request.Limit = int.MaxValue;
                way = lattice.Find(request);
            }
            if (way == null)
            {
                request.Relaxed = true;
                request.WordsWidth = 0;
                request.Weight = 3f;
                request.Limit = int.MaxValue;
                way = lattice.Find(request);
            }
            _searched += request.Looked;
            if (way == null) return;
            lattice.Mark(way, job.Id);
            job.Way = way;
            if (job.Leaving) return;
            if (way.HasWords) return;
            if (!lattice.PlaceWords(way, job.Width, job.Id)) lattice.PlaceWords(way, BrainGraphLattice.BadgeWidth, job.Id);
        }

        // a chip stands at a port of its state: left of it for what comes in, right of it for what goes out, above or below when there is no room there
        private void PlaceChip(BrainGraphLattice lattice, BrainGraphLink link, int id)
        {
            var incoming = link.From.Kind == BrainGraphNodeKind.AnyState;
            var block = (incoming ? link.To : link.From).Rect;
            var width = LabelSize(link.Words).x;
            var sides = incoming ? new[] { 2, 3, 1, 0 } : new[] { 0, 1, 3, 2 };
            const float arrow = 2 * Cell;
            foreach (var side in sides)
            {
                var upright = side == 0 || side == 2;
                var ports = lattice.PortsOf(block, (s, p) => s == side ? upright ? Mathf.Abs(p.y - block.yMin - 2 * Cell) : p.x - block.xMin : 100000, Round(incoming ? link.To : link.From));
                ports.RemoveAll(p => p.Penalty >= 100000);
                ports.Sort((a, b) => a.Penalty != b.Penalty ? a.Penalty.CompareTo(b.Penalty) : a.Node.CompareTo(b.Node));
                foreach (var port in ports)
                {
                    var at = lattice.PointOf(port.Node);
                    var end = at + (side == 0 ? new Vector2(arrow, 0) : side == 1 ? new Vector2(0, arrow) : side == 2 ? new Vector2(-arrow, 0) : new Vector2(0, -arrow));
                    var chip = ChipAt(end, side, width);
                    if (!lattice.Clear(chip) || !lattice.Take(at, end, id)) continue;
                    lattice.Block(chip);
                    link.ChipRect = chip;
                    link.ChipLine = incoming ? new[] { end, at } : new[] { at, end };
                    link.LabelAt = chip.center;
                    return;
                }
            }
            var corner = new Vector2(incoming ? block.xMin : block.xMax, block.yMin + Cell);
            var tip = corner + new Vector2(incoming ? -arrow : arrow, 0);
            link.ChipRect = ChipAt(tip, incoming ? 2 : 0, width);
            link.ChipLine = incoming ? new[] { tip, corner } : new[] { corner, tip };
            link.LabelAt = link.ChipRect.center;
        }

        private static Rect ChipAt(Vector2 end, int side, float width)
        {
            const float height = BrainGraphLattice.WordsHeight;
            if (side == 0) return new Rect(end.x, end.y - height * 0.5f, width, height);
            if (side == 2) return new Rect(end.x - width, end.y - height * 0.5f, width, height);
            // upright: the chip beside the line a little, as its words are read from the left
            return new Rect(end.x - Mathf.Min(width * 0.5f, 24), side == 1 ? end.y : end.y - height, width, height);
        }

        private static Rect Around(Vector2 a, Vector2 b) => Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y));

        private static Rect Moved(Rect r, Vector2 by) => new Rect(r.position + by, r.size);

        // ── all of it on one canvas ──

        // from the outside in: every level moves to where the frame around it is
        private void Settle()
        {
            var count = Program.StateCount;
            var origins = new Vector2[count];
            for (var i = 0; i < count; i++)
            {
                var plan = _plans[i];
                if (plan == null) continue;
                var origin = i == 0 ? new Vector2(Margin, Margin) : _states[i].Rect.position + new Vector2(FramePadding, FrameHeader);
                origins[i] = origin;
                var level = Program.State(i);
                for (var c = level.FirstChild; c < level.FirstChild + level.ChildCount; c++) _states[c].Rect = Moved(_states[c].Rect, origin);
                if (_any.TryGetValue(i, out var any)) any.Rect = Moved(any.Rect, origin);
                if (_back.TryGetValue(i, out var back)) back.Rect = Moved(back.Rect, origin);
                foreach (var link in plan.Links) link.Move(origin);
                for (var r = 0; r < plan.Obstacles.Count; r++) plan.Obstacles[r] = Moved(plan.Obstacles[r], origin);
            }
            for (var s = 0; s < Starts.Count; s++)
            {
                var origin = origins[Starts[s].Level];
                Starts[s] = new BrainGraphStart(Starts[s].Level, Starts[s].State, Starts[s].From + origin, Starts[s].To + origin);
            }
            // the outer levels' starts first, as they were listed before
            Starts.Sort((a, b) => a.Level.CompareTo(b.Level));
            Size = (_plans[0]?.Size ?? Vector2.zero) + new Vector2(2 * Margin, 2 * Margin);

            // what came out of frames: from the innermost on, in one line
            for (var i = count - 1; i > 0; i--)
            {
                var plan = _plans[i];
                if (plan == null) continue;
                foreach (var pair in plan.LeavingCorners)
                {
                    var link = pair.Key;
                    var from = _states[i].Rect.position;
                    var all = new List<Vector2>();
                    if (link.Inner != null) all.AddRange(link.Inner);
                    foreach (var corner in pair.Value) all.Add(corner + from);
                    link.Inner = all;
                }
            }
            foreach (var link in _links)
            {
                if (link.Inner == null || link.Corners == null) continue;
                var all = new List<Vector2>(link.Inner);
                all.AddRange(link.Corners);
                link.Corners = Straightened(all);
            }

            Finish();
        }

        private static Vector2[] Straightened(List<Vector2> points)
        {
            for (var k = points.Count - 2; k >= 0; k--)
                if ((points[k] - points[k + 1]).sqrMagnitude < 0.25f) points.RemoveAt(k + 1);
            for (var k = points.Count - 2; k > 0; k--)
            {
                var a = points[k - 1];
                var b = points[k];
                var c = points[k + 1];
                if ((Mathf.Abs(a.x - b.x) < 0.5f && Mathf.Abs(b.x - c.x) < 0.5f) || (Mathf.Abs(a.y - b.y) < 0.5f && Mathf.Abs(b.y - c.y) < 0.5f)) points.RemoveAt(k);
            }
            return points.ToArray();
        }

        // the hops where lines cross, the letters of the badges, and what the unfolded line of a chip needs
        private void Finish()
        {
            var upright = new List<(float X, float Low, float High, BrainGraphLink Link)>();
            foreach (var link in _links)
            {
                if (link.Chip || link.Corners == null) continue;
                for (var k = 1; k < link.Corners.Length; k++)
                {
                    var a = link.Corners[k - 1];
                    var b = link.Corners[k];
                    if (Mathf.Abs(a.x - b.x) < 0.5f) upright.Add((a.x, Mathf.Min(a.y, b.y), Mathf.Max(a.y, b.y), link));
                }
            }
            upright.Sort((a, b) => a.X.CompareTo(b.X));
            var xs = new float[upright.Count];
            for (var i = 0; i < xs.Length; i++) xs[i] = upright[i].X;
            var letters = 0;
            foreach (var link in _links)
            {
                if (link.Badge)
                {
                    link.Letter = Letters(letters++);
                    link.Words = link.Letter;
                }
                if (link.Chip)
                {
                    var plan = _plans[link.Level];
                    var chip = link;
                    link.Unfold = () => Unfolded(chip, plan);
                    continue;
                }
                if (link.Corners == null) continue;
                for (var k = 1; k < link.Corners.Length; k++)
                {
                    var a = link.Corners[k - 1];
                    var b = link.Corners[k];
                    if (Mathf.Abs(a.y - b.y) >= 0.5f) continue;
                    var low = Mathf.Min(a.x, b.x);
                    var high = Mathf.Max(a.x, b.x);
                    var at = Array.BinarySearch(xs, low);
                    if (at < 0) at = ~at;
                    for (; at < xs.Length && xs[at] < high; at++)
                    {
                        var v = upright[at];
                        if (v.Link != link && v.X > low + 4 && v.X < high - 4 && a.y > v.Low + 4 && a.y < v.High - 4) link.Hops.Add(new Vector2(v.X, a.y));
                    }
                }
            }
        }

        private static string Letters(int n)
        {
            var text = string.Empty;
            do
            {
                text = (char)('A' + n % 26) + text;
                n = n / 26 - 1;
            } while (n >= 0);
            return text;
        }

        // the line a chip stands for, from its marker or to it: found when it is first shown
        private Vector2[] Unfolded(BrainGraphLink link, LevelPlan plan)
        {
            var area = plan.Obstacles.Count > 0 ? plan.Obstacles[0] : link.From.Rect;
            foreach (var rect in plan.Obstacles) area = Union(area, rect);
            area = Union(Union(area, link.From.Rect), link.To.Rect);
            var lattice = BrainGraphLattice.Around(area, 4, 4, 4, 4);
            foreach (var rect in plan.Obstacles) lattice.BlockWithPorts(rect);
            lattice.BlockWithPorts(link.From.Rect);
            lattice.BlockWithPorts(link.To.Rect);
            var way = lattice.Find(new BrainGraphLattice.Request
            {
                From = lattice.PortsOf(link.From.Rect, Toward(link.From.Rect, link.To.Rect), Round(link.From)),
                To = lattice.PortsOf(link.To.Rect, Toward(link.To.Rect, link.From.Rect), Round(link.To)),
                Target = link.To.Rect, Weight = 1.5f, Limit = 200000,
            });
            var corners = way != null ? lattice.CornersOf(way) : new List<Vector2> { link.From.Rect.center, link.To.Rect.center };
            link.Corners = corners.ToArray();
            link.Routed = way != null;
            return BrainGraphLattice.Drawn(corners, null);
        }
    }
}
