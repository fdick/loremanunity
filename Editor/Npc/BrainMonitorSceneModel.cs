using System;
using System.Collections.Generic;
using System.Linq;
using Loreman.Npc;
using UnityEngine;

namespace Loreman.Dialogues.Editor
{
    /// <summary>An NPC Brain or NPC Marker of the open scenes, with what is wrong with it.</summary>
    internal sealed class BrainMonitorSceneRow
    {
        public Component Component { get; set; }

        public string Name { get; set; }

        /// <summary>Where it is in the hierarchy: “Town/Guards/Guard”.</summary>
        public string Path { get; set; }

        public bool IsBrain { get; set; }

        public NpcProblemSeverity Worst { get; set; }

        public List<NpcProblem> Problems { get; set; }
    }

    /// <summary>
    /// What the Brain Monitor shows outside Play Mode: the NPC Brains (and the NPC Markers) of the open scenes that have something wrong, from the check of the scene
    /// (<see cref="NpcSceneValidator"/>: no NPC picked, an NPC that is not in the project, a marker with no object, an action with no class, ...). It draws nothing. The scan is the caller's to
    /// time (the window looks again a moment after the scene changes), because it reads the imported catalogs.
    /// </summary>
    internal sealed class BrainMonitorSceneModel
    {
        private readonly Func<List<NpcProblem>> _validate;
        private readonly Func<IReadOnlyList<NpcBrain>> _brains;
        private List<BrainMonitorSceneRow> _rows = new List<BrainMonitorSceneRow>();
        private bool _stale = true;

        /// <param name="validate">The check of the scene; null: <see cref="NpcSceneValidator.ValidateOpenScenes"/>.</param>
        /// <param name="brains">The NPC Brains of the open scenes; null: all of them, inactive too.</param>
        public BrainMonitorSceneModel(Func<List<NpcProblem>> validate = null, Func<IReadOnlyList<NpcBrain>> brains = null)
        {
            _validate = validate ?? NpcSceneValidator.ValidateOpenScenes;
            _brains = brains ?? (() => UnityEngine.Object.FindObjectsByType<NpcBrain>(FindObjectsInactive.Include, FindObjectsSortMode.None));
        }

        /// <summary>Lists the NPC Brains that have no problem too.</summary>
        public bool ShowAll { get; set; }

        public string Search { get; set; } = string.Empty;

        public bool IsCurrent => !_stale;

        /// <summary>How many NPC Brains the open scenes have.</summary>
        public int BrainCount { get; private set; }

        /// <summary>How many problems the check found (of brains and markers).</summary>
        public int ProblemCount { get; private set; }

        public void Invalidate() => _stale = true;

        /// <summary>Looks through the open scenes again.</summary>
        public void Rescan()
        {
            _stale = false;
            var problems = _validate();
            ProblemCount = problems.Count;
            var byObject = new Dictionary<UnityEngine.Object, List<NpcProblem>>();
            foreach (var problem in problems)
            {
                if (problem.Context == null) continue;
                if (!byObject.TryGetValue(problem.Context, out var list)) byObject[problem.Context] = list = new List<NpcProblem>();
                list.Add(problem);
            }

            var rows = new List<BrainMonitorSceneRow>();
            var brains = _brains();
            BrainCount = 0;
            foreach (var brain in brains)
            {
                if (brain == null) continue;
                BrainCount++;
                byObject.TryGetValue(brain, out var list);
                if (list == null && !ShowAll) continue;
                rows.Add(Row(brain, true, list));
            }
            foreach (var pair in byObject)
                if (pair.Key is Component component && component != null && !(component is NpcBrain)) rows.Add(Row(component, false, pair.Value));

            _rows = rows.OrderByDescending(r => r.Worst).ThenBy(r => r.IsBrain ? 0 : 1).ThenBy(r => r.Path, StringComparer.OrdinalIgnoreCase).ToList();
        }

        private static BrainMonitorSceneRow Row(Component component, bool isBrain, List<NpcProblem> problems)
        {
            problems = problems ?? new List<NpcProblem>();
            return new BrainMonitorSceneRow
            {
                Component = component, Name = component.name, Path = PathOf(component.transform), IsBrain = isBrain, Problems = problems,
                Worst = problems.Count == 0 ? NpcProblemSeverity.Info : problems.Max(p => p.Severity),
            };
        }

        /// <summary>The rows that pass the search, the worst first.</summary>
        public List<BrainMonitorSceneRow> Rows()
        {
            var words = (Search ?? string.Empty).Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            return _rows.Where(r => r.Component != null && words.All(w => r.Path.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0 || r.Problems.Any(p => p.Message.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0))).ToList();
        }

        public static string PathOf(Transform transform)
        {
            var path = transform.name;
            for (var parent = transform.parent; parent != null; parent = parent.parent) path = parent.name + "/" + path;
            return path;
        }
    }
}
