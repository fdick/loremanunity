using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Loreman.Npc;
using UnityEngine;
using UnityEngine.Rendering;
using Debug = UnityEngine.Debug;

namespace Loreman.Dialogues.Samples.NpcCrowdExample
{
    /// <summary>
    /// Draws a <see cref="CrowdWorld"/> and gives it buttons. The NPCs have no GameObjects: each frame their places are written into four arrays (one for each tick class, so the colour
    /// shows the class) and drawn with a few instanced calls. Read <see cref="CrowdWorld"/> for what the sample is about.
    /// </summary>
    public sealed class NpcCrowdDemo : MonoBehaviour
    {
        [SerializeField] private Transform player, floor;
        [SerializeField] private Camera view;
        [SerializeField] private int count = 1000;

        private static readonly int[] Counts = { 100, 500, 1000, 2000 };
        private static readonly string[] CountNames = { "100", "500", "1000", "2000" };
        private static readonly Color[] ClassColors = { new Color(0.3f, 1f, 0.3f), new Color(1f, 0.9f, 0.2f), new Color(1f, 0.55f, 0.15f), new Color(0.35f, 0.35f, 0.45f) };

        private CrowdWorld _crowd;
        private CrowdStats _stats;
        private float _statsAt = -1f;
        private Mesh _mesh;
        private readonly Material[] _materials = new Material[4];
        private Matrix4x4[][] _places;
        private readonly int[] _drawn = new int[4];
        private bool _policy = true, _budget, _auto = true;
        private string _saved, _message = "";
        private readonly HashSet<KeyCode> _keys = new HashSet<KeyCode>();
        private Vector2 _pad;

        public CrowdWorld Crowd => _crowd;

        public int Count => count;

        public bool UseDistancePolicy => _policy;

        /// <summary>The save that Save keeps in memory (null before the first one).</summary>
        public string SavedText => _saved;

        public Transform Player => player;

        /// <summary>The line under the buttons: what the last button did.</summary>
        public string Message => _message;

        public bool AutoWalk
        {
            get => _auto;
            set => _auto = value;
        }

        public static string SavePath => Path.Combine(Application.persistentDataPath, "npc-crowd.json");

        private void Start()
        {
            // a cube to draw and a material to draw it with: the one the pipeline in use gives primitives (magenta otherwise in URP/HDRP), one copy for each colour
            var probe = GameObject.CreatePrimitive(PrimitiveType.Cube);
            _mesh = probe.GetComponent<MeshFilter>().sharedMesh;
            var pipeline = GraphicsSettings.currentRenderPipeline;
            var source = pipeline != null && pipeline.defaultMaterial != null ? pipeline.defaultMaterial : probe.GetComponent<Renderer>().sharedMaterial;
            for (var i = 0; i < _materials.Length; i++) _materials[i] = new Material(source) { color = ClassColors[i], enableInstancing = true };
            Destroy(probe);
            Paint(floor, new Color(0.25f, 0.25f, 0.25f));
            Paint(player, Color.white);
            view.orthographic = true;
            view.orthographicSize = 55f;

            Spawn(count);
        }

        private static void Paint(Transform t, Color color)
        {
            var r = t.GetComponent<Renderer>();
            var pipeline = GraphicsSettings.currentRenderPipeline;
            var source = pipeline != null && pipeline.defaultMaterial != null ? pipeline.defaultMaterial : r.sharedMaterial;
            r.sharedMaterial = new Material(source) { color = color };
        }

        private NpcPosition Viewer => new NpcPosition(player.position.x, 0f, player.position.z);

        /// <summary>A new crowd of this many NPCs (the old one is let go).</summary>
        public void Spawn(int n)
        {
            var watch = Stopwatch.StartNew();
            Replace(new CrowdWorld(n, CrowdWorld.DefaultSeed, null, Viewer));
            _message = "Spawned " + n + " NPCs in " + watch.Elapsed.TotalMilliseconds.ToString("0") + " ms.";
        }

        private void Replace(CrowdWorld crowd)
        {
            if (_crowd != null) NpcWorlds.Remove(_crowd.World);
            _crowd = crowd;
            count = crowd.Count;
            NpcWorlds.Watch(crowd.World); // only so that Tools > Loreman > Brain Monitor lists this world; a game does not need it
            crowd.UseDistancePolicy = _policy;
            crowd.BudgetMilliseconds = _budget ? 0.3 : 0;
            if (_places == null || _places[0].Length < count)
            {
                _places = new Matrix4x4[4][];
                for (var i = 0; i < 4; i++) _places[i] = new Matrix4x4[count];
            }
            floor.localScale = new Vector3(crowd.Side / 10f + 2f, 1f, crowd.Side / 10f + 2f);
            _statsAt = -1f;
        }

