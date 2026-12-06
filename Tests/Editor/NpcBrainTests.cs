using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Game;
using Loreman.Dialogues.Editor;
using Loreman.Npc;
using Loreman.Quests;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using static Loreman.Dialogues.Tests.NpcCodegenFixture;
using Object = UnityEngine.Object;

namespace Loreman.Dialogues.Tests
{
    /// <summary>No words: the tests of the scene components do not look at them.</summary>
    internal sealed class NoNpcTexts : INpcTextSource
    {
        public event Action TextsChanged;

        public Task InitializeAsync(IReadOnlyList<NpcCatalog> catalogs, System.Threading.CancellationToken cancellationToken) => Task.CompletedTask;

        public string GetText(Guid projectId, TextKey key) => string.Empty;

        public void Dispose() { }
    }

    internal sealed class CollectingNpcLog : INpcLog
    {
        public readonly List<string> Warnings = new List<string>();
        public readonly List<string> Errors = new List<string>();

        public void Warning(string message) => Warnings.Add(message);

        public void Error(string message, Exception exception) => Errors.Add(message);
    }

    /// <summary>The NPCs of the fixture build, in a database with no Addressables, a world that has the classes of the game (the generated ones in <c>NpcGame</c>), and objects to put brains on.</summary>
    internal sealed class NpcBrainRig : IDisposable
    {
        public static readonly Guid Guard = new Guid("0197a000-0000-7000-8000-000000000401");
        public static readonly Guid GateGuard = new Guid("0197a000-0000-7000-8000-000000000402");
        public static readonly Guid Gate = new Guid("0197a000-0000-7000-8000-000000000101");
        public static readonly Guid Forge = new Guid("0197a000-0000-7000-8000-000000000102");
        public static readonly Guid Bed = new Guid("0197a000-0000-7000-8000-000000000103");

        public readonly FakeLoader Loader = new FakeLoader();
        public readonly CollectingNpcLog Log = new CollectingNpcLog();
        public readonly List<Object> Made = new List<Object>();
        public readonly NpcCatalog Catalog;
        public readonly NpcDatabase Database;
        public readonly NpcWorld World;
        public double Now;

        public NpcBrainRig()
        {
            GameProbe.Reset();
            using (var file = LoreBuildFile.Open(BuildPath))
            {
                var m = file.Manifest;
                Catalog = ScriptableObject.CreateInstance<NpcCatalog>();
                Catalog.Populate(m.projectId, m.projectName, m.npc.hash, m.baseLanguage, file.Read(m.npc.catalog));
            }
            Loader.Assets[LoremanNames.NpcCatalogAddress(Project)] = Catalog;
            Database = new NpcDatabase(Loader, new NoNpcTexts());
            Assert.IsTrue(Database.InitializeAsync().Wait(TimeSpan.FromSeconds(5)));
            var registry = new NpcRegistry();
            NpcActionRegistry.Register(registry, Database.DataOf(Project), Log);
            World = new NpcWorld(registry, Log);
            World.UseQuests(NewJournal());
        }

        /// <summary>The quests of the fixture build: the brain of the guard asks about one of them.</summary>
        public static QuestJournal NewJournal()
        {
            using (var file = LoreBuildFile.Open(BuildPath)) return new QuestJournal(QuestsReader.Read(file.Read(file.Manifest.quests.catalog)).Chains);
        }

        public GameObject Make(string name, Vector3 at = default)
        {
            var made = new GameObject(name);
            made.transform.position = at;
            Made.Add(made);
            return made;
        }

        /// <summary>An object with a brain and a body, ready to be attached (not yet).</summary>
        public NpcBrain Brain(Guid npc, string id = "guard-1", bool body = true, Vector3 at = default, bool bindMarkers = true)
        {
            var go = Make("NPC " + id, at);
            if (body) go.AddComponent<TransformMovement>();
            var brain = go.AddComponent<NpcBrain>();
            brain.Npc = new NpcReference(npc);
            brain.SetInstanceId(id);
            brain.UseWorld(World, Database);
            // the places its brain sends it to are the NPC itself, so that a walk never fails for want of one (it never arrives either, unless the test steps the body)
            if (body && bindMarkers)
                foreach (var marker in new[] { Gate, Forge, Bed }) brain.Bind(new NpcMarkerId(marker), go.transform);
            return brain;
        }

        public void Tick(double seconds = 0.1, TransformMovement body = null)
        {
            Now += seconds;
            World.Update(Now);
            if (body != null) body.Step((float)seconds);
        }

        public void Dispose()
        {
            foreach (var made in Made)
                if (made != null) UnityEngine.Object.DestroyImmediate(made);
            Database.Dispose();
            UnityEngine.Object.DestroyImmediate(Catalog);
        }
    }

    /// <summary>The component of a scene: it spawns the NPC of Loreman with its id, class, parameters and body, binds markers to objects, and sends events; what it does is tested here without Addressables.</summary>
    public class NpcBrainTests
    {
        private NpcBrainRig _rig;

        [SetUp]
        public void SetUp()
        {
            NpcWorlds.Release();
            NpcWorlds.UseSharedQuests = false; // the quests of the project are not what these tests are about (and there is no Addressables here)
            _rig = new NpcBrainRig();
        }

