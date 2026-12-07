using System;
using UnityEngine;

namespace Loreman.Dialogues.Editor
{
    /// <summary>
    /// Where the states of one project's NPCs are drawn in Loreman, as the importer keeps it for the Brain Monitor: the <c>npc/layout.bin</c> of the build, as it is. It is a thing of the editor
    /// only: its class is in the editor assembly, it lies in an <c>Editor</c> folder and it is not given to Addressables, so nothing of it goes into a player.
    /// </summary>
    public sealed class NpcLayoutAsset : ScriptableObject
    {
        [SerializeField] private string projectId;
        [SerializeField] private string contentHash;
        [SerializeField, HideInInspector] private byte[] data = Array.Empty<byte>();

        [NonSerialized] private NpcLayoutData _parsed;
        [NonSerialized] private bool _read;

        public Guid ProjectGuid => Guid.TryParse(projectId, out var guid) ? guid : Guid.Empty;

        /// <summary>The code of the layout of the build this was made from.</summary>
        public string ContentHash => contentHash;

        /// <summary>The places, read once; null when they cannot be read (said once in the console: the graph is then arranged by itself).</summary>
        internal NpcLayoutData Layout
        {
            get
            {
                if (_read) return _parsed;
                _read = true;
                try
                {
                    _parsed = data == null || data.Length == 0 ? null : NpcLayoutData.Read(data);
                }
                catch (DialogueFormatException e)
                {
                    Debug.LogWarning("Loreman: the graph layout of the NPCs cannot be read, the Brain Monitor arranges the states itself. " + e.Message, this);
                }
                return _parsed;
            }
        }

        public void Populate(string projectGuid, string hash, byte[] layout)
        {
            projectId = projectGuid;
            contentHash = hash;
            data = layout ?? throw new ArgumentNullException(nameof(layout));
            Forget();
        }

        private void Forget()
        {
            _parsed = null;
            _read = false;
        }

        private void OnEnable() => Forget();
    }
}