        private void Update()
        {
            MovePlayer();
            _crowd.Viewer = Viewer;
            _crowd.Advance(Mathf.Min(Time.deltaTime, 0.1f)); // the crowd is ticked by hand: one call, measured inside
            if (Time.unscaledTime - _statsAt > 0.25f)
            {
                _stats = _crowd.Stats();
                _statsAt = Time.unscaledTime;
            }
        }

        private void MovePlayer()
        {
            if (_auto)
            {
                // a slow walk across the town, so the classes change without any input
                var t = Time.timeSinceLevelLoad;
                var reach = _crowd.Side * 0.4f;
                player.position = new Vector3(Mathf.Sin(t * 0.09f) * reach, 1f, Mathf.Cos(t * 0.063f) * reach);
                return;
            }
            var move = _pad + new Vector2(Axis(KeyCode.D, KeyCode.RightArrow) - Axis(KeyCode.A, KeyCode.LeftArrow), Axis(KeyCode.W, KeyCode.UpArrow) - Axis(KeyCode.S, KeyCode.DownArrow));
            if (move.sqrMagnitude > 1f) move.Normalize();
            var half = _crowd.Side / 2f;
            var next = player.position + new Vector3(move.x, 0f, move.y) * (25f * Time.deltaTime);
            player.position = new Vector3(Mathf.Clamp(next.x, -half, half), 1f, Mathf.Clamp(next.z, -half, half));
        }

        private float Axis(KeyCode a, KeyCode b) => _keys.Contains(a) || _keys.Contains(b) ? 1f : 0f;

        private void LateUpdate()
        {
            view.transform.SetPositionAndRotation(player.position + Vector3.up * 100f, Quaternion.Euler(90f, 0f, 0f));
            Draw();
        }

        // Every NPC is a small cube at the place its body says, in the colour of its class: green Active, yellow Near, orange Far, grey Asleep.
        private void Draw()
        {
            Array.Clear(_drawn, 0, _drawn.Length);
            var all = _crowd.World.Instances;
            for (var i = 0; i < all.Count; i++)
            {
                var npc = all[i];
                if (!npc.TryGetPosition(out var at)) continue;
                var c = (int)npc.TickClass;
                _places[c][_drawn[c]++] = Matrix4x4.TRS(new Vector3(at.X, 0.4f, at.Z), Quaternion.identity, new Vector3(0.8f, 0.8f, 0.8f));
            }
            var bounds = new Bounds(Vector3.zero, new Vector3(10000f, 100f, 10000f));
            for (var c = 0; c < 4; c++)
            {
                var parameters = new RenderParams(_materials[c]) { worldBounds = bounds, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false };
                for (var start = 0; start < _drawn[c]; start += 1023) // one call takes at most 1023 instances
                    Graphics.RenderMeshInstanced(parameters, _mesh, 0, _places[c], Math.Min(1023, _drawn[c] - start), start);
            }
        }

        // ── saving ──

        /// <summary>Keeps the save of the crowd in memory and in a file (the file is optional: a game puts the text wherever its saves go).</summary>
        public void Save()
        {
            var watch = Stopwatch.StartNew();
            _saved = _crowd.Save();
            var took = watch.Elapsed.TotalMilliseconds;
            var where = "memory";
            try
            {
                File.WriteAllText(SavePath, _saved);
                where += " and " + SavePath;
            }
            catch (Exception e)
            {
                Debug.LogWarning("Loreman sample: the save could not be written to a file: " + e.Message);
            }
            _message = "Saved " + _crowd.Count + " NPCs: " + (_saved.Length / 1024) + " KB of JSON in " + took.ToString("0.0") + " ms, to " + where + ".";
        }

