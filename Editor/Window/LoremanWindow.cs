using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Loreman.Npc;
using UnityEditor;
using UnityEditor.Localization;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Loreman.Dialogues.Editor
{
    /// <summary>
    /// The settings window of the package (Tools → Loreman → Settings): the builds in the project and whether they are synced, the settings of the importer
    /// (with problems said at once), the languages and the Unity locales they go to, and the dialogues of the catalog.
    /// The window only shows and asks; what is decided and done lives in <see cref="SettingsValidator"/>, <see cref="LanguageRows"/>,
    /// <see cref="BuildListing"/> and <see cref="LoreBuildSync"/>, which are tested without it.
    /// </summary>
    public sealed class LoremanWindow : EditorWindow
    {
        private const string BuildsFolder = "Assets/Loreman/Builds";

        private LoremanSettings _settings;
        private SerializedObject _settingsObject;
        private VisualElement _builds;
        private VisualElement _issues;
        private VisualElement _languages;
        private VisualElement _dialogues;
        private VisualElement _items;
        private VisualElement _quests;
        private VisualElement _npcs;
        private Label _status;

        private const string WindowTitle = "Loreman Settings";

        [MenuItem("Tools/Loreman/Settings", false, 1000)]
        public static void Open()
        {
            var window = GetWindow<LoremanWindow>();
            window.minSize = new Vector2(420, 360);
        }

        private void OnEnable()
        {
            titleContent = new GUIContent(WindowTitle); // here and not in Open: a window restored from a saved layout keeps the title it was saved with
            EditorApplication.projectChanged += Refresh;
        }

        private void OnDisable() => EditorApplication.projectChanged -= Refresh;

        private void OnFocus() => Refresh();

        public void CreateGUI()
        {
            _settings = LoremanSettings.GetOrCreate();
            _settingsObject = new SerializedObject(_settings);

            var scroll = new ScrollView();
            rootVisualElement.Add(scroll);
            var root = scroll.contentContainer;
            root.style.paddingLeft = root.style.paddingRight = 10;
            root.style.paddingTop = root.style.paddingBottom = 8;

            root.Add(Title("Loreman"));
            root.Add(Section("Builds"));
            _builds = new VisualElement();
            root.Add(_builds);
            var importRow = new VisualElement { style = { flexDirection = FlexDirection.Row, marginTop = 4 } };
            importRow.Add(new Button(ImportBuild) { text = "Add a .lorebuild file…", tooltip = "Copies a build into Assets/Loreman/Builds. It is synced as soon as Unity imports it." });
            importRow.Add(new Button(SyncAll) { text = "Sync all" });
            root.Add(importRow);
            _status = new Label { style = { marginTop = 4, opacity = 0.8f, whiteSpace = WhiteSpace.Normal } };
            root.Add(_status);

            root.Add(Section("Settings"));
            _issues = new VisualElement();
            root.Add(_issues);
            root.Add(SettingsFields());

            root.Add(Section("Languages"));
            _languages = new VisualElement();
            root.Add(_languages);

            root.Add(Section("Dialogues in the project"));
            _dialogues = new VisualElement();
            root.Add(_dialogues);

            root.Add(Section("Items in the project"));
            _items = new VisualElement();
            root.Add(_items);

            root.Add(Section("Quests in the project"));
            root.Add(new Button(QuestMonitorWindow.Open) { text = "Quest Monitor…", tooltip = "The quests of the open scene, and in Play Mode their states in the running game (also Tools → Loreman → Quest Monitor).", style = { alignSelf = Align.FlexStart, marginBottom = 4 } });
            _quests = new VisualElement();
            root.Add(_quests);

            root.Add(Section("NPCs in the project"));
            root.Add(new Button(() => NpcCodegenEditor.GenerateAll(CodegenMode.Generate, true)) { text = "Generate code", tooltip = "Makes the C# classes of the NPC declarations (also Tools → Loreman → NPC → Generate code). Your own classes are never changed.", style = { alignSelf = Align.FlexStart, marginBottom = 4 } });
            root.Add(new Button(BrainMonitorWindow.Open) { text = "NPC Monitor…", tooltip = "The NPC Brains of the open scene that have a problem, and in Play Mode the state machine of an NPC as it runs: active path, what each transition answered, memory, events, history (also Tools → Loreman → NPC Monitor).", style = { alignSelf = Align.FlexStart, marginBottom = 4 } });
            _npcs = new VisualElement();
            root.Add(_npcs);

            root.Bind(_settingsObject);
            root.TrackSerializedObjectValue(_settingsObject, _ =>
            {
                AssetDatabase.SaveAssetIfDirty(_settings);
                ShowIssues();
                ShowLanguages();
            });
            Refresh();
        }

        // ── the settings ──

        internal const string SettingsBox = "loreman-settings";

        // Every setting, in the order of LoremanSettings: the headers and tooltips come from the attributes there, as in the inspector.
        private VisualElement SettingsFields()
        {
            var box = new VisualElement { name = SettingsBox };
            var folder = new VisualElement { style = { flexDirection = FlexDirection.Row } };
            var folderField = Field(nameof(LoremanSettings.outputFolder));
            folderField.style.flexGrow = 1;
            folder.Add(folderField);
            folder.Add(new Button(ChooseFolder) { text = "Choose…", style = { height = 20, alignSelf = Align.FlexEnd } });
            box.Add(folder);
            box.Add(Field(nameof(LoremanSettings.addressablesGroup)));
            box.Add(Field(nameof(LoremanSettings.packDialoguesSeparately)));
            box.Add(Field(nameof(LoremanSettings.optimizeVoiceOvers)));
            box.Add(Field(nameof(LoremanSettings.voiceQuality)));
            box.Add(Field(nameof(LoremanSettings.forceMono)));
            box.Add(Field(nameof(LoremanSettings.streamLargerThanKB)));
            box.Add(Field(nameof(LoremanSettings.itemsAddressablesGroup)));
            box.Add(Field(nameof(LoremanSettings.compressItemIcons)));
            box.Add(Field(nameof(LoremanSettings.questsAddressablesGroup)));
            box.Add(Field(nameof(LoremanSettings.npcAddressablesGroup)));
            box.Add(Field(nameof(LoremanSettings.npcCodeFolder)));
            box.Add(Field(nameof(LoremanSettings.npcCodeNamespace)));
            box.Add(Field(nameof(LoremanSettings.generateNpcCode)));
            box.Add(Field(nameof(LoremanSettings.createMissingLocales)));
            box.Add(Field(nameof(LoremanSettings.localeOverrides)));
            return box;
        }

        private PropertyField Field(string name) => new PropertyField(_settingsObject.FindProperty(name));

        private void ChooseFolder()
        {
            var picked = EditorUtility.OpenFolderPanel("Where the importer puts what it makes", Application.dataPath, string.Empty);
            if (string.IsNullOrEmpty(picked)) return;
            var project = Path.GetFullPath(Application.dataPath + "/..").Replace('\\', '/');
            picked = picked.Replace('\\', '/');
            if (!picked.StartsWith(project + "/"))
            {
                EditorUtility.DisplayDialog("Loreman", "Choose a folder inside this Unity project (under Assets).", "OK");
                return;
            }
            _settingsObject.Update();
            _settingsObject.FindProperty(nameof(LoremanSettings.outputFolder)).stringValue = picked.Substring(project.Length + 1);
            _settingsObject.ApplyModifiedProperties();
        }

        private void ShowIssues()
        {
            _issues.Clear();
            foreach (var issue in SettingsValidator.Validate(_settings))
                _issues.Add(new HelpBox(issue.Message, issue.Severity == IssueSeverity.Error ? HelpBoxMessageType.Error : HelpBoxMessageType.Warning));
        }

        // ── what the project has ──

        public void Refresh()
        {
            if (_builds == null || _settings == null) return;
            var catalogs = CatalogLocator.FindAll();
            var builds = BuildListing.FindAll(CatalogLocator.HashesByProject());

            _builds.Clear();
            if (builds.Count == 0)
                _builds.Add(new HelpBox("No .lorebuild file in the project. Build the project in Loreman (the hammer on its card), then add the file here.", HelpBoxMessageType.Info));
            foreach (var build in builds) _builds.Add(BuildCard(build));

            ShowIssues();
            ShowLanguages(builds);
            ShowDialogues(catalogs);
            ShowItems();
            ShowQuests();
            ShowNpcs();
        }

        private VisualElement BuildCard(BuildInfo build)
        {
            var card = Card();
            var head = new VisualElement { style = { flexDirection = FlexDirection.Row, justifyContent = Justify.SpaceBetween } };
            head.Add(new Label(string.IsNullOrEmpty(build.ProjectName) ? build.FileName : build.ProjectName) { style = { unityFontStyleAndWeight = FontStyle.Bold } });
            if (build.Error == null)
                head.Add(new Label(build.IsSynced ? "● synced" : "○ not synced") { style = { color = build.IsSynced ? new Color(0.35f, 0.75f, 0.4f) : new Color(0.9f, 0.65f, 0.2f) } });
            card.Add(head);

            if (build.Error != null)
            {
                card.Add(new HelpBox(build.Error, HelpBoxMessageType.Error));
            }
            else
            {
                card.Add(new Label($"{build.AssetPath}\nBuilt {build.BuiltAt}\n{build.Dialogues} dialogue(s) · {build.Items} item(s) · {build.Quests} quest(s) · {build.Speakers} speaker(s) · {build.Languages.Count} language(s)")
                    { style = { opacity = 0.75f, whiteSpace = WhiteSpace.Normal } });
            }

            var row = new VisualElement { style = { flexDirection = FlexDirection.Row, marginTop = 4 } };
            var path = build.AssetPath;
            row.Add(new Button(() => Sync(path, false)) { text = build.IsSynced ? "Sync again" : "Sync" });
            row.Add(new Button(() => Sync(path, true)) { text = "Force sync", tooltip = "Remakes every dialogue, even the ones that did not change." });
            row.Add(new Button(() => EditorGUIUtility.PingObject(AssetDatabase.LoadMainAssetAtPath(path))) { text = "Show" });
            card.Add(row);
            return card;
        }

        private void ShowLanguages(IReadOnlyList<BuildInfo> builds)
        {
            if (_languages == null) return;
            _languages.Clear();
            var readable = builds.Where(b => b.Error == null).ToList();
            if (readable.Count == 0)
            {
                _languages.Add(new Label("The languages appear when there is a build.") { style = { opacity = 0.7f } });
                return;
            }

            var existing = LocalizationEditorSettings.GetLocales().Select(l => l.Identifier.Code).ToHashSet();
            foreach (var build in readable)
            {
                // with several builds each one has its own list, under its name
                if (readable.Count > 1)
                    _languages.Add(new Label(string.IsNullOrEmpty(build.ProjectName) ? build.FileName : build.ProjectName) { style = { unityFontStyleAndWeight = FontStyle.Bold, marginTop = 4 } });
                ShowLanguageRows(build, existing);
            }
        }

        private void ShowLanguageRows(BuildInfo build, HashSet<string> existing)
        {
            foreach (var row in LanguageRows.Build(build.Languages, build.BaseLanguage, _settings.LocaleMap(), existing))
            {
                var line = new VisualElement { style = { flexDirection = FlexDirection.Row, alignItems = Align.Center, marginBottom = 2 } };
                line.Add(new Label(row.LoremanCode + (row.IsBase ? "  (base)" : string.Empty)) { style = { width = 110 } });
                line.Add(new Label("→ " + row.UnityCode + (row.IsMapped ? "  (mapped)" : string.Empty)) { style = { width = 130 } });
                line.Add(new Label(row.LocaleExists ? "locale ready" : "locale will be made") { style = { width = 130, opacity = 0.75f } });
                var bar = new ProgressBar { value = row.Progress * 100f, title = $"{row.Translated}/{row.Total}" + (row.Stale > 0 ? $" · {row.Stale} out of date" : string.Empty) };
                bar.style.flexGrow = 1;
                line.Add(bar);
                _languages.Add(line);
            }
        }

        private void ShowLanguages() => ShowLanguages(BuildListing.FindAll(CatalogLocator.HashesByProject()));

        private void ShowDialogues(IReadOnlyList<DialogueCatalog> catalogs)
        {
            _dialogues.Clear();
            if (catalogs.Count == 0)
            {
                _dialogues.Add(new Label("Nothing is synced yet.") { style = { opacity = 0.7f } });
                return;
            }
            var all = DialogueSearch.Entries(catalogs);
            var shown = all;
            var summary = new Label { style = { marginBottom = 2, opacity = 0.75f } };
            var list = new ListView(shown, 20, () => new Label(), (element, i) =>
            {
                var d = shown[i];
                ((Label)element).text = $"{d.FullName}   ({d.Nodes} nodes)";
            })
            {
                selectionType = SelectionType.None,
                showBorder = true,
            };

            void Show(string query)
            {
                shown = DialogueSearch.Filter(all, query);
                list.itemsSource = shown;
                list.style.height = Mathf.Clamp(shown.Count * 20 + 4, 44, 220);
                list.Rebuild();
                summary.text = string.IsNullOrWhiteSpace(query)
                    ? $"{all.Count} dialogue(s) in {catalogs.Count} build(s)"
                    : $"{shown.Count} of {all.Count} dialogue(s)";
            }

            var search = new ToolbarSearchField { style = { width = Length.Auto(), marginBottom = 4 } };
            search.RegisterValueChangedCallback(e => Show(e.newValue));
            _dialogues.Add(search);
            _dialogues.Add(summary);
            _dialogues.Add(list);
            Show(string.Empty);
        }

        private void ShowItems()
        {
            ItemLocator.Invalidate();
            _items.Clear();
            var all = ItemLocator.FindAll();
            if (all.Count == 0)
            {
                _items.Add(new Label("No items synced. Build the project in Loreman with the items included.") { style = { opacity = 0.7f } });
                return;
            }
            var shown = all;
            var summary = new Label { style = { marginBottom = 2, opacity = 0.75f } };
            var list = new ListView(shown, 26, () =>
            {
                var row = new VisualElement { style = { flexDirection = FlexDirection.Row, alignItems = Align.Center } };
                row.Add(new Image { name = "icon", scaleMode = ScaleMode.ScaleToFit, style = { width = 22, height = 22, marginRight = 6 } });
                row.Add(new Label { name = "text" });
                return row;
            }, (element, i) =>
            {
                var item = shown[i];
                element.Q<Image>("icon").sprite = item.IconPath.Length > 0 ? AssetDatabase.LoadAssetAtPath<Sprite>(item.IconPath) : null;
                element.Q<Label>("text").text = item.FullName;
            })
            {
                selectionType = SelectionType.None,
                showBorder = true,
            };

            void Show(string query)
            {
                shown = ItemSearch.Filter(all, query);
                list.itemsSource = shown;
                list.style.height = Mathf.Clamp(shown.Count * 26 + 4, 56, 260);
                list.Rebuild();
                summary.text = string.IsNullOrWhiteSpace(query) ? $"{all.Count} item(s)" : $"{shown.Count} of {all.Count} item(s)";
            }

            var search = new ToolbarSearchField { style = { width = Length.Auto(), marginBottom = 4 } };
            search.RegisterValueChangedCallback(e => Show(e.newValue));
            _items.Add(search);
            _items.Add(summary);
            _items.Add(list);
            Show(string.Empty);
        }

        private void ShowQuests()
        {
            QuestLocator.Invalidate();
            _quests.Clear();
            var chains = QuestLocator.FindChains();
            if (chains.Count == 0)
            {
                _quests.Add(new Label("No quests synced. Build the project in Loreman with the quests included.") { style = { opacity = 0.7f } });
                return;
            }
            var all = QuestLocator.FindQuests();
            var shown = all;
            var summary = new Label { style = { marginBottom = 2, opacity = 0.75f } };
            var list = new ListView(shown, 20, () => new Label(), (element, i) => ((Label)element).text = shown[i].FullName)
            {
                selectionType = SelectionType.None,
                showBorder = true,
            };

            void Show(string query)
            {
                shown = QuestSearch.Filter(all, query);
                list.itemsSource = shown;
                list.style.height = Mathf.Clamp(shown.Count * 20 + 4, 44, 220);
                list.Rebuild();
                summary.text = string.IsNullOrWhiteSpace(query) ? $"{all.Count} quest(s) in {chains.Count} chain(s)" : $"{shown.Count} of {all.Count} quest(s)";
            }

            var search = new ToolbarSearchField { style = { width = Length.Auto(), marginBottom = 4 } };
            search.RegisterValueChangedCallback(e => Show(e.newValue));
            _quests.Add(search);
            _quests.Add(summary);
            _quests.Add(list);
            Show(string.Empty);
        }

        private void ShowNpcs()
        {
            NpcLocator.Invalidate();
            _npcs.Clear();
            var catalogs = NpcLocator.FindCatalogs();
            if (catalogs.Count == 0)
            {
                _npcs.Add(new Label("No NPCs synced. Build the project in Loreman with the NPCs included.") { style = { opacity = 0.7f } });
                return;
            }
            foreach (var (_, catalog) in catalogs) _npcs.Add(NpcCard(catalog, catalogs.Count > 1));

            var all = NpcLocator.FindAll();
            var shown = all;
            var summary = new Label { style = { marginBottom = 2, opacity = 0.75f } };
            var list = new ListView(shown, 20, () => new Label(), (element, i) => ((Label)element).text = shown[i].FullName + (shown[i].Info.Length > 0 ? "   (" + shown[i].Info + ")" : string.Empty))
            {
                selectionType = SelectionType.None,
                showBorder = true,
            };

            void Show(string query)
            {
                shown = NpcSearch.Filter(all, query);
                list.itemsSource = shown;
                list.style.height = Mathf.Clamp(shown.Count * 20 + 4, 44, 220);
                list.Rebuild();
                summary.text = string.IsNullOrWhiteSpace(query) ? $"{all.Count} NPC(s)" : $"{shown.Count} of {all.Count} NPC(s)";
            }

            var search = new ToolbarSearchField { style = { width = Length.Auto(), marginBottom = 4 } };
            search.RegisterValueChangedCallback(e => Show(e.newValue));
            _npcs.Add(search);
            _npcs.Add(summary);
            _npcs.Add(list);
            Show(string.Empty);
        }

        /// <summary>One project's NPCs: what is in the build, the commands of the code generator, and the table “declaration — class — status”.</summary>
        private VisualElement NpcCard(Loreman.Npc.NpcCatalog catalog, bool severalProjects)
        {
            var card = Card();
            if (severalProjects)
                card.Add(new Label(string.IsNullOrEmpty(catalog.ProjectName) ? "Project" : catalog.ProjectName) { style = { unityFontStyleAndWeight = FontStyle.Bold } });
            NpcBuildData data;
            try
            {
                data = catalog.Data;
            }
            catch (DialogueFormatException e)
            {
                card.Add(new HelpBox("The NPC data is damaged: " + e.Message + " Sync the build again.", HelpBoxMessageType.Error));
                return card;
            }

            card.Add(new Label($"{data.Npcs.Count} NPC(s) · {data.Programs.Count} brain program(s) · {data.Actions.Count} action(s), {data.Queries.Count} query(ies), {data.Events.Count} event(s), {data.Markers.Count} marker(s) · {catalog.ByteCount / 1024f:0.#} KB")
                { style = { opacity = 0.75f, whiteSpace = WhiteSpace.Normal, marginBottom = 4 } });

            var remark = NpcCodegenEditor.Remark(_settings, catalog);
            if (remark != null) card.Add(new HelpBox(remark, HelpBoxMessageType.Warning));

            var row = new VisualElement { style = { flexDirection = FlexDirection.Row, flexWrap = Wrap.Wrap, marginBottom = 4 } };
            row.Add(new Button(() => RunCodegen(catalog, CodegenMode.Generate)) { text = "Generate code" });
            row.Add(new Button(() => RunCodegen(catalog, CodegenMode.ApplyRenames)) { text = "Apply renames", tooltip = "A rename in Loreman keeps the C# names. This makes them follow; the classes of your game that stand on the old names must be renamed by you." });
            row.Add(new Button(() => RunCodegen(catalog, CodegenMode.RebindIds)) { text = "Rebind ids", tooltip = "For a copy of a Loreman project (it has new ids): takes the code over to them, by the name and the shape of each declaration." });
            row.Add(new Button(() => RunCodegen(catalog, CodegenMode.CleanUp)) { text = "Clean up", tooltip = "Removes the base classes of deleted declarations, and your classes that stand on them when you did not change them." });
            card.Add(row);

            var report = NpcBindingTable.Check(data, catalog.ProjectGuid);
            if (report.Rows.Count == 0)
            {
                card.Add(new Label("The build declares nothing the game has to implement.") { style = { opacity = 0.7f } });
                return card;
            }
            card.Add(NpcTableRow("Declaration", "Class", "Status", null, true));
            foreach (var r in report.Rows)
            {
                var color = r.Status == NpcBindStatus.Ready ? new Color(0.35f, 0.75f, 0.4f)
                    : r.Status == NpcBindStatus.Rebound || r.Status == NpcBindStatus.Unused ? new Color(0.9f, 0.65f, 0.2f) : new Color(0.9f, 0.4f, 0.35f);
                var line = NpcTableRow((r.IsQuery ? "query " : "action ") + r.Name, r.ClassName ?? "—", NpcBindingTable.StatusText(r.Status), color, false);
                if (r.Message.Length > 0) line.tooltip = r.Message;
                card.Add(line);
            }
            return card;
        }

        private static VisualElement NpcTableRow(string declaration, string className, string status, Color? color, bool header)
        {
            var line = new VisualElement { style = { flexDirection = FlexDirection.Row, marginBottom = 1 } };
            var weight = header ? FontStyle.Bold : FontStyle.Normal;
            line.Add(new Label(declaration) { style = { width = Length.Percent(36), unityFontStyleAndWeight = weight, overflow = Overflow.Hidden } });
            line.Add(new Label(className) { style = { width = Length.Percent(32), unityFontStyleAndWeight = weight, overflow = Overflow.Hidden } });
            var statusLabel = new Label(status) { style = { flexGrow = 1, unityFontStyleAndWeight = weight } };
            if (color.HasValue) statusLabel.style.color = color.Value;
            line.Add(statusLabel);
            return line;
        }

        private void RunCodegen(Loreman.Npc.NpcCatalog catalog, CodegenMode mode)
        {
            var ok = NpcCodegenEditor.Generate(catalog, _settings, mode, true);
            _status.text = ok ? "NPC code: see the Console for what was done." : "NPC code: nothing was written, or it did not finish (see the Console).";
            Refresh();
        }

        // ── actions ──

        private void Sync(string assetPath, bool force)
        {
            var report = LoreBuildSync.SyncAsset(assetPath, force);
            _status.text = report == null ? "The sync did not finish: see the Console." : report.ToString();
            Refresh();
        }

        private void SyncAll()
        {
            var builds = LoreBuildSync.FindBuilds();
            if (builds.Length == 0)
            {
                _status.text = "No .lorebuild file in the project.";
                return;
            }
            foreach (var path in builds) Sync(path, false);
        }

        private void ImportBuild()
        {
            var picked = EditorUtility.OpenFilePanel("Choose a .lorebuild file made by Loreman", string.Empty, "lorebuild");
            if (string.IsNullOrEmpty(picked)) return;
            LoremanSettings.EnsureFolder(BuildsFolder);
            var target = BuildsFolder + "/" + Path.GetFileName(picked);
            File.Copy(picked, target, true);
            AssetDatabase.ImportAsset(target); // the postprocessor syncs it when the import is over
            _status.text = "Added " + target + ". It is synced now.";
        }

        // ── small pieces ──

        private static Label Title(string text) => new Label(text) { style = { fontSize = 16, unityFontStyleAndWeight = FontStyle.Bold, marginBottom = 4 } };

        private static Label Section(string text) => new Label(text) { style = { marginTop = 12, marginBottom = 4, unityFontStyleAndWeight = FontStyle.Bold, borderBottomWidth = 1, borderBottomColor = new Color(0.5f, 0.5f, 0.5f, 0.4f) } };

        private static VisualElement Card()
        {
            var card = new VisualElement();
            card.style.marginBottom = 4;
            card.style.paddingLeft = card.style.paddingRight = card.style.paddingTop = card.style.paddingBottom = 6;
            card.style.borderLeftWidth = card.style.borderRightWidth = card.style.borderTopWidth = card.style.borderBottomWidth = 1;
            card.style.borderLeftColor = card.style.borderRightColor = card.style.borderTopColor = card.style.borderBottomColor = new Color(0.5f, 0.5f, 0.5f, 0.4f);
            card.style.borderTopLeftRadius = card.style.borderTopRightRadius = card.style.borderBottomLeftRadius = card.style.borderBottomRightRadius = 4;
            return card;
        }
    }
}
