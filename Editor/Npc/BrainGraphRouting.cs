using System;
using System.Collections.Generic;
using UnityEngine;

namespace Loreman.Dialogues.Editor
{
    /// <summary>
    /// Ways for the arrows of one level of a graph, on a lattice of <see cref="Cell"/> units: every arrow runs along lattice lines, so two that run side by side are at least a cell apart, and
    /// leaves and enters a block at a lattice point of its side (a port), which no other arrow gets. A lattice point is passed by one arrow in each direction at most, so arrows only ever cross at a
    /// right angle, never touch at a corner and never run on one another. Room for the words of an arrow is found while its way is searched (A*, which also pays for bends and crossings) and
    /// kept: nothing found later passes through it. It knows nothing of brains: rectangles in, points out.
    /// </summary>
    internal sealed class BrainGraphLattice
    {
        /// <summary>The step of the lattice: lanes and ports are this far apart.</summary>
        public const float Cell = 16;

        /// <summary>How high the words of an arrow are: less than a cell, so that words on neighbouring lanes do not cover each other.</summary>
        public const float WordsHeight = 16;

        /// <summary>The width of the badge that stands for words there is no room for.</summary>
        public const float BadgeWidth = 18;

        // right, down, left, up
        private static readonly int[] StepX = { 1, 0, -1, 0 };
        private static readonly int[] StepY = { 0, 1, 0, -1 };

        private const float BendCost = 36;
        private const float CrossCost = 48;
        private const float BesideCost = 3; // for each step right beside another arrow or a block
        private const float UprightWordsCost = 96; // words read better on a line that runs across
        private const float StackedCost = 32; // words right above or below other words
        private const float BadgeCost = 360; // a way this much longer is taken to have room for the words
        private const float SharedCost = 400; // only where there is no other way at all

        private readonly int _left;
        private readonly int _top;
        private readonly bool[] _solid;
        private readonly int[] _across; // the arrow that runs across through a point (0 none)
        private readonly int[] _down;
        private readonly int[] _words; // the arrow whose words cover a point
        private readonly byte[] _along; // the directions a point right beside a block may not be passed in: 1 across, 2 upright

        private float[] _cost;
        private int[] _came;
        private int[] _stamp;
        private int[] _closed;
        private int _search;
        private float _bend;
        private float _cross;
        private float _beside;
        private float[] _keys = new float[256];
        private int[] _items = new int[256];
        private int _count;

        public BrainGraphLattice(int left, int top, int width, int height)
        {
            _left = left;
            _top = top;
            Width = width;
            Height = height;
            var cells = width * height;
            _solid = new bool[cells];
            _across = new int[cells];
            _down = new int[cells];
            _words = new int[cells];
            _along = new byte[cells];
        }

        /// <summary>A lattice that covers a rectangle and a margin of cells around it.</summary>
        public static BrainGraphLattice Around(Rect area, int left, int top, int right, int bottom)
        {
            var x = Mathf.FloorToInt(area.xMin / Cell) - left;
            var y = Mathf.FloorToInt(area.yMin / Cell) - top;
            return new BrainGraphLattice(x, y, Mathf.CeilToInt(area.xMax / Cell) + right - x + 1, Mathf.CeilToInt(area.yMax / Cell) + bottom - y + 1);
        }

        public int Width { get; }

        public int Height { get; }

        /// <summary>A place an arrow may leave or reach a block at: a point on a side and the way that leads away from it.</summary>
        internal readonly struct Port
        {
            public Port(int node, int direction, float penalty)
            {
                Node = node;
                Direction = direction;
                Penalty = penalty;
            }

            public int Node { get; }

            public int Direction { get; }

            public float Penalty { get; }
        }

        /// <summary>A way that was found: the lattice points it passes, and where its words are.</summary>
        internal sealed class Way
        {
            public readonly List<int> Nodes = new List<int>();

            /// <summary>The middle of the words; only when <see cref="HasWords"/>.</summary>
            public Vector2 WordsAt;

            public bool HasWords;
            public float WordsWidth;
            public float Cost;

            /// <summary>It runs on another arrow somewhere (there was no other way).</summary>
            public bool Shares;
        }

        internal sealed class Request
        {
            public IReadOnlyList<Port> From;

            /// <summary>The ports of the end; null: to the right edge of the lattice.</summary>
            public IReadOnlyList<Port> To;

