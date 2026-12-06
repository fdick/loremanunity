using System;
using Loreman.Dialogues;
using Loreman.Quests;
using UnityEngine;

namespace Loreman.Npc
{
    /// <summary>
    /// What the adapters send: the events the package knows by itself (<see cref="NpcBuiltinEvents"/>) as they are put into the queues of the NPCs. Plain code, so that it is tested without a scene;
    /// the components below only listen and call it.
    /// </summary>
    internal sealed class NpcEventForwarder
    {
        private readonly NpcEvent _quest = new NpcEvent(NpcBuiltinEvents.QuestChanged);
        private readonly NpcEvent _dialogue = new NpcEvent(NpcBuiltinEvents.DialogueEnded);

        /// <summary>A quest changed its state: every NPC whose brain listens for <c>QuestChanged</c> (and the filter lets through) is told. Returns how many took it.</summary>
        public int QuestChanged(NpcWorld world, Guid quest, QuestState state, Func<NpcInstance, bool> filter = null)
        {
            if (world == null) return 0;
            _quest.Set(0, NpcValue.Quest(quest));
            _quest.Set(1, NpcValue.Enum((int)state));
            return world.Broadcast(_quest, filter);
        }

        /// <summary>A dialogue is over (<paramref name="completed"/>: it came to its end; otherwise it was cut short).</summary>
        public int DialogueEnded(NpcWorld world, Guid dialogue, bool completed, Func<NpcInstance, bool> filter = null)
        {
            if (world == null) return 0;
            _dialogue.Set(0, NpcValue.Dialogue(dialogue));
            _dialogue.Set(1, NpcValue.Bool(completed));
            return world.Broadcast(_dialogue, filter);
        }
    }

    /// <summary>
    /// Tells the NPCs when a quest changes its state: every NPC whose brain has the built-in event <c>QuestChanged</c> (with its <c>quest</c> and <c>state</c>) can react to it: thank the player,
    /// open a shop. Put it anywhere in the scene. An NPC that sleeps is woken by it. It listens to the quest system of the scene (<see cref="QuestSystemComponent"/>) or, empty, the shared one.
    /// </summary>
    [AddComponentMenu("Loreman/NPC/Quest Adapter")]
    public sealed class NpcQuestAdapter : MonoBehaviour
    {
        [Tooltip("The quest system of the scene. Empty: the shared one (LoremanQuests).")]
        [SerializeField] private QuestSystemComponent questSystem;

        [Tooltip("Only the NPCs this close to this object hear it. 0: all of them.")]
        [SerializeField] private float hearingRadius;

        private readonly NpcEventForwarder _forwarder = new NpcEventForwarder();
        private QuestSystem _ownSystem;
        private NpcWorld _ownWorld;
        private QuestSystem _quests;
        private bool _started;
        private bool _active;
        private int _generation;

        public float HearingRadius
        {
            get => hearingRadius;
            set => hearingRadius = Mathf.Max(0f, value);
        }

        /// <summary>Uses a quest system of your own, and a world of your own, instead of the scene's and the shared ones.</summary>
        public void Use(QuestSystem quests, NpcWorld world = null)
        {
            _ownSystem = quests;
            _ownWorld = world;
        }

        private void Start()
        {
            _started = true;
            Activate();
        }

        private void OnEnable()
        {
            if (_started) Activate();
        }

        private void OnDisable() => Deactivate();

        internal async void Activate()
        {
            if (_active) return;
            _active = true;
            var generation = ++_generation;
            try
            {
                var quests = await QuestSystemSource.ResolveAsync(_ownSystem, questSystem);
                if (generation != _generation || this == null || quests == null) return;
                Attach(quests);
            }
            catch (OperationCanceledException)
            {
                if (generation == _generation) _active = false; // it may try again
            }
            catch (Exception e)
            {
                if (generation == _generation) _active = false;
                Debug.LogException(e, this);
            }
        }

        internal bool IsActive => _active;

        internal void Attach(QuestSystem quests)
        {
            _quests = quests;
            _quests.QuestChanged += HandleQuestChanged;
        }

        internal void Deactivate()
        {
            _active = false;
            _generation++;
            if (_quests == null) return;
            _quests.QuestChanged -= HandleQuestChanged;
            _quests = null;
        }

        private void HandleQuestChanged(QuestChange change)
        {
            var world = _ownWorld ?? NpcWorlds.Default;
            if (world == null) return; // no NPC is in the game yet: nobody to tell
            _forwarder.QuestChanged(world, change.Quest.Id, change.State, Hearing());
        }

        private Func<NpcInstance, bool> Hearing() => hearingRadius > 0f ? NpcHearing.Within(transform.position, hearingRadius) : null;
    }

    /// <summary>
    /// Tells the NPCs when a dialogue is over: every NPC whose brain has the built-in event <c>DialogueEnded</c> (with its <c>dialogue</c> and <c>completed</c>) can react to it: go back to its work, say
    /// goodbye. Put it next to the <see cref="DialoguePlayer"/> (or point it at one). With a hearing radius only the NPCs near this object hear it (the speaker next to the player, say).
    /// </summary>
    [AddComponentMenu("Loreman/NPC/Dialogue Adapter")]
    public sealed class NpcDialogueAdapter : MonoBehaviour
    {
        [Tooltip("The player whose dialogues are told. Empty: the one on this object.")]
        [SerializeField] private DialoguePlayer player;

        [Tooltip("Only the NPCs this close to this object hear it. 0: all of them.")]
        [SerializeField] private float hearingRadius;

        private readonly NpcEventForwarder _forwarder = new NpcEventForwarder();
        private NpcWorld _ownWorld;
        private DialoguePlayer _listening;

        public float HearingRadius
        {
            get => hearingRadius;
            set => hearingRadius = Mathf.Max(0f, value);
        }

        /// <summary>Uses a world of your own instead of the shared one.</summary>
        public void Use(NpcWorld world) => _ownWorld = world;

        private void OnEnable() => Attach(player != null ? player : GetComponent<DialoguePlayer>());

        private void OnDisable() => Detach();

        internal void Attach(DialoguePlayer from)
        {
            Detach();
            if (from == null)
            {
                Debug.LogWarning("Loreman: the Dialogue Adapter of " + name + " has no Dialogue Player (put it on the same object, or pick one).", this);
                return;
            }
            _listening = from;
            _listening.Ended += HandleEnded;
        }

        internal void Detach()
        {
            if (_listening == null) return;
            _listening.Ended -= HandleEnded;
            _listening = null;
        }

        internal void HandleEnded(Guid dialogue, bool completed)
        {
            var world = _ownWorld ?? NpcWorlds.Default;
            if (world == null) return;
            _forwarder.DialogueEnded(world, dialogue, completed, hearingRadius > 0f ? NpcHearing.Within(transform.position, hearingRadius) : null);
        }
    }
}
