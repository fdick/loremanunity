using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

namespace Loreman.Npc
{
    /// <summary>
    /// An NPC of Loreman in a scene: pick the NPC, and when the object is enabled the NPC is spawned in the world of the game (<see cref="NpcWorlds"/>); when the object is disabled or destroyed it is
    /// taken out again. The brain it runs is the one Loreman made, and what it does is done by the classes of the game (the generated ones) and by its body, an <see cref="IMovement"/> on the same object
    /// (<see cref="TransformMovement"/> to begin with). The component has no <c>Update</c>: the <see cref="NpcWorldRunner"/> ticks the whole world.
    /// <list type="bullet">
    /// <item><b>NPC</b>: a list with a search box of what the importer made. <b>Instance id</b>: kept in the scene, so a saved game finds the same NPC again; a copy of the object gets a new one.</item>
    /// <item><b>Parameters</b>: values for this NPC's parameters, instead of the ones Loreman says. <b>Markers</b>: the object that is each marker of Loreman for this NPC (a marker the NPC has no binding
    /// for is looked for among the <see cref="NpcMarker"/>s of the scene).</item>
    /// <item><b>Events</b>: <see cref="OnSpawned"/> and <see cref="OnStateEntered"/>; <see cref="Send(string)"/> sends the NPC an event, from a button for instance.</item>
    /// </list>
    /// The instance is <see cref="Instance"/> once it is spawned (the NPCs load on their own time: wait for <see cref="Spawned"/>). Many NPCs, or NPCs far away, need no GameObject at all: they can be spawned
    /// in the world with <see cref="NpcDefinition.Spawn"/> and ticked in the core only.
    /// </summary>
    [AddComponentMenu("Loreman/NPC/NPC Brain")]
    [DisallowMultipleComponent]
    public sealed class NpcBrain : MonoBehaviour, INpcLocated
    {
        [Tooltip("The NPC of Loreman this object is.")]
        [SerializeField] private NpcReference npc;

        [Tooltip("Names this NPC in a saved game and in the world. Made by the editor; a copy of the object gets another one. Empty: one is made for each run.")]
        [SerializeField] private string instanceId = string.Empty;

        [Tooltip("How often the NPC is ticked when it starts. A level-of-detail policy of the world may change it later.")]
        [SerializeField] private NpcStartClass tickClass = NpcStartClass.FromNpc;

        [Tooltip("When the object is disabled or destroyed, keep the state of the NPC in the world as a saved record: it is given back when the NPC is spawned again, and a save writes it. Off: the state is lost and the brain starts anew.")]
        [SerializeField] private bool keepStateWhenDisabled;

        [Tooltip("Values for the parameters of the brain of this NPC, instead of the ones Loreman gives.")]
        [SerializeField] private List<NpcParamOverride> parameters = new List<NpcParamOverride>();

        [Tooltip("The object that is each marker of Loreman for this NPC. A marker that is not here is looked for among the NPC Markers of the scene.")]
        [SerializeField] private List<NpcMarkerBinding> markers = new List<NpcMarkerBinding>();

        [SerializeField] private UnityEvent onSpawned = new UnityEvent();

        [Tooltip("The NPC enters a state; the argument is its path (\"Patrol/Rest\"). Called while the world ticks: do not do much here.")]
        [SerializeField] private NpcStateEvent onStateEntered = new NpcStateEvent();

        private NpcWorld _world;
        private NpcDatabase _database;
        private NpcDefinition _definition;
        private NpcInstance _instance;
        private NpcWorld _givenWorld;
        private NpcDatabase _givenDatabase;
        private IMovement _givenMovement;
        private bool _started;
        private bool _active;
        private int _generation;

        /// <summary>The NPC is in the world (<see cref="Instance"/> is there).</summary>
        public event Action<NpcBrain> Spawned;

        /// <summary>The NPC was taken out of the world (the object was disabled or destroyed).</summary>
        public event Action<NpcBrain> Despawned;

