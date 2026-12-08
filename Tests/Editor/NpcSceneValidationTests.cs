using System;
using System.Collections.Generic;
using System.Linq;
using Loreman.Dialogues.Editor;
using Loreman.Npc;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using static Loreman.Dialogues.Tests.NpcCodegenFixture;
using Object = UnityEngine.Object;

namespace Loreman.Dialogues.Tests
{
    /// <summary>The NPCs of the fixture build as the editor finds them; "foreign" says the classes of the game are of another project (so none fits).</summary>
    internal sealed class FixtureLookup : INpcLookup
    {
        private readonly NpcBuildData _data = NpcCodegenFixture.Data();

        public bool HasCatalogs { get; set; } = true;

        public bool Foreign { get; set; }

        public bool TryFind(Guid npcId, out NpcFound found)
        {
            var npc = _data.FindNpc(npcId);
            found = npc == null ? null : new NpcFound(npc, _data, Project);
            return npc != null;
        }

        public bool TryFindMarker(Guid markerId, out string name)
        {
            var marker = _data.Markers.FirstOrDefault(m => m.Id == markerId);
            name = marker?.Name;
            return marker != null;
        }

        public NpcBindReport BindReport(NpcFound found) => NpcBindingTable.Check(found.Data, Foreign ? Guid.NewGuid() : found.Project);
    }

    /// <summary>What the inspector shows of a brain and what the check of a scene says: the NPC, its parameters, the markers it needs, the classes of the game, and what is wrong.</summary>
    public class NpcSceneValidationTests
    {
        private static readonly Guid Guard = NpcBrainRig.Guard;
        private static readonly Guid Gate = NpcBrainRig.Gate;
        private static readonly Guid Forge = NpcBrainRig.Forge;
        private static readonly Guid Bed = NpcBrainRig.Bed;

        private readonly List<Object> _made = new List<Object>();
        private FixtureLookup _lookup;

        [SetUp]
        public void SetUp() => _lookup = new FixtureLookup();

        [TearDown]
        public void TearDown()
        {
            foreach (var made in _made)
                if (made != null) Object.DestroyImmediate(made);
            _made.Clear();
        }

        private NpcBrain Brain(Guid npc, bool body = true, string id = "x")
        {
            var go = new GameObject("NPC " + id);
            _made.Add(go);
            if (body) go.AddComponent<TransformMovement>();
            var brain = go.AddComponent<NpcBrain>();
            brain.Npc = new NpcReference(npc);
            brain.SetInstanceId(id);
            return brain;
        }

        private NpcMarker Marker(Guid id)
        {
            var go = new GameObject("marker");
            _made.Add(go);
            var marker = go.AddComponent<NpcMarker>();
            marker.Marker = new NpcMarkerReference(id);
            return marker;
        }

        private static NpcMarkerRow Row(NpcBrainInspection inspection, Guid marker) => inspection.Markers.Single(r => r.Id == marker);

        [Test]
        public void The_markers_the_brain_needs_are_listed_with_what_stands_for_each_in_the_scene()
        {
            var brain = Brain(Guard);
            var none = NpcBrainInspection.Of(brain, _lookup, new HashSet<Guid>());
            CollectionAssert.AreEquivalent(new[] { Gate, Forge }, none.Markers.Select(r => r.Id));
            Assert.AreEqual(NpcMarkerStatus.Missing, Row(none, Gate).Status);
            Assert.AreEqual("Gate", Row(none, Gate).Name);
            Assert.AreEqual(2, none.Problems.Count(p => p.Message.Contains("has no object")));

            brain.Bind(new NpcMarkerId(Gate), brain.transform);
            brain.Markers.Add(new NpcMarkerBinding(Forge, null, "Forge"));
            var some = NpcBrainInspection.Of(brain, _lookup, new HashSet<Guid>());
            Assert.AreEqual(NpcMarkerStatus.Bound, Row(some, Gate).Status);
            Assert.AreEqual(NpcMarkerStatus.EmptyBinding, Row(some, Forge).Status, "a binding with no object in it is no better than none");
            Assert.AreEqual(1, some.Problems.Count(p => p.Message.Contains("has no object")));

            var scene = NpcBrainInspection.Of(brain, _lookup, new HashSet<Guid> { Forge });
            Assert.AreEqual(NpcMarkerStatus.InScene, Row(scene, Forge).Status, "an NPC Marker of the scene is the place of a marker nobody bound");
            Assert.IsEmpty(scene.Problems, string.Join("\n", scene.Problems));

            brain.Bind(new NpcMarkerId(Bed), brain.transform);
            var extra = NpcBrainInspection.Of(brain, _lookup, new HashSet<Guid> { Forge });
            Assert.IsTrue(Row(extra, Bed).Unused, "bound, and the brain of the NPC does not go there");
            Assert.AreEqual(NpcProblemSeverity.Info, extra.Problems.Single().Severity);
        }

