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
    /// <summary>
    /// The Brain Monitor (Tools → Loreman → Brain Monitor). In Play Mode: the NPCs of the running game with filters, and for the one that is selected (in the list, or by selecting its object)
    /// the state machine as it runs, as a graph drawn the way it is drawn in Loreman (<see cref="BrainGraphView"/>) or as lists: the active path, what each transition of the active states answered
    /// the last time it was judged and why, the interrupt stack, the events, the memory (which
    /// can be edited), the history; and buttons to send it an event, put it in a state, pause the world, step it, and stop it where a state is entered. Before Play Mode: the NPC Brains of the open
    /// scenes that have something wrong. What it decides is in <see cref="BrainMonitorModel"/>, <see cref="BrainGraphModel"/> and <see cref="BrainMonitorSceneModel"/>, which are tested without a window; this class draws them.
    /// It reads what the NPC recorded and never works a condition out again.
    /// </summary>
    public sealed class BrainMonitorWindow : EditorWindow
    {
        // how often the selected NPC is looked at again; nothing runs while the window is not shown or the game is not
        private const int PollMs = 200;

        // changes of a scene come in bursts: they are looked at once, a moment later
        private const int ScanDelayMs = 300;

        private static readonly NpcTickClass[] Classes = (NpcTickClass[])Enum.GetValues(typeof(NpcTickClass));

        // kept over the domain reload of entering Play Mode
        [SerializeField] private string search = string.Empty;
        [SerializeField] private string profile = string.Empty;
        [SerializeField] private string stateFilter = string.Empty;
        [SerializeField] private int tickClass = -1;
        [SerializeField] private bool followSelection = true;
        [SerializeField] private bool showAllBrains;
        [SerializeField] private string sceneSearch = string.Empty;
        [SerializeField] private List<string> closed = new List<string>();
        [SerializeField] private bool graphView = true;
        [SerializeField] private bool followActive;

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
        private BrainProgram _sendFor;
        private BrainProgram _enterFor;
        private IVisualElementScheduledItem _poll;

        private DropdownField _worldPicker;
        private Label _worldLabel;
        private ToolbarButton _pause;
        private ToolbarButton _step;
        private ToolbarToggle _recordAll;
        private ToolbarToggle _follow;
        private ToolbarButton _selectInScene;
        private HelpBox _message;
        private Label _status;
        private VisualElement _sceneView;
        private VisualElement _sceneList;
        private Label _sceneSummary;
        private VisualElement _content;
        private ToolbarSearchField _searchField;
        private DropdownField _profileField;
        private DropdownField _classField;
        private TextField _stateField;
        private ListView _list;
        private Label _listSummary;
        private VisualElement _details;
        private Label _nothingSelected;
        private Label _title;
        private Label _subtitle;
        private HelpBox _hint;
        private VisualElement _pathRows;
        private VisualElement _transitionRows;
        private VisualElement _interruptRows;
        private VisualElement _eventRows;
        private VisualElement _eventLogRows;
        private VisualElement _memoryRows;
        private VisualElement _historyRows;
        private Foldout _pathFold;
        private Foldout _transitionFold;
        private Foldout _interruptFold;
        private Foldout _eventFold;
        private Foldout _memoryFold;
        private Foldout _historyFold;
        private DropdownField _eventPicker;
        private VisualElement _eventFields;
        private DropdownField _statePicker;
        private Label _breakpointState;
        private Foldout _doFold;
        private Button _breakpointToggle;
        private Toggle _breakpointOnly;
        private Button _breakpointClear;
        private ToolbarToggle _graphTab;
        private ToolbarToggle _detailsTab;
        private ToolbarButton _frameAll;
        private ToolbarToggle _followActive;
        private Label _layoutNote;
        private VisualElement _legend;
        private VisualElement _graphArea;
        private BrainGraphView _graphElement;
        private BrainGraphModel _graph;
        private NpcInstance _graphOf;
        private VisualElement _statePanel;
        private Label _stateTitle;
        private Button _graphBreakpoint;
        private Button _graphEnter;
        private VisualElement _stateRows;
        private VisualElement _detailsScroll;
        private int _pickedShown = -1;

        // when the graph was last given what the NPC is; a longer pause than this (the details, a tab in front of the window) and what happened meanwhile is not flashed
        private double _graphLooked = double.NegativeInfinity;
        private const double GraphAwaySeconds = 1;

        [MenuItem("Tools/Loreman/Brain Monitor", false, 1002)]
        public static void Open()
        {
            var window = GetWindow<BrainMonitorWindow>();
            window.titleContent = new GUIContent("Brain Monitor");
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

        /// <summary>The graph, or the lists (“Details”).</summary>
        internal bool ShowsGraph
        {
            get => graphView;
            set
            {
                graphView = value;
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
            _model = new BrainMonitorModel(NameOf, ProfileOf) { Search = search, ProfileFilter = profile, StateFilter = stateFilter, FollowSelection = followSelection };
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
            _sendFor = null;
            _enterFor = null;
            _pickedShown = -1;
            _graphLooked = double.NegativeInfinity;

            var toolbar = new Toolbar();
            _worldPicker = new DropdownField { name = "worlds", style = { flexGrow = 1, flexShrink = 1 } };
            _worldPicker.RegisterValueChangedCallback(_ =>
            {
                if (_worldPicker.index >= 0 && _worldPicker.index < _worlds.Count) _model.Choose(_worlds[_worldPicker.index]);
            });
            _worldLabel = new Label { name = "world", style = { flexGrow = 1, flexShrink = 1, alignSelf = Align.Center, marginLeft = 4, overflow = Overflow.Hidden } };
            _pause = new ToolbarButton(() => _model.TogglePause()) { name = "pause", text = "Pause", tooltip = "Stops the clock of the world: nothing ticks, and the time that passes is not counted, so nothing jumps when it goes on." };
            _step = new ToolbarButton(() => _model.Step()) { name = "step", text = "Step", tooltip = "Lets the NPCs that are due tick once (one frame), then the world stands still. Pauses the world first if it runs." };
            _recordAll = new ToolbarToggle { name = "record-all", text = "Record all", tooltip = "Every NPC records what its transitions answered (NpcWorld.Debug), not only the selected one: the answers are there when you select one. A little slower." };
            _recordAll.RegisterValueChangedCallback(e => _model.RecordAll = e.newValue);
            _follow = new ToolbarToggle { name = "follow", text = "Follow selection", value = followSelection, tooltip = "Selecting an object that has an NPC Brain selects its NPC here." };
            _follow.RegisterValueChangedCallback(e => _model.FollowSelection = followSelection = e.newValue);
            _selectInScene = new ToolbarButton(SelectInScene) { name = "select-in-scene", text = "Select in scene", tooltip = "Selects and pings the object of the NPC (its NPC Brain)." };
            toolbar.Add(_worldPicker);
            toolbar.Add(_worldLabel);
            toolbar.Add(_pause);
            toolbar.Add(_step);
            toolbar.Add(_recordAll);
            toolbar.Add(_follow);
            toolbar.Add(_selectInScene);
            root.Add(toolbar);

            _message = new HelpBox(string.Empty, HelpBoxMessageType.Info) { name = "message" };
            root.Add(_message);

            BuildScene(root);

            _content = new VisualElement { name = "content", style = { flexGrow = 1, flexShrink = 1 } };
            var split = new TwoPaneSplitView(0, 230, TwoPaneSplitViewOrientation.Horizontal) { style = { flexGrow = 1 } };
            split.Add(BuildList());
            split.Add(BuildDetails());
            _content.Add(split);
            root.Add(_content);

            _status = new Label { name = "report", enableRichText = false, style = { whiteSpace = WhiteSpace.Normal, marginLeft = 4, marginTop = 2, marginBottom = 2, flexShrink = 0 } };
            root.Add(_status);

            _built = true;
            _poll = root.schedule.Execute(Poll).Every(PollMs);
            Follow();
            Refresh();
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
            var bar = new VisualElement { style = { flexDirection = FlexDirection.Row, alignItems = Align.Center, marginTop = 2, marginBottom = 2 } };
            var find = new ToolbarSearchField { name = "scene-search", tooltip = "Words of the path of the object or of a problem.", style = { flexGrow = 1, flexShrink = 1, width = Length.Auto() } };
            find.SetValueWithoutNotify(sceneSearch);
            find.RegisterValueChangedCallback(e =>
            {
                _scene.Search = sceneSearch = e.newValue;
                Refresh();
            });
            var all = new Toggle { name = "scene-all", text = "Show all NPC Brains", value = showAllBrains, style = { marginLeft = 6 } };
            all.RegisterValueChangedCallback(e =>
            {
                _scene.ShowAll = showAllBrains = e.newValue;
                RequestScan();
                ScanNow();
            });
            var refresh = new Button(ScanNow) { name = "scene-refresh", text = "Refresh", style = { marginLeft = 6 } };
            bar.Add(find);
            bar.Add(all);
            bar.Add(refresh);
            _sceneView.Add(bar);
            _sceneSummary = new Label { name = "scene-summary", style = { opacity = 0.75f, marginLeft = 4, marginBottom = 2 } };
            _sceneView.Add(_sceneSummary);
            var scroll = new ScrollView { style = { flexGrow = 1, flexShrink = 1 } };
            _sceneList = new VisualElement { name = "scene-rows" };
            scroll.Add(_sceneList);
            _sceneView.Add(scroll);
            root.Add(_sceneView);
        }

        private VisualElement BuildList()
        {
            var left = new VisualElement { name = "left", style = { minWidth = 160, flexGrow = 1, flexShrink = 1 } };
            _searchField = new ToolbarSearchField { name = "search", tooltip = "Words of the name, the id or the profile of an NPC.", style = { width = Length.Auto(), marginTop = 2 } };
            _searchField.SetValueWithoutNotify(search);
            _searchField.RegisterValueChangedCallback(e => _model.Search = search = e.newValue);
            left.Add(_searchField);

            var filters = new VisualElement { style = { flexDirection = FlexDirection.Row, flexWrap = Wrap.Wrap, marginTop = 2 } };
            _profileField = new DropdownField { name = "profile", tooltip = "Only the NPCs of this profile.", style = { flexGrow = 1, minWidth = 80 } };
            _profileField.RegisterValueChangedCallback(e => _model.ProfileFilter = profile = e.newValue == AnyProfile ? string.Empty : e.newValue);
            _classField = new DropdownField { name = "tick-class", tooltip = "Only the NPCs ticked in this class.", style = { width = 80 } };
            _classField.choices = new List<string> { AnyClass }.Concat(Classes.Select(c => c.ToString())).ToList();
            _classField.SetValueWithoutNotify(tickClass >= 0 ? ((NpcTickClass)tickClass).ToString() : AnyClass);
            _classField.RegisterValueChangedCallback(e =>
            {
                var picked = Classes.Cast<NpcTickClass?>().FirstOrDefault(c => c.ToString() == e.newValue);
                _model.TickClassFilter = picked;
                tickClass = picked.HasValue ? (int)picked.Value : -1;
            });
            filters.Add(_profileField);
            filters.Add(_classField);
            left.Add(filters);
            _stateField = new TextField { name = "state-filter", tooltip = "A word of the path of the state the NPC is in (“Patrol”, “Sleep”).", value = stateFilter, style = { marginTop = 2 } };
            _stateField.label = "In state";
            _stateField.labelElement.style.minWidth = 50;
            _stateField.RegisterValueChangedCallback(e => _model.StateFilter = stateFilter = e.newValue);
            left.Add(_stateField);

            _listSummary = new Label { name = "list-summary", style = { opacity = 0.7f, marginLeft = 4, marginTop = 2 } };
            left.Add(_listSummary);
            _list = new ListView
            {
                name = "instances",
                fixedItemHeight = 36,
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

        private const string AnyProfile = "(any profile)";
        private const string AnyClass = "(any class)";

        private static VisualElement MakeListItem()
        {
            var item = new VisualElement { style = { flexDirection = FlexDirection.Column, justifyContent = Justify.Center, paddingLeft = 4, paddingRight = 4 } };
            var top = new VisualElement { style = { flexDirection = FlexDirection.Row } };
            top.Add(new Label { name = "name", enableRichText = false, style = { flexGrow = 1, flexShrink = 1, overflow = Overflow.Hidden, unityFontStyleAndWeight = FontStyle.Bold } });
            top.Add(new Label { name = "class", enableRichText = false, style = { flexShrink = 0, opacity = 0.7f, marginLeft = 4 } });
            item.Add(top);
            item.Add(new Label { name = "state", enableRichText = false, style = { overflow = Overflow.Hidden, opacity = 0.75f, fontSize = 11 } });
            return item;
        }

        private void BindListItem(VisualElement item, int index)
        {
            if (index < 0 || index >= _rows.Count) return;
            var row = _rows[index];
            item.Q<Label>("name").text = row.Name + (row.Paused ? "  (held)" : string.Empty);
            item.Q<Label>("class").text = row.TickClass.ToString();
            item.Q<Label>("state").text = row.State;
        }

        private VisualElement BuildDetails()
        {
            var right = new VisualElement { name = "right", style = { flexGrow = 1, flexShrink = 1, minWidth = 260 } };
            _nothingSelected = new Label("Select an NPC in the list, or select an object that has an NPC Brain.") { name = "nothing", style = { opacity = 0.7f, marginLeft = 6, marginTop = 6, whiteSpace = WhiteSpace.Normal } };
            right.Add(_nothingSelected);
            _details = new VisualElement { name = "details", style = { flexGrow = 1, flexShrink = 1 } };
            right.Add(_details);

            _title = new Label { name = "title", enableRichText = false, style = { unityFontStyleAndWeight = FontStyle.Bold, fontSize = 14, marginLeft = 4, marginTop = 4 } };
            _subtitle = new Label { name = "subtitle", enableRichText = false, style = { whiteSpace = WhiteSpace.Normal, opacity = 0.8f, marginLeft = 4, marginBottom = 2 } };
            _hint = new HelpBox(string.Empty, HelpBoxMessageType.Info) { name = "hint" };
            _details.Add(_title);
            _details.Add(_subtitle);
            _details.Add(_hint);

            _details.Add(BuildDo());
            BuildViewBar(_details);
            _details.Add(BuildGraph());
            _detailsScroll = new ScrollView { name = "details-scroll", style = { flexGrow = 1, flexShrink = 1 } };
            _details.Add(_detailsScroll);

            _pathRows = new VisualElement { name = "path-rows" };
            _pathFold = Section("path", "Active path", _pathRows);
            _transitionRows = new VisualElement { name = "transition-rows" };
            _transitionFold = Section("transitions", "Transitions of the active states: what each answered when it was last judged", _transitionRows);
            _interruptRows = new VisualElement { name = "interrupt-rows" };
            _interruptFold = Section("interrupts", "Interrupts", _interruptRows);
            var events = new VisualElement();
            _eventRows = new VisualElement { name = "event-rows" };
            _eventLogRows = new VisualElement { name = "event-log-rows", style = { marginTop = 4 } };
            events.Add(_eventRows);
            events.Add(_eventLogRows);
            _eventFold = Section("events", "Events", events);
            _memoryRows = new VisualElement { name = "memory-rows" };
            _memoryFold = Section("memory", "Memory", _memoryRows);
            _historyRows = new VisualElement { name = "history-rows" };
            _historyFold = Section("history", "History", _historyRows);
            return right;
        }

        private Foldout Section(string key, string title, VisualElement body)
        {
            var fold = new Foldout { name = "section-" + key, text = title, value = !closed.Contains(key), style = { marginTop = 4 } };
            fold.style.unityFontStyleAndWeight = FontStyle.Bold;
            fold.RegisterValueChangedCallback(e =>
            {
                if (e.target != fold) return; // a foldout inside this one
                if (e.newValue) closed.Remove(key);
                else if (!closed.Contains(key)) closed.Add(key);
            });
            body.style.unityFontStyleAndWeight = FontStyle.Normal;
            fold.Add(body);
            _detailsScroll.Add(fold);
            return fold;
        }

        private VisualElement BuildDo()
        {
            var box = new Foldout { name = "section-do", text = "Do", value = DoOpen, style = { marginTop = 4, flexShrink = 0 } };
            _doFold = box;
            box.style.unityFontStyleAndWeight = FontStyle.Bold;
            box.RegisterValueChangedCallback(e =>
            {
                if (e.target != box) return;
                // over the graph the box takes room from it: there it starts closed, and what is kept is that it was opened
                var key = graphView ? "do-open-over-graph" : "do";
                var keep = graphView ? e.newValue : !e.newValue;
                if (!keep) closed.Remove(key);
                else if (!closed.Contains(key)) closed.Add(key);
            });

            var send = new VisualElement { name = "send", style = { flexDirection = FlexDirection.Row, alignItems = Align.FlexStart, flexWrap = Wrap.Wrap } };
            _eventPicker = new DropdownField("Send event") { name = "send-event", tooltip = "An event the brain of this NPC listens to." };
            _eventPicker.labelElement.style.minWidth = 70;
            _eventPicker.RegisterValueChangedCallback(_ => ShowEventFields());
            _eventFields = new VisualElement { name = "event-fields", style = { flexDirection = FlexDirection.Row, flexWrap = Wrap.Wrap } };
            var sendButton = new Button(SendPickedEvent) { name = "send", text = "Send", tooltip = "The NPC hears it at its next tick (a world that is paused: after a step)." };
            send.Add(_eventPicker);
            send.Add(_eventFields);
            send.Add(sendButton);
            box.Add(send);

            var enter = new VisualElement { name = "enter", style = { flexDirection = FlexDirection.Row, alignItems = Align.Center, flexWrap = Wrap.Wrap } };
            _statePicker = new DropdownField("Enter state") { name = "enter-state", tooltip = "Puts the NPC in this state now: what it was doing is left, the states above it that are not active are entered on the way." };
            _statePicker.labelElement.style.minWidth = 70;
            enter.Add(_statePicker);
            enter.Add(new Button(EnterState) { name = "enter", text = "Enter", tooltip = "Leaves the state the NPC is in and enters this one." });
            box.Add(enter);

            var stop = new VisualElement { name = "breakpoint", style = { flexDirection = FlexDirection.Row, alignItems = Align.Center, flexWrap = Wrap.Wrap } };
            _breakpointState = new Label { name = "breakpoint-state", enableRichText = false, style = { marginRight = 6 } };
            _breakpointToggle = new Button(() => _model.ToggleBreakpoint(_breakpointOnly.value)) { name = "breakpoint-toggle", text = "Breakpoint" };
            _breakpointOnly = new Toggle("Only this NPC") { name = "breakpoint-only", tooltip = "Stop only when this NPC enters the state, not any NPC that has it.", style = { marginLeft = 6 } };
            _breakpointClear = new Button(() => _model.ClearBreakpoints()) { name = "breakpoint-clear", text = "Clear all", style = { marginLeft = 6 } };
            stop.Add(_breakpointState);
            stop.Add(_breakpointToggle);
            stop.Add(_breakpointOnly);
            stop.Add(_breakpointClear);
            box.Add(stop);
            return box;
        }

        private bool DoOpen => graphView ? closed.Contains("do-open-over-graph") : !closed.Contains("do");

        // ── the graph ──

        private void BuildViewBar(VisualElement into)
        {
            var bar = new Toolbar { name = "view-bar", style = { flexShrink = 0 } };
            _graphTab = new ToolbarToggle { name = "view-graph", text = "Graph", tooltip = "The brain as a graph, drawn as in Loreman, with what the NPC does now." };
            _graphTab.RegisterValueChangedCallback(_ => ShowsGraph = true);
            _detailsTab = new ToolbarToggle { name = "view-details", text = "Details", tooltip = "The active path, the transitions, the interrupts, the events, the memory and the history." };
            _detailsTab.RegisterValueChangedCallback(_ => ShowsGraph = false);
            _frameAll = new ToolbarButton(() => _graphElement.FrameAll()) { name = "frame-all", text = "Frame all", tooltip = "The whole brain in view. Middle drag (or Alt and drag) moves the canvas, the wheel zooms." };
            _followActive = new ToolbarToggle { name = "follow-active", text = "Follow active", value = followActive, tooltip = "When the NPC goes to a state that is not seen, the canvas goes there." };
            _followActive.RegisterValueChangedCallback(e => _graphElement.FollowActive = followActive = e.newValue);
            _layoutNote = new Label { name = "layout-note", enableRichText = false, style = { fontSize = 11, opacity = 0.65f, alignSelf = Align.Center, marginLeft = 6, overflow = Overflow.Hidden, flexShrink = 1 } };
            bar.Add(_graphTab);
            bar.Add(_detailsTab);
            bar.Add(_frameAll);
            bar.Add(_followActive);
            bar.Add(_layoutNote);
            into.Add(bar);
        }

        private VisualElement BuildGraph()
        {
            _graphArea = new VisualElement { name = "graph-area", style = { flexGrow = 1, flexShrink = 1 } };

            _legend = new VisualElement { name = "legend", style = { flexDirection = FlexDirection.Row, flexShrink = 0, overflow = Overflow.Hidden, paddingLeft = 4 } };
            LegendKey(_legend, BrainGraphView.LeafLine, "active", "What the NPC is doing; the states around it have a blue frame.");
            LegendKey(_legend, BrainGraphView.AsideLine, "put aside", "An interrupt put it aside: it waits for its “Back”.");
            LegendKey(_legend, BrainGraphView.BreakpointColour, "breakpoint", "The world pauses when the state is entered.");
            foreach (var verdict in new[] { NpcTransitionVerdict.Fired, NpcTransitionVerdict.ConditionFalse, NpcTransitionVerdict.NoEvent, NpcTransitionVerdict.BlockedByCooldown, NpcTransitionVerdict.BlockedByMaxFires, NpcTransitionVerdict.BlockedByUninterruptible, NpcTransitionVerdict.OverBudget })
                LegendKey(_legend, BrainMonitorLook.Colour(verdict), "→ " + BrainMonitorLook.Word(verdict), "An arrow of this colour answered so the last time it was judged. Hover it for the reason.");
            LegendKey(_legend, new Color32(0x80, 0x86, 0x92, 0xff), "→ " + BrainMonitorLook.Word(NpcTransitionVerdict.NotJudged), "Never judged while this NPC was recorded. A faint arrow: its state is not active now.");
            _graphArea.Add(_legend);

            _graphElement = new BrainGraphView { FollowActive = followActive };
            _graphElement.Picked += state => _model.SelectState(state);
            _graphElement.Menu = StateMenu;
            _graphElement.Describe = edge =>
                _model.Selected == null || _graph == null ? string.Empty : BrainGraphModel.Describe(_graph.Program, edge, NpcInspector.Transition(_model.Selected, edge.Transition));
            _graphArea.Add(_graphElement);

            _statePanel = new VisualElement { name = "state-panel", style = { flexShrink = 0, maxHeight = Length.Percent(40), borderTopWidth = 1, borderTopColor = new Color(0.5f, 0.5f, 0.5f, 0.4f), paddingLeft = 4 } };
            var top = new VisualElement { style = { flexDirection = FlexDirection.Row, alignItems = Align.Center, flexShrink = 0 } };
            _stateTitle = new Label { name = "state-title", enableRichText = false, style = { unityFontStyleAndWeight = FontStyle.Bold, flexGrow = 1, flexShrink = 1, overflow = Overflow.Hidden } };
            _graphBreakpoint = new Button(() => _model.ToggleBreakpoint(_breakpointOnly.value)) { name = "graph-breakpoint", text = "Set breakpoint" };
            _graphEnter = new Button(() => _model.EnterState(_model.SelectedState)) { name = "graph-enter", text = "Enter state", tooltip = "Leaves the state the NPC is in and enters this one." };
            var close = new Button(() => _model.SelectState(-1)) { name = "graph-close", text = "Close", tooltip = "Lets the state go." };
            top.Add(_stateTitle);
            top.Add(_graphBreakpoint);
            top.Add(_graphEnter);
            top.Add(close);
            _statePanel.Add(top);
            var scroll = new ScrollView { style = { flexShrink = 1 } };
            _stateRows = new VisualElement { name = "state-rows" };
            scroll.Add(_stateRows);
            _statePanel.Add(scroll);
            _graphArea.Add(_statePanel);
            return _graphArea;
        }

        private static void LegendKey(VisualElement legend, Color colour, string word, string tooltip)
        {
            var key = new VisualElement { tooltip = tooltip, style = { flexDirection = FlexDirection.Row, alignItems = Align.Center, marginRight = 8, flexShrink = 0 } };
            key.Add(new VisualElement { style = { width = 9, height = 9, marginRight = 3, backgroundColor = colour } });
            key.Add(new Label(word) { style = { fontSize = 10, opacity = 0.8f } });
            legend.Add(key);
        }

        /// <summary>What the right button offers on a state of the graph (the same things the buttons do).</summary>
        internal void StateMenu(int state, DropdownMenu menu)
        {
            if (_model.Selected == null) return;
            _model.SelectState(state);
            var has = _model.HasBreakpoint(state);
            menu.AppendAction(has ? "Remove breakpoint" : "Set breakpoint", _ => _model.ToggleBreakpoint(false));
            if (!has) menu.AppendAction("Set breakpoint for this NPC only", _ => _model.ToggleBreakpoint(true));
            menu.AppendAction("Enter state", _ => _model.EnterState(state));
            menu.AppendSeparator();
            menu.AppendAction("Show details", _ => ShowsGraph = false);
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
            if (!ReferenceEquals(instance, _graphOf) || _graph == null || !ReferenceEquals(_graph.Program, snap.Program))
            {
                var places = PlacesOf?.Invoke(instance);
                if (_graph == null || !ReferenceEquals(_graph.Program, snap.Program) || !ReferenceEquals(_graph.Places, places))
                    _graph = BrainGraphModel.Build(snap.Program, places, i => NpcInspector.Transition(instance, i)?.Condition);
                else _graph.Reset();
                _graphOf = instance;
            }
            _graphElement.Show(_graph);
            var stops = _model.Current != null && _model.Current.Breakpoints.Count > 0;
            var now = _graphElement.Clock();
            if (now - _graphLooked > GraphAwaySeconds) _graph.CatchUp();
            _graphLooked = now;
            _graph.Apply(snap, i => NpcInspector.LastVerdict(instance, i), stops ? (Func<int, bool>)_model.HasBreakpoint : null, _model.SelectedState, now);
            _graphElement.Refresh();
            _layoutNote.text = _graph.PlacedLevels == 0 ? "Arranged automatically (no layout from Loreman)" : _graph.ArrangedLevels == 0 ? "Layout from Loreman" : "Layout from Loreman, some levels arranged";
            ShowState(snap);
        }

        private void ShowState(NpcSnapshot snap)
        {
            var picked = _model.SelectedState;
            var node = _graph.Node(picked);
            Display(_statePanel, node != null);
            if (node == null) return;
            var state = snap.Program.State(picked);
            var parts = new List<string> { state.Path, node.Subtitle };
            if (node.Mark == BrainGraphMark.Suspended) parts.Add("put aside by an interrupt: its transitions are not checked");
            else if (node.Live.Length > 0) parts.Add(node.Live);
            else parts.Add(node.Mark == BrainGraphMark.None ? "not active" : "active");
            _stateTitle.text = string.Join("  ·  ", parts);
            _graphBreakpoint.text = _model.HasBreakpoint(picked) ? "Remove breakpoint" : "Set breakpoint";
            Fill(_stateRows, _model.RowsOfState(picked), MakeTransitionRow, BindTransitionRow);
        }

        // ── drawing ──

        internal void Refresh()
        {
            if (!_built) return;
            var playing = Playing();
            var status = _model.Status(playing);
            ShowWorlds(playing);
            ShowMessage(status);

            Display(_sceneView, !playing);
            if (!playing) ShowScene();

            var ready = status == BrainMonitorStatus.Ready;
            Display(_content, ready);
            if (ready)
            {
                ShowFilters();
                ShowList();
                ShowDetails();
            }
            _status.text = _model.Message;
            _status.style.color = _model.MessageIsError ? new Color(1f, 0.55f, 0.5f) : new StyleColor(StyleKeyword.Null);
            Display(_status, _model.Message.Length > 0 && playing);
        }

        private void ShowWorlds(bool playing)
        {
            _worlds = playing ? NpcWorldRegistry.All() : new List<NpcWorld>();
            var labels = _worlds.Select(w => BrainMonitorModel.Label(w, NpcWorlds.Default).Replace('/', '∕')).ToList();
            var current = _worlds.IndexOf(_model.Current);
            Display(_worldPicker, _worlds.Count > 1);
            Display(_worldLabel, _worlds.Count <= 1);
            _worldLabel.text = current >= 0 ? labels[current] : string.Empty;
            if (!Same(_worldPicker.choices, labels)) _worldPicker.choices = labels;
            _worldPicker.SetValueWithoutNotify(current >= 0 ? labels[current] : string.Empty);
            var has = playing && _model.Current != null;
            _pause.SetEnabled(has);
            _step.SetEnabled(has);
            _recordAll.SetEnabled(has);
            _pause.text = has && _model.IsPaused ? "Resume" : "Pause";
            _recordAll.SetValueWithoutNotify(has && _model.RecordAll);
            _selectInScene.SetEnabled(has && _model.Selected?.UserData is NpcBrain);
        }

        private void ShowMessage(BrainMonitorStatus status)
        {
            var text = string.Empty;
            var type = HelpBoxMessageType.Info;
            switch (status)
            {
                case BrainMonitorStatus.NotPlaying:
                    text = "Before Play Mode: the NPC Brains of the open scene(s) that have something wrong. Enter Play Mode to see the state machine of an NPC run.";
                    break;
                case BrainMonitorStatus.NoWorld:
                    text = "No world of NPCs exists yet: nothing has spawned an NPC (an NPC Brain loads the NPCs and makes the world when its object starts).";
                    break;
                case BrainMonitorStatus.NoNpcs:
                    text = "This world has no NPCs yet. Are the NPCs still loading, or is there no NPC Brain with an NPC picked in the scene (see the list before Play Mode)?";
                    type = HelpBoxMessageType.Warning;
                    break;
            }
            _message.text = text;
            _message.messageType = type;
            Display(_message, text.Length > 0);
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
            var row = new VisualElement { style = { flexDirection = FlexDirection.Column, marginBottom = 3, paddingLeft = 4, paddingTop = 2, paddingBottom = 2, borderBottomWidth = 1, borderBottomColor = new Color(0.5f, 0.5f, 0.5f, 0.25f) } };
            var top = new VisualElement { style = { flexDirection = FlexDirection.Row, alignItems = Align.Center } };
            top.Add(Badge("severity", 64));
            top.Add(new Label { name = "path", enableRichText = false, style = { flexGrow = 1, flexShrink = 1, unityFontStyleAndWeight = FontStyle.Bold } });
            top.Add(new Label { name = "kind", style = { opacity = 0.7f, marginRight = 4 } });
            row.Add(top);
            row.Add(new Label { name = "problems", enableRichText = false, style = { whiteSpace = WhiteSpace.Normal, opacity = 0.85f, marginLeft = 70, fontSize = 11 } });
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
            badge.style.backgroundColor = item.Problems.Count == 0 ? (Color)new Color32(0x6f, 0xd1, 0x7a, 0xff) : BrainMonitorLook.Colour(item.Worst);
            row.Q<Label>("path").text = item.Path;
            row.Q<Label>("kind").text = item.IsBrain ? "NPC Brain" : "NPC Marker";
            var problems = row.Q<Label>("problems");
            problems.text = string.Join("\n", item.Problems.Select(p => p.Message));
            Display(problems, item.Problems.Count > 0);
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
        }

        private void ShowList()
        {
            _rows.Clear();
            _rows.AddRange(_model.Rows());
            var total = _model.Current == null ? 0 : _model.Current.Instances.Count(i => !i.IsRemoved);
            _listSummary.text = _model.IsFiltering ? _rows.Count + " of " + total + " NPC(s)" : total + " NPC(s)";
            _list.RefreshItems();
            var at = _model.Selected == null ? -1 : _rows.FindIndex(r => ReferenceEquals(r.Instance, _model.Selected));
            if (at >= 0) _list.SetSelectionWithoutNotify(new[] { at });
            else _list.ClearSelection();
        }

        private void ShowDetails()
        {
            var snap = _model.Snapshot;
            Display(_nothingSelected, snap == null);
            Display(_details, snap != null);
            if (snap == null)
            {
                _nothingSelected.text = _model.SelectionLost ? "The NPC was taken out of the world (its object was disabled or destroyed). Select another." : "Select an NPC in the list, or select an object that has an NPC Brain.";
                return;
            }

            var instance = _model.Selected;
            _title.text = BrainMonitorModel.DefaultName(instance) + (snap.Started ? string.Empty : "  (not started yet)");
            _subtitle.text = SubtitleOf(snap);
            _hint.text = !snap.Started ? "The brain has not started: it enters its start on its first tick."
                : snap.Observed ? string.Empty
                : "Not recording yet. This NPC records from now on: its answers appear after its next tick" + (snap.TickClass == NpcTickClass.Asleep ? " (it sleeps: send it an event, or change its class)." : ".");
            Display(_hint, _hint.text.Length > 0);

            ShowDo(snap);
            _doFold.SetValueWithoutNotify(DoOpen);
            _graphTab.SetValueWithoutNotify(graphView);
            _detailsTab.SetValueWithoutNotify(!graphView);
            Display(_graphArea, graphView);
            Display(_detailsScroll, !graphView);
            Display(_frameAll, graphView);
            Display(_followActive, graphView);
            Display(_layoutNote, graphView);
            // only what is seen is filled
            if (graphView)
            {
                ShowGraph(snap);
                return;
            }
            _graphLooked = double.NegativeInfinity;
            ShowPath(snap);
            ShowTransitions();
            ShowInterrupts(snap);
            ShowEvents(snap);
            ShowMemory(snap);
            ShowHistory(snap);
        }

        private static string SubtitleOf(NpcSnapshot snap)
        {
            var parts = new List<string> { "brain " + snap.ProgramName, "id " + snap.InstanceId, "class " + snap.TickClass };
            if (snap.InstancePaused) parts.Add("held by a tool");
            if (snap.Scheduled) parts.Add("next tick in " + BrainMonitorLook.Seconds(Math.Max(0, snap.NextTickAt - snap.WorldTime)));
            else parts.Add(snap.TickClass == NpcTickClass.Asleep ? "asleep: waits for an event" : "not scheduled");
            parts.Add(snap.TickCount == 0 ? "never ticked" : "last tick " + BrainMonitorLook.Seconds(snap.WorldTime - snap.LastTickAt) + " ago (" + snap.TickCount + " ticks)");
            if (snap.OverBudget) parts.Add("the last tick spent its 8 transitions");
            if (snap.RestoreSummary.Length > 0) parts.Add("restored: " + snap.RestoreSummary.Replace('\n', ' '));
            return string.Join("  ·  ", parts);
        }

        private void ShowPath(NpcSnapshot snap)
        {
            _pathFold.text = "Active path" + (snap.Leaves.Count > 1 ? " (" + snap.Leaves.Count + " branches)" : string.Empty);
            Fill(_pathRows, snap.Frames, MakePathRow, (row, frame) => BindPathRow(row, frame));
        }

        private VisualElement MakePathRow()
        {
            var row = new VisualElement { style = { flexDirection = FlexDirection.Row, alignItems = Align.Center, paddingTop = 1, paddingBottom = 1, flexWrap = Wrap.Wrap } };
            row.Add(new Label { name = "name", enableRichText = false, style = { unityFontStyleAndWeight = FontStyle.Bold } });
            row.Add(Badge("status", 66));
            row.Add(new Label { name = "info", enableRichText = false, style = { opacity = 0.8f, marginLeft = 6 } });
            row.RegisterCallback<ClickEvent>(_ =>
            {
                if (row.userData is NpcFrameInfo frame) _model.SelectState(frame.State);
            });
            return row;
        }

        private void BindPathRow(VisualElement row, NpcFrameInfo frame)
        {
            row.userData = frame;
            row.style.paddingLeft = 4 + Math.Max(0, frame.Depth) * 14;
            var picked = frame.State == _model.SelectedState;
            row.style.backgroundColor = picked ? new Color(0.3f, 0.5f, 0.9f, 0.28f) : new Color(0, 0, 0, 0);
            var stop = _model.HasBreakpoint(frame.State) ? "● " : string.Empty;
            row.Q<Label>("name").text = stop + (frame.IsBranch ? (frame.IsMainBranch ? "[main] " : "[side] ") : string.Empty) + frame.Name;
            var badge = row.Q<Label>("status");
            badge.text = BrainMonitorLook.Word(frame.Status);
            badge.style.backgroundColor = BrainMonitorLook.Colour(frame.Status);
            var info = new List<string> { frame.Kind.ToString().ToLowerInvariant() };
            if (frame.Action.Length > 0) info.Add(frame.Action + (frame.ActionClass.Length > 0 ? " (" + frame.ActionClass + ")" : string.Empty));
            if (frame.Outcome.Length > 0) info.Add("→ " + frame.Outcome);
            info.Add(BrainMonitorLook.Seconds(frame.TimeInState));
            if (frame.Uninterruptible) info.Add(frame.Protects ? "uninterruptible: holds back" : "uninterruptible");
            row.Q<Label>("info").text = string.Join("  ·  ", info);
            row.tooltip = frame.Path + "\nClick to pick this state for a breakpoint.";
        }

        private void ShowTransitions()
        {
            var rows = _model.TransitionRows();
            var judged = rows.Count(r => !r.IsHeader && r.Transition.Verdict != NpcTransitionVerdict.NotJudged);
            _transitionFold.text = "Transitions of the active states (" + rows.Count(r => !r.IsHeader) + ", " + judged + " judged): what each answered when it was last judged";
            Fill(_transitionRows, rows, MakeTransitionRow, BindTransitionRow);
        }

        private VisualElement MakeTransitionRow()
        {
            var row = new VisualElement { style = { flexDirection = FlexDirection.Column, marginBottom = 2 } };
            var top = new VisualElement { name = "top", style = { flexDirection = FlexDirection.Row, alignItems = Align.Center } };
            top.Add(Badge("verdict", 84));
            top.Add(new Label { name = "target", enableRichText = false, style = { flexGrow = 1, flexShrink = 1, whiteSpace = WhiteSpace.Normal } });
            row.Add(top);
            row.Add(new Label { name = "reason", enableRichText = false, style = { whiteSpace = WhiteSpace.Normal, marginLeft = 90, fontSize = 11, opacity = 0.85f } });
            row.Add(new Label { name = "header", enableRichText = false, style = { unityFontStyleAndWeight = FontStyle.Bold, marginTop = 4, opacity = 0.9f } });
            return row;
        }

        private static void BindTransitionRow(VisualElement row, BrainMonitorTransitionRow item)
        {
            var header = row.Q<Label>("header");
            Display(header, item.IsHeader);
            Display(row.Q("top"), !item.IsHeader);
            Display(row.Q<Label>("reason"), !item.IsHeader);
            if (item.IsHeader)
            {
                header.text = item.Owner;
                return;
            }
            var t = item.Transition;
            var badge = row.Q<Label>("verdict");
            badge.text = BrainMonitorLook.Word(t.Verdict);
            badge.style.backgroundColor = BrainMonitorLook.Colour(t.Verdict);
            var stale = !t.Judged && t.Verdict != NpcTransitionVerdict.NotJudged && t.Verdict != NpcTransitionVerdict.Suspended;
            row.style.opacity = stale || t.Verdict == NpcTransitionVerdict.NotJudged ? 0.65f : 1f;

            var what = new List<string> { "→ " + t.ToName };
            if (t.EventName.Length > 0) what.Add("on " + t.EventName);
            if (t.FinishOn.Length > 0) what.Add("when finished: " + t.FinishOn);
            if (t.Condition.Length > 0) what.Add("if " + t.Condition);
            var flags = new List<string>();
            if (t.IsInterrupt) flags.Add("interrupt");
            if (t.IsForced) flags.Add("forced");
            if (t.Reenters) flags.Add("reenters");
            if (t.Priority != 0) flags.Add("priority " + t.Priority);
            if (t.Cooldown > 0) flags.Add("cooldown " + t.Cooldown.ToString("0.##") + " s" + (t.CooldownLeft > 0 ? " (" + BrainMonitorLook.Seconds(t.CooldownLeft) + " left)" : string.Empty));
            if (t.MaxFires > 0) flags.Add("fired " + t.Fires + "/" + t.MaxFires);
            if (flags.Count > 0) what.Add("[" + string.Join(", ", flags) + "]");
            row.Q<Label>("target").text = string.Join("   ", what);

            var reason = t.Reason;
            if (stale) reason += "   (judged in tick " + t.JudgedTick + ", not in the last one)";
            if (t.ConditionResult.Length > 0) reason += "\n" + t.ConditionResult;
            row.Q<Label>("reason").text = reason;
            row.tooltip = t.Condition;
        }

        private void ShowInterrupts(NpcSnapshot snap)
        {
            _interruptFold.text = "Interrupts (" + snap.InterruptDepth + " of " + NpcLimits.InterruptStack + ")";
            Fill(_interruptRows, snap.Interrupts, MakeInterruptRow, BindInterruptRow);
        }

        private static VisualElement MakeInterruptRow()
        {
            var row = new VisualElement { style = { flexDirection = FlexDirection.Column, marginBottom = 2 } };
            row.Add(new Label { name = "head", enableRichText = false, style = { unityFontStyleAndWeight = FontStyle.Bold } });
            row.Add(new Label { name = "aside", enableRichText = false, style = { whiteSpace = WhiteSpace.Normal, marginLeft = 12, opacity = 0.85f } });
            return row;
        }

        private static void BindInterruptRow(VisualElement row, NpcInterruptInfo item)
        {
            row.Q<Label>("head").text = "#" + item.Depth + "  " + item.LevelName + "  interrupted by " + (item.Handler.Length > 0 ? item.Handler : "?") + "  (" + BrainMonitorLook.Seconds(item.Age) + " ago)";
            var leaves = new List<string>();
            Leaves(item.Suspended, leaves);
            row.Q<Label>("aside").text = "waits for “Back”: " + string.Join("  |  ", leaves);
        }

        private static void Leaves(NpcFrameInfo frame, List<string> into)
        {
            if (frame == null) return;
            if (frame.Children.Count == 0) into.Add(frame.Path + " (" + BrainMonitorLook.Seconds(frame.TimeInState) + ")");
            foreach (var child in frame.Children) Leaves(child, into);
        }

        private void ShowEvents(NpcSnapshot snap)
        {
            _eventFold.text = "Events (" + snap.Events.Count + " waiting)";
            Fill(_eventRows, snap.Events, () => new Label { enableRichText = false, style = { whiteSpace = WhiteSpace.Normal } }, (label, e) => ((Label)label).text = EventText(e));
            Fill(_eventLogRows, snap.EventLog.Reverse().ToList(), () => new Label { enableRichText = false, style = { whiteSpace = WhiteSpace.Normal, opacity = 0.75f, fontSize = 11 } },
                (label, e) => ((Label)label).text = BrainMonitorLook.Seconds(e.At).PadLeft(8) + "   " + e.Name + "   " + e.Fate.ToString().ToLowerInvariant() + (e.TakenBy.Length > 0 ? " by " + e.TakenBy : string.Empty));
        }

        private static string EventText(NpcEventInfo e)
        {
            var text = e.Name + "   age " + BrainMonitorLook.Seconds(e.Age) + (e.KeepFor > 0 ? ", kept " + BrainMonitorLook.Seconds(e.KeepFor) + " (" + BrainMonitorLook.Seconds(e.Remaining) + " left)" : ", goes at the end of the tick that sees it");
            if (e.Carried) text += ", held back";
            else if (e.Heard) text += ", heard by a tick";
            if (e.Fields.Count > 0) text += "   " + string.Join(", ", e.Fields.Select(f => f.Key + "=" + NpcInspector.Format(f.Value)));
            return text;
        }

        private void ShowMemory(NpcSnapshot snap)
        {
            _memoryFold.text = "Memory (" + snap.Variables.Count + ")";
            Fill(_memoryRows, snap.Variables, MakeMemoryRow, BindMemoryRow);
        }

        private VisualElement MakeMemoryRow()
        {
            var row = new VisualElement { style = { flexDirection = FlexDirection.Row, alignItems = Align.Center, marginBottom = 1 } };
            row.Add(Badge("scope", 50));
            row.Add(new Label { name = "name", enableRichText = false, style = { width = 150, flexShrink = 0, overflow = Overflow.Hidden } });
            row.Add(new Label { name = "type", enableRichText = false, style = { width = 66, flexShrink = 0, opacity = 0.7f, fontSize = 11 } });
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

            var badge = row.Q<Label>("scope");
            badge.text = BrainMonitorLook.Word(variable.Scope);
            badge.style.backgroundColor = BrainMonitorLook.Colour(variable.Scope);
            row.Q<Label>("name").text = variable.Path;
            row.Q<Label>("name").tooltip = variable.Path + " : " + variable.Type + (variable.Editable ? string.Empty : "\nread only");
            row.Q<Label>("type").text = variable.Type.ToString();

            var editor = row.Q("value");
            var wanted = !variable.Editable ? "label" : variable.Type == NpcValueType.Bool ? "toggle" : "text";
            if (editor == null || (string)editor.userData != wanted)
            {
                if (editor != null) row.Remove(editor);
                if (wanted == "label") editor = new Label { name = "value", enableRichText = false, style = { flexGrow = 1, flexShrink = 1, overflow = Overflow.Hidden } };
                else if (wanted == "toggle")
                {
                    var toggle = new Toggle { name = "value" };
                    toggle.RegisterValueChangedCallback(e => CommitMemory(row, e.newValue ? "true" : "false"));
                    editor = toggle;
                }
                else
                {
                    var field = new TextField { name = "value", isDelayed = true, style = { flexGrow = 1, flexShrink = 1 } };
                    field.RegisterValueChangedCallback(e => CommitMemory(row, e.newValue));
                    editor = field;
                }
                editor.userData = wanted;
                row.Add(editor);
            }
            row.userData = new VariableTag { Instance = _model.Selected, Index = variable.Index };
            switch (editor)
            {
                case Toggle toggle:
                    toggle.SetValueWithoutNotify(variable.Value.AsBool);
                    break;
                case TextField field:
                    var focused = field.focusController?.focusedElement as VisualElement;
                    if (focused == null || (focused != field && !field.Contains(focused))) field.SetValueWithoutNotify(variable.Text);
                    break;
                case Label label:
                    label.text = variable.Text;
                    break;
            }
            row.tooltip = variable.Path + " : " + variable.Type + (variable.Scope == NpcScope.Param ? "  (a parameter: read only)" : string.Empty);
        }

        /// <summary>A value typed into a row of the memory table is given to the variable the row was made for, and only while the NPC it was made for is the one that is selected.</summary>
        internal bool CommitMemory(VisualElement row, string text)
        {
            if (!(row.userData is VariableTag tag) || !ReferenceEquals(tag.Instance, _model.Selected)) return false;
            return _model.SetVariable(tag.Index, text).Ok;
        }

        private sealed class VariableTag
        {
            public NpcInstance Instance;
            public int Index;
        }

        private static bool IsFocused(VisualElement element)
        {
            var focused = element.focusController?.focusedElement as VisualElement;
            return focused != null && (focused == element || element.Contains(focused));
        }

        private void ShowHistory(NpcSnapshot snap)
        {
            _historyFold.text = "History (" + snap.History.Count + ")";
            Fill(_historyRows, snap.History.Reverse().ToList(), () => new Label { enableRichText = false, style = { whiteSpace = WhiteSpace.Normal } }, (label, h) => ((Label)label).text = HistoryText(h, snap.WorldTime));
        }

        private static string HistoryText(NpcHistoryInfo h, double now)
        {
            var arrow = h.FromName.Length > 0 ? h.FromName + " → " + h.ToName : h.ToName;
            var kind = h.Kind == NpcHistoryKind.Transition ? string.Empty : h.Kind.ToString().ToLowerInvariant() + "  ";
            return BrainMonitorLook.Seconds(Math.Max(0, now - h.At)).PadLeft(9) + " ago   " + kind + arrow + (h.Trigger.Length > 0 ? "   (" + h.Trigger + ")" : string.Empty);
        }

        private void ShowDo(NpcSnapshot snap)
        {
            var program = snap.Program;
            if (!ReferenceEquals(program, _sendFor))
            {
                _sendFor = program;
                _eventPicker.choices = program.EventTypes.Select(e => e.Name).ToList();
                _eventPicker.SetValueWithoutNotify(_eventPicker.choices.FirstOrDefault() ?? string.Empty);
                ShowEventFields();
            }
            if (!ReferenceEquals(program, _enterFor))
            {
                _enterFor = program;
                var states = new List<string>();
                for (var i = 1; i < program.StateCount; i++) states.Add(program.State(i).Path);
                _statePicker.choices = states;
                _statePicker.SetValueWithoutNotify(states.FirstOrDefault() ?? string.Empty);
            }
            var picked = _model.SelectedState;
            var has = picked > 0 && picked < program.StateCount;
            // a state that was clicked is also the one “Enter” offers
            if (picked != _pickedShown && has) _statePicker.SetValueWithoutNotify(program.State(picked).Path);
            _pickedShown = picked;
            _breakpointState.text = has ? "State: " + program.State(picked).Path : "Click a state (in the graph or the active path) to pick it for a breakpoint.";
            _breakpointToggle.text = has && _model.HasBreakpoint(picked) ? "Remove breakpoint" : "Set breakpoint";
            _breakpointToggle.SetEnabled(has);
            _breakpointClear.text = "Clear all (" + _model.Breakpoints + ")";
            _breakpointClear.SetEnabled(_model.Breakpoints > 0);
        }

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
                    var box = new TextField(field.Name + " (" + field.Type + ")") { name = "field-" + field.Name, tooltip = field.Type + (field.IsRequired ? "" : ", default " + NpcInspector.Format(field.Default)), style = { minWidth = 150 } };
                    box.labelElement.style.minWidth = 0;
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

        private void EnterState()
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

        // ── small pieces ──

        private static bool Same(List<string> shown, List<string> wanted) => shown != null && shown.SequenceEqual(wanted);

        private static void Display(VisualElement element, bool shown) => element.style.display = shown ? DisplayStyle.Flex : DisplayStyle.None;

        private static Label Badge(string name, float width)
        {
            var badge = new Label { name = name, enableRichText = false };
            badge.style.width = width;
            badge.style.flexShrink = 0;
            badge.style.marginRight = 6;
            badge.style.unityTextAlign = TextAnchor.MiddleCenter;
            badge.style.color = new Color(0.1f, 0.1f, 0.1f);
            badge.style.fontSize = 11;
            badge.style.borderTopLeftRadius = badge.style.borderTopRightRadius = badge.style.borderBottomLeftRadius = badge.style.borderBottomRightRadius = 4;
            return badge;
        }

        // the elements of a list are kept and only given their new words, so a field is not replaced under the mouse by every look
        private static void Fill<T>(VisualElement parent, IReadOnlyList<T> items, Func<VisualElement> make, Action<VisualElement, T> bind)
        {
            while (parent.childCount > items.Count) parent.RemoveAt(parent.childCount - 1);
            while (parent.childCount < items.Count) parent.Add(make());
            for (var i = 0; i < items.Count; i++) bind(parent[i], items[i]);
        }
    }
}
