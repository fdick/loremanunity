using System;
using System.Collections.Generic;
using System.Linq;
using Loreman.Npc;
using UnityEditor;
using UnityEngine;

namespace Loreman.Dialogues.Editor
{
    /// <summary>An NPC of an imported catalog, with the build it is in.</summary>
    internal sealed class NpcFound
    {
        public NpcFound(NpcDefinition npc, NpcBuildData data, Guid project)
        {
            Npc = npc;
            Data = data;
            Project = project;
        }

        public NpcDefinition Npc { get; }

        public NpcBuildData Data { get; }

        /// <summary>The Loreman project the build is from.</summary>
        public Guid Project { get; }
    }

    /// <summary>Where the editor finds the NPCs: the catalogs the importer made. A test gives its own.</summary>
    internal interface INpcLookup
    {
        /// <summary>At least one NPC catalog is imported.</summary>
        bool HasCatalogs { get; }

        bool TryFind(Guid npcId, out NpcFound found);

        /// <summary>The name of a marker any catalog declares.</summary>
        bool TryFindMarker(Guid markerId, out string name);

        /// <summary>For each action and query of the build, whether the game has a class (the classes are found through the table the generator wrote).</summary>
        NpcBindReport BindReport(NpcFound found);
    }

    /// <summary>The catalogs of the Unity project (<see cref="NpcLocator"/>).</summary>
    internal sealed class ProjectNpcLookup : INpcLookup
    {
        private readonly List<(string Path, NpcCatalog Catalog)> _catalogs = NpcLocator.FindCatalogs();

        public bool HasCatalogs => _catalogs.Count > 0;

        public bool TryFind(Guid npcId, out NpcFound found)
        {
            foreach (var (_, catalog) in _catalogs)
            {
                try
                {
                    var data = catalog.Data;
                    var npc = data.FindNpc(npcId);
                    if (npc == null) continue;
                    found = new NpcFound(npc, data, catalog.ProjectGuid);
                    return true;
                }
                catch (DialogueFormatException)
                {
                    // a damaged catalog lists nothing; the next sync makes it again
                }
            }
            found = null;
            return false;
        }

        public bool TryFindMarker(Guid markerId, out string name)
        {
            foreach (var (_, catalog) in _catalogs)
            {
                try
                {
                    foreach (var marker in catalog.Data.Markers)
                    {
                        if (marker.Id != markerId) continue;
                        name = marker.Name;
                        return true;
                    }
                }
                catch (DialogueFormatException)
                {
                }
            }
            name = null;
            return false;
        }

        public NpcBindReport BindReport(NpcFound found) => NpcBindingTable.Check(found.Data, found.Project);
    }

    public enum NpcMarkerStatus
    {
        /// <summary>The NPC has an object for it.</summary>
        Bound,

        /// <summary>An <see cref="NpcMarker"/> of the scene is it.</summary>
        InScene,

        /// <summary>A binding with no object in it.</summary>
        EmptyBinding,

        /// <summary>Nothing is it: the NPC cannot go there.</summary>
        Missing,
    }

    /// <summary>One parameter of the brain of an NPC, with what the NPC gives it and what the instance overrides.</summary>
    internal sealed class NpcParamRow
    {
        public BrainVariable Variable;

        /// <summary>The value the NPC of Loreman gives (or the default of the brain).</summary>
        public NpcValue Given;

        /// <summary>The override of the component, or null.</summary>
        public NpcParamOverride Override;

        public int OverrideIndex = -1;
    }

    /// <summary>One marker the NPC goes to or is given, and what stands for it in the scene.</summary>
    internal sealed class NpcMarkerRow
    {
        public Guid Id;
        public string Name;
        public NpcMarkerStatus Status;
        public int BindingIndex = -1;

        /// <summary>The binding is for a marker the NPC does not use (any more).</summary>
        public bool Unused;

        /// <summary>The marker is not declared in any catalog.</summary>
        public bool Undeclared;
    }

    public enum NpcProblemSeverity
    {
        Info,
        Warning,
        Error,
    }

