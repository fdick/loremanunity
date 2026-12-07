using System;
using System.Collections.Generic;
using Loreman.Npc;
using Loreman.Quests;
using UnityEngine;
using UnityEngine.Rendering;

namespace Loreman.Dialogues.Samples.NpcTalkExample
{
    /// <summary>
    /// One object that runs the whole sample: the world and the villager, the player's cube, the dialogue and the quest, and the buttons. Read <see cref="Start"/> top to bottom.
    /// </summary>
    public sealed class NpcTalkDemo : MonoBehaviour
    {
        // The ids of NpcTalk.lorebuild, the sample's own build (Tools~/SampleScenes/NpcTalk/make_demo.py writes it).
        public static readonly Guid DialogueId = new Guid("4e7a1c30-5b2d-4f6e-8a19-3c0d9e5b7a20");
        public static readonly Guid ChainId = new Guid("4e7a1c30-5b2d-4f6e-8a19-3c0d9e5b7a30");
        public static readonly Guid QuestId = new Guid("4e7a1c30-5b2d-4f6e-8a19-3c0d9e5b7a31");

        [SerializeField] private Transform villager, player, floor, pointA, pointB;
        [SerializeField] private float talkDistance = 4f;

        private NpcWorld _world;
        private NpcInstance _npc;
        private DialoguePlayer _dialogues;
        private QuestSystem _quests;
        private DialogueView _line;
        private string _error;
        private int _talkState;

        // the player's cube: keys (IMGUI sees them with either input system) and four buttons
        private readonly HashSet<KeyCode> _keys = new HashSet<KeyCode>();
        private Vector2 _pad;

        public NpcInstance Npc => _npc;

        public NpcWorld World => _world;

        public DialoguePlayer Dialogues => _dialogues;

        public Transform Player => player;

        public bool QuestsReady => _quests != null;

        private static NpcPosition At(Transform t) => new NpcPosition(t.position.x, t.position.y, t.position.z);

        private void Start()
        {
            Paint(floor, Color.gray); Paint(villager, new Color(1f, 0.8f, 0.4f)); Paint(player, Color.white); Paint(pointA, Color.green); Paint(pointB, Color.cyan);

            // The world, the brain and the villager. TransformMovement is the package's simplest body (it slides the transform to where the brain says).
            _world = new NpcWorld(new NpcRegistry(), new UnityLog());
            NpcWorlds.Watch(_world); // only so that Tools > Loreman > NPC Monitor lists this world; a game does not need it
            var legs = villager.gameObject.AddComponent<TransformMovement>();
            var brain = NpcTalkBrain.Build(At(pointA), At(pointB), ChainId);
            _npc = _world.Spawn(brain, new NpcSpawn { Id = "villager", Movement = legs });
            _talkState = brain.FindState("Talk");
            _npc.StateEntered += (npc, state) =>
            {
                if (state == _talkState) _dialogues.Play(DialogueId); // the brain entered "Talk": now the dialogue is played, for real, from the sample's build
            };

            // The dialogue: a DialoguePlayer plays it; the adapter turns its end into the event DialogueEnded for the NPCs of this world.
            _dialogues = gameObject.AddComponent<DialoguePlayer>();
            _dialogues.Presented += view => _line = view;
            _dialogues.Refreshed += view => _line = view;
            _dialogues.Finished += () => _line = null;
            _dialogues.Failed += e =>
            {
                _error = e.Message + "\n\nIs the build synced? Tools > Loreman > Settings.";
                var ended = new NpcEvent(NpcBuiltinEvents.DialogueEnded); // no dialogue is coming: tell the villager what the adapter would have, or he waits for the timeout
                ended.Set(0, NpcValue.Dialogue(DialogueId));
                ended.Set(1, NpcValue.Bool(false));
                _world.Send(_npc, ended);
            };
            gameObject.AddComponent<NpcDialogueAdapter>().Use(_world);

            LoadQuests();
        }

        // The quests are optional: without them the villager still talks.
        private async void LoadQuests()
        {
            try
            {
                var quests = await LoremanQuests.GetAsync();
                if (this == null) return;
                _quests = quests;
                _world.Quests = quests; // what the built-in action StartChain calls
                _world.QuestStates = new NpcQuestJournalStates(quests.Journal); // what a condition on a chain or a quest asks
                gameObject.AddComponent<NpcQuestAdapter>().Use(quests, _world); // tells the NPCs when a quest changes
            }
            catch (Exception e)
            {
                _error = e.Message + "\n\nIs the build synced? Tools > Loreman > Settings.";
                Debug.LogException(e);
            }
        }

        private void Update()
        {
            _world.Update(Time.timeAsDouble); // the NPC decides what to do; TransformMovement moves it in its own Update

            if (_npc.IsActive("Talk")) Face(villager, player.position); // it stands, and looks at the player
            var move = _pad + new Vector2(Axis(KeyCode.D, KeyCode.RightArrow) - Axis(KeyCode.A, KeyCode.LeftArrow), Axis(KeyCode.W, KeyCode.UpArrow) - Axis(KeyCode.S, KeyCode.DownArrow));
            if (move.sqrMagnitude > 1f) move.Normalize();
            var next = player.position + new Vector3(move.x, 0f, move.y) * (4f * Time.deltaTime);
            player.position = new Vector3(Mathf.Clamp(next.x, -9f, 9f), next.y, Mathf.Clamp(next.z, -6f, 7f));
        }

        private float Axis(KeyCode a, KeyCode b) => _keys.Contains(a) || _keys.Contains(b) ? 1f : 0f;

