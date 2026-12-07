using System;
using System.Collections.Generic;
using Loreman.Items;
using Loreman.Npc;
using Loreman.Quests;

namespace Loreman.Dialogues.Editor
{
    /// <summary>A voice-over of a dialogue: whose it is, the language, and a way to read the recording (read only when it is written, so a big build is not held in memory).</summary>
    public sealed class SyncAudioFile
    {
        public SyncAudioFile(Guid id, long key, string language, string extension, Func<byte[]> read)
        {
            Id = id;
            Key = key;
            Language = language;
            Extension = extension;
            Read = read;
        }

        /// <summary>The id of the line or the answer.</summary>
        public Guid Id { get; }

        /// <summary>The key id in the audio table.</summary>
        public long Key { get; }

        /// <summary>The language in the build's spelling (<c>pt-br</c>).</summary>
        public string Language { get; }

        /// <summary>The file extension without the dot: mp3, wav, ogg, m4a.</summary>
        public string Extension { get; }

        public Func<byte[]> Read { get; }
    }

    /// <summary>A picture of an item: the code in its file name, the extension and a way to read it.</summary>
    public sealed class SyncIconFile
    {
        public SyncIconFile(string code, string extension, Func<byte[]> read)
        {
            Code = code;
            Extension = extension;
            Read = read;
        }

        /// <summary>The code in the file name (<c>items/icons/{code}.png</c>): a code of the picture's bytes, so a picture with the same code is the same picture.</summary>
        public string Code { get; }

        /// <summary>png or jpg.</summary>
        public string Extension { get; }

        public Func<byte[]> Read { get; }
    }

    /// <summary>Where a sync puts what it reads from a build. <see cref="UnitySyncTarget"/> writes assets, Addressables entries and Localization tables; a test can put a fake.</summary>
    public interface ISyncTarget
    {
        /// <summary>The code of the build the catalog in the project came from (empty when there is no catalog).</summary>
        string ContentHash { get; }

        /// <summary>The dialogues that are in the project now (their assets exist), with the code of the build each came from.</summary>
        IReadOnlyDictionary<Guid, string> ExistingDialogues();

        /// <summary>A sync begins and ends: the target may group its file writes between the two.</summary>
        void Begin();

        void End();

        /// <summary>Makes sure the project has the locales of these languages (Loreman codes).</summary>
        void EnsureLocales(IReadOnlyList<string> languages);

        /// <param name="texts">The texts of the dialogue by language (a language the dialogue has no text in is missing).</param>
        /// <param name="audio">The voice-overs of the dialogue (empty when it has none). Whatever the project had of this dialogue's audio before is replaced.</param>
        void WriteDialogue(ManifestDialogue dialogue, byte[] graph, IReadOnlyDictionary<string, IReadOnlyList<StringTableEntry>> texts, IReadOnlyList<SyncAudioFile> audio);

        void RemoveDialogue(Guid dialogueId);

        void WriteSpeakers(IReadOnlyDictionary<string, IReadOnlyList<StringTableEntry>> texts);

        void WriteCatalog(BuildManifest manifest);

        /// <summary>The code of the items of the build the project has now (empty when it has none).</summary>
        string ItemsHash { get; }

        /// <summary>Makes the items of the project this: the catalog, their texts (by language) and their pictures. What the project had of its items before is replaced.</summary>
        void WriteItems(BuildManifest manifest, byte[] catalog, IReadOnlyDictionary<string, IReadOnlyList<StringTableEntry>> texts, IReadOnlyList<SyncIconFile> icons);

        /// <summary>The build has no items: the project's items of an older build go.</summary>
        void RemoveItems();

        /// <summary>The code of the quests of the build the project has now (empty when it has none).</summary>
        string QuestsHash { get; }

        /// <summary>Makes the quests of the project this: the catalog and their texts (by language). What the project had of its quests before is replaced.</summary>
        void WriteQuests(BuildManifest manifest, byte[] catalog, IReadOnlyDictionary<string, IReadOnlyList<StringTableEntry>> texts);

        /// <summary>The build has no quests: the project's quests of an older build go.</summary>
        void RemoveQuests();

        /// <summary>The code of the NPCs of the build the project has now (empty when it has none).</summary>
        string NpcHash { get; }

