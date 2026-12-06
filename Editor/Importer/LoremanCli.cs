using UnityEditor;
using UnityEngine;

namespace Loreman.Dialogues.Editor
{
    /// <summary>
    /// For build machines: <c>Unity -batchmode -quit -projectPath … -executeMethod Loreman.Dialogues.Editor.LoremanCli.SyncAll</c> syncs every .lorebuild of the project
    /// (so the generated assets need not be committed) and exits with 1 if any of them fails.
    /// The same for the C# code of the NPC declarations: <c>GenerateNpcCode</c>, <c>ApplyNpcRenames</c>, <c>RebindNpcIds</c>, <c>CleanUpNpcCode</c> (see <see cref="NpcCodegenEditor"/>).
    /// </summary>
    public static class LoremanCli
    {
        public static void SyncAll() => Run(force: false);

        public static void ForceSyncAll() => Run(force: true);

        /// <summary>Makes the C# code of the NPC declarations of the project (a sync does it too, when the settings say so). Exits with 1 if it could not.</summary>
        public static void GenerateNpcCode() => RunNpc(CodegenMode.Generate);

        /// <summary>The C# names follow the renames made in Loreman.</summary>
        public static void ApplyNpcRenames() => RunNpc(CodegenMode.ApplyRenames);

        /// <summary>A copy of a Loreman project has new ids: the code is taken over to them.</summary>
        public static void RebindNpcIds() => RunNpc(CodegenMode.RebindIds);

        /// <summary>Removes the classes of deleted declarations.</summary>
        public static void CleanUpNpcCode() => RunNpc(CodegenMode.CleanUp);

        private static void RunNpc(CodegenMode mode)
        {
            var ok = NpcCodegenEditor.GenerateAll(mode, false);
            AssetDatabase.SaveAssets();
            if (!ok) EditorApplication.Exit(1);
        }

        private static void Run(bool force)
        {
            var builds = LoreBuildSync.FindBuilds();
            if (builds.Length == 0) Debug.LogWarning("Loreman: no .lorebuild file in the Assets folder.");
            var failed = false;
            foreach (var path in builds)
            {
                var report = LoreBuildSync.SyncAsset(path, force);
                if (report == null || report.NpcCodeFailed || report.NpcSkipped) failed = true;
            }
            AssetDatabase.SaveAssets();
            if (failed) EditorApplication.Exit(1);
        }
    }
}
