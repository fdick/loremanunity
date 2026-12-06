using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Loreman.Npc;

namespace Loreman.Dialogues.Editor
{
    public sealed class NpcCodegenOptions
    {
        /// <summary>The namespace of everything generated (empty: none).</summary>
        public string Namespace = "Loreman.Npc.Game";

        /// <summary>Follow the renames made in Loreman: the C# names are made from the present names again (the classes of the game that stand on the old names stop compiling, which says what to rename).</summary>
        public bool ApplyRenames;

        /// <summary>
        /// The ids of the build are not the ids the code was made for (the project was copied, which gives everything a new id): declarations that the code knows by name and shape are taken over,
        /// with their pinned names.
        /// </summary>
        public bool Rebind;

        /// <summary>Remove what a deleted declaration left: the base classes that are obsolete, and the classes of the game that stand on them when nobody changed them.</summary>
        public bool CleanUp;
    }

    /// <summary>What the generator may ask of the folder of the code: the text of a file (null when there is none), the files of a folder, whether a class exists somewhere in the project.</summary>
    public interface ICodegenFiles
    {
        /// <summary>The text of the file at a path relative to the folder of the code, or null.</summary>
        string Read(string path);

        /// <summary>The files directly in a folder (paths relative to the folder of the code).</summary>
        IReadOnlyList<string> List(string folder);

        /// <summary>A class with this full name exists in the project (the game may have moved the file that made it).</summary>
        bool TypeExists(string fullName);
    }

    /// <summary>The folder as a dictionary: for a dry run and for tests.</summary>
    public sealed class MemoryCodegenFiles : ICodegenFiles
    {
        public readonly Dictionary<string, string> Files = new Dictionary<string, string>(StringComparer.Ordinal);
        public readonly HashSet<string> Types = new HashSet<string>(StringComparer.Ordinal);

        public string Read(string path) => Files.TryGetValue(path, out var text) ? text : null;

        public IReadOnlyList<string> List(string folder) =>
            Files.Keys.Where(p => p.StartsWith(folder + "/", StringComparison.Ordinal) && p.IndexOf('/', folder.Length + 1) < 0).OrderBy(p => p, StringComparer.Ordinal).ToList();

        public bool TypeExists(string fullName) => Types.Contains(fullName);

        /// <summary>Writes what a plan says (the files that are created or overwritten, the ones that go).</summary>
        public void Apply(CodegenPlan plan)
        {
            foreach (var file in plan.Files)
            {
                if (file.Op == CodegenOp.Create || file.Op == CodegenOp.Overwrite) Files[file.Path] = file.Content;
                else if (file.Op == CodegenOp.Delete) Files.Remove(file.Path);
            }
        }
    }

    public enum CodegenKind : byte
    {
        /// <summary>Written again every time.</summary>
        Generated = 0,

        /// <summary>A class for the game, made once and never touched again.</summary>
        Yours = 1,

        /// <summary><c>codegen.json</c>.</summary>
        State = 2,
    }

    public enum CodegenOp : byte
    {
        Create = 0,
        Overwrite = 1,
        Unchanged = 2,

        /// <summary>A file of ours that nothing needs any more.</summary>
        Delete = 3,

        /// <summary>A class of the game that is there already: it is not touched.</summary>
        Kept = 4,
    }

    public sealed class PlannedFile
    {
        public PlannedFile(string path, CodegenKind kind, CodegenOp op, string content)
        {
            Path = path;
            Kind = kind;
            Op = op;
            Content = content;
        }

        /// <summary>Relative to the folder of the code.</summary>
        public string Path { get; }

        public CodegenKind Kind { get; }

        public CodegenOp Op { get; }

        /// <summary>What the file is to hold (null for <see cref="CodegenOp.Delete"/> and <see cref="CodegenOp.Kept"/>).</summary>
        public string Content { get; }

        /// <summary>Why, when it is not obvious.</summary>
        public string Reason { get; internal set; } = string.Empty;

        public bool Writes => Op == CodegenOp.Create || Op == CodegenOp.Overwrite;

        public override string ToString() => Op + " " + Path;
    }

    /// <summary>What a generation would do: nothing has been written. The plan is a function of the build, the pinned state and the folder, so the same input gives the same plan.</summary>
    public sealed class CodegenPlan
    {
        public List<PlannedFile> Files { get; } = new List<PlannedFile>();

        /// <summary>The state to write into <c>Generated/codegen.json</c>.</summary>
        public CodegenFile State { get; internal set; }

        /// <summary>Declarations renamed in Loreman whose C# names stay as they were until <see cref="NpcCodegenOptions.ApplyRenames"/>.</summary>
        public List<string> PendingRenames { get; } = new List<string>();

        /// <summary>Deleted declarations whose base classes stay (marked obsolete) while a class of the game stands on them.</summary>
        public List<string> Obsolete { get; } = new List<string>();

