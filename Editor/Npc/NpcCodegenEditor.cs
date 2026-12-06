using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Loreman.Npc;
using UnityEditor;
using UnityEngine;

namespace Loreman.Dialogues.Editor
{
    /// <summary>What a run of the code generator is asked to do besides the usual.</summary>
    public enum CodegenMode : byte
    {
        /// <summary>Make the code from the declarations of the build; renamed things keep their C# names.</summary>
        Generate = 0,

        /// <summary>Follow the renames of Loreman: the C# names are made from the present names again.</summary>
        ApplyRenames = 1,

        /// <summary>A copy of a project has new ids: take the code over to them (by name and shape).</summary>
        RebindIds = 2,

        /// <summary>Remove the classes of declarations that are deleted.</summary>
        CleanUp = 3,
    }

    /// <summary>The folder of the code on the disk, as the generator sees it.</summary>
    internal sealed class DiskCodegenFiles : ICodegenFiles
    {
        private readonly string _root;
        private HashSet<string> _types;

        public DiskCodegenFiles(string root)
        {
            _root = root.TrimEnd('/');
        }

        public string Read(string path)
        {
            var full = _root + "/" + path;
            return File.Exists(full) ? File.ReadAllText(full) : null;
        }

        public IReadOnlyList<string> List(string folder)
        {
            var full = _root + "/" + folder;
            if (!Directory.Exists(full)) return Array.Empty<string>();
            return Directory.GetFiles(full).Select(f => folder + "/" + Path.GetFileName(f)).OrderBy(p => p, StringComparer.Ordinal).ToList();
        }

        public bool TypeExists(string fullName)
        {
            if (_types == null)
            {
                _types = new HashSet<string>(StringComparer.Ordinal);
                foreach (var type in TypeCache.GetTypesDerivedFrom<NpcAction>()) _types.Add(type.FullName);
                foreach (var type in TypeCache.GetTypesDerivedFrom<NpcQuery>()) _types.Add(type.FullName);
            }
            return _types.Contains(fullName);
        }
    }

    /// <summary>Where the code of a project is (or goes), and what is known of it.</summary>
    public sealed class CodegenPlace
    {
        /// <summary>The folder of the code.</summary>
        public string Folder { get; internal set; }

        /// <summary>The namespace of everything in it.</summary>
        public string Namespace { get; internal set; }

        /// <summary>What <c>Generated/codegen.json</c> there says (null: nothing made here yet).</summary>
        public CodegenFile Previous { get; internal set; }

        /// <summary>The code in the root folder is of another project that the Unity project has no NPCs of (the name of that project): perhaps this project is a copy of it.</summary>
        public string OtherProject { get; internal set; }

        /// <summary>Why nothing can be done here, or null.</summary>
        public string Problem { get; internal set; }
    }

    /// <summary>
    /// Makes the C# code of the NPC declarations in the project (<see cref="NpcCodeGenerator"/> works it out, this writes it): after a sync, from <i>Tools → Loreman → NPC</i>, and from the
    /// command line (<see cref="LoremanCli"/>). The folder and the namespace are in the settings.
    /// <para>
    /// Where a project's code lives is decided by what is on the disk, never by how many projects there are: the folder (the root one, or a folder of its own below it) that has a
    /// <c>codegen.json</c> of the project's id. A project without code takes the root folder when nobody has put code there, else a folder of its own named after it, so a second project
    /// never moves the first, and a renamed project finds its folder again.
    /// </para>
    /// </summary>
    public static class NpcCodegenEditor
    {
        private sealed class FolderState
        {
            public string Folder;
            public CodegenFile State;
        }

        private static string Root(LoremanSettings settings) => settings.npcCodeFolder.Trim().TrimEnd('/');

        private static string StateFile(string folder) => folder + "/" + NpcCodeGenerator.StateFile;

        /// <summary>The root folder and the folders directly below it that have a <c>codegen.json</c>; <c>State</c> is null for one that cannot be read.</summary>
        private static List<FolderState> FindStates(string root)
        {
            var folders = new List<string> { root };
            if (Directory.Exists(root))
                folders.AddRange(Directory.GetDirectories(root).Select(d => root + "/" + Path.GetFileName(d)).OrderBy(d => d, StringComparer.Ordinal));
            var found = new List<FolderState>();
            foreach (var folder in folders)
                if (File.Exists(StateFile(folder))) found.Add(new FolderState { Folder = folder, State = CodegenJson.Read(File.ReadAllText(StateFile(folder))) });
            return found;
        }

