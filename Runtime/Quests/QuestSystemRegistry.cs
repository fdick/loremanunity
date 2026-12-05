#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Loreman.Quests
{
    /// <summary>
    /// The quest systems that are alive, so that the Quest Monitor of the editor can find the ones of the running game. Nothing of it is in a player build.
    /// The references are weak: a system that nobody disposes is still collected.
    /// </summary>
    internal static class QuestSystemRegistry
    {
        private static readonly List<WeakReference<QuestSystem>> Systems = new List<WeakReference<QuestSystem>>();
        private static int _made;

        /// <summary>A system was made, disposed, or has finished (or failed) loading.</summary>
        public static event Action Changed;

        /// <summary>The systems that are alive, the oldest first.</summary>
        public static List<QuestSystem> All()
        {
            var alive = new List<QuestSystem>(Systems.Count);
            for (var i = 0; i < Systems.Count; i++)
            {
                if (Systems[i].TryGetTarget(out var system)) alive.Add(system);
                else Systems.RemoveAt(i--);
            }
            return alive;
        }

        public static void Add(QuestSystem system)
        {
            if (IndexOf(system) >= 0) return;
            if (system.RegistryNumber == 0) system.RegistryNumber = ++_made;
            Systems.Add(new WeakReference<QuestSystem>(system));
            Notify();
        }

        public static void Remove(QuestSystem system)
        {
            var index = IndexOf(system);
            if (index < 0) return;
            Systems.RemoveAt(index);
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

        /// <summary>Forgets every system (the listeners stay).</summary>
        public static void Clear()
        {
            Systems.Clear();
            Notify();
        }

        private static int IndexOf(QuestSystem system)
        {
            for (var i = 0; i < Systems.Count; i++)
                if (Systems[i].TryGetTarget(out var other) && ReferenceEquals(other, system)) return i;
            return -1;
        }

        // Without a domain reload on entering Play Mode the systems of the last run (or made in Edit Mode) would still be listed. This is done before
        // the game runs any code of its own, so nothing the new run makes can be lost.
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