        /// <summary>Things the person should know: ids taken over, files left alone.</summary>
        public List<string> Notes { get; } = new List<string>();

        /// <summary>Pins in <c>codegen.json</c> that were not usable (not a name, a name twice) and were made again.</summary>
        public List<string> Warnings { get; } = new List<string>();

        /// <summary>Why nothing can be made: a name in the build that is no C# name. A plan with errors has no files.</summary>
        public List<string> Errors { get; } = new List<string>();

        public bool HasErrors => Errors.Count > 0;

        public bool HasChanges => Files.Any(f => f.Op == CodegenOp.Create || f.Op == CodegenOp.Overwrite || f.Op == CodegenOp.Delete);

        public IEnumerable<PlannedFile> ToWrite => Files.Where(f => f.Writes);

        public IEnumerable<PlannedFile> ToDelete => Files.Where(f => f.Op == CodegenOp.Delete);

        /// <summary>One line for the Console and the confirmation dialog.</summary>
        public string Summary()
        {
            int Count(CodegenKind kind, CodegenOp op) => Files.Count(f => f.Kind == kind && f.Op == op);
            var created = Count(CodegenKind.Yours, CodegenOp.Create);
            var generated = Files.Count(f => f.Kind != CodegenKind.Yours && f.Writes);
            var deleted = Files.Count(f => f.Op == CodegenOp.Delete);
            return (generated + created + deleted == 0 ? "NPC code is up to date" : generated + " generated file(s) written, " + created + " class(es) made for you, " + deleted + " file(s) deleted")
                   + (PendingRenames.Count > 0 ? "; " + PendingRenames.Count + " rename(s) not applied" : string.Empty)
                   + (Obsolete.Count > 0 ? "; " + Obsolete.Count + " obsolete" : string.Empty) + ".";
        }
    }

    /// <summary>
    /// Turns the declarations of a build (<see cref="NpcBuildData"/>) into C#: a base class for each action and query (the parameters as typed properties), a struct for each event,
    /// typed keys for markers and variables, and the table that says which class does which action. Docs/NPC.ru.md §3 has the rules; here they are in code.
    /// <para>
    /// Everything is a function of the build, the memory of the last run (<see cref="CodegenFile"/>) and the folder, and nothing is written here (<see cref="Plan"/> is the dry run).
    /// Files in <c>Generated/</c> are always made again; <c>Actions/</c> and <c>Queries/</c> get a class once and are never touched.
    /// </para>
    /// </summary>
    public static class NpcCodeGenerator
    {
        public const string GeneratedFolder = "Generated";
        public const string ActionsFolder = "Actions";
        public const string QueriesFolder = "Queries";
        public const string StateFile = GeneratedFolder + "/codegen.json";

        public static CodegenPlan Plan(NpcBuildData data, string projectId, string projectName, CodegenFile previous, ICodegenFiles files, NpcCodegenOptions options)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            if (files == null) throw new ArgumentNullException(nameof(files));
            options = options ?? new NpcCodegenOptions();
            var ns = (options.Namespace ?? string.Empty).Trim();
            var plan = new CodegenPlan();
            var state = previous?.Clone() ?? new CodegenFile();
            if (!string.IsNullOrEmpty(state.projectId) && !string.IsNullOrEmpty(projectId) && state.projectId != projectId)
                plan.Notes.Add("The code was made for the project “" + state.projectName + "” (" + state.projectId + "), and this build is of “" + projectName + "”. Names pinned to ids that the build does not have are treated as deleted declarations"
                               + (options.Rebind ? "." : "; use Rebind ids if this project is a copy."));
            state.projectId = projectId ?? string.Empty;
            state.projectName = projectName ?? string.Empty;

            ValidateNames(data, plan);
            if (plan.HasErrors) return plan;
            CleanPins(state, plan);

            if (options.Rebind) Rebind(state, data, plan, files, ns);

            SyncActions(state, data, plan, files, ns, options);
            SyncQueries(state, data, plan, files, ns, options);
            SyncEvents(state, data, plan, options);
            SyncMarkers(state, data, plan, options);
            SyncVariables(state, data, plan, options);

            var planned = new HashSet<string>(StringComparer.Ordinal);

            void Generated(string path, string content)
            {
                planned.Add(path);
                var current = files.Read(path);
                var op = current == null ? CodegenOp.Create : string.Equals(Normalize(current), Normalize(content), StringComparison.Ordinal) ? CodegenOp.Unchanged : CodegenOp.Overwrite;
                plan.Files.Add(new PlannedFile(path, path == StateFile ? CodegenKind.State : CodegenKind.Generated, op, content));
            }

