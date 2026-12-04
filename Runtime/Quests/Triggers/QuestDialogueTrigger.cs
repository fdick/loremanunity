using System;
using Loreman.Dialogues;
using UnityEngine;

namespace Loreman.Quests
{
    /// <summary>The moment of a dialogue a <see cref="QuestDialogueTrigger"/> waits for.</summary>
    public enum QuestDialogueMoment
    {
        /// <summary>The dialogue is over.</summary>
        Ended = 0,

        /// <summary>A given line (or choice) is shown.</summary>
        LineShown = 1,
    }

    /// <summary>Sets off by a dialogue of a <see cref="DialoguePlayer"/>: when it is over, or when a given line of it is shown.</summary>
    [AddComponentMenu("Loreman/Quests/Dialogue Trigger")]
    public sealed class QuestDialogueTrigger : QuestTrigger
    {
        [Tooltip("Empty: the Dialogue Player on this object.")]
        [SerializeField] private DialoguePlayer player;

        [Tooltip("Only this dialogue. Empty: any dialogue the player plays.")]
        [SerializeField] private DialogueReference dialogue;

        [SerializeField] private QuestDialogueMoment moment;

        [Tooltip("Line Shown: the id of the line (DialogueView.NodeId).")]
        [SerializeField] private string lineId = string.Empty;

        [Tooltip("Ended: also when the dialogue was stopped before its end (Stop, or another dialogue started).")]
        [SerializeField] private bool alsoWhenStopped;

        private DialoguePlayer _listened;

        public DialoguePlayer Player
        {
            get => player;
            set => player = value;
        }

        public DialogueReference Dialogue
        {
            get => dialogue;
            set => dialogue = value;
        }

        public QuestDialogueMoment Moment
        {
            get => moment;
            set => moment = value;
        }

        public Guid LineId
        {
            get => Guid.TryParse(lineId, out var id) ? id : Guid.Empty;
            set => lineId = value == Guid.Empty ? string.Empty : value.ToString("D");
        }

        public bool AlsoWhenStopped
        {
            get => alsoWhenStopped;
            set => alsoWhenStopped = value;
        }

        protected override void OnActivated()
        {
            _listened = player != null ? player : GetComponent<DialoguePlayer>();
            if (_listened == null)
            {
                Debug.LogWarning("Loreman: the quest dialogue trigger of " + name + " has no Dialogue Player.", this);
                return;
            }
            _listened.Ended += HandleEnded;
            _listened.Presented += HandlePresented;
        }

        protected override void OnDeactivated()
        {
            if (_listened == null) return;
            _listened.Ended -= HandleEnded;
            _listened.Presented -= HandlePresented;
            _listened = null;
        }

        private void HandlePresented(DialogueView view) => HandleLine(_listened.CurrentDialogueId, view.NodeId);

        internal void HandleEnded(Guid dialogueId, bool completed)
        {
            if (moment == QuestDialogueMoment.Ended && (completed || alsoWhenStopped) && IsWatched(dialogueId)) Fire();
        }

        internal void HandleLine(Guid dialogueId, Guid nodeId)
        {
            if (moment == QuestDialogueMoment.LineShown && nodeId == LineId && IsWatched(dialogueId)) Fire();
        }

        private bool IsWatched(Guid dialogueId) => !dialogue.IsSet || dialogue.Guid == dialogueId;
    }
}