    /// <summary>Something wrong with an NPC or a marker of a scene.</summary>
    public sealed class NpcProblem
    {
        public NpcProblem(NpcProblemSeverity severity, string message, UnityEngine.Object context)
        {
            Severity = severity;
            Message = message;
            Context = context;
        }

        public NpcProblemSeverity Severity { get; }

        public string Message { get; }

        /// <summary>The object to select, for the Console and the inspector.</summary>
        public UnityEngine.Object Context { get; }

        public override string ToString() => Severity + ": " + Message;
    }

    /// <summary>
    /// What the inspector and the check of a scene know about an <see cref="NpcBrain"/>: the NPC of Loreman it is, its parameters, the markers it needs and what is behind them, the actions its brain
    /// uses and whether the game has a class for each. It decides; <see cref="NpcBrainEditor"/> only draws it.
    /// </summary>
    internal sealed class NpcBrainInspection
    {
        public bool HasCatalogs;
        public bool IsPicked;
        public NpcFound Found;
        public readonly List<NpcParamRow> Params = new List<NpcParamRow>();
        public readonly List<NpcMarkerRow> Markers = new List<NpcMarkerRow>();

        /// <summary>The declared actions and queries the brain uses, with the class the game has for each.</summary>
        public readonly List<NpcBindRow> Classes = new List<NpcBindRow>();

        public bool UsesMoveTo;
        public bool HasMovement;
        public readonly List<NpcProblem> Problems = new List<NpcProblem>();

        public bool IsMissing => HasCatalogs && IsPicked && Found == null;

        /// <param name="sceneMarkers">The ids of the <see cref="NpcMarker"/>s of the scene.</param>
        public static NpcBrainInspection Of(NpcBrain brain, INpcLookup lookup, ICollection<Guid> sceneMarkers)
        {
            var result = new NpcBrainInspection { HasCatalogs = lookup.HasCatalogs, IsPicked = brain.Npc.IsSet };
            result.HasMovement = brain.GetComponentInChildren<IMovement>() != null;
            if (!result.IsPicked || !lookup.TryFind(brain.Npc.Guid, out var found)) return result;
            result.Found = found;

            var program = found.Npc.Program;
            var overridden = new Dictionary<long, NpcValue>();
            for (var i = 0; i < brain.Parameters.Count; i++)
            {
                var item = brain.Parameters[i];
                if (item != null && item.TryGetValue(out var value)) overridden[item.Key] = value;
            }

            // parameters
            for (var i = 0; i < program.VariableCount; i++)
            {
                var variable = program.Variable(i);
                if (variable.Scope != NpcScope.Param) continue;
                var row = new NpcParamRow { Variable = variable, Given = variable.Default };
                foreach (var setting in found.Npc.Values)
                    if (setting.Key == variable.Key) row.Given = setting.Value;
                for (var o = 0; o < brain.Parameters.Count; o++)
                {
                    if (brain.Parameters[o] == null || brain.Parameters[o].Key != variable.Key) continue;
                    row.Override = brain.Parameters[o];
                    row.OverrideIndex = o;
                }
                result.Params.Add(row);
            }

            // markers
            var needed = found.Npc.FindMarkers(overridden);
            var seen = new HashSet<Guid>();
            foreach (var id in needed)
            {
                if (!seen.Add(id)) continue;
                result.Markers.Add(MarkerRow(brain, lookup, sceneMarkers, id, false));
            }
            for (var i = 0; i < brain.Markers.Count; i++)
            {
                var id = brain.Markers[i].Marker.Guid;
                if (id == Guid.Empty || !seen.Add(id)) continue;
                result.Markers.Add(MarkerRow(brain, lookup, sceneMarkers, id, true));
            }

            // the classes of the game
            var report = lookup.BindReport(found);
            foreach (var type in program.ActionTypes)
            {
                if (found.Data.FindAction(type.Id) == null) continue; // a built-in action needs no class
                var row = report.Rows.FirstOrDefault(r => !r.IsQuery && r.Declaration == type.Id);
                if (row != null) result.Classes.Add(row);
            }
            foreach (var type in program.QueryTypes)
            {
                var row = report.Rows.FirstOrDefault(r => r.IsQuery && r.Declaration == type.Id);
                if (row != null) result.Classes.Add(row);
            }
            foreach (var type in program.ActionTypes)
                if (type.Id == NpcBuiltins.MoveTo.Id) result.UsesMoveTo = true;

            result.FindProblems(brain, lookup);
            return result;
        }

