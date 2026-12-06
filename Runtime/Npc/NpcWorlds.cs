using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Loreman.Quests;
using UnityEngine;

namespace Loreman.Npc
{
    /// <summary>
    /// The world of NPCs a game usually needs, made the first time somebody asks for it (<see cref="NpcBrain"/> does), and ticked by one <see cref="NpcWorldRunner"/>: nothing in the scene runs
    /// a loop for each NPC. The classes that do the actions of the NPCs are the game's, so it says once where its table is (<see cref="UseTables"/>), before the first NPC starts:
    /// <code>
    /// [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    /// private static void Boot() => NpcWorlds.UseTables(NpcActionRegistry.Actions, NpcActionRegistry.Queries);   // the table the code generator wrote
    ///
    /// NpcWorlds.Created += world => world.Schedule.LodPolicy = NpcLods.Around(() => player);                    // optional: how often each NPC ticks
    /// </code>
    /// A game that wants its own world (another database, a test) gives it with <see cref="Use"/> or <see cref="Add"/>, and ticks it itself with <see cref="Tick"/> where there is no runner.
    /// </summary>
    public static class NpcWorlds
    {
        private static readonly List<NpcWorld> Worlds = new List<NpcWorld>();
        private static readonly List<NpcActionBinding> ActionTable = new List<NpcActionBinding>();
        private static readonly List<NpcQueryBinding> QueryTable = new List<NpcQueryBinding>();
        private static NpcWorld _default;
        private static Task<NpcWorld> _creating;
        private static NpcWorldRunner _runner;
        private static QuestSystem _quests;
        private static int _epoch;

        /// <summary>The default world, or null until somebody has asked for it.</summary>
        public static NpcWorld Default => _default;

        /// <summary>Every world the runner ticks.</summary>
        public static IReadOnlyList<NpcWorld> All => Worlds;

        /// <summary>The application is closing: nothing is made, and the NPCs of the scenes that go are not taken out one by one (the whole world goes).</summary>
        public static bool IsQuitting { get; internal set; }

        /// <summary>
        /// The default world waits for the shared quest system (<see cref="LoremanQuests"/>) to load before it is made, and uses it, unless <see cref="UseQuestsAsync"/> gave it another (default: true).
        /// A project with no quests loads nothing. Turn it off for a game that gives its world quests itself, or has none.
        /// </summary>
        public static bool UseSharedQuests { get; set; } = true;

        /// <summary>A world was made by <see cref="GetAsync"/> or <see cref="CreateWorld"/>, before any NPC is in it: the place to set its schedule, its inventory.</summary>
        public static event Action<NpcWorld> Created;

        /// <summary>
        /// The classes of the game behind the declarations of the NPCs: the table the code generator wrote (<c>NpcActionRegistry.Actions</c>, <c>.Queries</c>). May be called for each Loreman project
        /// of the game. Call it before the world is made; a world reads its classes once. The same table again does nothing.
        /// </summary>
        public static void UseTables(IReadOnlyList<NpcActionBinding> actions, IReadOnlyList<NpcQueryBinding> queries = null)
        {
            var added = false;
            if (actions != null)
                foreach (var action in actions)
                    if (action != null && !ActionTable.Contains(action))
                    {
                        ActionTable.Add(action);
                        added = true;
                    }
            if (queries != null)
                foreach (var query in queries)
                    if (query != null && !QueryTable.Contains(query))
                    {
                        QueryTable.Add(query);
                        added = true;
                    }
            // the same table again (a scene that is loaded twice says it each time) is nothing; a table the world has not seen is too late
            if (added && _default != null) UnityNpcLog.Instance.Error("Loreman: NpcWorlds.UseTables was called after the world of the NPCs was made; it does not reach the world. Call it before the first NPC starts.", null);
        }

        /// <summary>The quests the NPCs start and complete, and their conditions ask about. Waits for the system to load. Worlds made later take it too; the shared one (<see cref="LoremanQuests"/>) is taken when it is loaded.</summary>
        public static async Task UseQuestsAsync(QuestSystem quests)
        {
            if (quests == null) throw new ArgumentNullException(nameof(quests));
            await quests.InitializeAsync();
            _quests = quests;
            foreach (var world in Worlds) AttachQuests(world);
        }

        /// <summary>The default world, made (and the NPCs loaded) the first time. The token only ends the waiting of this caller.</summary>
        public static Task<NpcWorld> GetAsync(CancellationToken cancellationToken = default)
        {
            if (_default != null) return Task.FromResult(_default);
            var task = _creating;
            if (task == null)
            {
                task = CreateDefaultAsync(_epoch);
                if (!task.IsCompleted) _creating = task; // one that is over (made, or failed at once) is not kept: the next ask looks again
            }
            return cancellationToken.CanBeCanceled ? Wait(task, cancellationToken) : task;
        }

