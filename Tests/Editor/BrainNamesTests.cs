using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Loreman.Dialogues.Editor;
using Loreman.Items;
using Loreman.Npc;
using Loreman.Quests;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.Localization;
using UnityEngine;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace Loreman.Dialogues.Tests
{
    /// <summary>The names the Brain Monitor shows instead of ids: in the sentences of the core, in the window, and where they come from (the imported catalogs, read once until something is imported).</summary>
    public class BrainNamesTests
    {
        private static readonly Guid Ring = new Guid("01a1a892-0000-7000-8000-000000000001");
        private static readonly Guid Other = new Guid("02b2b892-0000-7000-8000-000000000002");
        private static readonly Guid Chain = new Guid("03c3c892-0000-7000-8000-000000000003");
        private static readonly Guid Apple = new Guid("04d4d892-0000-7000-8000-000000000004");

        private readonly List<Object> _made = new List<Object>();

        private static string Names(NpcValue value) =>
            value.AsId == Ring ? "The lost ring" : value.AsId == Other ? "Another quest" : value.AsId == Chain ? "Village troubles" : value.AsId == Apple ? "Apple" : null;

        [SetUp]
        public void SetUp() => NpcWorldRegistry.Clear();

        [TearDown]
        public void TearDown()
        {
            foreach (var made in _made)
                if (made != null) Object.DestroyImmediate(made);
            _made.Clear();
            NpcWorlds.Release();
            NpcWorldRegistry.Clear();
        }

        private static BrainBuilder Brain()
        {
            var b = new BrainBuilder("names");
            var target = b.Memory("target", NpcValue.Quest(Ring));
            var idle = b.Probe("Idle");
            var done = b.Probe("Done");
            var give = b.State("Give").StartChain(Chain);
            var gift = b.State("Gift").GiveItem(Apple, 2);
            idle.To(done).When(NpcWhen.All(NpcWhen.Quest(Ring, QuestState.Completed), NpcWhen.ItemCount(NpcItemOwner.Player, NpcValue.Item(Apple), NpcCompare.GreaterOrEqual, 2)));
            idle.To(give).When(NpcWhen.Equal(target, NpcValue.Quest(Other)));
            idle.To(gift).On(NpcBuiltinEvents.QuestChanged).When(NpcWhen.Equal(true, false));
            b.Start(idle);
            return b;
        }

        private static (NpcRig Rig, NpcInstance Npc) Run()
        {
            var rig = new NpcRig();
            var npc = rig.Spawn(Brain());
            npc.Observe = true;
            rig.Tick();
            return (rig, npc);
        }

        private static NpcTransitionInfo To(NpcSnapshot snap, string state) => snap.Transitions.Single(t => t.ToName == state);

        // ── the sentences ──

        [Test]
        public void A_condition_names_the_quest_the_chain_and_the_item_it_asks_about()
        {
            var (_, npc) = Run();
            var snap = NpcInspector.Snapshot(npc, Names);

            var done = To(snap, "Done");
            Assert.AreEqual("(Quest “The lost ring” is Completed AND count of Item “Apple” (Player) >= 2)", done.Condition);
            Assert.AreEqual("Quest “The lost ring” is Completed", done.ConditionParts[0].Text);
            StringAssert.Contains("Quest “The lost ring” is Completed", done.ConditionResult);

            var give = To(snap, "Give");
            Assert.AreEqual("target == Quest “Another quest”", give.Condition);
            Assert.AreEqual("target = Quest “The lost ring”", give.ConditionParts[0].Values);
            var row = BrainWhy.Explain(npc.Program, give, snap.Root.Children[0], true);
            Assert.AreEqual("target == “Another quest” (now “The lost ring”)", row.Fact);
            StringAssert.Contains("Condition is false: target == Quest “Another quest”.", row.Detail);
            StringAssert.Contains("(target = Quest “The lost ring”)", row.Detail);
            Assert.AreEqual(give.Condition, NpcInspector.Transition(npc, give.Index, Names).Condition);
        }

        [Test]
        public void Without_a_name_the_short_id_is_shown_as_before_and_a_look_with_names_leaves_nothing_behind()
        {
            var (_, npc) = Run();
            NpcInspector.Snapshot(npc, Names);
            foreach (var snap in new[] { NpcInspector.Snapshot(npc), NpcInspector.Snapshot(npc, _ => null), NpcInspector.Snapshot(npc, _ => "  ") })
            {
                Assert.AreEqual("target == Quest 02b2b892", To(snap, "Give").Condition);
                Assert.AreEqual("target = Quest 01a1a892", To(snap, "Give").ConditionParts[0].Values);
                var target = snap.FindVariable("target");
                Assert.AreEqual("01a1a892", target.Display);
                Assert.AreEqual(Ring.ToString("D"), target.Text, "what is read back stays the whole id");
            }
            Assert.AreEqual("target == Quest 02b2b892", NpcInspector.Transition(npc, To(NpcInspector.Snapshot(npc), "Give").Index).Condition);
            Assert.AreEqual("(none)", NpcInspector.Describe(NpcValue.Zero(NpcValueType.Quest), Names));
            Assert.AreEqual("7", NpcInspector.Describe(NpcValue.Int(7), Names));
        }

        [Test]
        public void Memory_and_the_arguments_of_actions_are_named()
        {
            var (_, npc) = Run();
            Assert.AreEqual("The lost ring", NpcInspector.Snapshot(npc, Names).FindVariable("target").Display);

            var program = npc.Program;
            CollectionAssert.AreEqual(new[] { "chain = Quest chain “Village troubles”" }, NpcInspector.Arguments(program, program.FindState("Give"), Names).Select(a => a.ToString()));
            CollectionAssert.AreEqual(new[] { "item = Item “Apple”", "count = 2", "owner = Player" }, NpcInspector.Arguments(program, program.FindState("Gift"), Names).Select(a => a.ToString()));
            Assert.AreEqual("StartChain “Village troubles”", BrainWords.Action(program, program.FindState("Give"), Names));
            Assert.AreEqual("StartChain 03c3c892", BrainWords.Action(program, program.FindState("Give"), null));
            Assert.AreEqual("Probe", BrainWords.Action(program, program.FindState("Idle"), Names));
            StringAssert.Contains("(id " + Apple.ToString("D") + ")", BrainWords.Arguments(program, program.FindState("Gift"), Names));
        }

        [Test]
        public void The_graph_writes_names_on_its_blocks_and_arrows_short_enough_to_fit()
        {
            var (_, npc) = Run();
            var graph = BrainGraphModel.Build(npc.Program, null, i => NpcInspector.Transition(npc, i, Names).Condition, Names);
            Assert.AreEqual("GiveItem “Apple”", graph.Node(npc.Program.FindState("Gift")).Subtitle);
            Assert.AreEqual("Probe", graph.Node(npc.Program.FindState("Idle")).Subtitle);
            var labels = graph.Edges.Select(e => e.Label).ToList();
            CollectionAssert.Contains(labels, "if target == “Another quest”");
            Assert.IsTrue(labels.Any(l => l.StartsWith("if (“The lost ring” is Co") && l.Length == 34), string.Join(" | ", labels));
            Assert.AreEqual("“A very long nam…” is Active", BrainWords.Compact("Quest “A very long name of a quest” is Active"));
            Assert.AreEqual("Quest 01a1a892 is Active", BrainWords.Compact("Quest 01a1a892 is Active"));
        }

        [Test]
        public void The_window_names_what_waits_in_the_queue_and_the_memory_and_still_takes_an_id()
        {
            var (rig, npc) = Run();
            NpcWorldRegistry.Add(rig.World);
            var window = ScriptableObject.CreateInstance<BrainMonitorWindow>();
            _made.Add(window);
            window.Playing = () => true;
            window.PlacesOf = _ => null;
            window.CreateGUI();
            window.Model.Names = Names;
            window.Model.Choose(rig.World);
            window.Model.Select(npc);
            rig.World.Paused = true;
            Assert.IsTrue(NpcInspector.TrySend(npc, NpcBuiltinEvents.QuestChanged.Name, new Dictionary<string, NpcValue> { ["quest"] = NpcValue.Quest(Ring) }, out var error), error);
            var root = window.rootVisualElement;

            window.Tab = BrainMonitorTab.Events;
            window.Model.Poll();
            window.Refresh();
            var waiting = (Label)root.Q("event-rows")[0];
            StringAssert.Contains("quest = The lost ring", waiting.text);
            StringAssert.Contains(Ring.ToString("D"), waiting.tooltip);

            window.Tab = BrainMonitorTab.Memory;
            window.Refresh();
            var row = root.Q("memory-rows")[0];
            var field = row.Q<TextField>("value");
            Assert.AreEqual("The lost ring", field.value);
            StringAssert.Contains(Ring.ToString("D"), row.tooltip);
            Assert.IsFalse(window.CommitMemory(row, "The lost ring"), "the name given back is no new value");
            Assert.IsFalse(window.Model.MessageIsError);
            Assert.IsTrue(window.CommitMemory(row, Other.ToString("D")));
            window.Refresh();
            Assert.AreEqual("Another quest", field.value);
        }

        // ── where the names come from ──

        private static void WithSource(Func<NpcValueType, IEnumerable<(NpcValue, string)>> source, Action test)
        {
            var was = BrainNames.Source;
            BrainNames.Source = source;
            BrainNames.Invalidate();
            try
            {
                test();
            }
            finally
            {
                BrainNames.Source = was;
                BrainNames.Invalidate();
            }
        }

        [Test]
        public void The_names_of_a_kind_are_read_once_until_something_is_imported()
        {
            var reads = new List<NpcValueType>();
            var name = "first";
            WithSource(type =>
            {
                reads.Add(type);
                return new[] { (NpcValue.Quest(Ring), name) };
            }, () =>
            {
                for (var i = 0; i < 50; i++) Assert.AreEqual("first", BrainNames.Find(NpcValue.Quest(Ring)));
                Assert.IsNull(BrainNames.Find(NpcValue.Quest(Other)), "an id no catalog has");
                CollectionAssert.AreEqual(new[] { NpcValueType.Quest }, reads);

                name = "second";
                var version = BrainNames.Version;
                var path = "Assets/BrainNamesTests.asset";
                AssetDatabase.CreateAsset(ScriptableObject.CreateInstance<QuestCatalog>(), path);
                try
                {
                    AssetDatabase.ImportAsset(path);
                    Assert.Greater(BrainNames.Version, version, "an import forgets the names");
                    Assert.AreEqual("second", BrainNames.Find(NpcValue.Quest(Ring)));
                    Assert.AreEqual(2, reads.Count);
                }
                finally
                {
                    AssetDatabase.DeleteAsset(path);
                }
            });
        }

        [Test]
        public void An_id_two_catalogs_name_differently_and_a_thing_without_a_name_are_not_known()
        {
            WithSource(_ => new[]
            {
                (NpcValue.Quest(Ring), "One"), (NpcValue.Quest(Ring), "Two"), (NpcValue.Quest(Ring), "One"),
                (NpcValue.Quest(Other), "Same"), (NpcValue.Quest(Other), "Same"),
                (NpcValue.Quest(Chain), "(unnamed)"), (NpcValue.Quest(Apple), ""),
            }, () =>
            {
                Assert.IsNull(BrainNames.Find(NpcValue.Quest(Ring)));
                Assert.AreEqual("Same", BrainNames.Find(NpcValue.Quest(Other)));
                Assert.IsNull(BrainNames.Find(NpcValue.Quest(Chain)));
                Assert.IsNull(BrainNames.Find(NpcValue.Quest(Apple)));
            });
        }

        // ── the imported catalogs ──

        private const string Folder = "Assets/LoremanBrainNamesTests";

        private static void Cleanup()
        {
            if (AssetDatabase.IsValidFolder(Folder))
            {
                var aa = AddressableAssetSettingsDefaultObject.GetSettings(false);
                if (aa != null)
                    foreach (var guid in AssetDatabase.FindAssets("t:Object", new[] { Folder }))
                        aa.RemoveAssetEntry(guid, false);
                AssetDatabase.DeleteAsset(Folder);
            }
            AssetDatabase.Refresh();
            QuestLocator.Invalidate();
            ItemLocator.Invalidate();
            NpcLocator.Invalidate();
            BrainNames.Invalidate();
        }

        private static byte[] Fixture(string file) => File.ReadAllBytes(Path.Combine(UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(BrainNamesTests).Assembly).resolvedPath, "Tests", "Fixtures", file));

        private static Guid Import(LoremanSettings settings, byte[] build)
        {
            Guid project;
            using (var file = LoreBuildFile.Open(new MemoryStream(build))) project = Guid.Parse(file.Manifest.projectId);
            using (var file = LoreBuildFile.Open(new MemoryStream(build))) BuildSynchronizer.Run(file, new UnitySyncTarget(settings, project), false);
            return project;
        }

        [Test]
        public void The_imported_catalogs_name_quests_chains_items_dialogues_speakers_markers_NPCs_and_lines_in_the_language_of_the_project()
        {
            if (AssetDatabase.FindAssets("t:QuestCatalog").Length > 0 || AssetDatabase.FindAssets("t:DialogueCatalog").Length > 0)
                Assert.Ignore("This project already has Loreman data; the test would write beside it.");
            Cleanup();
            var settings = ScriptableObject.CreateInstance<LoremanSettings>();
            settings.outputFolder = Folder + "/Generated";
            settings.generateNpcCode = false;
            _made.Add(settings);
            try
            {
                Assert.IsNull(BrainNames.Find(NpcValue.Quest(Ring)), "nothing is imported yet");
                Import(settings, QuestFixture.Build());
                var chains = QuestsReader.Read(QuestFixture.Catalog(QuestFixture.Chains())).Chains;
                Assert.AreEqual("Find the key", BrainNames.Find(NpcValue.Quest(chains[0].Quests[0].Id)));
                Assert.IsNotEmpty(BrainNames.Find(NpcValue.QuestChain(chains[0].Id)));

                Import(settings, Fixture("sample.lorebuild"));
                var dialogues = CatalogLocator.FindAll().Single(c => c.Dialogues.Any(d => d.name == "Gate"));
                Assert.AreEqual("Gate", BrainNames.Find(NpcValue.Dialogue(dialogues.Dialogues.Single(d => d.name == "Gate").Guid)));
                Assert.IsTrue(dialogues.TryGetSpeaker(0, out var speaker));
                Assert.IsNotEmpty(BrainNames.Find(NpcValue.Speaker(speaker.Id)));

                Import(settings, Fixture("items.lorebuild"));
                var items = ItemLocator.FindAll();
                var item = items.First(i => i.Name != "(unnamed)");
                Assert.AreEqual(item.Name, BrainNames.Find(NpcValue.Item(Guid.Parse(item.Id))));

                Import(settings, Fixture("npc.lorebuild"));
                var catalog = NpcLocator.FindCatalogs().Single().Catalog;
                var marker = catalog.Data.Markers[0];
                Assert.AreEqual(marker.Name, BrainNames.Find(NpcValue.Marker(marker.Id)));
                var npc = catalog.Data.Npcs[0];
                var words = NpcLocator.BaseTexts(catalog, settings.LocaleMap());
                Assert.AreEqual(words(npc.Name), BrainNames.Find(NpcValue.Npc(npc.Id)));
                Assert.AreEqual(words(npc.Name), BrainNames.Find(NpcValue.Line(npc.Name)), "a line is found by its number in the table of the NPCs");
            }
            finally
            {
                Cleanup();
            }
        }
    }
}
