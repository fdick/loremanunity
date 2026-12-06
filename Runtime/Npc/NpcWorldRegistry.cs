#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Loreman.Npc
{
    /// <summary>
    /// The worlds of NPCs that are alive, so that the Brain Monitor of the editor can find the ones of the running game. Nothing of it is in a player build. The references are weak: a world that
    /// nobody removes is still collected. <see cref="NpcWorlds"/> lists the worlds it makes (<c>CreateWorld</c>) or is given (<c>Use</c>, <c>Add</c>: the runner ticks those); a world a game makes and ticks by itself is listed with <c>NpcWorlds.Watch</c>, which does not have the runner tick it.
    /// </summary>
    internal static class NpcWorldRegistry
    {
        private static readonly List<WeakReference<NpcWorld>> Worlds = new List<WeakReference<NpcWorld>>();
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<NpcWorld, object> Numbers = new System.Runtime.CompilerServices.ConditionalWeakTable<NpcWorld, object>();
        private static int _made;

        /// <summary>A world was added or removed.</summary>
        public static event Action Changed;

        /// <summary>The worlds that are alive, the oldest first.</summary>
        public static List<NpcWorld> All()
        {
            var alive = new List<NpcWorld>(Worlds.Count);
            for (var i = 0; i < Worlds.Count; i++)
            {
                if (Worlds[i].TryGetTarget(out var world)) alive.Add(world);
                else Worlds.RemoveAt(i--);
            }
            return alive;
        }

        public static void Add(NpcWorld world)
        {
            if (world == null || IndexOf(world) >= 0) return;
            if (!Numbers.TryGetValue(world, out _)) Numbers.Add(world, ++_made);
            Worlds.Add(new WeakReference<NpcWorld>(world));
            Notify();
        }

        /// <summary>The number the editor lists the world by (1 for the first made); 0 for one that was never added.</summary>
        public static int NumberOf(NpcWorld world) => world != null && Numbers.TryGetValue(world, out var number) ? (int)number : 0;

        public static void Remove(NpcWorld world)
        {
            var index = IndexOf(world);
            if (index < 0) return;
            Worlds.RemoveAt(index);
            Notify();
        }

        public static void Notify()
        {
            if (Changed == null) return;
            foreach (var handler in Changed.GetInvocationList())
            {
                try
                {
                    ((Action)handler)();
                }
                catch (Exception e)
                {
                    Debug.LogException(e); // a window of the editor must never break the game
                }
            }
        }

        /// <summary>Forgets every world (the listeners stay).</summary>
        public static void Clear()
        {
            Worlds.Clear();
            Notify();
        }

        private static int IndexOf(NpcWorld world)
        {
            for (var i = 0; i < Worlds.Count; i++)
                if (Worlds[i].TryGetTarget(out var other) && ReferenceEquals(other, world)) return i;
            return -1;
        }

        // Without a domain reload on entering Play Mode the worlds of the last run would still be listed (a world is not told it was left behind).
        [UnityEditor.InitializeOnLoadMethod]
        private static void ForgetWhenPlayBegins()
        {
            UnityEditor.EditorApplication.playModeStateChanged += change =>
            {
                if (change == UnityEditor.PlayModeStateChange.ExitingEditMode) Clear();
            };
        }
    }
}
#endif