        private static NpcMarkerRow MarkerRow(NpcBrain brain, INpcLookup lookup, ICollection<Guid> sceneMarkers, Guid id, bool unused)
        {
            var row = new NpcMarkerRow { Id = id, Unused = unused };
            row.Undeclared = !lookup.TryFindMarker(id, out var name);
            row.Name = row.Undeclared ? id.ToString("D") : name;
            for (var i = 0; i < brain.Markers.Count; i++)
            {
                if (brain.Markers[i].Marker.Guid != id) continue;
                row.BindingIndex = i;
                break;
            }
            if (row.BindingIndex >= 0 && brain.Markers[row.BindingIndex].Target != null) row.Status = NpcMarkerStatus.Bound;
            else if (sceneMarkers.Contains(id)) row.Status = NpcMarkerStatus.InScene;
            else row.Status = row.BindingIndex >= 0 ? NpcMarkerStatus.EmptyBinding : NpcMarkerStatus.Missing;
            return row;
        }

        public static string StatusText(NpcMarkerStatus status)
        {
            switch (status)
            {
                case NpcMarkerStatus.Bound: return "bound";
                case NpcMarkerStatus.InScene: return "an NPC Marker of the scene";
                case NpcMarkerStatus.EmptyBinding: return "no object";
                default: return "nothing in the scene";
            }
        }

        private void FindProblems(NpcBrain brain, INpcLookup lookup)
        {
            var who = "NPC Brain of " + brain.name;
            foreach (var row in Markers)
            {
                if (row.Unused)
                {
                    if (row.BindingIndex >= 0 && brain.Markers[row.BindingIndex].Target != null)
                        Problems.Add(new NpcProblem(NpcProblemSeverity.Info, who + ": the marker " + row.Name + " is bound, and the brain of the NPC does not use it.", brain));
                    continue;
                }
                if (row.Status == NpcMarkerStatus.Missing || row.Status == NpcMarkerStatus.EmptyBinding)
                    Problems.Add(new NpcProblem(NpcProblemSeverity.Warning, who + ": the marker " + row.Name + " has no object (bind one on the NPC, or add an NPC Marker with it to the scene): " +
                                                                            "a state that goes there fails.", brain));
                else if (row.Undeclared)
                    Problems.Add(new NpcProblem(NpcProblemSeverity.Warning, who + ": the marker " + row.Id.ToString("D") + " is not declared in the project any more.", brain));
            }
            foreach (var row in Classes)
            {
                if (row.Works) continue;
                Problems.Add(new NpcProblem(NpcProblemSeverity.Error, who + ": " + (row.IsQuery ? "the query " : "the action ") + row.Name + " has no class that fits (" + NpcBindingTable.StatusText(row.Status) +
                                                                      "). " + (row.IsQuery ? "A condition that asks it is false." : "The states that use it fail.") + " Generate the code (Tools → Loreman → NPC).", brain));
            }
            if (UsesMoveTo && !HasMovement && !brain.IsSpawned)
                Problems.Add(new NpcProblem(NpcProblemSeverity.Warning, who + ": the brain moves the NPC (MoveTo) and there is no IMovement on the object or below it (add Transform Movement): the states that move fail.", brain));

            var program = Found.Npc.Program;
            foreach (var item in brain.Parameters)
            {
                if (item == null) continue;
                var index = program.FindVariable(item.Key);
                if (index < 0)
                    Problems.Add(new NpcProblem(NpcProblemSeverity.Warning, who + ": the parameter " + item.Name + " is overridden and the brain has no such parameter now. The override is ignored.", brain));
                else if (program.Variable(index).Type != item.Type)
                    Problems.Add(new NpcProblem(NpcProblemSeverity.Warning, who + ": the parameter " + item.Name + " is overridden as a " + item.Type + " and is a " + program.Variable(index).Type + " now. The override is ignored.", brain));
                else if (!item.TryGetValue(out _))
                    Problems.Add(new NpcProblem(NpcProblemSeverity.Warning, who + ": the override of " + item.Name + " has no value that can be used. It is ignored.", brain));
            }
            if (Found.Npc.IsTemplate)
                Problems.Add(new NpcProblem(NpcProblemSeverity.Info, who + ": " + brain.Npc + " is a template in Loreman (a profile to inherit from); it is usually not put in a scene.", brain));
        }
    }