            /// <summary>What the search leans towards.</summary>
            public Rect Target;

            /// <summary>0: no words to make room for.</summary>
            public float WordsWidth;

            public float Weight = 1.1f;

            /// <summary>Other arrows do not block, they only cost.</summary>
            public bool Relaxed;

            /// <summary>Bends and crossings cost little, so the search hardly looks aside: for a crowded level, where looking for the nicest way takes long.</summary>
            public bool Quick;

            /// <summary>The most points to look at.</summary>
            public int Limit = int.MaxValue;

            /// <summary>How many points were looked at.</summary>
            public int Looked;
        }

        // ── the lattice ──

        public int NodeAt(Vector2 point)
        {
            var i = Mathf.RoundToInt(point.x / Cell) - _left;
            var j = Mathf.RoundToInt(point.y / Cell) - _top;
            return i < 0 || j < 0 || i >= Width || j >= Height ? -1 : j * Width + i;
        }

        public Vector2 PointOf(int node) => new Vector2((_left + node % Width) * Cell, (_top + node / Width) * Cell);

        private int Step(int node, int direction, int steps = 1)
        {
            var i = node % Width + StepX[direction] * steps;
            var j = node / Width + StepY[direction] * steps;
            return i < 0 || j < 0 || i >= Width || j >= Height ? -1 : j * Width + i;
        }

        // the points in a rectangle, its edges with it
        private bool Range(Rect r, out int i0, out int i1, out int j0, out int j1)
        {
            i0 = Math.Max(0, Mathf.CeilToInt(r.xMin / Cell - 0.001f) - _left);
            i1 = Math.Min(Width - 1, Mathf.FloorToInt(r.xMax / Cell + 0.001f) - _left);
            j0 = Math.Max(0, Mathf.CeilToInt(r.yMin / Cell - 0.001f) - _top);
            j1 = Math.Min(Height - 1, Mathf.FloorToInt(r.yMax / Cell + 0.001f) - _top);
            return i0 <= i1 && j0 <= j1;
        }

        /// <summary>No arrow passes a point of the rectangle (its sides too: they are left and reached at ports only).</summary>
        public void Block(Rect r)
        {
            if (!Range(r, out var i0, out var i1, out var j0, out var j1)) return;
            for (var j = j0; j <= j1; j++)
                for (var i = i0; i <= i1; i++)
                    _solid[j * Width + i] = true;
        }

        /// <summary>As <see cref="Block"/>, and nothing runs along its sides a step away from them: what comes there goes straight in or out, so no arrow ever walls off the ports of a block.</summary>
        public void BlockWithPorts(Rect r)
        {
            Block(r);
            if (!Range(r, out var i0, out var i1, out var j0, out var j1)) return;
            for (var j = j0; j <= j1; j++)
            {
                if (i0 > 0) _along[j * Width + i0 - 1] |= 2;
                if (i1 < Width - 1) _along[j * Width + i1 + 1] |= 2;
            }
            for (var i = i0; i <= i1; i++)
            {
                if (j0 > 0) _along[(j0 - 1) * Width + i] |= 1;
                if (j1 < Height - 1) _along[(j1 + 1) * Width + i] |= 1;
            }
        }

        private bool Free(int node) => node >= 0 && !_solid[node] && _across[node] == 0 && _down[node] == 0 && _words[node] == 0;

        // a port belongs to its block, so it is solid: nothing else may have taken it
        private bool PortFree(int node) => node >= 0 && _across[node] == 0 && _down[node] == 0 && _words[node] == 0;

        /// <summary>The words (or a chip) would lie on nothing: no block, no arrow, no words.</summary>
        public bool Clear(Rect r)
        {
            var grown = new Rect(r.x - 2, r.y - 1, r.width + 4, r.height + 2);
            if (grown.xMin < _left * Cell || grown.xMax > (_left + Width - 1) * Cell || grown.yMin < _top * Cell || grown.yMax > (_top + Height - 1) * Cell) return false;
            if (!Range(grown, out var i0, out var i1, out var j0, out var j1)) return true;
            for (var j = j0; j <= j1; j++)
                for (var i = i0; i <= i1; i++)
                    if (!Free(j * Width + i)) return false;
            return true;
        }