            foreach (var a in state.actions) Generated(GeneratedFolder + "/" + a.stem + "ActionBase.g.cs", CodegenWriter.ActionBase(a, ns));
            var eventTypes = data.Events.ToDictionary(e => e.Id.ToString("D"));
            Generated(GeneratedFolder + "/NpcEvents.g.cs", CodegenWriter.Events(state.events.OrderBy(e => e.stem, StringComparer.Ordinal).ToList(), eventTypes, ns));
            Generated(GeneratedFolder + "/NpcQueries.g.cs", CodegenWriter.Queries(state.queries.OrderBy(q => q.stem, StringComparer.Ordinal).ToList(), ns));
            Generated(GeneratedFolder + "/NpcMemory.g.cs", CodegenWriter.Memory(state, ns));
            Generated(GeneratedFolder + "/NpcActionRegistry.g.cs", CodegenWriter.Registry(state, ns));

            // the classes for the game: made once, for what has none
            foreach (var a in state.actions.Where(a => !a.obsolete))
            {
                var path = ActionsFolder + "/" + a.stem + "Action.cs";
                Yours(plan, files, path, ns.Length > 0 ? ns + "." + a.stem + "Action" : a.stem + "Action", () => CodegenWriter.ActionStub(a, ns), content => a.stub = CodegenNames.Fingerprint(content));
            }
            foreach (var q in state.queries.Where(q => !q.obsolete))
            {
                var path = QueriesFolder + "/" + q.stem + "Query.cs";
                Yours(plan, files, path, ns.Length > 0 ? ns + "." + q.stem + "Query" : q.stem + "Query", () => CodegenWriter.QueryStub(q, ns), content => q.stub = CodegenNames.Fingerprint(content));
            }

            // the memory of the generator is written last: the fingerprints of the new classes are in it
            plan.State = state;
            Generated(StateFile, CodegenJson.Write(state));

            // what was generated before and nothing needs now (a renamed or deleted declaration)
            foreach (var path in files.List(GeneratedFolder))
                if (path.EndsWith(".g.cs", StringComparison.Ordinal) && !planned.Contains(path))
                    plan.Files.Add(new PlannedFile(path, CodegenKind.Generated, CodegenOp.Delete, null) { Reason = "nothing is generated into it any more" });

            plan.Files.Sort((x, y) => string.CompareOrdinal(x.Path, y.Path));
            return plan;
        }

        private static string Normalize(string text) => text.Replace("\r\n", "\n");

        /// <summary>A class of the game: made when the project has none, left alone when it has one.</summary>
        private static void Yours(CodegenPlan plan, ICodegenFiles files, string path, string fullName, Func<string> stub, Action<string> remember)
        {
            if (files.Read(path) != null)
            {
                plan.Files.Add(new PlannedFile(path, CodegenKind.Yours, CodegenOp.Kept, null));
            }
            else if (files.TypeExists(fullName))
            {
                plan.Files.Add(new PlannedFile(path, CodegenKind.Yours, CodegenOp.Kept, null) { Reason = "the class " + fullName + " is in another file" });
            }
            else
            {
                var content = stub();
                remember(content);
                plan.Files.Add(new PlannedFile(path, CodegenKind.Yours, CodegenOp.Create, content));
            }
        }

        // ── names that stay ──

        /// <summary>Names for the items in the order given: a pinned one is kept (unless the renames are to be applied), a new one is made from the name in Loreman, and no two are the same.</summary>
        private static string[] Names(IReadOnlyList<string> pinned, IReadOnlyList<string> wanted, ISet<string> taken, bool applyRenames)
        {
            var result = new string[wanted.Count];
            if (!applyRenames)
                for (var i = 0; i < result.Length; i++)
                    if (!string.IsNullOrEmpty(pinned[i]) && taken.Add(pinned[i])) result[i] = pinned[i];
            for (var i = 0; i < result.Length; i++)
                if (result[i] == null) result[i] = CodegenNames.Unique(wanted[i], taken);
            return result;
        }

        private static HashSet<string> Members(string own) => new HashSet<string>(CodegenNames.ReservedMembers, StringComparer.Ordinal) { own };

        private static string Id(Guid id) => id.ToString("D");

        /// <summary>The parameters of a declaration as the state pins them: those that were there keep their names, the new ones get theirs, the ones that are gone are forgotten.</summary>
        private static List<CodegenParam> SyncParams(IReadOnlyList<NpcParam> declared, List<CodegenParam> before, string owner, string what, CodegenPlan plan, bool applyRenames)
        {
            var pinned = new List<string>();
            var wanted = new List<string>();
            foreach (var p in declared)
            {
                var old = before.FirstOrDefault(b => b.id == Id(p.Id) && p.Id != Guid.Empty);
                pinned.Add(old?.member);
                wanted.Add(CodegenNames.Member(p.Name));
            }
            var members = Names(pinned, wanted, Members(owner), applyRenames);
            var result = new List<CodegenParam>();
            for (var i = 0; i < declared.Count; i++)
            {
                if (!applyRenames && !string.IsNullOrEmpty(pinned[i]) && members[i] == pinned[i] && pinned[i] != wanted[i])
                    plan.PendingRenames.Add(what + " " + owner + ": the parameter “" + declared[i].Name + "” keeps the C# name " + members[i]);
                result.Add(new CodegenParam { id = Id(declared[i].Id), name = declared[i].Name, member = members[i], type = (int)declared[i].Type });
            }
            return result;
        }

