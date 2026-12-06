using System;
using System.Collections.Generic;
using System.Linq;
using Loreman.Npc;
using UnityEditor;
using UnityEngine;

namespace Loreman.Dialogues.Editor
{
    /// <summary>The markers the importer made, for the picker of a marker and for the labels of the scene (the list is kept for a second).</summary>
    internal static class NpcMarkerLocator
    {
        private static List<NpcMarkerDeclaration> _markers;
        private static double _cachedAt;

        public static void Invalidate() => _markers = null;

        public static IReadOnlyList<NpcMarkerDeclaration> FindAll()
        {
            if (_markers != null && EditorApplication.timeSinceStartup - _cachedAt < 1.0) return _markers;
            var found = new List<NpcMarkerDeclaration>();
            foreach (var (_, catalog) in NpcLocator.FindCatalogs())
            {
                try
                {
                    foreach (var marker in catalog.Data.Markers)
                        if (found.All(m => m.Id != marker.Id)) found.Add(marker);
                }
                catch (DialogueFormatException)
                {
                    // a damaged catalog lists nothing; the next sync makes it again
                }
            }
            _markers = found.OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToList();
            _cachedAt = EditorApplication.timeSinceStartup;
            return _markers;
        }

        public static string NameOf(Guid id)
        {
            foreach (var marker in FindAll())
                if (marker.Id == id) return marker.Name;
            return null;
        }
    }

    /// <summary>Draws an <see cref="NpcMarkerReference"/> as a list of the markers Loreman declares (there are few: a menu is enough).</summary>
    [CustomPropertyDrawer(typeof(NpcMarkerReference))]
    public sealed class NpcMarkerReferenceDrawer : PropertyDrawer
    {
        public override float GetPropertyHeight(SerializedProperty property, GUIContent label) => EditorGUIUtility.singleLineHeight;

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            var id = property.FindPropertyRelative("id");
            EditorGUI.BeginProperty(position, label, property);
            position = EditorGUI.PrefixLabel(position, label);
            var markers = NpcMarkerLocator.FindAll();
            if (markers.Count == 0)
            {
                EditorGUI.HelpBox(position, "No markers yet: add a .lorebuild with NPCs (Tools → Loreman → Window).", MessageType.Info);
                EditorGUI.EndProperty();
                return;
            }

            var name = string.IsNullOrEmpty(id.stringValue) ? "(none)" : NpcMarkerLocator.NameOf(Guid.TryParse(id.stringValue, out var guid) ? guid : Guid.Empty) ?? "(missing) " + id.stringValue;
            var previous = GUI.color;
            if (name.StartsWith("(missing)")) GUI.color = new Color(1f, 0.6f, 0.55f);
            var pressed = EditorGUI.DropdownButton(position, new GUIContent(name), FocusType.Keyboard);
            GUI.color = previous;
            if (pressed)
            {
                var targets = property.serializedObject.targetObjects;
                var path = property.propertyPath;
                var menu = new GenericMenu();
                menu.AddItem(new GUIContent("(none)"), string.IsNullOrEmpty(id.stringValue), () => Set(targets, path, string.Empty));
                foreach (var marker in markers)
                {
                    var value = marker.Id.ToString("D");
                    menu.AddItem(new GUIContent(marker.Name), value == id.stringValue, () => Set(targets, path, value));
                }
                menu.DropDown(position);
            }
            EditorGUI.EndProperty();
        }

