using System;
using System.Collections.Generic;
using System.Linq;

namespace Loreman.Dialogues.Editor
{
    internal enum QuestSceneProblemKind
    {
        /// <summary>A reference with nothing picked.</summary>
        Empty,

        /// <summary>An id no catalog has.</summary>
        Stale,

        /// <summary>A chain or a quest that several catalogs have.</summary>
        Ambiguous,

        /// <summary>A damaged catalog.</summary>
        Catalog,

        /// <summary>A component too big to look through.</summary>
        CutShort,
    }

    internal sealed class QuestSceneProblem
    {
        public QuestSceneProblemKind Kind { get; set; }

        public string Message { get; set; }

        /// <summary>The reference that is wrong, or null for a problem of the project.</summary>
        public QuestSceneUse Use { get; set; }

        /// <summary>The component to select, or null.</summary>
        public UnityEngine.Component Component { get; set; }

        public override string ToString() => Use == null ? Message : Use + " - " + Message;
    }

    /// <summary>A quest of a catalog with what the open scenes do with it.</summary>
    internal sealed class QuestSceneQuest
    {
        public QuestCatalogQuest Quest { get; set; }

        public List<QuestSceneUse> Uses { get; set; }

        public bool IsAmbiguous { get; set; }

        public bool IsWired => Uses.Count > 0;
    }

    internal sealed class QuestSceneChain
    {
        public QuestCatalogChain Chain { get; set; }

        /// <summary>What refers to the chain itself.</summary>
        public List<QuestSceneUse> Uses { get; set; }

        /// <summary>The quests that are listed (see <see cref="QuestSceneModel.ShowUnwired"/>).</summary>
        public List<QuestSceneQuest> Quests { get; set; }

        public bool IsAmbiguous => Chain.Catalogs.Count > 1;
    }

    /// <summary>
    /// What the Quest Monitor shows before Play Mode: which quests the open scenes refer to, chain by chain, with the objects that do, and what is wrong with the
    /// references. It looks only when <see cref="Rescan"/> is called and draws nothing, so it is tested without a window.
    /// </summary>
    internal sealed class QuestSceneModel
    {
        private readonly Func<QuestSceneScan> _readScene;
        private readonly Func<QuestCatalogIndex> _readCatalogs;
        private readonly List<QuestSceneProblem> _problems = new List<QuestSceneProblem>();
        private readonly Dictionary<Guid, List<QuestSceneUse>> _chainUses = new Dictionary<Guid, List<QuestSceneUse>>();
        private readonly Dictionary<Guid, List<QuestSceneUse>> _questUses = new Dictionary<Guid, List<QuestSceneUse>>();
        private QuestCatalogIndex _catalogs;

        public QuestSceneModel(Func<QuestSceneScan> scene = null, Func<QuestCatalogIndex> catalogs = null)
        {
            _readScene = scene ?? QuestSceneScanner.Scan;
            _readCatalogs = catalogs ?? QuestCatalogIndex.FromProject;
        }

        /// <summary>Lists also the quests and chains of the catalogs that nothing in the open scenes refers to.</summary>
        public bool ShowUnwired { get; set; }

        /// <summary>False before the first <see cref="Rescan"/> and after <see cref="Invalidate"/>.</summary>
        public bool IsCurrent { get; private set; }

        /// <summary>The scene changed: what is listed is out of date.</summary>
        public void Invalidate() => IsCurrent = false;

        /// <summary>The assets changed: the catalogs are read again too.</summary>
        public void InvalidateCatalogs()
        {
            _catalogs = null;
            IsCurrent = false;
        }

        /// <summary>Looks through the open scenes (the catalogs are read once, until <see cref="InvalidateCatalogs"/>).</summary>
        public void Rescan()
        {
            _catalogs = _catalogs ?? _readCatalogs();
            var scan = _readScene();
            _problems.Clear();
            _chainUses.Clear();
            _questUses.Clear();

            foreach (var path in _catalogs.Unreadable)
                Problem(QuestSceneProblemKind.Catalog, "The quest catalog " + path + " is damaged: sync its build again.");
            ProblemsOfCatalogs();

            foreach (var use in scan.Uses)
            {
                if (use.Target == Guid.Empty)
                    Problem(QuestSceneProblemKind.Empty, "Empty reference: no " + Word(use.Kind) + " picked.", use);
                else if (use.Kind == QuestSceneTarget.Chain && _catalogs.TryGetChain(use.Target, out _)) Add(_chainUses, use);
                else if (use.Kind == QuestSceneTarget.Quest && _catalogs.TryGetChainOfQuest(use.Target, out _)) Add(_questUses, use);
                else
                    Problem(QuestSceneProblemKind.Stale, "The " + Word(use.Kind) + " id " + use.Target.ToString("D") + (_catalogs.CatalogCount == 0
                        ? " cannot be looked up: there is no quest catalog in the project."
                        : " is not in any quest catalog (deleted in Loreman, or its build is not synced)."), use);
            }

            foreach (var component in scan.CutShort)
                Problem(QuestSceneProblemKind.CutShort, component.name + " [" + component.GetType().Name + "]: only the first " + QuestSceneScanner.ValueBudget
                    + " values were looked at, some references may be missing.", null, component);
            IsCurrent = true;
        }

