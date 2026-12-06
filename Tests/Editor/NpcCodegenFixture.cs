using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Loreman.Dialogues.Editor;
using Loreman.Npc;
using UnityEditor.PackageManager;

namespace Loreman.Dialogues.Tests
{
    /// <summary>The NPCs of Tests/Fixtures/npc.lorebuild (a build Loreman wrote), and ways to change its declarations the way an author does in Loreman.</summary>
    internal static class NpcCodegenFixture
    {
        public static readonly Guid Project = new Guid("0197a000-0000-7000-8000-000000000001");
        public static readonly Guid Sleep = new Guid("0197a000-0000-7000-8000-000000000111");
        public static readonly Guid Say = new Guid("0197a000-0000-7000-8000-000000000112");
        public static readonly Guid Talk = new Guid("0197a000-0000-7000-8000-000000000113");
        public static readonly Guid IsNight = new Guid("0197a000-0000-7000-8000-000000000131");
        public static readonly Guid Alarm = new Guid("0197a000-0000-7000-8000-000000000121");

        public static string BuildPath
        {
            get
            {
                var info = PackageInfo.FindForAssembly(typeof(NpcCodegenFixture).Assembly);
                return System.IO.Path.Combine(info.resolvedPath, "Tests", "Fixtures", "npc.lorebuild");
            }
        }

        public static byte[] CatalogBytes()
        {
            using (var file = LoreBuildFile.Open(BuildPath)) return file.Read(file.Manifest.npc.catalog);
        }

        public static NpcBuildData Data() => NpcBuildReader.Read(CatalogBytes());

        public static NpcCodegenOptions Options(bool renames = false, bool rebind = false, bool cleanUp = false) =>
            new NpcCodegenOptions { Namespace = "Game", ApplyRenames = renames, Rebind = rebind, CleanUp = cleanUp };

        /// <summary>A plan, and the folder as it is after the plan was carried out; the next plan starts from the state the first one wrote.</summary>
        public static CodegenPlan Generate(NpcBuildData data, MemoryCodegenFiles files, NpcCodegenOptions options = null)
        {
            var previous = CodegenJson.Read(files.Read(NpcCodeGenerator.StateFile));
            var plan = NpcCodeGenerator.Plan(data, Project.ToString("D"), "NPC Basics", previous, files, options ?? Options());
            files.Apply(plan);
            return plan;
        }

        public static string Text(CodegenPlan plan, string path) => plan.Files.Single(f => f.Path == path).Content;

        public static PlannedFile PlanFile(CodegenPlan plan, string path) => plan.Files.Single(f => f.Path == path);

        // ── changes made in Loreman ──

        public static NpcBuildData With(
            NpcBuildData d, IEnumerable<NpcActionType> actions = null, IEnumerable<NpcQueryType> queries = null, IEnumerable<NpcEventType> events = null, IEnumerable<NpcMarkerDeclaration> markers = null,
            IEnumerable<NpcSharedDeclaration> shared = null) =>
            new NpcBuildData((actions ?? d.Actions).ToList(), (queries ?? d.Queries).ToList(), (events ?? d.Events).ToList(), (markers ?? d.Markers).ToList(), (shared ?? d.Shared).ToList(), d.Programs, d.Npcs);

        /// <summary>The action with a new name, parameters or outcomes; the id and the ids of what stays are the same.</summary>
        public static NpcActionType Changed(NpcActionType a, string name = null, IEnumerable<NpcParam> parameters = null, long? signature = null, IEnumerable<string> outcomes = null) =>
            new NpcActionType(name ?? a.Name, (parameters ?? a.Params).ToArray(), (outcomes ?? a.Outcomes).ToArray(), a.Id, signature ?? a.Signature, a.OutcomeIds.ToArray());

        public static NpcParam Renamed(NpcParam p, string name) => new NpcParam(name, p.Type, p.Default, p.Id);

        public static NpcParam Retyped(NpcParam p, NpcValueType type) => new NpcParam(p.Name, type, default, p.Id);

        public static NpcParam Added(string name, NpcValueType type) => new NpcParam(name, type, default, Guid.NewGuid());

        /// <summary>Every declaration under a new id, as a copy of the project in Loreman has it (the names and shapes are the same).</summary>
        public static NpcBuildData Copied(NpcBuildData d)
        {
            NpcParam P(NpcParam p) => new NpcParam(p.Name, p.Type, p.Default, Guid.NewGuid());
            var actions = d.Actions.Select(a => new NpcActionType(a.Name, a.Params.Select(P).ToArray(), a.Outcomes.ToArray(), Guid.NewGuid(), a.Signature + 1, a.Outcomes.Select(_ => Guid.NewGuid()).ToArray())).ToList();
            var queries = d.Queries.Select(q => new NpcQueryType(q.Name, q.Result, q.Params.Select(P).ToArray(), Guid.NewGuid(), q.Signature + 1)).ToList();
            var events = d.Events.Select(e => new NpcEventType(e.Name, e.Fields.Select(P).ToArray(), e.KeepFor, Guid.NewGuid(), e.Signature + 1)).ToList();
            var markers = d.Markers.Select(m => new NpcMarkerDeclaration(Guid.NewGuid(), m.Name)).ToList();
            return new NpcBuildData(actions, queries, events, markers, d.Shared, d.Programs, d.Npcs);
        }
    }
}
