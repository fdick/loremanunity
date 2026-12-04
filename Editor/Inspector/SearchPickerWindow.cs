using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Loreman.Dialogues.Editor
{
    /// <summary>
    /// The list that opens under a reference field (a dialogue, an item, a quest): a search box that has the focus at once, and the entries below it.
    /// Type to narrow the list, ↑ ↓ to move, Enter or a click to pick, Esc to close. It closes by itself when it loses the focus.
    /// A picker says how its entries are found and what a row of them looks like; everything else is here.
    /// </summary>
    public abstract class SearchPickerWindow<TEntry> : EditorWindow where TEntry : class
    {
        private IReadOnlyList<TEntry> _all;
        private List<TEntry> _shown = new List<TEntry>();
        private string _currentId;
        private Action<string> _picked;
        private ListView _list;
        private Label _count;
        private ToolbarSearchField _search;
        private bool _isOpen;

        protected virtual float RowHeight => 22f;

        /// <summary>What the entries are, for the line under the list: “item(s)”.</summary>
        protected abstract string Noun { get; }

        protected abstract string IdOf(TEntry entry);

        /// <summary>The entries that match what was typed, best first.</summary>
        protected abstract List<TEntry> Filter(IReadOnlyList<TEntry> entries, string query);

        /// <summary>Adds the elements of a row.</summary>
        protected abstract void BuildRow(VisualElement row);

        /// <summary>Fills a row with an entry. <paramref name="isCurrent"/>: it is what the field holds now (see <see cref="ShowName"/>).</summary>
        protected abstract void FillRow(VisualElement row, TEntry entry, bool isCurrent);

        /// <summary>The name of an entry, marked when it is the current one.</summary>
        protected static void ShowName(Label label, string name, bool isCurrent)
        {
            label.text = (isCurrent ? "✓ " : string.Empty) + name;
            label.style.unityFontStyleAndWeight = isCurrent ? FontStyle.Bold : FontStyle.Normal;
        }

        /// <summary>Makes the window without showing it (<see cref="Popup"/> shows it; the tests look at it as it is).</summary>
        protected static TWindow Make<TWindow>(string title, IReadOnlyList<TEntry> entries, string currentId, Action<string> picked) where TWindow : SearchPickerWindow<TEntry>
        {
            var window = CreateInstance<TWindow>();
            window._all = entries;
            window._currentId = currentId;
            window._picked = picked;
            window.titleContent = new GUIContent(title);
            return window;
        }

        /// <summary>Opens the window under <paramref name="fieldRect"/> (in the coordinates of the GUI that draws the field).</summary>
        protected static void Popup(SearchPickerWindow<TEntry> window, Rect fieldRect, float minWidth, float height)
        {
            window._isOpen = true;
            var screen = GUIUtility.GUIToScreenRect(fieldRect);
            window.ShowAsDropDown(screen, new Vector2(Mathf.Max(screen.width, minWidth), height));
        }

        /// <summary>What the list shows now.</summary>
        internal IReadOnlyList<TEntry> Shown => _shown;

        public void CreateGUI()
        {
            if (_all == null) { CloseWindow(); return; } // reopened after a recompile: there is nothing to pick from any more
            var root = rootVisualElement;
            root.style.paddingLeft = root.style.paddingRight = 4;
            root.style.paddingTop = root.style.paddingBottom = 4;

            _search = new ToolbarSearchField { style = { width = Length.Auto(), marginBottom = 4 } };
            _search.RegisterValueChangedCallback(e => Refilter(e.newValue));
            _search.RegisterCallback<KeyDownEvent>(OnKeyDown, TrickleDown.TrickleDown);
            root.Add(_search);

            _list = new ListView(_shown, RowHeight, MakeRow, BindRow)
            {
                selectionType = SelectionType.Single,
                showBorder = true,
                virtualizationMethod = CollectionVirtualizationMethod.FixedHeight,
            };
            _list.style.flexGrow = 1;
            root.Add(_list);

            _count = new Label { style = { opacity = 0.65f, marginTop = 3 } };
            root.Add(_count);

            Refilter(string.Empty);
            // The search box gets the focus after the window is shown, not while it is built.
            _search.schedule.Execute(() => _search.Focus()).ExecuteLater(10);
        }

        // ── rows ──

        private VisualElement MakeRow()
        {
            var row = new VisualElement { style = { flexDirection = FlexDirection.Row, alignItems = Align.Center, paddingLeft = 4, paddingRight = 4 } };
            BuildRow(row);
            row.RegisterCallback<PointerUpEvent>(e =>
            {
                if (e.button == 0 && row.userData is int index) Choose(index);
            });
            return row;
        }

        private void BindRow(VisualElement row, int index)
        {
            var entry = _shown[index];
            row.userData = index;
            FillRow(row, entry, string.Equals(IdOf(entry), _currentId, StringComparison.OrdinalIgnoreCase));
        }

        // ── search and keys ──

        internal void Refilter(string query)
        {
            _shown = Filter(_all, query);
            _list.itemsSource = _shown;
            _list.Rebuild();
            if (_shown.Count > 0) _list.SetSelectionWithoutNotify(new[] { 0 });
            _count.text = string.IsNullOrWhiteSpace(query)
                ? $"{_all.Count} {Noun}"
                : _shown.Count == 0 ? "Nothing matches." : $"{_shown.Count} of {_all.Count}";
        }

        private void OnKeyDown(KeyDownEvent e)
        {
            switch (e.keyCode)
            {
                case KeyCode.DownArrow: Move(1); break;
                case KeyCode.UpArrow: Move(-1); break;
                case KeyCode.PageDown: Move(8); break;
                case KeyCode.PageUp: Move(-8); break;
                case KeyCode.Return:
                case KeyCode.KeypadEnter:
                    if (_shown.Count > 0) Choose(Mathf.Max(0, _list.selectedIndex));
                    break;
                case KeyCode.Escape:
                    CloseWindow();
                    break;
                default:
                    return;
            }
            e.StopPropagation();
        }

        private void Move(int step)
        {
            if (_shown.Count == 0) return;
            var index = Mathf.Clamp((_list.selectedIndex < 0 ? 0 : _list.selectedIndex) + step, 0, _shown.Count - 1);
            _list.SetSelectionWithoutNotify(new[] { index });
            _list.ScrollToItem(index);
        }

        internal void Choose(int index)
        {
            if (index < 0 || index >= _shown.Count) return;
            var id = IdOf(_shown[index]);
            var picked = _picked;
            CloseWindow();
            picked?.Invoke(id);
        }

        protected virtual void OnLostFocus() => CloseWindow();

        // A window that was made but never shown (the tests do that) has nothing to close.
        private void CloseWindow()
        {
            if (!_isOpen) return;
            _isOpen = false;
            Close();
        }
    }
}
