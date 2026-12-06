using System;
using UnityEngine;

namespace Loreman.Npc
{
    /// <summary>Tells the Console what the NPC core has to say (it knows no console of its own).</summary>
    public sealed class UnityNpcLog : INpcLog
    {
        public static readonly UnityNpcLog Instance = new UnityNpcLog();

        public void Warning(string message) => Debug.LogWarning(message);

        public void Error(string message, Exception exception) => Debug.LogError(message + (exception == null ? string.Empty : "\n" + exception));
    }
}