        /// <summary>Makes the NPCs of the project this: the catalog (<c>npc/npc.bin</c>) and their texts (by language). What the project had of its NPCs before is replaced.</summary>
        void WriteNpc(BuildManifest manifest, byte[] catalog, IReadOnlyDictionary<string, IReadOnlyList<StringTableEntry>> texts);

        /// <summary>The build has no NPCs: the project's NPCs of an older build go.</summary>
        void RemoveNpc();

        /// <summary>The code of the graph layout of the NPCs the project has now (empty when it has none).</summary>
        string NpcLayoutHash { get; }

        /// <summary>Keeps where the states of the NPCs are drawn (<c>npc/layout.bin</c>), for the editor only: nothing of it goes into the game.</summary>
        void WriteNpcLayout(BuildManifest manifest, byte[] layout);

        /// <summary>The build has no layout: the one of an older build goes.</summary>
        void RemoveNpcLayout();
    }

    /// <summary>What a sync did.</summary>
    public sealed class SyncReport
    {
        public int Added { get; internal set; }

        public int Updated { get; internal set; }

        public int Removed { get; internal set; }

        public int Unchanged { get; internal set; }

        /// <summary>How many items the project has after the sync (0 when the build has none).</summary>
        public int Items { get; internal set; }

        /// <summary>The items were written (they are new or changed).</summary>
        public bool ItemsWritten { get; internal set; }

        /// <summary>The items of an older build were removed.</summary>
        public bool ItemsRemoved { get; internal set; }

        /// <summary>How many quests the project has after the sync (0 when the build has none).</summary>
        public int Quests { get; internal set; }

        /// <summary>How many quest chains they are in.</summary>
        public int QuestChains { get; internal set; }

        /// <summary>The quests were written (they are new or changed).</summary>
        public bool QuestsWritten { get; internal set; }

        /// <summary>The quests of an older build were removed.</summary>
        public bool QuestsRemoved { get; internal set; }

        /// <summary>How many NPCs the project has after the sync (0 when the build has none).</summary>
        public int Npcs { get; internal set; }

        /// <summary>How many programs they run.</summary>
        public int NpcPrograms { get; internal set; }

        /// <summary>The NPCs were written (they are new or changed): the code made from their declarations may be out of date.</summary>
        public bool NpcWritten { get; internal set; }

        /// <summary>The NPCs of an older build were removed.</summary>
        public bool NpcRemoved { get; internal set; }

        /// <summary>The NPCs were left as they were because a setting of them is wrong (the rest was synced).</summary>
        public bool NpcSkipped { get; internal set; }

        /// <summary>The code of the NPC declarations was asked for (the setting) after the sync and could not be made: say so to whoever runs the sync.</summary>
        public bool NpcCodeFailed { get; internal set; }

        /// <summary>Why the graph layout of the NPCs could not be read (the rest was synced; the Brain Monitor arranges the states itself), or null.</summary>
        public string LayoutWarning { get; internal set; }

        /// <summary>The build is the one the project already has: nothing was written.</summary>
        public bool WasUpToDate { get; internal set; }

        public override string ToString() =>
            WasUpToDate
                ? "Loreman: up to date."
                : $"Loreman: synced — dialogues: {Added} added, {Updated} updated, {Removed} removed, {Unchanged} unchanged"
                  + (ItemsWritten ? $"; items: {Items} written" : ItemsRemoved ? "; items: removed" : Items > 0 ? $"; items: {Items} unchanged" : "")
                  + (QuestsWritten ? $"; quests: {Quests} in {QuestChains} chain(s) written" : QuestsRemoved ? "; quests: removed" : QuestChains > 0 ? $"; quests: {Quests} unchanged" : "")
                  + (NpcWritten ? $"; NPCs: {Npcs} with {NpcPrograms} program(s) written" : NpcRemoved ? "; NPCs: removed" : Npcs > 0 ? $"; NPCs: {Npcs} unchanged" : "") + ".";
    }