        [TearDown]
        public void TearDown()
        {
            NpcWorlds.Release();
            NpcWorlds.UseSharedQuests = true;
            _rig.Dispose();
        }

        // ── spawning ──

        [Test]
        public void A_brain_spawns_the_NPC_of_Loreman_with_its_id_the_class_Loreman_names_and_the_body_of_its_object()
        {
            var brain = _rig.Brain(NpcBrainRig.Guard, "guard-1");
            var spawned = 0;
            var events = 0;
            brain.Spawned += _ => spawned++;
            brain.OnSpawned.AddListener(() => events++);

            var instance = brain.Attach(_rig.Database, _rig.World);

            Assert.IsNotNull(instance);
            Assert.AreSame(instance, brain.Instance);
            Assert.IsTrue(brain.IsSpawned);
            Assert.AreEqual("guard-1", instance.Id);
            Assert.AreEqual(NpcBrainRig.Guard, instance.NpcId);
            Assert.AreSame(brain, instance.UserData, "the actions find the object by it");
            Assert.AreSame(brain.GetComponent<TransformMovement>(), instance.Movement, "the body found on the object");
            Assert.AreEqual(NpcTickClass.Near, instance.TickClass, "what Loreman says for the NPC");
            Assert.AreEqual(NpcTickClass.Near, brain.TickClass);
            Assert.AreSame(_rig.World, brain.World);
            Assert.AreEqual(NpcBrainRig.Guard, brain.Definition.Id);
            Assert.AreEqual(1, spawned);
            Assert.AreEqual(1, events);
            Assert.AreSame(instance, _rig.World.Find("guard-1"));
            Assert.IsTrue(instance.TryGetPosition(out _), "the movement of the body tells where it is");
        }

        [Test]
        public void The_class_it_starts_in_is_the_one_of_the_component_when_it_says_so_and_Active_when_Loreman_names_none()
        {
            var far = _rig.Brain(NpcBrainRig.Guard, "far");
            far.StartClass = NpcStartClass.Far;
            Assert.AreEqual(NpcTickClass.Far, far.Attach(_rig.Database, _rig.World).TickClass);

            var beggar = _rig.Brain(new Guid("0197a000-0000-7000-8000-000000000404"), "beggar");
            Assert.AreEqual(NpcTickClass.Active, beggar.Attach(_rig.Database, _rig.World).TickClass);

            far.TickClass = NpcTickClass.Asleep; // set from outside while it runs
            Assert.AreEqual(NpcTickClass.Asleep, far.Instance.TickClass);
            Assert.AreEqual(NpcStartClass.Asleep, far.StartClass, "and remembered for the next spawn");
        }

        [Test]
        public void An_NPC_that_is_not_picked_or_is_not_in_the_project_spawns_nothing_and_says_why()
        {
            var empty = _rig.Brain(Guid.Empty, "none");
            LogAssert.Expect(LogType.Warning, new Regex("no NPC picked"));
            Assert.IsNull(empty.Attach(_rig.Database, _rig.World));

            var lost = _rig.Brain(Guid.NewGuid(), "lost");
            LogAssert.Expect(LogType.Error, new Regex("is not in the project"));
            Assert.IsNull(lost.Attach(_rig.Database, _rig.World));
            Assert.IsFalse(lost.IsSpawned);
            Assert.AreEqual(0, _rig.World.Instances.Count);
        }

        [Test]
        public void Taking_the_brain_out_removes_the_NPC_from_the_world_and_it_can_be_spawned_again()
        {
            var brain = _rig.Brain(NpcBrainRig.Guard, "guard-1");
            var despawned = 0;
            brain.Despawned += _ => despawned++;
            var first = brain.Attach(_rig.Database, _rig.World);
            _rig.Tick(0);
            Assert.IsTrue(first.IsActive("Patrol"));

            brain.Detach();
            Assert.IsTrue(first.IsRemoved);
            Assert.IsNull(brain.Instance);
            Assert.IsNull(_rig.World.Find("guard-1"));
            Assert.AreEqual(1, despawned);
            brain.Detach(); // twice does nothing
            Assert.AreEqual(1, despawned);

            var second = brain.Attach(_rig.Database, _rig.World);
            Assert.AreNotSame(first, second);
            Assert.AreEqual("guard-1", second.Id, "the same id: a saved game finds it again");
            _rig.Tick(0);
            Assert.IsTrue(second.IsActive("Patrol"), "the brain starts anew");
        }

        [Test]
        public void An_instance_id_that_another_NPC_of_the_world_has_is_replaced_for_the_run_with_a_warning()
        {
            var one = _rig.Brain(NpcBrainRig.Guard, "same");
            var two = _rig.Brain(NpcBrainRig.Guard, "same");
            one.Attach(_rig.Database, _rig.World);
            LogAssert.Expect(LogType.Warning, new Regex("instance id same"));
            var second = two.Attach(_rig.Database, _rig.World);
            Assert.AreNotEqual("same", second.Id);
            Assert.AreEqual("same", two.InstanceId, "what is kept in the scene is not touched");
            Assert.AreEqual(2, _rig.World.Instances.Count);

            var unnamed = _rig.Brain(NpcBrainRig.Guard, "");
            Assert.IsFalse(string.IsNullOrEmpty(unnamed.Attach(_rig.Database, _rig.World).Id), "no id: one is made for the run");
        }

