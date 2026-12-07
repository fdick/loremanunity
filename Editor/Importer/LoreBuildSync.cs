using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Loreman.Dialogues.Editor
{
    /// <summary>Syncs a .lorebuild file of the project into assets (the work behind the menu, the inspector and the importer).</summary>
    public static class LoreBuildSync
    {
        private static bool _running;

        /// <summary>Syncs the build at an asset path ("Assets/…/game.lorebuild"). Errors are logged, not thrown: a bad build must not break the editor.</summary>
        public static SyncReport SyncAsset(string assetPath, bool force = false)
        {
            if (_running) return null;
            _running = true;
            try
            {
                var settings = LoremanSettings.GetOrCreate();
                var issues = SettingsValidator.Validate(settings);
                // a mistake in a setting stops the sync; one in a setting of the NPCs stops only what the NPCs need (the dialogues, items and quests are synced)
                if (SettingsValidator.HasErrorsOutsideNpc(issues))
                {
                    foreach (var issue in issues)
                        if (issue.Severity == IssueSeverity.Error && !SettingsValidator.IsNpcSetting(issue)) Debug.LogError("Loreman: settings: " + issue.Message + " (Tools → Loreman → Settings)");
                    return null;
                }
                var importNpc = !SettingsValidator.BlocksNpcImport(issues);
                var makeCode = importNpc && !SettingsValidator.BlocksNpcCode(issues);
                foreach (var issue in issues)
                    if (issue.Severity == IssueSeverity.Error && SettingsValidator.IsNpcSetting(issue)) Debug.LogError("Loreman: settings: " + issue.Message + " (Tools → Loreman → Settings)");
                using (var file = LoreBuildFile.Open(Path.GetFullPath(assetPath)))
                {
                    if (!Guid.TryParse(file.Manifest.projectId, out var projectId))
                        throw new DialogueFormatException("The build has no valid project id.");
                    var report = BuildSynchronizer.Run(file, new UnitySyncTarget(settings, projectId), force, importNpc);
                    report.NpcSkipped = !importNpc && file.Manifest.npc != null && file.Manifest.npc.IsPresent;
                    Debug.Log($"{report} ({assetPath})" + (report.NpcSkipped ? " The NPCs were left out: a setting of them is wrong." : string.Empty));
                    if (report.LayoutWarning != null) Debug.LogWarning($"Loreman: the NPC Monitor arranges the graphs itself, {report.LayoutWarning} ({assetPath})");
                    // The classes of the game stand on the declarations of the NPCs: when those were written, the code made from them is made again (it never touches the game's own classes).
                    if (report.NpcWritten && settings.generateNpcCode)
                        report.NpcCodeFailed = !makeCode || !NpcCodegenEditor.AfterSync(settings, projectId);
                    return report;
                }
            }
            catch (Exception e)
            {
                Debug.LogError($"Loreman: could not sync \"{assetPath}\": {e.Message}");
                Debug.LogException(e);
                return null;
            }
            finally
            {
                _running = false;
            }
        }

        public static string[] FindBuilds()
        {
            var found = Directory.GetFiles(Application.dataPath, "*.lorebuild", SearchOption.AllDirectories);
            for (var i = 0; i < found.Length; i++)
                found[i] = "Assets/" + Path.GetRelativePath(Application.dataPath, found[i]).Replace('\\', '/');
            return found;
        }
    }

    /// <summary>
    /// A build that was imported together with scripts (a sample, a package update) is imported just before Unity recompiles, and the recompile throws away what was
    /// queued for later. So after every recompile the project is looked at again, and brought to the newest build if it is not at one (see <see cref="BuildListing.PickToSync"/>): each project's newest build that the project is not at.
    /// </summary>
    internal static class LoreBuildAutoSync
    {
        [InitializeOnLoadMethod]
        private static void AfterReload() => EditorApplication.update += WaitThenRun;

        // The editor is often still compiling or importing right after a reload (a package was just updated): wait for it to be free instead of giving up.
        private static void WaitThenRun()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating) return;
            EditorApplication.update -= WaitThenRun;
            Run();
        }

        internal static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating) return;
            var builds = BuildListing.FindAll(CatalogLocator.HashesByProject());
            foreach (var pick in BuildListing.PickToSync(builds)) LoreBuildSync.SyncAsset(pick.AssetPath);
        }
    }

    /// <summary>When a .lorebuild is added, replaced or moved in the project, it is synced (after the import is over: assets cannot be made in the middle of it).</summary>
    public sealed class LoreBuildPostprocessor : AssetPostprocessor
    {
        internal static bool IsProjectBuild(string path) =>
            path.EndsWith(".lorebuild", StringComparison.OrdinalIgnoreCase) && path.StartsWith("Assets/", StringComparison.Ordinal);

        private static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            // Only the builds of the project (Assets): a build inside a package (the package's own test fixtures) is not the game's.
            var builds = new System.Collections.Generic.List<string>();
            foreach (var path in imported)
                if (IsProjectBuild(path)) builds.Add(path);
            foreach (var path in moved)
                if (IsProjectBuild(path) && !builds.Contains(path)) builds.Add(path);
            if (builds.Count == 0) return;

            EditorApplication.delayCall += () =>
            {
                foreach (var path in builds)
                    if (File.Exists(path)) LoreBuildSync.SyncAsset(path);
            };
        }
    }
}