        private static string NameOf(NpcCatalog catalog) =>
            string.IsNullOrWhiteSpace(catalog.ProjectName) ? "Project" + catalog.ProjectGuid.ToString("N").Substring(0, 8) : CodegenNames.Member(catalog.ProjectName);

        private static string NamespaceOf(LoremanSettings settings, string folder)
        {
            var ns = (settings.npcCodeNamespace ?? string.Empty).Trim();
            if (folder == Root(settings)) return ns;
            var name = CodegenNames.Member(Path.GetFileName(folder));
            return ns.Length > 0 ? ns + "." + name : name;
        }

        /// <summary>Where the code of a catalog is, or goes (see the class). <paramref name="automatic"/>: after a sync, nobody to ask.</summary>
        public static CodegenPlace Locate(LoremanSettings settings, NpcCatalog catalog, CodegenMode mode = CodegenMode.Generate, bool automatic = false)
        {
            var root = Root(settings);
            var id = catalog.ProjectGuid.ToString("D");
            var live = new HashSet<string>(NpcLocator.FindCatalogs().Select(c => c.Catalog.ProjectGuid.ToString("D")), StringComparer.Ordinal);
            var states = FindStates(root);

            var own = states.FirstOrDefault(s => s.State != null && s.State.projectId == id);
            if (own != null) return new CodegenPlace { Folder = own.Folder, Namespace = NamespaceOf(settings, own.Folder), Previous = own.State };

            if (mode == CodegenMode.RebindIds)
            {
                // the code of a project that is not in the Unity project (any more): the one this project is a copy of
                var others = states.Where(s => s.State != null && !live.Contains(s.State.projectId)).ToList();
                if (others.Count > 1) others = others.Where(s => s.State.projectName == catalog.ProjectName).ToList();
                if (others.Count != 1)
                    return new CodegenPlace { Folder = root, Namespace = NamespaceOf(settings, root), Problem = others.Count == 0 ? "There is no code of another project to take over (Rebind ids is for a project that is a copy of one the code was made for)." : "There is the code of several other projects below " + root + ", and none is named like this project: remove the ones that are not the original." };
                return new CodegenPlace { Folder = others[0].Folder, Namespace = NamespaceOf(settings, others[0].Folder), Previous = others[0].State };
            }

            var atRoot = states.FirstOrDefault(s => s.Folder == root);
            if (atRoot == null) return new CodegenPlace { Folder = root, Namespace = NamespaceOf(settings, root) };
            if (atRoot.State == null)
                return new CodegenPlace { Folder = root, Namespace = NamespaceOf(settings, root), Problem = StateFile(root) + " is damaged, or was made by a newer version of the package. Fix it or delete it (the C# names it pins are lost)." };

            // the root belongs to another project: if that one is in the project too this is a second project, else it may be a copy
            var other = atRoot.State;
            if (!live.Contains(other.projectId) && automatic)
                return new CodegenPlace { Folder = root, Namespace = NamespaceOf(settings, root), OtherProject = other.projectName };
            var sub = root + "/" + NameOf(catalog);
            var taken = states.FirstOrDefault(s => s.Folder == sub);
            if (taken != null) sub += "_" + catalog.ProjectGuid.ToString("N").Substring(0, 8); // another project (or a project of the same name) has it
            return new CodegenPlace { Folder = sub, Namespace = NamespaceOf(settings, sub), OtherProject = live.Contains(other.projectId) ? null : other.projectName };
        }

        /// <summary>A line for the window when the code in the root folder is of another project that is not here: this one may be its copy. Null when there is nothing to say.</summary>
        public static string Remark(LoremanSettings settings, NpcCatalog catalog)
        {
            try
            {
                var place = Locate(settings, catalog, CodegenMode.Generate, true);
                if (place.Problem != null) return place.Problem;
                return place.OtherProject == null ? null
                    : "The code in " + place.Folder + " was made for the project “" + place.OtherProject + "”. If this project is a copy of it, press Rebind ids (it takes the code over); otherwise Generate code makes a folder of its own.";
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                return null;
            }
        }

