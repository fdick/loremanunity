using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Loreman.Npc;
using UnityEditor;

namespace Loreman.Dialogues.Editor
{
    /// <summary>What the window knows of a .lorebuild file in the project.</summary>
    public sealed class BuildInfo
    {
        /// <summary>"Assets/…/game.lorebuild".</summary>
        public string AssetPath { get; set; }

        public string FileName => Path.GetFileName(AssetPath);

        public string ProjectName { get; set; }

        public string BuiltAt { get; set; }

        public string ContentHash { get; set; }

        /// <summary>The Loreman project the build is of. Builds of one project replace each other; builds of different projects live side by side.</summary>
        public Guid ProjectId { get; set; }

        public string BaseLanguage { get; set; }

        public IReadOnlyList<ManifestLanguage> Languages { get; set; } = Array.Empty<ManifestLanguage>();

        public int Dialogues { get; set; }

        public int Speakers { get; set; }

        public int Items { get; set; }

        public int Quests { get; set; }

        /// <summary>Why the file cannot be read (damaged, not a build, a newer version), or null.</summary>
        public string Error { get; set; }

        /// <summary>The project already has exactly this build (its catalog was made from it).</summary>
        public bool IsSynced { get; set; }

        /// <summary>
        /// The project is at this build and has its NPCs, but not the graph layout the build brings (it was synced by a package that did not know it): so it is not
        /// <see cref="IsSynced"/> yet, and it is the one of its project to sync.
        /// </summary>
        public bool NeedsLayout { get; set; }
    }

    /// <summary>Finds the builds of the project and reads their manifests (only the manifest: nothing else is opened).</summary>
    public static class BuildListing
    {
        /// <param name="syncedHashes">The content hash of the build each project's catalog came from (a project missing here is not synced).</param>
        /// <param name="layoutOf">The code of the graph layout a project has (empty: none); null for a project that has no NPCs imported. Null: not looked at.</param>
        public static BuildInfo Read(string filePath, string assetPath, IReadOnlyDictionary<Guid, string> syncedHashes, Func<Guid, string> layoutOf = null)
        {
            var info = new BuildInfo { AssetPath = assetPath };
            try
            {
                using (var file = LoreBuildFile.Open(filePath))
                {
                    var m = file.Manifest;
                    info.ProjectName = m.projectName;
                    info.BuiltAt = m.builtAt;
                    info.ContentHash = m.contentHash;
                    Guid.TryParse(m.projectId, out var projectId);
                    info.ProjectId = projectId;
                    info.BaseLanguage = m.baseLanguage;
                    info.Languages = m.languages;
                    info.Dialogues = m.dialogues.Count;
                    info.Speakers = m.speakers.Count;
                    info.Items = m.items != null && m.items.IsPresent ? m.items.count : 0;
                    info.Quests = m.quests != null && m.quests.IsPresent ? m.quests.count : 0;
                    info.IsSynced = syncedHashes != null && syncedHashes.TryGetValue(projectId, out var hash) && !string.IsNullOrEmpty(hash) && hash == m.contentHash;
                    // the same condition the sync writes a layout by, or a build would be synced after every recompile
                    if (info.IsSynced && m.npc != null && m.npc.IsPresent && m.npc.HasLayout && file.Has(m.npc.layout))
                    {
                        var layout = layoutOf?.Invoke(projectId);
                        info.NeedsLayout = layout != null && layout != m.npc.layoutHash;
                        info.IsSynced = !info.NeedsLayout;
                    }
                }
            }
            catch (Exception e)
            {
                info.Error = e.Message;
            }
            return info;
        }

        /// <summary>
        /// The builds to sync without being asked: for each Loreman project, its newest readable build, unless the project in Unity is already at one of its builds
        /// (two files of one project would only undo each other). Builds of different projects are all synced: they live side by side.
        /// </summary>
        public static IReadOnlyList<BuildInfo> PickToSync(IReadOnlyList<BuildInfo> builds)
        {
            return builds
                .Where(b => b.Error == null && b.ProjectId != Guid.Empty)
                .GroupBy(b => b.ProjectId)
                .Where(g => !g.Any(b => b.IsSynced))
                // a project that only lacks the layout stays at its build, also when there is a newer one beside it
                .Select(g => g.OrderByDescending(b => b.NeedsLayout).ThenByDescending(b => b.BuiltAt, StringComparer.Ordinal).First())
                .OrderBy(b => b.AssetPath, StringComparer.Ordinal)
                .ToList();
        }

        /// <summary>The code of the graph layout the project has where the importer puts it (empty: none), or null when it has no NPCs imported there.</summary>
        internal static string LayoutOf(LoremanSettings settings, Guid projectId)
        {
            if (settings == null || AssetDatabase.LoadAssetAtPath<NpcCatalog>(settings.NpcCatalogPath(projectId)) == null) return null;
            var layout = AssetDatabase.LoadAssetAtPath<NpcLayoutAsset>(settings.NpcLayoutPath(projectId));
            return layout == null ? string.Empty : layout.ContentHash ?? string.Empty;
        }

        /// <summary>Every .lorebuild under Assets, the newest build first (a damaged file last).</summary>
        public static IReadOnlyList<BuildInfo> FindAll(IReadOnlyDictionary<Guid, string> syncedHashes)
        {
            var settings = LoremanSettings.Find();
            return LoreBuildSync.FindBuilds()
                .Select(assetPath => Read(Path.GetFullPath(assetPath), assetPath, syncedHashes, project => LayoutOf(settings, project)))
                .OrderBy(b => b.Error != null)
                .ThenByDescending(b => b.BuiltAt, StringComparer.Ordinal)
                .ToList();
        }
    }
}