        private static void Set(UnityEngine.Object[] targets, string path, string id)
        {
            var so = new SerializedObject(targets);
            var field = so.FindProperty(path);
            if (field == null) return;
            field.FindPropertyRelative("id").stringValue = id;
            so.ApplyModifiedProperties();
        }
    }

    /// <summary>The inspector of an <see cref="NpcMarker"/>: the marker picker, and what is wrong with it.</summary>
    [CustomEditor(typeof(NpcMarker))]
    public sealed class NpcMarkerEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();
            var marker = (NpcMarker)target;
            if (marker.Id == Guid.Empty) EditorGUILayout.HelpBox("Pick the marker of Loreman this place is: an NPC that is sent to the marker goes here.", MessageType.Info);
            else if (NpcMarkerLocator.FindAll().Count > 0 && NpcMarkerLocator.NameOf(marker.Id) == null)
                EditorGUILayout.HelpBox("The project does not declare this marker any more (deleted in Loreman?).", MessageType.Warning);
        }
    }

    /// <summary>What the scene view shows of the NPCs: a marker is a ring with its name; a selected NPC is joined to the objects bound to its markers.</summary>
    internal static class NpcGizmos
    {
        private static readonly Color MarkerColor = new Color(0.35f, 0.85f, 0.9f);
        private static readonly Color BindColor = new Color(1f, 0.85f, 0.3f);

        [DrawGizmo(GizmoType.Selected | GizmoType.NonSelected | GizmoType.Pickable)]
        private static void DrawMarker(NpcMarker marker, GizmoType type)
        {
            var p = marker.transform.position;
            Gizmos.color = MarkerColor;
            Gizmos.DrawWireSphere(p, 0.25f);
            Gizmos.DrawLine(p, p + Vector3.up * 0.8f);
            var name = marker.Id == Guid.Empty ? "(no marker)" : NpcMarkerLocator.NameOf(marker.Id) ?? marker.Id.ToString("D");
            Handles.Label(p + Vector3.up * 0.9f, name);
        }

        [DrawGizmo(GizmoType.Selected | GizmoType.NonSelected | GizmoType.Pickable)]
        private static void DrawBrain(NpcBrain brain, GizmoType type)
        {
            var p = brain.transform.position;
            Gizmos.color = BindColor;
            Gizmos.DrawWireSphere(p + Vector3.up * 1.2f, 0.12f); // a small mark above the NPC: here is one
            if ((type & GizmoType.Selected) == 0) return;
            foreach (var binding in brain.Markers)
            {
                if (binding.Target == null) continue;
                Gizmos.DrawLine(p, binding.Target.position);
                Handles.Label(binding.Target.position + Vector3.up * 0.3f, string.IsNullOrEmpty(binding.MarkerName) ? NpcMarkerLocator.NameOf(binding.Marker.Guid) ?? "marker" : binding.MarkerName);
            }
        }
    }

    /// <summary>The menus: NPCs and markers in the scene, and the check of a scene.</summary>
    internal static class NpcSceneMenu
    {
        [MenuItem("GameObject/Loreman/NPC", false, 10)]
        private static void CreateNpc(MenuCommand command)
        {
            var made = new GameObject("NPC");
            GameObjectUtility.SetParentAndAlign(made, command.context as GameObject);
            Undo.RegisterCreatedObjectUndo(made, "Create NPC");
            Undo.AddComponent<TransformMovement>(made);
            Undo.AddComponent<NpcBrain>(made); // it makes its instance id
            Selection.activeGameObject = made;
        }

        [MenuItem("GameObject/Loreman/NPC Marker", false, 11)]
        private static void CreateMarker(MenuCommand command)
        {
            var made = new GameObject("NPC Marker");
            GameObjectUtility.SetParentAndAlign(made, command.context as GameObject);
            Undo.RegisterCreatedObjectUndo(made, "Create NPC Marker");
            Undo.AddComponent<NpcMarker>(made);
            Selection.activeGameObject = made;
        }

        [MenuItem("Tools/Loreman/NPC/Check Scene", false, 1110)]
        private static void CheckScene() => Report(NpcSceneValidator.ValidateOpenScenes());

        internal static int Report(IReadOnlyList<NpcProblem> problems)
        {
            if (problems.Count == 0)
            {
                Debug.Log("Loreman: the NPCs and markers of the open scenes have no problems.");
                return 0;
            }
            foreach (var problem in problems)
            {
                var message = "Loreman: " + problem.Message;
                if (problem.Severity == NpcProblemSeverity.Error) Debug.LogError(message, problem.Context);
                else if (problem.Severity == NpcProblemSeverity.Warning) Debug.LogWarning(message, problem.Context);
                else Debug.Log(message, problem.Context);
            }
            return problems.Count;
        }
    }
}