        // ── actions ──

        private static void SyncActions(CodegenFile state, NpcBuildData data, CodegenPlan plan, ICodegenFiles files, string ns, NpcCodegenOptions options)
        {
            var declared = data.Actions.OrderBy(a => a.Name, StringComparer.Ordinal).ThenBy(a => a.Id).ToList();
            var known = declared.Select(a => Id(a.Id)).ToHashSet(StringComparer.Ordinal);
            var before = state.actions;
            var stems = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Npc" }; // (NpcAction is the base of every action)
            var result = new List<CodegenAction>();

            // a declaration that is gone: its classes stay while the game stands on them
            foreach (var old in before.Where(e => !known.Contains(e.id)).OrderBy(e => e.stem, StringComparer.Ordinal))
            {
                var userPath = ActionsFolder + "/" + old.stem + "Action.cs";
                var fullName = ns.Length > 0 ? ns + "." + old.stem + "Action" : old.stem + "Action";
                var text = files.Read(userPath);
                var stands = text != null || files.TypeExists(fullName);
                if (!stands) continue; // nothing of the game stands on it: it goes
                if (options.CleanUp)
                {
                    if (text != null && !string.IsNullOrEmpty(old.stub) && CodegenNames.Fingerprint(text) == old.stub)
                    {
                        plan.Files.Add(new PlannedFile(userPath, CodegenKind.Yours, CodegenOp.Delete, null) { Reason = "the action " + old.name + " is deleted and nobody changed this class" });
                        continue;
                    }
                    plan.Notes.Add("Clean up keeps " + old.stem + "ActionBase: " + (text == null ? fullName + " is not at " + userPath : userPath + " was changed by you") + ". Delete or rewrite it, then clean up again.");
                }
                old.obsolete = true;
                stems.Add(old.stem);
                result.Add(old);
                plan.Obsolete.Add("action " + old.name + " (" + old.stem + "Action)");
            }

            // the stems that stay are taken first, so a new declaration cannot be given one of them
            var matched = new List<(NpcActionType Type, CodegenAction Old)>();
            foreach (var a in declared) matched.Add((a, before.FirstOrDefault(e => e.id == Id(a.Id))));
            if (!options.ApplyRenames)
                foreach (var m in matched.Where(m => m.Old != null)) stems.Add(m.Old.stem);

            foreach (var (type, old) in matched)
            {
                var entry = old ?? new CodegenAction { id = Id(type.Id) };
                var wantedStem = CodegenNames.Stem(type.Name, "Action");
                if (old == null || options.ApplyRenames || string.IsNullOrEmpty(old.stem)) entry.stem = CodegenNames.Unique(wantedStem, stems);
                else if (old.stem != wantedStem) plan.PendingRenames.Add("action " + old.name + " → " + type.Name + ": the C# names stay " + old.stem + "Action");
                entry.name = type.Name;
                entry.signature = type.Signature;
                entry.shape = NpcShape.Of(type);
                entry.obsolete = false;
                entry.parameters = SyncParams(type.Params, entry.parameters, entry.stem + "ActionBase", "action", plan, options.ApplyRenames);

                var pinned = new List<string>();
                var wanted = new List<string>();
                for (var i = 0; i < type.Outcomes.Count; i++)
                {
                    var outcomeId = i < type.OutcomeIds.Count ? Id(type.OutcomeIds[i]) : string.Empty;
                    pinned.Add(entry.outcomes.FirstOrDefault(o => o.id == outcomeId && outcomeId.Length > 0)?.member);
                    wanted.Add(CodegenNames.Member(type.Outcomes[i]));
                }
                var members = Names(pinned, wanted, new HashSet<string>(StringComparer.Ordinal), options.ApplyRenames);
                entry.outcomes = new List<CodegenOutcome>();
                for (var i = 0; i < members.Length; i++)
                {
                    if (!options.ApplyRenames && !string.IsNullOrEmpty(pinned[i]) && members[i] == pinned[i] && pinned[i] != wanted[i])
                        plan.PendingRenames.Add("action " + entry.stem + "ActionBase: the outcome “" + type.Outcomes[i] + "” keeps the C# name " + members[i]);
                    entry.outcomes.Add(new CodegenOutcome { id = i < type.OutcomeIds.Count ? Id(type.OutcomeIds[i]) : string.Empty, name = type.Outcomes[i], member = members[i] });
                }
                result.Add(entry);
            }
            state.actions = result.OrderBy(e => e.stem, StringComparer.Ordinal).ToList();
        }

