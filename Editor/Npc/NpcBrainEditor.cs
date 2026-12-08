using System;
using System.Collections.Generic;
using System.Linq;
using Loreman.Npc;
using UnityEditor;
using UnityEngine;

namespace Loreman.Dialogues.Editor
{
    /// <summary>
    /// The inspector of an <see cref="NpcBrain"/>: the NPC (a list with a search box), its parameters with a row to customize each, the markers its brain needs with what stands for each in the scene,
    /// the classes the game has for its actions, and in Play Mode where the NPC is. What is wrong is said at the top; <see cref="NpcBrainInspection"/> works it out, this class only draws.
    /// </summary>
    [CustomEditor(typeof(NpcBrain))]
    public sealed class NpcBrainEditor : UnityEditor.Editor
    {
        /// <summary>Where the inspector finds the NPCs (the catalogs of the project; a test gives its own).</summary>
        internal static Func<INpcLookup> LookupFactory = () => new ProjectNpcLookup();

        private SerializedProperty _npc;
        private SerializedProperty _tickClass;
        private SerializedProperty _keepState;
        private SerializedProperty _onSpawned;
        private SerializedProperty _onStateEntered;
        private NpcBrainInspection _inspection;
        private INpcLookup _lookup;
        private HashSet<Guid> _sceneMarkers;
        private double _lookedAt = -10;
        private bool _showParams = true;
        private bool _showMarkers = true;
        private bool _showClasses;
        private bool _showEvents;

        private void OnEnable()
        {
            _npc = serializedObject.FindProperty("npc");
            _tickClass = serializedObject.FindProperty("tickClass");
            _keepState = serializedObject.FindProperty("keepStateWhenDisabled");
            _onSpawned = serializedObject.FindProperty("onSpawned");
            _onStateEntered = serializedObject.FindProperty("onStateEntered");
            _lookedAt = -10;
        }

        public override bool RequiresConstantRepaint() => Application.isPlaying;

        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            var brain = (NpcBrain)target;

            // the catalogs and the scene are looked through once a second, not on every repaint
            if (_lookup == null || EditorApplication.timeSinceStartup - _lookedAt > 1.0)
            {
                _lookup = LookupFactory();
                _sceneMarkers = new HashSet<Guid>(UnityEngine.Object.FindObjectsByType<NpcMarker>(FindObjectsInactive.Include, FindObjectsSortMode.None).Where(m => m.Id != Guid.Empty).Select(m => m.Id));
                _lookedAt = EditorApplication.timeSinceStartup;
            }
            _inspection = NpcBrainInspection.Of(brain, _lookup, _sceneMarkers);

            DrawStatus(brain);
            EditorGUILayout.PropertyField(_npc);
            DrawInstanceId(brain);
            DrawTickClass(brain);
            EditorGUILayout.PropertyField(_keepState);
            serializedObject.ApplyModifiedProperties();