        /// <summary>
        /// The NPC was spawned and a loaded save had a record for its <see cref="InstanceId"/> (<see cref="NpcWorlds.Load"/> kept it, because the NPC was not in the world yet): the NPC goes on from the saved
        /// state, and the report says what of it did not fit this build. Raised right after <see cref="Spawned"/>; <see cref="LastRestore"/> is the same report.
        /// </summary>
        public event Action<NpcBrain, NpcRestoreReport> Restored;

        /// <summary>What the last restore of the NPC from a save did not give back as it was; null when it was not restored.</summary>
        public NpcRestoreReport LastRestore => _instance?.LastRestore;

        public UnityEvent OnSpawned => onSpawned;

        public NpcStateEvent OnStateEntered => onStateEntered;

        /// <summary>
        /// Disabling or destroying the object keeps the state of the NPC (<see cref="NpcWorld.Park"/>) instead of losing it, for streamed scenes and pools: spawning it again, or a save, finds it. Not
        /// done while the application quits or the world ticks.
        /// </summary>
        public bool KeepStateWhenDisabled
        {
            get => keepStateWhenDisabled;
            set => keepStateWhenDisabled = value;
        }

        /// <summary>The NPC of Loreman. Changing it takes effect when the NPC is spawned next.</summary>
        public NpcReference Npc
        {
            get => npc;
            set => npc = value;
        }

        /// <summary>The id of this instance in the world and in saved games; empty before the editor has made one.</summary>
        public string InstanceId => instanceId;

        /// <summary>Gives the instance another id (a game that spawns NPCs from a prefab names them itself). It takes effect when the NPC is spawned next.</summary>
        public void SetInstanceId(string id) => instanceId = id ?? string.Empty;

        public NpcStartClass StartClass
        {
            get => tickClass;
            set => tickClass = value;
        }

        public IList<NpcParamOverride> Parameters => parameters;

        public IList<NpcMarkerBinding> Markers => markers;

        /// <summary>The instance in the world; null until it is spawned and after it is taken out.</summary>
        public NpcInstance Instance => _instance;

        public bool IsSpawned => _instance != null;

        public NpcWorld World => _world;

        /// <summary>The NPC of Loreman, once it is spawned.</summary>
        public NpcDefinition Definition => _definition;

        /// <summary>
        /// How often the NPC is ticked now (while it is in the world), or when it starts. Where the NPC is on the screen and in the game is up to the game: give the world a
        /// <see cref="NpcSchedule.LodPolicy"/> (<see cref="NpcLods.Around"/>) to have it chosen by distance.
        /// </summary>
        public NpcTickClass TickClass
        {
            get => _instance != null ? _instance.TickClass : NpcBrainSetup.ClassFor(tickClass, _definition) ?? NpcTickClass.Active;
            set
            {
                if (_instance != null) _instance.TickClass = value;
                tickClass = (NpcStartClass)((int)value + 1);
            }
        }

        /// <summary>The body: what <c>MoveTo</c> moves. The first <see cref="IMovement"/> on the object or below it, unless one was given.</summary>
        public IMovement Movement
        {
            get => _givenMovement ?? FindMovement();
            set
            {
                _givenMovement = value;
                if (_instance != null) _instance.Movement = value ?? FindMovement();
            }
        }

        /// <summary>Uses this world and database (a game with its own, a test) instead of the shared ones. Call it before the component starts, or before <see cref="Attach"/>.</summary>
        public void UseWorld(NpcWorld world, NpcDatabase database)
        {
            _givenWorld = world ?? throw new ArgumentNullException(nameof(world));
            _givenDatabase = database ?? throw new ArgumentNullException(nameof(database));
        }

        public bool TryGetPosition(out NpcPosition position)
        {
            if (this == null)
            {
                position = default;
                return false;
            }
            position = transform.position.ToNpc();
            return true;
        }

        // ── lifetime ──

        private void Start()
        {
            if (!Application.isPlaying) return;
            _started = true;
            Activate();
        }

        private void OnEnable()
        {
            if (_started && Application.isPlaying) Activate();
        }

        private void OnDisable() => Deactivate();

        private void OnDestroy() => Deactivate();