        // ── queries ──

        private static void SyncQueries(CodegenFile state, NpcBuildData data, CodegenPlan plan, ICodegenFiles files, string ns, NpcCodegenOptions options)
        {
            var declared = data.Queries.OrderBy(q => q.Name, StringComparer.Ordinal).ThenBy(q => q.Id).ToList();
            var known = declared.Select(q => Id(q.Id)).ToHashSet(StringComparer.Ordinal);
            var before = state.queries;
            var stems = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Npc" };
            var result = new List<CodegenQuery>();

            foreach (var old in before.Where(e => !known.Contains(e.id)).OrderBy(e => e.stem, StringComparer.Ordinal))
            {
                var userPath = QueriesFolder + "/" + old.stem + "Query.cs";
                var fullName = ns.Length > 0 ? ns + "." + old.stem + "Query" : old.stem + "Query";
                var text = files.Read(userPath);
                if (text == null && !files.TypeExists(fullName)) continue;
                if (options.CleanUp)
                {
                    if (text != null && !string.IsNullOrEmpty(old.stub) && CodegenNames.Fingerprint(text) == old.stub)
                    {
                        plan.Files.Add(new PlannedFile(userPath, CodegenKind.Yours, CodegenOp.Delete, null) { Reason = "the query " + old.name + " is deleted and nobody changed this class" });
                        continue;
                    }
                    plan.Notes.Add("Clean up keeps " + old.stem + "QueryBase: " + (text == null ? fullName + " is not at " + userPath : userPath + " was changed by you") + ". Delete or rewrite it, then clean up again.");
                }
                old.obsolete = true;
                stems.Add(old.stem);
                result.Add(old);
                plan.Obsolete.Add("query " + old.name + " (" + old.stem + "Query)");
            }

            var matched = new List<(NpcQueryType Type, CodegenQuery Old)>();
            foreach (var q in declared) matched.Add((q, before.FirstOrDefault(e => e.id == Id(q.Id))));
            if (!options.ApplyRenames)
                foreach (var m in matched.Where(m => m.Old != null)) stems.Add(m.Old.stem);

            foreach (var (type, old) in matched)
            {
                var entry = old ?? new CodegenQuery { id = Id(type.Id) };
                var wantedStem = CodegenNames.Stem(type.Name, "Query");
                if (old == null || options.ApplyRenames || string.IsNullOrEmpty(old.stem)) entry.stem = CodegenNames.Unique(wantedStem, stems);
                else if (old.stem != wantedStem) plan.PendingRenames.Add("query " + old.name + " → " + type.Name + ": the C# names stay " + old.stem + "Query");
                entry.name = type.Name;
                entry.signature = type.Signature;
                entry.shape = NpcShape.Of(type);
                entry.obsolete = false;
                entry.result = (int)type.Result;
                entry.parameters = SyncParams(type.Params, entry.parameters, entry.stem + "QueryBase", "query", plan, options.ApplyRenames);
                result.Add(entry);
            }
            state.queries = result.OrderBy(e => e.stem, StringComparer.Ordinal).ToList();
        }

        // ── events ──

        private static void SyncEvents(CodegenFile state, NpcBuildData data, CodegenPlan plan, NpcCodegenOptions options)
        {
            var declared = data.Events.OrderBy(e => e.Name, StringComparer.Ordinal).ThenBy(e => e.Id).ToList();
            var before = state.events;
            var stems = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Npc" }; // (NpcEvent is the class of an event made in code)
            var matched = new List<(NpcEventType Type, CodegenEvent Old)>();
            foreach (var e in declared) matched.Add((e, before.FirstOrDefault(x => x.id == Id(e.Id))));
            if (!options.ApplyRenames)
                foreach (var m in matched.Where(m => m.Old != null)) stems.Add(m.Old.stem);

            var result = new List<CodegenEvent>();
            foreach (var (type, old) in matched)
            {
                var entry = old ?? new CodegenEvent { id = Id(type.Id) };
                var wantedStem = CodegenNames.Stem(type.Name, "Event");
                if (old == null || options.ApplyRenames || string.IsNullOrEmpty(old.stem)) entry.stem = CodegenNames.Unique(wantedStem, stems);
                else if (old.stem != wantedStem) plan.PendingRenames.Add("event " + old.name + " → " + type.Name + ": the C# name stays " + old.stem + "Event");
                entry.name = type.Name;
                entry.signature = type.Signature;
                entry.fields = SyncParams(type.Fields, entry.fields, entry.stem + "Event", "event", plan, options.ApplyRenames);
                result.Add(entry);
            }
            state.events = result.OrderBy(e => e.stem, StringComparer.Ordinal).ToList();
        }

        // ── markers and variables ──

