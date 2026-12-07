using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Loreman.Npc;
using UnityEditor;

namespace Loreman.Dialogues.Editor
{
    /// <summary>
    /// The table “declaration — class — status” of the Loreman Settings window: which of the declarations of a build have a class in the game, and whether it is made for the shape they have now.
    /// The classes are found through the table the generator writes (<c>NpcActionRegistry</c>, marked <see cref="LoremanRegistryAttribute"/>); no class of the game is made.
    /// </summary>
    public static class NpcBindingTable
    {
        /// <summary>The tables of classes the Unity project has (one for each Loreman project; none before the code is generated). With a project id: the one of that project.</summary>
        public static bool TryFindTables(out List<NpcActionBinding> actions, out List<NpcQueryBinding> queries, Guid? project = null)
        {
            actions = new List<NpcActionBinding>();
            queries = new List<NpcQueryBinding>();
            var found = false;
            var seen = new HashSet<Guid>();
            foreach (var type in TypeCache.GetTypesWithAttribute<LoremanRegistryAttribute>())
            {
                // a table says which project it is for; one that does not say (made by an older package) is taken for every project
                if (project.HasValue && Field(type, "ProjectId") is Guid owner && owner != Guid.Empty && owner != project.Value) continue;
                found = true;
                // (two tables that name the same declaration: the first is the one that counts, as when the game registers them in turn)
                if (Field(type, "Actions") is NpcActionBinding[] a) actions.AddRange(a.Where(b => seen.Add(b.Id)));
                if (Field(type, "Queries") is NpcQueryBinding[] q) queries.AddRange(q.Where(b => seen.Add(b.Id)));
            }
            return found;
        }

        private static object Field(Type type, string name)
        {
            try
            {
                return type.GetField(name, BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
            }
            catch (Exception)
            {
                return null; // a static constructor of the game's code failed: the table is as good as missing
            }
        }

        /// <summary>The table for the build of a project: its own classes only. Without generated code every declaration is “no class”.</summary>
        public static NpcBindReport Check(NpcBuildData data, Guid project)
        {
            TryFindTables(out var actions, out var queries, project);
            return NpcBinder.Check(data.Actions, data.Queries, actions, queries);
        }

        public static string StatusText(NpcBindStatus status)
        {
            switch (status)
            {
                case NpcBindStatus.Ready: return "ready";
                case NpcBindStatus.Rebound: return "found by name (rebind ids)";
                case NpcBindStatus.Missing: return "no class";
                case NpcBindStatus.SignatureChanged: return "out of date (generate again)";
                case NpcBindStatus.Failed: return "class could not be made";
                default: return "class without a declaration";
            }
        }
    }
}