        /// <summary>Takes a straight line from a port outwards for an arrow that is not searched for (the short one of a chip or of a start). False when something is there.</summary>
        public bool Take(Vector2 port, Vector2 end, int id)
        {
            var a = NodeAt(port);
            var b = NodeAt(end);
            if (a < 0 || b < 0 || !PortFree(a)) return false;
            var steps = Mathf.RoundToInt(Vector2.Distance(PointOf(a), PointOf(b)) / Cell);
            if (steps == 0) return false;
            var direction = Math.Abs(a % Width - b % Width) > 0 ? (b > a ? 0 : 2) : (b > a ? 1 : 3);
            for (var s = 1; s <= steps; s++)
                if (!Free(Step(a, direction, s))) return false;
            for (var s = 0; s <= steps; s++)
            {
                var n = Step(a, direction, s);
                _across[n] = id;
                _down[n] = id;
            }
            return true;
        }

        // ── ports ──

        /// <summary>The points of the sides of a block, corners left out (and what is round of a pill).</summary>
        /// <param name="penalty">What a port costs, by its side (0 right, 1 below, 2 left, 3 above) and its point.</param>
        public List<Port> PortsOf(Rect block, Func<int, Vector2, float> penalty, float round = 0)
        {
            var list = new List<Port>();
            var skip = Mathf.Max(Cell, round);
            for (var side = 0; side < 4; side++)
            {
                var upright = side == 0 || side == 2;
                var from = upright ? block.yMin + Cell : block.xMin + skip;
                var to = upright ? block.yMax - Cell : block.xMax - skip;
                for (var at = from; at <= to + 0.01f; at += Cell)
                {
                    var point = side == 0 ? new Vector2(block.xMax, at) : side == 1 ? new Vector2(at, block.yMax) : side == 2 ? new Vector2(block.xMin, at) : new Vector2(at, block.yMin);
                    var node = NodeAt(point);
                    if (node >= 0) list.Add(new Port(node, side, penalty(side, point)));
                }
            }
            return list;
        }

        // ── the search ──

        private static int Opposite(int direction) => (direction + 2) & 3;

        private static bool Across(int direction) => (direction & 1) == 0;

        // a point may be gone through in a direction
        private bool Passable(int node, int direction, bool relaxed)
        {
            if (node < 0 || _solid[node]) return false;
            if (relaxed) return true;
            if ((_along[node] & (Across(direction) ? 1 : 2)) != 0) return false;
            return _words[node] == 0 && (Across(direction) ? _across[node] : _down[node]) == 0;
        }

        // words on the lane above or below
        private bool WordsBeside(int node)
        {
            var above = Step(node, 3);
            var below = Step(node, 1);
            return (above >= 0 && _words[above] != 0) || (below >= 0 && _words[below] != 0);
        }

        private float Price(int node, int direction)
        {
            var price = Cell;
            var across = Across(direction);
            if ((across ? _down[node] : _across[node]) != 0) price += _cross;
            if ((across ? _across[node] : _down[node]) != 0 || _words[node] != 0) price += SharedCost; // only when relaxed
            for (var side = 1; _beside > 0 && side < 4; side += 2)
            {
                var beside = Step(node, (direction + side) & 3);
                if (beside >= 0 && (_solid[beside] || (across ? _across[beside] : _down[beside]) != 0)) price += _beside;
            }
            return price;
        }

        private static float Distance(Rect target, Vector2 p) => Mathf.Max(0, target.xMin - p.x, p.x - target.xMax) + Mathf.Max(0, target.yMin - p.y, p.y - target.yMax);

        private float Left(Request request, int node) =>
            (request.To == null ? (Width - 1 - node % Width) * Cell : Distance(request.Target, PointOf(node))) * request.Weight;

