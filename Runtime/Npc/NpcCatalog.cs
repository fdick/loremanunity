using System;
using Loreman.Npc;
using UnityEngine;

namespace Loreman.Npc
{
    /// <summary>
    /// Everything of the NPC tool of one Loreman project's build, as one asset the game loads at the start: what the game has to implement (actions, queries, events, markers), the programs
    /// of the brains and the NPCs that run them. It holds <c>npc/npc.bin</c> of the build as it is and parses it once; the words are in the project's NPC string table. The importer makes this asset.
    /// </summary>
    public sealed class NpcCatalog : ScriptableObject
    {
        [SerializeField] private string projectId;
        [SerializeField] private string projectName;
        [SerializeField] private string contentHash;
        [SerializeField] private string baseLanguage;
        [SerializeField, HideInInspector] private byte[] data = Array.Empty<byte>();

        [NonSerialized] private NpcBuildData _parsed;

        /// <summary>The id of the Loreman project this catalog was made from.</summary>
        public Guid ProjectGuid => Guid.TryParse(projectId, out var guid) ? guid : Guid.Empty;

        public string ProjectName => projectName;

        /// <summary>The code of the NPCs of the build this was made from: the importer remakes them only when it changes.</summary>
        public string ContentHash => contentHash;

        /// <summary>The language the project is written in: it fills what an NPC is not translated into.</summary>
        public string BaseLanguage => baseLanguage;

        /// <summary>The size of the catalog in the build, in bytes.</summary>
        public int ByteCount => data == null ? 0 : data.Length;

        /// <summary>The declarations, programs and NPCs, parsed (once).</summary>
        public NpcBuildData Data => _parsed ?? (_parsed = NpcBuildReader.Read(data));

        /// <summary>Fills the asset. Called by the importer.</summary>
        public void Populate(string projectGuid, string project, string hash, string baseCode, byte[] catalog)
        {
            projectId = projectGuid;
            projectName = project;
            contentHash = hash;
            baseLanguage = baseCode;
            data = catalog ?? throw new ArgumentNullException(nameof(catalog));
            _parsed = null;
        }

        private void OnEnable() => _parsed = null;
    }
}
