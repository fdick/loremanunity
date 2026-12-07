using System;
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using Loreman.Npc;
using UnityEngine;

namespace Loreman.Dialogues.Samples.NpcCrowdExample
{
    /// <summary>What the game keeps for a crowd: the NPCs' own save (<see cref="NpcWorldSave"/> as JSON text) and what the package leaves to the game, the places of the bodies.</summary>
    [Serializable]
    public sealed class CrowdSave
    {
        public int count;
        public int seed;

        /// <summary>x, z of every body, in the order of spawning. The package does not save where a body is: that is the body's business.</summary>
        public float[] places;

        /// <summary>The text of <c>world.Save().ToJson()</c>.</summary>
        public string npcs;
    }

    /// <summary>The numbers the panel shows (and the tests read).</summary>
    public struct CrowdStats
    {
        public int Active, Near, Far, Asleep;

        /// <summary>How many instances the last update ticked, and how many were due and had to wait because the budget was spent.</summary>
        public int Ticked, Deferred;

        /// <summary>Milliseconds spent inside <c>NpcWorld.Update</c>: the last one, the mean and the worst of the last <see cref="CrowdWorld.Window"/> updates.</summary>
        public double LastMs, AverageMs, WorstMs;

        /// <summary>The sum of the memory variable "laps" of every NPC: it goes up as they walk, and a load puts it back to what it was.</summary>
        public long Laps;
    }

    /// <summary>
    /// A crowd: many NPCs that wander between two places and rest, with no GameObject at all. It owns the world, spawns the NPCs, ticks them, measures the update and saves and loads
    /// them. Plain code (the Unity script only draws it), so that it is tested without a scene.
    /// </summary>
    public sealed class CrowdWorld
    {
        public const int DefaultSeed = 7;

        /// <summary>How many updates the mean and the worst are taken over.</summary>
        public const int Window = 120;

        private readonly BrainProgram _program;
        private readonly NpcVar _from, _to, _rest, _laps;
        private readonly NpcDistanceLod _lod;
        private readonly double[] _ms = new double[Window];
        private int _measured;
        private double _clock;
        private double _lastMs;

        public CrowdWorld(int count, int seed = DefaultSeed, float[] places = null, NpcPosition viewer = default, INpcLog log = null)
        {
            Count = count;
            Seed = seed;
            Side = SideFor(count);
            Viewer = viewer;

            // The brain is made once, for every NPC. What differs between them (the two places, how long they rest) is a parameter, given when each is spawned.
            var b = new BrainBuilder("Wanderer");
            _from = b.Param("from", NpcValue.Zero(NpcValueType.Position));
            _to = b.Param("to", NpcValue.Zero(NpcValueType.Position));
            _rest = b.Param("rest", NpcValue.Duration(2f));
            _laps = b.Memory("laps", 0);
            var goFrom = b.State("GoFrom").MoveTo(_from);
            var restFrom = b.State("RestFrom").Wait(_rest);
            var goTo = b.State("GoTo").MoveTo(_to);
            var restTo = b.State("RestTo").Wait(_rest);
            goFrom.OnSuccess(restFrom);
            restFrom.OnSuccess(goTo);
            goTo.OnSuccess(restTo);
            restTo.OnSuccess(goFrom).Add(_laps, 1);
            b.Start(goFrom);
            _program = b.Build();

            // The policy: how far an NPC is from the viewer decides how often it is ticked. Set before spawning, so that each NPC starts in its class.
            _lod = NpcDistanceLod.Around(() => Viewer);
            _lod.ActiveRadius = 15f;
            _lod.NearRadius = 40f;
            _lod.FarRadius = 90f; // farther than this an NPC sleeps: its walk is timed, so it is woken when it should have arrived
            World = new NpcWorld(new NpcRegistry(), log ?? UnityNpcLog.Instance, (ulong)seed);
            World.Schedule.LodPolicy = _lod;

            for (var i = 0; i < count; i++) Spawn(i, places);
        }

        public NpcWorld World { get; }

        public int Count { get; }

        public int Seed { get; }

        /// <summary>The side of the square the crowd lives in: it grows with the count, so the crowd is as dense whatever it is.</summary>
        public float Side { get; }

