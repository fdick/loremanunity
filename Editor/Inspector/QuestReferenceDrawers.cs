using System.Collections.Generic;
using Loreman.Quests;
using UnityEditor;
using UnityEngine;

namespace Loreman.Dialogues.Editor
{
    /// <summary>
    /// Draws a reference to a quest or a chain as a button with its name. A click opens <see cref="QuestPickerWindow"/>: type to search, pick one. The × clears the field.
    /// </summary>
    public abstract class QuestEntryDrawer : PropertyDrawer
    {
        private const float ClearWidth = 22f;

        /// <summary>The field is a chain (else a quest).</summary>
        protected abstract bool Chains { get; }

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label) => EditorGUIUtility.singleLineHeight;

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            var id = property.FindPropertyRelative("id");
            EditorGUI.BeginProperty(position, label, property);
            position = EditorGUI.PrefixLabel(position, label);

            var entries = Chains ? QuestLocator.FindChains() : QuestLocator.FindQuests();
            if (entries.Count == 0)
            {
                EditorGUI.HelpBox(position, "No quests yet: add a .lorebuild file with quests (Tools → Loreman → Settings).", MessageType.Info);
                EditorGUI.EndProperty();
                return;
            }

            var text = QuestSearch.Label(entries, id.stringValue);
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

        private void Open(Rect button, SerializedProperty property, IReadOnlyList<QuestEntry> entries, string current)
        {
            // The list is another window: by the time something is picked this property is gone, so what is needed to find it again is kept.
            var targets = property.serializedObject.targetObjects;
            var path = property.propertyPath;
            QuestPickerWindow.Show(button, Chains, entries, current, picked =>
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

    [CustomPropertyDrawer(typeof(QuestReference))]
    public sealed class QuestReferenceDrawer : QuestEntryDrawer
    {
        protected override bool Chains => false;
    }

    [CustomPropertyDrawer(typeof(QuestChainReference))]
    public sealed class QuestChainReferenceDrawer : QuestEntryDrawer
    {
        protected override bool Chains => true;
    }

    /// <summary>The command of a trigger: the action, and under it the chain or the quest, whichever the action is done to.</summary>
    [CustomPropertyDrawer(typeof(QuestCommand))]
    public sealed class QuestCommandDrawer : PropertyDrawer
    {
        public override float GetPropertyHeight(SerializedProperty property, GUIContent label) =>
            EditorGUIUtility.singleLineHeight * 2f + EditorGUIUtility.standardVerticalSpacing;

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            var line = new Rect(position.x, position.y, position.width, EditorGUIUtility.singleLineHeight);
            var action = property.FindPropertyRelative("action");
            EditorGUI.PropertyField(line, action, new GUIContent("Action", "What the trigger does with the quests."));
            line.y += EditorGUIUtility.singleLineHeight + EditorGUIUtility.standardVerticalSpacing;
            var chain = QuestCommand.IsChainAction((QuestAction)action.intValue);
            EditorGUI.PropertyField(line, property.FindPropertyRelative(chain ? "chain" : "quest"), new GUIContent(chain ? "Chain" : "Quest"));
        }
    }
}