        private static NpcCodegenOptions OptionsFor(CodegenPlace place, CodegenMode mode) => new NpcCodegenOptions
        {
            Namespace = place.Namespace,
            ApplyRenames = mode == CodegenMode.ApplyRenames,
            Rebind = mode == CodegenMode.RebindIds,
            CleanUp = mode == CodegenMode.CleanUp,
        };

        private static CodegenPlan Prepare(NpcCatalog catalog, CodegenPlace place, CodegenMode mode)
        {
            if (place.Problem != null) throw new InvalidOperationException("Loreman: " + place.Problem);
            return NpcCodeGenerator.Plan(catalog.Data, catalog.ProjectGuid.ToString("D"), catalog.ProjectName, place.Previous, new DiskCodegenFiles(place.Folder), OptionsFor(place, mode));
        }

        /// <summary>What a run would do, without writing anything (the preview). Throws when the code cannot be made here (see <see cref="CodegenPlace.Problem"/>).</summary>
        public static CodegenPlan DryRun(NpcCatalog catalog, LoremanSettings settings, CodegenMode mode = CodegenMode.Generate) =>
            Prepare(catalog, Locate(settings, catalog, mode), mode);

        /// <summary>Writes the files of a plan (the ones that are created or overwritten; the ones that go are deleted) and has Unity import them.</summary>
        public static void Apply(CodegenPlan plan, string folder)
        {
            if (plan.HasErrors) throw new InvalidOperationException("Loreman: " + string.Join(" ", plan.Errors));
            folder = folder.TrimEnd('/');
            foreach (var file in plan.Files)
            {
                var path = folder + "/" + file.Path;
                if (file.Writes)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    File.WriteAllText(path, file.Content, new UTF8Encoding(false));
                }
                else if (file.Op == CodegenOp.Delete)
                {
                    if (!AssetDatabase.DeleteAsset(path) && File.Exists(path)) File.Delete(path);
                }
            }
            AssetDatabase.Refresh();
        }

        /// <summary>Makes the code of one catalog. False when it could not (it is said in the Console).</summary>
        public static bool Generate(NpcCatalog catalog, LoremanSettings settings, CodegenMode mode = CodegenMode.Generate, bool interactive = false) =>
            Generate(catalog, settings, mode, interactive, false);

        private static bool Generate(NpcCatalog catalog, LoremanSettings settings, CodegenMode mode, bool interactive, bool automatic)
        {
            try
            {
                var place = Locate(settings, catalog, mode, automatic);
                if (place.Problem != null)
                {
                    Debug.LogError("Loreman: the NPC code of " + catalog.ProjectName + ": " + place.Problem);
                    return false;
                }
                if (automatic && place.OtherProject != null)
                {
                    Debug.LogWarning("Loreman: the NPC code in " + place.Folder + " was made for the project “" + place.OtherProject + "”, and “" + catalog.ProjectName + "” is not it. Nothing was written. If this project is a copy of that one, run Tools → Loreman → NPC → Rebind ids; if it is another project, Generate code makes a folder of its own.");
                    return false;
                }
                if (interactive && mode == CodegenMode.Generate && place.OtherProject != null && !Application.isBatchMode)
                {
                    // the root has the code of a project that is not here: a copy (take it over) or another project (a folder of its own)?
                    var choice = EditorUtility.DisplayDialogComplex(
                        "Loreman: NPC code of " + catalog.ProjectName,
                        "The code in " + Root(settings) + " was made for the project “" + place.OtherProject + "”, which this Unity project has no NPCs of.\n\nIs “" + catalog.ProjectName + "” a copy of it? Then its code is taken over to the new ids (Rebind ids) and your classes stay. If it is another project, its code goes into a folder of its own.",
                        "Rebind ids (a copy)", "New folder (another project)", "Cancel");
                    if (choice == 2) return false;
                    if (choice == 0)
                    {
                        mode = CodegenMode.RebindIds;
                        place = Locate(settings, catalog, mode, false);
                        if (place.Problem != null)
                        {
                            Debug.LogError("Loreman: the NPC code of " + catalog.ProjectName + ": " + place.Problem);
                            return false;
                        }
                    }
                }
                var plan = Prepare(catalog, place, mode);
                if (plan.HasErrors)
                {
                    foreach (var error in plan.Errors) Debug.LogError("Loreman: the NPC code of " + catalog.ProjectName + ": " + error);
                    return false;
                }
                if (interactive && !Confirm(catalog, plan, mode)) return false;
                Apply(plan, place.Folder);
                Debug.Log("Loreman: " + catalog.ProjectName + ": " + plan.Summary() + " (" + place.Folder + ")");
                foreach (var note in plan.Notes) Debug.Log("Loreman: " + note);
                foreach (var warning in plan.Warnings) Debug.LogWarning("Loreman: " + warning);
                foreach (var rename in plan.PendingRenames)
                    Debug.LogWarning("Loreman: renamed in Loreman, the C# names stay: " + rename + ". Tools → Loreman → NPC → Apply renames follows the new names.");
                foreach (var obsolete in plan.Obsolete)
                    Debug.LogWarning("Loreman: deleted in Loreman, kept as [Obsolete] while your class stands on it: " + obsolete + ". Tools → Loreman → NPC → Clean up removes it.");
                return true;
            }
            catch (Exception e)
            {
                Debug.LogError("Loreman: could not generate the NPC code of " + catalog.ProjectName + ": " + e.Message);
                Debug.LogException(e);
                return false;
            }
        }