        // ── parameters ──

        private BrainVariable Variable(string name) => _rig.Database.Get(NpcBrainRig.Guard).Program.Variable(_rig.Database.Get(NpcBrainRig.Guard).Program.FindVariable(name));

        [Test]
        public void The_values_of_the_component_replace_the_ones_of_Loreman_for_this_NPC_only()
        {
            var overridden = _rig.Brain(NpcBrainRig.Guard, "a");
            overridden.Parameters.Add(NpcParamOverride.Of(Variable("gate"), NpcValue.Marker(NpcBrainRig.Bed)));
            overridden.Parameters.Add(NpcParamOverride.Of(Variable("alert"), NpcValue.Bool(true)));
            var plain = _rig.Brain(NpcBrainRig.Guard, "b");

            var one = overridden.Attach(_rig.Database, _rig.World);
            var two = plain.Attach(_rig.Database, _rig.World);

            Assert.AreEqual(NpcBrainRig.Bed, one.Get("gate").AsId);
            Assert.IsTrue(one.Get("alert").AsBool);
            Assert.AreEqual(NpcBrainRig.Gate, two.Get("gate").AsId);
            Assert.IsFalse(two.Get("alert").AsBool);

            var guard = _rig.Brain(NpcBrainRig.Guard, "walker", false);
            guard.Parameters.Add(NpcParamOverride.Of(Variable("gate"), NpcValue.Marker(NpcBrainRig.Bed)));
            var targets = new List<Guid>();
            var legs = new GateLegs(targets);
            guard.Movement = legs;
            guard.Attach(_rig.Database, _rig.World);
            _rig.Tick(0);
            CollectionAssert.AreEqual(new[] { NpcBrainRig.Bed }, targets, "the brain walks to the marker the component gave");
        }

        private sealed class GateLegs : IMovement
        {
            private readonly List<Guid> _targets;

            public GateLegs(List<Guid> targets) { _targets = targets; }

            public MoveHandle MoveTo(in MoveTarget target, in MoveOptions options)
            {
                _targets.Add(target.Marker);
                return new MoveHandle(_targets.Count);
            }

            public MoveState StateOf(MoveHandle handle) => MoveState.Moving;

            public void Stop(MoveHandle handle) { }
        }

        [Test]
        public void An_override_whose_variable_is_gone_or_changed_type_is_told_and_passed_over_and_one_whose_key_is_gone_is_found_by_name()
        {
            var definition = _rig.Database.Get(NpcBrainRig.Guard);
            var log = new CollectingNpcLog();
            var gate = Variable("gate");
            var stale = JsonUtility.FromJson<NpcParamOverride>("{\"key\":12345,\"name\":\"nothing\",\"type\":14,\"idValue\":\"" + NpcBrainRig.Forge + "\"}");
            var renamedKey = JsonUtility.FromJson<NpcParamOverride>("{\"key\":12345,\"name\":\"gate\",\"type\":14,\"idValue\":\"" + NpcBrainRig.Forge + "\"}");
            var wrongType = JsonUtility.FromJson<NpcParamOverride>("{\"key\":" + gate.Key + ",\"name\":\"gate\",\"type\":2,\"intValue\":5}");
            var noValue = JsonUtility.FromJson<NpcParamOverride>("{\"key\":" + gate.Key + ",\"name\":\"gate\",\"type\":14,\"idValue\":\"not an id\"}");

            var spawn = definition.NewSpawn();
            var applied = NpcBrainSetup.ApplyOverrides(definition, spawn, new[] { stale, wrongType, noValue, null, renamedKey }, log, "guard");
            var instance = _rig.World.Spawn(definition.Program, spawn);

            Assert.AreEqual(1, applied);
            Assert.AreEqual(NpcBrainRig.Forge, instance.Get("gate").AsId, "the copy of a project has other keys: the name finds it");
            Assert.AreEqual(4, log.Warnings.Count, string.Join("\n", log.Warnings));
            StringAssert.Contains("no such variable", log.Warnings[0]);
            StringAssert.Contains("is a Marker", log.Warnings[1] + log.Warnings[2] + log.Warnings[3]);
            Assert.That(log.Warnings.Any(w => w.Contains("by name, not by key")));
            Assert.That(log.Warnings.Any(w => w.Contains("no value that can be used")));
        }