        /// <summary>Where the player is. The policy measures from here.</summary>
        public NpcPosition Viewer { get; set; }

        public static float SideFor(int count) => (float)Math.Sqrt(Math.Max(1, count)) * 6f;

        /// <summary>True: Active near the viewer and Near / Far / Asleep farther. False: everybody is Active (what an NPC is without a policy), to see what that costs.</summary>
        public bool UseDistancePolicy
        {
            get => World.Schedule.LodPolicy != null;
            set
            {
                if (value == UseDistancePolicy) return;
                World.Schedule.LodPolicy = value ? _lod : null;
                if (value) return;
                var all = World.Instances;
                for (var i = 0; i < all.Count; i++) all[i].TickClass = NpcTickClass.Active; // without a policy nobody moves them back by itself
            }
        }

        public double BudgetMilliseconds
        {
            get => World.Schedule.BudgetMilliseconds;
            set => World.Schedule.BudgetMilliseconds = value;
        }

        /// <summary>The seconds the world has been ticked for. It starts at 0 in every crowd, also in one that was loaded (what a save holds is relative).</summary>
        public double Clock => _clock;

        /// <summary>Milliseconds the last <see cref="Advance"/> spent inside <c>NpcWorld.Update</c>.</summary>
        public double LastMs => _lastMs;

        private void Spawn(int index, float[] places)
        {
            // everything about an NPC that is not saved comes from the seed and its number, so a loaded crowd gets the same ones back
            var random = new System.Random(Seed * 7919 + index);
            var half = Side / 2f;
            var from = new NpcPosition((float)(random.NextDouble() * Side - half), 0f, (float)(random.NextDouble() * Side - half));
            var angle = random.NextDouble() * Math.PI * 2;
            var length = 6 + random.NextDouble() * 14;
            var to = new NpcPosition(Clamp(from.X + (float)(Math.Cos(angle) * length), half), 0f, Clamp(from.Z + (float)(Math.Sin(angle) * length), half));
            var rest = 1f + (float)random.NextDouble() * 4f;

            var start = places != null && places.Length >= (index + 1) * 2 ? new NpcPosition(places[index * 2], 0f, places[index * 2 + 1]) : from;
            var spawn = new NpcSpawn { Id = "crowd-" + index, Movement = new NpcBodylessMovement(World, null, start) { Speed = 3f } };
            spawn.Set(_from, NpcValue.Position(from)).Set(_to, NpcValue.Position(to)).Set(_rest, NpcValue.Duration(rest));
            World.Spawn(_program, spawn);
        }

        private static float Clamp(float value, float half) => Math.Max(-half, Math.Min(half, value));

        /// <summary>Advances the world by <paramref name="seconds"/> and measures the update.</summary>
        public void Advance(float seconds)
        {
            _clock += seconds;
            var started = Stopwatch.GetTimestamp();
            World.Update(_clock);
            _lastMs = (Stopwatch.GetTimestamp() - started) * 1000.0 / Stopwatch.Frequency;
            _ms[_measured++ % Window] = _lastMs;
        }

        /// <summary>The counters. The classes and the laps go through every NPC, so ask a few times a second, not in every frame.</summary>
        public CrowdStats Stats()
        {
            var stats = new CrowdStats
            {
                Active = World.CountOf(NpcTickClass.Active),
                Near = World.CountOf(NpcTickClass.Near),
                Far = World.CountOf(NpcTickClass.Far),
                Asleep = World.CountOf(NpcTickClass.Asleep),
                Ticked = World.LastTicked,
                Deferred = World.LastDeferred,
                LastMs = _lastMs,
            };
            var taken = Math.Min(_measured, Window);
            for (var i = 0; i < taken; i++)
            {
                stats.AverageMs += _ms[i] / taken;
                if (_ms[i] > stats.WorstMs) stats.WorstMs = _ms[i];
            }
            var all = World.Instances;
            for (var i = 0; i < all.Count; i++) stats.Laps += all[i].Get(_laps).AsInt;
            return stats;
        }