        /// <summary>The cheapest way from one of the ports of the start to one of the end; null when there is none.</summary>
        public Way Find(Request request)
        {
            var states = Width * Height * 8;
            if (_cost == null)
            {
                _cost = new float[states];
                _came = new int[states];
                _stamp = new int[states];
                _closed = new int[states];
            }
            _search++;
            _count = 0;
            _bend = request.Quick ? 12 : BendCost;
            _cross = request.Quick ? 3 : CrossCost;
            _beside = request.Quick ? 0 : BesideCost;

            // by the point just outside a port and the direction into it
            Dictionary<int, int> goals = null;
            if (request.To != null)
            {
                goals = new Dictionary<int, int>(request.To.Count);
                for (var g = 0; g < request.To.Count; g++)
                {
                    var port = request.To[g];
                    var outside = Step(port.Node, port.Direction);
                    if (!request.Relaxed && (!PortFree(port.Node) || !Free(outside))) continue;
                    if (outside < 0 || _solid[outside]) continue;
                    goals[outside * 4 + Opposite(port.Direction)] = g;
                }
                if (goals.Count == 0) return null;
            }
            // what has arrived: the state it arrived from, by the number it was pushed with
            var arrivals = new List<(int State, int Goal)>();

            var labelled = request.WordsWidth <= 0 ? 1 : 0;
            for (var f = 0; f < request.From.Count; f++)
            {
                var port = request.From[f];
                var outside = Step(port.Node, port.Direction);
                if (outside < 0 || _solid[outside]) continue;
                if (!request.Relaxed && (!PortFree(port.Node) || !Free(outside))) continue;
                var state = outside * 8 + port.Direction * 2 + labelled;
                Reach(request, goals, arrivals, state, outside, Cell + port.Penalty, -1 - f);
            }

            var across = Mathf.CeilToInt((request.WordsWidth + 16) / Cell); // the run the words need
            var reach = Mathf.FloorToInt((request.WordsWidth * 0.5f + 2) / Cell); // the points beside an upright line they cover
            while (_count > 0)
            {
                if (request.Looked++ >= request.Limit) return null;
                var key = _keys[0];
                var item = Pop();
                if (item < 0) return Walk(request, arrivals[-item - 1], key);
                var node = item / 8;
                var heading = (item >> 1) & 3;
                var done = (item & 1) == 1;
                var cost = _cost[item];
                // each state is looked at once: the first time is as good as it needs to be, and a crowded lattice is not gone over again and again
                if (_closed[item] == _search) continue;
                _closed[item] = _search;

                var started = _came[item] < 0; // the first step out of a port goes straight on
                for (var turn = 0; turn < 4; turn++)
                {
                    if (turn == 2 || (started && turn != 0)) continue;
                    var direction = (heading + turn) & 3;
                    var bend = 0f;
                    if (turn != 0)
                    {
                        if (!request.Relaxed && !Free(node)) continue; // no corner where another arrow passes
                        bend = _bend;
                    }
                    var next = Step(node, direction);
                    if (!Passable(next, direction, request.Relaxed)) continue;
                    Reach(request, goals, arrivals, next * 8 + direction * 2 + (done ? 1 : 0), next, cost + bend + Price(next, direction), item);
                    if (done) continue;

                    // a run with the words in the middle of it
                    if (Across(direction))
                    {
                        var price = bend;
                        var end = node;
                        var clear = true;
                        var stacked = false;
                        for (var s = 0; s < across && clear; s++)
                        {
                            end = Step(end, direction);
                            clear = Free(end) && (_along[end] & 1) == 0;
                            if (!clear) break;
                            price += Price(end, direction);
                            stacked |= WordsBeside(end);
                        }
                        if (stacked) price += StackedCost;
                        if (clear) Reach(request, goals, arrivals, end * 8 + direction * 2 + 1, end, cost + price, item);
                    }
                    else
                    {
                        var middle = next;
                        var end = Step(middle, direction);
                        if (!Free(middle) || (_along[middle] & 2) != 0 || !Passable(end, direction, request.Relaxed)) continue;
                        var clear = !WordsBeside(middle);
                        for (var s = 1; s <= reach && clear; s++)
                        {
                            var one = Step(middle, 0, s);
                            var two = Step(middle, 2, s);
                            clear = Free(one) && Free(two) && !WordsBeside(one) && !WordsBeside(two);
                        }
                        if (clear) Reach(request, goals, arrivals, end * 8 + direction * 2 + 1, end, cost + bend + Price(middle, direction) + Price(end, direction) + UprightWordsCost, item);
                    }
                }
            }
            return null;
        }