        [Test]
        public void An_override_keeps_a_value_of_every_type_that_can_be_given_and_refuses_a_line()
        {
            NpcParamOverride Make(NpcValueType type, NpcValue value) =>
                NpcParamOverride.Of(new BrainVariable { Key = 77, Name = "v", Path = "v", Type = type, Scope = NpcScope.Param }, value);

            var entity = new GameObject("entity");
            _rig.Made.Add(entity);
            var cases = new (NpcValueType Type, NpcValue Value)[]
            {
                (NpcValueType.Bool, NpcValue.Bool(true)), (NpcValueType.Int, NpcValue.Int(-4)), (NpcValueType.Enum, NpcValue.Enum(2)), (NpcValueType.Float, NpcValue.Float(1.5f)),
                (NpcValueType.Duration, NpcValue.Duration(2.5f)), (NpcValueType.Text, NpcValue.Text("hi")), (NpcValueType.Position, NpcValue.Position(1, 2, 3)),
                (NpcValueType.Marker, NpcValue.Marker(NpcBrainRig.Gate)), (NpcValueType.Quest, NpcValue.Quest(Guid.NewGuid())), (NpcValueType.Npc, NpcValue.Zero(NpcValueType.Npc)),
                (NpcValueType.Entity, NpcValue.Entity(entity)),
            };
            foreach (var (type, value) in cases)
            {
                var made = Make(type, value);
                Assert.IsNotNull(made, type.ToString());
                Assert.AreEqual(type, made.Type);
                Assert.IsTrue(made.TryGetValue(out var read), type.ToString());
                Assert.AreEqual(value, read, type.ToString());
                if (type != NpcValueType.Entity) Assert.AreEqual(value, JsonRoundTrip(made).TryGetValue(out var again) ? again : default, type + " survives the serialization of the scene");
            }
            Assert.IsFalse(NpcParamOverride.IsSupported(NpcValueType.Line));
            Assert.IsNull(Make(NpcValueType.Line, NpcValue.Line(TextKey.None)));
        }

        private static NpcParamOverride JsonRoundTrip(NpcParamOverride item) => JsonUtility.FromJson<NpcParamOverride>(JsonUtility.ToJson(item));

        // ── markers ──

        [Test]
        public void A_marker_bound_on_the_NPC_is_its_place_before_the_markers_of_the_scene_and_the_nearest_of_those_is_taken()
        {
            var brain = _rig.Brain(NpcBrainRig.Guard, "g", true, Vector3.zero, bindMarkers: false);
            var mine = _rig.Make("my gate", new Vector3(50, 0, 0)).transform;
            var farForge = _rig.Make("far forge", new Vector3(100, 0, 0));
            var nearForge = _rig.Make("near forge", new Vector3(5, 0, 0));
            farForge.AddComponent<NpcMarker>().Marker = new NpcMarkerReference(NpcBrainRig.Forge);
            nearForge.AddComponent<NpcMarker>().Marker = new NpcMarkerReference(NpcBrainRig.Forge);
            var gateMarker = _rig.Make("global gate", new Vector3(-9, 0, 0));
            gateMarker.AddComponent<NpcMarker>().Marker = new NpcMarkerReference(NpcBrainRig.Gate);

            Assert.IsTrue(brain.TryResolveMarker(NpcBrainRig.Forge, out var forge));
            Assert.AreSame(nearForge.transform, forge);
            Assert.IsTrue(brain.TryResolveMarker(NpcBrainRig.Gate, out var global));
            Assert.AreSame(gateMarker.transform, global);
            Assert.IsFalse(brain.TryResolveMarker(NpcBrainRig.Bed, out var none));
            Assert.IsNull(none);

            brain.Bind(new NpcMarkerId(NpcBrainRig.Gate), mine);
            Assert.IsTrue(brain.TryResolveMarker(NpcBrainRig.Gate, out var bound));
            Assert.AreSame(mine, bound);
            var other = _rig.Make("other gate").transform;
            brain.Bind(new NpcMarkerId(NpcBrainRig.Gate), other);
            Assert.AreEqual(1, brain.Markers.Count, "a marker is bound once");
            Assert.IsTrue(brain.TryResolveMarker(NpcBrainRig.Gate, out var replaced));
            Assert.AreSame(other, replaced);

            nearForge.GetComponent<NpcMarker>().enabled = false;
            Assert.IsTrue(brain.TryResolveMarker(NpcBrainRig.Forge, out var next));
            Assert.AreSame(farForge.transform, next, "a disabled marker is not a place");
            farForge.GetComponent<NpcMarker>().Marker = new NpcMarkerReference(NpcBrainRig.Bed);
            Assert.IsFalse(NpcMarker.Exists(NpcBrainRig.Forge), "a marker that was given another id is listed under it");
            Assert.IsTrue(NpcMarker.Exists(NpcBrainRig.Bed));
        }