        private static async Task<NpcWorld> CreateDefaultAsync(int epoch)
        {
            try
            {
                var database = await LoremanNpcs.GetAsync();
                if (epoch != _epoch) throw new OperationCanceledException("Loreman: the NPC worlds were released while the NPCs were loading.");
                if (_default != null) return _default; // somebody gave one while this waited
                await LoadQuestsAsync();
                if (epoch != _epoch) throw new OperationCanceledException("Loreman: the NPC worlds were released while the quests were loading.");
                if (_default != null) return _default;
                var world = CreateWorld(database);
                Use(world);
                return world;
            }
            finally
            {
                if (epoch == _epoch) _creating = null; // a failure is tried again by the next ask
            }
        }

        // The actions of an NPC start and complete quests and its conditions ask about them: a world made before the quests are there would call every such condition false.
        private static async Task LoadQuestsAsync()
        {
            if (_quests != null || !UseSharedQuests) return;
            try
            {
                await LoremanQuests.GetAsync();
            }
            catch (Exception e)
            {
                UnityNpcLog.Instance.Warning("Loreman: the quests could not be loaded for the NPCs (" + e.Message + "): the quest actions and conditions of the NPCs will not work. " +
                                             "Give the world the quests yourself (NpcWorlds.UseQuestsAsync), or turn this off (NpcWorlds.UseSharedQuests).");
            }
        }

        private static async Task<NpcWorld> Wait(Task<NpcWorld> loading, CancellationToken cancellationToken)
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

        /// <summary>
        /// Makes a world for a database: its registry holds the classes of <see cref="UseTables"/> bound to the declarations of the database, and it uses the quests given to
        /// <see cref="UseQuestsAsync"/> (or the shared ones, when they are loaded). It is not ticked until it is given to <see cref="Use"/> or <see cref="Add"/>.
        /// </summary>
        public static NpcWorld CreateWorld(NpcDatabase database, INpcLog log = null)
        {
            if (database == null) throw new ArgumentNullException(nameof(database));
            log = log ?? UnityNpcLog.Instance;
            var registry = new NpcRegistry();
            if (ActionTable.Count > 0 || QueryTable.Count > 0) database.Bind(registry, ActionTable, QueryTable, log);
            else if (database.Actions.Count + database.Queries.Count > 0)
                log.Warning("Loreman: the NPCs need classes for " + database.Actions.Count + " actions and " + database.Queries.Count + " queries and the game has given none. Generate the code (Tools → Loreman → NPC) and call " +
                            "NpcWorlds.UseTables(NpcActionRegistry.Actions, NpcActionRegistry.Queries) before the first NPC starts, or the states that use them fail.");
            var world = new NpcWorld(registry, log);
            AttachQuests(world);
#if UNITY_EDITOR
            NpcWorldRegistry.Add(world); // the Brain Monitor lists it
#endif
            Created?.Invoke(world);
            return world;
        }

        /// <summary>Makes this the default world and has it ticked by the runner.</summary>
        public static void Use(NpcWorld world)
        {
            if (world == null) throw new ArgumentNullException(nameof(world));
            _default = world;
            Add(world);
        }

        /// <summary>Has the runner tick another world as well.</summary>
        public static void Add(NpcWorld world)
        {
            if (world == null) throw new ArgumentNullException(nameof(world));
            if (!Worlds.Contains(world)) Worlds.Add(world);
#if UNITY_EDITOR
            NpcWorldRegistry.Add(world);
#endif
            EnsureRunner();
        }

        /// <summary>
        /// Lists a world for the Brain Monitor of the editor and does nothing else: no runner ticks it. For a game that makes a world and ticks it itself (<see cref="NpcWorld.Update"/> in its own loop);
        /// <see cref="Add"/> and <see cref="Use"/> would have the runner tick it as well, twice. In a player build the call does nothing, so it needs no <c>#if UNITY_EDITOR</c>.
        /// </summary>
        public static void Watch(NpcWorld world)
        {
            if (world == null) throw new ArgumentNullException(nameof(world));
#if UNITY_EDITOR
            NpcWorldRegistry.Add(world);
#endif
        }

        public static void Remove(NpcWorld world)
        {
            Worlds.Remove(world);
#if UNITY_EDITOR
            NpcWorldRegistry.Remove(world);
#endif
            if (ReferenceEquals(_default, world)) _default = null;
        }

        /// <summary>Ticks every world (what the runner does each frame). Where there is no runner (a test, a game with its own loop) call it by hand.</summary>
        public static void Tick(double now)
        {
            for (var i = 0; i < Worlds.Count; i++)
            {
                try
                {
                    Worlds[i].Update(now);
                }
                catch (Exception e)
                {
                    Debug.LogException(e); // one world must not stop the others
                }
            }
        }

        // ── saving ──

        /// <summary>
        /// The state of the NPCs of a world (the default one when none is given), to put in the save of the game: see <see cref="NpcWorld.Save"/>. Time in it is relative, so a build that is newer,
        /// and a world with another clock, can load it (<see cref="Load"/>).
        /// </summary>
        public static NpcWorldSave Save(NpcWorld world = null, INpcEntityResolver resolver = null) => WorldOrDefault(world).Save(resolver);

