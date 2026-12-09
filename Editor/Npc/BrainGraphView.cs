using System;
using System.Collections.Generic;
using Loreman.Npc;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Loreman.Dialogues.Editor
{
    /// <summary>The colours of the graph, for the dark and the light skin of the editor.</summary>
    internal sealed class BrainGraphTheme
    {
        public Color Paper, Block, Line, Ink, Dim, Unjudged, ActiveLine, ActiveFill, LeafLine, LeafFill, LeafInk, AsideLine, AsideFill, AsideInk, ExitGood, ExitBad, LabelBack, FrameFill;

        /// <summary>The arrows into and out of the picked state: unlike any answer of an arrow.</summary>
        public Color In, Out;

        /// <summary>The colours of the answers are made for dark paper: on light paper they are darkened by this.</summary>
        public float VerdictShade = 1;

        public static readonly BrainGraphTheme Dark = new BrainGraphTheme
        {
            Paper = new Color32(0x24, 0x26, 0x2a, 0xff), Block = new Color32(0x3c, 0x40, 0x48, 0xff), Line = new Color32(0x66, 0x6c, 0x77, 0xff),
            Ink = new Color32(0xf0, 0xf2, 0xf5, 0xff), Dim = new Color32(0xb6, 0xbc, 0xc7, 0xff), Unjudged = new Color32(0x80, 0x86, 0x92, 0xff),
            ActiveLine = new Color32(0x4f, 0x9d, 0xe6, 0xff), ActiveFill = new Color32(0x2f, 0x44, 0x5c, 0xff),
            LeafLine = new Color32(0x8f, 0xd6, 0xff, 0xff), LeafFill = new Color32(0x1d, 0x5c, 0x94, 0xff), LeafInk = new Color32(0xc4, 0xea, 0xff, 0xff),
            AsideLine = new Color32(0xe0, 0xa8, 0x3c, 0xff), AsideFill = new Color32(0x4a, 0x3d, 0x24, 0xff), AsideInk = new Color32(0xf3, 0xc7, 0x6c, 0xff),
            ExitGood = new Color32(0x5f, 0xb8, 0x6a, 0xff), ExitBad = new Color32(0xd9, 0x60, 0x60, 0xff),
            LabelBack = new Color32(0x1c, 0x1e, 0x22, 0xf2), FrameFill = new Color(1, 1, 1, 0.035f),
            In = new Color32(0x2f, 0xd9, 0xc5, 0xff), Out = new Color32(0xd1, 0x8c, 0xff, 0xff),
        };

        public static readonly BrainGraphTheme Light = new BrainGraphTheme
        {
            Paper = new Color32(0xd6, 0xd8, 0xdc, 0xff), Block = new Color32(0xf4, 0xf5, 0xf7, 0xff), Line = new Color32(0x8a, 0x90, 0x9b, 0xff),
            Ink = new Color32(0x12, 0x14, 0x18, 0xff), Dim = new Color32(0x4a, 0x50, 0x5b, 0xff), Unjudged = new Color32(0x6c, 0x72, 0x7e, 0xff),
            ActiveLine = new Color32(0x1f, 0x6f, 0xc4, 0xff), ActiveFill = new Color32(0xcf, 0xe2, 0xf7, 0xff),
            LeafLine = new Color32(0x0b, 0x5c, 0xb0, 0xff), LeafFill = new Color32(0xab, 0xd2, 0xfb, 0xff), LeafInk = new Color32(0x06, 0x3b, 0x75, 0xff),
            AsideLine = new Color32(0xa8, 0x70, 0x08, 0xff), AsideFill = new Color32(0xf7, 0xe5, 0xbb, 0xff), AsideInk = new Color32(0x6e, 0x48, 0x02, 0xff),
            ExitGood = new Color32(0x2c, 0x80, 0x38, 0xff), ExitBad = new Color32(0xb0, 0x2e, 0x2e, 0xff),
            LabelBack = new Color32(0xf8, 0xf8, 0xfa, 0xf2), FrameFill = new Color(0, 0, 0, 0.04f), VerdictShade = 0.55f,
            In = new Color32(0x00, 0x75, 0x69, 0xff), Out = new Color32(0x7b, 0x2c, 0xc4, 0xff),
        };

        /// <summary>The skin the graph is drawn for; a picture of the other one can be made by setting it (null: that of the editor).</summary>
        internal static BrainGraphTheme Forced;

        public static BrainGraphTheme Current => Forced ?? (EditorGUIUtility.isProSkin ? Dark : Light);
    }

    /// <summary>
    /// Draws a <see cref="BrainGraphModel"/>: blocks and frames as elements, the arrows with the painter of UI Toolkit (in several elements, as one may not hold too many vertices), the words
    /// of the arrows, on their lines, as they come into view. Pointing at a state or an arrow (or picking one) lights its arrows and the blocks they join, and the rest turns very faint. Dragging the paper (also with the middle button, or Alt) moves the canvas, the wheel zooms about the pointer. How much is written depends on the
    /// zoom (<see cref="BrainGraphModel.DetailAt"/>); with <see cref="Focus"/> what cannot happen now is dimmed. The elements are made once for a model; looking again
    /// (<see cref="Refresh"/>) changes only the words and colours of what changed.
    /// </summary>
    internal sealed class BrainGraphView : VisualElement
    {
        public const float MinZoom = 0.04f;
        public const float MaxZoom = 2f;

        private const int EdgesInAnElement = 40;

        // how much is seen of an arrow beside the ones that are lit, and of one that cannot happen now with focus
        private const float Faintest = 0.1f;
        private const float Unfocused = 0.14f;

        // below this the blocks are too small to read: what the NPC does is named by a tag over the view
        private const float TagZoom = 0.48f;

        // the way of an arrow, seen on screen: a dot where it leaves, a head where it arrives, and small chevrons this far apart along a long line (in pixels of the screen)
        internal const float ChevronSpacing = 120;

        // how fast the chevrons of a lit arrow move towards its head, in pixels of the screen a second, and for how long after something is picked
        private const float FlowSpeed = 40;
        private const double FlowAfterPick = 4;

        internal static readonly Color BreakpointColour = new Color32(0xf2, 0x45, 0x45, 0xff);

        private readonly BrainGraphTheme _theme = BrainGraphTheme.Current;
        private readonly VisualElement _canvas;
        private readonly VisualElement _frames;
        private readonly VisualElement _lines;
        private readonly VisualElement _front;
        private readonly VisualElement _blocks;
        private readonly VisualElement _labels;
        private readonly VisualElement _tags;
        private readonly Dictionary<BrainGraphNode, NodeView> _nodes = new Dictionary<BrainGraphNode, NodeView>();
        private readonly Dictionary<BrainGraphLink, Label> _words = new Dictionary<BrainGraphLink, Label>();
        private readonly List<EdgeChunk> _chunks = new List<EdgeChunk>();
        private IVisualElementScheduledItem _animation;
        private Vector2 _pan;
        private float _zoom = 1;
        private float _strokeZoom = 1;
        private float _markZoom = 1;
        private IVisualElementScheduledItem _flow;
        private double _flowUntil;
        private BrainGraphDetail _detail;
        private bool _dimming;
        private bool _focus = true;
        private bool _auto;
        private bool _needsFraming;
        private bool _panning;
        private bool _pressed;
        private Vector2 _pressedAt;
        private Vector2 _last;
        private Vector2 _pointer;
        private BrainGraphLink _hover;
        private BrainGraphNode _hoverNode;
        private HashSet<BrainGraphLink> _lit = new HashSet<BrainGraphLink>();
        private readonly HashSet<BrainGraphNode> _litNodes = new HashSet<BrainGraphNode>();
        private string _followed = string.Empty;
        private bool _follow;
        private Rect? _pending;

        /// <summary>A state was clicked: its index in the program.</summary>
        public event Action<int> Picked;

        /// <summary>An arrow was clicked: the index of its transition.</summary>
        public event Action<int> PickedTransition;

        /// <summary>The empty paper was clicked.</summary>
        public event Action PickedNothing;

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
            style.backgroundColor = _theme.Paper;
            style.flexGrow = 1;
            style.flexShrink = 1;
            style.minHeight = 80;
            _canvas = Layer(this, "graph-canvas");
            _canvas.style.transformOrigin = new TransformOrigin(0, 0);
            _frames = Layer(_canvas, "graph-frames");
            _lines = Layer(_canvas, "graph-edges");
            _front = Layer(_canvas, "graph-edges-lit");
            _blocks = Layer(_canvas, "graph-blocks");
            _labels = Layer(_canvas, "graph-labels");
            _tags = Layer(this, "graph-tags"); // over the view, not zoomed

            RegisterCallback<PointerDownEvent>(OnPointerDown, TrickleDown.TrickleDown);
            RegisterCallback<PointerMoveEvent>(OnPointerMove);
            RegisterCallback<PointerUpEvent>(OnPointerUp);
            RegisterCallback<PointerCaptureOutEvent>(_ => _panning = _pressed = false);
            RegisterCallback<WheelEvent>(OnWheel);
            RegisterCallback<PointerLeaveEvent>(_ =>
            {
                Hover(null);
                HoverState(null);
            });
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
                if (chunk.Front) continue;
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

        /// <summary>Dim what cannot happen now, and write the words of those arrows only that can.</summary>
        public bool Focus
        {
            get => _focus;
            set
            {
                if (_focus == value) return;
                _focus = value;
                Dim();
                ShowLabels();
            }
        }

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

        private void Dim()
        {
            _dimming = _focus && Model != null && Model.HasActive;
            DimNodes();
            Repaint();
        }

        private void Repaint()
        {
            foreach (var chunk in _chunks) chunk.MarkDirtyRepaint();
        }

        private void DimNodes()
        {
            foreach (var view in _nodes.Values) DimNode(view);
        }

        private void DimNode(NodeView view)
        {
            var node = view.Node;
            var end = _litNodes.Contains(node);
            var opacity = 1f;
            if (_lit.Count > 0) opacity = end || node.Mark != BrainGraphMark.None ? 1f : 0.45f;
            else if (_dimming && !node.Relevant) opacity = 0.45f;
            view.Dim(opacity, end);
        }

        /// <summary>The arrow the pointer is at: it is lit from end to end, with both blocks it joins (and the whole line of a chip is shown).</summary>
        internal void Hover(BrainGraphEdge edge)
        {
            var link = edge?.Link;
            if (ReferenceEquals(link, _hover)) return;
            _hover = link;
            Relight(true);
            ShowMarkers();
        }

        /// <summary>The state the pointer is at: its arrows are lit.</summary>
        internal void HoverState(BrainGraphNode node)
        {
            if (ReferenceEquals(node, _hoverNode)) return;
            _hoverNode = node;
            Relight(true);
        }

        /// <summary>Whether an arrow is lit: it (or a state it joins) is pointed at or picked. False for all of them while nothing is.</summary>
        internal bool Lit(BrainGraphEdge edge) => _lit.Contains(edge.Link);

        // the pointer says most, then a picked arrow, then a picked state
        private void Relight(bool show)
        {
            if (Model == null) return;
            var lit = new HashSet<BrainGraphLink>();
            if (_hover != null) lit.Add(_hover);
            else if (_hoverNode != null) Take(_hoverNode);
            else
            {
                foreach (var link in Model.Links)
                    if (link.Selected) lit.Add(link);
                if (lit.Count == 0)
                    foreach (var node in _nodes.Keys)
                        if (node.Selected) Take(node);
            }
            void Take(BrainGraphNode node)
            {
                foreach (var link in Model.Links)
                    if (link.Touches(node)) lit.Add(link);
            }
            if (lit.SetEquals(_lit)) return;
            _lit = lit;
            _litNodes.Clear();
            foreach (var link in lit)
            {
                _litNodes.Add(link.From);
                _litNodes.Add(link.To);
            }
            DimNodes();
            Repaint();
            if (show) ShowLabels();
            Flow();
        }

        /// <summary>The chevrons of the lit arrows move from where they leave to where they arrive: while the pointer is at something, and for a moment after something is picked.</summary>
        internal bool Flowing => _lit.Count > 0 && (_hover != null || _hoverNode != null || Clock() < _flowUntil);

        private void Flow()
        {
            if (_lit.Count == 0) return;
            if (_hover == null && _hoverNode == null) _flowUntil = Clock() + FlowAfterPick;
            if (_flow == null)
                _flow = schedule.Execute(() =>
                {
                    var on = Model != null && Flowing;
                    foreach (var chunk in _chunks)
                        if (chunk.Front) chunk.MarkDirtyRepaint();
                    if (!on) _flow.Pause(); // painted once more, at rest
                }).Every(40);
            else _flow.Resume();
        }

        /// <summary>The whole line of an arrow with a chip is drawn: it is picked, or pointed at.</summary>
        internal bool Unfolded(BrainGraphEdge edge) => Unfolded(edge.Link);

        private bool Unfolded(BrainGraphLink link) => link.Chip && (link.Selected || ReferenceEquals(link, _hover));

        // drawn over the others
        private bool InFront(BrainGraphLink link) => _lit.Count > 0 ? _lit.Contains(link) || Unfolded(link) : link.Current || link.Flash > 0 || Unfolded(link);

        // a marker that has only chips is not there until one of its lines is shown
        private void ShowMarkers()
        {
            if (Model == null) return;
            foreach (var pair in _nodes)
            {
                if (!pair.Key.Hidden) continue;
                var shown = false;
                foreach (var link in Model.Links)
                    shown |= link.Touches(pair.Key) && Unfolded(link);
                pair.Value.style.display = shown ? DisplayStyle.Flex : DisplayStyle.None;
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
            _front.Clear();
            _blocks.Clear();
            _labels.Clear();
            _tags.Clear();
            _detail = BrainGraphDetail.Full;
            _dimming = false;
            _followed = string.Empty;
            _hover = null;
            _hoverNode = null;
            _lit.Clear();
            _litNodes.Clear();
            _pending = null;
            if (model == null) return;
            Builds++;

            foreach (var layer in new[] { _canvas, _frames, _lines, _front, _blocks, _labels })
            {
                layer.style.width = model.Size.x;
                layer.style.height = model.Size.y;
            }
            foreach (var node in model.Frames) AddNode(node, _frames);
            foreach (var node in model.Blocks) AddNode(node, _blocks);
            // an element holds a bounded number of vertices: the arrows and the marks of the starts are shared out over as many as they need
            var count = Math.Max(1, (Math.Max(model.Links.Count, model.Starts.Count) + EdgesInAnElement - 1) / EdgesInAnElement);
            foreach (var front in new[] { false, true })
                for (var i = 0; i < count; i++)
                {
                    var chunk = new EdgeChunk(this, i, count, i * EdgesInAnElement, Math.Min(model.Links.Count, (i + 1) * EdgesInAnElement), front);
                    chunk.style.width = model.Size.x;
                    chunk.style.height = model.Size.y;
                    _chunks.Add(chunk);
                    (front ? _front : _lines).Add(chunk);
                }
            _needsFraming = true;
            ShowMarkers();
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
            {
                if (pair.Value.Applied == pair.Key.Version) continue;
                pair.Value.Apply();
                DimNode(pair.Value);
            }
            if (_dimming != (_focus && Model.HasActive)) Dim();
            Relight(false);
            foreach (var chunk in _chunks) chunk.Check();
            ShowMarkers();
            if (_needsFraming) FrameFirst();
            else Reveal(false);
            ShowLabels();
            ShowTags();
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
                    ShowLabels();
                }).Every(50);
            else _animation.Resume();
        }

        // ── the words of the arrows ──

        // the words of a lit arrow are written too; those of one alone keep their size, so they can be read from farther out
        private bool Drawn(BrainGraphEdge edge) =>
            Model.ShowsLabel(edge, _zoom, _focus) || (_lit.Contains(edge.Link) && edge.Link.WordsRect.width > 0 && _zoom >= (_lit.Count == 1 ? 0.24f : 0.5f));

        // only what speaks now, is in view and is big enough to read gets an element, once; it is hidden when it has nothing to say
        private void ShowLabels()
        {
            if (Model == null) return;
            var size = ViewSize;
            if (size.x <= 0) return;
            var view = new Rect(-_pan / _zoom, size / _zoom);
            view = new Rect(view.x - 150, view.y - 40, view.width + 300, view.height + 80);
            foreach (var link in Model.Links)
            {
                var edge = link.Shown;
                var drawn = Drawn(edge);
                if (!_words.TryGetValue(link, out var label))
                {
                    if (!drawn || !view.Contains(link.LabelAt)) continue;
                    label = Words(link);
                    _words[link] = label;
                    _labels.Add(label);
                }
                label.style.display = drawn ? DisplayStyle.Flex : DisplayStyle.None;
                if (!drawn) continue;
                var lit = _lit.Contains(link);
                if (lit) label.BringToFront();
                // the words of the one arrow looked at keep a size that can be read while the canvas is zoomed out; more of them would cover each other
                var grown = lit && _lit.Count == 1 && !link.Chip ? Mathf.Clamp(0.85f / _zoom, 1, 1.8f) : 1;
                label.style.scale = new Scale(new Vector3(grown, grown, 1));
                var colour = ColourOf(edge, _theme);
                colour.a = 1;
                label.style.color = Color.Lerp(colour, _theme.Ink, 0.35f);
                Border(label, edge.Selected ? _theme.Ink : colour, edge.Selected ? 2 : 1);
                label.style.opacity = _lit.Count > 0 ? lit ? 1f : 0.16f : link.Chip && _dimming && !link.Current && !link.Selected && link.Flash <= 0 ? 0.4f : 1f;
            }
        }

        // the words sit on their line, which goes in at one side of them and out at the other; they take no clicks: those go to what is under them
        private Label Words(BrainGraphLink link)
        {
            var label = new Label(link.Words) { name = "edge-" + link.Edges[0].Transition, enableRichText = false, pickingMode = PickingMode.Ignore };
            var rect = link.WordsRect;
            label.style.position = Position.Absolute;
            label.style.left = rect.x;
            label.style.top = rect.y + 0.5f;
            label.style.width = rect.width;
            label.style.height = rect.height - 1; // those on neighbouring lanes do not touch
            label.style.fontSize = 11;
            label.style.unityTextAlign = TextAnchor.MiddleCenter;
            label.style.overflow = Overflow.Hidden;
            label.style.textOverflow = TextOverflow.Ellipsis;
            label.style.whiteSpace = WhiteSpace.NoWrap;
            label.style.paddingLeft = label.style.paddingRight = label.style.paddingTop = label.style.paddingBottom = 0;
            label.style.marginLeft = label.style.marginRight = label.style.marginTop = label.style.marginBottom = 0;
            label.style.backgroundColor = _theme.LabelBack;
            if (link.Badge || link.Edges.Count > 1) label.style.unityFontStyleAndWeight = FontStyle.Bold;
            Round(label, link.Badge || link.Chip || link.Edges.Count > 1 ? 7.5f : 3);
            return label;
        }

        internal static Color ColourOf(BrainGraphEdge edge, BrainGraphTheme theme = null)
        {
            theme = theme ?? BrainGraphTheme.Dark;
            // beside a picked state the direction is what is asked; the answers are on the rows of the panel
            if (edge.Role != BrainGraphRole.None) return edge.Role == BrainGraphRole.In || edge.Role == BrainGraphRole.AroundIn ? theme.In : theme.Out;
            var colour = edge.Verdict == NpcTransitionVerdict.NotJudged ? theme.Unjudged : BrainMonitorLook.Colour(edge.Verdict) * theme.VerdictShade;
            colour.a = edge.Flash > 0 || edge.Current || edge.Selected ? 1f : 0.55f;
            return colour;
        }

        // ── “here” tags, when the blocks are too small to read ──

        private void ShowTags()
        {
            var used = 0;
            if (Model != null && _zoom < TagZoom)
            {
                foreach (var node in Model.Blocks)
                {
                    if (node.Mark != BrainGraphMark.Leaf || !node.IsState) continue;
                    if (used == _tags.childCount) _tags.Add(Tag());
                    var tag = (Label)_tags[used++];
                    tag.style.display = DisplayStyle.Flex;
                    tag.text = node.Title;
                    var at = _pan + new Vector2(node.Rect.center.x, node.Rect.yMin) * _zoom;
                    var size = ViewSize;
                    // one that is out of sight stays at the edge, on the side where the state is
                    tag.style.left = Mathf.Clamp(at.x, 40, Mathf.Max(40, size.x - 40));
                    tag.style.top = Mathf.Clamp(at.y - 4, 24, Mathf.Max(24, size.y - 4));
                    if (used >= 8) break;
                }
            }
            for (var i = used; i < _tags.childCount; i++) _tags[i].style.display = DisplayStyle.None;
        }

        private Label Tag()
        {
            var tag = new Label { name = "here", enableRichText = false, pickingMode = PickingMode.Ignore };
            tag.style.position = Position.Absolute;
            tag.style.translate = new Translate(Length.Percent(-50), Length.Percent(-100));
            tag.style.fontSize = 13;
            tag.style.unityFontStyleAndWeight = FontStyle.Bold;
            tag.style.color = _theme.Ink;
            tag.style.backgroundColor = _theme.LeafFill;
            tag.style.paddingLeft = tag.style.paddingRight = 6;
            Border(tag, _theme.LeafLine, 2);
            Round(tag, 5);
            return tag;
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
            if (_needsFraming || _auto) FrameFirst();
            else
            {
                ShowLabels();
                ShowTags();
            }
            if (!_pending.HasValue || ViewSize.x <= 0) return;
            var area = _pending.Value;
            _pending = null;
            RevealArea(area);
        }

        public void SetView(Vector2 pan, float zoom)
        {
            _zoom = Mathf.Clamp(zoom, MinZoom, MaxZoom);
            _pan = pan;
            _needsFraming = false;
            _auto = false;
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

        // down to this the blocks and the words of the arrows are read without strain
        private const float ReadableZoom = 0.6f;

        // the first look: the whole brain when it can be read that way, else what the NPC does and where it can go. It is done again when the view changes size, until the person moves it
        private void FrameFirst()
        {
            var size = ViewSize;
            if (Model == null || size.x <= 0 || size.y <= 0) return;
            if (Mathf.Min(size.x / Model.Size.x, size.y / Model.Size.y) >= ReadableZoom) FrameAll();
            else FrameCurrent();
            _auto = true;
            _followed = Model.ActiveSignature;
        }

        /// <summary>What the NPC does, with what it put aside and where it can go as far as that fits, at a size that can be read.</summary>
        public void FrameCurrent()
        {
            var size = ViewSize;
            if (Model == null || size.x <= 0 || size.y <= 0) return;
            var areas = Model.AreasOfInterest();
            foreach (var area in areas)
            {
                if (Fit(area, size) < ReadableZoom) continue;
                // not closer than this: what is around the state is part of the answer
                Look(area, Mathf.Min(0.85f, Fit(area, size)));
                return;
            }
            if (areas.Count > 0) Look(areas[areas.Count - 1], Mathf.Clamp(Fit(areas[areas.Count - 1], size), 0.5f, 0.85f));
            else if (Model.Starts.Count > 0 && Model.Node(Model.Starts[0].State) is BrainGraphNode start) Look(start.Rect, 0.85f);
            else FrameAll();
        }

        // an area in the middle, but without showing emptiness beside the brain while there is more of it on the other side
        private void Look(Rect area, float zoom)
        {
            var size = ViewSize;
            var pan = size * 0.5f - area.center * zoom;
            for (var axis = 0; axis < 2; axis++)
            {
                var whole = Model.Size[axis] * zoom;
                pan[axis] = whole <= size[axis] ? (size[axis] - whole) * 0.5f : Mathf.Clamp(pan[axis], size[axis] - whole, 0);
            }
            SetView(pan, zoom);
        }

        private static float Fit(Rect area, Vector2 size) => Mathf.Min(size.x / (area.width + 80), size.y / (area.height + 80));

        /// <summary>Puts a part of the canvas in the middle of the view.</summary>
        /// <param name="atLeast">The zoom does not go below this to fit the area in.</param>
        public void Centre(Rect area, float zoom, float atLeast = MinZoom)
        {
            var size = ViewSize;
            if (size.x <= 0 || size.y <= 0) return;
            zoom = Mathf.Min(zoom, Mathf.Max(atLeast, Fit(area, size)));
            SetView(size * 0.5f - area.center * zoom, zoom);
        }

        private bool Sees(Rect area)
        {
            var seen = new Rect(-_pan / _zoom, ViewSize / _zoom);
            return _zoom >= 0.45f && seen.Contains(area.min) && seen.Contains(area.max);
        }

        /// <summary>Brings a state into view, unless it is seen already.</summary>
        public void RevealState(BrainGraphNode node)
        {
            if (node == null) return;
            RevealArea(node.Kind == BrainGraphNodeKind.Frame ? new Rect(node.Rect.position, new Vector2(node.Rect.width, BrainGraphModel.FrameHeader)) : node.Rect);
        }

        /// <summary>Brings an arrow into view, unless both of its ends are seen already.</summary>
        public void Reveal(BrainGraphEdge edge)
        {
            if (Model == null || edge == null) return;
            RevealArea(Model.AreaOf(edge));
        }

        // a graph that is not on screen (a tab of a small window) goes there when it is
        private void RevealArea(Rect area)
        {
            if (ViewSize.x <= 0) _pending = area;
            else if (!Sees(area)) Centre(area, Mathf.Max(_zoom, 0.8f));
        }

        /// <summary>Brings what the NPC does into view, unless it is seen already.</summary>
        public void RevealActive()
        {
            var area = Model?.ActiveArea();
            if (!area.HasValue || ViewSize.x <= 0 || _needsFraming) return;
            if (!Sees(area.Value)) FrameCurrent();
        }

        private void Reveal(bool always)
        {
            if (Model == null || !_follow) return;
            if (!always && Model.ActiveSignature == _followed) return;
            var area = Model.ActiveArea();
            if (!area.HasValue || ViewSize.x <= 0) return;
            _followed = Model.ActiveSignature;
            if (!Sees(area.Value)) FrameCurrent();
        }

        private void Transform()
        {
            _canvas.style.translate = new Translate(_pan.x, _pan.y);
            _canvas.style.scale = new Scale(new Vector3(_zoom, _zoom, 1));
            var detail = BrainGraphModel.DetailAt(_zoom);
            if (detail != _detail)
            {
                _detail = detail;
                foreach (var view in _nodes.Values) view.Show(detail);
            }
            // arrows stay visible when zoomed far out: they are drawn thicker then
            var strokes = _zoom >= 0.75f ? 1f : _zoom >= 0.4f ? 0.5f : _zoom >= 0.2f ? 0.25f : 0.12f;
            // the heads, dots and chevrons keep about their size on screen: they are drawn again when the zoom has changed by a step
            var marks = Mathf.Pow(1.2f, Mathf.Round(Mathf.Log(_zoom, 1.2f)));
            if (!Mathf.Approximately(strokes, _strokeZoom) || !Mathf.Approximately(marks, _markZoom))
            {
                _strokeZoom = strokes;
                _markZoom = marks;
                foreach (var chunk in _chunks) chunk.MarkDirtyRepaint();
            }
            ShowLabels();
            ShowTags();
        }

        private void OnPointerDown(PointerDownEvent e)
        {
            var middle = e.button == 2 || (e.button == 0 && e.altKey);
            if (!middle)
            {
                if (e.button != 0 || Model == null) return;
                var onPaper = e.target == this;
                if (!onPaper && !(e.target is NodeView node && node.Node.Kind == BrainGraphNodeKind.Frame)) return;
                var canvas = ((Vector2)this.WorldToLocal(e.position) - _pan) / _zoom;
                var edge = Model.LabelUnder(canvas, Drawn) ?? Model.EdgeAt(canvas, 6 / _zoom);
                if (edge != null)
                {
                    PickedTransition?.Invoke(edge.Transition);
                    e.StopPropagation();
                    return;
                }
                if (!onPaper) return;
                _pressed = true;
                _pressedAt = e.position;
            }
            _panning = middle;
            _last = e.position;
            this.CapturePointer(e.pointerId);
            e.StopPropagation();
        }

        private void OnPointerMove(PointerMoveEvent e)
        {
            _pointer = e.position;
            if (!_pressed && !_panning && Model != null)
            {
                Point(((Vector2)this.WorldToLocal(e.position) - _pan) / _zoom);
            }
            if (_pressed && !_panning && ((Vector2)e.position - _pressedAt).sqrMagnitude > 16) _panning = true;
            if (!_panning) return;
            var delta = (Vector2)e.position - _last;
            _last = e.position;
            SetView(_pan + delta, _zoom);
            e.StopPropagation();
        }

        /// <summary>The pointer is at a point of the canvas: words and chips first, then a block (or the header of a frame), then a line.</summary>
        internal void Point(Vector2 at)
        {
            var edge = Model.LabelUnder(at, Drawn);
            var node = edge == null ? Model.NodeAt(at) : null;
            if (edge == null && node == null) edge = Model.EdgeAt(at, 6 / _zoom);
            Hover(edge);
            HoverState(node);
        }

        private void OnPointerUp(PointerUpEvent e)
        {
            if (!_panning && !_pressed) return;
            var click = _pressed && !_panning;
            _panning = _pressed = false;
            this.ReleasePointer(e.pointerId);
            if (click) PickedNothing?.Invoke();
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
            var edge = Model.LabelUnder(canvas, Drawn);
            if (edge == null && (target == this || (target is NodeView view && view.Node.Kind == BrainGraphNodeKind.Frame))) edge = Model.EdgeAt(canvas, 7 / _zoom);
            return edge == null ? null : Tooltip(edge);
        }

        // several transitions drawn as one are all said, the picked or checked one first
        private string Tooltip(BrainGraphEdge edge)
        {
            var link = edge.Link;
            var text = new System.Text.StringBuilder();
            if (link.Badge) text.Append("Arrow ").Append(link.Letter).Append('\n');
            if (link.Edges.Count == 1) return text.Append(Describe(edge)).ToString();
            text.Append(link.Edges.Count).Append(" transitions drawn as one line:");
            var said = Math.Min(6, link.Edges.Count);
            for (var i = 0; i < said; i++) text.Append("\n\n").Append(i + 1).Append(". ").Append(Describe(link.Edges[i]));
            if (said < link.Edges.Count) text.Append("\n\n… and ").Append(link.Edges.Count - said).Append(" more: click the line for the list.");
            return text.ToString();
        }

        /// <summary>The sizes of what shows the way of an arrow, in units of the canvas, for a zoom: about the same on screen whatever the zoom, within bounds.</summary>
        internal readonly struct ArrowMarks
        {
            public readonly float Head;
            public readonly float HalfWidth;
            public readonly float Dot;
            public readonly float Chevron;
            public readonly float Spacing;
            public readonly float Zoom;

            private ArrowMarks(float zoom, float width)
            {
                Zoom = zoom;
                // a head at least ~13 pixels long on screen; no wider than the step between two ports, so heads side by side stay apart
                Head = Mathf.Clamp(15 / zoom, 16, 44);
                HalfWidth = Mathf.Min(Head * 0.46f, 8.4f);
                Dot = Mathf.Clamp(4f / zoom, Mathf.Max(4f, width * 1.2f), 8);
                Chevron = Mathf.Clamp(5.5f / zoom, 5.5f, 16);
                Spacing = ChevronSpacing / zoom;
            }

            public static ArrowMarks At(float zoom, float width) => new ArrowMarks(Mathf.Max(zoom, 0.04f), width);
        }

        /// <summary>Where the chevrons of a line go: a step of <see cref="ArrowMarks.Spacing"/> apart, on its straight pieces only, clear of its ends and of its words. A phase of 0 or more moves them along (else they sit in the middle of the room there is).</summary>
        internal static List<(Vector2 At, Vector2 Direction)> ChevronsOf(Vector2[] line, ArrowMarks marks, Rect words, float phase) => ChevronsOf(line, marks, words, phase, new List<(Vector2, Vector2)>());

        private static List<(Vector2 At, Vector2 Direction)> ChevronsOf(Vector2[] line, ArrowMarks marks, Rect words, float phase, List<(Vector2 At, Vector2 Direction)> found)
        {
            found.Clear();
            var total = 0f;
            for (var i = 1; i < line.Length; i++) total += (line[i] - line[i - 1]).magnitude;
            // not crowding the dot or the head: a chevron right behind a head would read as a second one
            var from = marks.Dot * 2 + 34 / marks.Zoom;
            var to = total - marks.Head - 44 / marks.Zoom;
            if (to < from) return found;
            var first = phase >= 0 ? from + phase % marks.Spacing : from + (to - from) % marks.Spacing * 0.5f;
            var clear = words.width > 0 ? new Rect(words.x - marks.Chevron * 1.5f, words.y - marks.Chevron, words.width + marks.Chevron * 3, words.height + marks.Chevron * 2) : Rect.zero;
            var segment = 1;
            var start = 0f;
            for (var d = first; d <= to; d += marks.Spacing)
            {
                // the piece the distance falls on
                while (segment < line.Length && start + (line[segment] - line[segment - 1]).magnitude < d)
                {
                    start += (line[segment] - line[segment - 1]).magnitude;
                    segment++;
                }
                if (segment >= line.Length) break;
                var a = line[segment - 1];
                var b = line[segment];
                var length = (b - a).magnitude;
                var along = d - start;
                // not on a corner or a hop: those are made of short pieces
                if (along < marks.Chevron * 1.2f || length - along < marks.Chevron * 1.2f) continue;
                var at = a + (b - a) * (along / length);
                if (clear.width > 0 && clear.Contains(at)) continue;
                found.Add((at, (b - a) / length));
            }
            return found;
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
            private readonly BrainGraphTheme _theme;
            private readonly Label _title;
            private readonly Label _subtitle;
            private readonly Label _live;
            private readonly Label _tag;
            private readonly VisualElement _stop;
            private readonly VisualElement _ring;

            public NodeView(BrainGraphView owner, BrainGraphNode node)
            {
                Node = node;
                _theme = owner._theme;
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
                style.paddingTop = 0;
                style.paddingBottom = 0;

                _title = Text("title", node.Title.Length > 0 ? node.Title : "(unnamed)", 15, node.IsState ? _theme.Ink : _theme.Dim);
                _title.style.unityFontStyleAndWeight = node.IsState ? FontStyle.Bold : FontStyle.Italic;
                if (pill)
                {
                    // as wide as the pill: a label only as wide as its words cuts them off by a rounding
                    _title.style.alignSelf = Align.Stretch;
                    _title.style.unityTextAlign = TextAnchor.MiddleCenter;
                }
                Add(_title);
                if (node.IsState && node.StateKind != NpcStateKind.Exit)
                {
                    _subtitle = Text("kind", node.Subtitle, 12, _theme.Dim);
                    Add(_subtitle);
                    _live = Text("live", string.Empty, 12, _theme.LeafInk);
                    _live.style.unityFontStyleAndWeight = FontStyle.Bold;
                    Add(_live);
                }

                _ring = new VisualElement { name = "selected", pickingMode = PickingMode.Ignore };
                _ring.style.position = Position.Absolute;
                _ring.style.left = _ring.style.top = _ring.style.right = _ring.style.bottom = -8;
                Round(_ring, pill ? node.Rect.height * 0.5f + 6 : 13);
                Border(_ring, _theme.Ink, 2.5f);
                _ring.style.display = DisplayStyle.None;
                Add(_ring);

                // a word on the top edge, so that where the NPC is is found without knowing the colours
                _tag = Text("tag", string.Empty, 11, _theme.Paper);
                _tag.style.position = Position.Absolute;
                _tag.style.top = -10;
                _tag.style.right = 10;
                _tag.style.paddingLeft = _tag.style.paddingRight = 6;
                _tag.style.unityFontStyleAndWeight = FontStyle.Bold;
                Round(_tag, 6);
                _tag.style.display = DisplayStyle.None;
                Add(_tag);

                _stop = new VisualElement { name = "breakpoint-dot", pickingMode = PickingMode.Ignore };
                // inside the block: arrows and their words come to its left side and corners
                _stop.style.position = Position.Absolute;
                _stop.style.right = pill ? 12 : 6;
                _stop.style.top = pill ? node.Rect.height * 0.5f - 8 : 9;
                _stop.style.width = _stop.style.height = 14;
                _stop.style.backgroundColor = BreakpointColour;
                Border(_stop, Color.white, 1.5f);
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
                    tooltip = owner.Model.Program.State(node.State).Path + "\n" + node.Subtitle + (node.Details.Length > 0 ? "\n" + node.Details : string.Empty) + "\nClick: why is it (not) there. Right click: breakpoint, go there.";
                }
                else tooltip = node.Kind == BrainGraphNodeKind.AnyState
                    ? "Checked all the time, whatever state this level is in."
                    : "Ends an interrupt: what was put aside goes on.";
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

            /// <summary>Writes as much as the zoom lets read.</summary>
            public void Show(BrainGraphDetail detail)
            {
                var frame = Node.Kind == BrainGraphNodeKind.Frame;
                var close = detail == BrainGraphDetail.Full || detail == BrainGraphDetail.Compact;
                _title.style.visibility = detail == BrainGraphDetail.Shapes ? Visibility.Hidden : Visibility.Visible;
                _title.style.fontSize = detail == BrainGraphDetail.Full ? 15 : detail == BrainGraphDetail.Compact ? 20 : frame ? 28 : 26;
                if (_subtitle != null) _subtitle.style.display = detail == BrainGraphDetail.Full ? DisplayStyle.Flex : DisplayStyle.None;
                if (_live != null)
                {
                    _live.style.fontSize = detail == BrainGraphDetail.Compact ? 16 : 12;
                    _live.style.visibility = close ? Visibility.Visible : Visibility.Hidden;
                }
                _tag.style.visibility = close ? Visibility.Visible : Visibility.Hidden;
                _tag.style.fontSize = detail == BrainGraphDetail.Compact ? 15 : 11;
            }

            private bool _linked;

            public void Dim(float opacity, bool linked)
            {
                style.opacity = opacity;
                if (_linked == linked) return;
                _linked = linked;
                Ring();
            }

            // thick around the picked one, thin around the ends of the arrows that are lit
            private void Ring()
            {
                _ring.style.display = Node.Selected || _linked ? DisplayStyle.Flex : DisplayStyle.None;
                var colour = Node.Selected ? _theme.Ink : _theme.Dim;
                _ring.style.left = _ring.style.top = _ring.style.right = _ring.style.bottom = Node.Selected ? -8 : -5;
                Border(_ring, colour, Node.Selected ? 2.5f : 1.5f);
            }

            public void Apply()
            {
                Applied = Node.Version;
                var frame = Node.Kind == BrainGraphNodeKind.Frame;
                var line = _theme.Line;
                var fill = _theme.Block;
                var width = 1.5f;
                if (Node.IsState && Node.StateKind == NpcStateKind.Exit) line = Node.ExitFails ? _theme.ExitBad : _theme.ExitGood;
                if (frame) fill = _theme.FrameFill;
                if (!Node.IsState) fill = _theme.Paper;
                switch (Node.Mark)
                {
                    case BrainGraphMark.Leaf:
                        line = _theme.LeafLine;
                        fill = frame ? Faint(_theme.ActiveLine, 0.1f) : _theme.LeafFill;
                        width = 4;
                        break;
                    case BrainGraphMark.Active:
                        line = _theme.ActiveLine;
                        fill = frame ? Faint(_theme.ActiveLine, 0.09f) : Node.IsState ? _theme.ActiveFill : _theme.Paper;
                        width = Node.IsState ? 2.5f : 1.5f;
                        break;
                    case BrainGraphMark.Suspended:
                        line = _theme.AsideLine;
                        fill = frame ? Faint(_theme.AsideLine, 0.08f) : Node.IsState ? _theme.AsideFill : _theme.Paper;
                        width = Node.IsState ? 2.5f : 1.5f;
                        break;
                }
                Border(this, line, width);
                style.backgroundColor = fill;
                if (_live != null)
                {
                    _live.text = Node.Live;
                    _live.style.color = Node.Mark == BrainGraphMark.Suspended ? _theme.AsideInk : _theme.LeafInk;
                    _live.style.display = Node.Live.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
                }
                var word = Node.IsState && !frame && Node.Mark == BrainGraphMark.Leaf ? "NOW"
                    : Node.IsState && !frame && Node.Mark == BrainGraphMark.Suspended ? "PUT ASIDE" : string.Empty;
                _tag.text = word;
                _tag.style.backgroundColor = Node.Mark == BrainGraphMark.Suspended ? _theme.AsideLine : _theme.LeafLine;
                _tag.style.display = word.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
                Ring();
                _stop.style.display = Node.Breakpoint ? DisplayStyle.Flex : DisplayStyle.None;
            }

            private static Color Faint(Color colour, float alpha)
            {
                colour.a = alpha;
                return colour;
            }
        }

        /// <summary>Draws a run of the arrows that are behind (with its share of the marks of the starts) or in front.</summary>
        private sealed class EdgeChunk : VisualElement
        {
            private readonly BrainGraphView _owner;
            private readonly int _index;
            private readonly int _count;
            private readonly int _from;
            private readonly int _to;
            private int _drawn = -1;

            public EdgeChunk(BrainGraphView owner, int index, int count, int from, int to, bool front)
            {
                _owner = owner;
                _index = index;
                _count = count;
                _from = from;
                _to = to;
                Front = front;
                pickingMode = PickingMode.Ignore;
                style.position = Position.Absolute;
                style.left = 0;
                style.top = 0;
                generateVisualContent += Draw;
            }

            public bool Front { get; }

            /// <summary>The marks of the starts this element draws.</summary>
            public IEnumerable<BrainGraphStart> Starts
            {
                get
                {
                    var starts = _owner.Model.Starts;
                    for (var i = _index; !Front && i < starts.Count; i += _count) yield return starts[i];
                }
            }

            // painted again only when one of its arrows changed
            public void Check()
            {
                var sum = 0;
                for (var i = _from; i < _to; i++)
                    foreach (var edge in _owner.Model.Links[i].Edges)
                        sum += edge.Version;
                if (sum == _drawn) return;
                _drawn = sum;
                MarkDirtyRepaint();
            }

            private void Draw(MeshGenerationContext context)
            {
                var model = _owner.Model;
                if (model == null) return;
                var theme = _owner._theme;
                var painter = context.painter2D;
                painter.lineCap = LineCap.Round;
                // thicker when zoomed out, but never so thick that lines a lane apart (or arrowheads at neighbouring ports) run into one
                var width = Mathf.Clamp(1.6f / _owner._strokeZoom, 1.6f, 5);
                var marks = ArrowMarks.At(_owner._markZoom, width);

                foreach (var start in Starts)
                {
                    painter.fillColor = theme.Dim;
                    painter.BeginPath();
                    painter.Arc(start.From, Mathf.Max(5, marks.Dot), 0, 360);
                    painter.Fill();
                    Stroke(painter, new[] { start.From, start.To - Vector2.right * marks.Head * 0.5f }, theme.Dim, width);
                    Head(painter, start.To, Vector2.right, theme.Dim, marks);
                }

                // the chevrons of a lit arrow move towards its head
                var flowing = Front && _owner.Flowing;
                var phase = flowing ? (float)(_owner.Clock() * FlowSpeed / _owner._markZoom % marks.Spacing) : -1;
                for (var i = _from; i < _to && i < model.Links.Count; i++)
                {
                    var link = model.Links[i];
                    if (_owner.InFront(link) != Front) continue;
                    var edge = link.Shown;
                    var unfolded = _owner.Unfolded(link);
                    var relevant = link.Current || link.Flash > 0 || link.Selected || unfolded;
                    var colour = ColourOf(edge, theme);
                    var lit = _owner._lit.Contains(link);
                    // the arrows of the picked state stay seen beside the one looked at, inherited ones fainter than its own
                    var pointed = _owner._hover != null || (_owner._hoverNode != null && !_owner._hoverNode.Selected);
                    if (_owner._lit.Count > 0 || model.ShowsRoles)
                        colour.a = lit || unfolded ? 1f
                            : pointed || edge.Role == BrainGraphRole.None ? Faintest
                            : edge.Role == BrainGraphRole.In || edge.Role == BrainGraphRole.Out ? 0.55f : 0.45f;
                    else colour.a = relevant ? 1f : _owner._dimming ? Unfocused : 0.72f;
                    var thick = Front ? width * 1.3f : width;
                    var words = link.WordsRect;
                    if (unfolded) Arrow(painter, edge, link.Path, colour, thick, marks, words, lit ? phase : -1, theme);
                    Arrow(painter, edge, link.Line, colour, thick, marks, link.Chip ? Rect.zero : words, lit && !link.Chip ? phase : -1, theme);
                }
            }

            private static void Arrow(Painter2D painter, BrainGraphEdge edge, Vector2[] line, Color colour, float width, ArrowMarks marks, Rect words, float phase, BrainGraphTheme theme)
            {
                if (line == null || line.Length < 2) return;
                var tip = line[line.Length - 1];
                // the direction of the last piece that has one
                var direction = Vector2.zero;
                for (var i = line.Length - 2; i >= 0 && direction.sqrMagnitude < 0.01f; i--) direction = tip - line[i];
                direction.Normalize();
                // the line stops under the head, so that nothing of it sticks out past the point (the line of the model is lent for that, and given back)
                var last = line.Length - 1;
                if ((line[last] - line[last - 1]).magnitude > marks.Head * 0.5f) line[last] = tip - direction * marks.Head * 0.5f;
                try
                {
                    if (edge.Selected)
                    {
                        var halo = theme.Ink;
                        halo.a = 0.65f;
                        Stroke(painter, line, halo, width + 5);
                    }
                    if (edge.Flash > 0) Stroke(painter, line, new Color(0.45f, 1f, 0.55f, 0.55f * edge.Flash), width + 9 * edge.Flash);
                    Stroke(painter, line, colour, width);
                }
                finally
                {
                    line[last] = tip;
                }
                // where it leaves: a dot, just outside the block (not under it); where it arrives: a head
                var leaves = line[1] - line[0];
                painter.fillColor = colour;
                painter.BeginPath();
                painter.Arc(line[0] + (leaves.sqrMagnitude > 0.01f ? leaves.normalized * Mathf.Min(marks.Dot * 0.75f, leaves.magnitude * 0.5f) : Vector2.zero), marks.Dot, 0, 360);
                painter.Fill();
                Chevrons(painter, line, colour, width, marks, words, phase);
                Head(painter, tip, direction, colour, marks);
            }

            private static readonly List<(Vector2 At, Vector2 Direction)> Found = new List<(Vector2, Vector2)>();

            private static void Chevrons(Painter2D painter, Vector2[] line, Color colour, float width, ArrowMarks marks, Rect words, float phase)
            {
                var c = marks.Chevron;
                painter.strokeColor = colour;
                painter.lineWidth = width * 1.4f;
                painter.lineJoin = LineJoin.Miter;
                foreach (var (at, direction) in ChevronsOf(line, marks, words, phase, Found))
                {
                    var side = new Vector2(-direction.y, direction.x) * c;
                    var apex = at + direction * c * 0.55f;
                    var back = at - direction * c * 0.45f;
                    painter.BeginPath();
                    painter.MoveTo(back + side);
                    painter.LineTo(apex);
                    painter.LineTo(back - side);
                    painter.Stroke();
                }
            }

            private static void Stroke(Painter2D painter, Vector2[] line, Color colour, float width)
            {
                painter.strokeColor = colour;
                painter.lineWidth = width;
                painter.lineJoin = LineJoin.Round;
                painter.BeginPath();
                painter.MoveTo(line[0]);
                for (var i = 1; i < line.Length; i++) painter.LineTo(line[i]);
                painter.Stroke();
            }

            // a filled head, a little hollow at the back so it reads as an arrow and not as a block
            private static void Head(Painter2D painter, Vector2 tip, Vector2 direction, Color colour, ArrowMarks marks)
            {
                var side = new Vector2(-direction.y, direction.x) * marks.HalfWidth;
                var back = tip - direction * marks.Head;
                painter.fillColor = colour;
                painter.BeginPath();
                painter.MoveTo(tip);
                painter.LineTo(back + side);
                painter.LineTo(tip - direction * (marks.Head * 0.78f));
                painter.LineTo(back - side);
                painter.ClosePath();
                painter.Fill();
            }
        }
    }
}
