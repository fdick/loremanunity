using System.Collections.Generic;
using Loreman.Npc;
using UnityEditor;
using UnityEngine;

namespace Loreman.Dialogues.Editor
{
    /// <summary>
    /// Draws a <see cref="NpcReference"/> as a button with the name of the NPC. A click opens <see cref="NpcPickerWindow"/>: type to search, pick one. The × clears the field.
    /// </summary>
    [CustomPropertyDrawer(typeof(NpcReference))]
    public sealed class NpcReferenceDrawer : PropertyDrawer
    {
        private const float ClearWidth = 22f;

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label) => EditorGUIUtility.singleLineHeight;

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            var id = property.FindPropertyRelative("id");
            EditorGUI.BeginProperty(position, label, property);
            position = EditorGUI.PrefixLabel(position, label);

            var entries = NpcLocator.FindAll();
            if (entries.Count == 0)
            {
                EditorGUI.HelpBox(position, "No NPCs yet: add a .lorebuild file with NPCs (Tools → Loreman → Settings).", MessageType.Info);
                EditorGUI.EndProperty();
                return;
            }

            var text = NpcSearch.Label(entries, id.stringValue);
            var missing = text.StartsWith("(missing)");
            var hasValue = !string.IsNullOrEmpty(id.stringValue);

            var button = hasValue ? new Rect(position.x, position.y, position.width - ClearWidth - 2f, position.height) : position;
            var previousColor = GUI.color;
            if (missing) GUI.color = new Color(1f, 0.6f, 0.55f);
            var pressed = EditorGUI.DropdownButton(button, new GUIContent(text, missing ? "The project does not have it any more." : text), FocusType.Keyboard);
            GUI.color = previousColor;

            if (hasValue && GUI.Button(new Rect(button.xMax + 2f, position.y, ClearWidth, position.height), new GUIContent("×", "Clear"), EditorStyles.miniButton))
                Set(property.serializedObject, property, string.Empty);
            if (pressed) Open(button, property, entries, id.stringValue);
            EditorGUI.EndProperty();
        }

        private static void Open(Rect button, SerializedProperty property, IReadOnlyList<NpcEntry> entries, string current)
        {
            // The list is another window: by the time something is picked this property is gone, so what is needed to find it again is kept.
            var targets = property.serializedObject.targetObjects;
            var path = property.propertyPath;
            NpcPickerWindow.Show(button, entries, current, picked =>
            {
                var so = new SerializedObject(targets);
                var field = so.FindProperty(path);
                if (field != null) Set(so, field, picked);
            });
        }

        private static void Set(SerializedObject so, SerializedProperty property, string id)
        {
            so.Update();
            property.FindPropertyRelative("id").stringValue = id;
            so.ApplyModifiedProperties();
        }
    }
}