        /// <summary>The same as <see cref="Save"/>, as JSON text (<see cref="NpcSaveJson"/>).</summary>
        public static string SaveToJson(NpcWorld world = null, INpcEntityResolver resolver = null, bool prettyPrint = false) => Save(world, resolver).ToJson(prettyPrint);

        /// <summary>
        /// Gives the NPCs of a world (the default one when none is given) their saved state: see <see cref="NpcWorld.Load"/>. An NPC that is not spawned yet gets its record when it is (an <see cref="NpcBrain"/>
        /// does, when its object starts), so a save can be loaded before the scene is. The report is logged in a few lines when anything was reset. <paramref name="database"/> lets the report tell an NPC that
        /// is gone from the build from one that is not spawned yet.
        /// </summary>
        public static NpcRestoreReport Load(NpcWorldSave save, NpcWorld world = null, INpcEntityResolver resolver = null, NpcDatabase database = null)
        {
            world = world ?? _default;
            if (world == null) return NoWorldReport();
            return world.Load(save, resolver, database == null ? (Func<Guid, bool>)null : id => database.TryGet(id, out _));
        }

        // a game that loads before its world exists (await NpcWorlds.GetAsync() first) is told, not thrown at
        private static NpcRestoreReport NoWorldReport()
        {
            var report = NpcRestoreReport.Refused(NpcRestoreReason.NoWorld, "There is no world of NPCs yet: await NpcWorlds.GetAsync() (or give the world) before loading. Nothing was loaded.");
            UnityNpcLog.Instance.Warning("Loreman: loading the saved NPCs: " + report.Summary());
            return report;
        }

        /// <summary>Loads a save from JSON text; text that is none loads nothing, and the report says so.</summary>
        public static NpcRestoreReport LoadFromJson(string json, NpcWorld world = null, INpcEntityResolver resolver = null, NpcDatabase database = null)
        {
            if (NpcSaveJson.TryFromJson(json, out var save, out var error)) return Load(save, world, resolver, database);
            var report = NpcRestoreReport.Refused(NpcRestoreReason.InvalidSave, error);
            UnityNpcLog.Instance.Warning("Loreman: loading the saved NPCs: " + report.Summary());
            return report;
        }

        private static NpcWorld WorldOrDefault(NpcWorld world)
        {
            if (world != null) return world;
            return _default ?? throw new InvalidOperationException("Loreman: there is no world of NPCs yet (await NpcWorlds.GetAsync() first, or give the world).");
        }

        /// <summary>Lets the worlds, the tables and the quests go (they are made again when asked for). The NPCs of a scene lose their world: they are not respawned.</summary>
        public static void Release()
        {
            _epoch++;
            _creating = null;
            _default = null;
            Worlds.Clear();
#if UNITY_EDITOR
            NpcWorldRegistry.Clear();
#endif
            ActionTable.Clear();
            QueryTable.Clear();
            _quests = null;
        }

        private static void AttachQuests(NpcWorld world)
        {
            var quests = _quests ?? (LoremanQuests.IsReady ? LoremanQuests.Shared : null);
            if (quests == null || !quests.IsReady || world.Quests != null) return;
            world.Quests = quests;
            world.QuestStates = new NpcQuestJournalStates(quests.Journal);
        }

        private static void EnsureRunner()
        {
            if (!Application.isPlaying || IsQuitting || _runner != null) return;
            var made = new GameObject("Loreman NPC Runner");
            UnityEngine.Object.DontDestroyOnLoad(made);
            _runner = made.AddComponent<NpcWorldRunner>();
        }

        // With "Enter Play Mode Options" (no domain reload) statics survive between runs: the worlds of the last run, its runner and its quitting flag must not.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        internal static void Forget()
        {
            Release();
            _runner = null;
            IsQuitting = false;
            Created = null;
            Application.quitting -= OnQuitting;
            Application.quitting += OnQuitting;
        }

        private static void OnQuitting() => IsQuitting = true;
    }

    /// <summary>
    /// Ticks the worlds of <see cref="NpcWorlds"/> once a frame. It is made by <see cref="NpcWorlds"/>; nothing needs to be put in a scene. The NPCs themselves have no <c>Update</c>:
    /// what runs each frame is this one component, which gives the worlds the time (the scaled time of the game, so a pause stops the NPCs).
    /// </summary>
    [AddComponentMenu("")]
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-50)]
    public sealed class NpcWorldRunner : MonoBehaviour
    {
        [Tooltip("Tick with the time that goes on while the game is paused (Time.timeScale 0), instead of the time of the game.")]
        [SerializeField] private bool unscaledTime;

        public bool UnscaledTime
        {
            get => unscaledTime;
            set => unscaledTime = value;
        }

        private void Update() => NpcWorlds.Tick(unscaledTime ? Time.unscaledTimeAsDouble : Time.timeAsDouble);
    }
}
