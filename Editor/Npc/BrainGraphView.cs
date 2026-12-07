using System;
using System.Collections.Generic;
using Loreman.Npc;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Loreman.Dialogues.Editor
{
    /// <summary>
    /// Draws a <see cref="BrainGraphModel"/>: blocks and frames as elements, the arrows with the painter of UI Toolkit (in several elements, as one may not hold too many vertices), the words
    /// of the arrows as they come into view. Middle drag (or Alt and drag) moves the canvas, the wheel zooms about the pointer. The elements are made once for a model; looking again
    /// (<see cref="Refresh"/>) changes only the words and colours of what changed.
    /// </summary>
    internal sealed class BrainGraphView : VisualElement
    {
        public const float MinZoom = 0.04f;
        public const float MaxZoom = 2f;

        // below these the words are too small to read and are not drawn
        private const float TextZoom = 0.22f;
        private const float LabelZoom = 0.5f;
        private const int EdgesInAnElement = 60;

        private static readonly Color Paper = new Color32(0x24, 0x26, 0x2a, 0xff);
        private static readonly Color Block = new Color32(0x3a, 0x3e, 0x46, 0xff);
        private static readonly Color Line = new Color32(0x5c, 0x61, 0x6b, 0xff);
        private static readonly Color Ink = new Color32(0xe6, 0xe8, 0xec, 0xff);
        private static readonly Color Dim = new Color32(0xa3, 0xa9, 0xb4, 0xff);
        private static readonly Color Unjudged = new Color32(0x80, 0x86, 0x92, 0xff);
        internal static readonly Color ActiveLine = new Color32(0x4f, 0x9d, 0xe6, 0xff);
        internal static readonly Color LeafLine = new Color32(0x8f, 0xd6, 0xff, 0xff);
        internal static readonly Color LeafFill = new Color32(0x1d, 0x55, 0x86, 0xff);
        private static readonly Color ActiveFill = new Color32(0x2f, 0x44, 0x5c, 0xff);
        internal static readonly Color AsideLine = new Color32(0xe0, 0xa8, 0x3c, 0xff);
        private static readonly Color AsideFill = new Color32(0x4a, 0x3d, 0x24, 0xff);
        private static readonly Color ExitGood = new Color32(0x5f, 0xb8, 0x6a, 0xff);
        private static readonly Color ExitBad = new Color32(0xd9, 0x60, 0x60, 0xff);
        internal static readonly Color BreakpointColour = new Color32(0xf2, 0x45, 0x45, 0xff);

        private readonly VisualElement _canvas;
        private readonly VisualElement _frames;
        private readonly VisualElement _lines;
        private readonly VisualElement _blocks;
        private readonly VisualElement _labels;
        private readonly Dictionary<BrainGraphNode, NodeView> _nodes = new Dictionary<BrainGraphNode, NodeView>();
        private readonly Dictionary<BrainGraphEdge, Label> _words = new Dictionary<BrainGraphEdge, Label>();
        private readonly List<EdgeChunk> _chunks = new List<EdgeChunk>();
        private IVisualElementScheduledItem _animation;
        private Vector2 _pan;
        private float _zoom = 1;
        private float _strokeZoom = 1;
        private bool _textShown = true;
        private bool _needsFraming;
        private bool _panning;
        private Vector2 _last;
        private Vector2 _pointer;
        private string _followed = string.Empty;
        private bool _follow;

        /// <summary>A state was clicked: its index in the program.</summary>
        public event Action<int> Picked;

        /// <summary>The context menu of a state is being made.</summary>
        public Action<int, DropdownMenu> Menu;

        /// <summary>What hovering an arrow says (it is asked when it is hovered, not at every look).</summary>
        public Func<BrainGraphEdge, string> Describe;

        /// <summary>The clock of the flash, in seconds.</summary>
        internal Func<double> Clock = () => EditorApplication.timeSinceStartup;

        /// <summary>The size of the view where there is no layout to give one (a test).</summary>
        internal Vector2? FixedSize;

        public BrainGraphView()
        {
            name = "graph";
            focusable = true;
            style.overflow = Overflow.Hidden;
            style.backgroundColor = Paper;
            style.flexGrow = 1;
            style.flexShrink = 1;
            style.minHeight = 120;
            _canvas = Layer(this, "graph-canvas");
            _canvas.style.transformOrigin = new TransformOrigin(0, 0);
            _frames = Layer(_canvas, "graph-frames");
            _lines = Layer(_canvas, "graph-edges");
            _blocks = Layer(_canvas, "graph-blocks");
            _labels = Layer(_canvas, "graph-labels");

            RegisterCallback<PointerDownEvent>(OnPointerDown, TrickleDown.TrickleDown);
            RegisterCallback<PointerMoveEvent>(OnPointerMove);
            RegisterCallback<PointerUpEvent>(OnPointerUp);
            RegisterCallback<PointerCaptureOutEvent>(_ => _panning = false);
            RegisterCallback<WheelEvent>(OnWheel);
            RegisterCallback<TooltipEvent>(OnTooltip, TrickleDown.TrickleDown);
            RegisterCallback<GeometryChangedEvent>(_ => OnResized());
        }

        public BrainGraphModel Model { get; private set; }

        /// <summary>How many marks of starts each of the elements that paint has.</summary>
        internal List<int> StartsPerElement()
        {
            var counts = new List<int>(_chunks.Count);
            foreach (var chunk in _chunks)
            {
                var n = 0;
                foreach (var _ in chunk.Starts) n++;
                counts.Add(n);
            }
            return counts;
        }

        /// <summary>How many times elements were made for a model.</summary>
        public int Builds { get; private set; }

        public float Zoom => _zoom;

        public Vector2 Pan => _pan;

        /// <summary>Keep the states the NPC is doing in view: when it moves to others that are not seen, the canvas goes to them.</summary>
        public bool FollowActive
        {
            get => _follow;
            set
            {
                _follow = value;
                if (value) Reveal(true);
            }
        }

        private static VisualElement Layer(VisualElement parent, string name)
        {
            var layer = new VisualElement { name = name, pickingMode = PickingMode.Ignore, usageHints = UsageHints.DynamicTransform };
            layer.style.position = Position.Absolute;
            layer.style.left = 0;
            layer.style.top = 0;
            parent.Add(layer);
            return layer;
        }

        // ── making it ──

        /// <summary>Shows a model. Nothing is made again for the model that is shown already.</summary>
        public void Show(BrainGraphModel model)
        {
            if (ReferenceEquals(model, Model)) return;
            Model = model;
            _nodes.Clear();
            _words.Clear();
            _chunks.Clear();
            _frames.Clear();
            _lines.Clear();
            _blocks.Clear();
            _labels.Clear();
            _textShown = true;
            _followed = string.Empty;
            if (model == null) return;
            Builds++;

            foreach (var layer in new[] { _canvas, _frames, _lines, _blocks, _labels })
            {
                layer.style.width = model.Size.x;
                layer.style.height = model.Size.y;
            }
            foreach (var node in model.Frames) AddNode(node, _frames);
            foreach (var node in model.Blocks) AddNode(node, _blocks);
            // an element holds a bounded number of vertices: the arrows and the marks of the starts are shared out over as many as they need
            var count = Math.Max(1, (Math.Max(model.Edges.Count, model.Starts.Count) + EdgesInAnElement - 1) / EdgesInAnElement);
            for (var i = 0; i < count; i++)
            {
                var chunk = new EdgeChunk(this, i, count, i * EdgesInAnElement, Math.Min(model.Edges.Count, (i + 1) * EdgesInAnElement));
                chunk.style.width = model.Size.x;
                chunk.style.height = model.Size.y;
                _chunks.Add(chunk);
                _lines.Add(chunk);
            }
            _needsFraming = true;
            Transform();
        }

        private void AddNode(BrainGraphNode node, VisualElement layer)
        {
            var view = new NodeView(this, node);
            _nodes[node] = view;
            layer.Add(view);
        }

        /// <summary>Gives what changed in the model since the last call its new words and colours.</summary>
        public void Refresh()
        {
            if (Model == null) return;
            foreach (var pair in _nodes)
                if (pair.Value.Applied != pair.Key.Version) pair.Value.Apply();
            foreach (var chunk in _chunks) chunk.Check();
            foreach (var pair in _words) Paint(pair.Value, pair.Key);
            if (_needsFraming) FrameFirst();
            else Reveal(false);
            if (Burning()) Animate();
        }

        private bool Burning()
        {
            foreach (var edge in Model.Edges)
                if (edge.Flash > 0) return true;
            return false;
        }

        // a flash fades faster than the NPC is looked at
        private void Animate()
        {
            if (_animation == null)
                _animation = schedule.Execute(() =>
                {
                    if (Model == null || !Model.Fade(Clock())) _animation.Pause();
                    if (Model == null) return;
                    foreach (var chunk in _chunks) chunk.Check();
                    foreach (var pair in _words) Paint(pair.Value, pair.Key);
                }).Every(50);
            else _animation.Resume();
        }

        // ── the words of the arrows ──

        // only what is in view and big enough to read gets an element, once; it stays after that
        private void ShowLabels()
        {
            if (Model == null) return;
            var show = _zoom >= LabelZoom;
            _labels.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
            if (!show) return;
            var size = ViewSize;
            if (size.x <= 0) return;
            var view = new Rect(-_pan / _zoom, size / _zoom);
            view = new Rect(view.x - 150, view.y - 40, view.width + 300, view.height + 80);
            foreach (var edge in Model.Edges)
            {
                if (edge.Label.Length == 0 || _words.ContainsKey(edge) || !view.Contains(edge.LabelAt)) continue;
                // words lie over blocks here and there: clicks and the right button go to what is under them
                var label = new Label(edge.Label) { name = "edge-" + edge.Transition, enableRichText = false, pickingMode = PickingMode.Ignore };
                label.style.position = Position.Absolute;
                label.style.left = edge.LabelAt.x;
                label.style.top = edge.LabelAt.y;
                label.style.translate = new Translate(Length.Percent(-50), Length.Percent(-50));
                label.style.fontSize = 10;
                label.style.paddingLeft = label.style.paddingRight = 3;
                label.style.paddingTop = label.style.paddingBottom = 0;
                label.style.marginLeft = label.style.marginRight = label.style.marginTop = label.style.marginBottom = 0;
                label.style.backgroundColor = new Color(0.11f, 0.12f, 0.14f, 0.9f);
                Round(label, 3);
                _words[edge] = label;
                _labels.Add(label);
                Paint(label, edge);
            }
        }

        internal static Color ColourOf(BrainGraphEdge edge)
        {
            var colour = edge.Verdict == NpcTransitionVerdict.NotJudged ? Unjudged : BrainMonitorLook.Colour(edge.Verdict);
            colour.a = edge.Flash > 0 || edge.Current ? 1f : 0.55f;
            return colour;
        }

        private static void Paint(Label label, BrainGraphEdge edge)
        {
            var colour = ColourOf(edge);
            colour.a = Mathf.Max(colour.a, 0.8f); // an arrow that is not checked now is faint, its words are still read
            if (label.style.color == colour) return;
            label.style.color = colour;
        }

        // ── looking around ──

        private Vector2 ViewSize
        {
            get
            {
                if (FixedSize.HasValue) return FixedSize.Value;
                var rect = contentRect;
                return float.IsNaN(rect.width) || float.IsNaN(rect.height) ? Vector2.zero : rect.size;
            }
        }

        private void OnResized()
        {
            if (_needsFraming) FrameFirst();
            else ShowLabels();
        }

        public void SetView(Vector2 pan, float zoom)
        {
            _zoom = Mathf.Clamp(zoom, MinZoom, MaxZoom);
            _pan = pan;
            _needsFraming = false;
            Transform();
        }

        /// <summary>Zooms so that the point of the view stays where it is.</summary>
        public void ZoomAt(Vector2 point, float factor)
        {
            var zoom = Mathf.Clamp(_zoom * factor, MinZoom, MaxZoom);
            SetView(point - (point - _pan) * (zoom / _zoom), zoom);
        }

        /// <summary>The whole brain in the view (not bigger than it is drawn).</summary>
        public void FrameAll()
        {
            var size = ViewSize;
            if (Model == null || size.x <= 0 || size.y <= 0) return;
            var zoom = Mathf.Clamp(Mathf.Min(size.x / Model.Size.x, size.y / Model.Size.y), MinZoom, 1);
            SetView((size - Model.Size * zoom) * 0.5f, zoom);
        }

        // the first look: everything, unless the brain is so big that nothing of it could be read; then what the NPC is doing
        private void FrameFirst()
        {
            var size = ViewSize;
            if (Model == null || size.x <= 0 || size.y <= 0) return;
            if (Mathf.Min(size.x / Model.Size.x, size.y / Model.Size.y) >= 0.55f) FrameAll();
            else
            {
                var area = Model.ActiveArea();
                if (!area.HasValue && Model.Starts.Count > 0) area = Model.Node(Model.Starts[0].State)?.Rect;
                Centre(area ?? new Rect(0, 0, size.x, size.y), 0.75f);
            }
            _followed = Model.ActiveSignature;
        }

        /// <summary>Puts a part of the canvas in the middle of the view.</summary>
        public void Centre(Rect area, float zoom)
        {
            var size = ViewSize;
            if (size.x <= 0 || size.y <= 0) return;
            zoom = Mathf.Min(zoom, Mathf.Max(MinZoom, Mathf.Min(size.x / (area.width + 80), size.y / (area.height + 80))));
            SetView(size * 0.5f - area.center * zoom, zoom);
        }

        private void Reveal(bool always)
        {
            if (Model == null || !_follow) return;
            if (!always && Model.ActiveSignature == _followed) return;
            var area = Model.ActiveArea();
            var size = ViewSize;
            if (!area.HasValue || size.x <= 0) return;
            _followed = Model.ActiveSignature;
            var seen = new Rect(-_pan / _zoom, size / _zoom);
            var a = area.Value;
            if (_zoom >= 0.45f && seen.Contains(a.min) && seen.Contains(a.max)) return;
            Centre(a, Mathf.Max(_zoom, 0.75f));
        }

        private void Transform()
        {
            _canvas.style.translate = new Translate(_pan.x, _pan.y);
            _canvas.style.scale = new Scale(new Vector3(_zoom, _zoom, 1));
            var text = _zoom >= TextZoom;
            if (text != _textShown)
            {
                _textShown = text;
                foreach (var view in _nodes.Values) view.ShowText(text);
            }
            // arrows stay visible when zoomed far out: they are drawn thicker then
            var strokes = _zoom >= 0.75f ? 1f : _zoom >= 0.4f ? 0.5f : _zoom >= 0.2f ? 0.25f : 0.12f;
            if (!Mathf.Approximately(strokes, _strokeZoom))
            {
                _strokeZoom = strokes;
                foreach (var chunk in _chunks) chunk.MarkDirtyRepaint();
            }
            ShowLabels();
        }

        private void OnPointerDown(PointerDownEvent e)
        {
            if (e.button != 2 && !(e.button == 0 && e.altKey)) return;
            _panning = true;
            _last = e.position;
            this.CapturePointer(e.pointerId);
            e.StopPropagation();
        }

        private void OnPointerMove(PointerMoveEvent e)
        {
            _pointer = e.position;
            if (!_panning) return;
            var delta = (Vector2)e.position - _last;
            _last = e.position;
            SetView(_pan + delta, _zoom);
            e.StopPropagation();
        }

        private void OnPointerUp(PointerUpEvent e)
        {
            if (!_panning) return;
            _panning = false;
            this.ReleasePointer(e.pointerId);
            e.StopPropagation();
        }

        private void OnWheel(WheelEvent e)
        {
            ZoomAt(this.WorldToLocal(e.mousePosition), Mathf.Pow(0.95f, Mathf.Clamp(e.delta.y, -9, 9)));
            e.StopPropagation();
        }

        // an arrow and its words are not picked: hovering them is found by where the pointer is
        private void OnTooltip(TooltipEvent e)
        {
            if (!(e.target is VisualElement target)) return;
            var pointer = this.WorldToLocal(_pointer);
            var text = ArrowTooltip(pointer, target);
            if (text == null) return;
            e.tooltip = text;
            e.rect = new Rect(this.LocalToWorld(pointer), new Vector2(1, 18));
            e.StopImmediatePropagation();
        }

        /// <summary>
        /// What hovering a point of the view says about an arrow, or null when what is under the pointer speaks for itself. Words that are seen are on top of everything;
        /// a line is found only where no block is.
        /// </summary>
        internal string ArrowTooltip(Vector2 point, VisualElement target)
        {
            if (Model == null || Describe == null) return null;
            var canvas = (point - _pan) / _zoom;
            var edge = _zoom >= LabelZoom ? Model.LabelUnder(canvas) : null;
            if (edge == null && (target == this || (target is NodeView view && view.Node.Kind == BrainGraphNodeKind.Frame))) edge = Model.EdgeAt(canvas, 7 / _zoom);
            return edge == null ? null : Describe(edge);
        }

        internal static void Round(VisualElement element, float radius)
        {
            element.style.borderTopLeftRadius = element.style.borderTopRightRadius = element.style.borderBottomLeftRadius = element.style.borderBottomRightRadius = radius;
        }

        private static void Border(VisualElement element, Color colour, float width)
        {
            element.style.borderTopColor = element.style.borderBottomColor = element.style.borderLeftColor = element.style.borderRightColor = colour;
            element.style.borderTopWidth = element.style.borderBottomWidth = element.style.borderLeftWidth = element.style.borderRightWidth = width;
        }

        /// <summary>A block, a frame or a marker.</summary>
        internal sealed class NodeView : VisualElement
        {
            private readonly Label _title;
            private readonly Label _subtitle;
            private readonly Label _live;
            private readonly VisualElement _stop;
            private readonly VisualElement _ring;

            public NodeView(BrainGraphView owner, BrainGraphNode node)
            {
                Node = node;
                name = node.IsState ? "state-" + node.State : node.Kind == BrainGraphNodeKind.AnyState ? "any-" + node.State : "back-" + node.State;
                style.position = Position.Absolute;
                style.left = node.Rect.x;
                style.top = node.Rect.y;
                style.width = node.Rect.width;
                style.height = node.Rect.height;
                var frame = node.Kind == BrainGraphNodeKind.Frame;
                var pill = !node.IsState || node.StateKind == NpcStateKind.Exit;
                Round(this, pill ? node.Rect.height * 0.5f : 8);
                style.justifyContent = frame ? Justify.FlexStart : Justify.Center;
                style.alignItems = pill ? Align.Center : Align.Stretch;
                style.paddingLeft = style.paddingRight = 8;
                style.paddingTop = frame ? 3 : 1;

                _title = Text("title", node.Title.Length > 0 ? node.Title : "(unnamed)", node.StateKind == NpcStateKind.Exit ? 12 : 13, node.IsState ? Ink : Dim);
                _title.style.unityFontStyleAndWeight = node.IsState ? FontStyle.Bold : FontStyle.Italic;
                Add(_title);
                if (node.IsState && node.StateKind != NpcStateKind.Exit)
                {
                    _subtitle = Text("kind", node.Subtitle, 10, Dim);
                    Add(_subtitle);
                    _live = Text("live", string.Empty, 11, LeafLine);
                    Add(_live);
                }

                _ring = new VisualElement { name = "selected", pickingMode = PickingMode.Ignore };
                _ring.style.position = Position.Absolute;
                _ring.style.left = _ring.style.top = _ring.style.right = _ring.style.bottom = -7;
                Round(_ring, pill ? node.Rect.height * 0.5f + 5 : 12);
                Border(_ring, Color.white, 2);
                _ring.style.display = DisplayStyle.None;
                Add(_ring);

                _stop = new VisualElement { name = "breakpoint-dot", pickingMode = PickingMode.Ignore };
                // inside the block: arrows and their words come to its left side and corners
                _stop.style.position = Position.Absolute;
                _stop.style.right = pill ? 12 : 5;
                _stop.style.top = pill ? node.Rect.height * 0.5f - 8 : 5;
                _stop.style.width = _stop.style.height = 13;
                _stop.style.backgroundColor = BreakpointColour;
                Round(_stop, 7);
                _stop.style.display = DisplayStyle.None;
                Add(_stop);

                if (node.IsState)
                {
                    RegisterCallback<PointerDownEvent>(e =>
                    {
                        if (e.button != 2 && !e.altKey) owner.Picked?.Invoke(node.State);
                    });
                    this.AddManipulator(new ContextualMenuManipulator(e =>
                    {
                        owner.Menu?.Invoke(node.State, e.menu);
                        e.StopPropagation();
                    }));
                    tooltip = owner.Model.Program.State(node.State).Path + "\n" + node.Subtitle;
                }
                else tooltip = node.Kind == BrainGraphNodeKind.AnyState
                    ? "Transitions checked as long as the level is active, whatever state of it is."
                    : "“Back”: what an interrupt put aside goes on.";
                Apply();
            }

            public BrainGraphNode Node { get; }

            /// <summary>The version of the node that is drawn.</summary>
            public int Applied { get; private set; } = -1;

            private static Label Text(string name, string text, float size, Color colour)
            {
                var label = new Label(text) { name = name, enableRichText = false, pickingMode = PickingMode.Ignore };
                label.style.fontSize = size;
                label.style.color = colour;
                label.style.overflow = Overflow.Hidden;
                label.style.textOverflow = TextOverflow.Ellipsis;
                label.style.whiteSpace = WhiteSpace.NoWrap;
                label.style.marginLeft = label.style.marginRight = label.style.marginTop = label.style.marginBottom = 0;
                label.style.paddingLeft = label.style.paddingRight = label.style.paddingTop = label.style.paddingBottom = 0;
                label.style.flexShrink = 0;
                return label;
            }

            public void ShowText(bool shown)
            {
                var visibility = shown ? Visibility.Visible : Visibility.Hidden;
                _title.style.visibility = visibility;
                if (_subtitle != null) _subtitle.style.visibility = visibility;
                if (_live != null) _live.style.visibility = visibility;
            }

            public void Apply()
            {
                Applied = Node.Version;
                var frame = Node.Kind == BrainGraphNodeKind.Frame;
                var line = Line;
                var fill = Block;
                var width = 1.5f;
                if (Node.IsState && Node.StateKind == NpcStateKind.Exit) line = Node.ExitFails ? ExitBad : ExitGood;
                if (frame) fill = new Color(1, 1, 1, 0.035f);
                if (!Node.IsState) fill = Paper;
                switch (Node.Mark)
                {
                    case BrainGraphMark.Leaf:
                        line = LeafLine;
                        fill = frame ? new Color(0.31f, 0.62f, 0.9f, 0.1f) : LeafFill;
                        width = 4;
                        break;
                    case BrainGraphMark.Active:
                        line = ActiveLine;
                        fill = frame ? new Color(0.31f, 0.62f, 0.9f, 0.09f) : Node.IsState ? ActiveFill : Paper;
                        width = Node.IsState ? 2.5f : 1.5f;
                        break;
                    case BrainGraphMark.Suspended:
                        line = AsideLine;
                        fill = frame ? new Color(0.88f, 0.66f, 0.24f, 0.08f) : Node.IsState ? AsideFill : Paper;
                        width = Node.IsState ? 2.5f : 1.5f;
                        break;
                }
                Border(this, line, width);
                style.backgroundColor = fill;
                if (_live != null)
                {
                    _live.text = Node.Live;
                    _live.style.color = Node.Mark == BrainGraphMark.Suspended ? AsideLine : LeafLine;
                    _live.style.display = Node.Live.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
                }
                _ring.style.display = Node.Selected ? DisplayStyle.Flex : DisplayStyle.None;
                _stop.style.display = Node.Breakpoint ? DisplayStyle.Flex : DisplayStyle.None;
            }
        }

        /// <summary>Draws a run of the arrows and its share of the marks of the starts.</summary>
        private sealed class EdgeChunk : VisualElement
        {
            private readonly BrainGraphView _owner;
            private readonly int _index;
            private readonly int _count;
            private readonly int _from;
            private readonly int _to;
            private int _drawn = -1;

            public EdgeChunk(BrainGraphView owner, int index, int count, int from, int to)
            {
                _owner = owner;
                _index = index;
                _count = count;
                _from = from;
                _to = to;
                pickingMode = PickingMode.Ignore;
                style.position = Position.Absolute;
                style.left = 0;
                style.top = 0;
                generateVisualContent += Draw;
            }

            /// <summary>The marks of the starts this element draws.</summary>
            public IEnumerable<BrainGraphStart> Starts
            {
                get
                {
                    var starts = _owner.Model.Starts;
                    for (var i = _index; i < starts.Count; i += _count) yield return starts[i];
                }
            }

            // painted again only when one of its arrows changed
            public void Check()
            {
                var sum = 0;
                for (var i = _from; i < _to; i++) sum += _owner.Model.Edges[i].Version;
                if (sum == _drawn) return;
                _drawn = sum;
                MarkDirtyRepaint();
            }

            private void Draw(MeshGenerationContext context)
            {
                var model = _owner.Model;
                if (model == null) return;
                var painter = context.painter2D;
                painter.lineCap = LineCap.Round;
                var width = Mathf.Clamp(1.7f / _owner._strokeZoom, 1.7f, 10);

                foreach (var start in Starts)
                {
                    painter.fillColor = Ink;
                    painter.BeginPath();
                    painter.Arc(start.From, 5, 0, 360);
                    painter.Fill();
                    painter.strokeColor = Ink;
                    painter.lineWidth = width;
                    painter.BeginPath();
                    painter.MoveTo(start.From);
                    painter.LineTo(start.To);
                    painter.Stroke();
                    Head(painter, start.To, Vector2.right, Ink, 8);
                }

                // what is checked now is drawn over what is not
                for (var pass = 0; pass < 2; pass++)
                    for (var i = _from; i < _to && i < model.Edges.Count; i++)
                    {
                        var edge = model.Edges[i];
                        if ((edge.Current || edge.Flash > 0) != (pass == 1)) continue;
                        var colour = ColourOf(edge);
                        if (edge.Flash > 0) Curve(painter, edge, new Color(0.65f, 1f, 0.7f, 0.55f * edge.Flash), width + 9 * edge.Flash);
                        Curve(painter, edge, colour, edge.Current || edge.Flash > 0 ? width * 1.25f : width);
                        var direction = edge.P3 - edge.P2;
                        if (direction.sqrMagnitude < 0.01f) direction = edge.P3 - edge.P0;
                        Head(painter, edge.P3, direction.normalized, colour, Mathf.Max(9, width * 3));
                    }
            }

            private static void Curve(Painter2D painter, BrainGraphEdge edge, Color colour, float width)
            {
                painter.strokeColor = colour;
                painter.lineWidth = width;
                painter.BeginPath();
                painter.MoveTo(edge.P0);
                painter.BezierCurveTo(edge.P1, edge.P2, edge.P3);
                painter.Stroke();
            }

            private static void Head(Painter2D painter, Vector2 tip, Vector2 direction, Color colour, float length)
            {
                var side = new Vector2(-direction.y, direction.x) * (length * 0.5f);
                var back = tip - direction * length;
                painter.fillColor = colour;
                painter.BeginPath();
                painter.MoveTo(tip);
                painter.LineTo(back + side);
                painter.LineTo(back - side);
                painter.ClosePath();
                painter.Fill();
            }
        }
    }
}