    /// <summary>
    /// Reads a build and brings the project to it: only what changed is written (see <see cref="SyncPlan"/>). The rules live here; where things are written
    /// is the business of <see cref="ISyncTarget"/>.
    /// </summary>
    public static class BuildSynchronizer
    {
        /// <param name="includeNpc">False: the NPCs of the build are neither written nor removed (a setting of theirs is wrong), and the rest goes on.</param>
        public static SyncReport Run(LoreBuildFile file, ISyncTarget target, bool force = false, bool includeNpc = true)
        {
            var manifest = file.Manifest;
            var languages = new List<string>();
            foreach (var l in manifest.languages) languages.Add(l.code);
            if (!languages.Contains(manifest.baseLanguage)) languages.Insert(0, manifest.baseLanguage);

            var plan = SyncPlan.Compute(manifest.dialogues, target.ExistingDialogues());
            var hasItems = manifest.items != null && manifest.items.IsPresent;
            var hasQuests = manifest.quests != null && manifest.quests.IsPresent;
            var hasNpc = includeNpc && manifest.npc != null && manifest.npc.IsPresent;
            var report = new SyncReport
            {
                Quests = hasQuests ? manifest.quests.count : 0,
                QuestChains = hasQuests ? manifest.quests.chains : 0,
                Added = plan.ToAdd.Count,
                Updated = plan.ToUpdate.Count,
                Removed = plan.ToRemove.Count,
                Unchanged = plan.Unchanged,
                Items = hasItems ? manifest.items.count : 0,
                Npcs = hasNpc ? manifest.npc.npcs : 0,
                NpcPrograms = hasNpc ? manifest.npc.programs : 0,
            };
            // up to date: the dialogues are as the build has them, and so are the items and the quests (their code is the same, or neither has any)
            var itemsAreUpToDate = hasItems ? target.ItemsHash == manifest.items.hash : string.IsNullOrEmpty(target.ItemsHash);
            var questsAreUpToDate = hasQuests ? target.QuestsHash == manifest.quests.hash : string.IsNullOrEmpty(target.QuestsHash);
            var npcIsUpToDate = !includeNpc || (hasNpc ? target.NpcHash == manifest.npc.hash : string.IsNullOrEmpty(target.NpcHash));
            // where the states are drawn has a code of its own: moving a card changes it and not the NPCs
            var hasLayout = hasNpc && manifest.npc.HasLayout && file.Has(manifest.npc.layout);
            var layoutIsUpToDate = !includeNpc || (hasLayout ? target.NpcLayoutHash == manifest.npc.layoutHash : string.IsNullOrEmpty(target.NpcLayoutHash));
            if (!force && plan.IsEmpty && target.ContentHash == manifest.contentHash && itemsAreUpToDate && questsAreUpToDate && npcIsUpToDate && layoutIsUpToDate)
            {
                report.WasUpToDate = true;
                return report;
            }

            // Everything is read and checked before the first file is written: a damaged build changes nothing.
            var work = new List<(ManifestDialogue Dialogue, byte[] Graph, Dictionary<string, IReadOnlyList<StringTableEntry>> Texts, List<SyncAudioFile> Audio)>();
            foreach (var d in force ? PlanAll(manifest) : plan.ToWrite)
            {
                var graph = file.Read(string.IsNullOrEmpty(d.graph) ? LoreBuildFile.GraphPath(d.Guid) : d.graph);
                DialogueGraphReader.Read(graph);
                var audio = new List<SyncAudioFile>();
                foreach (var a in d.audio)
                {
                    if (!file.Has(a.path)) throw new DialogueFormatException("The build has no part \"" + a.path + "\".");
                    var path = a.path;
                    audio.Add(new SyncAudioFile(a.Guid, a.key, a.language, System.IO.Path.GetExtension(path).TrimStart('.'), () => file.Read(path)));
                }
                work.Add((d, graph, ReadTexts(file, languages, l => LoreBuildFile.TextsPath(l, d.Guid)), audio));
            }
            var speakers = ReadTexts(file, languages, LoreBuildFile.SpeakerTextsPath);

            // The items are small and change together, so they are all remade when their code changed (and left alone when it did not).
            var writeItems = hasItems && (force || target.ItemsHash != manifest.items.hash);
            var removeItems = !hasItems && !string.IsNullOrEmpty(target.ItemsHash);
            byte[] itemsCatalog = null;
            Dictionary<string, IReadOnlyList<StringTableEntry>> itemTexts = null;
            var icons = new List<SyncIconFile>();
            if (writeItems)
            {
                itemsCatalog = file.Read(manifest.items.catalog);
                ItemsReader.Read(itemsCatalog);
                itemTexts = ReadTexts(file, languages, LoreBuildFile.ItemTextsPath);
                foreach (var path in manifest.items.icons)
                {
                    if (!file.Has(path)) throw new DialogueFormatException("The build has no part \"" + path + "\".");
                    var iconPath = path;
                    icons.Add(new SyncIconFile(System.IO.Path.GetFileNameWithoutExtension(path), System.IO.Path.GetExtension(path).TrimStart('.'), () => file.Read(iconPath)));
                }
            }
            report.ItemsWritten = writeItems;
            report.ItemsRemoved = removeItems;

            // So are the quests.
            var writeQuests = hasQuests && (force || target.QuestsHash != manifest.quests.hash);
            var removeQuests = !hasQuests && !string.IsNullOrEmpty(target.QuestsHash);
            byte[] questsCatalog = null;
            Dictionary<string, IReadOnlyList<StringTableEntry>> questTexts = null;
            if (writeQuests)
            {
                questsCatalog = file.Read(manifest.quests.catalog);
                QuestsReader.Read(questsCatalog);
                questTexts = ReadTexts(file, languages, LoreBuildFile.QuestTextsPath);
            }
            report.QuestsWritten = writeQuests;
            report.QuestsRemoved = removeQuests;

            // And the NPCs: read and checked now (a program that breaks a rule of the core is refused as damaged data), written when their code changed.
            var writeNpc = hasNpc && (force || target.NpcHash != manifest.npc.hash);
            var removeNpc = includeNpc && !hasNpc && !string.IsNullOrEmpty(target.NpcHash);
            byte[] npcCatalog = null;
            Dictionary<string, IReadOnlyList<StringTableEntry>> npcTexts = null;
            if (writeNpc)
            {
                npcCatalog = file.Read(manifest.npc.catalog);
                NpcBuildReader.Read(npcCatalog);
                npcTexts = ReadTexts(file, languages, LoreBuildFile.NpcTextsPath);
            }
            report.NpcWritten = writeNpc;
            report.NpcRemoved = removeNpc;
            // (its content is not checked here: a layout that cannot be read only means that the editor arranges the graph itself, and must not hold up the sync)
            var writeLayout = hasLayout && (force || target.NpcLayoutHash != manifest.npc.layoutHash);
            var removeLayout = includeNpc && !hasLayout && !string.IsNullOrEmpty(target.NpcLayoutHash);
            var layout = writeLayout ? ReadLayout(file, manifest.npc.layout, report) : null;

            target.Begin();
            try
            {
                target.EnsureLocales(languages);
                foreach (var w in work) target.WriteDialogue(w.Dialogue, w.Graph, w.Texts, w.Audio);
                foreach (var id in plan.ToRemove) target.RemoveDialogue(id);
                target.WriteSpeakers(speakers);
                if (writeItems) target.WriteItems(manifest, itemsCatalog, itemTexts, icons);
                if (removeItems) target.RemoveItems();
                if (writeQuests) target.WriteQuests(manifest, questsCatalog, questTexts);
                if (removeQuests) target.RemoveQuests();
                if (writeNpc) target.WriteNpc(manifest, npcCatalog, npcTexts);
                if (writeLayout) target.WriteNpcLayout(manifest, layout);
                if (removeLayout) target.RemoveNpcLayout();
                if (removeNpc) target.RemoveNpc();
                target.WriteCatalog(manifest);
            }
            finally
            {
                target.End();
            }
            return report;
        }

        // A part that cannot be read becomes an empty layout under the code of the build: the places of an older build go, and the build is not synced again and again for it.
        private static byte[] ReadLayout(LoreBuildFile file, string path, SyncReport report)
        {
            try
            {
                var bytes = file.ReadAtMost(path, NpcLayoutData.MaxBytes);
                if (bytes != null) return bytes;
                report.LayoutWarning = "\"" + path + "\" is too big to be a graph layout.";
            }
            catch (Exception e)
            {
                report.LayoutWarning = "\"" + path + "\" cannot be read: " + e.Message;
            }
            return Array.Empty<byte>();
        }

        private static IEnumerable<ManifestDialogue> PlanAll(BuildManifest manifest) => manifest.dialogues;

        private static Dictionary<string, IReadOnlyList<StringTableEntry>> ReadTexts(LoreBuildFile file, IReadOnlyList<string> languages, Func<string, string> path)
        {
            var result = new Dictionary<string, IReadOnlyList<StringTableEntry>>();
            foreach (var language in languages)
            {
                var p = path(language);
                if (file.Has(p)) result[language] = StringTableReader.Read(file.Read(p));
            }
            return result;
        }
    }
}