        private void Reach(Request request, Dictionary<int, int> goals, List<(int State, int Goal)> arrivals, int state, int node, float cost, int from)
        {
            if (_closed[state] == _search || (_stamp[state] == _search && _cost[state] <= cost)) return;
            _stamp[state] = _search;
            _cost[state] = cost;
            _came[state] = from;
            Push(cost + Left(request, node), state);

            var heading = (state >> 1) & 3;
            var penalty = (state & 1) == 1 ? 0 : BadgeCost;
            if (request.To == null)
            {
                if (node % Width != Width - 1 || heading != 0) return;
                arrivals.Add((state, -1));
                Push(cost + penalty, -arrivals.Count);
                return;
            }
            if (!goals.TryGetValue(node * 4 + heading, out var goal)) return;
            // the last step into the port: nothing crosses there, the head of the arrow is seen
            if (!request.Relaxed && !Free(node)) return;
            arrivals.Add((state, goal));
            Push(cost + Cell + request.To[goal].Penalty + penalty, -arrivals.Count);
        }

        private Way Walk(Request request, (int State, int Goal) arrival, float cost)
        {
            var way = new Way { Cost = cost, WordsWidth = request.WordsWidth, Shares = request.Relaxed };
            var nodes = way.Nodes;
            if (arrival.Goal >= 0) nodes.Add(request.To[arrival.Goal].Node);
            var state = arrival.State;
            while (true)
            {
                var node = state / 8;
                nodes.Add(node);
                var from = _came[state];
                if (from < 0)
                {
                    nodes.Add(request.From[-from - 1].Node);
                    break;
                }
                var before = from / 8;
                var heading = (state >> 1) & 3;
                var steps = Math.Abs(node % Width - before % Width) + Math.Abs(node / Width - before / Width);
                if ((state & 1) == 1 && (from & 1) == 0)
                {
                    way.HasWords = true;
                    way.WordsAt = Across(heading) ? (PointOf(node) + PointOf(before)) * 0.5f : PointOf(Step(before, heading));
                }
                for (var s = steps - 1; s > 0; s--) nodes.Add(Step(before, heading, s));
                state = from;
            }
            nodes.Reverse();
            // a way that goes through a point twice reads as a knot: it is searched again without the words
            if (request.WordsWidth > 0)
            {
                var seen = new HashSet<int>();
                foreach (var n in nodes)
                    if (!seen.Add(n))
                    {
                        var plain = new Request { From = request.From, To = request.To, Target = request.Target, Weight = request.Weight, Relaxed = request.Relaxed, Quick = request.Quick, Limit = request.Limit };
                        var again = Find(plain);
                        request.Looked += plain.Looked;
                        if (again != null) again.WordsWidth = request.WordsWidth;
                        return again;
                    }
            }
            return way;
        }

        // ── taking and giving back ──

        private static void Set(int[] layer, int node, int id)
        {
            if (layer[node] == 0) layer[node] = id;
        }

        /// <summary>Nothing found later runs on the way or through its words.</summary>
        public void Mark(Way way, int id)
        {
            var nodes = way.Nodes;
            for (var k = 0; k < nodes.Count; k++)
            {
                var node = nodes[k];
                var both = k <= 1 || k >= nodes.Count - 2 || nodes[k] - nodes[k - 1] != nodes[k + 1] - nodes[k];
                var across = both || Math.Abs(nodes[k] - nodes[k - 1]) == 1;
                if (both || across) Set(_across, node, id);
                if (both || !across) Set(_down, node, id);
            }
            if (way.HasWords) Cover(way, id, true);
        }

        public void Unmark(Way way, int id)
        {
            foreach (var node in way.Nodes)
            {
                if (_across[node] == id) _across[node] = 0;
                if (_down[node] == id) _down[node] = 0;
            }
            if (way.HasWords) Cover(way, id, false);
        }

        private void Cover(Way way, int id, bool take)
        {
            var r = new Rect(way.WordsAt.x - way.WordsWidth * 0.5f - 2, way.WordsAt.y - 1, way.WordsWidth + 4, 2);
            if (!Range(r, out var i0, out var i1, out var j0, out var j1)) return;
            for (var j = j0; j <= j1; j++)
                for (var i = i0; i <= i1; i++)
                {
                    var node = j * Width + i;
                    if (take) Set(_words, node, id);
                    else if (_words[node] == id) _words[node] = 0;
                }
        }

        // ── words after the way ──

        // no other arrow and no other words at a point (the arrow's own line is what the words are put on)
        private bool Own(int node, int id) =>
            node >= 0 && !_solid[node] && (_across[node] == 0 || _across[node] == id) && (_down[node] == 0 || _down[node] == id) && (_words[node] == 0 || _words[node] == id);

