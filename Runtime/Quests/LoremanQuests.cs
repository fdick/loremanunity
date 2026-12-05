using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace Loreman.Quests
{
    /// <summary>
    /// The one quest system a game usually needs, made the first time somebody asks; the triggers of a scene use it too. Nothing to set up:
    /// <code>
    /// var quests = await LoremanQuests.GetAsync();
    /// quests.StartChain(mainStory);
    /// </code>
    /// It lives as long as the game does, so the state of the quests carries over from scene to scene. A game that wants its own (another loader, a test)
    /// makes a <see cref="QuestSystem"/> itself, or gives this one with <see cref="Use"/>.
    /// </summary>
    public static class LoremanQuests
    {
        private static QuestSystem _shared;
        private static Task<QuestSystem> _loading;

        /// <summary>The shared system, or null while nobody has asked for it yet. Check <see cref="IsReady"/> before using it without awaiting.</summary>
        public static QuestSystem Shared => _shared;

        public static bool IsReady => _shared != null && _shared.IsReady;

        /// <summary>The shared system, loaded (it is made and loaded the first time; the next calls give the same one).</summary>
        public static Task<QuestSystem> GetAsync(CancellationToken cancellationToken = default)
        {
            if (_loading == null)
            {
                if (_shared == null) _shared = QuestSystem.CreateDefault();
                var loading = LoadAsync(_shared, cancellationToken);
                _loading = loading;
                if (loading.IsCompleted && !loading.IsCompletedSuccessfully) _loading = null; // it failed before it could be remembered: the next ask tries again
                return loading;
            }
            return _loading;
        }

        private static async Task<QuestSystem> LoadAsync(QuestSystem system, CancellationToken cancellationToken)
        {
            try
            {
                await system.InitializeAsync(cancellationToken);
                return system;
            }
            catch
            {
                _loading = null; // the next ask tries again
                throw;
            }
        }

        /// <summary>Uses this system as the shared one (a game with its own loader, a test). The old one is disposed.</summary>
        public static void Use(QuestSystem system)
        {
            if (!ReferenceEquals(_shared, system)) _shared?.Dispose();
            _shared = system;
            _loading = null;
#if UNITY_EDITOR
            QuestSystemRegistry.Notify(); // which one is the shared one has changed
#endif
        }

        /// <summary>Lets the shared system go, with the state of the quests (it is made again when asked for).</summary>
        public static void Release()
        {
            _shared?.Dispose();
            _shared = null;
            _loading = null;
        }

        // With "Enter Play Mode Options" (no domain reload) statics survive between runs: a system of the last run points at assets that are gone.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset()
        {
            _shared = null;
            _loading = null;
        }
    }
}