        /// <summary>Where an NPC is (its body is a <see cref="NpcBodylessMovement"/>: a place computed from the time, no object).</summary>
        public bool TryGetPosition(int index, out NpcPosition position)
        {
            var all = World.Instances;
            if (index < 0 || index >= all.Count) { position = default; return false; }
            return all[index].TryGetPosition(out position);
        }

        // ── saving ──

        /// <summary>The save of the crowd as JSON: the NPCs (the package's part) and the places of the bodies (the game's part).</summary>
        public string Save()
        {
            // An NPC of a slow class that has arrived does not know it until its next tick, but its body is at the place already: saved so, it would be told to walk from where it is going to.
            // So everybody is ticked once now (what a game that saves does when it wants the state of the NPCs to be what the bodies say).
            var all = World.Instances;
            for (var i = 0; i < all.Count; i++) World.Tick(all[i], _clock);
            var save = new CrowdSave { count = Count, seed = Seed, places = new float[Count * 2], npcs = World.Save().ToJson() };
            for (var i = 0; i < Count; i++)
            {
                TryGetPosition(i, out var at);
                save.places[i * 2] = at.X;
                save.places[i * 2 + 1] = at.Z;
            }
            return JsonUtility.ToJson(save);
        }

        // a number with a fraction or an exponent: a time or a position, which the same state may write with another last digit
        private static readonly Regex Fraction = new Regex(@"-?\d+\.\d+(?:[eE][-+]?\d+)?|-?\d+[eE][-+]?\d+");

        /// <summary>
        /// Whether two saves say the same. Their texts need not be equal: <c>JsonUtility</c> writes a double with 16 digits or with 17, and a time that was counted from another clock (a loaded world
        /// starts at 0) differs in the last bits. So each save is read and written once more, and the numbers with a fraction are compared to five digits (some are floats); everything else must be equal.
        /// </summary>
        public static bool Same(string a, string b)
        {
            var x = JsonUtility.FromJson<CrowdSave>(a);
            var y = JsonUtility.FromJson<CrowdSave>(b);
            if (x == null || y == null || x.count != y.count || x.seed != y.seed || x.places.Length != y.places.Length) return false;
            for (var i = 0; i < x.places.Length; i++)
                if (Math.Abs(x.places[i] - y.places[i]) > 1e-4f) return false;
            var first = NpcSaveJson.FromJson(x.npcs).ToJson();
            var second = NpcSaveJson.FromJson(y.npcs).ToJson();
            if (Fraction.Replace(first, "#") != Fraction.Replace(second, "#")) return false;
            var one = Fraction.Matches(first);
            var two = Fraction.Matches(second);
            for (var i = 0; i < one.Count; i++)
            {
                var p = double.Parse(one[i].Value, CultureInfo.InvariantCulture);
                var q = double.Parse(two[i].Value, CultureInfo.InvariantCulture);
                if (Math.Abs(p - q) > 1e-5 * Math.Max(1.0, Math.Abs(p))) return false;
            }
            return true;
        }

        /// <summary>
        /// Makes a crowd out of a save, as a game does after it has started again: the same NPCs are spawned (they are not in the save, their parameters come from the seed), the bodies are put
        /// where they were, and then the NPCs are given their saved state. Null with a message when the text is no save of a crowd.
        /// </summary>
        public static CrowdWorld Load(string json, out NpcRestoreReport report, out string error, NpcPosition viewer = default, INpcLog log = null)
        {
            report = null;
            error = null;
            CrowdSave save = null;
            try
            {
                save = string.IsNullOrWhiteSpace(json) ? null : JsonUtility.FromJson<CrowdSave>(json);
            }
            catch (Exception e)
            {
                error = e.Message;
            }
            if (save == null || save.count <= 0 || save.count > 100000 || string.IsNullOrEmpty(save.npcs) || save.places == null || save.places.Length != save.count * 2)
            {
                error = error ?? "This is not the save of a crowd.";
                return null;
            }
            if (!NpcSaveJson.TryFromJson(save.npcs, out var npcs, out error)) return null;
            var crowd = new CrowdWorld(save.count, save.seed, save.places, viewer, log);
            report = crowd.World.Load(npcs);
            return crowd;
        }
    }
}
