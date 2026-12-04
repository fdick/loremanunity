using System;
using UnityEngine;

namespace Loreman.Quests
{
    /// <summary>
    /// Every quest chain of one Loreman project's build, as one small asset the game loads at the start. It holds the catalog of the build as it is
    /// (<c>quests/quests.bin</c>) and parses it once; the words are in the project's quests string table. The importer makes this asset.
    /// </summary>
    public sealed class QuestCatalog : ScriptableObject
    {
        [SerializeField] private string projectId;
        [SerializeField] private string projectName;
        [SerializeField] private string contentHash;
        [SerializeField] private string baseLanguage;
        [SerializeField, HideInInspector] private byte[] data = Array.Empty<byte>();

        [NonSerialized] private QuestsData _parsed;

        /// <summary>The id of the Loreman project this catalog was made from.</summary>
        public Guid ProjectGuid => Guid.TryParse(projectId, out var guid) ? guid : Guid.Empty;

        public string ProjectName => projectName;

        /// <summary>The code of the quests of the build this was made from: the importer remakes the quests only when it changes.</summary>
        public string ContentHash => contentHash;

        /// <summary>The language the project is written in: it fills what a quest is not translated into.</summary>
        public string BaseLanguage => baseLanguage;

        /// <summary>The chains, parsed (once).</summary>
        public QuestsData Data => _parsed ?? (_parsed = QuestsReader.Read(data));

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