        [Test]
        public void The_simple_body_walks_to_a_marker_an_object_or_a_point_and_tells_how_it_went()
        {
            var brain = _rig.Brain(NpcBrainRig.Guard, "g", true, Vector3.zero, bindMarkers: false);
            var body = brain.GetComponent<TransformMovement>();
            body.Speed = 10f;
            var place = _rig.Make("place", new Vector3(10, 0, 0));
            brain.Bind(new NpcMarkerId(NpcBrainRig.Gate), place.transform);

            var toMarker = body.MoveTo(MoveTarget.From(NpcValue.Marker(NpcBrainRig.Gate)), default(MoveOptions));
            Assert.AreEqual(MoveState.Moving, body.StateOf(toMarker));
            Assert.IsTrue(body.enabled, "it has an Update only while it moves");
            body.Step(0.5f);
            Assert.AreEqual(5f, body.transform.position.x, 1e-3f);
            Assert.AreEqual(MoveState.Moving, body.StateOf(toMarker));
            body.Step(0.6f);
            Assert.AreEqual(MoveState.Arrived, body.StateOf(toMarker));
            Assert.IsFalse(body.enabled);
            Assert.AreEqual(10f, body.transform.position.x, 1e-3f);

            var toPoint = body.MoveTo(MoveTarget.From(NpcValue.Position(10, 0, 4)), new MoveOptions(2f));
            Assert.AreEqual(MoveState.Failed, body.StateOf(toMarker), "an old ticket is for an old movement");
            body.Step(1f);
            Assert.AreEqual(2f, body.transform.position.z, 1e-3f, "the speed the brain asked for");
            body.Stop(toPoint);
            Assert.AreEqual(MoveState.Failed, body.StateOf(toPoint));
            Assert.IsFalse(body.enabled);

            var follow = _rig.Make("follow", new Vector3(10, 0, 20));
            var toObject = body.MoveTo(MoveTarget.From(NpcValue.Entity(follow)), new MoveOptions(100f));
            body.Step(0.05f);
            follow.transform.position = new Vector3(0, 0, 0); // it moved: the NPC goes where it is now
            body.Step(1f);
            Assert.AreEqual(MoveState.Arrived, body.StateOf(toObject));
            Assert.AreEqual(0f, body.transform.position.x, 1e-3f);

            LogAssert.Expect(LogType.Warning, new Regex("neither bound"));
            var nowhere = body.MoveTo(MoveTarget.From(NpcValue.Marker(NpcBrainRig.Bed)), default(MoveOptions));
            Assert.AreEqual(MoveState.Failed, body.StateOf(nowhere));
            LogAssert.Expect(LogType.Warning, new Regex("not a Transform"));
            Assert.AreEqual(MoveState.Failed, body.StateOf(body.MoveTo(MoveTarget.From(NpcValue.Entity("a string")), default(MoveOptions))));
        }

        [Test]
        public void The_simple_body_tells_how_long_the_way_takes_so_that_an_NPC_that_sleeps_is_woken_when_it_arrives()
        {
            var go = _rig.Make("walker", Vector3.zero);
            var body = go.AddComponent<TransformMovement>();
            body.Speed = 3f;
            var b = new BrainBuilder("Walker");
            var walk = b.State("Walk").MoveTo(new NpcPosition(30, 0, 0));
            var there = b.State("There").Wait(1000f);
            walk.OnSuccess(there);
            b.Start(walk);
            var npc = _rig.World.Spawn(b.Build(), new NpcSpawn { Movement = body, TickClass = NpcTickClass.Asleep });

            var ticks = 0;
            var arrivedAt = -1.0;
            for (var i = 0; i < 200; i++)
            {
                _rig.Tick(0.0731, body);
                ticks += _rig.World.LastTicked;
                if (arrivedAt < 0 && npc.IsActive("There")) arrivedAt = _rig.Now;
            }
            Assert.That(arrivedAt, Is.InRange(9.9, 11.5), "ten seconds of walking at three a second");
            Assert.LessOrEqual(ticks, 6, "it slept on the way and was woken for the arrival");
            Assert.IsTrue(float.IsPositiveInfinity(body.SecondsLeft(new MoveHandle(99))));
            var follow = _rig.Make("follow", new Vector3(5, 0, 5));
            var handle = body.MoveTo(MoveTarget.From(NpcValue.Entity(follow)), default(MoveOptions));
            Assert.IsTrue(float.IsPositiveInfinity(body.SecondsLeft(handle)), "a target that moves cannot be told how long it takes");
        }

        [Test]
        public void The_same_table_of_classes_again_is_nothing_even_after_the_world_was_made()
        {
            NpcWorlds.UseTables(NpcActionRegistry.Actions, NpcActionRegistry.Queries);
            NpcWorlds.Use(NpcWorlds.CreateWorld(_rig.Database, _rig.Log));
            NpcWorlds.UseTables(NpcActionRegistry.Actions, NpcActionRegistry.Queries); // a scene that is loaded twice says it twice: no error is logged (the test would fail on one)
            Assert.IsEmpty(_rig.Log.Errors);
        }

        [Test]
        public void A_quest_adapter_that_could_not_start_may_try_again()
        {
            using (var quests = QuestTestWorld.Create())
            {
                quests.Quests.Dispose(); // loading a system that is gone fails
                var adapter = _rig.Make("adapter").AddComponent<NpcQuestAdapter>();
                adapter.Use(quests.Quests, _rig.World);
                LogAssert.Expect(LogType.Exception, new Regex("ObjectDisposedException"));
                adapter.Activate();
                Assert.IsFalse(adapter.IsActive, "it is not left thinking it works");
            }
        }