        [Test]
        public void The_parameters_are_listed_with_what_Loreman_gives_and_what_the_component_overrides_and_the_markers_follow_the_override()
        {
            var brain = Brain(Guard);
            var plain = NpcBrainInspection.Of(brain, _lookup, new HashSet<Guid>());
            var gate = plain.Params.Single(r => r.Variable.Name == "gate");
            Assert.AreEqual(Gate, gate.Given.AsId);
            Assert.IsNull(gate.Override);
            Assert.IsTrue(plain.Params.All(r => r.Variable.Scope == NpcScope.Param));

            brain.Parameters.Add(NpcParamOverride.Of(gate.Variable, NpcValue.Marker(Bed)));
            var over = NpcBrainInspection.Of(brain, _lookup, new HashSet<Guid>());
            var row = over.Params.Single(r => r.Variable.Name == "gate");
            Assert.IsNotNull(row.Override);
            Assert.AreEqual(0, row.OverrideIndex);
            CollectionAssert.AreEquivalent(new[] { Bed, Forge }, over.Markers.Select(r => r.Id), "the NPC goes to the bed now, not to the gate");
        }

        [Test]
        public void The_actions_and_queries_of_the_brain_have_a_class_or_the_scene_says_which_is_missing()
        {
            var brain = Brain(Guard);
            var ready = NpcBrainInspection.Of(brain, _lookup, new HashSet<Guid>());
            CollectionAssert.AreEquivalent(new[] { "Sleep", "Say", "Talk", "IsNight" }, ready.Classes.Select(r => r.Name), "the built-in actions need no class");
            Assert.IsTrue(ready.Classes.All(r => r.Works));

            _lookup.Foreign = true;
            var lost = NpcBrainInspection.Of(brain, _lookup, new HashSet<Guid>());
            Assert.AreEqual(4, lost.Classes.Count(r => !r.Works));
            var errors = lost.Problems.Where(p => p.Severity == NpcProblemSeverity.Error).ToList();
            Assert.AreEqual(4, errors.Count);
            Assert.That(errors.Any(p => p.Message.Contains("the action Sleep")));
            Assert.That(errors.Any(p => p.Message.Contains("the query IsNight")));
            Assert.AreSame(brain, errors[0].Context, "the Console selects the object");
        }

        [Test]
        public void A_brain_that_walks_needs_a_body_on_its_object_and_a_stale_override_is_said()
        {
            var bodyless = Brain(Guard, body: false);
            var problems = NpcBrainInspection.Of(bodyless, _lookup, new HashSet<Guid> { Gate, Forge }).Problems;
            Assert.AreEqual(1, problems.Count);
            StringAssert.Contains("no IMovement", problems[0].Message);

            var brain = Brain(Guard, id: "y");
            var guardVariable = _lookup.TryFind(Guard, out var found) ? found.Npc.Program.Variable(found.Npc.Program.FindVariable("gate")) : null;
            brain.Parameters.Add(JsonUtility.FromJson<NpcParamOverride>("{\"key\":999,\"name\":\"old\",\"type\":2,\"intValue\":1}"));
            brain.Parameters.Add(JsonUtility.FromJson<NpcParamOverride>("{\"key\":" + guardVariable.Key + ",\"name\":\"gate\",\"type\":2,\"intValue\":1}"));
            var stale = NpcBrainInspection.Of(brain, _lookup, new HashSet<Guid> { Gate, Forge }).Problems.Select(p => p.Message).ToList();
            Assert.That(stale.Any(m => m.Contains("no such parameter now")), string.Join("\n", stale));
            Assert.That(stale.Any(m => m.Contains("customized as a Int and is a Marker now")), string.Join("\n", stale));
        }

