using System;
using Loreman.Npc;
using UnityEngine;
using UnityEngine.Rendering;

namespace Loreman.Dialogues.Samples.NpcBasicsExample
{
    /// <summary>Put this on any object. It makes the NPC's brain, spawns the NPC and keeps it running: that is all a game has to do.</summary>
    public sealed class NpcBasicsDemo : MonoBehaviour
    {
        [SerializeField] private Transform npcBody, floor;
        [SerializeField] private Transform pointA, pointB, alarmSpot;
        [SerializeField] private float speed = 3f;

        private NpcWorld _world;
        private NpcInstance _npc;
        private TransformMover _mover;

        private static NpcPosition At(Transform t) => new NpcPosition(t.position.x, t.position.y, t.position.z);

        private void Start()
        {
            Paint(floor, Color.gray); Paint(npcBody, Color.white); Paint(pointA, Color.green); Paint(pointB, Color.cyan); Paint(alarmSpot, Color.red);

            // STEP 1: the brain (one for all NPCs that behave this way).
            var brain = NpcBasicsBrain.Build(At(pointA), At(pointB), At(alarmSpot));

            // STEP 2: a world holds the NPCs. The registry says which C# class does each action; the built-in ones (Wait, MoveTo) are known already.
            _world = new NpcWorld(new NpcRegistry(), new UnityLog());
            _mover = new TransformMover(npcBody, speed);
            _npc = _world.Spawn(brain, new NpcSpawn { Movement = _mover });
        }

        private void Update()
        {
            // STEP 3: every frame, give the world the time (the NPC decides what to do), then let the body move.
            _world.Update(Time.timeAsDouble);
            _mover.Step(Time.deltaTime);
        }

        // A button instead of a key: OnGUI works with both input systems. Sending the event is the whole reaction code.
        private void OnGUI()
        {
            if (GUI.Button(new Rect(10, 10, 160, 40), "Alarm!")) _world.Send(_npc, NpcBasicsBrain.Alarm);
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