        private static void SyncMarkers(CodegenFile state, NpcBuildData data, CodegenPlan plan, NpcCodegenOptions options)
        {
            var declared = data.Markers.OrderBy(m => m.Name, StringComparer.Ordinal).ThenBy(m => m.Id).ToList();
            var pinned = declared.Select(m => state.markers.FirstOrDefault(x => x.id == Id(m.Id))?.member).ToList();
            var members = Names(pinned, declared.Select(m => CodegenNames.Member(m.Name)).ToList(), Members("Markers"), options.ApplyRenames);
            var result = new List<CodegenMarker>();
            for (var i = 0; i < declared.Count; i++)
            {
                if (pinned[i] != null && !options.ApplyRenames && pinned[i] != CodegenNames.Member(declared[i].Name))
                    plan.PendingRenames.Add("marker " + state.markers.First(x => x.id == Id(declared[i].Id)).name + " → " + declared[i].Name + ": the C# name stays " + pinned[i]);
                result.Add(new CodegenMarker { id = Id(declared[i].Id), name = declared[i].Name, member = members[i] });
            }
            state.markers = result;
        }

        private static void SyncVariables(CodegenFile state, NpcBuildData data, CodegenPlan plan, NpcCodegenOptions options)
        {
            // what the code can reach: the world's variables, and the parameters and memory a brain declares at its own level (a local variable is private to the brain)
            var found = new Dictionary<string, (string Scope, string Name, NpcValueType Type)>(StringComparer.Ordinal);
            foreach (var s in data.Shared) found[s.Key.ToString(CultureInfo.InvariantCulture)] = ("shared", s.Name, s.Type);
            foreach (var program in data.Programs)
            {
                for (var i = 0; i < program.VariableCount; i++)
                {
                    var v = program.Variable(i);
                    if (v.Owner != 0 || (v.Scope != NpcScope.Param && v.Scope != NpcScope.Npc)) continue;
                    var key = v.Key.ToString(CultureInfo.InvariantCulture);
                    if (!found.ContainsKey(key)) found[key] = (v.Scope == NpcScope.Param ? "param" : "npc", v.Name, v.Type);
                }
            }

            var result = new List<CodegenVariable>();
            foreach (var scope in new[] { "shared", "param", "npc" })
            {
                var items = found.Where(p => p.Value.Scope == scope).OrderBy(p => p.Value.Name, StringComparer.Ordinal).ThenBy(p => p.Key, StringComparer.Ordinal).ToList();
                var pinned = items.Select(p => state.variables.FirstOrDefault(x => x.key == p.Key && x.scope == scope)?.member).ToList();
                var members = Names(pinned, items.Select(p => CodegenNames.Member(p.Value.Name)).ToList(), Members(scope == "shared" ? "Shared" : scope == "param" ? "Params" : "Vars"), options.ApplyRenames);
                for (var i = 0; i < items.Count; i++)
                {
                    if (pinned[i] != null && !options.ApplyRenames && pinned[i] != CodegenNames.Member(items[i].Value.Name))
                        plan.PendingRenames.Add("variable " + state.variables.First(x => x.key == items[i].Key).name + " → " + items[i].Value.Name + ": the C# name stays " + pinned[i]);
                    result.Add(new CodegenVariable { key = items[i].Key, scope = scope, name = items[i].Value.Name, member = members[i], type = (int)items[i].Value.Type });
                }
            }
            state.variables = result;
        }

        // ── what the build and the pins may say ──

        /// <summary>The names of the declarations have to be names in C#: the server only takes identifiers, so anything else is a damaged or forged build, and nothing is written from it.</summary>
        private static void ValidateNames(NpcBuildData data, CodegenPlan plan)
        {
            void Check(string what, string name, string owner = null)
            {
                if (!CodegenNames.IsIdentifier(name))
                    plan.Errors.Add("The " + what + " “" + CodegenNames.OneLine(name) + "”" + (owner == null ? string.Empty : " of “" + CodegenNames.OneLine(owner) + "”") + " is not a name in C# (letters, digits and _, not a keyword, not beginning with a digit). Nothing was written.");
            }
            foreach (var a in data.Actions)
            {
                Check("action", a.Name);
                foreach (var p in a.Params) Check("parameter", p.Name, a.Name);
                foreach (var o in a.Outcomes) Check("outcome", o, a.Name);
            }
            foreach (var q in data.Queries)
            {
                Check("query", q.Name);
                foreach (var p in q.Params) Check("parameter", p.Name, q.Name);
            }
            foreach (var e in data.Events)
            {
                Check("event", e.Name);
                foreach (var p in e.Fields) Check("field", p.Name, e.Name);
            }
            foreach (var m in data.Markers) Check("marker", m.Name);
            foreach (var v in data.Shared) Check("variable", v.Name);
        }

