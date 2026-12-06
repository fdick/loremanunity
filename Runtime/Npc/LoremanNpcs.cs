using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace Loreman.Npc
{
    /// <summary>
    /// The one NPC database a game usually needs, made the first time somebody asks. Nothing to set up:
    /// <code>
    /// var npcs = await LoremanNpcs.GetAsync();
    /// var guard = npcs.Get(guardReference).Spawn(world);
    /// </code>
    /// A game that wants its own (another loader, a test) makes an <see cref="NpcDatabase"/> itself, or gives this one with <see cref="Use"/>.
    /// </summary>
    public static class LoremanNpcs
    {
        private static NpcDatabase _shared;
        private static Task<NpcDatabase> _loading;

        /// <summary>The shared database, or null while nobody has asked for it yet. Check <see cref="IsReady"/> before using it without awaiting.</summary>
        public static NpcDatabase Database => _shared;

        public static bool IsReady => _shared != null && _shared.IsReady;

        /// <summary>
        /// The shared database, loaded (it is made and loaded the first time; the next calls give the same one). The token only ends the waiting of this caller: the loading is shared,
        /// so one caller giving up does not stop it for the others.
        /// </summary>
        public static Task<NpcDatabase> GetAsync(CancellationToken cancellationToken = default)
        {
            var task = _loading;
            if (task == null)
            {
                if (_shared == null) _shared = NpcDatabase.CreateDefault();
                task = LoadAsync(_shared);
                _loading = task;
                if (task.IsCompleted && !task.IsCompletedSuccessfully) _loading = null; // it failed before it could be remembered: the next ask tries again
            }
            return cancellationToken.CanBeCanceled ? Wait(task, cancellationToken) : task;
        }

        private static async Task<NpcDatabase> LoadAsync(NpcDatabase database)
        {
            try
            {
                await database.InitializeAsync(CancellationToken.None);
                return database;
            }
            catch
            {
                _loading = null; // the next ask tries again
                throw;
            }
        }

        private static async Task<NpcDatabase> Wait(Task<NpcDatabase> loading, CancellationToken cancellationToken)
        {
            if (!loading.IsCompleted)
            {
                var cancelled = new TaskCompletionSource<bool>();
                using (cancellationToken.Register(() => cancelled.TrySetResult(true)))
                {
                    if (await Task.WhenAny(loading, cancelled.Task) != loading) throw new OperationCanceledException(cancellationToken);
                }
            }
            return await loading;
        }

        /// <summary>Uses this database as the shared one (a game with its own loader, a test). The old one is disposed.</summary>
        public static void Use(NpcDatabase database)
        {
            if (!ReferenceEquals(_shared, database)) _shared?.Dispose();
            _shared = database;
            _loading = null;
        }

        /// <summary>Lets the shared database go (it is made again when asked for).</summary>
        public static void Release()
        {
            _shared?.Dispose();
            _shared = null;
            _loading = null;
        }

        // With "Enter Play Mode Options" (no domain reload) statics survive between runs: a database of the last run points at assets that are gone. It is let go of,
        // so that what it holds (Addressables handles, the language listener of Localization) does not stay behind.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        internal static void Reset()
        {
            var old = _shared;
            _shared = null;
            _loading = null;
            try
            {
                old?.Dispose();
            }
            catch (Exception e)
            {
                Debug.LogException(e); // what the last run held may be gone already: the new run goes on
            }
        }
    }
}
