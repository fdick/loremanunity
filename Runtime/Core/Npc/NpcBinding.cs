using System;
using System.Collections.Generic;
using System.Text;

namespace Loreman.Npc
{
    /// <summary>
    /// Marks the generated base class of an action: which declaration of Loreman it is made for (by id) and the shape of it at the time (<see cref="NpcActionType.Signature"/>).
    /// Nothing reads it at run time (<see cref="NpcActionBinding"/> holds the same numbers); it tells a person, and the tools, which declaration a class belongs to.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
    public sealed class LoremanActionAttribute : Attribute
    {
        public LoremanActionAttribute(string id, long signature = 0)
        {
            Id = id;
            Signature = signature;
        }

        public string Id { get; }

        public long Signature { get; }
    }

    /// <summary>The same for the generated base class of a query.</summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
    public sealed class LoremanQueryAttribute : Attribute
    {
        public LoremanQueryAttribute(string id, long signature = 0)
        {
            Id = id;
            Signature = signature;
        }

        public string Id { get; }

        public long Signature { get; }
    }

    /// <summary>The same for the generated struct of an event.</summary>
    [AttributeUsage(AttributeTargets.Struct, AllowMultiple = false, Inherited = false)]
    public sealed class LoremanEventAttribute : Attribute
    {
        public LoremanEventAttribute(string id, long signature = 0)
        {
            Id = id;
            Signature = signature;
        }

        public string Id { get; }

        public long Signature { get; }
    }

    /// <summary>Marks the generated table of classes (<c>NpcActionRegistry</c>), so that the editor finds it without a search through every class.</summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
    public sealed class LoremanRegistryAttribute : Attribute
    {
    }

    /// <summary>
    /// An event the game sends with its fields typed: the code generator makes a struct for each declared event (<c>world.Send(npc, new PlayerTalksEvent(player))</c>), which
    /// writes its fields in the order of the declaration. No boxing, no allocation.
    /// </summary>
    public interface INpcEvent
    {
        /// <summary>The id of the event in Loreman.</summary>
        Guid EventId { get; }

        /// <summary>Puts the fields into <paramref name="fields"/> (there is room for <see cref="NpcLimits.EventFields"/>) and says how many.</summary>
        int Write(NpcValue[] fields);
    }

    /// <summary>The shape of a declaration, as the code generator writes it into a class and as the game compares it: the types of the parameters in order, and how many outcomes.</summary>
    public static class NpcShape
    {
        public static string Of(NpcActionType action)
        {
            var text = new StringBuilder();
            Types(text, action.Params);
            return text.Append('|').Append(action.Outcomes.Count).ToString();
        }

        public static string Of(NpcQueryType query)
        {
            var text = new StringBuilder();
            Types(text, query.Params);
            return text.Append('|').Append(query.Result).ToString();
        }

        private static void Types(StringBuilder text, IReadOnlyList<NpcParam> parameters)
        {
            for (var i = 0; i < parameters.Count; i++)
            {
                if (i > 0) text.Append(',');
                text.Append(parameters[i].Type);
            }
        }
    }

    /// <summary>One row of the table the code generator writes (<c>NpcActionRegistry</c>): which class does an action of Loreman, no reflection needed.</summary>
    public sealed class NpcActionBinding
    {
        /// <param name="id">The id of the declaration in Loreman.</param>
        /// <param name="signature">The shape of it the class was made for.</param>
        /// <param name="codeName">The name of the declaration in Loreman when the code was generated.</param>
        /// <param name="shape">See <see cref="NpcShape"/>.</param>
        /// <param name="className">The name of the class, for what is said about it.</param>
        public NpcActionBinding(string id, long signature, string codeName, string shape, Func<NpcAction> factory, string className = null)
        {
            Id = Guid.Parse(id);
            Signature = signature;
            CodeName = codeName;
            Shape = shape;
            Factory = factory ?? throw new ArgumentNullException(nameof(factory));
            ClassName = className ?? codeName + "Action";
        }

        public Guid Id { get; }

        public long Signature { get; }

        public string CodeName { get; }

        public string Shape { get; }