        /// <summary>Makes the pins of codegen.json fit to be names: a stem or a member that is no identifier, or that another has too, is made again from the name in Loreman (and said).</summary>
        private static void CleanPins(CodegenFile state, CodegenPlan plan)
        {
            void Repair<T>(IEnumerable<T> items, Func<T, string> get, Action<T, string> set, Func<T, string> nameOf, ISet<string> taken, Func<T, string> wanted, string what)
            {
                var bad = new List<T>();
                foreach (var item in items)
                    if (CodegenNames.IsIdentifier(get(item)) && taken.Add(get(item))) continue;
                    else bad.Add(item);
                foreach (var item in bad)
                {
                    var was = get(item);
                    var fresh = CodegenNames.Unique(wanted(item), taken);
                    set(item, fresh);
                    plan.Warnings.Add("codegen.json: the name “" + CodegenNames.OneLine(was) + "” of " + what + " “" + CodegenNames.OneLine(nameOf(item)) + "” is not usable (not a name, or used twice); it is now " + fresh + ".");
                }
            }

            Repair(state.actions, e => e.stem, (e, v) => e.stem = v, e => e.name, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Npc" }, e => CodegenNames.Stem(e.name, "Action"), "an action");
            Repair(state.queries, e => e.stem, (e, v) => e.stem = v, e => e.name, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Npc" }, e => CodegenNames.Stem(e.name, "Query"), "a query");
            Repair(state.events, e => e.stem, (e, v) => e.stem = v, e => e.name, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Npc" }, e => CodegenNames.Stem(e.name, "Event"), "an event");

            void Params(IEnumerable<CodegenParam> list, string owner, string what) =>
                Repair(list, p => p.member, (p, v) => p.member = v, p => p.name, Members(owner), p => CodegenNames.Member(p.name), what);
            foreach (var a in state.actions)
            {
                Params(a.parameters, a.stem + "ActionBase", "a parameter of " + a.name);
                Repair(a.outcomes, o => o.member, (o, v) => o.member = v, o => o.name, new HashSet<string>(StringComparer.Ordinal), o => CodegenNames.Member(o.name), "an outcome of " + a.name);
            }
            foreach (var q in state.queries) Params(q.parameters, q.stem + "QueryBase", "a parameter of " + q.name);
            foreach (var e in state.events) Params(e.fields, e.stem + "Event", "a field of " + e.name);
            Repair(state.markers, m => m.member, (m, v) => m.member = v, m => m.name, Members("Markers"), m => CodegenNames.Member(m.name), "a marker");
            foreach (var scope in new[] { "shared", "param", "npc" })
                Repair(state.variables.Where(v => v.scope == scope), v => v.member, (v, x) => v.member = x, v => v.name, Members(scope == "shared" ? "Shared" : scope == "param" ? "Params" : "Vars"), v => CodegenNames.Member(v.name), "a variable");
        }

        /// <summary>The class of the game that the generator made for an entry is still as it made it (or gone): nobody has written anything in it.</summary>
        private static bool IsFresh(string stub, string path, ICodegenFiles files)
        {
            if (string.IsNullOrEmpty(stub)) return false;
            var text = files.Read(path);
            return text == null || CodegenNames.Fingerprint(text) == stub;
        }

        private static void DropFresh<T>(List<T> list, T entry, string path, CodegenPlan plan, ICodegenFiles files)
        {
            list.Remove(entry);
            if (files.Read(path) != null) plan.Files.Add(new PlannedFile(path, CodegenKind.Yours, CodegenOp.Delete, null) { Reason = "made by an earlier run for the same declaration under its new id, and nobody wrote in it" });
        }

        // ── a copy of the project ──

        /// <summary>
        /// A project copied in Loreman has the same declarations under new ids. What the code pins to an id the build no longer has is moved to the declaration of the same name and shape
        /// (when exactly one fits), keeping the C# names; ids of the parameters follow by position.
        /// </summary>
        private static void Rebind(CodegenFile state, NpcBuildData data, CodegenPlan plan, ICodegenFiles files, string ns)
        {
            var actionIds = data.Actions.Select(a => Id(a.Id)).ToHashSet(StringComparer.Ordinal);
            // a declaration that has an entry already may still be taken over, when that entry is one an earlier run made on its own and nobody has written the class of yet
            var free = data.Actions.Where(a => { var e = state.actions.FirstOrDefault(x => x.id == Id(a.Id)); return e == null || IsFresh(e.stub, ActionsFolder + "/" + e.stem + "Action.cs", files); }).ToList();
            foreach (var old in state.actions.Where(e => !actionIds.Contains(e.id)).OrderBy(e => e.stem, StringComparer.Ordinal).ToList())
            {
                var candidates = free.Where(a => a.Name == old.name && NpcShape.Of(a) == old.shape).ToList();
                if (candidates.Count != 1) continue;
                var target = candidates[0];
                free.Remove(target);
                var made = state.actions.FirstOrDefault(x => x.id == Id(target.Id));
                if (made != null) DropFresh(state.actions, made, ActionsFolder + "/" + made.stem + "Action.cs", plan, files);
                old.id = Id(target.Id);
                for (var i = 0; i < old.parameters.Count && i < target.Params.Count; i++) old.parameters[i].id = Id(target.Params[i].Id);
                for (var i = 0; i < old.outcomes.Count && i < target.OutcomeIds.Count; i++) old.outcomes[i].id = Id(target.OutcomeIds[i]);
                plan.Notes.Add("Rebound the action " + old.name + " to the id the build has.");
            }

            var queryIds = data.Queries.Select(q => Id(q.Id)).ToHashSet(StringComparer.Ordinal);
            var freeQueries = data.Queries.Where(q => { var e = state.queries.FirstOrDefault(x => x.id == Id(q.Id)); return e == null || IsFresh(e.stub, QueriesFolder + "/" + e.stem + "Query.cs", files); }).ToList();
            foreach (var old in state.queries.Where(e => !queryIds.Contains(e.id)).OrderBy(e => e.stem, StringComparer.Ordinal).ToList())
            {
                var candidates = freeQueries.Where(q => q.Name == old.name && NpcShape.Of(q) == old.shape).ToList();
                if (candidates.Count != 1) continue;
                var target = candidates[0];
                freeQueries.Remove(target);
                var madeQuery = state.queries.FirstOrDefault(x => x.id == Id(target.Id));
                if (madeQuery != null) DropFresh(state.queries, madeQuery, QueriesFolder + "/" + madeQuery.stem + "Query.cs", plan, files);
                old.id = Id(target.Id);
                for (var i = 0; i < old.parameters.Count && i < target.Params.Count; i++) old.parameters[i].id = Id(target.Params[i].Id);
                plan.Notes.Add("Rebound the query " + old.name + " to the id the build has.");
            }

            var eventIds = data.Events.Select(e => Id(e.Id)).ToHashSet(StringComparer.Ordinal);
            var freeEvents = data.Events.Where(e => !state.events.Any(x => x.id == Id(e.Id))).ToList();
            foreach (var old in state.events.Where(e => !eventIds.Contains(e.id)).OrderBy(e => e.stem, StringComparer.Ordinal).ToList())
            {
                var shape = string.Join(",", old.fields.Select(f => (NpcValueType)f.type));
                var candidates = freeEvents.Where(e => e.Name == old.name && string.Join(",", e.Fields.Select(f => f.Type)) == shape).ToList();
                if (candidates.Count != 1) continue;
                var target = candidates[0];
                freeEvents.Remove(target);
                old.id = Id(target.Id);
                for (var i = 0; i < old.fields.Count && i < target.Fields.Count; i++) old.fields[i].id = Id(target.Fields[i].Id);
                plan.Notes.Add("Rebound the event " + old.name + " to the id the build has.");
            }

            var markerIds = data.Markers.Select(m => Id(m.Id)).ToHashSet(StringComparer.Ordinal);
            var freeMarkers = data.Markers.Where(m => !state.markers.Any(x => x.id == Id(m.Id))).ToList();
            foreach (var old in state.markers.Where(m => !markerIds.Contains(m.id)).ToList())
            {
                var candidates = freeMarkers.Where(m => m.Name == old.name).ToList();
                if (candidates.Count != 1) continue;
                freeMarkers.Remove(candidates[0]);
                old.id = Id(candidates[0].Id);
                plan.Notes.Add("Rebound the marker " + old.name + " to the id the build has.");
            }

            // variables are known by a key that is made of their ids: the same name, scope and type is the same variable
            var current = new Dictionary<string, (string Scope, string Name, NpcValueType Type)>(StringComparer.Ordinal);
            foreach (var s in data.Shared) current[s.Key.ToString(CultureInfo.InvariantCulture)] = ("shared", s.Name, s.Type);
            foreach (var program in data.Programs)
                for (var i = 0; i < program.VariableCount; i++)
                {
                    var v = program.Variable(i);
                    if (v.Owner == 0 && (v.Scope == NpcScope.Param || v.Scope == NpcScope.Npc)) current[v.Key.ToString(CultureInfo.InvariantCulture)] = (v.Scope == NpcScope.Param ? "param" : "npc", v.Name, v.Type);
                }
            var freeKeys = current.Keys.Where(k => !state.variables.Any(x => x.key == k)).ToList();
            foreach (var old in state.variables.Where(v => !current.ContainsKey(v.key)).ToList())
            {
                var candidates = freeKeys.Where(k => current[k].Scope == old.scope && current[k].Name == old.name && (int)current[k].Type == old.type).ToList();
                if (candidates.Count != 1) continue;
                freeKeys.Remove(candidates[0]);
                old.key = candidates[0];
                plan.Notes.Add("Rebound the variable " + old.name + " to the key the build has.");
            }
        }
    }
}
