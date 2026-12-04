using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Loreman.Dialogues.Editor
{
    /// <summary>
    /// The list that opens under an <see cref="Loreman.Items.ItemReference"/> field: the items, each with its picture (see <see cref="SearchPickerWindow{TEntry}"/>).
    /// What is listed and in which order is decided by <see cref="ItemSearch"/>; this class only draws a row.
    /// </summary>
    public sealed class ItemPickerWindow : SearchPickerWindow<ItemEntry>
    {
        /// <summary>Opens the list under <paramref name="fieldRect"/> (in the coordinates of the GUI that draws the field).</summary>
        public static void Show(Rect fieldRect, IReadOnlyList<ItemEntry> entries, string currentId, Action<string> picked) =>
            Popup(Create(entries, currentId, picked), fieldRect, 380f, 400f);

        internal static ItemPickerWindow Create(IReadOnlyList<ItemEntry> entries, string currentId, Action<string> picked) =>
            Make<ItemPickerWindow>("Item", entries, currentId, picked);

        protected override float RowHeight => 28f;

        protected override string Noun => "item(s)";

        protected override string IdOf(ItemEntry entry) => entry.Id;

        protected override List<ItemEntry> Filter(IReadOnlyList<ItemEntry> entries, string query) => ItemSearch.Filter(entries, query);

        protected override void BuildRow(VisualElement row)
        {
            row.Add(new Image { name = "icon", scaleMode = ScaleMode.ScaleToFit, style = { width = 22, height = 22, marginRight = 6 } });
            row.Add(new Label { name = "name", style = { flexGrow = 1, flexShrink = 1, overflow = Overflow.Hidden } });
            row.Add(new Label { name = "folder", style = { opacity = 0.6f, marginLeft = 6, maxWidth = 140, overflow = Overflow.Hidden } });
        }

        protected override void FillRow(VisualElement row, ItemEntry entry, bool isCurrent)
        {
            ShowName(row.Q<Label>("name"), entry.Name, isCurrent);
            row.Q<Label>("folder").text = entry.Folder;
            row.Q<Image>("icon").sprite = entry.IconPath.Length > 0 ? AssetDatabase.LoadAssetAtPath<Sprite>(entry.IconPath) : null;
        }
    }
}
