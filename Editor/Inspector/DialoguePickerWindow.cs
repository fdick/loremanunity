using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace Loreman.Dialogues.Editor
{
    /// <summary>
    /// The list that opens under a <see cref="DialogueReference"/> field: the dialogues with their groups (see <see cref="SearchPickerWindow{TEntry}"/>).
    /// What is listed and in which order is decided by <see cref="DialogueSearch"/>; this class only draws a row.
    /// </summary>
    public sealed class DialoguePickerWindow : SearchPickerWindow<DialogueEntry>
    {
        /// <summary>Opens the list under <paramref name="fieldRect"/> (in the coordinates of the GUI that draws the field).</summary>
        public static void Show(Rect fieldRect, IReadOnlyList<DialogueEntry> entries, string currentId, Action<string> picked) =>
            Popup(Create(entries, currentId, picked), fieldRect, 360f, 360f);

        internal static DialoguePickerWindow Create(IReadOnlyList<DialogueEntry> entries, string currentId, Action<string> picked) =>
            Make<DialoguePickerWindow>("Dialogue", entries, currentId, picked);

        protected override string Noun => "dialogue(s)";

        protected override string IdOf(DialogueEntry entry) => entry.Id;

        protected override List<DialogueEntry> Filter(IReadOnlyList<DialogueEntry> entries, string query) => DialogueSearch.Filter(entries, query);

        protected override void BuildRow(VisualElement row)
        {
            row.Add(new Label { name = "name", style = { flexGrow = 1, flexShrink = 1, overflow = Overflow.Hidden } });
            row.Add(new Label { name = "group", style = { opacity = 0.6f, marginLeft = 6, maxWidth = 120, overflow = Overflow.Hidden } });
            row.Add(new Label { name = "nodes", style = { opacity = 0.45f, marginLeft = 6, width = 34, unityTextAlign = TextAnchor.MiddleRight } });
        }

        protected override void FillRow(VisualElement row, DialogueEntry entry, bool isCurrent)
        {
            ShowName(row.Q<Label>("name"), entry.Name, isCurrent);
            row.Q<Label>("group").text = entry.Group;
            row.Q<Label>("nodes").text = entry.Nodes.ToString();
        }
    }
}