        private bool ClearFor(float x0, float x1, float y, int id)
        {
            if (x0 < _left * Cell || x1 > (_left + Width - 1) * Cell) return false;
            if (!Range(new Rect(x0, y - 1, x1 - x0, 2), out var i0, out var i1, out var j0, out var j1)) return true;
            for (var j = j0; j <= j1; j++)
                for (var i = i0; i <= i1; i++)
                    if (!Own(j * Width + i, id)) return false;
            return true;
        }

        private bool WordsIn(float x0, float x1, float y, int id)
        {
            if (!Range(new Rect(x0, y - 1, x1 - x0, 2), out var i0, out var i1, out var j0, out var j1)) return false;
            for (var j = j0; j <= j1; j++)
                for (var i = i0; i <= i1; i++)
                    if (_words[j * Width + i] != 0 && _words[j * Width + i] != id) return true;
            return false;
        }

        /// <summary>
        /// Puts words of this width on a way that is marked already, as near its middle as there is room: on a run across, else on an upright one. False when they fit nowhere.
        /// </summary>
        public bool PlaceWords(Way way, float width, int id)
        {
            var nodes = way.Nodes;
            var middle = (nodes.Count - 1) * 0.5f;
            var best = float.MaxValue;
            var at = default(Vector2);
            // the runs between the corners
            var start = 0;
            for (var k = 1; k < nodes.Count; k++)
            {
                if (k + 1 < nodes.Count && nodes[k + 1] - nodes[k] == nodes[k] - nodes[k - 1]) continue;
                var a = PointOf(nodes[start]);
                var b = PointOf(nodes[k]);
                if (Mathf.Abs(a.y - b.y) < 0.5f)
                {
                    var low = Mathf.Min(a.x, b.x) + 8 + width * 0.5f;
                    var high = Mathf.Max(a.x, b.x) - 8 - width * 0.5f;
                    for (var x = low; x <= high + 0.01f; x += Cell * 0.5f)
                    {
                        var score = Mathf.Abs(start + Mathf.Abs(x - a.x) / Cell - middle);
                        if (score >= best || !ClearFor(x - width * 0.5f - 2, x + width * 0.5f + 2, a.y, id)) continue;
                        best = score;
                        at = new Vector2(x, a.y);
                    }
                }
                else
                    for (var n = start + 1; n < k; n++)
                    {
                        var p = PointOf(nodes[n]);
                        var score = Mathf.Abs(n - middle) + nodes.Count; // after every place on a run across
                        var x0 = p.x - width * 0.5f - 2;
                        var x1 = p.x + width * 0.5f + 2;
                        if (score >= best || !ClearFor(x0, x1, p.y, id) || (width > BadgeWidth && (WordsIn(x0, x1, p.y - Cell, id) || WordsIn(x0, x1, p.y + Cell, id)))) continue;
                        best = score;
                        at = p;
                    }
                start = k;
            }
            if (best == float.MaxValue) return false;
            way.HasWords = true;
            way.WordsWidth = width;
            way.WordsAt = at;
            Cover(way, id, true);
            return true;
        }

        // ── the heap ──

        private void Push(float key, int item)
        {
            if (_count == _keys.Length)
            {
                Array.Resize(ref _keys, _count * 2);
                Array.Resize(ref _items, _count * 2);
            }
            var at = _count++;
            while (at > 0)
            {
                var parent = (at - 1) / 2;
                if (_keys[parent] <= key) break;
                _keys[at] = _keys[parent];
                _items[at] = _items[parent];
                at = parent;
            }
            _keys[at] = key;
            _items[at] = item;
        }

        private int Pop()
        {
            var top = _items[0];
            var key = _keys[--_count];
            var item = _items[_count];
            var at = 0;
            while (true)
            {
                var child = at * 2 + 1;
                if (child >= _count) break;
                if (child + 1 < _count && _keys[child + 1] < _keys[child]) child++;
                if (key <= _keys[child]) break;
                _keys[at] = _keys[child];
                _items[at] = _items[child];
                at = child;
            }
            _keys[at] = key;
            _items[at] = item;
            return top;
        }

        // ── lines ──