        [Test]
        public void A_prefab_asset_gets_no_instance_id_from_the_editor()
        {
            var made = _rig.Make("to be a prefab");
            var original = made.AddComponent<NpcBrain>();
            original.SetInstanceId("");
            const string path = "Assets/NpcBrainTestPrefab.prefab";
            var asset = UnityEditor.PrefabUtility.SaveAsPrefabAsset(made, path);
            try
            {
                var inAsset = asset.GetComponent<NpcBrain>();
                Assert.IsFalse(inAsset.EnsureEditorId());
                Assert.IsEmpty(inAsset.InstanceId);
            }
            finally
            {
                UnityEditor.AssetDatabase.DeleteAsset(path);
            }
        }

        [Test]
        public void The_guard_of_the_build_walks_between_the_objects_of_the_scene_with_nothing_but_the_components()
        {
            var brain = _rig.Brain(NpcBrainRig.Guard, "g", true, Vector3.zero, bindMarkers: false);
            var body = brain.GetComponent<TransformMovement>();
            body.Speed = 20f;
            var gate = _rig.Make("gate", new Vector3(10, 0, 0)).transform;
            var forge = _rig.Make("forge", new Vector3(10, 0, 30)).transform;
            brain.Bind(new NpcMarkerId(NpcBrainRig.Gate), gate);
            brain.Bind(new NpcMarkerId(NpcBrainRig.Forge), forge);
            var entered = new List<string>();
            brain.OnStateEntered.AddListener(entered.Add);
            var instance = brain.Attach(_rig.Database, _rig.World);

            var atGate = false;
            var atForge = false;
            for (var i = 0; i < 1500 && !atForge; i++)
            {
                _rig.Tick(0.1, body);
                if (instance.IsActive("Patrol/Rest") && Vector3.Distance(body.transform.position, gate.position) < 0.2f) atGate = true;
                if (atGate && Vector3.Distance(body.transform.position, forge.position) < 0.2f) atForge = true;
            }
            Assert.IsTrue(atGate, "rested at the gate");
            Assert.IsTrue(atForge, "and then walked to the forge");
            Assert.Contains("Patrol", entered);
            Assert.Contains("Patrol/Rest", entered);
            Assert.IsEmpty(_rig.Log.Errors);
            Assert.IsEmpty(_rig.Log.Warnings);
        }

        // ── events ──

        [Test]
        public void An_event_is_sent_by_its_name_by_its_type_or_as_a_typed_struct_and_reaches_a_brain_that_listens()
        {
            var brain = _rig.Brain(NpcBrainRig.Guard, "g", false);
            brain.Movement = new GateLegs(new List<Guid>());
            Assert.IsFalse(brain.Send("Alarm"), "not spawned: nobody to send to");
            var instance = brain.Attach(_rig.Database, _rig.World);
            _rig.Tick(0);
            Assert.IsFalse(instance.Get("alert").AsBool);

            Assert.IsTrue(brain.Send("Alarm"));
            _rig.Tick(1);
            Assert.IsTrue(instance.Get("alert").AsBool, "the alarm brought the NPC to the state that sets it");

            Assert.IsTrue(brain.Send(new AlarmEvent(true)));
            _rig.Tick(1);
            Assert.IsTrue(instance.Get("lastLoud").AsBool, "a typed event carries its fields");

            Assert.IsTrue(brain.Send(_rig.Database.Events.First(e => e.Name == "PlayerTalks")));
            _rig.Tick(1);
            Assert.IsTrue(instance.IsActive("Chat"));
            LogAssert.Expect(LogType.Warning, new Regex("no NPC event named “Shout”"));
            Assert.IsFalse(brain.Send("Shout"));
            Assert.IsFalse(brain.Send(NpcBuiltinEvents.QuestChanged.Name), "a built-in event: the brain does not listen");
        }

        // ── ids in the editor ──

        [Test]
        public void The_editor_gives_a_new_object_an_id_and_a_copy_of_it_another_one()
        {
            var original = _rig.Make("original").AddComponent<NpcBrain>();
            original.EnsureEditorId();
            Assert.IsTrue(Guid.TryParse(original.InstanceId, out _), original.InstanceId);
            var id = original.InstanceId;
            Assert.IsFalse(original.EnsureEditorId(), "it keeps the id it has");
            Assert.AreEqual(id, original.InstanceId);

            var copy = Object.Instantiate(original.gameObject).GetComponent<NpcBrain>();
            _rig.Made.Add(copy.gameObject);
            copy.SetInstanceId(id); // a copy has what the original had
            Assert.IsTrue(copy.EnsureEditorId());
            Assert.AreNotEqual(id, copy.InstanceId);
            Assert.IsFalse(original.EnsureEditorId());
            Assert.AreEqual(id, original.InstanceId);
        }

        // ── the world of the game ──

