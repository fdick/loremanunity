using System;
using System.Collections.Generic;
using UnityEngine;

namespace Loreman.Dialogues.Editor
{
    /// <summary>
    /// Ways for arrows around what stands between their ends. One router serves the arrows of one level of a graph: its obstacles are the blocks and frames they must not cross. A way is made of
    /// horizontal and vertical runs on a grid laid along the sides of the obstacles (A*, which pays for every bend, for crossing a way found earlier and for running along one). It knows nothing
    /// of brains: rectangles in, points out.
    /// </summary>
    internal sealed class BrainGraphRouter
    {
        /// <summary>How far a way keeps from an obstacle where there is room; where there is not, <see cref="Tight"/>.</summary>
        public const float Clearance = 14;

        public const float Tight = 4;

        private const float BendCost = 70;
        private const float CrossCost = 25;
        private const float AlongCost = 0.8f; // for each unit of length that another way runs on already

        // The search leans towards the goal by this much more than the shortest way would need: it looks at a fraction of the grid, and a way may be that much longer than the best
        private const float Eagerness = 1.4f;

        // a level that is wider than this in grid lines each way has no room for lines in the middle of the gaps
        private const int MidLinesUpTo = 60;

        private readonly IReadOnlyList<Rect> _obstacles;
        private readonly Rect _bounds;
        private Grid _roomy;
        private Grid _tight;

        /// <summary>How many steps of the search may still be made, by all routers that share it.</summary>
        internal sealed class Budget
        {
            public Budget(int steps) => Left = steps;

            public int Left;
        }

        private readonly Budget _budget;

        public BrainGraphRouter(IReadOnlyList<Rect> obstacles, Rect bounds, Budget budget)
        {
            _obstacles = obstacles;
            _bounds = bounds;
            _budget = budget;
        }