            if (_inspection.Found != null)
            {
                DrawParameters(brain);
                DrawMarkers(brain);
                DrawClasses();
            }
            DrawEvents();
            if (Application.isPlaying) DrawRuntime(brain);
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.FlexibleSpace();
                if (GUILayout.Button(new GUIContent("Open in NPC Monitor", "Opens the NPC Monitor on this NPC: in Play Mode its state machine as it runs, before it the problems of this object."), GUILayout.Width(160)))
                    BrainMonitorWindow.Open(brain);
            }
        }

        // ── what is wrong ──

        private void DrawStatus(NpcBrain brain)
        {
            if (!_inspection.HasCatalogs)
            {
                EditorGUILayout.HelpBox("No NPCs are imported in this project. Add a .lorebuild that has NPCs and sync it (Tools → Loreman → Settings): the NPCs are then listed here.", MessageType.Info);
                return;
            }
            if (!_inspection.IsPicked) EditorGUILayout.HelpBox("Pick the NPC of Loreman this object is.", MessageType.Info);
            else if (_inspection.IsMissing)
                EditorGUILayout.HelpBox("The NPC " + brain.Npc + " is not in the project: it was deleted in Loreman, or is a draft that the build leaves out, or the build is not synced. Nothing is spawned.", MessageType.Error);
            foreach (var problem in _inspection.Problems)
            {
                var text = problem.Message;
                var cut = text.IndexOf(": ", StringComparison.Ordinal);
                if (cut >= 0) text = char.ToUpperInvariant(text[cut + 2]) + text.Substring(cut + 3);
                EditorGUILayout.HelpBox(text, problem.Severity == NpcProblemSeverity.Error ? MessageType.Error : problem.Severity == NpcProblemSeverity.Warning ? MessageType.Warning : MessageType.Info);
            }
        }

        private void DrawInstanceId(NpcBrain brain)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                var shown = EditorUtility.IsPersistent(brain) ? "(made for each copy in a scene)" : string.IsNullOrEmpty(brain.InstanceId) ? "(none yet)" : brain.InstanceId;
                EditorGUILayout.PrefixLabel(new GUIContent("Instance Id", "Names this NPC in a saved game. A copy of the object gets another one."));
                EditorGUILayout.SelectableLabel(shown, EditorStyles.textField, GUILayout.Height(EditorGUIUtility.singleLineHeight));
                using (new EditorGUI.DisabledScope(EditorUtility.IsPersistent(brain) || Application.isPlaying))
                {
                    if (GUILayout.Button(new GUIContent("New", "Gives this NPC another id: a saved game no longer finds the old one."), EditorStyles.miniButton, GUILayout.Width(40)))
                    {
                        Undo.RecordObject(brain, "New NPC id");
                        brain.SetInstanceId(Guid.NewGuid().ToString("D"));
                        brain.EnsureEditorId();
                        EditorUtility.SetDirty(brain);
                        PrefabUtility.RecordPrefabInstancePropertyModifications(brain);
                    }
                }
            }
        }

        private void DrawTickClass(NpcBrain brain)
        {
            EditorGUILayout.PropertyField(_tickClass, new GUIContent("Update Rate", _tickClass.tooltip));
            if (_tickClass.enumValueIndex == (int)NpcStartClass.FromNpc && _inspection.Found != null)
            {
                var named = _inspection.Found.Npc.TickClass;
                EditorGUILayout.LabelField(" ", named.HasValue ? "Loreman says: " + named.Value : "Loreman says nothing: Active", EditorStyles.miniLabel);
            }
        }

        // ── parameters ──

        private void DrawParameters(NpcBrain brain)
        {
            if (_inspection.Params.Count == 0) return;
            _showParams = EditorGUILayout.BeginFoldoutHeaderGroup(_showParams, "Parameters (" + _inspection.Params.Count(r => r.Override != null) + " customized)");
            if (_showParams)
            {
                foreach (var row in _inspection.Params) DrawParameter(brain, row);
            }
            EditorGUILayout.EndFoldoutHeaderGroup();
        }

        private void DrawParameter(NpcBrain brain, NpcParamRow row)
        {
            var type = row.Variable.Type;
            var label = new GUIContent(row.Variable.Name, row.Variable.Path + " : " + type);
            using (new EditorGUILayout.HorizontalScope())
            {
                var overridden = row.Override != null;
                var supported = NpcParamOverride.IsSupported(type);
                using (new EditorGUI.DisabledScope(!supported || Application.isPlaying))
                {
                    var now = EditorGUILayout.Toggle(overridden, GUILayout.Width(16));
                    if (now != overridden)
                    {
                        Undo.RecordObject(brain, (now ? "Customize " : "Revert ") + row.Variable.Name);
                        if (now) brain.Parameters.Add(NpcParamOverride.Of(row.Variable, row.Given));
                        else brain.Parameters.RemoveAt(row.OverrideIndex);
                        Touch(brain);
                    }
                }
                if (!supported)
                {
                    EditorGUILayout.LabelField(label, new GUIContent(Describe(row.Given, row.Variable.Type) + (type == NpcValueType.Line ? " (a line: change it in Loreman)" : string.Empty)));
                    return;
                }
                if (!overridden)
                {
                    EditorGUILayout.LabelField(label, new GUIContent(Describe(row.Given, type), "From Loreman. Tick to customize, untick to revert."));
                    return;
                }
                using (new EditorGUI.DisabledScope(Application.isPlaying))
                {
                    row.Override.TryGetValue(out var current);
                    EditorGUI.BeginChangeCheck();
                    var edited = ValueField(label, type, current);
                    if (EditorGUI.EndChangeCheck())
                    {
                        Undo.RecordObject(brain, "Edit " + row.Variable.Name);
                        row.Override.Set(edited);
                        Touch(brain);
                    }
                }
            }
        }

        private NpcValue ValueField(GUIContent label, NpcValueType type, NpcValue current)
        {
            switch (type)
            {
                case NpcValueType.Bool: return NpcValue.Bool(EditorGUILayout.Toggle(label, current.AsBool));
                case NpcValueType.Int: return NpcValue.Int(EditorGUILayout.IntField(label, current.AsInt));
                case NpcValueType.Enum: return NpcValue.Enum(EditorGUILayout.IntField(label, current.AsInt));
                case NpcValueType.Float: return NpcValue.Float(EditorGUILayout.FloatField(label, current.AsFloat));
                case NpcValueType.Duration: return NpcValue.Duration(EditorGUILayout.FloatField(label, current.AsFloat));
                case NpcValueType.Text: return NpcValue.Text(EditorGUILayout.TextField(label, current.AsText));
                case NpcValueType.Position: return NpcValue.Position(EditorGUILayout.Vector3Field(label, current.AsPosition.ToVector3()).ToNpc());
                case NpcValueType.Entity: return NpcValue.Entity(EditorGUILayout.ObjectField(label, current.AsEntity as UnityEngine.Object, typeof(UnityEngine.Object), true));
                case NpcValueType.Marker: return MarkerField(label, current);
                default:
                    var text = EditorGUILayout.TextField(label, current.AsId == Guid.Empty ? string.Empty : current.AsId.ToString("D"));
                    return string.IsNullOrEmpty(text) ? NpcValue.Zero(type) : Guid.TryParse(text, out var id) ? NpcValue.Ref(type, id) : current;
            }
        }

        private NpcValue MarkerField(GUIContent label, NpcValue current)
        {
            var markers = _inspection.Found.Data.Markers;
            var names = new List<string> { "(none)" };
            names.AddRange(markers.Select(m => m.Name));
            var at = 0;
            for (var i = 0; i < markers.Count; i++)
                if (markers[i].Id == current.AsId) at = i + 1;
            var picked = EditorGUILayout.Popup(label, at, names.ToArray());
            return picked == 0 ? NpcValue.Zero(NpcValueType.Marker) : NpcValue.Marker(markers[picked - 1].Id);
        }

        private string Describe(NpcValue value, NpcValueType type)
        {
            if (type == NpcValueType.Marker)
            {
                var marker = _inspection.Found.Data.Markers.FirstOrDefault(m => m.Id == value.AsId);
                return marker != null ? marker.Name : value.AsId == Guid.Empty ? "(none)" : value.AsId.ToString("D");
            }
            return value.ToString();
        }

        // ── markers ──

        private void DrawMarkers(NpcBrain brain)
        {
            if (_inspection.Markers.Count == 0) return;
            var missing = _inspection.Markers.Count(r => !r.Unused && (r.Status == NpcMarkerStatus.Missing || r.Status == NpcMarkerStatus.EmptyBinding));
            _showMarkers = EditorGUILayout.BeginFoldoutHeaderGroup(_showMarkers, "Markers" + (missing > 0 ? " (" + missing + " without an object)" : string.Empty));
            if (_showMarkers)
            {
                foreach (var row in _inspection.Markers) DrawMarker(brain, row);
                EditorGUILayout.LabelField("A marker without an object here is the place of an NPC Marker of the scene that has it, if there is one.", EditorStyles.miniLabel);
            }
            EditorGUILayout.EndFoldoutHeaderGroup();
        }

        private void DrawMarker(NpcBrain brain, NpcMarkerRow row)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                var previous = GUI.color;
                if (!row.Unused && (row.Status == NpcMarkerStatus.Missing || row.Status == NpcMarkerStatus.EmptyBinding)) GUI.color = new Color(1f, 0.75f, 0.45f);
                var current = row.BindingIndex >= 0 ? brain.Markers[row.BindingIndex].Target : null;
                EditorGUI.BeginChangeCheck();
                var picked = (Transform)EditorGUILayout.ObjectField(new GUIContent(row.Name + (row.Unused ? " (unused)" : string.Empty), NpcBrainInspection.StatusText(row.Status)), current, typeof(Transform), true);
                GUI.color = previous;
                if (EditorGUI.EndChangeCheck())
                {
                    Undo.RecordObject(brain, "Bind " + row.Name);
                    if (row.BindingIndex >= 0) brain.Markers[row.BindingIndex] = new NpcMarkerBinding(row.Id, picked, row.Name);
                    else brain.Markers.Add(new NpcMarkerBinding(row.Id, picked, row.Name));
                    Touch(brain);
                }
                GUILayout.Label(NpcBrainInspection.StatusText(row.Status), EditorStyles.miniLabel, GUILayout.Width(row.Status == NpcMarkerStatus.InScene ? 130 : 90));
                if (row.BindingIndex >= 0 && GUILayout.Button(new GUIContent("×", "Remove the binding"), EditorStyles.miniButton, GUILayout.Width(22)))
                {
                    Undo.RecordObject(brain, "Unbind " + row.Name);
                    brain.Markers.RemoveAt(row.BindingIndex);
                    Touch(brain);
                }
            }
        }

        // ── classes and events ──

        private void DrawClasses()
        {
            if (_inspection.Classes.Count == 0) return;
            var bad = _inspection.Classes.Count(r => !r.Works);
            _showClasses = EditorGUILayout.BeginFoldoutHeaderGroup(_showClasses || bad > 0, "Game classes" + (bad > 0 ? " (" + bad + " missing)" : string.Empty));
            if (_showClasses || bad > 0)
            {
                foreach (var row in _inspection.Classes)
                    EditorGUILayout.LabelField((row.IsQuery ? "query " : "action ") + row.Name, (row.ClassName ?? "no class") + " — " + NpcBindingTable.StatusText(row.Status), row.Works ? EditorStyles.label : EditorStyles.boldLabel);
            }
            EditorGUILayout.EndFoldoutHeaderGroup();
        }

        private void DrawEvents()
        {
            _showEvents = EditorGUILayout.BeginFoldoutHeaderGroup(_showEvents, "Events");
            if (_showEvents)
            {
                serializedObject.Update();
                EditorGUILayout.PropertyField(_onSpawned);
                EditorGUILayout.PropertyField(_onStateEntered);
                serializedObject.ApplyModifiedProperties();
            }
            EditorGUILayout.EndFoldoutHeaderGroup();
        }

        private static void DrawRuntime(NpcBrain brain)
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Running", EditorStyles.boldLabel);
            if (!brain.IsSpawned)
            {
                EditorGUILayout.LabelField("Not spawned yet (the NPCs load on their own time, and a disabled object has none).", EditorStyles.wordWrappedMiniLabel);
                return;
            }
            var instance = brain.Instance;
            EditorGUILayout.LabelField("State", instance.DescribeActive());
            EditorGUI.BeginChangeCheck();
            var tick = (NpcTickClass)EditorGUILayout.EnumPopup("Update Rate", instance.TickClass);
            if (EditorGUI.EndChangeCheck()) instance.TickClass = tick;
            EditorGUILayout.LabelField("Events waiting", instance.PendingEvents.ToString());
        }

        // direct edits of the component (not through the serialized properties): the scene is dirty, and a prefab instance remembers it
        private static void Touch(NpcBrain brain)
        {
            EditorUtility.SetDirty(brain);
            PrefabUtility.RecordPrefabInstancePropertyModifications(brain);
        }
    }
}