        private async void Activate()
        {
            if (_active) return;
            _active = true;
            var generation = ++_generation;
            try
            {
                var database = _givenDatabase ?? await LoremanNpcs.GetAsync();
                var world = _givenWorld ?? await NpcWorlds.GetAsync();
                if (generation != _generation || this == null) return; // disabled or destroyed while the NPCs were loading
                Attach(database, world);
            }
            catch (OperationCanceledException)
            {
                if (generation == _generation) _active = false;
            }
            catch (Exception e)
            {
                if (generation == _generation) _active = false;
                Debug.LogException(e, this);
            }
        }

        private void Deactivate()
        {
            if (!_active && _instance == null) return;
            _active = false;
            _generation++;
            Detach();
        }

        /// <summary>
        /// Spawns the NPC in a world now (what the component does when the NPCs are loaded): the NPC of Loreman, with its id, the class it starts in and the parameters of the inspector. Returns null,
        /// after saying why, when the NPC is not picked or is not in the database.
        /// </summary>
        public NpcInstance Attach(NpcDatabase database, NpcWorld world)
        {
            if (database == null) throw new ArgumentNullException(nameof(database));
            if (world == null) throw new ArgumentNullException(nameof(world));
            if (_instance != null) Detach();
            if (!npc.IsSet)
            {
                Debug.LogWarning("Loreman: " + name + " has an NPC Brain with no NPC picked, so nothing is spawned.", this);
                return null;
            }
            if (!database.TryGet(npc.Guid, out var definition))
            {
                Debug.LogError("Loreman: the NPC " + npc + " of " + name + " is not in the project (deleted in Loreman, left out of the build as a draft, or the build is not synced). Nothing is spawned.", this);
                return null;
            }

            var spawn = NpcBrainSetup.Prepare(definition, world, instanceId, tickClass, parameters, this, Movement, UnityNpcLog.Instance, name);
            _instance = world.Spawn(definition.Program, spawn);
            _world = world;
            _database = database;
            _definition = definition;
            _instance.StateEntered += HandleStateEntered;
            world.Restored += HandleRestored; // a save that is loaded into the NPC while it lives
            Spawned?.Invoke(this);
            onSpawned.Invoke();
            if (_instance != null && _instance.LastRestore != null && _instance.LastRestore.Restored > 0) Restored?.Invoke(this, _instance.LastRestore);
            return _instance;
        }

        /// <summary>Takes the NPC out of the world (what the component does when the object is disabled or destroyed). Its state is lost; spawning again starts the brain anew.</summary>
        public void Detach()
        {
            var instance = _instance;
            if (instance == null) return;
            _instance = null;
            instance.StateEntered -= HandleStateEntered;
            _world.Restored -= HandleRestored;
            // when the game is closing the whole world goes: calling the actions to leave their states, in an order the scenes tear down in, only finds objects that are gone
            if (!NpcWorlds.IsQuitting)
            {
                if (keepStateWhenDisabled) _world.Park(instance);
                _world.Remove(instance);
            }
            Despawned?.Invoke(this);
            _world = null;
            _database = null;
            _definition = null;
        }

        private void HandleRestored(NpcInstance instance, NpcRestoreReport report)
        {
            if (instance == _instance) Restored?.Invoke(this, report); // (the record an NPC takes when it is spawned is told by Attach, after Spawned)
        }

        private void HandleStateEntered(NpcInstance instance, int state) => onStateEntered.Invoke(instance.Program.State(state).Path);

        private IMovement FindMovement() => GetComponentInChildren<IMovement>();

        // ── markers ──

        /// <summary>Makes an object the place of a marker for this NPC (the one it had is replaced).</summary>
        public void Bind(NpcMarkerId marker, Transform target)
        {
            for (var i = 0; i < markers.Count; i++)
            {
                if (markers[i].Marker.Guid != marker.Id) continue;
                markers[i].Target = target;
                return;
            }
            markers.Add(new NpcMarkerBinding(marker.Id, target));
        }