        [Test]
        public void The_scene_is_checked_for_NPCs_without_a_pick_that_are_missing_that_share_an_id_and_for_markers_that_are_wrong()
        {
            var good = Brain(Guard, id: "same");
            var twin = Brain(Guard, id: "same");
            var unpicked = Brain(Guid.Empty, id: "u");
            var lost = Brain(Guid.NewGuid(), id: "l");
            var unnamed = Brain(Guard, id: "");
            var markers = new[] { Marker(Gate), Marker(Forge), Marker(Guid.Empty), Marker(Guid.NewGuid()) };

            var problems = NpcSceneValidator.Validate(new[] { good, twin, unpicked, lost, unnamed }, markers, _lookup);
            string[] Of(Object context) => problems.Where(p => p.Context == context).Select(p => p.Severity + ": " + p.Message).ToArray();

            Assert.IsEmpty(Of(good), string.Join("\n", Of(good)));
            Assert.That(Of(twin).Single(), Does.Contain("same instance id as"));
            Assert.That(Of(unpicked).Single(), Does.Contain("no NPC is picked"));
            Assert.That(Of(lost).Single(), Does.Contain("is not in the project"));
            Assert.That(Of(unnamed).Single(), Does.StartWith("Info").And.Contain("no instance id"));
            Assert.That(Of(markers[2]).Single(), Does.Contain("no marker is picked"));
            Assert.That(Of(markers[3]).Single(), Does.Contain("not in the Catalog"));
            Assert.IsEmpty(Of(markers[0]));
        }

        [Test]
        public void With_no_NPCs_imported_the_scene_says_so_instead_of_calling_every_NPC_missing()
        {
            _lookup.HasCatalogs = false;
            var brain = Brain(Guard);
            var problems = NpcSceneValidator.Validate(new[] { brain }, new NpcMarker[0], new FixtureLookup { HasCatalogs = false });
            Assert.That(problems.Select(p => p.Message), Has.Some.Contains("no NPCs are imported"));
            var inspection = NpcBrainInspection.Of(brain, _lookup, new HashSet<Guid>());
            Assert.IsFalse(inspection.HasCatalogs);
        }

        /// <summary>A window that draws an inspector with a Layout event: the code of the inspector runs (what is laid out and what is asked of the properties), nothing is shown.</summary>
        private sealed class DrawingWindow : EditorWindow
        {
            public UnityEditor.Editor Inspector;
            public Exception Error;
            public int Draws;

            private void OnGUI()
            {
                if (Inspector == null) return;
                try
                {
                    Inspector.OnInspectorGUI();
                    Draws++;
                }
                catch (ExitGUIException)
                {
                    throw;
                }
                catch (Exception e)
                {
                    Error = e;
                }
            }
        }

        private int Draw(UnityEngine.Object target, int times = 2)
        {
            var window = ScriptableObject.CreateInstance<DrawingWindow>();
            _made.Add(window);
            window.Inspector = UnityEditor.Editor.CreateEditor(target);
            _made.Add(window.Inspector);
            window.Show();
            for (var i = 0; i < times; i++) window.SendEvent(new Event { type = EventType.Layout });
            Assert.IsNull(window.Error, window.Error?.ToString());
            window.Close();
            return window.Draws;
        }

        [Test]
        public void The_inspectors_of_a_brain_and_of_a_marker_draw_with_and_without_NPCs_imported_without_a_failure()
        {
            var previous = NpcBrainEditor.LookupFactory;
            try
            {
                var brain = Brain(Guard);
                brain.Bind(new NpcMarkerId(Gate), brain.transform);
                brain.Markers.Add(new NpcMarkerBinding(Forge, null, "Forge"));
                brain.Parameters.Add(NpcParamOverride.Of(_lookup.TryFind(Guard, out var found) ? found.Npc.Program.Variable(found.Npc.Program.FindVariable("gate")) : null, NpcValue.Marker(Bed)));
                var marker = Marker(Gate);

                NpcBrainEditor.LookupFactory = () => _lookup;
                var drawn = Draw(brain);
                if (drawn == 0) Assert.Inconclusive("The editor window did not draw in this environment (no inspector code ran).");
                Assert.Greater(drawn, 0);
                Draw(marker);

                _lookup.Foreign = true; // errors in the list of classes
                Draw(brain);
                _lookup.Foreign = false;
                _lookup.HasCatalogs = false; // nothing imported
                Draw(brain);
                brain.Npc = new NpcReference(Guid.NewGuid()); // an NPC that is not in the project
                _lookup.HasCatalogs = true;
                Draw(brain);
                brain.Npc = default;
                Draw(brain);
            }
            finally
            {
                NpcBrainEditor.LookupFactory = previous;
            }
        }

        [Test]
        public void The_check_of_the_open_scene_reports_what_it_finds_and_a_clean_scene_is_quiet()
        {
            Assert.AreEqual(0, NpcSceneMenu.Report(new List<NpcProblem>()));
            UnityEngine.TestTools.LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("no NPC is picked"));
            UnityEngine.TestTools.LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex("not in the project"));
            var brain = Brain(Guid.Empty);
            var lost = Brain(Guid.NewGuid());
            Assert.AreEqual(2, NpcSceneMenu.Report(NpcSceneValidator.Validate(new[] { brain, lost }, new NpcMarker[0], _lookup)));
        }
    }
}