        /// <summary>
        /// From a side of one obstacle to a side of another, as the corners of the way (the first point on the first, the last on the second). Null when there is none, or the budget is spent.
        /// </summary>
        public List<Vector2> Find(int from, int to)
        {
            if (_budget.Left <= 0 || from == to) return null;
            var way = (_roomy ?? (_roomy = new Grid(this, Clearance))).Find(from, to);
            if (way != null || _budget.Left <= 0) return way;
            return (_tight ?? (_tight = new Grid(this, Tight))).Find(from, to);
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

        /// <summary>Rounds the corners of a way.</summary>
        public static Vector2[] Rounded(IReadOnlyList<Vector2> corners, float radius)
        {
            var points = new List<Vector2>(corners.Count * 5) { corners[0] };
            for (var i = 1; i < corners.Count - 1; i++)
            {
                var corner = corners[i];
                var before = corners[i - 1] - corner;
                var after = corners[i + 1] - corner;
                var r = Mathf.Min(radius, before.magnitude * 0.5f, after.magnitude * 0.5f);
                var a = corner + before.normalized * r;
                var b = corner + after.normalized * r;
                for (var step = 0; step <= 4; step++)
                {
                    var t = step / 4f;
                    points.Add((1 - t) * (1 - t) * a + 2 * (1 - t) * t * corner + t * t * b);
                }
            }
            points.Add(corners[corners.Count - 1]);
            return points.ToArray();
        }

        /// <summary>
        /// Ways that run on one line are moved a little apart, so that they do not read as one. A run is moved only where that takes it into no obstacle and its ends stay on the sides they
        /// start from.
        /// </summary>
        public void Separate(IReadOnlyList<List<Vector2>> ways, IReadOnlyList<(int From, int To)> ends)
        {
            const float apart = 7;
            for (var axis = 0; axis < 2; axis++) // 0: runs along x (their y is moved), 1: along y
            {
                var across = 1 - axis;
                var runs = new List<(float At, float Low, float High, int Way, int Segment)>();
                for (var w = 0; w < ways.Count; w++)
                {
                    var way = ways[w];
                    for (var s = 0; way != null && s + 1 < way.Count; s++)
                    {
                        var a = way[s];
                        var b = way[s + 1];
                        if (Mathf.Abs(a[across] - b[across]) > 0.5f || Mathf.Abs(a[axis] - b[axis]) < 1) continue;
                        runs.Add((a[across], Mathf.Min(a[axis], b[axis]), Mathf.Max(a[axis], b[axis]), w, s));
                    }
                }
                runs.Sort((a, b) => a.At != b.At ? a.At.CompareTo(b.At) : a.Low != b.Low ? a.Low.CompareTo(b.Low) : a.Way.CompareTo(b.Way));
                var start = 0;
                while (start < runs.Count)
                {
                    var end = start + 1;
                    while (end < runs.Count && runs[end].At - runs[start].At < 1) end++;
                    // lanes: a run takes the first that is free where it begins
                    var group = runs.GetRange(start, end - start);
                    group.Sort((a, b) => a.Low != b.Low ? a.Low.CompareTo(b.Low) : a.Way.CompareTo(b.Way));
                    var free = new List<float>();
                    var lane = new int[group.Count];
                    for (var i = 0; i < group.Count; i++)
                    {
                        var found = 0;
                        while (found < free.Count && free[found] > group[i].Low + 4) found++;
                        if (found == free.Count) free.Add(0);
                        free[found] = group[i].High;
                        lane[i] = found;
                    }
                    for (var i = 0; free.Count > 1 && i < group.Count; i++)
                    {
                        // 0, +1, -1, +2, -2: the first stays where it is
                        var k = lane[i] % 5;
                        var offset = (k + 1) / 2 * (k % 2 == 1 ? 1 : -1) * apart;
                        if (offset != 0) Move(ways[group[i].Way], group[i].Segment, across, offset, ends[group[i].Way]);
                    }
                    start = end;
                }
            }
        }

        private void Move(List<Vector2> way, int segment, int across, float offset, (int From, int To) ends)
        {
            var a = way[segment];
            var b = way[segment + 1];
            a[across] += offset;
            b[across] += offset;
            // an end of the way slides along the side it is on, and not off it
            if (segment == 0 && !OnSide(_obstacles[ends.From], a, across)) return;
            if (segment + 2 == way.Count && !OnSide(_obstacles[ends.To], b, across)) return;
            for (var i = 0; i < _obstacles.Count; i++)
            {
                var o = _obstacles[i];
                var r = new Rect(o.x - 2, o.y - 2, o.width + 4, o.height + 4);
                if (i == ends.From || i == ends.To) r = new Rect(o.x + 1, o.y + 1, o.width - 2, o.height - 2);
                if (Crosses(a, b, r)) return;
                if (segment > 0 && Crosses(way[segment - 1], a, r)) return;
                if (segment + 2 < way.Count && Crosses(b, way[segment + 2], r)) return;
            }
            way[segment] = a;
            way[segment + 1] = b;
        }

        private static bool OnSide(Rect rect, Vector2 point, int axis) => point[axis] >= rect.min[axis] + 5 && point[axis] <= rect.max[axis] - 5;

        // where ways leave and reach the left and right side of a block: near its name
        private static float AnchorY(Rect r) => r.yMin + Mathf.Min(r.height * 0.5f, BrainGraphModel.CardHeight * 0.5f);

        private sealed class Grid
        {
            // right, down, left, up
            private static readonly int[] StepX = { 1, 0, -1, 0 };
            private static readonly int[] StepY = { 0, 1, 0, -1 };

            private readonly BrainGraphRouter _owner;
            private readonly float _clearance;
            private readonly float[] _x;
            private readonly float[] _y;
            private readonly bool[] _blockedRight; // the step from (i, j) to (i + 1, j)
            private readonly bool[] _blockedDown;
            private readonly byte[] _usedRight;
            private readonly byte[] _usedDown;
            private readonly float[] _cost;
            private readonly int[] _came;
            private readonly int[] _stamp;
            private int _search;

            // a binary heap of what is still to be looked at
            private float[] _keys = new float[256];
            private int[] _items = new int[256];
            private int _count;

            public Grid(BrainGraphRouter owner, float clearance)
            {
                _owner = owner;
                _clearance = clearance;
                var xs = new List<float> { owner._bounds.xMin + 3, owner._bounds.xMax - 3 };
                var ys = new List<float> { owner._bounds.yMin + 3, owner._bounds.yMax - 3 };
                foreach (var o in owner._obstacles)
                {
                    xs.Add(o.xMin - clearance);
                    xs.Add(o.center.x);
                    xs.Add(o.xMax + clearance);
                    ys.Add(o.yMin - clearance);
                    ys.Add(AnchorY(o));
                    ys.Add(o.yMax + clearance);
                }
                var middles = owner._obstacles.Count <= MidLinesUpTo;
                _x = Lines(xs, owner._bounds.xMin, owner._bounds.xMax, middles);
                _y = Lines(ys, owner._bounds.yMin, owner._bounds.yMax, middles);
                var cells = _x.Length * _y.Length;
                _blockedRight = new bool[cells];
                _blockedDown = new bool[cells];
                _usedRight = new byte[cells];
                _usedDown = new byte[cells];
                _cost = new float[cells * 4];
                _came = new int[cells * 4];
                _stamp = new int[cells * 4];
                foreach (var o in owner._obstacles) Block(o);
            }

            private static float[] Lines(List<float> values, float low, float high, bool middles)
            {
                values.Sort();
                var lines = new List<float>(values.Count);
                foreach (var v in values)
                {
                    if (v < low || v > high || (lines.Count > 0 && v - lines[lines.Count - 1] < 0.5f)) continue;
                    // a line in the middle of a wide gap: a second lane, and arrows that do not cling to the blocks
                    if (middles && lines.Count > 0 && v - lines[lines.Count - 1] > 3 * Clearance) lines.Add((v + lines[lines.Count - 1]) * 0.5f);
                    lines.Add(v);
                }
                return lines.ToArray();
            }

            // the first index whose line is beyond a value
            private static int After(float[] lines, float value)
            {
                var at = Array.BinarySearch(lines, value);
                if (at < 0) return ~at;
                while (at < lines.Length && lines[at] <= value) at++;
                return at;
            }

            private void Block(Rect o)
            {
                var c = _clearance - 0.5f; // a line along the clearance is open
                float left = o.xMin - c, right = o.xMax + c, top = o.yMin - c, bottom = o.yMax + c;
                int width = _x.Length, height = _y.Length;
                for (var j = After(_y, top); j < height && _y[j] < bottom; j++)
                    for (var i = Math.Max(0, After(_x, left) - 1); i + 1 < width && _x[i] < right; i++)
                        _blockedRight[j * width + i] = true;
                for (var i = After(_x, left); i < width && _x[i] < right; i++)
                    for (var j = Math.Max(0, After(_y, top) - 1); j + 1 < height && _y[j] < bottom; j++)
                        _blockedDown[j * width + i] = true;
            }

            private bool Inside(Vector2 p)
            {
                foreach (var o in _owner._obstacles)
                {
                    var c = _clearance - 0.5f;
                    if (p.x > o.xMin - c && p.x < o.xMax + c && p.y > o.yMin - c && p.y < o.yMax + c) return true;
                }
                return false;
            }

            private static int Nearest(float[] lines, float value)
            {
                var at = Array.BinarySearch(lines, value);
                if (at >= 0) return at;
                at = ~at;
                if (at >= lines.Length) return lines.Length - 1;
                return at > 0 && value - lines[at - 1] < lines[at] - value ? at - 1 : at;
            }

            /// <summary>The four places a way may leave or reach an obstacle at: the point on the side, the grid point just outside, and the direction that leads away.</summary>
            private IEnumerable<(Vector2 Side, int Cell, int Direction)> Ports(int obstacle)
            {
                var o = _owner._obstacles[obstacle];
                var c = _clearance;
                var y = AnchorY(o);
                var places = new[]
                {
                    (new Vector2(o.xMax, y), new Vector2(o.xMax + c, y), 0),
                    (new Vector2(o.center.x, o.yMax), new Vector2(o.center.x, o.yMax + c), 1),
                    (new Vector2(o.xMin, y), new Vector2(o.xMin - c, y), 2),
                    (new Vector2(o.center.x, o.yMin), new Vector2(o.center.x, o.yMin - c), 3),
                };
                foreach (var (side, outside, direction) in places)
                {
                    var i = Nearest(_x, outside.x);
                    var j = Nearest(_y, outside.y);
                    if (Mathf.Abs(_x[i] - outside.x) > 0.6f || Mathf.Abs(_y[j] - outside.y) > 0.6f || Inside(outside)) continue;
                    yield return (side, j * _x.Length + i, direction);
                }
            }

            public List<Vector2> Find(int from, int to)
            {
                var goals = new List<(Vector2 Side, int Cell, int Direction)>(Ports(to));
                if (goals.Count == 0) return null;
                var width = _x.Length;
                _search++;
                _count = 0;
                var starts = new Dictionary<int, Vector2>(4);
                foreach (var (side, cell, direction) in Ports(from))
                {
                    var state = cell * 4 + direction;
                    starts[state] = side;
                    Reach(state, 0, -1, Left(cell, goals));
                }

                while (_count > 0)
                {
                    if (_owner._budget.Left-- <= 0) return null;
                    var key = _keys[0];
                    var state = Pop();
                    if (state < 0) // a way that has arrived: nothing left in the heap can be cheaper
                    {
                        var arrived = -state - 1;
                        var goal = goals.Find(g => g.Cell == arrived / 4);
                        return Walk(arrived, starts, goal.Side);
                    }
                    var cell = state / 4;
                    var heading = state & 3;
                    var cost = _cost[state];
                    if (key > cost + Left(cell, goals) + 0.01f) continue; // reached cheaper since

                    foreach (var goal in goals)
                    {
                        if (goal.Cell != cell) continue;
                        var into = (goal.Direction + 2) & 3;
                        if (heading == goal.Direction) continue; // it would turn back on itself
                        Push(cost + (heading == into ? 0 : BendCost), -state - 1);
                    }

                    var i = cell % width;
                    var j = cell / width;
                    for (var direction = 0; direction < 4; direction++)
                    {
                        if (direction == ((heading + 2) & 3)) continue;
                        var ni = i + StepX[direction];
                        var nj = j + StepY[direction];
                        if (ni < 0 || nj < 0 || ni >= width || nj >= _y.Length) continue;
                        var next = nj * width + ni;
                        var across = direction == 0 || direction == 2;
                        var step = across ? Math.Min(cell, next) : -1;
                        var down = across ? -1 : Math.Min(cell, next);
                        if (across ? _blockedRight[step] : _blockedDown[down]) continue;
                        var length = across ? Mathf.Abs(_x[ni] - _x[i]) : Mathf.Abs(_y[nj] - _y[j]);
                        var more = length;
                        if (direction != heading) more += BendCost;
                        if (across ? _usedRight[step] > 0 : _usedDown[down] > 0) more += length * AlongCost;
                        // a way that goes the other way through this point is crossed
                        if (direction == heading && (across ? _usedDown[cell] > 0 : _usedRight[cell] > 0)) more += CrossCost;
                        Reach(next * 4 + direction, cost + more, state, Left(next, goals));
                    }
                }
                return null;
            }

            // roughly what is still to be paid from here: the straight way there, and the bend it needs when the goal is neither level with nor above or below this point
            private float Left(int cell, List<(Vector2 Side, int Cell, int Direction)> goals)
            {
                var width = _x.Length;
                var x = _x[cell % width];
                var y = _y[cell / width];
                var least = float.MaxValue;
                foreach (var goal in goals)
                {
                    var dx = Mathf.Abs(_x[goal.Cell % width] - x);
                    var dy = Mathf.Abs(_y[goal.Cell / width] - y);
                    least = Mathf.Min(least, dx + dy + (dx > 0.5f && dy > 0.5f ? BendCost : 0));
                }
                return least * Eagerness;
            }

            private void Reach(int state, float cost, int from, float left)
            {
                if (_stamp[state] == _search && _cost[state] <= cost) return;
                _stamp[state] = _search;
                _cost[state] = cost;
                _came[state] = from;
                Push(cost + left, state);
            }

            private List<Vector2> Walk(int state, Dictionary<int, Vector2> starts, Vector2 end)
            {
                var width = _x.Length;
                var cells = new List<int>();
                var s = state;
                while (true)
                {
                    cells.Add(s / 4);
                    if (_came[s] < 0) break;
                    s = _came[s];
                }
                cells.Reverse();
                for (var k = 1; k < cells.Count; k++)
                {
                    var low = Math.Min(cells[k - 1], cells[k]);
                    var used = Math.Abs(cells[k] - cells[k - 1]) == 1 && cells[k] / width == cells[k - 1] / width ? _usedRight : _usedDown;
                    if (used[low] < byte.MaxValue) used[low]++;
                }

                var points = new List<Vector2> { starts[s] };
                foreach (var cell in cells) points.Add(new Vector2(_x[cell % width], _y[cell / width]));
                points.Add(end);
                // only the corners
                for (var k = points.Count - 2; k > 0; k--)
                {
                    var a = points[k - 1];
                    var b = points[k];
                    var c = points[k + 1];
                    if ((Mathf.Abs(a.x - b.x) < 0.5f && Mathf.Abs(b.x - c.x) < 0.5f) || (Mathf.Abs(a.y - b.y) < 0.5f && Mathf.Abs(b.y - c.y) < 0.5f)) points.RemoveAt(k);
                }
                return points;
            }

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
        }
    }
}