        /// <summary>
        /// Loads the saved crowd as a game does when it starts again: a crowd is made from the save (the NPCs are spawned, their bodies put where they were) and given its state.
        /// Then it saves again at once: nothing moved, so the save must say the same.
        /// </summary>
        public void Load()
        {
            var text = _saved;
            if (text == null)
            {
                try
                {
                    text = File.Exists(SavePath) ? File.ReadAllText(SavePath) : null;
                }
                catch (Exception e)
                {
                    Debug.LogWarning("Loreman sample: the save could not be read: " + e.Message);
                }
            }
            if (text == null)
            {
                _message = "Nothing is saved yet: press Save first.";
                return;
            }
            var watch = Stopwatch.StartNew();
            var crowd = CrowdWorld.Load(text, out var report, out var error, Viewer);
            var took = watch.Elapsed.TotalMilliseconds;
            if (crowd == null)
            {
                _message = "Could not load: " + error;
                return;
            }
            Replace(crowd);
            var same = CrowdWorld.Same(crowd.Save(), text);
            _message = "Loaded " + report.Restored + " NPCs in " + took.ToString("0.0") + " ms" + (report.HasResets ? "; resets: " + report.Summary() : "") +
                       "; saved again at once it says " + (same ? "the same" : "NOT the same") + ".";
        }

        // ── the screen ──

        private void OnGUI()
        {
            var scale = Mathf.Max(1f, Screen.height / 540f);
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            var width = Screen.width / scale;
            GUI.skin.label.richText = true;
            var e = Event.current;
            if (e.type == EventType.KeyDown) _keys.Add(e.keyCode);
            else if (e.type == EventType.KeyUp) _keys.Remove(e.keyCode);

            GUI.Box(new Rect(6, 6, 430, 312), GUIContent.none);
            GUI.Label(new Rect(14, 10, 410, 22), "<b>NPC Crowd</b>: " + _crowd.Count + " NPCs, no GameObjects");
            var chosen = GUI.Toolbar(new Rect(14, 34, 250, 26), Array.IndexOf(Counts, count), CountNames);
            if (chosen >= 0 && Counts[chosen] != count) Spawn(Counts[chosen]);
            GUI.Label(new Rect(270, 38, 160, 22), "NPCs (respawns)");

            var policy = GUI.Toggle(new Rect(14, 66, 420, 22), _policy, " Distance LOD (off: every NPC Active)");
            if (policy != _policy)
            {
                _policy = policy;
                _crowd.UseDistancePolicy = policy;
            }
            var budget = GUI.Toggle(new Rect(14, 88, 420, 22), _budget, " Budget 0.3 ms for an update (the rest waits)");
            if (budget != _budget)
            {
                _budget = budget;
                _crowd.BudgetMilliseconds = budget ? 0.3 : 0;
            }
            _auto = GUI.Toggle(new Rect(14, 110, 420, 22), _auto, " The player walks by itself (off: WASD, arrows or the buttons)");

            GUI.Label(new Rect(14, 138, 420, 22), "In a class:  <color=#4dff4d>Active " + _stats.Active + "</color>   <color=#ffe633>Near " + _stats.Near + "</color>   <color=#ff8c26>Far " + _stats.Far +
                                                  "</color>   <color=#9a9ab0>Asleep " + _stats.Asleep + "</color>");
            GUI.Label(new Rect(14, 160, 420, 22), "Ticked in the last frame: " + _stats.Ticked + "     deferred by the budget: " + _stats.Deferred);
            GUI.Label(new Rect(14, 182, 420, 22), "NpcWorld.Update: " + _stats.LastMs.ToString("0.000") + " ms now, mean " + _stats.AverageMs.ToString("0.000") + ", worst " + _stats.WorstMs.ToString("0.000") +
                                                  " (last " + CrowdWorld.Window + ")");
            GUI.Label(new Rect(14, 204, 420, 22), "Laps walked, the sum of their memory: " + _stats.Laps);

            if (GUI.Button(new Rect(14, 232, 100, 30), "Save")) Save();
            if (GUI.Button(new Rect(120, 232, 100, 30), "Load")) Load();
            GUI.Label(new Rect(14, 266, 414, 50), _message);

            DrawPad(width);
        }

        private void DrawPad(float width)
        {
            var pad = Vector2.zero;
            var x = width - 130;
            if (GUI.RepeatButton(new Rect(x + 40, 10, 40, 40), "^")) pad.y += 1;
            if (GUI.RepeatButton(new Rect(x, 54, 40, 40), "<")) pad.x -= 1;
            if (GUI.RepeatButton(new Rect(x + 40, 54, 40, 40), "v")) pad.y -= 1;
            if (GUI.RepeatButton(new Rect(x + 80, 54, 40, 40), ">")) pad.x += 1;
            if (Event.current.type == EventType.Repaint) _pad = pad;
        }
    }
}