        private void ProblemsOfCatalogs()
        {
            foreach (var chain in _catalogs.Chains)
            {
                if (chain.Catalogs.Count > 1)
                {
                    Problem(QuestSceneProblemKind.Ambiguous, "Ambiguous: the chain “" + chain.Name + "” is in " + chain.Catalogs.Count + " quest catalogs ("
                        + string.Join(", ", chain.Catalogs) + "). The game takes only one of them: remove the copy.");
                    continue;
                }
                foreach (var quest in chain.Quests)
                {
                    var having = _catalogs.CatalogsOfQuest(quest.Id);
                    if (having.Count > 1 && _catalogs.TryGetChainOfQuest(quest.Id, out var first) && first == chain)
                        Problem(QuestSceneProblemKind.Ambiguous, "Ambiguous: the quest “" + quest.Name + "” is in " + having.Count + " quest catalogs ("
                            + string.Join(", ", having) + "). The game takes only one of them.");
                }
            }
        }

        private void Problem(QuestSceneProblemKind kind, string message, QuestSceneUse use = null, UnityEngine.Component component = null) =>
            _problems.Add(new QuestSceneProblem { Kind = kind, Message = message, Use = use, Component = component != null ? component : use?.Component });

        private static void Add(Dictionary<Guid, List<QuestSceneUse>> to, QuestSceneUse use)
        {
            if (!to.TryGetValue(use.Target, out var list)) to[use.Target] = list = new List<QuestSceneUse>();
            list.Add(use);
        }

        private static string Word(QuestSceneTarget kind) =>
            kind == QuestSceneTarget.Quest ? "quest" : kind == QuestSceneTarget.Chain ? "quest chain" : "quest or chain";

        // ── what is listed ──

        /// <summary>The chains in the order of the catalogs. Without <see cref="ShowUnwired"/> only the chains and quests something refers to.</summary>
        public List<QuestSceneChain> Chains()
        {
            var list = new List<QuestSceneChain>();
            if (_catalogs == null) return list;
            foreach (var chain in _catalogs.Chains)
            {
                var uses = Of(_chainUses, chain.Id);
                var quests = chain.Quests
                    .Select(q => new QuestSceneQuest
                    {
                        Quest = q,
                        // a quest that two chains claim is told under the first
                        Uses = _catalogs.TryGetChainOfQuest(q.Id, out var first) && first == chain ? Of(_questUses, q.Id) : new List<QuestSceneUse>(),
                        IsAmbiguous = _catalogs.CatalogsOfQuest(q.Id).Count > 1,
                    })
                    .Where(q => ShowUnwired || q.IsWired)
                    .ToList();
                if (!ShowUnwired && uses.Count == 0 && quests.Count == 0) continue;
                list.Add(new QuestSceneChain { Chain = chain, Uses = uses, Quests = quests });
            }
            return list;
        }

        private static List<QuestSceneUse> Of(Dictionary<Guid, List<QuestSceneUse>> from, Guid id) =>
            from.TryGetValue(id, out var list) ? list : new List<QuestSceneUse>();

        public IReadOnlyList<QuestSceneProblem> Problems => _problems;

        /// <summary>“3 of 9 quests wired in the open scenes”.</summary>
        public string Summary()
        {
            if (_catalogs == null) return string.Empty;
            var all = _catalogs.Chains.SelectMany(c => c.Quests).Select(q => q.Id).Distinct().Count();
            return _questUses.Count + " of " + all + " quest(s) wired in the open scene(s)";
        }

        /// <summary>What to say when no chain is listed, or an empty string.</summary>
        public string Nothing()
        {
            if (_catalogs == null || Chains().Count > 0) return string.Empty;
            if (_catalogs.CatalogCount == 0) return "There is no quest catalog in the project: add a .lorebuild file with quests (Tools → Loreman → Settings).";
            return ShowUnwired ? "The quest catalogs have no chains." : "Nothing in the open scene(s) refers to a quest of the catalogs.";
        }
    }
}