        public string ClassName { get; }

        public Func<NpcAction> Factory { get; }
    }

    /// <summary>The same for a query. One object answers for every instance, so it is made once.</summary>
    public sealed class NpcQueryBinding
    {
        public NpcQueryBinding(string id, long signature, string codeName, string shape, Func<INpcQuery> factory, string className = null)
        {
            Id = Guid.Parse(id);
            Signature = signature;
            CodeName = codeName;
            Shape = shape;
            Factory = factory ?? throw new ArgumentNullException(nameof(factory));
            ClassName = className ?? codeName + "Query";
        }

        public Guid Id { get; }

        public long Signature { get; }

        public string CodeName { get; }

        public string Shape { get; }

        public string ClassName { get; }

        public Func<INpcQuery> Factory { get; }
    }

    public enum NpcBindStatus : byte
    {
        /// <summary>A class for the declaration, made for its present shape.</summary>
        Ready = 0,

        /// <summary>No class for the declaration. Its states fail.</summary>
        Missing = 1,

        /// <summary>A class that was made for another shape of the declaration (the code is out of date). Its states fail.</summary>
        SignatureChanged = 2,

        /// <summary>Found by the name and the shape, not by the id (a copy of a project has new ids). It works; rebind the ids.</summary>
        Rebound = 3,

        /// <summary>A class that no declaration of the build is for.</summary>
        Unused = 4,

        /// <summary>The class of the game could not be made (its constructor threw): a condition that asks the query is false.</summary>
        Failed = 5,
    }

    /// <summary>One line of the table “declaration — class — status”.</summary>
    public sealed class NpcBindRow
    {
        internal NpcBindRow(bool isQuery, string name, Guid declaration, string className, NpcBindStatus status, string message)
        {
            IsQuery = isQuery;
            Name = name;
            Declaration = declaration;
            ClassName = className;
            Status = status;
            Message = message;
        }

        public bool IsQuery { get; }

        /// <summary>The name of the declaration (of the class, for an unused one).</summary>
        public string Name { get; }

        /// <summary>The id of the declaration in the build; empty for an unused class.</summary>
        public Guid Declaration { get; }

        /// <summary>The class, or null when there is none.</summary>
        public string ClassName { get; }

        public NpcBindStatus Status { get; }

        public string Message { get; }

        public bool Works => Status == NpcBindStatus.Ready || Status == NpcBindStatus.Rebound;

        public override string ToString() => (IsQuery ? "query " : "action ") + Name + " — " + (ClassName ?? "no class") + " — " + Status;
    }

    /// <summary>What <see cref="NpcBinder"/> found.</summary>
    public sealed class NpcBindReport
    {
        internal readonly List<NpcBindRow> RowList = new List<NpcBindRow>();

        public IReadOnlyList<NpcBindRow> Rows => RowList;

        public int Count(NpcBindStatus status)
        {
            var count = 0;
            foreach (var row in RowList)
                if (row.Status == status) count++;
            return count;
        }

        /// <summary>Every declaration of the build has a class that works.</summary>
        public bool IsComplete
        {
            get
            {
                foreach (var row in RowList)
                    if (row.Status != NpcBindStatus.Ready && row.Status != NpcBindStatus.Rebound && row.Status != NpcBindStatus.Unused) return false;
                return true;
            }
        }
    }

    /// <summary>
    /// Puts the classes of the game behind the declarations of a build: the table the code generator wrote says which class is for which id. A declaration without a class, or with one
    /// that was made for another shape of it, is told once (to <see cref="INpcLog"/>) and gets none: the states that use it fail, the game goes on. A copy of a Loreman project gives every
    /// declaration a new id, so what is not found by id is looked for by its name and shape, with a warning (regenerating with <c>Rebind ids</c> makes the ids match again).
    /// </summary>
    public static class NpcBinder
    {
        /// <summary>The same, without a registry: nothing is registered and no class of the game is made, only the table is worked out (the window of the editor shows it).</summary>
        public static NpcBindReport Check(IReadOnlyList<NpcActionType> actions, IReadOnlyList<NpcQueryType> queries, IReadOnlyList<NpcActionBinding> actionTable, IReadOnlyList<NpcQueryBinding> queryTable) =>
            Bind(null, actions, queries, actionTable, queryTable);