        private static void Face(Transform body, Vector3 target)
        {
            var way = new Vector3(target.x - body.position.x, 0f, target.z - body.position.z);
            if (way.sqrMagnitude > 1e-4f) body.rotation = Quaternion.RotateTowards(body.rotation, Quaternion.LookRotation(way), 360f * Time.deltaTime);
        }

        public float DistanceToVillager => Vector3.Distance(player.position, villager.position);

        /// <summary>What the Talk button does: sends the event. The brain does the rest (see NpcTalkBrain).</summary>
        public void Talk() => _world.Send(_npc, NpcTalkBrain.PlayerTalks);

        /// <summary>The player hands the letter in: the quest is done, the quest system tells the adapter, the adapter tells the villager.</summary>
        public void DeliverLetter() => _quests?.CompleteQuest(QuestId);

        // ── the screen: OnGUI only so that the sample needs no UI package and works with either input system ──

        private void OnGUI()
        {
            var scale = Mathf.Max(1f, Screen.height / 540f);
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            var width = Screen.width / scale;
            var height = Screen.height / scale;

            var e = Event.current;
            if (e.type == EventType.KeyDown) _keys.Add(e.keyCode);
            else if (e.type == EventType.KeyUp) _keys.Remove(e.keyCode);

            var talking = _npc.IsActive("Talk");
            GUI.Label(new Rect(10, 6, 560, 24), "Villager: " + _npc.DescribeActive() + (_npc.InterruptDepth > 0 ? "   (an interrupt is waiting for Back)" : ""));

            var close = DistanceToVillager <= talkDistance;
            GUI.enabled = close && !talking && _dialogues.IsReady;
            if (GUI.Button(new Rect(10, 34, 150, 36), close ? "Talk" : "Come closer to talk")) Talk();
            GUI.enabled = true;

            DrawPad(width, height);
            DrawQuest();
            if (_line != null) DrawDialogue(width, height);
            if (_error != null) GUI.Label(new Rect(10, height - 70, width - 20, 60), "<color=#ff6b6b>" + _error + "</color>");
        }

        // The arrows are RepeatButtons: while one is held it is true in the repaint, which is read once a frame.
        private void DrawPad(float width, float height)
        {
            var pad = Vector2.zero;
            var x = width - 130;
            var y = 34f;
            if (GUI.RepeatButton(new Rect(x + 40, y, 40, 40), "^")) pad.y += 1;
            if (GUI.RepeatButton(new Rect(x, y + 44, 40, 40), "<")) pad.x -= 1;
            if (GUI.RepeatButton(new Rect(x + 40, y + 44, 40, 40), "v")) pad.y -= 1;
            if (GUI.RepeatButton(new Rect(x + 80, y + 44, 40, 40), ">")) pad.x += 1;
            GUI.Label(new Rect(x - 40, y + 90, 200, 22), "or WASD / arrows");
            if (Event.current.type == EventType.Repaint) _pad = pad;
        }

        private void DrawQuest()
        {
            if (_quests == null || !_quests.TryGet(QuestId, out var quest)) return;
            var state = _quests.StateOf(QuestId);
            GUI.Label(new Rect(10, 80, 400, 24), "Quest: " + quest.Name + " (" + (_quests.StateOfChain(ChainId) == QuestChainState.NotStarted ? "not given" : state.ToString()) + ")");
            if (state == QuestState.Active && GUI.Button(new Rect(10, 106, 150, 30), "Deliver the letter")) DeliverLetter();
            if (_quests.StateOfChain(ChainId) != QuestChainState.NotStarted && GUI.Button(new Rect(170, 106, 150, 30), "Reset the quest")) _quests.ResetChain(ChainId);
        }

        private void DrawDialogue(float width, float height)
        {
            var area = new Rect(width / 2 - 260, height - 150, 520, 130);
            GUI.Box(area, GUIContent.none);
            GUILayout.BeginArea(new Rect(area.x + 10, area.y + 8, area.width - 20, area.height - 16));
            var speaker = _line.Speaker;
            GUILayout.Label("<b>" + (speaker.IsNobody ? "" : speaker.Name) + "</b>\n" + _line.Text, new GUIStyle(GUI.skin.label) { richText = true, wordWrap = true });
            if (_line.IsChoice) // this dialogue has none; the sample's own build is a straight line, yours may not be
                foreach (var option in _line.Options)
                    if (GUILayout.Button(option.Text)) _dialogues.Choose(option.Index);
            GUILayout.BeginHorizontal();
            if (!_line.IsChoice && GUILayout.Button("Next")) _dialogues.Advance();
            if (GUILayout.Button("Walk away")) _dialogues.Stop(); // a dialogue that is cut short ends with completed = false: no quest
            GUILayout.EndHorizontal();
            GUILayout.EndArea();
        }

        // Only colours. Primitives come with the Built-in pipeline's material, magenta in URP/HDRP: take the one of the pipeline in use.
        private static void Paint(Transform t, Color color)
        {
            var r = t.GetComponent<Renderer>();
            var pipeline = GraphicsSettings.currentRenderPipeline;
            var source = pipeline != null && pipeline.defaultMaterial != null ? pipeline.defaultMaterial : r.sharedMaterial;
            r.sharedMaterial = new Material(source) { color = color };
        }

        private sealed class UnityLog : INpcLog
        {
            public void Warning(string message) => Debug.LogWarning(message);

            public void Error(string message, Exception exception) => Debug.LogError(message + (exception == null ? "" : "\n" + exception));
        }
    }
}