        /// <summary>Where a marker is for this NPC: the object it is bound to, else the nearest enabled <see cref="NpcMarker"/> of the scene that has it.</summary>
        public bool TryResolveMarker(Guid marker, out Transform target)
        {
            for (var i = 0; i < markers.Count; i++)
            {
                if (markers[i].Marker.Guid != marker || markers[i].Target == null) continue;
                target = markers[i].Target;
                return true;
            }
            if (NpcMarker.TryFindNearest(marker, transform.position, out var global))
            {
                target = global.transform;
                return true;
            }
            target = null;
            return false;
        }

        // ── events ──

        /// <summary>Sends the NPC an event by its name (as Loreman names it), without a payload: the fields of the event take their defaults. Works from a UnityEvent, a button for instance. False when the NPC is not spawned, no brain waits for the event, or there is no such event.</summary>
        public bool Send(string eventName)
        {
            if (_instance == null) return false;
            var type = FindEvent(eventName);
            if (type == null)
            {
                Debug.LogWarning("Loreman: there is no NPC event named “" + eventName + "”; " + name + " was not sent anything.", this);
                return false;
            }
            return _world.Send(_instance, type);
        }

        public bool Send(NpcEventType type) => _instance != null && _world.Send(_instance, type);

        /// <summary>An event with its payload filled in.</summary>
        public bool Send(NpcEvent message) => _instance != null && _world.Send(_instance, message);

        /// <summary>A typed event of the generated code: <c>brain.Send(new AlarmEvent(loud: true))</c>. Nothing is allocated.</summary>
        public bool Send<TEvent>(in TEvent message) where TEvent : struct, INpcEvent => _instance != null && _world.Send(_instance, in message);

        private NpcEventType FindEvent(string eventName)
        {
            var events = _instance.Program.EventTypes;
            for (var i = 0; i < events.Count; i++)
                if (events[i].Name == eventName) return events[i];
            events = _database.Events;
            for (var i = 0; i < events.Count; i++)
                if (events[i].Name == eventName) return events[i];
            if (eventName == NpcBuiltinEvents.QuestChanged.Name) return NpcBuiltinEvents.QuestChanged;
            return eventName == NpcBuiltinEvents.DialogueEnded.Name ? NpcBuiltinEvents.DialogueEnded : null;
        }

#if UNITY_EDITOR
        // The id of an instance is made when the component is added and kept in the scene. A copy of the object has the id of the original: it is told by the original being
        // somewhere else, and gets its own. (A prefab asset has none: a copy of it in a scene does.)
        private static readonly Dictionary<string, NpcBrain> Claimed = new Dictionary<string, NpcBrain>();

        private void Reset() => EnsureEditorId();

        private void OnValidate()
        {
            if (!Application.isPlaying) EnsureEditorId();
        }

        // The scene must be saved with the new id, and a prefab instance must keep it as an override. Neither is done from inside OnValidate/Reset (Unity does not like it there).
        private void MarkChanged()
        {
            var brain = this;
            UnityEditor.EditorApplication.delayCall += () =>
            {
                if (brain == null) return;
                UnityEditor.EditorUtility.SetDirty(brain);
                UnityEditor.PrefabUtility.RecordPrefabInstancePropertyModifications(brain);
            };
        }

        /// <summary>Makes the id of the instance when it has none, or has the one another object of a scene has. True when it was changed.</summary>
        internal bool EnsureEditorId()
        {
            // a prefab asset, or a prefab being edited, has no id: each copy of it in a scene gets its own
            if (UnityEditor.EditorUtility.IsPersistent(this) || UnityEditor.SceneManagement.PrefabStageUtility.GetPrefabStage(gameObject) != null) return false;
            var changed = false;
            if (string.IsNullOrEmpty(instanceId))
            {
                instanceId = Guid.NewGuid().ToString("D");
                changed = true;
            }
            else if (Claimed.TryGetValue(instanceId, out var owner) && owner != null && !ReferenceEquals(owner, this) && !UnityEditor.EditorUtility.IsPersistent(owner))
            {
                instanceId = Guid.NewGuid().ToString("D");
                changed = true;
            }
            Claimed[instanceId] = this;
            if (changed && !Application.isPlaying) MarkChanged();
            return changed;
        }
#endif
    }
}
