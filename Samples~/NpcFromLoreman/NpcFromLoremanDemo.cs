using System.Text;
using Loreman.Npc;
using UnityEngine;
using UnityEngine.Rendering;

namespace Loreman.Dialogues.Samples.NpcFromLoremanExample
{
    /// <summary>
    /// The little the scene needs from code. The NPCs themselves are objects with an <see cref="NpcBrain"/> (which NPC of Loreman, which object is each marker), a body
    /// (<see cref="TransformMovement"/>) and nothing else: no script of this sample runs for them. This one says where the game's classes are (before the NPCs start), paints the
    /// objects and draws the buttons.
    /// </summary>
    public sealed class NpcFromLoremanDemo : MonoBehaviour
    {
        [SerializeField] private Renderer floor;
        [SerializeField] private NpcBrain[] npcs;
        [SerializeField] private Renderer[] places;

        private readonly StringBuilder _text = new StringBuilder();

        private void Awake()
        {
            GameState.Reset();
            // Tell the world of NPCs where the classes of the game are. Do it once, before the first NPC starts: the brains find their world when they start.
            NpcWorlds.UseTables(SampleClasses.Actions, SampleClasses.Queries);
        }

        private void Start()
        {
            Paint(floor, Color.gray);
            var colors = new[] { Color.white, new Color(1f, 0.8f, 0.4f), new Color(0.7f, 0.5f, 0.35f) };
            for (var i = 0; i < npcs.Length; i++) Paint(npcs[i].GetComponent<Renderer>(), colors[i % colors.Length]);
            var markers = new[] { Color.green, Color.cyan, Color.magenta };
            for (var i = 0; i < places.Length; i++) Paint(places[i], markers[i % markers.Length]);
        }

        // A button instead of a key: OnGUI works with both input systems. Sending an event is the whole reaction code; the brain decides what the NPC does about it.
        private void OnGUI()
        {
            if (GUI.Button(new Rect(10, 10, 150, 36), "Alarm!"))
                foreach (var npc in npcs) npc.Send("Alarm");
            if (GUI.Button(new Rect(170, 10, 150, 36), "Talk to the guard") && npcs.Length > 0) npcs[0].Send("PlayerTalks");
            GameState.Night = GUI.Toggle(new Rect(330, 18, 120, 24), GameState.Night, " Night");

            _text.Length = 0;
            foreach (var npc in npcs)
                _text.Append(npc.name).Append(": ").AppendLine(npc.IsSpawned ? npc.Instance.DescribeActive() : "(loading)");
            _text.AppendLine();
            foreach (var line in GameState.Said) _text.AppendLine(line);
            GUI.Label(new Rect(10, 56, 560, 200), _text.ToString());
        }

        // Only colours. Primitives come with the Built-in pipeline's material, magenta in URP/HDRP: take the one of the pipeline in use.
        private static void Paint(Renderer r, Color color)
        {
            if (r == null) return;
            var pipeline = GraphicsSettings.currentRenderPipeline;
            var source = pipeline != null && pipeline.defaultMaterial != null ? pipeline.defaultMaterial : r.sharedMaterial;
            r.sharedMaterial = new Material(source) { color = color };
        }
    }
}
