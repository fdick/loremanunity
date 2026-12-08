using System.Collections.Generic;
using Loreman.Quests;
using UnityEngine;
using UnityEngine.Localization.Settings;

namespace Loreman.Dialogues.Samples.QuestsExample
{
    /// <summary>
    /// The quest log of the sample: the chains with their quests and states, the buttons a player would press (deliver the letter, feed the cat), saving and loading.
    /// It only asks the quest system and calls it; the scene does the rest with trigger components. Drawn with OnGUI, so the sample needs no UI package and works
    /// with either input system.
    /// </summary>
    public sealed class QuestLogPanel : MonoBehaviour
    {
        [SerializeField] private QuestSystemComponent quests;
        [SerializeField] private QuestWalker walker;

        [Tooltip("The chains the log shows. Empty: every chain of the project.")]
        [SerializeField] private QuestChainReference[] chains;

        [Tooltip("Started again by the Restart button.")]
        [SerializeField] private QuestChainReference mainStory;

        [Header("What the player can do")]
        [SerializeField] private QuestInteractTrigger deliverLetter;
        [SerializeField] private QuestInteractTrigger feedCat;
        [SerializeField] private QuestTimerTrigger letterTimer;

        [Header("Names over the places")]
        [SerializeField] private Camera view;
        [SerializeField] private Transform[] places;
        [SerializeField] private string[] placeNames;

        private readonly List<string> _news = new List<string>();
        private QuestSystem _system;
        private string _status = string.Empty;
        private Vector2 _scroll;
        private GUIStyle _label;
        private GUIStyle _place;

        private void OnEnable()
        {
            quests.Ready += Listen;
            if (quests.IsReady) Listen();
        }

        private void OnDisable()
        {
            quests.Ready -= Listen;
            if (_system == null) return;
            _system.QuestChanged -= OnQuest;
            _system.ChainChanged -= OnChain;
            _system = null;
        }

        private void Listen()
        {
            _system = quests.Quests;
            // 1. Events tell what happens; the states can be asked at any time.
            _system.QuestChanged += OnQuest;
            _system.ChainChanged += OnChain;
        }

        private void OnQuest(QuestChange change) => Tell(change.Quest.Name + ": " + change.State);

        private void OnChain(QuestChainChange change) => Tell("<b>" + change.Chain.Name + ": " + change.State + "</b>");

        private void Tell(string news)
        {
            _news.Add(news);
            if (_news.Count > 6) _news.RemoveAt(0);
        }

        // ── drawing ──

        private void OnGUI()
        {
            if (_label == null)
            {
                _label = new GUIStyle(GUI.skin.label) { richText = true, wordWrap = true };
                _place = new GUIStyle(_label) { alignment = TextAnchor.MiddleCenter, wordWrap = false };
            }
            var scale = Mathf.Max(1f, Screen.height / 720f); // readable on a big or a high-resolution screen
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            DrawPlaces(scale);

            var area = new Rect(12, 12, 360, Screen.height / scale - 24);
            GUI.Box(area, GUIContent.none);
            GUILayout.BeginArea(new Rect(area.x + 10, area.y + 8, area.width - 20, area.height - 16));
            GUILayout.Label("<b>Loreman — Quests</b>", _label);
            if (_system == null) GUILayout.Label("Loading…", _label);
            else if (_system.Chains.Count == 0) GUILayout.Label("<color=#ff6b6b>No quests. Is QuestTown.lorebuild synced? Tools → Loreman → Settings.</color>", _label);
            else
            {
                _scroll = GUILayout.BeginScrollView(_scroll);
                DrawLog();
                GUILayout.EndScrollView();
                DrawButtons();
            }
            GUILayout.EndArea();
        }

