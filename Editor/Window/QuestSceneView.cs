using System;
using System.Collections.Generic;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Loreman.Dialogues.Editor
{
    /// <summary>The part of the Quest Monitor that is shown before Play Mode: draws what <see cref="QuestSceneModel"/> found in the open scenes.</summary>
    internal sealed class QuestSceneView : VisualElement
    {
        private readonly List<string> _collapsed;
        private readonly Action<Component> _pick;
        private readonly Toggle _unwired;
        private readonly Label _summary = new Label { name = "scene-summary", style = { flexGrow = 1, flexShrink = 1, alignSelf = Align.Center, marginLeft = 8, opacity = 0.7f, overflow = Overflow.Hidden } };
        private readonly VisualElement _problems = new VisualElement { name = "scene-problems", style = { marginBottom = 4 } };
        private readonly VisualElement _chains = new VisualElement { name = "scene-chains" };
        private readonly Label _nothing = new Label { name = "scene-nothing", style = { whiteSpace = WhiteSpace.Normal, opacity = 0.7f, marginLeft = 6, marginTop = 4 } };

        /// <param name="collapsed">The ids of the chains that are folded; kept by the window.</param>
        public QuestSceneView(List<string> collapsed, bool showUnwired, Action refresh, Action<bool> unwiredChanged, Action<Component> pick)
        {
            _collapsed = collapsed;
            _pick = pick;
            name = "scene";
            style.flexGrow = 1;
            style.flexShrink = 1;

            var bar = new Toolbar();
            bar.Add(new ToolbarButton(refresh) { name = "scan", text = "Refresh", tooltip = "Looks through the open scenes and reads the quest catalogs again." });
            _unwired = new Toggle { name = "show-unwired", text = "Show not wired", value = showUnwired, tooltip = "Lists also the quests of the catalogs that nothing in the open scenes refers to.", style = { marginLeft = 6 } };
            _unwired.RegisterValueChangedCallback(e => unwiredChanged(e.newValue));
            bar.Add(_unwired);
            bar.Add(_summary);
            Add(bar);

            var scroll = new ScrollView { style = { flexGrow = 1, flexShrink = 1 } };
            scroll.Add(_problems);
            scroll.Add(_chains);
            scroll.Add(_nothing);
            Add(scroll);
        }

        public void Draw(QuestSceneModel model)
        {
            _unwired.SetValueWithoutNotify(model.ShowUnwired);
            _summary.text = model.Summary();

            _problems.Clear();
            if (model.Problems.Count > 0)
            {
                _problems.Add(new Label("Problems (" + model.Problems.Count + ")") { name = "scene-problems-title", style = { unityFontStyleAndWeight = FontStyle.Bold, marginLeft = 4, marginTop = 4 } });
                foreach (var problem in model.Problems)
                {
                    var colour = problem.Kind == QuestSceneProblemKind.Stale || problem.Kind == QuestSceneProblemKind.Catalog
                        ? new Color(1f, 0.55f, 0.5f)
                        : new Color(0.95f, 0.75f, 0.35f);
                    var row = problem.Component != null ? (TextElement)Row(problem.ToString(), problem.Component) : Plain(problem.ToString());
                    row.name = "problem-" + problem.Kind;
                    row.style.color = colour;
                    _problems.Add(row);
                }
            }

            _chains.Clear();
            foreach (var chain in model.Chains()) _chains.Add(Chain(chain));

            var nothing = model.Nothing();
            _nothing.text = nothing;
            _nothing.style.display = nothing.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
        }

        private VisualElement Chain(QuestSceneChain chain)
        {
            var key = chain.Chain.Id.ToString("D");
            var title = chain.Chain.Project.Length > 0 ? chain.Chain.Name + "   (" + chain.Chain.Project + ")" : chain.Chain.Name;
            if (chain.IsAmbiguous) title += "   - in " + chain.Chain.Catalogs.Count + " catalogs";
            var fold = new Foldout { name = "scene-chain-" + key, text = title, value = !_collapsed.Contains(key), tooltip = chain.Chain.Description };
            fold.RegisterValueChangedCallback(e =>
            {
                if (e.target != fold) return;
                if (e.newValue) _collapsed.Remove(key);
                else if (!_collapsed.Contains(key)) _collapsed.Add(key);
            });
            foreach (var use in chain.Uses) fold.Add(Row(use.ToString(), use.Component));
            foreach (var quest in chain.Quests) fold.Add(Quest(quest));
            return fold;
        }

        private VisualElement Quest(QuestSceneQuest quest)
        {
            var definition = quest.Quest;
            var box = new VisualElement { name = "scene-quest-" + definition.Id.ToString("D"), style = { marginBottom = 2 } };
            var marks = new List<string>(2);
            if (definition.IsOptional) marks.Add("optional");
            if (definition.IsManual) marks.Add("manual");
            var text = marks.Count == 0 ? definition.Name : definition.Name + "   (" + string.Join(", ", marks) + ")";
            if (quest.IsAmbiguous) text += "   - in several catalogs";
            if (!quest.IsWired) text += "   - not wired in this scene";
            var label = Plain(text);
            label.name = "name";
            label.tooltip = definition.Description;
            label.style.unityFontStyleAndWeight = quest.IsWired ? FontStyle.Bold : FontStyle.Normal;
            label.style.opacity = quest.IsWired ? 1f : 0.6f;
            box.Add(label);
            foreach (var use in quest.Uses)
            {
                var row = Row(use.ToString(), use.Component);
                row.style.marginLeft = 18;
                box.Add(row);
            }
            return box;
        }

        private Button Row(string text, Component component) => new Button(() => _pick(component))
        {
            name = "use",
            text = text,
            tooltip = "Select and ping the object.",
            enableRichText = false,
            style = { whiteSpace = WhiteSpace.Normal, unityTextAlign = TextAnchor.MiddleLeft },
        };

        private static Label Plain(string text) => new Label(text) { enableRichText = false, style = { whiteSpace = WhiteSpace.Normal, marginLeft = 4 } };
    }
}
