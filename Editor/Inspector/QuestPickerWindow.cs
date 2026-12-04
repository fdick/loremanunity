using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace Loreman.Dialogues.Editor
{
    /// <summary>
    /// The list that opens under a <see cref="Loreman.Quests.QuestReference"/> or <see cref="Loreman.Quests.QuestChainReference"/> field
    /// (see <see cref="SearchPickerWindow{TEntry}"/>). What is listed and in which order is decided by <see cref="QuestSearch"/>; this class only draws a row.
    /// </summary>
    public sealed class QuestPickerWindow : SearchPickerWindow<QuestEntry>
    {
        private string _noun = "quest(s)";

        /// <summary>Opens the list under <paramref name="fieldRect"/> (in the coordinates of the GUI that draws the field).</summary>
        public static void Show(Rect fieldRect, bool chains, IReadOnlyList<QuestEntry> entries, string currentId, Action<string> picked) =>
            Popup(Create(chains, entries, currentId, picked), fieldRect, 380f, 380f);

        internal static QuestPickerWindow Create(bool chains, IReadOnlyList<QuestEntry> entries, string currentId, Action<string> picked)
        {
            var window = Make<QuestPickerWindow>(chains ? "Quest chain" : "Quest", entries, currentId, picked);
            window._noun = chains ? "quest chain(s)" : "quest(s)";
            return window;
        }

        protected override string Noun => _noun;

        protected override string IdOf(QuestEntry entry) => entry.Id;

        protected override List<QuestEntry> Filter(IReadOnlyList<QuestEntry> entries, string query) => QuestSearch.Filter(entries, query);

        protected override void BuildRow(VisualElement row)
        {
            row.Add(new Label { name = "name", style = { flexGrow = 1, flexShrink = 1, overflow = Overflow.Hidden } });
            row.Add(new Label { name = "group", style = { opacity = 0.6f, marginLeft = 6, maxWidth = 150, overflow = Overflow.Hidden } });
            row.Add(new Label { name = "info", style = { opacity = 0.45f, marginLeft = 6, maxWidth = 80, overflow = Overflow.Hidden } });
        }

        protected override void FillRow(VisualElement row, QuestEntry entry, bool isCurrent)
        {
            ShowName(row.Q<Label>("name"), entry.Name, isCurrent);
            row.Q<Label>("group").text = entry.Group;
            row.Q<Label>("info").text = entry.Info;
        }
    }
}