    /// <summary>The check of a scene: every NPC Brain and NPC Marker in it, and what is wrong.</summary>
    public static class NpcSceneValidator
    {
        /// <summary>The problems of the objects of the scene (including inactive ones) in the loaded scenes.</summary>
        public static List<NpcProblem> ValidateOpenScenes() =>
            Validate(UnityEngine.Object.FindObjectsByType<NpcBrain>(FindObjectsInactive.Include, FindObjectsSortMode.None),
                UnityEngine.Object.FindObjectsByType<NpcMarker>(FindObjectsInactive.Include, FindObjectsSortMode.None));

        public static List<NpcProblem> Validate(IReadOnlyList<NpcBrain> brains, IReadOnlyList<NpcMarker> markers) => Validate(brains, markers, new ProjectNpcLookup());

        internal static List<NpcProblem> Validate(IReadOnlyList<NpcBrain> brains, IReadOnlyList<NpcMarker> markers, INpcLookup lookup)
        {
            var problems = new List<NpcProblem>();
            var sceneMarkers = new HashSet<Guid>();
            foreach (var marker in markers)
                if (marker != null && marker.Id != Guid.Empty) sceneMarkers.Add(marker.Id);

            var ids = new Dictionary<string, NpcBrain>();
            foreach (var brain in brains)
            {
                if (brain == null) continue;
                var who = "NPC Brain of " + brain.name;
                if (!brain.Npc.IsSet)
                {
                    problems.Add(new NpcProblem(NpcProblemSeverity.Warning, who + ": no NPC is picked, so nothing is spawned.", brain));
                    continue;
                }
                var inspection = NpcBrainInspection.Of(brain, lookup, sceneMarkers);
                if (!inspection.HasCatalogs)
                    problems.Add(new NpcProblem(NpcProblemSeverity.Warning, who + ": no NPCs are imported in this project (add a .lorebuild with NPCs and sync it: Tools → Loreman → Window).", brain));
                else if (inspection.IsMissing)
                    problems.Add(new NpcProblem(NpcProblemSeverity.Error, who + ": the NPC " + brain.Npc + " is not in the project (deleted in Loreman, left out of the build as a draft, or the build is not synced).", brain));
                else problems.AddRange(inspection.Problems);

                if (string.IsNullOrEmpty(brain.InstanceId))
                    problems.Add(new NpcProblem(NpcProblemSeverity.Info, who + ": has no instance id, so a saved game cannot find it again (select the object once in the editor: it makes one).", brain));
                else if (ids.TryGetValue(brain.InstanceId, out var first))
                    problems.Add(new NpcProblem(NpcProblemSeverity.Error, who + ": has the same instance id as " + first.name + "; one of them gets another one in the game, and a saved game mixes them up.", brain));
                else ids[brain.InstanceId] = brain;
            }

            foreach (var marker in markers)
            {
                if (marker == null) continue;
                var who = "NPC Marker " + marker.name;
                if (marker.Id == Guid.Empty) problems.Add(new NpcProblem(NpcProblemSeverity.Warning, who + ": no marker is picked, so no NPC can go here.", marker));
                else if (lookup.HasCatalogs && !lookup.TryFindMarker(marker.Id, out _))
                    problems.Add(new NpcProblem(NpcProblemSeverity.Warning, who + ": the marker " + marker.Id.ToString("D") + " is not declared in the project (deleted in Loreman?).", marker));
            }
            return problems;
        }
    }
}