        [Test]
        public void The_default_world_has_the_classes_of_the_game_the_runner_ticks_it_and_it_is_made_once()
        {
            var made = new List<NpcWorld>();
            NpcWorlds.Created += made.Add;
            try
            {
                NpcWorlds.UseTables(NpcActionRegistry.Actions, NpcActionRegistry.Queries);
                NpcWorlds.UseTables(NpcActionRegistry.Actions, NpcActionRegistry.Queries); // twice: the same classes
                LoremanNpcs.Use(_rig.Database);
                var world = NpcWorlds.GetAsync().Result;

                Assert.AreSame(world, NpcWorlds.GetAsync().Result);
                Assert.AreSame(world, NpcWorlds.Default);
                CollectionAssert.AreEqual(new[] { world }, made);
                CollectionAssert.AreEqual(new[] { world }, NpcWorlds.All);

                GameProbe.Night = true;
                var definition = _rig.Database.Get(NpcBrainRig.Guard);
                var spawn = definition.NewSpawn();
                spawn.Movement = new GateLegs(new List<Guid>());
                var guard = world.Spawn(definition.Program, spawn);
                world.UseQuests(NpcBrainRig.NewJournal());
                NpcWorlds.Tick(0);
                NpcWorlds.Tick(1);
                Assert.IsTrue(guard.IsActive("Sleep"), "the table of classes was bound: the query and the action of the game work");
                Assert.AreEqual(1, world.Now);
            }
            finally
            {
                NpcWorlds.Created -= made.Add;
                LoremanNpcs.Release();
            }
        }

        [Test]
        public void The_default_world_waits_for_the_shared_quests_and_uses_them()
        {
            using (var quests = QuestTestWorld.Create())
            {
                NpcWorlds.UseSharedQuests = true;
                LoremanQuests.Use(quests.Quests);
                LoremanNpcs.Use(_rig.Database);
                try
                {
                    var world = NpcWorlds.GetAsync().Result;
                    Assert.AreSame(quests.Quests, world.Quests, "a condition on a quest is not false for want of the quests");
                    Assert.IsNotNull(world.QuestStates);
                    Assert.IsTrue(world.QuestStates.TryGetQuestState(QuestFixture.FindKey, out var state));
                    Assert.AreEqual(QuestState.Locked, state);
                }
                finally
                {
                    LoremanNpcs.Release();
                    LoremanQuests.Release();
                }
            }
        }

        [Test]
        public void A_world_made_without_a_table_of_classes_says_what_to_do()
        {
            var log = new CollectingNpcLog();
            var world = NpcWorlds.CreateWorld(_rig.Database, log);
            Assert.IsNotNull(world);
            Assert.AreEqual(1, log.Warnings.Count);
            StringAssert.Contains("NpcWorlds.UseTables", log.Warnings[0]);
            Assert.IsEmpty(NpcWorlds.All, "a world made is not ticked until it is given");

            NpcWorlds.Add(world);
            NpcWorlds.Use(world);
            Assert.AreSame(world, NpcWorlds.Default);
            NpcWorlds.Remove(world);
            Assert.IsNull(NpcWorlds.Default);
            Assert.IsEmpty(NpcWorlds.All);
        }

        [Test]
        public void Classes_given_after_the_world_was_made_are_told_not_to_reach_it()
        {
            NpcWorlds.Use(NpcWorlds.CreateWorld(_rig.Database, _rig.Log));
            LogAssert.Expect(LogType.Error, new Regex("after the world of the NPCs was made"));
            NpcWorlds.UseTables(NpcActionRegistry.Actions, NpcActionRegistry.Queries);
        }

        [Test]
        public void Asking_for_the_world_can_be_given_up_without_stopping_the_loading()
        {
            // no context to come back to: what waits for a task goes on where the task is finished, so no frames have to pass
            var previous = System.Threading.SynchronizationContext.Current;
            System.Threading.SynchronizationContext.SetSynchronizationContext(null);
            try
            {
                var gate = new TaskCompletionSource<bool>();
                _rig.Loader.Gate = gate;
                LoremanNpcs.Use(new NpcDatabase(_rig.Loader, new NoNpcTexts()));
                var cancel = new System.Threading.CancellationTokenSource();
                var giver = NpcWorlds.GetAsync(cancel.Token);
                var waiter = NpcWorlds.GetAsync();
                cancel.Cancel();
                Assert.IsTrue(giver.IsCanceled, "the caller that gave up is told so: " + giver.Status);
                Assert.IsFalse(waiter.IsCompleted, "the loading goes on");
                Assert.IsNull(NpcWorlds.Default);

                LogAssert.Expect(LogType.Warning, new Regex("NpcWorlds.UseTables"));
                gate.SetResult(true);
                Assert.IsTrue(waiter.IsCompletedSuccessfully, waiter.Status.ToString());
                Assert.AreSame(NpcWorlds.Default, waiter.Result);
                Assert.AreEqual(1, NpcWorlds.All.Count, "one world, however many asked");
                Assert.AreSame(waiter.Result, NpcWorlds.GetAsync().Result);
            }
            finally
            {
                System.Threading.SynchronizationContext.SetSynchronizationContext(previous);
                LoremanNpcs.Release();
            }
        }

        // ── adapters ──

        private static BrainProgram Listener(NpcEventType type, out NpcVar subject, out NpcVar detail)
        {
            var b = new BrainBuilder("Listener");
            subject = b.Memory("subject", NpcValue.Zero(type.Fields[0].Type));
            detail = b.Memory("detail", NpcValue.Zero(type.Fields[1].Type));
            var idle = b.State("Idle").Wait(1000f);
            var heard = b.State("Heard").Wait(1000f);
            b.Any(heard).On(type).Set(subject, NpcArg.Field(type.Fields[0].Name)).Set(detail, NpcArg.Field(type.Fields[1].Name));
            b.Start(idle);
            return b.Build();
        }

