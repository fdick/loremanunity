using System;
using System.Collections.Generic;

namespace Loreman.Dialogues.Editor
{
    // The manifest.json of a .lorebuild, read with JsonUtility (so the names are the ones in the file: camelCase).

    [Serializable]
    public sealed class ManifestLanguage
    {
        public string code;
        public int total;
        public int translated;
        public int stale;
    }

    [Serializable]
    public sealed class ManifestAudio
    {
        /// <summary>The id of the line or of the answer the voice-over belongs to.</summary>
        public string id;

        /// <summary>The key id of the voice-over in the audio table.</summary>
        public long key;

        public string language;
        public string path;

        public Guid Guid => Guid.TryParse(id, out var guid) ? guid : Guid.Empty;
    }

    [Serializable]
    public sealed class ManifestDialogue
    {
        public string id;
        public string name;
        public string groupId;
        public string graph;
        public string hash;
        public int nodes;
        public int texts;
        public List<ManifestAudio> audio = new List<ManifestAudio>();

        public Guid Guid => Guid.TryParse(id, out var guid) ? guid : Guid.Empty;
    }

    /// <summary>The items of a build. JsonUtility cannot tell an absent object from an empty one: a build without items has an empty <see cref="catalog"/>.</summary>
    [Serializable]
    public sealed class ManifestItems
    {
        public string catalog;
        public string hash;
        public int count;
        public int folders;
        public int texts;
        public List<string> icons = new List<string>();
        public int skippedIcons;

        public bool IsPresent => !string.IsNullOrEmpty(catalog);
    }

    /// <summary>The quests of a build. As with the items, a build without quests has an empty <see cref="catalog"/>.</summary>
    [Serializable]
    public sealed class ManifestQuests
    {
        public string catalog;
        public string hash;
        public int chains;
        public int count;
        public int texts;

        public bool IsPresent => !string.IsNullOrEmpty(catalog);
    }

    /// <summary>The NPCs of a build (<c>npc/npc.bin</c>, read by <see cref="Loreman.Npc.NpcBuildReader"/>). A build without NPCs has an empty <see cref="catalog"/>.</summary>
    [Serializable]
    public sealed class ManifestNpc
    {
        public string catalog;
        public string hash;

        /// <summary>How many programs: NPCs whose brains come out the same share one.</summary>
        public int programs;

        public int npcs;

        /// <summary>How many actions, queries, events, markers and shared variables the catalog declares.</summary>
        public int declarations;

        public int texts;

        /// <summary>Where the states are drawn (<c>npc/layout.bin</c>), for the Brain Monitor; empty in a build made by a Loreman that did not write it.</summary>
        public string layout;

        /// <summary>The code of the layout alone: moving a card in Loreman changes it and not <see cref="hash"/>.</summary>
        public string layoutHash;

        public bool IsPresent => !string.IsNullOrEmpty(catalog);

        public bool HasLayout => !string.IsNullOrEmpty(layout) && !string.IsNullOrEmpty(layoutHash);
    }

    [Serializable]
    public sealed class BuildManifest
    {
        public string format;
        public int formatVersion;
        public string projectId;
        public string projectName;
        public string builtAt;
        public string contentHash;
        public string baseLanguage;
        public List<ManifestLanguage> languages = new List<ManifestLanguage>();
        public List<CatalogSpeaker> speakers = new List<CatalogSpeaker>();
        public List<CatalogGroup> groups = new List<CatalogGroup>();
        public List<ManifestDialogue> dialogues = new List<ManifestDialogue>();
        public ManifestItems items = new ManifestItems();
        public ManifestQuests quests = new ManifestQuests();
        public ManifestNpc npc = new ManifestNpc();
    }
}