        /// <summary>The ends of a way and where it turns.</summary>
        public List<Vector2> CornersOf(Way way)
        {
            var nodes = way.Nodes;
            var corners = new List<Vector2> { PointOf(nodes[0]) };
            for (var k = 1; k + 1 < nodes.Count; k++)
                if (nodes[k + 1] - nodes[k] != nodes[k] - nodes[k - 1])
                    corners.Add(PointOf(nodes[k]));
            corners.Add(PointOf(nodes[nodes.Count - 1]));
            return corners;
        }

        /// <summary>Does the polyline pass through a rectangle (touching its edge does not count)?</summary>
        public static bool Crosses(IReadOnlyList<Vector2> points, Rect rect)
        {
            for (var i = 1; i < points.Count; i++)
                if (Crosses(points[i - 1], points[i], rect)) return true;
            return false;
        }

        public static bool Crosses(Vector2 a, Vector2 b, Rect rect)
        {
            if (Mathf.Max(a.x, b.x) <= rect.xMin || Mathf.Min(a.x, b.x) >= rect.xMax || Mathf.Max(a.y, b.y) <= rect.yMin || Mathf.Min(a.y, b.y) >= rect.yMax) return false;
            // the part of the segment inside the slabs of the rectangle
            float t0 = 0, t1 = 1;
            var d = b - a;
            for (var axis = 0; axis < 2; axis++)
            {
                var low = rect.min[axis];
                var high = rect.max[axis];
                if (Mathf.Abs(d[axis]) < 1e-6f)
                {
                    if (a[axis] <= low || a[axis] >= high) return false;
                    continue;
                }
                var one = (low - a[axis]) / d[axis];
                var two = (high - a[axis]) / d[axis];
                t0 = Mathf.Max(t0, Mathf.Min(one, two));
                t1 = Mathf.Min(t1, Mathf.Max(one, two));
                if (t1 - t0 <= 1e-6f) return false;
            }
            return true;
        }

        // Three or more crossings a lane apart get no hops: the line would be a wave, and straight through at right angles reads well enough (no arrow ever turns where another passes).
        private static void Lone(List<float> over)
        {
            var kept = 0;
            for (var first = 0; first < over.Count;)
            {
                var end = first + 1;
                while (end < over.Count && over[end] - over[end - 1] <= Cell + 0.5f) end++;
                if (end - first <= 2)
                    for (var i = first; i < end; i++) over[kept++] = over[i];
                first = end;
            }
            over.RemoveRange(kept, over.Count - kept);
        }

        /// <summary>
        /// The line that is drawn for the corners of a way: the corners rounded, and a small hop where it runs across over another arrow, so that the two do not look joined.
        /// </summary>
        public static Vector2[] Drawn(IReadOnlyList<Vector2> corners, IReadOnlyList<Vector2> hops, float radius = 8, float hop = 6)
        {
            var points = new List<Vector2>(corners.Count * 6) { corners[0] };
            var over = new List<float>();
            for (var i = 1; i < corners.Count; i++)
            {
                var a = corners[i - 1];
                var b = corners[i];
                if (hops != null && Mathf.Abs(a.y - b.y) < 0.5f)
                {
                    over.Clear();
                    foreach (var h in hops)
                        if (Mathf.Abs(h.y - a.y) < 0.5f && h.x > Mathf.Min(a.x, b.x) + hop && h.x < Mathf.Max(a.x, b.x) - hop)
                            over.Add(h.x);
                    over.Sort();
                    Lone(over);
                    var sign = b.x > a.x ? 1 : -1;
                    if (sign < 0) over.Reverse();
                    foreach (var x in over)
                        for (var step = 0; step <= 4; step++)
                        {
                            var angle = Mathf.PI * step / 4;
                            points.Add(new Vector2(x - sign * hop * Mathf.Cos(angle), a.y - hop * Mathf.Sin(angle)));
                        }
                }
                if (i == corners.Count - 1)
                {
                    points.Add(b);
                    break;
                }
                var before = a - b;
                var after = corners[i + 1] - b;
                var r = Mathf.Min(radius, before.magnitude * 0.5f, after.magnitude * 0.5f);
                var from = b + before.normalized * r;
                var to = b + after.normalized * r;
                for (var step = 0; step <= 4; step++)
                {
                    var t = step / 4f;
                    points.Add((1 - t) * (1 - t) * from + 2 * (1 - t) * t * b + t * t * to);
                }
            }
            return points.ToArray();
        }
    }
}
