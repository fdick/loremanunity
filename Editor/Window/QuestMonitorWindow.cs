using System;
using System.Collections.Generic;
using System.Linq;
using Loreman.Quests;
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
    /// The Quest Monitor (Tools → Loreman → Quest Monitor). Before Play Mode: the quests the open scenes refer to, with the objects that do and what is wrong with
    /// the references (<see cref="QuestSceneModel"/>). In Play Mode: the quests of the running game, chain by chain, with their states, what the locked ones wait for,
    /// what changed lately, and buttons to move them on while debugging (<see cref="QuestMonitorModel"/>). Both models are tested without the window. It looks and
    /// draws again only when something changed.
    /// </summary>
    public sealed class QuestMonitorWindow : EditorWindow
    {
        private static readonly QuestState[] States = (QuestState[])Enum.GetValues(typeof(QuestState));

        // kept over the domain reload of entering Play Mode
        [SerializeField] private string search = string.Empty;
        [SerializeField] private bool onlyActive;
        [SerializeField] private int hiddenStates;
        [SerializeField] private List<string> collapsed = new List<string>();
        [SerializeField] private bool logOpen = true;
        [SerializeField] private bool showUnwired;
        [SerializeField] private List<string> sceneCollapsed = new List<string>();

        // changes of a scene come in bursts: they are looked at once, a moment later
        private const int ScanDelayMs = 250;

        internal Func<bool> Playing = () => EditorApplication.isPlaying;

        private QuestMonitorModel _model;
        private List<QuestSystem> _systems = new List<QuestSystem>();
        private readonly Dictionary<QuestChainDefinition, ChainView> _chainViews = new Dictionary<QuestChainDefinition, ChainView>();
        private readonly Dictionary<QuestDefinition, QuestView> _questViews = new Dictionary<QuestDefinition, QuestView>();
        private QuestSystem _viewsOf;
        private bool _scheduled;
        private QuestSceneModel _scene;
        private QuestSceneView _sceneView;
        private bool _scanScheduled;

        private Toolbar _toolbar;
        private DropdownField _picker;
        private Label _single;
        private ToolbarButton _selectComponent;
        private ToolbarButton _pingCatalog;
        private HelpBox _message;
        private Button _load;
        private VisualElement _content;
        private readonly Dictionary<QuestState, Button> _counts = new Dictionary<QuestState, Button>();
        private VisualElement _countRow;
        private VisualElement _list;
        private Label _nothing;
        private Foldout _logFoldout;
        private Label _logText;
        private VisualElement _logBox;

        [MenuItem("Tools/Loreman/Quest Monitor", false, 1001)]
        public static void Open()
        {
            var window = GetWindow<QuestMonitorWindow>();
            window.titleContent = new GUIContent("Quest Monitor");
            window.minSize = new Vector2(460, 320);
        }

        internal QuestMonitorModel Model => _model;

        internal QuestSceneModel SceneModel
        {
            get => _scene;
            set
            {
                _scene = value;
                _scene.ShowUnwired = showUnwired;
            }
        }

        // the scenes of Play Mode are the game's: nothing is looked through then, nor while the editor is on its way into it
        private bool CanScan => !Playing() && !EditorApplication.isPlayingOrWillChangePlaymode;

        private void OnEnable()
        {
            _model = new QuestMonitorModel { Search = search, OnlyActive = onlyActive };
            foreach (var state in States)
                if ((hiddenStates & (1 << (int)state)) != 0) _model.SetShown(state, false);
            _model.Changed += ScheduleRefresh;
            _scene = new QuestSceneModel { ShowUnwired = showUnwired };
            QuestSystemRegistry.Changed += Follow;
            EditorApplication.playModeStateChanged += OnPlayMode;
            EditorApplication.hierarchyChanged += RequestScan;
            EditorSceneManager.sceneOpened += OnSceneOpened;
            EditorSceneManager.sceneClosed += OnScene;
            EditorSceneManager.sceneSaved += OnScene;
            EditorSceneManager.newSceneCreated += OnSceneCreated;
            PrefabStage.prefabStageOpened += OnPrefabStage;
            PrefabStage.prefabStageClosing += OnPrefabStage;
            Undo.undoRedoPerformed += RequestScan;
            ObjectChangeEvents.changesPublished += OnObjectChanges; // a reference picked in the inspector changes no hierarchy
            QuestLocatorInvalidator.Imported += OnImported;
            Follow();
        }

        private void OnDisable()
        {
            QuestSystemRegistry.Changed -= Follow;
            EditorApplication.playModeStateChanged -= OnPlayMode;
            EditorApplication.hierarchyChanged -= RequestScan;
            EditorSceneManager.sceneOpened -= OnSceneOpened;
            EditorSceneManager.sceneClosed -= OnScene;
            EditorSceneManager.sceneSaved -= OnScene;
            EditorSceneManager.newSceneCreated -= OnSceneCreated;
            PrefabStage.prefabStageOpened -= OnPrefabStage;
            PrefabStage.prefabStageClosing -= OnPrefabStage;
            Undo.undoRedoPerformed -= RequestScan;
            ObjectChangeEvents.changesPublished -= OnObjectChanges;
            QuestLocatorInvalidator.Imported -= OnImported;
            if (_model == null) return;
            _model.Changed -= ScheduleRefresh;
            _model.Dispose();
        }

        private void OnPlayMode(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.EnteredEditMode) RequestScan(); // the objects are new ones
            if (change == PlayModeStateChange.EnteredPlayMode || change == PlayModeStateChange.EnteredEditMode) Follow();
        }

        private void OnSceneOpened(Scene scene, OpenSceneMode mode) => RequestScan();

        private void OnScene(Scene scene) => RequestScan();

        private void OnSceneCreated(Scene scene, NewSceneSetup setup, NewSceneMode mode) => RequestScan();

        private void OnPrefabStage(PrefabStage stage) => RequestScan();

        private void OnObjectChanges(ref ObjectChangeEventStream stream) => RequestScan();

        private void OnImported()
        {
            _scene.InvalidateCatalogs();
            RequestScan();
        }

        /// <summary>Something of the open scenes may be different: they are looked through again shortly, once however often this is called.</summary>
        internal void RequestScan()
        {
            if (_scene == null) return;
            _scene.Invalidate();
            if (!CanScan || _scanScheduled || _content == null) return;
            _scanScheduled = true;
            rootVisualElement.schedule.Execute(ScanNow).StartingIn(ScanDelayMs);
        }

        internal void ScanNow()
        {
            _scanScheduled = false;
            if (!CanScan) return;
            _scene.Rescan();
            Refresh();
        }

        // the Refresh button: the assets too, in case something changed them without an import
        private void ScanAgain()
        {
            QuestLocator.Invalidate();
            _scene.InvalidateCatalogs();
            ScanNow();
        }

        // at once, not with the next draw: the model has to listen before the game goes on, or the first changes are missing from the log
        internal void Follow()
        {
            if (Playing()) _model.Follow(QuestSystemRegistry.All(), LoremanQuests.Shared);
            else _model.Follow(Array.Empty<QuestSystem>(), null);
        }

        // many changes in one go (a chain that starts) are drawn once; while nothing changes nothing runs
        private void ScheduleRefresh()
        {
            if (_scheduled || _content == null) return;
            _scheduled = true;
            rootVisualElement.schedule.Execute(() =>
            {
                _scheduled = false;
                Refresh();
            });
        }

        public void CreateGUI()
        {
            var root = rootVisualElement;
            root.Clear();
            _scheduled = false;
            _scanScheduled = false;
            _chainViews.Clear();
            _questViews.Clear();
            _counts.Clear();
            _viewsOf = null;

            _toolbar = new Toolbar();
            var toolbar = _toolbar;
            _picker = new DropdownField { name = "systems", style = { flexGrow = 1, flexShrink = 1 } };
            _picker.RegisterValueChangedCallback(_ =>
            {
                if (_picker.index >= 0 && _picker.index < _systems.Count) _model.Choose(_systems[_picker.index]);
            });
            _single = new Label { name = "system", style = { flexGrow = 1, flexShrink = 1, alignSelf = Align.Center, marginLeft = 4, overflow = Overflow.Hidden } };
            toolbar.Add(_picker);
            toolbar.Add(_single);
            _selectComponent = new ToolbarButton(SelectComponent) { text = "Select Component", tooltip = "Selects the Quest System component(s) of the scene that use this system." };
            _pingCatalog = new ToolbarButton(PingCatalog) { text = "Ping Catalog", tooltip = "Selects the quest catalog asset(s) the quests come from." };
            toolbar.Add(_selectComponent);
            toolbar.Add(_pingCatalog);
            root.Add(toolbar);

            _message = new HelpBox(string.Empty, HelpBoxMessageType.Info) { name = "message" };
            root.Add(_message);
            _load = new Button(LoadShared) { name = "load", text = "Load Quests", tooltip = "Makes and loads the shared quest system (LoremanQuests.GetAsync()). No chain is started.", style = { alignSelf = Align.FlexStart, marginLeft = 4 } };
            root.Add(_load);

            _sceneView = new QuestSceneView(sceneCollapsed, showUnwired, ScanAgain, SetShowUnwired, SelectObject);
            root.Add(_sceneView);

            _content = new VisualElement { name = "content", style = { flexGrow = 1, flexShrink = 1 } };
            root.Add(_content);

            _countRow = new VisualElement { style = { flexDirection = FlexDirection.Row, flexWrap = Wrap.Wrap, marginTop = 4, marginLeft = 2 } };
            foreach (var state in States)
            {
                var captured = state;
                var button = new Button(() => ToggleState(captured)) { name = "count-" + state, tooltip = "Show or hide the " + state.ToString().ToLowerInvariant() + " quests." };
                button.style.color = new Color(0.1f, 0.1f, 0.1f);
                button.style.backgroundColor = Colour(state);
                _counts[state] = button;
                _countRow.Add(button);
            }
            _content.Add(_countRow);

            var filters = new VisualElement { style = { flexDirection = FlexDirection.Row, alignItems = Align.Center, marginTop = 2, marginBottom = 4 } };
            var searchField = new ToolbarSearchField { name = "search", tooltip = "Words of the name of a quest or of its chain.", style = { flexGrow = 1, flexShrink = 1, width = Length.Auto() } };
            searchField.SetValueWithoutNotify(search);
            searchField.RegisterValueChangedCallback(e => _model.Search = search = e.newValue);
            filters.Add(searchField);
            var active = new Toggle { name = "only-active", text = "Only active", value = onlyActive, style = { marginLeft = 6 } };
            active.RegisterValueChangedCallback(e => _model.OnlyActive = onlyActive = e.newValue);
            filters.Add(active);
            _content.Add(filters);

            var scroll = new ScrollView { style = { flexGrow = 1, flexShrink = 1 } };
            _list = new VisualElement { name = "chains" };
            scroll.Add(_list);
            _nothing = new Label("No quest passes the filters.") { style = { opacity = 0.7f, marginLeft = 6, marginTop = 4 } };
            scroll.Add(_nothing);
            _content.Add(scroll);

            _logBox = new VisualElement { style = { flexShrink = 0, borderTopWidth = 1, borderTopColor = new Color(0.5f, 0.5f, 0.5f, 0.4f), marginTop = 4 } };
            _logFoldout = new Foldout { name = "log", value = logOpen };
            _logFoldout.RegisterValueChangedCallback(e => logOpen = e.newValue);
            var logScroll = new ScrollView { style = { height = 110 } };
            _logText = new Label { name = "log-text", enableRichText = false, style = { whiteSpace = WhiteSpace.Normal } };
            logScroll.Add(_logText);
            _logFoldout.Add(logScroll);
            _logFoldout.Add(new Button(() => _model.ClearLog()) { text = "Clear", style = { alignSelf = Align.FlexStart } });
            _logBox.Add(_logFoldout);
            root.Add(_logBox);

            Follow();
            Refresh();
        }

        // ── drawing ──

        internal void Refresh()
        {
            if (_content == null) return;
            var playing = Playing();
            var status = _model.Status(playing);
            ShowSystems(playing);
            ShowMessage(status);

            if (!ReferenceEquals(_viewsOf, _model.Current))
            {
                _viewsOf = _model.Current;
                _chainViews.Clear();
                _questViews.Clear();
                _list.Clear();
            }

            Display(_toolbar, playing);
            ShowScene(status == QuestMonitorStatus.NotPlaying);

            var ready = status == QuestMonitorStatus.Ready;
            Display(_content, ready);
            if (ready)
            {
                ShowCounts();
                ShowChains();
            }
            ShowLog(ready);
        }

        private void ShowScene(bool shown)
        {
            Display(_sceneView, shown);
            if (!shown) return;
            if (!_scene.IsCurrent && CanScan) _scene.Rescan();
            _sceneView.Draw(_scene);
        }

        internal void SetShowUnwired(bool shown)
        {
            showUnwired = _scene.ShowUnwired = shown;
            Refresh();
        }

        private void ShowSystems(bool playing)
        {
            _systems = playing ? QuestSystemRegistry.All() : new List<QuestSystem>();
            var labels = _systems.Select(SystemLabel).ToList();
            var current = _systems.IndexOf(_model.Current);
            Display(_picker, _systems.Count > 1);
            Display(_single, _systems.Count <= 1);
            _single.text = current >= 0 ? labels[current] : string.Empty;
            _picker.choices = labels;
            _picker.SetValueWithoutNotify(current >= 0 ? labels[current] : string.Empty);
            _selectComponent.SetEnabled(playing && _model.Current != null);
            _pingCatalog.SetEnabled(playing && _model.Current != null && _model.Current.IsReady);
        }

        private static string SystemLabel(QuestSystem system)
        {
            var shared = LoremanQuests.Shared;
            var owner = ReferenceEquals(system, shared) ? null : ComponentsOf(system).Select(c => c.name).FirstOrDefault();
            return QuestMonitorModel.Label(system, shared, owner).Replace('/', '∕'); // a slash would make a submenu of the list
        }

        private void ShowMessage(QuestMonitorStatus status)
        {
            var text = string.Empty;
            var type = HelpBoxMessageType.Info;
            switch (status)
            {
                case QuestMonitorStatus.NotPlaying:
                    text = "The quests the open scene(s) refer to. Enter Play Mode to see which quests of the running game are active, completed, failed or cancelled.";
                    break;
                case QuestMonitorStatus.NoSystem:
                    text = "Nothing has asked for quests yet.";
                    break;
                case QuestMonitorStatus.NotLoaded:
                    text = "This quest system is not loaded: nobody has called InitializeAsync() on it yet.";
                    break;
                case QuestMonitorStatus.Loading:
                    text = "Loading the quests…";
                    break;
                case QuestMonitorStatus.LoadFailed:
                    text = "The quests could not be loaded: " + _model.LoadError;
                    type = HelpBoxMessageType.Error;
                    break;
                case QuestMonitorStatus.NoQuests:
                    text = "There are no quest chains. Is a build with quests synced (Tools → Loreman → Settings)? With the Addressables play mode 'Use Existing Build', build Addressables again.";
                    type = HelpBoxMessageType.Warning;
                    break;
            }
            _message.text = text;
            _message.messageType = type;
            Display(_message, text.Length > 0);
            Display(_load, status == QuestMonitorStatus.NoSystem
                           || status == QuestMonitorStatus.LoadFailed && ReferenceEquals(_model.Current, LoremanQuests.Shared));
        }

        private void ShowCounts()
        {
            foreach (var state in States)
            {
                var button = _counts[state];
                var shown = _model.IsShown(state);
                button.text = state + "  " + _model.Count(state);
                button.style.opacity = shown ? 1f : 0.35f;
            }
            _countRow.SetEnabled(!_model.OnlyActive);
        }

        private void ShowChains()
        {
            var chains = _model.Chains();
            var wanted = new List<VisualElement>(chains.Count);
            foreach (var chain in chains)
            {
                if (!_chainViews.TryGetValue(chain.Chain, out var view)) _chainViews[chain.Chain] = view = new ChainView(this, chain.Chain);
                view.Show(chain);
                var rows = new List<VisualElement>(chain.Quests.Count);
                foreach (var quest in chain.Quests)
                {
                    if (!_questViews.TryGetValue(quest.Quest, out var row)) _questViews[quest.Quest] = row = new QuestView(this, quest.Quest);
                    row.Show(quest);
                    rows.Add(row.Root);
                }
                Arrange(view.Quests, rows);
                wanted.Add(view.Root);
            }
            Arrange(_list, wanted);
            Display(_nothing, chains.Count == 0);
        }

        // the elements are kept and moved only when the list differs, so a button is not replaced under the mouse by every change of the game
        private static void Arrange(VisualElement parent, List<VisualElement> wanted)
        {
            if (parent.childCount == wanted.Count && !wanted.Where((element, i) => parent[i] != element).Any()) return;
            parent.Clear();
            foreach (var element in wanted) parent.Add(element);
        }

        private void ShowLog(bool ready)
        {
            Display(_logBox, ready || _model.Log.Count > 0);
            _logFoldout.text = "Recent changes (" + _model.Log.Count + ")";
            _logText.text = _model.Log.Count == 0 ? "Nothing has changed since the monitor began to watch." : string.Join("\n", _model.Log);
        }

        private void ToggleState(QuestState state)
        {
            var shown = !_model.IsShown(state);
            hiddenStates = shown ? hiddenStates & ~(1 << (int)state) : hiddenStates | (1 << (int)state);
            _model.SetShown(state, shown);
        }

        // ── actions ──

        private void Run(QuestCommand command)
        {
            _model.Run(command);
            ScheduleRefresh(); // a button that was out of date changes nothing and raises nothing
        }

        private async void LoadShared()
        {
            if (!Playing()) return;
            try
            {
                var loading = LoremanQuests.GetAsync();
                Follow();
                await loading;
            }
            catch (OperationCanceledException) { }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
            if (this != null) Follow();
        }

        internal static List<QuestSystemComponent> ComponentsOf(QuestSystem system)
        {
            // a component without a system of its own that has not attached yet is on its way to the shared one
            var shared = ReferenceEquals(system, LoremanQuests.Shared);
            return Object.FindObjectsByType<QuestSystemComponent>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                .Where(c => ReferenceEquals(c.AssignedSystem, system) || shared && c.AssignedSystem == null)
                .ToList();
        }

        internal static List<QuestCatalog> CatalogAssetsOf(QuestSystem system)
        {
            var assets = new List<QuestCatalog>();
            List<QuestCatalog> all = null;
            foreach (var loaded in system.Chains.Select(c => c.Catalog).Distinct())
            {
                if (AssetDatabase.Contains(loaded))
                {
                    assets.Add(loaded);
                    continue;
                }
                // loaded from a bundle (Addressables 'Use Existing Build'): the asset of the same project
                all = all ?? AssetDatabase.FindAssets("t:QuestCatalog")
                    .Select(guid => AssetDatabase.LoadAssetAtPath<QuestCatalog>(AssetDatabase.GUIDToAssetPath(guid)))
                    .Where(c => c != null)
                    .ToList();
                assets.AddRange(all.Where(c => c.ProjectGuid == loaded.ProjectGuid));
            }
            return assets;
        }

        private void SelectComponent()
        {
            if (_model.Current == null) return;
            Select(ComponentsOf(_model.Current).Select(c => (Object)c.gameObject).ToArray(), "No Quest System component in the scene uses this system.");
        }

        private void PingCatalog()
        {
            if (_model.Current == null || !_model.Current.IsReady) return;
            Select(CatalogAssetsOf(_model.Current).Cast<Object>().ToArray(), "The catalog of these quests is not an asset of the project.");
        }

        internal void SelectObject(Component component)
        {
            if (component == null)
            {
                ShowNotification(new GUIContent("That object is gone: the scene is looked through again."));
                RequestScan();
                return;
            }
            Select(new Object[] { component.gameObject }, string.Empty);
        }

        private void Select(Object[] found, string none)
        {
            if (found.Length == 0)
            {
                ShowNotification(new GUIContent(none));
                return;
            }
            Selection.objects = found;
            EditorGUIUtility.PingObject(found[0]);
        }

        // ── small pieces ──

        private static void Display(VisualElement element, bool shown) => element.style.display = shown ? DisplayStyle.Flex : DisplayStyle.None;

        private static Label Badge()
        {
            var badge = new Label { name = "state" };
            badge.style.width = 78;
            badge.style.flexShrink = 0;
            badge.style.marginRight = 6;
            badge.style.unityTextAlign = TextAnchor.MiddleCenter;
            badge.style.color = new Color(0.1f, 0.1f, 0.1f);
            badge.style.borderTopLeftRadius = badge.style.borderTopRightRadius = badge.style.borderBottomLeftRadius = badge.style.borderBottomRightRadius = 4;
            return badge;
        }

        private static Button SmallButton(string name, string text, Action action) => new Button(action) { name = name, text = text, style = { flexShrink = 0 } };

        internal static Color Colour(QuestState state)
        {
            switch (state)
            {
                case QuestState.Available: return new Color32(0xe8, 0xc1, 0x5a, 0xff);
                case QuestState.Active: return new Color32(0x5a, 0xb0, 0xff, 0xff);
                case QuestState.Completed: return new Color32(0x6f, 0xd1, 0x7a, 0xff);
                case QuestState.Failed: return new Color32(0xff, 0x6b, 0x6b, 0xff);
                case QuestState.Cancelled: return new Color32(0xb4, 0x9c, 0xc4, 0xff);
                default: return new Color32(0x9a, 0x9f, 0xa8, 0xff);
            }
        }

        private static Color Colour(QuestChainState state)
        {
            switch (state)
            {
                case QuestChainState.Active: return Colour(QuestState.Active);
                case QuestChainState.Completed: return Colour(QuestState.Completed);
                case QuestChainState.Failed: return Colour(QuestState.Failed);
                default: return Colour(QuestState.Locked);
            }
        }

        private sealed class ChainView
        {
            public readonly VisualElement Root = new VisualElement { style = { marginBottom = 4 } };
            public readonly VisualElement Quests = new VisualElement { style = { marginLeft = 18 } };
            private readonly Foldout _foldout = new Foldout { style = { flexGrow = 1, flexShrink = 1 } };
            private readonly Label _state = Badge();
            private readonly Label _progress = new Label { style = { marginRight = 6, opacity = 0.7f, flexShrink = 0 } };
            private readonly Button _start;
            private readonly Button _fail;
            private readonly Button _reset;

            public ChainView(QuestMonitorWindow window, QuestChainDefinition chain)
            {
                var id = chain.Id;
                var key = id.ToString("D");
                Root.name = "chain-" + key;
                _foldout.value = !window.collapsed.Contains(key);
                _foldout.style.unityFontStyleAndWeight = FontStyle.Bold;
                _foldout.RegisterValueChangedCallback(e =>
                {
                    if (e.newValue) window.collapsed.Remove(key);
                    else if (!window.collapsed.Contains(key)) window.collapsed.Add(key);
                    Display(Quests, e.newValue);
                });
                Display(Quests, _foldout.value);
                _start = SmallButton("start", "Start", () => window.Run(QuestCommand.StartChain(id)));
                _fail = SmallButton("fail", "Fail", () => window.Run(QuestCommand.FailChain(id)));
                _reset = SmallButton("reset", "Reset", () => window.Run(QuestCommand.ResetChain(id)));

                var head = new VisualElement { style = { flexDirection = FlexDirection.Row, alignItems = Align.Center } };
                head.Add(_foldout);
                head.Add(_progress);
                head.Add(_state);
                head.Add(_start);
                head.Add(_fail);
                head.Add(_reset);
                Root.Add(head);
                Root.Add(Quests);
            }

            public void Show(QuestMonitorChain chain)
            {
                _foldout.text = chain.Name;
                _foldout.tooltip = chain.Chain.Description;
                _progress.text = chain.Over + "/" + chain.Total + " over";
                _state.text = chain.State == QuestChainState.NotStarted ? "Not started" : chain.State.ToString();
                _state.style.backgroundColor = Colour(chain.State);
                _start.SetEnabled(chain.CanStart);
                _fail.SetEnabled(chain.CanFail);
                _reset.SetEnabled(chain.CanReset);
            }
        }

        private sealed class QuestView
        {
            public readonly VisualElement Root = new VisualElement { style = { flexDirection = FlexDirection.Row, alignItems = Align.Center, marginBottom = 1 } };
            private readonly Label _state = Badge();
            private readonly Label _name = new Label { name = "name", enableRichText = false, style = { whiteSpace = WhiteSpace.Normal } };
            private readonly Label _waiting = new Label { name = "waiting", enableRichText = false, style = { whiteSpace = WhiteSpace.Normal, opacity = 0.65f, fontSize = 11 } };
            private readonly Button _start;
            private readonly Button _complete;
            private readonly Button _fail;

            public QuestView(QuestMonitorWindow window, QuestDefinition quest)
            {
                var id = quest.Id;
                Root.name = "quest-" + id.ToString("D");
                _start = SmallButton("start", "Start", () => window.Run(QuestCommand.StartQuest(id)));
                _complete = SmallButton("complete", "Complete", () => window.Run(QuestCommand.Complete(id)));
                _fail = SmallButton("fail", "Fail", () => window.Run(QuestCommand.Fail(id)));

                var words = new VisualElement { style = { flexGrow = 1, flexShrink = 1 } };
                words.Add(_name);
                words.Add(_waiting);
                Root.Add(_state);
                Root.Add(words);
                Root.Add(_start);
                Root.Add(_complete);
                Root.Add(_fail);
            }

            public void Show(QuestMonitorQuest quest)
            {
                var definition = quest.Quest;
                var marks = new List<string>(2);
                if (definition.IsOptional) marks.Add("optional");
                if (definition.Start == QuestStartMode.Manual) marks.Add("manual");
                _name.text = marks.Count == 0 ? quest.Name : quest.Name + "   (" + string.Join(", ", marks) + ")";
                _name.tooltip = definition.Description;
                _waiting.text = quest.WaitingFor;
                Display(_waiting, quest.WaitingFor.Length > 0);
                _state.text = quest.State.ToString();
                _state.style.backgroundColor = Colour(quest.State);
                _start.SetEnabled(quest.CanStart);
                _complete.SetEnabled(quest.CanComplete);
                _fail.SetEnabled(quest.CanFail);
            }
        }
    }
}