        /// <summary>Makes the code of every catalog of the project. Nothing to do is not a failure.</summary>
        public static bool GenerateAll(CodegenMode mode = CodegenMode.Generate, bool interactive = false)
        {
            var settings = LoremanSettings.GetOrCreate();
            var catalogs = NpcLocator.FindCatalogs();
            if (catalogs.Count == 0)
            {
                Debug.LogWarning("Loreman: no NPCs in the project to make code of. Build the project in Loreman with the NPCs included and sync it.");
                return true;
            }
            var ok = true;
            foreach (var (_, catalog) in catalogs) ok &= Generate(catalog, settings, mode, interactive, false);
            return ok;
        }

        /// <summary>After a sync that brought other NPCs: the code is made again when the settings ask for it. False when it was asked for and not made (it is said in the Console).</summary>
        internal static bool AfterSync(LoremanSettings settings, Guid projectId)
        {
            if (!settings.generateNpcCode) return true;
            var catalog = AssetDatabase.LoadAssetAtPath<NpcCatalog>(settings.NpcCatalogPath(projectId));
            return catalog == null || Generate(catalog, settings, CodegenMode.Generate, false, true);
        }

        private static bool Confirm(NpcCatalog catalog, CodegenPlan plan, CodegenMode mode)
        {
            if (Application.isBatchMode) return true;
            var text = new StringBuilder(plan.Summary());
            foreach (var rename in plan.PendingRenames.Take(12)) text.Append("\n• ").Append(rename);
            foreach (var obsolete in plan.Obsolete.Take(12)) text.Append("\n• obsolete: ").Append(obsolete);
            foreach (var file in plan.ToDelete.Take(12)) text.Append("\n• will delete ").Append(file.Path);
            foreach (var note in plan.Notes.Take(12)) text.Append("\n• ").Append(note);
            if (mode == CodegenMode.ApplyRenames)
                text.Append("\n\nThe classes that stand on the old names stop compiling until you rename them.");
            if (mode == CodegenMode.CleanUp && !plan.ToDelete.Any())
            {
                EditorUtility.DisplayDialog("Loreman: NPC code", text.ToString() + "\n\nNothing to clean up.", "OK");
                return false;
            }
            return EditorUtility.DisplayDialog("Loreman: NPC code of " + catalog.ProjectName, text.ToString(), mode == CodegenMode.Generate ? "Generate" : "Go on", "Cancel");
        }
    }

    /// <summary>The menu: <i>Tools → Loreman → NPC</i>.</summary>
    internal static class NpcMenu
    {
        [MenuItem("Tools/Loreman/NPC/Generate code", false, 1100)]
        private static void Generate() => NpcCodegenEditor.GenerateAll(CodegenMode.Generate, true);

        [MenuItem("Tools/Loreman/NPC/Apply renames", false, 1101)]
        private static void ApplyRenames() => NpcCodegenEditor.GenerateAll(CodegenMode.ApplyRenames, true);

        [MenuItem("Tools/Loreman/NPC/Rebind ids", false, 1102)]
        private static void Rebind() => NpcCodegenEditor.GenerateAll(CodegenMode.RebindIds, true);

        [MenuItem("Tools/Loreman/NPC/Clean up", false, 1103)]
        private static void CleanUp() => NpcCodegenEditor.GenerateAll(CodegenMode.CleanUp, true);
    }
}
