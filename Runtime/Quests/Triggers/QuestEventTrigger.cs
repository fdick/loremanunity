using UnityEngine;

namespace Loreman.Quests
{
    /// <summary>
    /// A command waiting to be called: point a UnityEvent (a button, an animation event, a Timeline signal, anything) at <see cref="QuestTrigger.Fire"/>.
    /// </summary>
    [AddComponentMenu("Loreman/Quests/Event Trigger")]
    public sealed class QuestEventTrigger : QuestTrigger
    {
    }
}
