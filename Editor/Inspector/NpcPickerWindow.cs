using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace Loreman.Dialogues.Editor
{
    /// <summary>
    /// The list that opens under a <see cref="Loreman.Npc.NpcReference"/> field (see <see cref="SearchPickerWindow{TEntry}"/>). What is listed and in which order is decided by
    /// <see cref="NpcSearch"/>; this class only draws a row.
    /// </summary>
    public sealed class NpcPickerWindow : SearchPickerWindow<NpcEntry>
    {
        /// <summary>Opens the list under <paramref name="fieldRect"/> (in the coordinates of the GUI that draws the field).</summary>
        public static void Show(Rect fieldRect, IReadOnlyList<NpcEntry> entries, string currentId, Action<string> picked) =>
            Popup(Create(entries, currentId, picked), fieldRect, 380f, 380f);

        internal static NpcPickerWindow Create(IReadOnlyList<NpcEntry> entries, string currentId, Action<string> picked) => Make<NpcPickerWindow>("NPC", entries, currentId, picked);

        protected override string Noun => "NPC(s)";

        protected override string IdOf(NpcEntry entry) => entry.Id;

        protected override List<NpcEntry> Filter(IReadOnlyList<NpcEntry> entries, string query) => NpcSearch.Filter(entries, query);

        protected override void BuildRow(VisualElement row)
        {
            row.Add(new Label { name = "name", style = { flexGrow = 1, flexShrink = 1, overflow = Overflow.Hidden } });
            row.Add(new Label { name = "group", style = { opacity = 0.6f, marginLeft = 6, maxWidth = 150, overflow = Overflow.Hidden } });
            row.Add(new Label { name = "info", style = { opacity = 0.45f, marginLeft = 6, maxWidth = 80, overflow = Overflow.Hidden } });
        }

        protected override void FillRow(VisualElement row, NpcEntry entry, bool isCurrent)
        {
            ShowName(row.Q<Label>("name"), entry.Name, isCurrent);
            row.Q<Label>("group").text = entry.Group;
            row.Q<Label>("info").text = entry.Info;
        }
    }
}