        private void DrawLog()
        {
            // 2. A quest log is a loop over the chains and their quests.
            foreach (var chain in _system.Chains)
            {
                if (!IsShown(chain.Id)) continue;
                var chainState = _system.StateOf(chain);
                GUILayout.Space(6);
                GUILayout.Label("<b>" + chain.Name + "</b>   " + Colored(Colour(chainState), chainState.ToString()), _label);
                foreach (var quest in chain.Quests)
                {
                    var state = _system.StateOf(quest);
                    var name = quest.Name + (quest.IsOptional ? " (optional)" : string.Empty);
                    GUILayout.Label("   " + Colored(Colour(state), "■ " + name + " — " + state), _label);
                    if (state != QuestState.Active) continue;
                    if (quest.Description.Length > 0) GUILayout.Label("         <i>" + quest.Description + "</i>", _label);
                    if (letterTimer.IsRunning && letterTimer.Command.Target == quest.Id)
                        GUILayout.Label("         Time left: " + letterTimer.Remaining.ToString("0.0") + " s", _label);
                }
            }
            GUILayout.Space(8);
            foreach (var news in _news) GUILayout.Label("<color=#9aa4b2>" + news + "</color>", _label);
        }

        private void DrawButtons()
        {
            // 3. An interaction is a trigger you call from your input. It knows whether it would do anything.
            GUILayout.BeginHorizontal();
            GUI.enabled = deliverLetter.CanInteract;
            if (GUILayout.Button("Deliver the letter")) deliverLetter.Interact();
            GUI.enabled = feedCat.CanInteract; // only while the walker is by the cat
            if (GUILayout.Button("Feed the cat")) feedCat.Interact();
            GUI.enabled = true;
            GUILayout.EndHorizontal();

            // 4. Save and load: the component keeps the state in PlayerPrefs; SaveToJson() gives it to your own save.
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Save"))
            {
                quests.SaveToPlayerPrefs();
                _status = "Saved.";
            }
            if (GUILayout.Button("Load")) _status = quests.TryLoadFromPlayerPrefs() ? "Loaded." : "Nothing saved yet: press Save first.";
            if (GUILayout.Button("Restart")) Restart();
            if (GUILayout.Button(walker.IsStopped ? "Walk" : "Stop")) walker.IsStopped = !walker.IsStopped;
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            foreach (var locale in LocalizationSettings.AvailableLocales.Locales)
                if (GUILayout.Button(locale.Identifier.Code)) LocalizationSettings.SelectedLocale = locale;
            GUILayout.EndHorizontal();
            GUILayout.Label(_status, _label);
        }

        public void Restart()
        {
            if (chains.Length == 0)
                foreach (var chain in quests.Quests.Chains) quests.ResetChain(chain.Id);
            else
                foreach (var chain in chains) quests.ResetChain(chain);
            _news.Clear();
            quests.StartChain(mainStory);
            walker.BackToStart(); // the post office starts the other chain again
            _status = "Started over.";
        }

        private void DrawPlaces(float scale)
        {
            if (view == null) return;
            for (var i = 0; i < places.Length && i < placeNames.Length; i++)
            {
                var point = view.WorldToScreenPoint(places[i].position + Vector3.up * 2f);
                if (point.z > 0f) GUI.Label(new Rect(point.x / scale - 80, (Screen.height - point.y) / scale - 12, 160, 24), "<b>" + placeNames[i] + "</b>", _place);
            }
        }

        private bool IsShown(System.Guid chain)
        {
            if (chains.Length == 0) return true;
            foreach (var reference in chains)
                if (reference.Guid == chain) return true;
            return false;
        }

        private static string Colored(string colour, string text) => "<color=" + colour + ">" + text + "</color>";

        private static string Colour(QuestState state)
        {
            switch (state)
            {
                case QuestState.Available: return "#e8c15a";
                case QuestState.Active: return "#5ab0ff";
                case QuestState.Completed: return "#6fd17a";
                case QuestState.Failed: return "#ff6b6b";
                case QuestState.Cancelled: return "#8d7a99";
                default: return "#8a8f98";
            }
        }

        private static string Colour(QuestChainState state)
        {
            switch (state)
            {
                case QuestChainState.Active: return "#5ab0ff";
                case QuestChainState.Completed: return "#6fd17a";
                case QuestChainState.Failed: return "#ff6b6b";
                default: return "#8a8f98";
            }
        }
    }
}