        [Test]
        public void The_quests_and_dialogues_are_sent_to_the_NPCs_as_the_events_the_package_knows_with_their_fields()
        {
            var forwarder = new NpcEventForwarder();
            var quest = Listener(NpcBuiltinEvents.QuestChanged, out var subject, out var detail);
            var npc = _rig.World.Spawn(quest);
            _rig.Tick(0);
            var id = Guid.NewGuid();
            Assert.AreEqual(1, forwarder.QuestChanged(_rig.World, id, QuestState.Completed));
            _rig.Tick();
            Assert.IsTrue(npc.IsActive("Heard"));
            Assert.AreEqual(id, npc.Get(subject).AsId);
            Assert.AreEqual((int)QuestState.Completed, npc.Get(detail).AsInt);

            var dialogue = Listener(NpcBuiltinEvents.DialogueEnded, out var which, out var completed);
            var listener = _rig.World.Spawn(dialogue);
            _rig.Tick();
            var talk = Guid.NewGuid();
            Assert.AreEqual(1, forwarder.DialogueEnded(_rig.World, talk, true), "the first NPC does not listen for this");
            _rig.Tick();
            Assert.IsTrue(listener.IsActive("Heard"));
            Assert.AreEqual(talk, listener.Get(which).AsId);
            Assert.IsTrue(listener.Get(completed).AsBool);

            Assert.AreEqual(0, forwarder.QuestChanged(null, id, QuestState.Active), "no world yet: nobody to tell");
        }

        [Test]
        public void The_quest_adapter_forwards_what_the_quest_system_reports_and_stops_when_it_is_switched_off()
        {
            using (var quests = QuestTestWorld.Create())
            {
                var program = Listener(NpcBuiltinEvents.QuestChanged, out var subject, out var detail);
                var npc = _rig.World.Spawn(program);
                _rig.Tick(0);
                var adapter = _rig.Make("adapter").AddComponent<NpcQuestAdapter>();
                adapter.Use(quests.Quests, _rig.World);
                adapter.Attach(quests.Quests);

                Assert.IsTrue(quests.Quests.StartChain(QuestFixture.MainChain));
                _rig.Tick();
                Assert.IsTrue(npc.IsActive("Heard"), "the first quest of the chain became active");
                Assert.AreEqual(QuestFixture.FindKey, npc.Get(subject).AsId);
                Assert.AreEqual((int)QuestState.Active, npc.Get(detail).AsInt);

                adapter.Deactivate();
                npc.Restart();
                _rig.Tick();
                Assert.IsTrue(npc.IsActive("Idle"));
                Assert.IsTrue(quests.Quests.CompleteQuest(QuestFixture.FindKey));
                _rig.Tick();
                Assert.IsTrue(npc.IsActive("Idle"), "the adapter is off");
            }
        }

        [Test]
        public void A_hearing_radius_keeps_a_dialogue_from_NPCs_that_are_too_far_to_hear_it()
        {
            var program = Listener(NpcBuiltinEvents.DialogueEnded, out _, out _);
            var near = _rig.World.Spawn(program, new NpcSpawn { Movement = new NpcBodylessMovement(_rig.World, null, new NpcPosition(2, 0, 0)) });
            var far = _rig.World.Spawn(program, new NpcSpawn { Movement = new NpcBodylessMovement(_rig.World, null, new NpcPosition(40, 0, 0)) });
            _rig.Tick(0);

            var adapter = _rig.Make("adapter").AddComponent<NpcDialogueAdapter>();
            adapter.Use(_rig.World);
            adapter.HearingRadius = 10f;
            adapter.HandleEnded(Guid.NewGuid(), false);
            _rig.Tick();
            Assert.IsTrue(near.IsActive("Heard"));
            Assert.IsFalse(far.IsActive("Heard"));

            adapter.HearingRadius = 0f;
            adapter.HandleEnded(Guid.NewGuid(), true);
            _rig.Tick();
            Assert.IsTrue(far.IsActive("Heard"), "no radius: everybody hears");
            LogAssert.Expect(LogType.Warning, new Regex("has no Dialogue Player"));
            adapter.Attach(null);
        }

        [Test]
        public void The_NPC_of_Loreman_says_which_markers_it_needs_and_how_the_ones_an_instance_gives_change_that()
        {
            var guard = _rig.Database.Get(NpcBrainRig.Guard);
            CollectionAssert.AreEquivalent(new[] { NpcBrainRig.Gate, NpcBrainRig.Forge }, guard.FindMarkers());
            CollectionAssert.AreEquivalent(new[] { NpcBrainRig.Bed, NpcBrainRig.Forge }, _rig.Database.Get(NpcBrainRig.GateGuard).FindMarkers());
            var given = new Dictionary<long, NpcValue> { { Variable("gate").Key, NpcValue.Marker(NpcBrainRig.Bed) } };
            CollectionAssert.AreEquivalent(new[] { NpcBrainRig.Bed, NpcBrainRig.Forge }, guard.FindMarkers(given));
        }
    }
}