        /// <param name="registry">Gets the classes. The built-in actions are in it already. Null: only the report is made.</param>
        /// <param name="actions">The actions of the build (<see cref="NpcBuildData.Actions"/>).</param>
        /// <param name="queries">The queries of the build.</param>
        /// <param name="log">Where the problems are told; null: they are only in the report.</param>
        public static NpcBindReport Bind(
            NpcRegistry registry, IReadOnlyList<NpcActionType> actions, IReadOnlyList<NpcQueryType> queries, IReadOnlyList<NpcActionBinding> actionTable, IReadOnlyList<NpcQueryBinding> queryTable,
            INpcLog log = null)
        {
            var report = new NpcBindReport();
            var claimed = new HashSet<object>();
            var actionList = actions ?? Array.Empty<NpcActionType>();
            var queryList = queries ?? Array.Empty<NpcQueryType>();

            // by id first, for all: a class found by its name must not be one that another declaration owns by id
            var actionRows = Match(actionList, actionTable, a => a.Id, a => a.Name, NpcShape.Of, b => b.Id, b => b.CodeName, b => b.Shape, claimed, out var actionByName);
            var queryRows = Match(queryList, queryTable, q => q.Id, q => q.Name, NpcShape.Of, b => b.Id, b => b.CodeName, b => b.Shape, claimed, out var queryByName);

            for (var i = 0; i < actionList.Count; i++)
            {
                var action = actionList[i];
                var found = actionRows[i];
                if (found == null)
                {
                    Missing(report, registry, log, false, action.Name, action.Id, "There is no class for the action " + action.Name + ". Generate the code (Tools → Loreman → NPC → Generate code). Its states will fail.");
                }
                else if (!actionByName[i] && action.Signature != 0 && found.Signature != action.Signature)
                {
                    Changed(report, registry, log, false, action.Name, action.Id, found.ClassName, "The class " + found.ClassName + " was made for another shape of the action " + action.Name + " than the build has. Generate the code again. Its states will fail.");
                }
                else
                {
                    registry?.Register(action, found.Factory);
                    if (actionByName[i])
                    {
                        var message = "The class " + found.ClassName + " was matched to the action " + action.Name + " by its name and shape, not by id (is this a copy of the project?). Generate the code with Rebind ids.";
                        log?.Warning("Loreman: " + message);
                        report.RowList.Add(new NpcBindRow(false, action.Name, action.Id, found.ClassName, NpcBindStatus.Rebound, message));
                    }
                    else report.RowList.Add(new NpcBindRow(false, action.Name, action.Id, found.ClassName, NpcBindStatus.Ready, string.Empty));
                }
            }

            for (var i = 0; i < queryList.Count; i++)
            {
                var query = queryList[i];
                var found = queryRows[i];
                if (found == null)
                {
                    Missing(report, registry, log, true, query.Name, query.Id, "There is no class for the query " + query.Name + ". Generate the code (Tools → Loreman → NPC → Generate code). A condition that asks it will be false.");
                }
                else if (!queryByName[i] && query.Signature != 0 && found.Signature != query.Signature)
                {
                    Changed(report, registry, log, true, query.Name, query.Id, found.ClassName, "The class " + found.ClassName + " was made for another shape of the query " + query.Name + " than the build has. Generate the code again. A condition that asks it will be false.");
                }
                else
                {
                    INpcQuery made = null;
                    if (registry != null)
                    {
                        try
                        {
                            made = found.Factory();
                        }
                        catch (Exception e)
                        {
                            registry.MarkReported(query.Id);
                            var failure = "The class " + found.ClassName + " of the query " + query.Name + " could not be made: " + e.Message + ". A condition that asks it will be false.";
                            log?.Error("Loreman: " + failure, e);
                            report.RowList.Add(new NpcBindRow(true, query.Name, query.Id, found.ClassName, NpcBindStatus.Failed, failure));
                            continue;
                        }
                        if (made == null)
                        {
                            registry.MarkReported(query.Id);
                            var failure = "The class " + found.ClassName + " of the query " + query.Name + " was not made (the factory gave nothing). A condition that asks it will be false.";
                            log?.Error("Loreman: " + failure, null);
                            report.RowList.Add(new NpcBindRow(true, query.Name, query.Id, found.ClassName, NpcBindStatus.Failed, failure));
                            continue;
                        }
                        registry.Register(query, made);
                    }
                    if (queryByName[i])
                    {
                        var message = "The class " + found.ClassName + " was matched to the query " + query.Name + " by its name and shape, not by id (is this a copy of the project?). Generate the code with Rebind ids.";
                        log?.Warning("Loreman: " + message);
                        report.RowList.Add(new NpcBindRow(true, query.Name, query.Id, found.ClassName, NpcBindStatus.Rebound, message));
                    }
                    else report.RowList.Add(new NpcBindRow(true, query.Name, query.Id, found.ClassName, NpcBindStatus.Ready, string.Empty));
                }
            }

            foreach (var binding in actionTable ?? Array.Empty<NpcActionBinding>())
                if (!claimed.Contains(binding))
                    report.RowList.Add(new NpcBindRow(false, binding.CodeName, Guid.Empty, binding.ClassName, NpcBindStatus.Unused, "No action of the build is for this class."));
            foreach (var binding in queryTable ?? Array.Empty<NpcQueryBinding>())
                if (!claimed.Contains(binding))
                    report.RowList.Add(new NpcBindRow(true, binding.CodeName, Guid.Empty, binding.ClassName, NpcBindStatus.Unused, "No query of the build is for this class."));
            return report;
        }

