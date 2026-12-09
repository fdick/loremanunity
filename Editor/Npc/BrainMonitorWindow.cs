using System;
using System.Collections.Generic;
using System.Linq;
using Loreman.Npc;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace Loreman.Dialogues.Editor
{
    /// <summary>The pages of the panel beside the graph.</summary>
    internal enum BrainMonitorTab
    {
        Info,
        Memory,
        Events,
        History,
    }

    /// <summary>
    /// The NPC Monitor (Tools → Loreman → NPC Monitor). In Play Mode: the NPCs of the running game with filters, and for the one that is selected (in the list, or by selecting its object)
    /// what it does right now in words, its state machine as a graph drawn the way it is drawn in Loreman (<see cref="BrainGraphView"/>), why it does not go elsewhere, its memory (which can be
    /// edited), events and history; and buttons to send it an event, put it in a state, pause the world, step it, and stop it where a state is entered. Before Play Mode: the NPC Brains of the
    /// open scenes that have something wrong. What it decides and says is in <see cref="BrainMonitorModel"/>, <see cref="BrainWhy"/>, <see cref="BrainNow"/>, <see cref="BrainGraphModel"/> and
    /// <see cref="BrainMonitorSceneModel"/>, which are tested without a window; this class draws them. It reads what the NPC recorded and never works a condition out again.
    /// </summary>
    public sealed class BrainMonitorWindow : EditorWindow
    {
        // how often the selected NPC is looked at again; nothing runs while the window is not shown or the game is not
        private const int PollMs = 200;

        // changes of a scene come in bursts: they are looked at once, a moment later
        private const int ScanDelayMs = 300;

        private const int RecentMoments = 8;
        private const string StylePath = "Packages/com.loreman.unity/Editor/Npc/BrainMonitor.uss";
        private const string AnyProfile = "(any profile)";
        private const string AnyClass = "(any rate)";
        private const string NextChoice = "Next";

        private static readonly NpcTickClass[] Classes = (NpcTickClass[])Enum.GetValues(typeof(NpcTickClass));

        // kept over the domain reload of entering Play Mode
        [SerializeField] private string search = string.Empty;
        [SerializeField] private string profile = string.Empty;
        [SerializeField] private string stateFilter = string.Empty;
        [SerializeField] private int tickClass = -1;
        [SerializeField] private bool filtersOpen;
        [SerializeField] private bool followSelection = true;
        [SerializeField] private bool showAllBrains;
        [SerializeField] private string sceneSearch = string.Empty;
        [SerializeField] private List<string> unfolded = new List<string>();
        [SerializeField] private bool graphView = true;
        [SerializeField] private bool followNow = true;
        [SerializeField] private bool focusView = true;
        [SerializeField] private BrainMonitorTab tab = BrainMonitorTab.Info;
        [SerializeField] private string tray = string.Empty;

        internal Func<bool> Playing = () => EditorApplication.isPlaying;

        /// <summary>Where the places of the states of an NPC come from.</summary>
        internal Func<NpcInstance, IReadOnlyDictionary<long, Vector2>> PlacesOf = NpcLayoutLocator.Find;

        private BrainMonitorModel _model;
        private BrainMonitorSceneModel _scene;
        private List<NpcWorld> _worlds = new List<NpcWorld>();
        private readonly List<BrainMonitorRow> _rows = new List<BrainMonitorRow>();
        private List<BrainMonitorSceneRow> _sceneRows = new List<BrainMonitorSceneRow>();
        private bool _scheduled;
        private bool _scanScheduled;
        private bool _built;
        private NpcBrain _pendingBrain;
        private BrainProgram _choicesFor;
        private IVisualElementScheduledItem _poll;
        private NpcInstance _shown;
        private int _marked = -1;
        private int _pickedShown = -1;
        private int _revealed = -1;
        private BrainMonitorLayout _layout = BrainMonitorLayout.Beside;

        // toolbar
        private DropdownField _worldPicker;
        private Label _worldLabel;
        private ToolbarButton _pause;
        private ToolbarButton _step;
        private Label _pausedChip;
        private ToolbarButton _stops;
        private ToolbarToggle _recordAll;
        private ToolbarToggle _follow;

        // outside Play Mode and empty
        private EmptyState _message;
        private VisualElement _sceneView;
        private VisualElement _sceneList;
        private Label _sceneSummary;

        // the list
        private VisualElement _content;
        private ToolbarSearchField _searchField;
        private Button _filterButton;
        private VisualElement _filters;
        private DropdownField _profileField;
        private DropdownField _classField;
        private TextField _stateField;
        private ListView _list;
        private Label _listSummary;
        private VisualElement _listEmpty;

        // the selected NPC
        private VisualElement _details;
        private EmptyState _nothing;
        private Label _title;
        private Label _classChip;
        private Label _subtitle;
        private Button _selectInScene;
        private VisualElement _now;
        private Label _nowBadge;
        private Label _nowTitle;
        private Label _nowDoing;
        private Label _nowNotes;
        private Button _openSend;
        private Button _openEnter;
        private Button _openMemory;
        private Button _openBreakpoint;
        private VisualElement _sendTray;
        private VisualElement _enterTray;
        private VisualElement _breakpointTray;
        private DropdownField _eventPicker;
        private VisualElement _eventFields;
        private Button _sendButton;
        private DropdownField _statePicker;
        private DropdownField _breakpointPicker;
        private Button _breakpointToggle;
        private Toggle _breakpointOnly;
        private Button _breakpointClear;

        // the graph
        private VisualElement _body;
        private VisualElement _graphArea;
        private BrainGraphView _graphElement;
        private BrainGraphModel _graph;
        private NpcInstance _graphOf;
        private int _graphNames;
        private Label _layoutNote;
        private VisualElement _legend;
        private VisualElement _peek;
        private Label _peekText;
        private Label _recentNone;
        private VisualElement _recentRows;

        // the panel
        private VisualElement _panel;
        private ToolbarToggle _graphTab;
        private ToolbarToggle[] _tabs;
        private ToolbarButton _hideGraph;
        private ScrollView _detailsScroll;
        private VisualElement[] _pages;
        private DropdownField _whyPicker;
        private VisualElement _whyNext;
        private Label _whyTitle;
        private Label _whySummary;
        private VisualElement _transitionRows;
        private Foldout _pathFold;
        private VisualElement _pathRows;
        private Foldout _interruptFold;
        private Foldout _linksFold;
        private VisualElement _linkRows;
        private Foldout _allFold;
        private VisualElement _allRows;

        // more rows than this are no list to read
        private const int ConnectionsListed = 150;
        private VisualElement _interruptRows;
        private VisualElement _statePanel;
        private Label _stateTitle;
        private Label _stateStatus;
        private Label _stateKind;
        private VisualElement _stateReason;
        private Label _stateSummary;
        private Foldout _inheritedFold;
        private VisualElement _inheritedRows;
        private Button _graphBreakpoint;
        private Button _graphEnter;
        private VisualElement _stateRows;
        private VisualElement _stateLinks;
        private Label _inTitle;
        private Label _outTitle;
        private VisualElement _inRows;
        private VisualElement _outRows;
        private VisualElement _memoryRows;
        private Label _memoryNote;
        private Label _eventTitle;
        private VisualElement _eventRows;
        private VisualElement _eventLogRows;
        private Label _historyNote;
        private VisualElement _historyRows;

        private Label _status;
        private VisualElement _report;

        // when the graph was last given what the NPC is; a longer pause than this (the details, a tab in front of the window) and what happened meanwhile is not flashed
        private double _graphLooked = double.NegativeInfinity;
        private const double GraphAwaySeconds = 1;

        [MenuItem("Tools/Loreman/NPC Monitor", false, 1002)]
        public static void Open()
        {
            var window = GetWindow<BrainMonitorWindow>();
            window.minSize = new Vector2(520, 360);
        }

        /// <summary>Opens the monitor on an NPC Brain: in Play Mode its NPC is selected, outside it the object is found in the list of the scene.</summary>
        public static void Open(NpcBrain brain)
        {
            Open();
            var window = GetWindow<BrainMonitorWindow>();
            window.ShowBrain(brain);
        }

        internal BrainMonitorModel Model => _model;

        internal BrainGraphView GraphElement => _graphElement;

        /// <summary>The graph is in view (in a small window it is one of the tabs; hidden, the panel has all the room).</summary>
        internal bool ShowsGraph
        {
            get => graphView;
            set
            {
                graphView = value;
                Refresh();
            }
        }

        internal BrainMonitorTab Tab
        {
            get => tab;
            set
            {
                tab = value;
                if (_layout == BrainMonitorLayout.Tabs) graphView = false;
                Refresh();
            }
        }

        internal BrainMonitorLayout Layout
        {
            get => _layout;
            set
            {
                if (_layout == value) return;
                _layout = value;
                graphView = true; // a window that changed shape begins with the graph
                Refresh();
            }
        }

        internal BrainMonitorSceneModel SceneModel
        {
            get => _scene;
            set => _scene = value;
        }

        private static bool CanScan => !EditorApplication.isPlayingOrWillChangePlaymode;

        // ── lifetime ──

        private void OnEnable()
        {
            titleContent = new GUIContent("NPC Monitor"); // here and not in Open: a window restored from a saved layout keeps the title it was saved with
            _model = new BrainMonitorModel(NameOf, ProfileOf) { Names = BrainNames.Find, Search = search, ProfileFilter = profile, StateFilter = stateFilter, FollowSelection = followSelection };
            _model.TickClassFilter = tickClass >= 0 ? (NpcTickClass?)(NpcTickClass)tickClass : null;
            _model.Changed += ScheduleRefresh;
            _scene = new BrainMonitorSceneModel { ShowAll = showAllBrains, Search = sceneSearch };
            NpcWorldRegistry.Changed += Follow;
            EditorApplication.playModeStateChanged += OnPlayMode;
            Selection.selectionChanged += OnSelection;
            EditorApplication.hierarchyChanged += RequestScan;
            EditorSceneManager.sceneOpened += OnSceneOpened;
            EditorSceneManager.sceneClosed += OnScene;
            EditorSceneManager.sceneSaved += OnScene;
            EditorSceneManager.newSceneCreated += OnSceneCreated;
            PrefabStage.prefabStageOpened += OnPrefabStage;
            PrefabStage.prefabStageClosing += OnPrefabStage;
            Undo.undoRedoPerformed += RequestScan;
            ObjectChangeEvents.changesPublished += OnObjectChanges;
            Follow();
        }

        private void OnDisable()
        {
            NpcWorldRegistry.Changed -= Follow;
            EditorApplication.playModeStateChanged -= OnPlayMode;
            Selection.selectionChanged -= OnSelection;
            EditorApplication.hierarchyChanged -= RequestScan;
            EditorSceneManager.sceneOpened -= OnSceneOpened;
            EditorSceneManager.sceneClosed -= OnScene;
            EditorSceneManager.sceneSaved -= OnScene;
            EditorSceneManager.newSceneCreated -= OnSceneCreated;
            PrefabStage.prefabStageOpened -= OnPrefabStage;
            PrefabStage.prefabStageClosing -= OnPrefabStage;
            Undo.undoRedoPerformed -= RequestScan;
            ObjectChangeEvents.changesPublished -= OnObjectChanges;
            _poll?.Pause();
            if (_model == null) return;
            _model.Changed -= ScheduleRefresh;
            _model.Dispose(); // the NPC that was selected stops recording
        }

        private void OnPlayMode(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.ExitingPlayMode)
            {
                _model.Follow(Array.Empty<NpcWorld>(), null); // lets the world go as it was found
                ForgetGraph();
            }
            if (change == PlayModeStateChange.EnteredEditMode) RequestScan();
            if (change == PlayModeStateChange.EnteredPlayMode || change == PlayModeStateChange.EnteredEditMode) Follow();
        }

        private void OnSceneOpened(Scene scene, OpenSceneMode mode) => RequestScan();

        private void OnScene(Scene scene) => RequestScan();

        private void OnSceneCreated(Scene scene, NewSceneSetup setup, NewSceneMode mode) => RequestScan();

        private void OnPrefabStage(PrefabStage stage) => RequestScan();

        private void OnObjectChanges(ref ObjectChangeEventStream stream) => RequestScan();

        /// <summary>Something of the open scenes may be different: they are looked through again shortly, once however often this is called. Not in Play Mode.</summary>
        internal void RequestScan()
        {
            if (_scene == null) return;
            _scene.Invalidate();
            if (!CanScan || Playing() || _scanScheduled || !_built) return;
            _scanScheduled = true;
            rootVisualElement.schedule.Execute(ScanNow).StartingIn(ScanDelayMs);
        }

        internal void ScanNow()
        {
            _scanScheduled = false;
            if (!CanScan || Playing()) return;
            _scene.Rescan();
            Refresh();
        }

        internal void Follow()
        {
            if (Playing()) _model.Follow(NpcWorldRegistry.All(), NpcWorlds.Default);
            else _model.Follow(Array.Empty<NpcWorld>(), null);
        }

        private void OnSelection()
        {
            if (!Playing() || _model == null) return;
            var brains = Selection.gameObjects.SelectMany(g => g.GetComponents<NpcBrain>());
            _model.FollowUnitySelection(brains, NpcWorldRegistry.All());
        }

        private void ScheduleRefresh()
        {
            if (_scheduled || !_built) return;
            _scheduled = true;
            rootVisualElement.schedule.Execute(() =>
            {
                _scheduled = false;
                Refresh();
            });
        }

        // the names the list shows: the object the NPC lives in, and the NPC of Loreman by its name when its catalog is loaded
        private static string NameOf(NpcInstance instance) => BrainMonitorModel.DefaultName(instance);

        private static string ProfileOf(NpcInstance instance)
        {
            var database = LoremanNpcs.Database;
            if (database != null && database.IsReady && database.TryGet(instance.NpcId, out var definition))
            {
                var name = database.NameOf(definition);
                if (!string.IsNullOrEmpty(name)) return name;
            }
            return instance.Program.Name;
        }

        /// <summary>Shows an NPC Brain: its NPC in Play Mode, its row in the list of the scene outside it.</summary>
        internal void ShowBrain(NpcBrain brain)
        {
            if (brain == null) return;
            if (Playing())
            {
                Follow();
                if (brain.Instance != null) _model.FollowUnitySelection(new[] { brain }, NpcWorldRegistry.All());
                return;
            }
            _pendingBrain = brain;
            _scene.Search = sceneSearch = string.Empty;
            _scene.ShowAll = showAllBrains = true; // the brain may have no problem
            if (_built) ScanNow();
        }

        // ── building ──

        public void CreateGUI()
        {
            var root = rootVisualElement;
            root.Clear();
            _scheduled = false;
            _scanScheduled = false;
            _graph = null;
            _graphOf = null;
            _shown = null;
            _choicesFor = null;
            _marked = -1;
            _pickedShown = -1;
            _revealed = -1;
            _layout = BrainMonitorLayout.Beside;
            _graphLooked = double.NegativeInfinity;

            root.AddToClassList("bm-root");
            var style = AssetDatabase.LoadAssetAtPath<StyleSheet>(StylePath);
            if (style != null && !root.styleSheets.Contains(style)) root.styleSheets.Add(style);
            root.focusable = true;
            root.UnregisterCallback<KeyDownEvent>(OnKey, TrickleDown.TrickleDown);
            root.RegisterCallback<KeyDownEvent>(OnKey, TrickleDown.TrickleDown);

            BuildToolbar(root);
            _message = new EmptyState("message", () => EditorApplication.EnterPlaymode());
            root.Add(_message);
            BuildScene(root);

            _content = new VisualElement { name = "content", style = { flexGrow = 1, flexShrink = 1, minHeight = 0 } };
            var split = new TwoPaneSplitView(0, position.width > 0 && position.width < 760 ? 170 : 220, TwoPaneSplitViewOrientation.Horizontal) { style = { flexGrow = 1 } };
            split.Add(BuildList());
            split.Add(BuildDetails());
            _content.Add(split);
            root.Add(_content);

            _report = Row("bm-report");
            _status = new Label { name = "report", enableRichText = false, style = { whiteSpace = WhiteSpace.Normal, flexGrow = 1, flexShrink = 1 } };
            _report.Add(_status);
            _report.Add(new Button(() => _model.Dismiss()) { text = "✕", tooltip = "Close this message." });
            root.Add(_report);

            _built = true;
            _poll = root.schedule.Execute(Poll).Every(PollMs);
            Follow();
            Refresh();
        }

        private static VisualElement Row(params string[] classes)
        {
            var row = new VisualElement();
            row.AddToClassList("bm-row");
            foreach (var c in classes) row.AddToClassList(c);
            return row;
        }

        private static Label Text(string name, params string[] classes)
        {
            var label = new Label { name = name, enableRichText = false };
            foreach (var c in classes) label.AddToClassList(c);
            return label;
        }

        private static VisualElement Box(string name, params string[] classes)
        {
            var box = new VisualElement { name = name };
            foreach (var c in classes) box.AddToClassList(c);
            return box;
        }

        private static void Icon(Button button, string icon)
        {
            var content = EditorGUIUtility.IconContent(icon);
            if (content != null && content.image is Texture2D texture) button.iconImage = Background.FromTexture2D(texture);
        }

        private void BuildToolbar(VisualElement root)
        {
            var toolbar = new Toolbar { style = { flexShrink = 0 } };
            _worldPicker = new DropdownField { name = "worlds", tooltip = "The world of NPCs that is shown.", style = { flexShrink = 1, minWidth = 80 } };
            _worldPicker.RegisterValueChangedCallback(_ =>
            {
                if (_worldPicker.index >= 0 && _worldPicker.index < _worlds.Count) _model.Choose(_worlds[_worldPicker.index]);
            });
            _worldLabel = new Label { name = "world", style = { flexShrink = 1, alignSelf = Align.Center, marginLeft = 4, marginRight = 6, overflow = Overflow.Hidden, textOverflow = TextOverflow.Ellipsis, whiteSpace = WhiteSpace.NoWrap } };
            _pause = new ToolbarButton(() => _model.TogglePause()) { name = "pause", text = "Pause", tooltip = "Space. Stops the clock of the NPC world: nothing ticks, and the time that passes is not counted, so nothing jumps when it goes on. The rest of the game runs." };
            _step = new ToolbarButton(() => _model.Step()) { name = "step", text = "Step", tooltip = "S. Lets the NPCs that are due think once (one frame), then the world stands still. Pauses the world first if it runs." };
            Icon(_pause, "PauseButton");
            Icon(_step, "StepButton");
            _pausedChip = Text("paused", "bm-chip", "bm-tone-paused", "bm-bold");
            _pausedChip.text = "NPCs PAUSED";
            _pausedChip.style.alignSelf = Align.Center;
            _stops = new ToolbarButton(() => OpenTray("breakpoint", true)) { name = "breakpoints", tooltip = "The breakpoints of this world." };
            _recordAll = new ToolbarToggle { name = "record-all", text = "Record all", tooltip = "Every NPC records why its arrows did or did not fire (NpcWorld.Debug), not only the selected one: the reasons are there the moment you select one. A little slower." };
            _recordAll.RegisterValueChangedCallback(e => _model.RecordAll = e.newValue);
            _follow = new ToolbarToggle { name = "follow", text = "Follow selection", value = followSelection, tooltip = "Selecting an object that has an NPC Brain (in the Hierarchy or the Scene) shows its NPC here." };
            _follow.RegisterValueChangedCallback(e => _model.FollowSelection = followSelection = e.newValue);
            toolbar.Add(_worldPicker);
            toolbar.Add(_worldLabel);
            toolbar.Add(_pause);
            toolbar.Add(_step);
            toolbar.Add(_pausedChip);
            toolbar.Add(new VisualElement { style = { flexGrow = 1 } });
            toolbar.Add(_stops);
            toolbar.Add(_recordAll);
            toolbar.Add(_follow);
            root.Add(toolbar);
        }

        private void Poll()
        {
            if (!Playing() || _model.Current == null) return;
            if (_model.Status(true) == BrainMonitorStatus.Ready || _model.Selected != null) _model.Poll();
            var notice = _model.TakeBreakpointNotice();
            if (notice != null) BreakpointStopped(notice);
        }

        // a breakpoint stopped the world: the editor is told, and the NPC that hit it is shown
        private void BreakpointStopped(string notice)
        {
            Focus();
            ShowNotification(new GUIContent(notice), 4);
            if (_model.Selected?.UserData is NpcBrain brain && brain != null) EditorGUIUtility.PingObject(brain.gameObject);
        }

        private void BuildScene(VisualElement root)
        {
            _sceneView = new VisualElement { name = "scene", style = { flexGrow = 1, flexShrink = 1 } };
            var bar = new Toolbar();
            var find = new ToolbarSearchField { name = "scene-search", tooltip = "Words of the path of the object or of a problem.", style = { flexGrow = 1, flexShrink = 1, width = Length.Auto() } };
            find.SetValueWithoutNotify(sceneSearch);
            Placeholder(find, "Search objects and problems");
            find.RegisterValueChangedCallback(e =>
            {
                _scene.Search = sceneSearch = e.newValue;
                Refresh();
            });
            var all = new ToolbarToggle { name = "scene-all", text = "Show all NPC Brains", value = showAllBrains, tooltip = "Lists the NPC Brains without a problem too." };
            all.RegisterValueChangedCallback(e =>
            {
                _scene.ShowAll = showAllBrains = e.newValue;
                RequestScan();
                ScanNow();
            });
            var refresh = new ToolbarButton(ScanNow) { name = "scene-refresh", text = "Check again" };
            bar.Add(find);
            bar.Add(all);
            bar.Add(refresh);
            _sceneView.Add(bar);
            _sceneSummary = Text("scene-summary", "bm-dim", "bm-line");
            _sceneView.Add(_sceneSummary);
            var scroll = new ScrollView { style = { flexGrow = 1, flexShrink = 1 } };
            _sceneList = new VisualElement { name = "scene-rows" };
            scroll.Add(_sceneList);
            _sceneView.Add(scroll);
            root.Add(_sceneView);
        }

        private static void Placeholder(ToolbarSearchField field, string words)
        {
            var text = field.Q<TextField>();
            if (text == null) return;
            text.textEdition.placeholder = words;
            text.textEdition.hidePlaceholderOnFocus = false;
        }

        private VisualElement BuildList()
        {
            var left = Box("left", "bm-left");
            left.style.minWidth = 150;
            left.style.flexGrow = 1;
            left.style.flexShrink = 1;

            var bar = new Toolbar();
            _searchField = new ToolbarSearchField { name = "search", tooltip = "Words of the name, the id or the profile of an NPC.", style = { flexGrow = 1, flexShrink = 1, width = Length.Auto(), minWidth = 0 } };
            _searchField.SetValueWithoutNotify(search);
            Placeholder(_searchField, "Search NPCs");
            _searchField.RegisterValueChangedCallback(e => _model.Search = search = e.newValue);
            _filterButton = new ToolbarButton(() =>
            {
                filtersOpen = !filtersOpen;
                Refresh();
            }) { name = "filters-toggle", text = "Filters", tooltip = "Narrow the list by profile, update rate or the state the NPC is in." };
            bar.Add(_searchField);
            bar.Add(_filterButton);
            left.Add(bar);

            _filters = Box("filters", "bm-filters");
            _profileField = new DropdownField("Profile") { name = "profile", tooltip = "Only the NPCs of this profile." };
            _profileField.RegisterValueChangedCallback(e => _model.ProfileFilter = profile = e.newValue == AnyProfile ? string.Empty : e.newValue);
            _classField = new DropdownField("Update rate") { name = "tick-class", tooltip = "Only the NPCs with this update rate." };
            _classField.choices = new List<string> { AnyClass }.Concat(Classes.Select(c => c.ToString())).ToList();
            _classField.SetValueWithoutNotify(tickClass >= 0 ? ((NpcTickClass)tickClass).ToString() : AnyClass);
            _classField.RegisterValueChangedCallback(e =>
            {
                var picked = Classes.Cast<NpcTickClass?>().FirstOrDefault(c => c.ToString() == e.newValue);
                _model.TickClassFilter = picked;
                tickClass = picked.HasValue ? (int)picked.Value : -1;
            });
            _stateField = new TextField("In state") { name = "state-filter", tooltip = "A word of the path of the state the NPC is in (“Patrol”, “Sleep”).", value = stateFilter };
            _stateField.RegisterValueChangedCallback(e => _model.StateFilter = stateFilter = e.newValue);
            _filters.Add(_profileField);
            _filters.Add(_classField);
            _filters.Add(_stateField);
            _filters.Add(new Button(ClearFilters) { name = "filters-clear", text = "Clear filters" });
            left.Add(_filters);

            _listSummary = Text("list-summary", "bm-dim", "bm-small", "bm-line");
            left.Add(_listSummary);
            _listEmpty = Box("list-empty", "bm-empty");
            var none = new Label("No NPC matches the search and filters.");
            none.AddToClassList("bm-empty-body");
            _listEmpty.Add(none);
            _listEmpty.Add(new Button(ClearFilters) { text = "Show all NPCs" });
            left.Add(_listEmpty);
            _list = new ListView
            {
                name = "instances",
                fixedItemHeight = 38,
                selectionType = SelectionType.Single,
                showAlternatingRowBackgrounds = AlternatingRowBackground.ContentOnly,
                style = { flexGrow = 1 },
                makeItem = MakeListItem,
                bindItem = BindListItem,
                itemsSource = _rows,
            };
            _list.selectionChanged += picked =>
            {
                var row = picked.OfType<BrainMonitorRow>().FirstOrDefault();
                if (row != null) _model.Select(row.Instance);
            };
            left.Add(_list);
            return left;
        }

        internal void ClearFilters()
        {
            search = profile = stateFilter = string.Empty;
            tickClass = -1;
            _searchField.SetValueWithoutNotify(string.Empty);
            _stateField.SetValueWithoutNotify(string.Empty);
            _model.ClearFilters();
        }

        private static VisualElement MakeListItem()
        {
            var item = Box(null, "bm-item");
            var top = Row();
            top.Add(new Label { name = "name", enableRichText = false, style = { flexGrow = 1, flexShrink = 1, overflow = Overflow.Hidden, textOverflow = TextOverflow.Ellipsis, whiteSpace = WhiteSpace.NoWrap, unityFontStyleAndWeight = FontStyle.Bold } });
            top.Add(Text("class", "bm-chip"));
            item.Add(top);
            var bottom = Row();
            bottom.Add(new Label { name = "state", enableRichText = false, style = { flexGrow = 1, flexShrink = 1, overflow = Overflow.Hidden, textOverflow = TextOverflow.Ellipsis, whiteSpace = WhiteSpace.NoWrap, opacity = 0.75f, fontSize = 11 } });
            bottom.Add(Text("marker", "bm-chip"));
            item.Add(bottom);
            return item;
        }

        private void BindListItem(VisualElement item, int index)
        {
            if (index < 0 || index >= _rows.Count) return;
            var row = _rows[index];
            item.Q<Label>("name").text = row.Name;
            item.Q<Label>("class").text = row.TickClass.ToString();
            item.Q<Label>("state").text = BrainWords.Path(row.State);
            var marker = item.Q<Label>("marker");
            var kind = BrainMonitorRules.MarkerOf(row.Instance);
            marker.text = BrainMonitorRules.Word(kind);
            foreach (var each in (BrainRowMarker[])Enum.GetValues(typeof(BrainRowMarker)))
                marker.EnableInClassList("bm-marker-" + each.ToString().ToLowerInvariant(), each == kind);
            Display(marker, kind != BrainRowMarker.None);
            item.tooltip = row.Name + "\n" + BrainWords.Path(row.State) + "\nprofile " + row.Profile + "\nupdate rate " + row.TickClass
                + (kind == BrainRowMarker.None ? string.Empty : "\n" + BrainMonitorRules.Explain(kind));
        }

        private VisualElement BuildDetails()
        {
            var right = new VisualElement { name = "right", style = { flexGrow = 1, flexShrink = 1, minWidth = 300, minHeight = 0 } };
            _nothing = new EmptyState("nothing", null);
            right.Add(_nothing);
            _details = new VisualElement { name = "details", style = { flexGrow = 1, flexShrink = 1, minHeight = 0 } };
            right.Add(_details);
            _details.RegisterCallback<GeometryChangedEvent>(e =>
            {
                if (e.newRect.width > 0 && e.newRect.height > 0) Layout = BrainMonitorRules.LayoutFor(e.newRect.width, e.newRect.height);
            });

            var head = Row("bm-head");
            _title = Text("title", "bm-title");
            _classChip = Text("class-chip", "bm-chip");
            _subtitle = Text("subtitle", "bm-dim", "bm-small");
            _subtitle.style.marginLeft = 8;
            _subtitle.style.flexShrink = 100;
            _subtitle.style.flexGrow = 1;
            _subtitle.style.overflow = Overflow.Hidden;
            _subtitle.style.textOverflow = TextOverflow.Ellipsis;
            _subtitle.style.whiteSpace = WhiteSpace.NoWrap;
            _selectInScene = new Button(SelectInScene) { name = "select-in-scene", text = "Select in scene", tooltip = "Selects and pings the object of the NPC (its NPC Brain)." };
            head.Add(_title);
            head.Add(_classChip);
            head.Add(_subtitle);
            head.Add(_selectInScene);
            _details.Add(head);

            _now = Box("now", "bm-now");
            var line = Row();
            line.style.flexWrap = Wrap.Wrap;
            _nowBadge = Text("now-badge", "bm-badge");
            _nowTitle = Text("now-title", "bm-now-title");
            _nowDoing = Text("now-doing", "bm-now-doing");
            line.Add(_nowBadge);
            line.Add(_nowTitle);
            line.Add(_nowDoing);
            _now.Add(line);
            _nowNotes = Text("now-notes", "bm-now-notes", "bm-one-line");
            _now.Add(_nowNotes);
            _details.Add(_now);

            BuildActions(_details);

            _body = Box("body", "bm-body");
            _body.Add(BuildGraph());
            _body.Add(BuildPanel());
            _details.Add(_body);
            return right;
        }

        // ── what can be done to the selected NPC ──

        private void BuildActions(VisualElement into)
        {
            var actions = Box("actions", "bm-actions");
            _openSend = new Button(() => OpenTray("send", false)) { name = "open-send", text = "Send event ▾", tooltip = "Make this NPC hear one of the events its brain listens to." };
            _openEnter = new Button(() => OpenTray("enter", false)) { name = "open-enter", text = "Go to state ▾", tooltip = "Put this NPC in any state now." };
            _openMemory = new Button(() => Tab = BrainMonitorTab.Memory) { name = "open-memory", text = "Set a value", tooltip = "The memory of this NPC: type a new value and press Enter." };
            _openBreakpoint = new Button(() => OpenTray("breakpoint", false)) { name = "open-breakpoint", text = "Breakpoint ▾", tooltip = "Pause the NPCs the moment a state is entered." };
            actions.Add(_openSend);
            actions.Add(_openEnter);
            actions.Add(_openMemory);
            actions.Add(_openBreakpoint);
            into.Add(actions);

            _sendTray = Box("tray-send", "bm-tray");
            _eventPicker = new DropdownField("Event") { name = "send-event", tooltip = "An event the brain of this NPC listens to." };
            _eventPicker.RegisterValueChangedCallback(_ => ShowEventFields());
            _eventFields = new VisualElement { name = "event-fields", style = { flexDirection = FlexDirection.Row, flexWrap = Wrap.Wrap } };
            _sendButton = new Button(SendPickedEvent) { name = "send", text = "Send", tooltip = "The NPC hears it at its next tick (a world that is paused: after a step)." };
            _sendTray.Add(_eventPicker);
            _sendTray.Add(_eventFields);
            _sendTray.Add(_sendButton);
            into.Add(_sendTray);

            _enterTray = Box("tray-enter", "bm-tray");
            _statePicker = StatePicker("enter-state", "State", "Leaves what the NPC is doing and enters this state; the states above it that are not active are entered on the way.");
            _enterTray.Add(_statePicker);
            _enterTray.Add(new Button(EnterPickedState) { name = "enter", text = "Go there now" });
            into.Add(_enterTray);

            _breakpointTray = Box("tray-breakpoint", "bm-tray");
            _breakpointPicker = StatePicker("breakpoint-state", "When it enters", "The state to stop at. Clicking a state in the graph picks it too.");
            _breakpointPicker.RegisterValueChangedCallback(e => _model.SelectState(_model.Snapshot?.Program.FindState(e.newValue) ?? -1));
            _breakpointToggle = new Button(TogglePickedBreakpoint) { name = "breakpoint-toggle", text = "Set breakpoint" };
            _breakpointOnly = new Toggle { name = "breakpoint-only", text = "Only this NPC", tooltip = "Stop only when this NPC enters the state, not any NPC that has it.", style = { marginLeft = 6 } };
            _breakpointClear = new Button(() => _model.ClearBreakpoints()) { name = "breakpoint-clear", text = "Clear all", style = { marginLeft = 6 } };
            _breakpointTray.Add(_breakpointPicker);
            _breakpointTray.Add(_breakpointToggle);
            _breakpointTray.Add(_breakpointOnly);
            _breakpointTray.Add(_breakpointClear);
            into.Add(_breakpointTray);
        }

        private static DropdownField StatePicker(string name, string label, string tooltip) =>
            new DropdownField(label) { name = name, tooltip = tooltip, formatListItemCallback = BrainWords.Path, formatSelectedValueCallback = BrainWords.Path };

        private void OpenTray(string which, bool stay)
        {
            tray = tray == which && !stay ? string.Empty : which;
            Refresh();
        }

        private void TogglePickedBreakpoint()
        {
            var program = _model.Snapshot?.Program;
            if (program == null) return;
            if (_model.SelectedState <= 0) _model.SelectState(program.FindState(_breakpointPicker.value));
            _model.ToggleBreakpoint(_breakpointOnly.value);
        }

        // ── the graph ──

        private VisualElement BuildGraph()
        {
            _graphArea = Box("graph-area", "bm-graph-column");

            var bar = new Toolbar { name = "view-bar", style = { flexShrink = 0 } };
            var current = new ToolbarButton(() => _graphElement.FrameCurrent()) { name = "frame-current", text = "Current", tooltip = "F. Bring what the NPC is doing into view." };
            var all = new ToolbarButton(() => _graphElement.FrameAll()) { name = "frame-all", text = "Whole brain", tooltip = "A. The whole brain in view." };
            var follow = new ToolbarToggle { name = "follow-active", text = "Follow", value = followNow, tooltip = "When the NPC goes to a state that is not seen, the graph moves there." };
            follow.RegisterValueChangedCallback(e => _graphElement.FollowActive = followNow = e.newValue);
            var focus = new ToolbarToggle { name = "focus", text = "Focus", value = focusView, tooltip = "Dim what cannot happen now, and show the words of those arrows only that can. Hover any other arrow to read it." };
            focus.RegisterValueChangedCallback(e => _graphElement.Focus = focusView = e.newValue);
            _layoutNote = new Label { name = "layout-note", enableRichText = false, style = { fontSize = 11, opacity = 0.6f, alignSelf = Align.Center, marginLeft = 6, marginRight = 4, overflow = Overflow.Hidden, textOverflow = TextOverflow.Ellipsis, whiteSpace = WhiteSpace.NoWrap, flexShrink = 100, flexGrow = 1, unityTextAlign = TextAnchor.MiddleRight } };
            var help = new ToolbarToggle { name = "legend-toggle", text = "?", tooltip = "What the colours mean, the mouse and the keys." };
            help.RegisterValueChangedCallback(e => Display(_legend, e.newValue));
            bar.Add(current);
            bar.Add(all);
            bar.Add(follow);
            bar.Add(focus);
            bar.Add(_layoutNote);
            bar.Add(help);
            _graphArea.Add(bar);

            var wrap = new VisualElement { style = { flexGrow = 1, flexShrink = 1, minHeight = 0 } };
            _graphElement = new BrainGraphView { FollowActive = followNow, Focus = focusView };
            _graphElement.Picked += PickState;
            _graphElement.PickedTransition += PickArrow;
            _graphElement.PickedNothing += () =>
            {
                _marked = -1;
                _model.SelectState(-1);
            };
            _graphElement.Menu = StateMenu;
            _graphElement.Describe = edge =>
                _model.Selected == null || _graph == null ? string.Empty : BrainGraphModel.Describe(_graph.Program, edge, NpcInspector.Transition(_model.Selected, edge.Transition, _model.Names));
            wrap.Add(_graphElement);

            _legend = BuildLegend();
            wrap.Add(_legend);
            Display(_legend, false);

            _peek = Box("peek", "bm-peek");
            _peekText = Text("peek-text", "bm-wrap");
            _peekText.style.flexGrow = 1;
            _peekText.style.flexShrink = 1;
            _peek.Add(_peekText);
            _peek.Add(new Button(() => Tab = BrainMonitorTab.Info) { text = "Info ›" });
            wrap.Add(_peek);
            _graphArea.Add(wrap);

            var recent = Box("recent", "bm-recent");
            var label = new Label("Recent") { tooltip = "What the NPC did last, the newest first. Click one to see its arrow." };
            label.AddToClassList("bm-dim");
            label.AddToClassList("bm-small");
            recent.Add(label);
            // the strip is there from the start: one that appeared later would move the graph under the eyes
            _recentNone = Text("recent-none", "bm-dim", "bm-small");
            _recentNone.text = "nothing yet: what the NPC does from now on is listed here";
            _recentNone.style.marginLeft = 6;
            recent.Add(_recentNone);
            _recentRows = Row();
            _recentRows.name = "recent-rows";
            recent.Add(_recentRows);
            _graphArea.Add(recent);
            return _graphArea;
        }

        private static VisualElement BuildLegend()
        {
            var legend = Box("legend", "bm-legend");
            void Head(string text)
            {
                var label = new Label(text);
                label.AddToClassList("bm-bold");
                label.style.marginTop = 4;
                legend.Add(label);
            }
            void Key(Color colour, string words)
            {
                var row = Row();
                row.Add(new VisualElement { style = { width = 10, height = 10, marginRight = 5, flexShrink = 0, backgroundColor = colour } });
                var label = new Label(words);
                label.AddToClassList("bm-small");
                label.AddToClassList("bm-wrap");
                label.style.flexShrink = 1;
                row.Add(label);
                legend.Add(row);
            }
            void Line(string words)
            {
                var label = new Label(words);
                label.AddToClassList("bm-small");
                label.AddToClassList("bm-wrap");
                legend.Add(label);
            }
            var theme = BrainGraphTheme.Current;
            Head("States");
            Key(theme.LeafLine, "NOW: what the NPC does (blue frames around it)");
            Key(theme.AsideLine, "Put aside by an interrupt: waits for Resume");
            Key(BrainGraphView.BreakpointColour, "Breakpoint");
            Head("Arrows: which way");
            Line("● where it leaves, ▶ where it arrives; › along a long line point the way. A lit arrow's › move towards its head.");
            Line("“end: success”: when the state ends with success (“end”: however it ends). “on Alarm”: an event. “if …”: a condition.");
            Head("Arrows: what they answered last");
            Color Of(Color c) => c * theme.VerdictShade + new Color(0, 0, 0, 1 - theme.VerdictShade);
            Key(Of(BrainMonitorLook.Taken), "taken");
            Key(Of(BrainMonitorLook.Waiting), "waiting for an event");
            Key(Of(BrainMonitorLook.False), "condition false");
            Key(Of(BrainMonitorLook.Blocked), "blocked: cooldown, used up, protected");
            Key(Of(BrainMonitorLook.Ready), "ready, or holding the state");
            Key(theme.Unjudged, "not checked; faint: its state is not active");
            Head("A picked state");
            Key(theme.In, "arrows into it");
            Key(theme.Out, "arrows out of it; fainter: inherited from the states around it");
            Line("A chip at a state is an “Any time” or “Resume” arrow whose line would be long: point at it or click it to see the line.");
            Line("The words of an arrow are on its own line. “×3”: three transitions from one state to another, drawn as one. A letter: no room for the words; hover it, or look it up under In / Out of its state, or All connections.");
            Line("A small hop is where one line goes over another: they are not joined.");
            Head("Info");
            Line("Nothing picked: what can happen next, in the order it is checked; the first ready one wins. A picked state: what it is, its own In and Out, and when the NPC is not there, why in one line (point at it for more). Arrows it inherits from the states around it are folded under “Also”.");
            Head("Mouse");
            Line("Drag moves, wheel zooms. Click a state or an arrow to ask why. Right click a state: breakpoint, go there. Point at a state or an arrow to light up its arrows and dim the rest.");
            Head("Keys");
            Line("Space pause · S step · F current · A whole brain · Esc close");
            return legend;
        }

        private void PickState(int state)
        {
            _marked = -1;
            if (_layout != BrainMonitorLayout.Tabs) tab = BrainMonitorTab.Info;
            _model.SelectState(state);
        }

        private void PickArrow(int transition)
        {
            _marked = -1;
            if (_layout != BrainMonitorLayout.Tabs) tab = BrainMonitorTab.Info;
            _model.SelectTransition(transition);
        }

        /// <summary>What the right button offers on a state of the graph (the same things the buttons do).</summary>
        internal void StateMenu(int state, DropdownMenu menu)
        {
            if (_model.Selected == null) return;
            PickState(state);
            var has = _model.HasBreakpoint(state);
            menu.AppendAction("Why is it (not) there?", _ => Tab = BrainMonitorTab.Info);
            menu.AppendSeparator();
            menu.AppendAction("Go to state now", _ => _model.EnterState(state));
            menu.AppendAction(has ? "Remove breakpoint" : "Set breakpoint", _ => _model.ToggleBreakpoint(false));
            if (!has) menu.AppendAction("Set breakpoint for this NPC only", _ => _model.ToggleBreakpoint(true));
        }

        private void ForgetGraph()
        {
            _graph = null;
            _graphOf = null;
            _graphElement?.Show(null);
        }

        // the graph is made once for a brain and its places; another NPC of the same one is drawn on the same elements
        private void ShowGraph(NpcSnapshot snap)
        {
            var instance = _model.Selected;
            var another = !ReferenceEquals(instance, _graphOf);
            // something was imported: the names written on the graph may be others
            var renamed = _graphNames != BrainNames.Version;
            if (another || renamed || _graph == null || !ReferenceEquals(_graph.Program, snap.Program))
            {
                var places = PlacesOf?.Invoke(instance);
                if (renamed || _graph == null || !ReferenceEquals(_graph.Program, snap.Program) || !ReferenceEquals(_graph.Places, places))
                    _graph = BrainGraphModel.Build(snap.Program, places, i => NpcInspector.Transition(instance, i, _model.Names)?.Condition, _model.Names);
                else _graph.Reset();
                _graphOf = instance;
                _graphNames = BrainNames.Version;
            }
            _graphElement.Show(_graph);
            Display(_layoutNote, _layout != BrainMonitorLayout.Tabs);
            var stops = _model.Current != null && _model.Current.Breakpoints.Count > 0;
            var now = _graphElement.Clock();
            if (now - _graphLooked > GraphAwaySeconds) _graph.CatchUp();
            _graphLooked = now;
            var arrow = _model.SelectedTransition >= 0 ? _model.SelectedTransition : _marked;
            _graph.Apply(snap, i => NpcInspector.LastVerdict(instance, i), stops ? (Func<int, bool>)_model.HasBreakpoint : null, _model.SelectedState, now, arrow);
            _graphElement.Refresh();
            if (another) _graphElement.RevealActive();
            if (arrow != _revealed)
            {
                _revealed = arrow;
                if (arrow >= 0) _graphElement.Reveal(_graph.EdgeOf(arrow));
            }
            _layoutNote.text = _graph.PlacedLevels == 0 ? "Arranged automatically (no layout from Loreman)" : _graph.ArrangedLevels == 0 ? "Layout from Loreman" : "Layout from Loreman, some levels arranged";
            ShowRecent(snap);
            ShowPeek(snap);
        }

        private void ShowRecent(NpcSnapshot snap)
        {
            var moments = new List<NpcHistoryInfo>(RecentMoments);
            for (var i = snap.History.Count - 1; i >= 0 && moments.Count < RecentMoments; i--) moments.Add(snap.History[i]);
            Display(_recentNone, moments.Count == 0);
            Fill(_recentRows, moments, MakeMomentChip, (chip, h) =>
            {
                var button = (Button)chip;
                button.userData = h;
                var why = BrainWords.Why(h);
                button.text = BrainWords.Moment(h) + (why.Length > 0 ? " · " + why : string.Empty) + "  (" + BrainWords.Ago(snap.WorldTime, h.At) + ")";
                button.tooltip = h.Trigger.Length > 0 ? BrainWords.Moment(h) + "\n" + h.Trigger : BrainWords.Moment(h);
                button.EnableInClassList("bm-on", h.Transition >= 0 && h.Transition == _model.SelectedTransition);
            });
        }

        private VisualElement MakeMomentChip()
        {
            var button = new Button();
            button.clicked += () =>
            {
                if (!(button.userData is NpcHistoryInfo h)) return;
                if (h.Transition >= 0) PickArrow(h.Transition);
                else if (h.To > 0) PickState(h.To);
            };
            return button;
        }

        // in a small window the answer for what was clicked is one line over the graph
        private void ShowPeek(NpcSnapshot snap)
        {
            var picked = _layout == BrainMonitorLayout.Tabs && (_model.SelectedState > 0 || _model.SelectedTransition >= 0);
            Display(_peek, picked);
            if (!picked) return;
            var report = ReportOfPicked(snap);
            var arrow = _model.SelectedTransition >= 0 && report.Rows.Count > 0 ? report.Rows[0] : null;
            _peekText.text = arrow != null ? arrow.Title + "  ·  " + arrow.Word + (arrow.Fact.Length > 0 ? ": " + arrow.Fact : string.Empty)
                : report.Title + (report.Summary.Length > 0 ? "  ·  " + report.Summary : string.Empty);
        }

        // ── the panel ──

        private VisualElement BuildPanel()
        {
            _panel = Box("panel", "bm-panel");
            var bar = new Toolbar { name = "tabs", style = { flexShrink = 0 } };
            _graphTab = new ToolbarToggle { name = "view-graph", text = "Graph", tooltip = "The brain as a graph." };
            _graphTab.RegisterValueChangedCallback(_ => ShowsGraph = true);
            bar.Add(_graphTab);
            var names = new[] { "why", "memory", "events", "history" };
            var tips = new[]
            {
                "Why does it do this, and not something else?",
                "The parameters and variables of this NPC. Values can be changed.",
                "Events that wait to be heard, and what became of the last ones.",
                "What the brain did, the newest first.",
            };
            _tabs = new ToolbarToggle[names.Length];
            for (var i = 0; i < names.Length; i++)
            {
                var which = (BrainMonitorTab)i;
                _tabs[i] = new ToolbarToggle { name = "tab-" + names[i], text = which.ToString(), tooltip = tips[i] };
                _tabs[i].RegisterValueChangedCallback(_ => Tab = which);
                bar.Add(_tabs[i]);
            }
            bar.Add(new VisualElement { style = { flexGrow = 1 } });
            _hideGraph = new ToolbarButton(() => ShowsGraph = !graphView) { name = "view-details" };
            bar.Add(_hideGraph);
            _panel.Add(bar);

            _detailsScroll = new ScrollView { name = "details-scroll", style = { flexGrow = 1, flexShrink = 1 } };
            _detailsScroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            _pages = new[] { BuildWhy(), BuildMemory(), BuildEvents(), BuildHistory() };
            foreach (var page in _pages) _detailsScroll.Add(page);
            _panel.Add(_detailsScroll);
            return _panel;
        }

        private VisualElement BuildWhy()
        {
            var page = Box("why");
            _whyPicker = new DropdownField("Ask about") { name = "why-target", tooltip = "Pick any state to see why the NPC is not in it. Clicking a state in the graph does the same.", formatListItemCallback = BrainWords.Path, formatSelectedValueCallback = BrainWords.Path };
            _whyPicker.labelElement.style.minWidth = 60;
            _whyPicker.RegisterValueChangedCallback(e =>
            {
                _marked = -1;
                var state = e.newValue == NextChoice ? -1 : _model.Snapshot?.Program.FindState(e.newValue) ?? -1;
                _model.SelectState(state);
                if (state > 0) _graphElement.RevealState(_graph?.Node(state));
            });
            page.Add(_whyPicker);

            _whyNext = Box("why-next");
            _whyTitle = Text("why-title", "bm-why-title");
            _whyNext.Add(_whyTitle);
            _whySummary = Text("why-summary", "bm-summary");
            _whyNext.Add(_whySummary);
            _transitionRows = Box("transition-rows");
            _whyNext.Add(_transitionRows);
            _pathRows = Box("path-rows");
            _pathFold = Section("path", _pathRows);
            _interruptRows = Box("interrupt-rows");
            _interruptFold = Section("interrupts", _interruptRows);
            _whyNext.Add(_pathFold);
            _whyNext.Add(_interruptFold);
            _allRows = Box("all-connection-rows");
            _allFold = Section("all-connections", _allRows);
            _allFold.tooltip = "Every arrow of the graph in words. The letter is the one on an arrow that has no room for its words.";
            _allFold.RegisterValueChangedCallback(e =>
            {
                if (e.target == _allFold) Refresh();
            });
            _whyNext.Add(_allFold);
            page.Add(_whyNext);

            _statePanel = Box("state-panel");
            // the head: what the state is and whether the NPC is there; under it what it does, with the small buttons of what can be done with it
            var head = Row("bm-state-head");
            head.name = "state-head";
            _stateTitle = Text("state-title", "bm-why-title");
            head.Add(_stateTitle);
            _stateStatus = Text("state-status", "bm-badge");
            head.Add(_stateStatus);
            _statePanel.Add(head);
            var sub = Row("bm-state-sub");
            sub.name = "state-sub";
            _stateKind = Text("state-kind", "bm-small", "bm-dim", "bm-state-kind");
            sub.Add(_stateKind);
            _graphEnter = new Button(() => _model.EnterState(_model.SelectedState)) { name = "graph-enter", text = "Go there", tooltip = "Leaves what the NPC is doing and enters this state." };
            _graphBreakpoint = new Button(() => _model.ToggleBreakpoint(_breakpointOnly.value)) { name = "graph-breakpoint", text = "Breakpoint" };
            var close = new Button(() =>
            {
                _marked = -1;
                _model.SelectState(-1);
            }) { name = "graph-close", text = "×", tooltip = "Esc. Back to what can happen next." };
            foreach (var button in new[] { _graphEnter, _graphBreakpoint, close })
            {
                button.AddToClassList("bm-mini");
                sub.Add(button);
            }
            _statePanel.Add(sub);
            // only while the NPC is not there: the one thing that stands in the way
            _stateReason = Row("bm-state-reason");
            _stateReason.name = "state-reason";
            _stateSummary = Text("state-summary", "bm-wrap");
            _stateSummary.style.flexShrink = 1;
            _stateReason.Add(_stateSummary);
            _statePanel.Add(_stateReason);

            // what leads in and out, its own arrows only, never folded away
            _stateLinks = Box("state-links", "bm-state-links");
            var theme = BrainGraphTheme.Current;
            _inTitle = LinkHead("links-in", theme.In, "Arrows that lead into the state. The same colour in the graph.");
            _inRows = Box("links-in-rows");
            _stateLinks.Add(_inRows);
            _outTitle = LinkHead("links-out", theme.Out, "Arrows that leave the state. The same colour in the graph.");
            _outRows = Box("links-out-rows");
            _stateLinks.Add(_outRows);
            _statePanel.Add(_stateLinks);
            // what the states around it give it too: one line, folded
            _inheritedRows = Box("inherited-rows");
            _inheritedFold = Section("inherited", _inheritedRows);
            _inheritedFold.tooltip = "Arrows of the states around it that apply here too: “Any time” arrows, the arrows of the groups it is in, and those into a group that begins here.";
            _inheritedFold.style.marginTop = 2;
            _inheritedFold.RegisterValueChangedCallback(e =>
            {
                if (e.target == _inheritedFold) Refresh();
            });
            _statePanel.Add(_inheritedFold);

            // a picked arrow
            _stateRows = Box("state-rows");
            _statePanel.Add(_stateRows);
            _linkRows = Box("connection-rows");
            _linksFold = Section("connections", _linkRows);
            _linksFold.tooltip = "All the arrows that are drawn as the picked line. Click one to ask about it.";
            _linksFold.RegisterValueChangedCallback(e =>
            {
                if (e.target == _linksFold) Refresh();
            });
            _statePanel.Add(_linksFold);
            page.Add(_statePanel);
            return page;
        }

        private Label LinkHead(string key, Color colour, string tooltip)
        {
            var head = Row("bm-links-head");
            head.tooltip = tooltip;
            var swatch = new VisualElement { name = key + "-swatch" };
            swatch.AddToClassList("bm-swatch");
            swatch.style.backgroundColor = colour;
            head.Add(swatch);
            var title = Text(key + "-title", "bm-bold");
            head.Add(title);
            // the rows follow their head
            _stateLinks.Add(head);
            return title;
        }

        private Foldout Section(string key, VisualElement body)
        {
            var fold = new Foldout { name = "section-" + key, value = unfolded.Contains(key), style = { marginTop = 6 } };
            fold.RegisterValueChangedCallback(e =>
            {
                if (e.target != fold) return; // a foldout inside this one
                if (!e.newValue) unfolded.Remove(key);
                else if (!unfolded.Contains(key)) unfolded.Add(key);
            });
            fold.Add(body);
            return fold;
        }

        private VisualElement BuildMemory()
        {
            var page = Box("memory");
            _memoryNote = Text("memory-note", "bm-summary", "bm-dim", "bm-small");
            page.Add(_memoryNote);
            _memoryRows = Box("memory-rows");
            page.Add(_memoryRows);
            return page;
        }

        private VisualElement BuildEvents()
        {
            var page = Box("events");
            _eventTitle = Text("events-title", "bm-section-title");
            page.Add(_eventTitle);
            _eventRows = Box("event-rows");
            page.Add(_eventRows);
            page.Add(new Button(() => OpenTray("send", true)) { name = "events-send", text = "Send an event…", style = { alignSelf = Align.FlexStart, marginLeft = 6, marginTop = 4 } });
            var log = Text(null, "bm-section-title");
            log.text = "What became of events";
            page.Add(log);
            _eventLogRows = Box("event-log-rows");
            page.Add(_eventLogRows);
            return page;
        }

        private VisualElement BuildHistory()
        {
            var page = Box("history");
            _historyNote = Text("history-note", "bm-summary", "bm-dim", "bm-small");
            page.Add(_historyNote);
            _historyRows = Box("history-rows");
            page.Add(_historyRows);
            return page;
        }

        // ── drawing ──

        internal void Refresh()
        {
            if (!_built) return;
            var playing = Playing();
            var status = _model.Status(playing);
            if (status == BrainMonitorStatus.Ready) _model.SelectOnlyNpc();
            ShowToolbar(playing);

            Display(_sceneView, !playing);
            if (!playing) ShowScene();
            ShowMessage(status);

            var ready = status == BrainMonitorStatus.Ready;
            Display(_content, ready);
            if (ready)
            {
                ShowFilters();
                ShowList();
                ShowDetails();
            }
            _status.text = _model.Message;
            _report.EnableInClassList("bm-error", _model.MessageIsError);
            Display(_report, _model.Message.Length > 0 && playing);
        }

        private void ShowToolbar(bool playing)
        {
            _worlds = playing ? NpcWorldRegistry.All() : new List<NpcWorld>();
            var labels = _worlds.Select(w => BrainMonitorModel.Label(w, NpcWorlds.Default).Replace('/', '∕')).ToList();
            var current = _worlds.IndexOf(_model.Current);
            Display(_worldPicker, _worlds.Count > 1);
            Display(_worldLabel, _worlds.Count <= 1);
            _worldLabel.text = current >= 0 ? labels[current] : playing ? "No NPC world" : "Edit mode";
            if (!Same(_worldPicker.choices, labels)) _worldPicker.choices = labels;
            _worldPicker.SetValueWithoutNotify(current >= 0 ? labels[current] : string.Empty);
            var has = playing && _model.Current != null;
            _pause.SetEnabled(has);
            _step.SetEnabled(has);
            _recordAll.SetEnabled(has);
            _follow.SetEnabled(playing);
            var paused = has && _model.IsPaused;
            if (_pause.text != (paused ? "Resume" : "Pause"))
            {
                _pause.text = paused ? "Resume" : "Pause";
                Icon(_pause, paused ? "PlayButton" : "PauseButton");
            }
            Display(_pausedChip, paused);
            Display(_stops, has && _model.Breakpoints > 0);
            _stops.text = "● " + _model.Breakpoints + (_model.Breakpoints == 1 ? " breakpoint" : " breakpoints");
            _recordAll.SetValueWithoutNotify(has && _model.RecordAll);
        }

        private void ShowMessage(BrainMonitorStatus status)
        {
            if (status == BrainMonitorStatus.Ready)
            {
                _message.Set(null);
                return;
            }
            _message.Set(status == BrainMonitorStatus.NotPlaying ? BrainMonitorEmpty.NotPlaying(_scene.BrainCount, _scene.ProblemCount) : BrainMonitorEmpty.For(status, false));
        }

        private void ShowScene()
        {
            if (!_scene.IsCurrent && CanScan) _scene.Rescan();
            _sceneRows = _scene.Rows();
            var focused = _pendingBrain;
            _sceneSummary.text = _scene.BrainCount + " NPC Brain(s) in the open scene(s), " + _scene.ProblemCount + " problem(s)" + (_scene.ShowAll ? string.Empty : ". Only those with a problem are listed.");
            Fill(_sceneList, _sceneRows, MakeSceneRow, BindSceneRow);
            if (focused == null) return;
            _pendingBrain = null;
            var at = _sceneRows.FindIndex(r => r.Component == focused);
            if (at >= 0 && at < _sceneList.childCount) _sceneList[at].style.backgroundColor = new Color(0.3f, 0.5f, 0.9f, 0.3f); // the brain the person came from
        }

        private VisualElement MakeSceneRow()
        {
            var row = Box(null, "bm-card");
            var top = Row();
            top.Add(Text("severity", "bm-badge"));
            top[0].style.width = 62;
            top.Add(new Label { name = "path", enableRichText = false, style = { flexGrow = 1, flexShrink = 1, unityFontStyleAndWeight = FontStyle.Bold } });
            top.Add(Text("kind", "bm-dim", "bm-small"));
            row.Add(top);
            row.Add(new Label { name = "problems", enableRichText = false, style = { whiteSpace = WhiteSpace.Normal, marginLeft = 68, fontSize = 11 } });
            row.tooltip = "Click to select the object.";
            row.RegisterCallback<ClickEvent>(_ =>
            {
                if (row.userData is BrainMonitorSceneRow item) SelectObject(item.Component);
            });
            return row;
        }

        private static void BindSceneRow(VisualElement row, BrainMonitorSceneRow item)
        {
            row.userData = item;
            row.style.backgroundColor = new StyleColor(StyleKeyword.Null);
            var badge = row.Q<Label>("severity");
            badge.text = item.Problems.Count == 0 ? "ok" : item.Worst.ToString().ToLowerInvariant();
            var tone = item.Problems.Count == 0 ? BrainTone.Taken : item.Worst == NpcProblemSeverity.Error ? BrainTone.Blocked : item.Worst == NpcProblemSeverity.Warning ? BrainTone.False : BrainTone.Ready;
            SetTone(badge, tone);
            row.Q<Label>("path").text = item.Path;
            row.Q<Label>("kind").text = item.IsBrain ? "NPC Brain" : "NPC Marker";
            var problems = row.Q<Label>("problems");
            problems.text = string.Join("\n", item.Problems.Select(p => p.Message));
            Display(problems, item.Problems.Count > 0);
        }

        private static void SetTone(VisualElement element, BrainTone tone)
        {
            foreach (var each in (BrainTone[])Enum.GetValues(typeof(BrainTone)))
                element.EnableInClassList("bm-tone-" + each.ToString().ToLowerInvariant(), each == tone);
        }

        internal void SelectObject(Component component)
        {
            if (component == null)
            {
                ShowNotification(new GUIContent("That object is gone: the scene is looked through again."));
                RequestScan();
                return;
            }
            Selection.activeGameObject = component.gameObject;
            EditorGUIUtility.PingObject(component.gameObject);
        }

        private void ShowFilters()
        {
            var profiles = new List<string> { AnyProfile };
            profiles.AddRange(_model.Profiles());
            if (!Same(_profileField.choices, profiles)) _profileField.choices = profiles;
            _profileField.SetValueWithoutNotify(_model.ProfileFilter.Length == 0 ? AnyProfile : _model.ProfileFilter);
            _classField.SetValueWithoutNotify(_model.TickClassFilter.HasValue ? _model.TickClassFilter.Value.ToString() : AnyClass);
            Display(_filters, filtersOpen);
            _filterButton.text = _model.ActiveFilters > 0 ? "Filters (" + _model.ActiveFilters + ")" : "Filters";
            _filterButton.EnableInClassList("bm-on", filtersOpen || _model.ActiveFilters > 0);
        }

        private void ShowList()
        {
            _rows.Clear();
            _rows.AddRange(_model.Rows());
            var total = _model.Current == null ? 0 : _model.Current.Instances.Count(i => !i.IsRemoved);
            _listSummary.text = _model.IsFiltering ? _rows.Count + " of " + total + " NPC(s)" : total + " NPC(s)";
            Display(_listEmpty, _rows.Count == 0 && _model.IsFiltering);
            _list.RefreshItems();
            var at = _model.Selected == null ? -1 : _rows.FindIndex(r => ReferenceEquals(r.Instance, _model.Selected));
            if (at >= 0) _list.SetSelectionWithoutNotify(new[] { at });
            else _list.ClearSelection();
        }

        private void ShowDetails()
        {
            var snap = _model.Snapshot;
            if (snap == null) _nothing.Set(BrainMonitorEmpty.For(BrainMonitorStatus.Ready, _model.SelectionLost));
            else _nothing.Set(null);
            Display(_details, snap != null);
            if (snap == null)
            {
                _shown = null;
                return;
            }
            if (!ReferenceEquals(_shown, _model.Selected))
            {
                _shown = _model.Selected;
                _marked = -1;
                _revealed = -1;
                _detailsScroll.scrollOffset = Vector2.zero;
            }

            ShowHead(snap);
            ShowActions(snap);
            ShowLayout(snap);
            // only what is seen is filled
            if (graphView) ShowGraph(snap);
            else _graphLooked = double.NegativeInfinity;
            if (_layout == BrainMonitorLayout.Tabs && graphView) return;
            switch (tab)
            {
                case BrainMonitorTab.Info: ShowWhy(snap); break;
                case BrainMonitorTab.Memory: ShowMemory(snap); break;
                case BrainMonitorTab.Events: ShowEvents(snap); break;
                case BrainMonitorTab.History: ShowHistory(snap); break;
            }
        }

        private void ShowHead(NpcSnapshot snap)
        {
            var instance = _model.Selected;
            _title.text = BrainMonitorModel.DefaultName(instance);
            _classChip.text = snap.TickClass.ToString();
            _classChip.tooltip = "Update rate\n" + TickOf(snap);
            var parts = new List<string> { "brain " + snap.ProgramName, "id " + snap.InstanceId };
            _subtitle.text = string.Join("  ·  ", parts);
            _subtitle.tooltip = _subtitle.text + "\n" + TickOf(snap);
            _selectInScene.SetEnabled(instance.UserData is NpcBrain);
            _selectInScene.tooltip = instance.UserData is NpcBrain ? "Selects and pings the object of the NPC (its NPC Brain)." : "This NPC has no object in the scene (it lives only in the world).";

            var now = BrainNow.Of(snap);
            _nowBadge.text = now.Badge.ToUpperInvariant();
            SetTone(_nowBadge, now.Tone == BrainNowTone.Running ? BrainTone.Ready : now.Tone == BrainNowTone.Waiting ? BrainTone.Waiting : now.Tone == BrainNowTone.Trouble ? BrainTone.Blocked : BrainTone.False);
            _nowTitle.text = now.Title;
            _nowDoing.text = now.Doing;
            _nowNotes.text = string.Join("  ·  ", now.Notes);
            _nowNotes.tooltip = string.Join("\n", now.Details);
            Display(_nowNotes, now.Notes.Count > 0);
            foreach (var each in (BrainNowTone[])Enum.GetValues(typeof(BrainNowTone)))
                _now.EnableInClassList("bm-now-" + each.ToString().ToLowerInvariant(), each == now.Tone);
        }

        private static string TickOf(NpcSnapshot snap)
        {
            var next = snap.Scheduled ? "next tick in " + BrainMonitorLook.Seconds(Math.Max(0, snap.NextTickAt - snap.WorldTime))
                : snap.TickClass == NpcTickClass.Asleep ? "asleep: waits for an event" : "no tick planned";
            return next + (snap.TickCount == 0 ? ", never ticked" : ", last tick " + BrainMonitorLook.Seconds(snap.WorldTime - snap.LastTickAt) + " ago (" + snap.TickCount + " ticks)");
        }

        private void ShowActions(NpcSnapshot snap)
        {
            var program = snap.Program;
            if (!ReferenceEquals(program, _choicesFor))
            {
                _choicesFor = program;
                _eventPicker.choices = program.EventTypes.Select(e => e.Name).ToList();
                _eventPicker.SetValueWithoutNotify(_eventPicker.choices.FirstOrDefault() ?? string.Empty);
                ShowEventFields();
                var states = new List<string>();
                for (var i = 1; i < program.StateCount; i++) states.Add(program.State(i).Path);
                _statePicker.choices = states;
                _statePicker.SetValueWithoutNotify(states.FirstOrDefault() ?? string.Empty);
                _breakpointPicker.choices = states;
                _breakpointPicker.SetValueWithoutNotify(states.FirstOrDefault() ?? string.Empty);
                _whyPicker.choices = new List<string> { NextChoice }.Concat(states).ToList();
                _pickedShown = -1;
            }
            var events = program.EventTypes.Count > 0;
            _openSend.SetEnabled(events);
            _openSend.tooltip = events ? "Make this NPC hear one of the events its brain listens to." : "This brain listens to no events.";
            _openMemory.SetEnabled(snap.Variables.Count > 0);

            var picked = _model.SelectedState;
            var has = picked > 0 && picked < program.StateCount;
            // a state that was clicked is also the one the other boxes offer
            if (picked != _pickedShown && has)
            {
                _statePicker.SetValueWithoutNotify(program.State(picked).Path);
                _breakpointPicker.SetValueWithoutNotify(program.State(picked).Path);
            }
            _pickedShown = picked;
            var target = has ? picked : program.FindState(_breakpointPicker.value);
            _breakpointToggle.text = target > 0 && _model.HasBreakpoint(target) ? "Remove breakpoint" : "Set breakpoint";
            _breakpointToggle.SetEnabled(target > 0);
            _breakpointClear.text = "Clear all (" + _model.Breakpoints + ")";
            _breakpointClear.SetEnabled(_model.Breakpoints > 0);

            Display(_sendTray, tray == "send" && events);
            Display(_enterTray, tray == "enter");
            Display(_breakpointTray, tray == "breakpoint");
            _openSend.EnableInClassList("bm-on", tray == "send");
            _openEnter.EnableInClassList("bm-on", tray == "enter");
            _openBreakpoint.EnableInClassList("bm-on", tray == "breakpoint");
        }

        private void ShowLayout(NpcSnapshot snap)
        {
            var tabs = _layout == BrainMonitorLayout.Tabs;
            var panelOnly = !graphView;
            var contents = !tabs || panelOnly;
            _body.style.flexDirection = _layout == BrainMonitorLayout.Beside ? FlexDirection.Row : tabs ? FlexDirection.ColumnReverse : FlexDirection.Column;
            Display(_graphArea, graphView);
            Display(_detailsScroll, contents);
            _panel.style.flexGrow = panelOnly ? 1 : 0;
            var beside = _layout == BrainMonitorLayout.Beside && !panelOnly;
            var below = _layout == BrainMonitorLayout.Below && !panelOnly;
            var width = _details.layout.width;
            _panel.style.width = beside ? BrainMonitorRules.PanelWidth(width) : new StyleLength(StyleKeyword.Auto);
            _panel.style.flexShrink = beside ? 0 : 1;
            _panel.style.height = below ? Length.Percent(45) : new StyleLength(StyleKeyword.Auto);
            _panel.style.borderLeftWidth = beside ? 1 : 0;
            _panel.style.borderTopWidth = below ? 1 : 0;

            Display(_graphTab, tabs);
            _graphTab.SetValueWithoutNotify(graphView);
            for (var i = 0; i < _tabs.Length; i++)
            {
                _tabs[i].SetValueWithoutNotify(contents && (int)tab == i);
                Display(_pages[i], (int)tab == i);
            }
            _tabs[(int)BrainMonitorTab.Memory].text = "Memory " + snap.Variables.Count;
            _tabs[(int)BrainMonitorTab.Events].text = snap.Events.Count > 0 ? "Events " + snap.Events.Count : "Events";
            Display(_hideGraph, !tabs);
            _hideGraph.text = graphView ? "Hide graph" : "Show graph";
        }

        // ── why ──

        private BrainWhyReport ReportOfPicked(NpcSnapshot snap)
        {
            var instance = _model.Selected;
            Func<int, NpcTransitionInfo> info = i => NpcInspector.Transition(instance, i, _model.Names);
            return _model.SelectedTransition >= 0 ? BrainWhy.ForArrow(snap, _model.SelectedTransition, info) : BrainWhy.Target(snap, _model.SelectedState, info);
        }

        private void ShowWhy(NpcSnapshot snap)
        {
            var state = _model.SelectedState;
            var picked = (state > 0 && state < snap.Program.StateCount) || _model.SelectedTransition >= 0;
            _whyPicker.SetValueWithoutNotify(state > 0 && state < snap.Program.StateCount ? snap.Program.State(state).Path : NextChoice);
            Display(_whyNext, !picked);
            Display(_statePanel, picked);
            if (picked)
            {
                var isState = state > 0 && state < snap.Program.StateCount;
                var arrow = _model.SelectedTransition >= 0;
                Display(_graphEnter, isState);
                Display(_graphBreakpoint, isState);
                var stops = isState && _model.HasBreakpoint(state);
                _graphBreakpoint.text = stops ? "● Breakpoint" : "Breakpoint";
                _graphBreakpoint.tooltip = stops ? "Remove the breakpoint." : "Set a breakpoint: pause the NPCs the moment this state is entered.";
                _graphBreakpoint.EnableInClassList("bm-on", stops);
                Display(_stateKind, !arrow && isState);
                Display(_stateLinks, !arrow && isState);
                var graph = _graph != null && ReferenceEquals(_graph.Program, snap.Program) ? _graph : null;
                if (arrow)
                {
                    // an arrow: what it answers, and what else is drawn as its line
                    var report = ReportOfPicked(snap);
                    _stateTitle.text = report.Title;
                    _stateTitle.tooltip = report.Detail;
                    Display(_stateStatus, false);
                    Display(_stateReason, false);
                    Display(_inheritedFold, false);
                    Display(_stateRows, true);
                    Fill(_stateRows, report.Rows, MakeWhyRow, BindWhyRow);
                    ShowConnections(_linksFold, _linkRows, "Drawn as this line", graph?.EdgeOf(_model.SelectedTransition)?.Link.Edges);
                    return;
                }
                Display(_stateRows, false);
                Display(_linksFold, false);
                var instance = _model.Selected;
                var stateHead = BrainWhy.Head(snap, state, i => NpcInspector.Transition(instance, i, _model.Names), _model.Names);
                _stateTitle.text = stateHead.Title;
                _stateTitle.tooltip = snap.Program.State(state).Path;
                _stateStatus.text = stateHead.Status;
                SetTone(_stateStatus, stateHead.Tone);
                Display(_stateStatus, stateHead.Status.Length > 0);
                _stateKind.text = stateHead.Kind;
                _stateKind.tooltip = stateHead.KindDetail;
                _stateSummary.text = stateHead.Reason;
                _stateReason.tooltip = stateHead.ReasonDetail;
                Display(_stateReason, stateHead.Reason.Length > 0);
                ShowStateLinks(snap, state);
                return;
            }

            var next = BrainWhy.Next(snap);
            _whyTitle.text = next.Title;
            _whyTitle.tooltip = next.Detail;
            Display(_whyTitle, next.Title.Length > 0);
            ShowLine(_whySummary, next);
            Fill(_transitionRows, next.Rows, MakeWhyRow, BindWhyRow);
            _pathFold.text = "Active states (" + snap.Frames.Count + (snap.Leaves.Count > 1 ? ", " + snap.Leaves.Count + " branches" : string.Empty) + ")";
            Fill(_pathRows, snap.Frames, MakePathRow, BindPathRow);
            _interruptFold.text = "Put aside (" + snap.InterruptDepth + "/" + NpcLimits.InterruptStack + ")";
            Display(_interruptFold, snap.InterruptDepth > 0);
            Fill(_interruptRows, snap.Interrupts, MakeInterruptRow, BindInterruptRow);
            ShowConnections(_allFold, _allRows, "All connections", _graph != null && ReferenceEquals(_graph.Program, snap.Program) ? _graph.Edges : null);
        }

        // the one short line under a heading, when there is one
        private static void ShowLine(Label line, BrainWhyReport report)
        {
            line.text = report.Summary;
            line.tooltip = report.Detail;
            Display(line, report.Summary.Length > 0);
        }

        // ── in and out of the picked state ──

        private void ShowStateLinks(NpcSnapshot snap, int state)
        {
            var instance = _model.Selected;
            var sections = BrainWhy.Sections(snap, state, i => NpcInspector.Transition(instance, i, _model.Names));
            _inTitle.text = "In (" + sections.InCount + ")";
            _outTitle.text = "Out (" + sections.OutCount + ")";
            Fill(_inRows, Listed(sections.In), MakeLinkRow, BindLinkRow);
            Fill(_outRows, Listed(sections.Out), MakeLinkRow, BindLinkRow);
            Display(_inheritedFold, sections.InheritedCount > 0);
            _inheritedFold.text = "Also: " + sections.InheritedCount + " inherited";
            // made only when unfolded
            Fill(_inheritedRows, _inheritedFold.value ? Listed(sections.Inherited) : new List<BrainLinkRow>(), MakeLinkRow, BindLinkRow);
        }

        private static IReadOnlyList<BrainLinkRow> Listed(List<BrainLinkRow> rows)
        {
            if (rows.Count <= ConnectionsListed) return rows;
            var listed = rows.GetRange(0, ConnectionsListed);
            listed.Add(new BrainLinkRow { Heading = "… " + (rows.Count - ConnectionsListed) + " more" });
            return listed;
        }

        private VisualElement MakeLinkRow()
        {
            var row = new VisualElement();
            row.Add(Text("heading", "bm-link-heading"));
            var line = Row("bm-link", "bm-connection", "bm-link-line");
            line.name = "line";
            line.Add(Text("letter", "bm-chip"));
            var words = Box("link-words", "bm-arrow-words");
            words.Add(Text("target", "bm-wrap"));
            words.Add(Text("trigger", "bm-wrap", "bm-fact"));
            line.Add(words);
            line.Add(Text("verdict", "bm-badge"));
            var jump = new Button(() =>
            {
                if (row.userData is BrainLinkRow item) Walk(item.Jump);
            }) { name = "jump", text = "›" };
            jump.AddToClassList("bm-jump");
            line.Add(jump);
            line.RegisterCallback<ClickEvent>(e =>
            {
                if (e.target != jump && row.userData is BrainLinkRow item) PressLink(item, e.clickCount);
            });
            line.RegisterCallback<PointerEnterEvent>(_ =>
            {
                if (row.userData is BrainLinkRow item && item.Transition >= 0) _graphElement.Hover(_graph?.EdgeOf(item.Transition));
            });
            line.RegisterCallback<PointerLeaveEvent>(_ => _graphElement.Hover(null));
            row.Add(line);
            return row;
        }

        private void BindLinkRow(VisualElement row, BrainLinkRow item)
        {
            row.userData = item;
            var arrow = item.Heading.Length == 0;
            var heading = row.Q<Label>("heading");
            heading.text = item.Heading;
            Display(heading, !arrow);
            var line = row.Q("line");
            Display(line, arrow);
            row.EnableInClassList("bm-inherited", item.Inherited);
            line.EnableInClassList("bm-picked", arrow && item.Transition == _marked);
            if (!arrow)
            {
                row.tooltip = item.Detail;
                return;
            }
            var link = _graph?.EdgeOf(item.Transition)?.Link;
            var letter = row.Q<Label>("letter");
            letter.text = link != null && link.Badge ? link.Letter : string.Empty;
            Display(letter, letter.text.Length > 0);
            row.Q<Label>("target").text = item.Title;
            row.Q<Label>("trigger").text = item.Trigger;
            var badge = row.Q<Label>("verdict");
            badge.text = item.Word;
            SetTone(badge, item.Tone);
            Display(badge, item.Word.Length > 0);
            var jump = row.Q<Button>("jump");
            jump.tooltip = item.Jump > 0 ? "Go to " + item.JumpName + " (look at it; the NPC is not moved)." : string.Empty;
            // kept in its place when there is nowhere to go, so the badges stay in a column
            jump.style.visibility = item.Jump > 0 ? Visibility.Visible : Visibility.Hidden;
            row.tooltip = item.Detail + "\nClick: light it up in the graph." + (item.Jump > 0 ? " Double click: look at " + item.JumpName + "." : string.Empty);
        }

        /// <summary>A click on a row of “In” or “Out” lights its arrow (again: not); a double click walks to the state at its other end.</summary>
        internal void PressLink(BrainLinkRow item, int clicks)
        {
            if (item.Transition < 0) return;
            if (clicks > 1 && item.Jump > 0)
            {
                Walk(item.Jump);
                return;
            }
            _marked = clicks == 1 && _marked == item.Transition ? -1 : item.Transition;
            Refresh();
        }

        private void Walk(int state)
        {
            if (state <= 0) return;
            _detailsScroll.scrollOffset = Vector2.zero;
            _graphElement.Hover(null);
            PickState(state);
            Refresh();
            _graphElement.RevealState(_graph?.Node(state));
        }

        // ── the connections ──

        private void ShowConnections(Foldout fold, VisualElement rows, string title, IReadOnlyList<BrainGraphEdge> edges)
        {
            Display(fold, edges != null && edges.Count > 0);
            if (edges == null) return;
            fold.text = title + " (" + edges.Count + ")";
            var list = new List<BrainConnectionRow>();
            var program = _model.Snapshot.Program;
            for (var i = 0; fold.value && i < edges.Count && i < ConnectionsListed; i++)
                list.Add(BrainWhy.Connection(program, edges[i], NpcInspector.Transition(_model.Selected, edges[i].Transition, _model.Names)));
            if (fold.value && edges.Count > ConnectionsListed) list.Add(new BrainConnectionRow { Transition = -1, Text = "… " + (edges.Count - ConnectionsListed) + " more" });
            Fill(rows, list, MakeConnectionRow, BindConnectionRow);
        }

        private VisualElement MakeConnectionRow()
        {
            var row = Row("bm-line", "bm-link", "bm-connection");
            row.Add(Text("badge", "bm-badge"));
            var text = Text("words", "bm-small", "bm-one-line");
            text.style.flexShrink = 1;
            row.Add(text);
            row.RegisterCallback<ClickEvent>(_ =>
            {
                if (!(row.userData is BrainConnectionRow item) || item.Transition < 0) return;
                if (_model.SelectedTransition >= 0) PickArrow(item.Transition);
                else _marked = _marked == item.Transition ? -1 : item.Transition;
                Refresh();
            });
            row.RegisterCallback<PointerEnterEvent>(_ =>
            {
                if (row.userData is BrainConnectionRow item && item.Transition >= 0) _graphElement.Hover(_graph?.EdgeOf(item.Transition));
            });
            row.RegisterCallback<PointerLeaveEvent>(_ => _graphElement.Hover(null));
            return row;
        }

        private void BindConnectionRow(VisualElement row, BrainConnectionRow item)
        {
            row.userData = item;
            var badge = row.Q<Label>("badge");
            badge.text = item.Badge;
            Display(badge, item.Badge.Length > 0);
            row.Q<Label>("words").text = item.Text;
            row.EnableInClassList("bm-picked", item.Transition >= 0 && item.Transition == (_model.SelectedTransition >= 0 ? _model.SelectedTransition : _marked));
            row.tooltip = item.Transition < 0 ? "Pick a state to see its own." : item.Text + "\nClick: light it up in the graph.";
        }

        private VisualElement MakeWhyRow()
        {
            var row = new VisualElement();
            var header = Text("header", "bm-card-header");
            row.Add(header);
            var top = Row("bm-arrow");
            top.name = "top";
            top.Add(Text("verdict", "bm-badge"));
            // the fact follows the arrow, and goes under it where there is no room
            var words = Box("arrow-words", "bm-arrow-words");
            words.Add(Text("target", "bm-bold", "bm-wrap"));
            words.Add(Text("fact", "bm-wrap", "bm-fact"));
            top.Add(words);
            row.Add(top);
            row.RegisterCallback<ClickEvent>(_ =>
            {
                if (!(row.userData is BrainWhyRow item) || item.IsHeader) return;
                _marked = _marked == item.Transition ? -1 : item.Transition;
                Refresh();
            });
            return row;
        }

        private void BindWhyRow(VisualElement row, BrainWhyRow item)
        {
            row.userData = item;
            var header = row.Q<Label>("header");
            Display(header, item.IsHeader);
            Display(row.Q("top"), !item.IsHeader);
            row.EnableInClassList("bm-card", !item.IsHeader);
            row.EnableInClassList("bm-picked", !item.IsHeader && item.Transition == _marked);
            row.tooltip = item.IsHeader ? item.Detail : item.Detail + "\nClick: light it up in the graph.";
            if (item.IsHeader)
            {
                header.text = item.Title;
                return;
            }
            var badge = row.Q<Label>("verdict");
            badge.text = item.Word;
            SetTone(badge, item.Tone);
            row.Q<Label>("target").text = item.Title;
            var fact = row.Q<Label>("fact");
            fact.text = item.Fact;
            Display(fact, item.Fact.Length > 0);
        }

        private VisualElement MakePathRow()
        {
            var row = Row("bm-line", "bm-link");
            row.style.flexWrap = Wrap.Wrap;
            row.Add(new Label { name = "name", enableRichText = false, style = { unityFontStyleAndWeight = FontStyle.Bold, marginRight = 6 } });
            row.Add(Text("status", "bm-badge"));
            row.Add(Text("info", "bm-dim", "bm-small"));
            row.RegisterCallback<ClickEvent>(_ =>
            {
                if (row.userData is NpcFrameInfo frame) PickState(frame.State);
            });
            return row;
        }

        private void BindPathRow(VisualElement row, NpcFrameInfo frame)
        {
            row.userData = frame;
            row.style.paddingLeft = 6 + Math.Max(0, frame.Depth) * 12;
            var stop = _model.HasBreakpoint(frame.State) ? "● " : string.Empty;
            row.Q<Label>("name").text = stop + (frame.IsBranch ? (frame.IsMainBranch ? "[main] " : "[side] ") : string.Empty) + frame.Name;
            var badge = row.Q<Label>("status");
            badge.text = BrainMonitorLook.Word(frame.Status);
            SetTone(badge, frame.Status == NpcFrameStatus.Running ? BrainTone.Ready : frame.Status == NpcFrameStatus.Waiting ? BrainTone.Waiting : frame.Status == NpcFrameStatus.Succeeded ? BrainTone.Taken : BrainTone.Blocked);
            var info = new List<string> { frame.Kind.ToString().ToLowerInvariant() };
            var program = _model.Snapshot.Program;
            if (frame.Action.Length > 0) info.Add(BrainWords.Action(program, frame.State, _model.Names) + (frame.ActionClass.Length > 0 ? " (" + frame.ActionClass + ")" : string.Empty));
            if (frame.Outcome.Length > 0) info.Add("→ " + frame.Outcome);
            info.Add(BrainMonitorLook.Seconds(frame.TimeInState));
            if (frame.Uninterruptible) info.Add(frame.Protects ? "uninterruptible: holds back" : "uninterruptible");
            row.Q<Label>("info").text = string.Join("  ·  ", info);
            var arguments = BrainWords.Arguments(program, frame.State, _model.Names);
            row.tooltip = frame.Path + (arguments.Length > 0 ? "\n" + arguments : string.Empty) + "\nClick to see the ways out of it.";
        }

        private static VisualElement MakeInterruptRow()
        {
            var row = Box(null, "bm-line");
            row.Add(Text("head", "bm-bold", "bm-wrap"));
            row.Add(Text("aside", "bm-wrap", "bm-small"));
            return row;
        }

        private static void BindInterruptRow(VisualElement row, NpcInterruptInfo item)
        {
            row.Q<Label>("head").text = "#" + item.Depth + "  " + BrainWords.Path(item.LevelName) + " interrupted by " + (item.Handler.Length > 0 ? BrainWords.Path(item.Handler) : "?") + "  (" + BrainMonitorLook.Seconds(item.Age) + " ago)";
            var leaves = new List<string>();
            Leaves(item.Suspended, leaves);
            row.Q<Label>("aside").text = "returns on Resume: " + string.Join("  |  ", leaves);
        }

        private static void Leaves(NpcFrameInfo frame, List<string> into)
        {
            if (frame == null) return;
            if (frame.Children.Count == 0) into.Add(BrainWords.Path(frame.Path) + " (" + BrainMonitorLook.Seconds(frame.TimeInState) + ")");
            foreach (var child in frame.Children) Leaves(child, into);
        }

        // ── events and history ──

        private void ShowEvents(NpcSnapshot snap)
        {
            _eventTitle.text = snap.Events.Count == 0 ? "No event waits to be heard" : "Waiting to be heard (" + snap.Events.Count + ")";
            Fill(_eventRows, snap.Events, () => Text(null, "bm-line"), (label, e) =>
            {
                ((Label)label).text = EventText(e, _model.Names);
                label.tooltip = string.Join("\n", e.Fields.Where(f => f.Value.AsId != Guid.Empty).Select(f => f.Key + ": id " + f.Value.AsId.ToString("D")));
            });
            var log = snap.EventLog.Reverse().Select(e => e.Name + "  " + e.Fate.ToString().ToLowerInvariant() + (e.TakenBy.Length > 0 ? " by " + BrainWords.Path(e.TakenBy) : string.Empty) + "  (" + BrainWords.Ago(snap.WorldTime, e.At) + ")").ToList();
            if (log.Count == 0) log.Add("Nothing recorded yet.");
            Fill(_eventLogRows, log, () => Text(null, "bm-line", "bm-small"), (label, text) => ((Label)label).text = text);
        }

        private static string EventText(NpcEventInfo e, NpcNameResolver names)
        {
            var text = e.Name + "   sent " + BrainMonitorLook.Seconds(e.Age) + " ago" + (e.KeepFor > 0 ? ", kept " + BrainMonitorLook.Seconds(e.KeepFor) + " (" + BrainMonitorLook.Seconds(e.Remaining) + " left)" : ", goes at the end of the tick that sees it");
            if (e.Carried) text += ", held back";
            else if (e.Heard) text += ", heard by a tick";
            if (e.Fields.Count > 0) text += "\n" + string.Join(", ", e.Fields.Select(f => f.Key + " = " + NpcInspector.Describe(f.Value, names)));
            return text;
        }

        private void ShowHistory(NpcSnapshot snap)
        {
            _historyNote.text = snap.History.Count == 0 ? "Nothing recorded yet: the history begins when the NPC is selected (or with Record all)." : "Newest first. Click a line to light up its arrow.";
            Fill(_historyRows, snap.History.Reverse().ToList(), MakeHistoryRow, (row, h) =>
            {
                row.userData = h;
                var why = BrainWords.Why(h);
                ((Label)row).text = BrainWords.Ago(snap.WorldTime, h.At) + "   " + BrainWords.Moment(h) + (why.Length > 0 ? "   (" + why + ")" : string.Empty);
                row.EnableInClassList("bm-on", h.Transition >= 0 && h.Transition == _marked);
            });
        }

        private VisualElement MakeHistoryRow()
        {
            var label = Text(null, "bm-line", "bm-link");
            label.RegisterCallback<ClickEvent>(_ =>
            {
                if (!(label.userData is NpcHistoryInfo h) || h.Transition < 0) return;
                _marked = h.Transition;
                Refresh();
            });
            return label;
        }

        // ── memory ──

        private void ShowMemory(NpcSnapshot snap)
        {
            _memoryNote.text = snap.Variables.Count == 0 ? "This brain has no variables." : "Type a value and press Enter: the running NPC gets it at once. Bold: not the default.";
            var variables = BrainMonitorRules.ByScope(snap.Variables);
            NpcScope? last = null;
            Fill(_memoryRows, variables, MakeMemoryRow, (row, variable) =>
            {
                var group = row.Q<Label>("group");
                Display(group, last != variable.Scope);
                group.text = BrainMonitorRules.GroupOf(variable.Scope);
                last = variable.Scope;
                BindMemoryRow(row, variable);
            });
        }

        private VisualElement MakeMemoryRow()
        {
            var row = new VisualElement();
            row.Add(Text("group", "bm-group"));
            var line = Box("line", "bm-memory");
            line.Add(new Label { name = "name", enableRichText = false, style = { width = Length.Percent(42), flexShrink = 0, overflow = Overflow.Hidden, textOverflow = TextOverflow.Ellipsis, whiteSpace = WhiteSpace.NoWrap } });
            line.Add(new Label { name = "type", enableRichText = false, style = { width = 56, flexShrink = 0, opacity = 0.6f, fontSize = 10 } });
            row.Add(line);
            return row;
        }

        // the editor of a value is made for the type of the variable and kept; a field that has the focus is not overwritten while the person types
        private void BindMemoryRow(VisualElement row, NpcVariableInfo variable)
        {
            // Rows are reused by position. A field that is being typed in is left alone while it is still the same variable of the same NPC; when the row is given to another one, the edit is
            // dropped (the field loses the focus first, and its commit finds that the row no longer belongs to the NPC it was typed for).
            var shown = row.Q("value");
            if (shown != null && IsFocused(shown))
            {
                if (row.userData is VariableTag was && ReferenceEquals(was.Instance, _model.Selected) && was.Index == variable.Index) return;
                shown.Blur();
            }

            var name = row.Q<Label>("name");
            name.text = variable.Path;
            name.EnableInClassList("bm-changed", variable.Scope != NpcScope.Param && !variable.Value.Equals(variable.Default));
            row.Q<Label>("type").text = variable.Type.ToString();

            var editor = row.Q("value");
            var wanted = !variable.Editable ? "label" : variable.Type == NpcValueType.Bool ? "toggle" : "text";
            if (editor == null || (string)editor.userData != wanted)
            {
                editor?.RemoveFromHierarchy();
                if (wanted == "label") editor = new Label { name = "value", enableRichText = false, style = { flexGrow = 1, flexShrink = 1, overflow = Overflow.Hidden, marginLeft = 3 } };
                else if (wanted == "toggle")
                {
                    var toggle = new Toggle { name = "value", style = { flexGrow = 1 } };
                    toggle.RegisterValueChangedCallback(e => CommitMemory(row, e.newValue ? "true" : "false"));
                    editor = toggle;
                }
                else
                {
                    var field = new TextField { name = "value", isDelayed = true, style = { flexGrow = 1, flexShrink = 1, minWidth = 40 } };
                    field.RegisterValueChangedCallback(e => CommitMemory(row, e.newValue));
                    // a reference is shown by its name; what is typed over is its id
                    field.RegisterCallback<FocusInEvent>(_ =>
                    {
                        if (row.userData is VariableTag tag) field.SetValueWithoutNotify(tag.Text);
                    });
                    editor = field;
                }
                editor.userData = wanted;
                var line = row.Q("line");
                line.Insert(1, editor);
            }
            row.userData = new VariableTag { Instance = _model.Selected, Index = variable.Index, Text = variable.Text, Display = variable.Display };
            switch (editor)
            {
                case Toggle toggle:
                    toggle.SetValueWithoutNotify(variable.Value.AsBool);
                    break;
                case TextField field:
                    var focused = field.focusController?.focusedElement as VisualElement;
                    if (focused == null || (focused != field && !field.Contains(focused))) field.SetValueWithoutNotify(variable.Display);
                    break;
                case Label label:
                    label.text = variable.Display;
                    break;
            }
            var id = variable.Value.AsId == Guid.Empty ? string.Empty : "\nid " + variable.Value.AsId.ToString("D");
            row.tooltip = variable.Path + " : " + variable.Type + id + "\ndefault " + NpcInspector.Describe(variable.Default, _model.Names) + (variable.Scope == NpcScope.Param ? "\na parameter: read only" : variable.Editable ? string.Empty : "\nread only");
        }

        /// <summary>A value typed into a row of the memory table is given to the variable the row was made for, and only while the NPC it was made for is the one that is selected.</summary>
        internal bool CommitMemory(VisualElement row, string text)
        {
            if (!(row.userData is VariableTag tag) || !ReferenceEquals(tag.Instance, _model.Selected)) return false;
            if (text == tag.Display && tag.Display != tag.Text) return false; // the name that was shown, given back: nothing was typed
            return _model.SetVariable(tag.Index, text).Ok;
        }

        private sealed class VariableTag
        {
            public NpcInstance Instance;
            public int Index;
            public string Text;
            public string Display;
        }

        private static bool IsFocused(VisualElement element)
        {
            var focused = element.focusController?.focusedElement as VisualElement;
            return focused != null && (focused == element || element.Contains(focused));
        }

        // ── acting ──

        // one text box for each field of the picked event, named for it and typed by it
        private void ShowEventFields()
        {
            _eventFields.Clear();
            var program = _model.Snapshot?.Program;
            if (program == null) return;
            foreach (var type in program.EventTypes)
            {
                if (type.Name != _eventPicker.value) continue;
                foreach (var field in type.Fields)
                {
                    var box = new TextField(field.Name) { name = "field-" + field.Name, tooltip = field.Type + (field.IsRequired ? "" : ", default " + NpcInspector.Describe(field.Default, _model.Names)) };
                    box.textEdition.placeholder = field.Type.ToString();
                    box.userData = field.Name;
                    _eventFields.Add(box);
                }
            }
        }

        internal void SendPickedEvent()
        {
            var texts = new Dictionary<string, string>();
            foreach (var child in _eventFields.Children())
                if (child is TextField box && box.userData is string field) texts[field] = box.value;
            _model.SendEvent(_eventPicker.value, texts);
        }

        private void EnterPickedState()
        {
            var program = _model.Snapshot?.Program;
            if (program == null) return;
            var at = program.FindState(_statePicker.value);
            if (at <= 0)
            {
                ShowNotification(new GUIContent("Pick a state."));
                return;
            }
            _model.EnterState(at);
        }

        private void SelectInScene()
        {
            if (_model.Selected?.UserData is NpcBrain brain && brain != null)
            {
                Selection.activeGameObject = brain.gameObject;
                EditorGUIUtility.PingObject(brain.gameObject);
            }
            else ShowNotification(new GUIContent("This NPC has no object in the scene (it lives only in the world)."));
        }

        // ── keys ──

        private void OnKey(KeyDownEvent e)
        {
            if (!Playing()) return;
            var target = e.target as VisualElement;
            var typing = target is TextField || target?.GetFirstAncestorOfType<TextField>() != null;
            var onControl = target is Button || target is Toggle || target is ToolbarToggle || target?.GetFirstAncestorOfType<Toggle>() != null || target?.GetFirstAncestorOfType<DropdownField>() != null || target is DropdownField;
            var shortcut = BrainMonitorRules.ShortcutFor(e.keyCode, e.ctrlKey || e.commandKey || e.altKey, typing, onControl);
            if (!Do(shortcut)) return;
            e.StopPropagation();
        }

        /// <summary>What a key does. False: nothing, the key is someone else's.</summary>
        internal bool Do(BrainShortcut shortcut)
        {
            switch (shortcut)
            {
                case BrainShortcut.Pause:
                    if (_model.Current == null) return false;
                    _model.TogglePause();
                    return true;
                case BrainShortcut.Step:
                    if (_model.Current == null) return false;
                    _model.Step();
                    return true;
                case BrainShortcut.FrameCurrent:
                    _graphElement.FrameCurrent();
                    return true;
                case BrainShortcut.FrameAll:
                    _graphElement.FrameAll();
                    return true;
                case BrainShortcut.Back:
                    if (_model.SelectedState < 0 && _model.SelectedTransition < 0 && _marked < 0 && tray.Length == 0) return false;
                    _marked = -1;
                    tray = string.Empty;
                    _model.SelectState(-1);
                    Refresh();
                    return true;
                default:
                    return false;
            }
        }

        // ── small pieces ──

        private static bool Same(List<string> shown, List<string> wanted) => shown != null && shown.SequenceEqual(wanted);

        private static void Display(VisualElement element, bool shown) => element.style.display = shown ? DisplayStyle.Flex : DisplayStyle.None;

        // the elements of a list are kept and only given their new words, so a field is not replaced under the mouse by every look
        private static void Fill<T>(VisualElement parent, IReadOnlyList<T> items, Func<VisualElement> make, Action<VisualElement, T> bind)
        {
            while (parent.childCount > items.Count) parent.RemoveAt(parent.childCount - 1);
            while (parent.childCount < items.Count) parent.Add(make());
            for (var i = 0; i < items.Count; i++) bind(parent[i], items[i]);
        }

        /// <summary>A part of the window with nothing to show: what is going on, what to do, and a button when there is one.</summary>
        private sealed class EmptyState : VisualElement
        {
            private readonly Label _title;
            private readonly Label _body;
            private readonly Button _action;

            public EmptyState(string name, Action action)
            {
                this.name = name;
                AddToClassList("bm-empty");
                _title = Text(name + "-title", "bm-empty-title");
                _body = Text(name + "-body", "bm-empty-body");
                _action = new Button(() => action?.Invoke()) { name = name + "-action" };
                Add(_title);
                Add(_body);
                Add(_action);
            }

            public void Set(BrainMonitorEmpty empty)
            {
                Display(this, empty != null);
                if (empty == null) return;
                _title.text = empty.Title;
                _body.text = empty.Body;
                _action.text = empty.Action;
                Display(_action, empty.Action.Length > 0);
            }
        }
    }
}
