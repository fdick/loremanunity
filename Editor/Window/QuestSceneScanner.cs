using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Loreman.Quests;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Loreman.Dialogues.Editor
{
    /// <summary>What a reference of a scene is meant to point at.</summary>
    internal enum QuestSceneTarget
    {
        Quest,
        Chain,

        /// <summary>A State Listener with nothing picked: either would do.</summary>
        QuestOrChain,
    }

    /// <summary>One reference to a quest or a chain, found on a component of an open scene.</summary>
    internal sealed class QuestSceneUse
    {
        public Component Component { get; set; }

        /// <summary>The object in the hierarchy, with the scene before it when several are open.</summary>
        public string Path { get; set; }

        public string ComponentType { get; set; }

        /// <summary>What the component does with it: “completes on zone enter”, “listens”.</summary>
        public string What { get; set; }

        /// <summary>“once”, “only when active”, “inactive object”, “disabled”.</summary>
        public List<string> Marks { get; set; } = new List<string>();

        public QuestSceneTarget Kind { get; set; }

        /// <summary>Empty: nothing is picked.</summary>
        public Guid Target { get; set; }

        public override string ToString() => Path + "   [" + ComponentType + "]   " + What + string.Concat(Marks.Select(m => " · " + m));
    }

    /// <summary>The objects of one open scene, or of the prefab that is edited.</summary>
    internal sealed class QuestSceneRoots
    {
        public QuestSceneRoots(string label, IReadOnlyList<GameObject> roots, bool isPrefab = false)
        {
            Label = label;
            Roots = roots;
            IsPrefab = isPrefab;
        }

        public string Label { get; }

        public IReadOnlyList<GameObject> Roots { get; }

        public bool IsPrefab { get; }
    }

    internal sealed class QuestSceneScan
    {
        public List<QuestSceneUse> Uses { get; } = new List<QuestSceneUse>();

        /// <summary>Components that hold more than is looked through (see <see cref="QuestSceneScanner.ValueBudget"/>).</summary>
        public List<Component> CutShort { get; } = new List<Component>();
    }

    /// <summary>
    /// Looks through the objects of the open scenes (inactive ones too) and of the prefab stage for everything that refers to a quest or a chain: the package's
    /// triggers, listener and quest system, and any <see cref="QuestReference"/>, <see cref="QuestChainReference"/> or <see cref="QuestCommand"/> serialized by a
    /// component of the game, also inside lists and serializable classes. References inside other assets a component points at are not followed.
    /// </summary>
    internal static class QuestSceneScanner
    {
        /// <summary>How many serialized values of one component are looked at, so a component with huge lists cannot freeze the editor.</summary>
        public const int ValueBudget = 2000;

        // by type: which serialized fields can lead to a reference. Types do not change until the scripts are reloaded, which empties this too.
        private static readonly Dictionary<Type, FieldInfo[]> Fields = new Dictionary<Type, FieldInfo[]>();
        private static readonly Dictionary<Type, bool> Holds = new Dictionary<Type, bool>();

        public static QuestSceneScan Scan() => Scan(OpenPlaces());

        /// <summary>The loaded scenes, and the prefab stage when one is open.</summary>
        public static List<QuestSceneRoots> OpenPlaces()
        {
            var places = new List<QuestSceneRoots>();
            for (var i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (scene.isLoaded) places.Add(new QuestSceneRoots(string.IsNullOrEmpty(scene.name) ? "Untitled" : scene.name, scene.GetRootGameObjects()));
            }
            var stage = PrefabStageUtility.GetCurrentPrefabStage();
            if (stage != null && stage.prefabContentsRoot != null)
                places.Add(new QuestSceneRoots("Prefab " + System.IO.Path.GetFileNameWithoutExtension(stage.assetPath), new[] { stage.prefabContentsRoot }, true));
            return places;
        }

        public static QuestSceneScan Scan(IReadOnlyList<QuestSceneRoots> places)
        {
            var scan = new QuestSceneScan();
            var scenes = places.Count(p => !p.IsPrefab);
            foreach (var place in places)
            {
                var prefix = place.IsPrefab || scenes > 1 ? place.Label + ": " : string.Empty;
                foreach (var root in place.Roots)
                {
                    if (root == null) continue;
                    foreach (var component in root.GetComponentsInChildren<MonoBehaviour>(true))
                        if (component != null) Look(scan, component, prefix);
                }
            }
            return scan;
        }

        private static void Look(QuestSceneScan scan, MonoBehaviour component, string prefix)
        {
            switch (component)
            {
                case QuestStateListener listener:
                    Listener(scan, listener, prefix);
                    return;
                case QuestSystemComponent system:
                    StartedOnReady(scan, system, prefix);
                    return;
            }

            var trigger = component as QuestTrigger;
            if (trigger != null) Trigger(scan, trigger, prefix);

            // the command of a trigger is told above; a trigger of the game may have fields of its own
            var fields = ReferenceFields(component.GetType()).Where(f => f.DeclaringType != typeof(QuestTrigger)).ToList();
            if (fields.Count == 0) return;
            using (var serialized = new SerializedObject(component))
            {
                var walk = new Walk(scan, component, prefix);
                foreach (var field in fields)
                {
                    var property = serialized.FindProperty(field.Name);
                    if (property != null) walk.Value(property, field.FieldType, IsByReference(field), Nice(field));
                }
                if (walk.IsCut) scan.CutShort.Add(component);
            }
        }

        private static void Trigger(QuestSceneScan scan, QuestTrigger trigger, string prefix)
        {
            var command = trigger.Command;
            var use = Use(trigger, prefix, Verb(command.Action) + " " + Moment(trigger), command.TargetsChain ? QuestSceneTarget.Chain : QuestSceneTarget.Quest, command.Target);
            var marks = new List<string>();
            if (trigger.Once) marks.Add("once");
            if (trigger.OnlyWhenActive) marks.Add("only when active");
            use.Marks.InsertRange(0, marks);
            scan.Uses.Add(use);
        }

        private static void Listener(QuestSceneScan scan, QuestStateListener listener, string prefix)
        {
            // as the listener does: the quest, else the chain
            var kind = listener.Quest.IsSet ? QuestSceneTarget.Quest : listener.Chain.IsSet ? QuestSceneTarget.Chain : QuestSceneTarget.QuestOrChain;
            scan.Uses.Add(Use(listener, prefix, "listens", kind, listener.Quest.IsSet ? listener.Quest.Guid : listener.Chain.Guid));
        }

        private static void StartedOnReady(QuestSceneScan scan, QuestSystemComponent system, string prefix)
        {
            using (var serialized = new SerializedObject(system))
            {
                var chains = serialized.FindProperty("startOnReady");
                for (var i = 0; i < chains.arraySize; i++)
                    scan.Uses.Add(Use(system, prefix, "starts chain when loaded", QuestSceneTarget.Chain, Id(chains.GetArrayElementAtIndex(i))));
            }
        }

        private static QuestSceneUse Use(MonoBehaviour component, string prefix, string what, QuestSceneTarget kind, Guid target)
        {
            var use = new QuestSceneUse
            {
                Component = component,
                Path = prefix + HierarchyPath(component.transform),
                ComponentType = component.GetType().Name,
                What = what,
                Kind = kind,
                Target = target,
            };
            if (!component.gameObject.activeInHierarchy) use.Marks.Add("inactive object");
            if (!component.enabled) use.Marks.Add("disabled");
            return use;
        }

        private static string HierarchyPath(Transform transform)
        {
            var path = transform.name;
            for (var parent = transform.parent; parent != null; parent = parent.parent) path = parent.name + "/" + path;
            return path;
        }

        public static string Verb(QuestAction action)
        {
            switch (action)
            {
                case QuestAction.StartChain: return "starts chain";
                case QuestAction.StartQuest: return "starts";
                case QuestAction.Complete: return "completes";
                case QuestAction.Fail: return "fails";
                case QuestAction.FailChain: return "fails chain";
                case QuestAction.ResetChain: return "resets chain";
                default: return action.ToString();
            }
        }

        private static string Moment(QuestTrigger trigger)
        {
            switch (trigger)
            {
#if LOREMAN_PHYSICS
                case QuestZoneTrigger _: return "on zone enter";
#endif
#if LOREMAN_PHYSICS2D
                case QuestZoneTrigger2D _: return "on 2D zone enter";
#endif
                case QuestInteractTrigger interact: return interact.RequireRange ? "on interaction in range" : "on interaction";
                case QuestTimerTrigger timer: return "after " + timer.Seconds.ToString("0.##", CultureInfo.InvariantCulture) + " s";
                case QuestDialogueTrigger dialogue: return dialogue.Moment == QuestDialogueMoment.Ended ? "when a dialogue ends" : "when a dialogue line is shown";
                case QuestItemTrigger item: return "when the inventory holds " + item.Count + " of an item";
                case QuestEventTrigger _: return "when Fire() is called";
                default: return "when its script fires it";
            }
        }

        private static Guid Id(SerializedProperty reference) =>
            Guid.TryParse(reference.FindPropertyRelative("id").stringValue, out var id) ? id : Guid.Empty;

        // ── which fields can lead to a reference ──

        private static bool IsReferenceType(Type type) => type == typeof(QuestReference) || type == typeof(QuestChainReference) || type == typeof(QuestCommand);

        private static bool IsByReference(FieldInfo field) => field.IsDefined(typeof(SerializeReference), false);

        private static Type ElementOf(Type type) =>
            type.IsArray ? type.GetElementType()
            : type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>) ? type.GetGenericArguments()[0]
            : null;

        private static IEnumerable<FieldInfo> SerializedFields(Type type)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            for (var t = type; t != null && t != typeof(object) && t != typeof(ValueType) && t != typeof(MonoBehaviour); t = t.BaseType)
                foreach (var field in t.GetFields(flags))
                    if (!field.IsNotSerialized && !field.IsInitOnly && (field.IsPublic || field.IsDefined(typeof(SerializeField), false) || IsByReference(field)))
                        yield return field;
        }

        private static FieldInfo[] ReferenceFields(Type type)
        {
            if (!Fields.TryGetValue(type, out var fields))
                Fields[type] = fields = SerializedFields(type).Where(f => IsByReference(f) || MayHold(f.FieldType)).ToArray();
            return fields;
        }

        // a field by reference may hold anything, so it is looked at; what it holds is known only from the value
        private static bool MayHold(Type start)
        {
            if (Holds.TryGetValue(start, out var known)) return known;
            var seen = new HashSet<Type>();
            var open = new Stack<Type>();
            open.Push(start);
            var found = false;
            while (!found && open.Count > 0)
            {
                var type = open.Pop();
                if (IsReferenceType(type))
                {
                    found = true;
                    break;
                }
                var element = ElementOf(type);
                if (element != null)
                {
                    open.Push(element);
                    continue;
                }
                if (type.IsPrimitive || type.IsEnum || type.Assembly == typeof(object).Assembly || typeof(Object).IsAssignableFrom(type) || !seen.Add(type)) continue;
                foreach (var field in SerializedFields(type))
                {
                    if (IsByReference(field)) found = true;
                    else open.Push(field.FieldType);
                }
            }
            return Holds[start] = found;
        }

        private static string Nice(FieldInfo field)
        {
            var name = field.Name;
            var end = name.IndexOf('>');
            if (name.StartsWith("<") && end > 1) name = name.Substring(1, end - 1); // [field: SerializeField] on a property
            return ObjectNames.NicifyVariableName(name);
        }

        /// <summary>Goes through the serialized values of one component.</summary>
        private sealed class Walk
        {
            private readonly QuestSceneScan _scan;
            private readonly MonoBehaviour _component;
            private readonly string _prefix;
            private readonly HashSet<long> _visited = new HashSet<long>();
            private int _left = ValueBudget;

            public Walk(QuestSceneScan scan, MonoBehaviour component, string prefix)
            {
                _scan = scan;
                _component = component;
                _prefix = prefix;
            }

            public bool IsCut { get; private set; }

            public void Value(SerializedProperty property, Type declared, bool byReference, string label)
            {
                if (_left-- <= 0)
                {
                    IsCut = true;
                    return;
                }
                var element = ElementOf(declared);
                if (element != null)
                {
                    if (!property.isArray) return;
                    for (var i = 0; i < property.arraySize && !IsCut; i++) Value(property.GetArrayElementAtIndex(i), element, byReference, label + " [" + i + "]");
                }
                else if (byReference)
                {
                    if (property.propertyType != SerializedPropertyType.ManagedReference) return;
                    var value = property.managedReferenceValue;
                    if (value != null && _visited.Add(property.managedReferenceId)) Members(property, value.GetType(), label);
                }
                else if (declared == typeof(QuestReference)) Add("field “" + label + "”", QuestSceneTarget.Quest, Id(property));
                else if (declared == typeof(QuestChainReference)) Add("field “" + label + "”", QuestSceneTarget.Chain, Id(property));
                else if (declared == typeof(QuestCommand))
                {
                    // only the one the action uses: the other is empty on purpose
                    var action = (QuestAction)property.FindPropertyRelative("action").intValue;
                    var chain = QuestCommand.IsChainAction(action);
                    Add(Verb(action) + " (command in field “" + label + "”)", chain ? QuestSceneTarget.Chain : QuestSceneTarget.Quest,
                        Id(property.FindPropertyRelative(chain ? "chain" : "quest")));
                }
                else Members(property, declared, label);
            }

            private void Members(SerializedProperty property, Type type, string label)
            {
                foreach (var field in ReferenceFields(type))
                {
                    if (IsCut) return;
                    var child = property.FindPropertyRelative(field.Name);
                    if (child != null) Value(child, field.FieldType, IsByReference(field), label + " > " + Nice(field));
                }
            }

            private void Add(string what, QuestSceneTarget kind, Guid target) => _scan.Uses.Add(Use(_component, _prefix, what, kind, target));
        }
    }
}