        private static void Missing(NpcBindReport report, NpcRegistry registry, INpcLog log, bool query, string name, Guid id, string message)
        {
            registry?.MarkReported(id);
            log?.Error("Loreman: " + message, null);
            report.RowList.Add(new NpcBindRow(query, name, id, null, NpcBindStatus.Missing, message));
        }

        private static void Changed(NpcBindReport report, NpcRegistry registry, INpcLog log, bool query, string name, Guid id, string className, string message)
        {
            registry?.MarkReported(id);
            log?.Error("Loreman: " + message, null);
            report.RowList.Add(new NpcBindRow(query, name, id, className, NpcBindStatus.SignatureChanged, message));
        }

        /// <summary>For each declaration the row of the table that is for it: by id; else by the name and the shape when exactly one row not taken yet has them (then <paramref name="byName"/> is true).</summary>
        private static TRow[] Match<TDecl, TRow>(
            IReadOnlyList<TDecl> declarations, IReadOnlyList<TRow> table, Func<TDecl, Guid> declId, Func<TDecl, string> declName, Func<TDecl, string> declShape, Func<TRow, Guid> rowId,
            Func<TRow, string> rowName, Func<TRow, string> rowShape, HashSet<object> claimed, out bool[] byName) where TRow : class
        {
            var found = new TRow[declarations.Count];
            byName = new bool[declarations.Count];
            if (table == null) return found;
            for (var i = 0; i < declarations.Count; i++)
            {
                foreach (var row in table)
                {
                    if (rowId(row) != declId(declarations[i]) || claimed.Contains(row)) continue;
                    found[i] = row;
                    claimed.Add(row);
                    break;
                }
            }
            for (var i = 0; i < declarations.Count; i++)
            {
                if (found[i] != null) continue;
                var name = declName(declarations[i]);
                var shape = declShape(declarations[i]);
                TRow match = null;
                var ambiguous = false;
                foreach (var row in table)
                {
                    if (claimed.Contains(row) || !string.Equals(rowName(row), name, StringComparison.Ordinal) || !string.Equals(rowShape(row), shape, StringComparison.Ordinal)) continue;
                    if (match != null) ambiguous = true; // two would do: no guess
                    match = row;
                }
                if (match == null || ambiguous) continue;
                found[i] = match;
                byName[i] = true;
                claimed.Add(match);
            }
            return found;
        }
    }
}
