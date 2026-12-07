using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Loreman.Dialogues.Editor;
using Loreman.Npc;
using NUnit.Framework;
using UnityEditor.PackageManager;
using UnityEngine;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace Loreman.Dialogues.Tests
{
    /// <summary>
    /// The graph of the Brain Monitor: the layout a build brings (<c>npc/layout.bin</c>, also damaged), where the blocks and frames go (as drawn in Loreman, or arranged), what the colours and
    /// marks say, and that looking again does not make the elements again. The builds are the ones Loreman wrote (<c>Tests/Fixtures</c>).
    /// </summary>
    public class BrainGraphTests
    {
        private static readonly NpcEventType Shout = new NpcEventType("Shout");

        private readonly List<Object> _made = new List<Object>();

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

        // ── the builds of Loreman ──

        private static Guid Id(int n) => new Guid("0197a000-0000-7000-8000-" + n.ToString("x12"));

        private static string Fixture(string file) => Path.Combine(PackageInfo.FindForAssembly(typeof(BrainGraphTests).Assembly).resolvedPath, "Tests", "Fixtures", file);

        private sealed class Built
        {
            public NpcBuildData Data;
            public NpcLayoutData Layout;
            public byte[] LayoutBytes;

            public BrainProgram Program(int npc) => Data.FindNpc(Id(npc)).Program;

            public BrainGraphModel Graph(int npc) => BrainGraphModel.Build(Program(npc), Layout.For(Id(npc), Program(npc), out _));
        }

        private static Built Load(string file)
        {
            using (var build = LoreBuildFile.Open(Fixture(file)))
            {
                var bytes = build.Read(build.Manifest.npc.layout);
                return new Built { Data = NpcBuildReader.Read(build.Read(build.Manifest.npc.catalog)), Layout = NpcLayoutData.Read(bytes), LayoutBytes = bytes };
            }
        }

        private static BrainGraphNode At(BrainGraphModel graph, string path)
        {
            var state = graph.Program.FindState(path);
            Assert.Greater(state, 0, path);
            return graph.Node(state);
        }

        private static Vector2 Offset(BrainGraphModel graph, string from, string to) => At(graph, to).Rect.position - At(graph, from).Rect.position;

        // blocks and frames that are side by side in one level never cover each other, and everything inside a frame is inside it
        private static void AssertTidy(BrainGraphModel graph, bool noOverlap = true)
        {
            var program = graph.Program;
            var canvas = new Rect(Vector2.zero, graph.Size);
            foreach (var node in graph.Blocks.Concat(graph.Frames))
            {
                Assert.IsTrue(canvas.Contains(node.Rect.min) && canvas.Contains(node.Rect.max - Vector2.one * 0.01f), node + " is on the canvas " + node.Rect + " " + graph.Size);
                var level = node.IsState ? program.State(node.State).Parent : node.State;
                if (level == 0) continue;
                var frame = graph.Node(level).Rect;
                Assert.IsTrue(frame.xMin <= node.Rect.xMin && frame.xMax >= node.Rect.xMax && frame.yMin + BrainGraphModel.FrameHeader <= node.Rect.yMin + 0.01f && frame.yMax >= node.Rect.yMax,
                    node + " " + node.Rect + " is inside its frame " + frame);
            }
            if (!noOverlap) return;
            for (var s = 0; s < program.StateCount; s++)
            {
                var level = program.State(s);
                for (var a = level.FirstChild; a < level.FirstChild + level.ChildCount; a++)
                    for (var b = a + 1; b < level.FirstChild + level.ChildCount; b++)
                        Assert.IsFalse(graph.Node(a).Rect.Overlaps(graph.Node(b).Rect), program.State(a).Path + " covers " + program.State(b).Path);
            }
        }

        // ── the layout part ──

        [Test]
        public void The_layout_of_a_build_gives_the_places_of_every_state_of_every_NPC_as_drawn_in_Loreman()
        {
            foreach (var file in new[] { "npc.lorebuild", "npc-stage7.lorebuild", "npc-stage7-edited.lorebuild", "npc-stage7-limits.lorebuild" })
            {
                var built = Load(file);
                Assert.AreEqual(built.Data.Npcs.Count, built.Layout.NpcCount, file);
                foreach (var npc in built.Data.Npcs)
                {
                    var places = built.Layout.For(npc.Id, npc.Program, out var found);
                    Assert.IsNotNull(places, file);
                    Assert.AreEqual(npc.Program.StateCount - 1, found, file + ": every state but the root has a place");
                }
            }
            var basics = Load("npc.lorebuild");
            var guard = basics.Program(0x401);
            var of = basics.Layout.Of(Id(0x401));
            Assert.AreEqual(new Vector2(380, -200), of[guard.State(guard.FindState("Shout")).Key]);
            Assert.AreEqual(new Vector2(340, 0), of[guard.State(guard.FindState("Patrol/Rest")).Key], "in a sub-brain, where the sub-brain's graph has it");
            var night = basics.Program(0x403);
            Assert.AreEqual(new Vector2(420, 40), basics.Layout.Of(Id(0x403))[night.State(night.FindState("Sleep")).Key], "where the heir's copy has it");
            Assert.AreEqual(new Vector2(0, -200), basics.Layout.Of(Id(0x403))[night.State(night.FindState("Yawn")).Key]);
        }

        [Test]
        public void A_program_without_an_NPC_is_drawn_by_the_layout_that_knows_its_states_and_a_brain_written_in_code_by_none()
        {
            var built = Load("npc.lorebuild");
            var night = built.Program(0x403);
            Assert.AreSame(built.Layout.Of(Id(0x403)), built.Layout.For(Guid.Empty, night, out var found));
            Assert.AreEqual(night.StateCount - 1, found);

            var code = new BrainBuilder("code");
            code.Start(code.State("A"));
            Assert.IsNull(built.Layout.For(Id(0x401), code.Build(), out found));
            Assert.AreEqual(0, found);
        }

        [Test]
        public void A_damaged_layout_is_refused_and_never_anything_worse()
        {
            var good = Load("npc.lorebuild").LayoutBytes;
            Assert.DoesNotThrow(() => NpcLayoutData.Read(good));

            for (var length = 0; length < good.Length; length++)
            {
                var cut = good.Take(length).ToArray();
                Assert.Throws<DialogueFormatException>(() => NpcLayoutData.Read(cut), "cut to " + length);
            }
            Assert.Throws<DialogueFormatException>(() => NpcLayoutData.Read(good.Concat(new byte[] { 0 }).ToArray()), "bytes left over");
            var newer = (byte[])good.Clone();
            newer[4] = 2;
            StringAssert.Contains("version 2", Assert.Throws<DialogueFormatException>(() => NpcLayoutData.Read(newer)).Message);

            // counts far beyond what the bytes could hold: layouts, states of a layout, NPCs, the length of a record
            var huge = new byte[] { 0xff, 0xff, 0xff, 0xff, 0x07 };
            foreach (var head in new[] { new byte[0], new byte[] { 1, 6 }, new byte[] { 0 }, new byte[] { 1 } })
                Assert.Throws<DialogueFormatException>(() => NpcLayoutData.Read(new byte[] { 76, 78, 80, 76, 1 }.Concat(head).Concat(huge).ToArray()));
            // an NPC that names a layout that is not there
            Assert.Throws<DialogueFormatException>(() => NpcLayoutData.Read(new byte[] { 76, 78, 80, 76, 1, 0, 1, 17 }.Concat(new byte[16]).Concat(new byte[] { 1 }).ToArray()));
            Assert.Throws<DialogueFormatException>(() => NpcLayoutData.Read(new byte[NpcLayoutData.MaxBytes + 1]));

            // whatever one byte is changed to, it is read or refused
            var random = new System.Random(7);
            for (var n = 0; n < 3000; n++)
            {
                var bytes = (byte[])good.Clone();
                bytes[random.Next(bytes.Length)] = (byte)random.Next(256);
                try
                {
                    NpcLayoutData.Read(bytes);
                }
                catch (DialogueFormatException) { }
            }
        }

        [Test]
        public void A_place_that_is_no_number_or_absurdly_far_is_left_out()
        {
            var bytes = new MemoryStream();
            using (var w = new BinaryWriter(bytes))
            {
                w.Write(new byte[] { 76, 78, 80, 76, 1, 1 });
                w.Write((byte)(1 + 4 * 16));
                w.Write((byte)4);
                foreach (var (key, x, y) in new[] { (1L, float.NaN, 0f), (2L, 0f, float.PositiveInfinity), (3L, 1e30f, 0f), (4L, 12.5f, -3f) })
                {
                    w.Write(key);
                    w.Write(x);
                    w.Write(y);
                }
                w.Write((byte)1);
                w.Write((byte)17);
                w.Write(Id(1).ToByteArray());
                w.Write((byte)1);
            }
            var places = NpcLayoutData.Read(bytes.ToArray()).Of(Id(1));
            CollectionAssert.AreEqual(new[] { 4L }, places.Keys);
            Assert.AreEqual(new Vector2(12.5f, -3), places[4]);
        }

        // ── where things go ──

        [Test]
        public void States_stand_where_they_were_drawn_and_a_sub_brain_is_a_frame_around_its_own_graph()
        {
            var built = Load("npc.lorebuild");
            var beggar = built.Graph(0x404);
            Assert.AreEqual(new Vector2(340, 40), Offset(beggar, "Sit", "Beg"), "exactly as drawn: nothing here is bigger than a card");
            Assert.AreEqual(1, beggar.PlacedLevels);
            Assert.AreEqual(0, beggar.ArrangedLevels);

            var guard = built.Graph(0x401);
            Assert.AreEqual(BrainGraphNodeKind.Frame, At(guard, "Patrol").Kind);
            Assert.AreEqual("sub-brain", At(guard, "Patrol").Subtitle);
            // the sub-brain's own canvas, inside the frame
            Assert.AreEqual(new Vector2(340, 0), Offset(guard, "Patrol/Go out", "Patrol/Rest"));
            Assert.AreEqual(new Vector2(680, 0), Offset(guard, "Patrol/Go out", "Patrol/Go back"));
            Assert.AreEqual(new Vector2(1020, -40), Offset(guard, "Patrol/Go out", "Patrol/Done"));
            // what was right of the frame's card moved right by what the frame grew; what shared a column still does
            Assert.Greater(At(guard, "Sleep").Rect.xMin, At(guard, "Patrol").Rect.xMax);
            Assert.AreEqual(At(guard, "Sleep").Rect.x, At(guard, "Shout").Rect.x);
            Assert.AreEqual(At(guard, "Sleep").Rect.x, At(guard, "Catch breath").Rect.x);
            Assert.AreEqual(At(guard, "Patrol").Rect.x, At(guard, "Chat").Rect.x);
            Assert.Less(At(guard, "Shout").Rect.y, At(guard, "Sleep").Rect.y);
            Assert.Greater(At(guard, "Chat").Rect.yMin, At(guard, "Patrol").Rect.yMax);
            Assert.AreEqual(2, guard.PlacedLevels);
            Assert.AreEqual(0, guard.ArrangedLevels);
            AssertTidy(guard);

            // the start, “At any time”, “Back”
            Assert.IsTrue(guard.Starts.Any(s => s.Level == 0 && guard.Program.State(s.State).Path == "Patrol"));
            Assert.AreEqual(2, guard.Starts.Count, "of the brain and of the sub-brain");
            Assert.IsNotNull(guard.AnyState(0));
            Assert.IsNotNull(guard.Back(0));
            Assert.IsNull(guard.AnyState(guard.Program.FindState("Patrol")));
            Assert.AreEqual(2, guard.Edges.Count(e => e.From == guard.AnyState(0)));
            Assert.AreEqual(2, guard.Edges.Count(e => e.To == guard.Back(0)));
            Assert.AreEqual(guard.Program.TransitionCount, guard.Edges.Count, "every transition is an arrow");
            var labels = guard.Edges.Select(e => e.Label).ToList();
            CollectionAssert.Contains(labels, "PlayerTalks");
            CollectionAssert.Contains(labels, "Alarm");
            CollectionAssert.Contains(labels, "Tired", "the named exit of the sub-brain");
            CollectionAssert.Contains(labels, "success");
        }

        [Test]
        public void An_heir_is_drawn_with_the_places_of_its_own_graph()
        {
            var built = Load("npc-stage7.lorebuild");
            var warden = built.Graph(0x7501);
            var early = built.Graph(0x7502);
            var humming = built.Graph(0x7503);
            // Sleep is below Patrol for the warden, and to the right for the heir that moved its copy
            Assert.AreEqual(At(warden, "Patrol").Rect.x, At(warden, "Sleep").Rect.x);
            Assert.AreEqual(At(early, "Pause").Rect.x, At(early, "Sleep").Rect.x);
            Assert.AreEqual(At(humming, "Pause").Rect.xMax - At(humming, "Pause").Rect.width + 360, At(humming, "Hum").Rect.x);
            Assert.AreEqual(-1, humming.Program.FindState("Gossip"));
            // sub-brains in sub-brains: frames in frames
            Assert.AreEqual(BrainGraphNodeKind.Frame, At(warden, "Patrol/Out").Kind);
            Assert.AreEqual(2, At(warden, "Patrol/Out/Walk").Depth);
            Assert.AreEqual(new Vector2(320, 0), Offset(warden, "Patrol/Out/Walk", "Patrol/Out/Linger"));
            foreach (var graph in new[] { warden, early, humming, built.Graph(0x7504), built.Graph(0x7506) }) AssertTidy(graph);
        }

        [Test]
        public void A_brain_without_places_is_arranged_in_columns_from_its_start_and_the_branches_of_a_parallel_one_below_the_other()
        {
            var b = new BrainBuilder("code");
            var c = b.State("C");
            var a = b.State("A");
            var middle = b.State("B");
            a.OnSuccess(middle);
            middle.OnSuccess(c);
            c.OnSuccess(a);
            var parallel = b.Parallel("Both");
            var one = parallel.Branch("One");
            one.Start(one.State("x"));
            var two = parallel.Branch("Two");
            two.Start(two.State("y"));
            c.OnFailure(parallel);
            b.Start(a);
            var graph = BrainGraphModel.Build(b.Build());

            Assert.AreEqual(0, graph.PlacedLevels);
            Assert.AreEqual(4, graph.ArrangedLevels);
            Assert.Less(At(graph, "A").Rect.x, At(graph, "B").Rect.x);
            Assert.Less(At(graph, "B").Rect.x, At(graph, "C").Rect.x);
            Assert.Less(At(graph, "C").Rect.x, At(graph, "Both").Rect.x);
            Assert.AreEqual(At(graph, "Both/One").Rect.x, At(graph, "Both/Two").Rect.x);
            Assert.Greater(At(graph, "Both/Two").Rect.yMin, At(graph, "Both/One").Rect.yMax);
            Assert.IsFalse(graph.Starts.Any(s => s.Level == graph.Program.FindState("Both")), "a parallel has no start");
            AssertTidy(graph);
        }

        [Test]
        public void A_long_row_wraps_and_a_crowded_column_splits()
        {
            var b = new BrainBuilder("long");
            var states = Enumerable.Range(0, 40).Select(i => b.State("S" + i)).ToList();
            for (var i = 1; i < states.Count; i++) states[i - 1].OnSuccess(states[i]);
            for (var i = 0; i < 30; i++) b.State("alone" + i);
            b.Start(states[0]);
            var graph = BrainGraphModel.Build(b.Build());
            Assert.Less(graph.Size.x, 8 * 400);
            Assert.Less(graph.Size.y, 8000);
            AssertTidy(graph);
        }

        [Test]
        public void States_all_in_one_spot_are_arranged_states_on_top_of_each_other_stay_so_and_a_state_without_a_place_goes_below()
        {
            var b = new BrainBuilder("spots");
            var a = b.State("A");
            var c = b.State("B");
            var d = b.State("C");
            a.OnSuccess(c);
            c.OnSuccess(d);
            b.Start(a);
            var program = b.Build();
            long Key(string name) => program.State(program.FindState(name)).Key;

            var zero = BrainGraphModel.Build(program, new Dictionary<long, Vector2> { [Key("A")] = Vector2.zero, [Key("B")] = Vector2.zero, [Key("C")] = Vector2.zero });
            Assert.AreEqual((0, 1), (zero.PlacedLevels, zero.ArrangedLevels));
            AssertTidy(zero);

            var heaped = BrainGraphModel.Build(program, new Dictionary<long, Vector2> { [Key("A")] = new Vector2(0, 0), [Key("B")] = new Vector2(0, 0), [Key("C")] = new Vector2(10, 10) });
            Assert.AreEqual((1, 0), (heaped.PlacedLevels, heaped.ArrangedLevels));
            Assert.AreEqual(new Vector2(10, 10), Offset(heaped, "A", "C"));
            AssertTidy(heaped, false);
            Assert.AreEqual(2, heaped.Edges.Count);

            var part = BrainGraphModel.Build(program, new Dictionary<long, Vector2> { [Key("A")] = new Vector2(0, 0), [Key("B")] = new Vector2(400, 0) });
            Assert.AreEqual(new Vector2(400, 0), Offset(part, "A", "B"));
            Assert.Greater(At(part, "C").Rect.yMin, At(part, "A").Rect.yMax);
            AssertTidy(part);

            // far apart, as a hostile or careless layout may have them: still a canvas, still drawn
            var far = BrainGraphModel.Build(program, new Dictionary<long, Vector2> { [Key("A")] = new Vector2(-1_000_000, 0), [Key("B")] = new Vector2(1_000_000, 0), [Key("C")] = new Vector2(0, 1_000_000) });
            var view = new BrainGraphView { FixedSize = new Vector2(800, 600) };
            view.Show(far);
            view.Refresh();
            view.FrameAll();
            Assert.AreEqual(BrainGraphView.MinZoom, view.Zoom);
        }

        // ── what it shows of an NPC ──

        /// <summary>Walk and Rest in a composite, an interrupt by a shout, a transition on a condition and one with a cooldown.</summary>
        private static BrainBuilder Guard()
        {
            var b = new BrainBuilder("guard");
            var go = b.Memory("go", false);
            var patrol = b.Composite("Patrol");
            var walk = patrol.Probe("Walk");
            var rest = patrol.Probe("Rest");
            patrol.Start(walk);
            var fight = b.Probe("Fight");
            walk.To(rest).When(NpcWhen.True(go));
            rest.To(walk).When(NpcWhen.True(go)).Cooldown(100, NpcCooldownFrom.Enter);
            b.Any(fight).On(Shout).Interrupt();
            fight.OnFinished(BrainBuilder.Back);
            b.Start(patrol);
            return b;
        }

        private static void Apply(BrainGraphModel graph, NpcInstance npc, double now = 0, int selected = -1, Func<int, bool> stop = null) =>
            graph.Apply(NpcInspector.Snapshot(npc), i => NpcInspector.LastVerdict(npc, i), stop, selected, now);

        private static BrainGraphEdge Edge(BrainGraphModel graph, string from, string to) =>
            graph.Edges.Single(e => e.From.Title == from && e.To.Title == to);

        [Test]
        public void The_active_path_is_marked_and_the_arrows_have_the_colour_of_what_they_answered_last()
        {
            var rig = new NpcRig();
            var npc = rig.Spawn(Guard());
            npc.Observe = true;
            rig.Tick();
            var graph = BrainGraphModel.Build(npc.Program);
            Apply(graph, npc);

            Assert.AreEqual(BrainGraphMark.Active, At(graph, "Patrol").Mark);
            Assert.AreEqual(BrainGraphMark.Leaf, At(graph, "Patrol/Walk").Mark);
            Assert.AreEqual(BrainGraphMark.None, At(graph, "Patrol/Rest").Mark);
            StringAssert.Contains("running", At(graph, "Patrol/Walk").Live);

            var out0 = Edge(graph, "Walk", "Rest");
            Assert.AreEqual(NpcTransitionVerdict.ConditionFalse, out0.Verdict);
            Assert.IsTrue(out0.Current);
            Assert.AreEqual(BrainMonitorLook.Colour(NpcTransitionVerdict.ConditionFalse), BrainGraphView.ColourOf(out0));
            var back = Edge(graph, "Rest", "Walk");
            Assert.AreEqual(NpcTransitionVerdict.NotJudged, back.Verdict);
            Assert.IsFalse(back.Current);
            Assert.Less(BrainGraphView.ColourOf(back).a, 1);
            Assert.AreEqual(NpcTransitionVerdict.NoEvent, Edge(graph, "At any time", "Fight").Verdict);
            var tip = BrainGraphModel.Describe(npc.Program, out0, NpcInspector.Transition(npc, out0.Transition));
            StringAssert.Contains("Patrol/Walk → Patrol/Rest", tip);
            StringAssert.Contains("its condition is false", tip);
            StringAssert.Contains("go(false)", tip);

            NpcInspector.TrySetVariable(npc, npc.Program.FindVariable("go"), NpcValue.Bool(true));
            rig.Tick();
            Apply(graph, npc, 10);
            Assert.AreEqual(BrainGraphMark.Leaf, At(graph, "Patrol/Rest").Mark);
            Assert.AreEqual(BrainGraphMark.None, At(graph, "Patrol/Walk").Mark);
            Assert.AreEqual(NpcTransitionVerdict.Fired, out0.Verdict, "the answer of a state that is left is still seen");
            Assert.IsFalse(out0.Current);
            Assert.AreEqual(1, out0.Flash, "the transition just taken flashes");

            rig.Tick();
            Apply(graph, npc, 10.6);
            Assert.AreEqual(0.5f, out0.Flash, 0.001f);
            Assert.IsFalse(graph.Fade(12));
            Assert.AreEqual(0, out0.Flash);
        }

        [Test]
        public void A_cooldown_shows_on_its_arrow_and_in_what_hovering_says()
        {
            var rig = new NpcRig();
            var npc = rig.Spawn(Guard());
            npc.Observe = true;
            rig.Tick();
            NpcInspector.TrySetVariable(npc, npc.Program.FindVariable("go"), NpcValue.Bool(true));
            for (var i = 0; i < 4; i++) rig.Tick();
            var graph = BrainGraphModel.Build(npc.Program);
            Apply(graph, npc);
            var back = Edge(graph, "Rest", "Walk");
            Assert.AreEqual(NpcTransitionVerdict.BlockedByCooldown, back.Verdict);
            Assert.AreEqual(BrainMonitorLook.Colour(NpcTransitionVerdict.BlockedByCooldown), BrainGraphView.ColourOf(back));
            StringAssert.Contains("cooldown", BrainGraphModel.Describe(npc.Program, back, NpcInspector.Transition(npc, back.Transition)));
        }

        [Test]
        public void An_interrupt_marks_what_it_put_aside_and_the_first_look_at_an_NPC_does_not_flash_what_it_did_before()
        {
            var rig = new NpcRig();
            var npc = rig.Spawn(Guard());
            npc.Observe = true;
            rig.Tick();
            rig.World.Send(npc, new NpcEvent(Shout));
            rig.Tick();
            var graph = BrainGraphModel.Build(npc.Program);
            Apply(graph, npc, 5, At(graph, "Fight").State);

            Assert.AreEqual(BrainGraphMark.Leaf, At(graph, "Fight").Mark);
            Assert.IsTrue(At(graph, "Fight").Selected);
            Assert.AreEqual(BrainGraphMark.Suspended, At(graph, "Patrol").Mark);
            Assert.AreEqual(BrainGraphMark.Suspended, At(graph, "Patrol/Walk").Mark);
            StringAssert.StartsWith("put aside", At(graph, "Patrol/Walk").Live);
            Assert.AreEqual(NpcTransitionVerdict.Suspended, Edge(graph, "Walk", "Rest").Verdict);
            Assert.IsTrue(graph.Edges.All(e => e.Flash == 0));

            rig.Succeed("Fight");
            rig.Tick();
            Apply(graph, npc, 6);
            Assert.AreEqual(BrainGraphMark.Leaf, At(graph, "Patrol/Walk").Mark);
            Assert.AreEqual(1, Edge(graph, "Fight", "Back").Flash);
        }

        [Test]
        public void Coming_back_to_the_graph_does_not_flash_what_the_NPC_did_meanwhile()
        {
            var rig = new NpcRig();
            var npc = rig.Spawn(Guard());
            NpcWorldRegistry.Add(rig.World);
            var window = ScriptableObject.CreateInstance<BrainMonitorWindow>();
            _made.Add(window);
            window.Playing = () => true;
            window.PlacesOf = _ => null;
            window.CreateGUI();
            var clock = 100.0;
            window.GraphElement.Clock = () => clock;
            window.Model.Choose(rig.World);
            window.Model.Select(npc);
            rig.Tick();
            void Look()
            {
                window.Model.Poll();
                window.Refresh();
            }
            void Interrupted()
            {
                rig.World.Send(npc, new NpcEvent(Shout));
                rig.Tick();
                rig.Succeed("Fight");
                rig.Tick();
            }
            bool Flashing() => window.GraphElement.Model.Edges.Any(e => e.Flash > 0);
            Look();

            Interrupted(); // while the graph is looked at
            clock += 0.2;
            Look();
            Assert.IsTrue(Flashing());

            window.ShowsGraph = false;
            clock += 5;
            Interrupted();
            window.ShowsGraph = true;
            Assert.IsFalse(Flashing(), "after the details");

            clock += 5; // the window was behind another tab: nothing looked
            Interrupted();
            Look();
            Assert.IsFalse(Flashing(), "after a pause");

            Interrupted();
            clock += 0.2;
            Look();
            Assert.IsTrue(Flashing(), "and what happens now does again");
        }

        [Test]
        public void The_words_of_the_arrows_take_no_clicks_and_still_say_what_the_arrow_does()
        {
            var graph = Load("npc.lorebuild").Graph(0x401);
            var view = new BrainGraphView { FixedSize = new Vector2(4000, 3000), Clock = () => 0 };
            view.Describe = edge => "arrow " + edge.Transition;
            view.Show(graph);
            view.Refresh();
            view.SetView(Vector2.zero, 1);

            var words = view.Q("graph-labels").Children().ToList();
            Assert.Greater(words.Count, 5);
            Assert.IsTrue(words.All(w => w.pickingMode == PickingMode.Ignore), "a click goes to the block under the words");

            var labelled = graph.Edges.First(e => e.Label.Length > 0 && graph.LabelUnder(e.LabelAt) == e);
            var block = view.Q("state-" + graph.Program.FindState("Sleep"));
            Assert.AreEqual("arrow " + labelled.Transition, view.ArrowTooltip(labelled.LabelAt, view));
            Assert.AreEqual("arrow " + labelled.Transition, view.ArrowTooltip(labelled.LabelAt, block), "words are on top of a block too");
            Assert.IsNull(view.ArrowTooltip(At(graph, "Sleep").Rect.center, block), "a block speaks for itself");
            Assert.IsNull(view.ArrowTooltip(new Vector2(-300, -300), view));

            var edge0 = graph.Edges[0];
            view.SetView(Vector2.zero, 0.3f); // the words are not drawn this far out: only the line counts
            Assert.AreEqual("arrow " + graph.EdgeAt(edge0.PointAt(0.2f), 7 / 0.3f).Transition, view.ArrowTooltip(edge0.PointAt(0.2f) * 0.3f, view));
        }

        [Test]
        public void The_marks_of_many_starts_are_shared_between_the_elements_that_paint()
        {
            var b = new BrainBuilder("levels");
            NpcStateBuilder first = null;
            for (var i = 0; i < 70; i++) // a brain has at most 150 states of its own
            {
                var level = b.Composite("C" + i);
                level.Start(level.State("s" + i));
                if (first == null) first = level;
            }
            b.Start(first);
            var graph = BrainGraphModel.Build(b.Build());
            Assert.AreEqual(71, graph.Starts.Count);
            Assert.AreEqual(0, graph.Edges.Count);
            var view = new BrainGraphView { FixedSize = new Vector2(800, 600), Clock = () => 0 };
            view.Show(graph);
            var shares = view.StartsPerElement();
            CollectionAssert.AreEqual(new[] { 36, 35 }, shares, "no arrows at all, and still two elements for the marks");
        }

        [Test]
        public void Every_branch_of_a_parallel_is_marked()
        {
            var b = new BrainBuilder("both");
            var parallel = b.Parallel("Both");
            var one = parallel.Branch("One");
            one.Start(one.Probe("x"));
            var two = parallel.Branch("Two");
            two.Start(two.Probe("y"));
            b.Start(parallel);
            var rig = new NpcRig();
            var npc = rig.Spawn(b);
            rig.Tick();
            var graph = BrainGraphModel.Build(npc.Program);
            Apply(graph, npc);
            Assert.AreEqual(BrainGraphMark.Active, At(graph, "Both").Mark);
            Assert.AreEqual(BrainGraphMark.Active, At(graph, "Both/One").Mark);
            Assert.AreEqual(BrainGraphMark.Active, At(graph, "Both/Two").Mark);
            Assert.AreEqual(BrainGraphMark.Leaf, At(graph, "Both/One/x").Mark);
            Assert.AreEqual(BrainGraphMark.Leaf, At(graph, "Both/Two/y").Mark);
            var area = graph.ActiveArea().Value;
            Assert.IsTrue(area.Contains(At(graph, "Both/One/x").Rect.center) && area.Contains(At(graph, "Both/Two/y").Rect.center));
        }

        [Test]
        public void Hovering_finds_the_arrow_under_the_pointer()
        {
            var graph = Load("npc.lorebuild").Graph(0x404);
            var edge = graph.Edges[0];
            Assert.AreSame(edge, graph.EdgeAt(edge.PointAt(0.3f), 6));
            Assert.IsNull(graph.EdgeAt(new Vector2(-500, -500), 6));
        }

        [Test]
        public void Looking_again_changes_only_what_is_different_and_makes_no_element_again()
        {
            var rig = new NpcRig();
            var npc = rig.Spawn(Guard());
            var other = rig.World.Spawn(npc.Program, new NpcSpawn { Id = "second" });
            NpcWorldRegistry.Add(rig.World);
            var window = ScriptableObject.CreateInstance<BrainMonitorWindow>();
            _made.Add(window);
            window.Playing = () => true;
            window.PlacesOf = _ => null;
            window.CreateGUI();
            window.Model.Choose(rig.World);
            window.Model.Select(npc);
            rig.Tick();
            window.Model.Poll();
            window.Refresh();

            var view = window.GraphElement;
            Assert.AreEqual(1, view.Builds);
            var walk = view.Q<BrainGraphView.NodeView>("state-" + npc.Program.FindState("Patrol/Walk"));
            var rest = view.Q<BrainGraphView.NodeView>("state-" + npc.Program.FindState("Patrol/Rest"));
            Assert.IsNotNull(walk);
            Assert.AreEqual("Walk", walk.Q<Label>("title").text);
            Assert.AreEqual("Probe", walk.Q<Label>("kind").text);
            StringAssert.Contains("running", walk.Q<Label>("live").text);
            var elements = view.Query<VisualElement>().ToList();
            var restApplied = rest.Applied;

            for (var i = 0; i < 5; i++)
            {
                rig.Tick();
                window.Model.Poll();
                window.Refresh();
            }
            Assert.AreEqual(1, view.Builds);
            CollectionAssert.AreEqual(elements, view.Query<VisualElement>().ToList());
            Assert.AreEqual(restApplied, rest.Applied, "nothing of it changed");

            window.Model.Select(other); // the same brain: the same elements
            window.Refresh();
            Assert.AreEqual(1, view.Builds);
            CollectionAssert.AreEqual(elements, view.Query<VisualElement>().ToList());
        }

        [Test]
        public void A_state_picked_in_the_graph_gets_the_buttons_and_the_menu_of_the_monitor()
        {
            var rig = new NpcRig();
            var npc = rig.Spawn(Guard());
            NpcWorldRegistry.Add(rig.World);
            var window = ScriptableObject.CreateInstance<BrainMonitorWindow>();
            _made.Add(window);
            window.Playing = () => true;
            window.PlacesOf = _ => null;
            window.CreateGUI();
            window.Model.Choose(rig.World);
            window.Model.Select(npc);
            rig.Tick();
            window.Model.Poll();
            window.Refresh();
            var root = window.rootVisualElement;
            Assert.AreEqual(DisplayStyle.None, root.Q("state-panel").style.display.value);
            StringAssert.Contains("Arranged automatically", root.Q<Label>("layout-note").text);

            var rest = npc.Program.FindState("Patrol/Rest");
            var menu = new DropdownMenu();
            window.StateMenu(rest, menu);
            window.Refresh();
            CollectionAssert.AreEqual(new[] { "Why is it (not) there?", "Go to state now", "Set breakpoint", "Set breakpoint for this NPC only" },
                menu.MenuItems().OfType<DropdownMenuAction>().Select(a => a.name).ToList());
            Assert.AreEqual(rest, window.Model.SelectedState);
            Assert.AreEqual(DisplayStyle.Flex, root.Q("state-panel").style.display.value);
            Assert.AreEqual("Why is it not in Patrol › Rest?", root.Q<Label>("state-title").text);
            StringAssert.Contains("not active", root.Q<Label>("state-info").text);
            Assert.AreEqual("Patrol/Rest", root.Q<DropdownField>("enter-state").value);
            Assert.AreEqual(2, root.Q("state-rows").childCount, "a header and the way there from Walk");

            window.Model.ToggleBreakpoint(false);
            window.Refresh();
            var dot = window.GraphElement.Q("state-" + rest).Q("breakpoint-dot");
            Assert.AreEqual(DisplayStyle.Flex, dot.style.display.value);
            Assert.AreEqual("Remove breakpoint", root.Q<Button>("graph-breakpoint").text);

            window.Model.ClearBreakpoints();
            Assert.IsTrue(window.Model.EnterState(rest).Ok);
            window.Refresh();
            StringAssert.Contains("running", window.GraphElement.Q("state-" + rest).Q<Label>("live").text);
        }

        [Test]
        public void The_wheel_zooms_about_the_pointer_frame_all_fits_the_brain_and_following_goes_to_where_the_NPC_went()
        {
            var b = new BrainBuilder("far");
            var states = Enumerable.Range(0, 8).Select(i => b.Probe("S" + i)).ToList();
            for (var i = 1; i < states.Count; i++) states[i - 1].OnSuccess(states[i]);
            b.Start(states[0]);
            var rig = new NpcRig();
            var npc = rig.Spawn(b);
            rig.Tick();
            var graph = BrainGraphModel.Build(npc.Program);
            var view = new BrainGraphView { FixedSize = new Vector2(600, 400), Clock = () => 0 };
            view.Show(graph);
            Apply(graph, npc);
            view.Refresh();

            view.SetView(new Vector2(10, 20), 1);
            var pointer = new Vector2(300, 200);
            var under = (pointer - view.Pan) / view.Zoom;
            view.ZoomAt(pointer, 0.5f);
            Assert.AreEqual(0.5f, view.Zoom);
            Assert.Less(((pointer - view.Pan) / view.Zoom - under).magnitude, 0.01f);

            view.FrameAll();
            Assert.LessOrEqual(graph.Size.x * view.Zoom, 600.01f);
            Assert.LessOrEqual(graph.Size.y * view.Zoom, 400.01f);

            view.SetView(Vector2.zero, 1);
            view.FollowActive = true;
            Assert.IsTrue(NpcInspector.TryEnterState(npc, npc.Program.FindState("S7"), out _));
            Apply(graph, npc);
            view.Refresh();
            var shown = new Rect(-view.Pan / view.Zoom, view.FixedSize.Value / view.Zoom);
            Assert.IsTrue(shown.Contains(At(graph, "S7").Rect.center), shown + " " + At(graph, "S7").Rect);
        }

        // ── ways around ──

        private static Rect Shrunk(Rect r, float by) => new Rect(r.x + by, r.y + by, r.width - 2 * by, r.height - 2 * by);

        // the states a node is, or lies in
        private static HashSet<int> Around(BrainProgram program, BrainGraphNode node)
        {
            var set = new HashSet<int>();
            for (var s = node.State; s > 0; s = program.State(s).Parent) set.Add(s);
            return set;
        }

        // nothing that is drawn of an arrow (and, for a chip, the line it unfolds to) passes through a block or a frame it neither starts nor ends in, and no chip lies on one
        private static void AssertAround(BrainGraphModel graph, string what, bool chipsClear = true)
        {
            var program = graph.Program;
            var nodes = graph.Blocks.Concat(graph.Frames).ToList();
            foreach (var edge in graph.Edges)
            {
                var own = Around(program, edge.From);
                own.UnionWith(Around(program, edge.To));
                foreach (var node in nodes)
                {
                    if (node == edge.From || node == edge.To) continue;
                    if (node.IsState && own.Contains(node.State)) continue; // a frame around an end
                    // what lies on top of an end cannot be avoided
                    if (node.Rect.Overlaps(edge.From.Rect) || node.Rect.Overlaps(edge.To.Rect)) continue;
                    if (node.Hidden) continue;
                    // (the words of a failure are made only when there is one: there are a million pairs here)
                    var inner = Shrunk(node.Rect, 1);
                    if (BrainGraphRouter.Crosses(edge.Line, inner) || BrainGraphRouter.Crosses(edge.Path, inner))
                        Assert.Fail(what + ": " + edge + " goes through " + node + " " + node.Rect + ": " + string.Join(" ", edge.Path));
                    if (edge.Chip && chipsClear && edge.ChipRect.Overlaps(inner))
                        Assert.Fail(what + ": the chip of " + edge + " lies on " + node);
                }
                Assert.GreaterOrEqual(edge.Line.Length, 2);
                foreach (var point in edge.Path.Concat(edge.Line))
                    if (point.x < -1 || point.y < -1 || point.x > graph.Size.x + 1 || point.y > graph.Size.y + 1) Assert.Fail(what + ": " + edge + " leaves the canvas at " + point);
            }
        }

        [Test]
        public void No_arrow_of_the_builds_passes_through_a_block_or_a_frame_it_does_not_start_or_end_in()
        {
            foreach (var file in new[] { "npc.lorebuild", "npc-stage7.lorebuild", "npc-stage7-edited.lorebuild", "npc-stage7-limits.lorebuild" })
            {
                var built = Load(file);
                var seen = new HashSet<BrainProgram>();
                foreach (var npc in built.Data.Npcs)
                {
                    if (!seen.Add(npc.Program)) continue;
                    var drawn = BrainGraphModel.Build(npc.Program, built.Layout.For(npc.Id, npc.Program, out _));
                    AssertAround(drawn, file + " " + npc.Program.Name);
                    if (npc.Program.StateCount < 100) AssertAround(BrainGraphModel.Build(npc.Program), file + " " + npc.Program.Name + " arranged");
                }
            }
        }

        // states in a grid with arrows across all of it, a frame in the middle of a row, “any time” and “back” arrows
        private static BrainGraphModel Crowded(float across, float down)
        {
            var b = new BrainBuilder("crowd");
            var go = b.Memory("go", false);
            var states = new List<NpcStateBuilder>();
            for (var i = 0; i < 25; i++)
            {
                if (i != 12)
                {
                    states.Add(b.Probe("S" + i));
                    continue;
                }
                var middle = b.Composite("S12");
                var inner = middle.Probe("In");
                var other = middle.Probe("Other");
                inner.OnSuccess(other);
                middle.Start(inner);
                states.Add(middle);
            }
            var random = new System.Random(3);
            for (var i = 0; i < 40; i++)
            {
                var from = random.Next(25);
                states[from].To(states[random.Next(25)]).When(NpcWhen.True(go));
            }
            states[10].To(states[14]).On(Shout); // straight through the frame
            states[2].To(states[22]).On(Shout);
            states[0].To(states[0]).When(NpcWhen.True(go));
            foreach (var i in new[] { 4, 11, 20, 24 }) b.Any(states[i]).On(Shout);
            states[1].OnFinished(BrainBuilder.Back);
            states[23].OnFinished(BrainBuilder.Back);
            b.Start(states[0]);
            var program = b.Build();
            var places = new Dictionary<long, Vector2>();
            for (var i = 0; i < 25; i++) places[program.State(program.FindState("S" + i)).Key] = new Vector2(i % 5 * across, i / 5 * down);
            return BrainGraphModel.Build(program, places);
        }

        [Test]
        public void In_a_crowd_of_states_the_arrows_go_around_whether_they_have_much_room_or_little()
        {
            var roomy = Crowded(360, 220);
            AssertAround(roomy, "roomy");
            Assert.Greater(roomy.Edges.Count(e => e.Routed), 15);
            var across = roomy.Edges.Single(e => e.From.Title == "S10" && e.To.Title == "S14" && e.Label == "Shout");
            Assert.IsTrue(across.Routed, "the straight line would go through the frame");
            AssertAround(Crowded(268, 90), "tight", false);
            // states on top of each other cannot be gone around, and are still drawn
            Assert.DoesNotThrow(() => Crowded(40, 20));
        }

        [Test]
        public void One_level_full_of_states_and_arrows_is_still_made_without_waiting()
        {
            var b = new BrainBuilder("dense");
            var go = b.Memory("go", false);
            var states = Enumerable.Range(0, 150).Select(i => b.Probe("S" + i)).ToList();
            var random = new System.Random(11);
            for (var i = 0; i < 380; i++) states[random.Next(150)].To(states[random.Next(150)]).When(NpcWhen.True(go));
            for (var i = 0; i < 20; i++) b.Any(states[random.Next(150)]).On(Shout);
            b.Start(states[0]);
            var program = b.Build();
            var places = new Dictionary<long, Vector2>();
            // as a careless hand leaves them: in rough rows, none quite where its neighbour is
            for (var i = 0; i < 150; i++) places[program.State(program.FindState("S" + i)).Key] = new Vector2(i % 12 * 340 + random.Next(60), i / 12 * 190 + random.Next(50));

            var watch = Stopwatch.StartNew();
            var graph = BrainGraphModel.Build(program, places);
            var seconds = watch.Elapsed.TotalSeconds;
            UnityEngine.Debug.Log($"dense level: {graph.Edges.Count} arrows, {graph.Edges.Count(e => e.Routed)} routed, {graph.Edges.Count(e => e.Chip)} chips, {seconds * 1000:0} ms");
            Assert.Less(seconds, 4);
            Assert.AreEqual(program.TransitionCount, graph.Edges.Count);
        }

        [Test]
        public void A_far_at_any_time_or_back_arrow_is_a_chip_at_its_state_and_a_near_one_a_line()
        {
            var guard = Load("npc.lorebuild").Graph(0x401);
            var chips = guard.Edges.Where(e => e.Chip).ToList();
            CollectionAssert.AreEquivalent(new[] { "Any time: PlayerTalks", "Any time: Alarm", "done → Back", "done → Back" }, chips.Select(e => e.Words));
            Assert.IsTrue(guard.AnyState(0).Hidden);
            Assert.IsTrue(guard.Back(0).Hidden);
            foreach (var edge in chips)
            {
                var any = edge.From.Kind == BrainGraphNodeKind.AnyState;
                var state = any ? edge.To : edge.From;
                Assert.Less(BrainGraphEdge.Length(edge.ChipLine), 80, edge.ToString());
                var atState = any ? edge.ChipLine[edge.ChipLine.Length - 1] : edge.ChipLine[0];
                Assert.Less(Vector2.Distance(atState, new Vector2(Mathf.Clamp(atState.x, state.Rect.xMin, state.Rect.xMax), Mathf.Clamp(atState.y, state.Rect.yMin, state.Rect.yMax))), 1, "its short arrow touches the state");
                Assert.AreSame(edge, guard.LabelUnder(edge.ChipRect.center), "a click on the chip is a click on the arrow");
                Assert.IsTrue(guard.ShowsLabel(edge, 0.4f, true), "it is all there is of the arrow");
                Assert.IsTrue(guard.AreaOf(edge).Contains(state.Rect.center));
            }
            foreach (var a in chips)
                foreach (var b in chips)
                    if (a != b) Assert.IsFalse(a.ChipRect.Overlaps(b.ChipRect));

            var near = Load("npc-stage7.lorebuild").Graph(0x7501);
            Assert.IsFalse(near.Edges.Any(e => e.Chip), "its only “at any time” arrow is short");
            Assert.IsFalse(near.AnyState(0).Hidden);
        }

        [Test]
        public void The_whole_line_of_a_chip_and_its_marker_are_seen_when_the_arrow_is_picked_or_pointed_at()
        {
            var graph = Load("npc.lorebuild").Graph(0x401);
            var view = new BrainGraphView { FixedSize = new Vector2(2400, 1200), Clock = () => 0 };
            view.Show(graph);
            view.Refresh();
            var edge = graph.Edges.First(e => e.Chip && e.From == graph.AnyState(0));
            var marker = view.Q("any-0");
            Assert.AreEqual(DisplayStyle.None, marker.style.display.value);
            Assert.IsFalse(view.Unfolded(edge));

            view.Hover(edge);
            Assert.IsTrue(view.Unfolded(edge));
            Assert.AreEqual(DisplayStyle.Flex, marker.style.display.value);
            view.Hover(null);
            Assert.AreEqual(DisplayStyle.None, marker.style.display.value);

            var rig = new NpcRig();
            var npc = rig.World.Spawn(graph.Program, new NpcSpawn { NpcId = Id(0x401) });
            graph.Apply(NpcInspector.Snapshot(npc), i => NpcInspector.LastVerdict(npc, i), null, -1, 0, edge.Transition);
            view.Refresh();
            Assert.IsTrue(view.Unfolded(edge));
            Assert.AreEqual(DisplayStyle.Flex, marker.style.display.value);
            Assert.AreSame(edge, graph.EdgeAt(edge.Path[edge.Path.Length / 2], 3), "the line that is shown can be hovered");
        }

        [Test]
        public void A_program_of_a_thousand_states_is_built_and_looked_at_without_waiting()
        {
            var built = Load("npc-stage7-limits.lorebuild");
            var program = built.Program(0x7812);
            Assert.AreEqual(1001, program.StateCount);

            var watch = Stopwatch.StartNew();
            var graph = built.Graph(0x7812);
            var model = watch.Elapsed.TotalSeconds;
            var view = new BrainGraphView { FixedSize = new Vector2(1200, 800), Clock = () => 0 };
            view.Show(graph);
            var elements = watch.Elapsed.TotalSeconds - model;
            var rig = new NpcRig();
            var npc = rig.World.Spawn(program, new NpcSpawn { NpcId = Id(0x7812) });
            npc.Observe = true;
            rig.Tick();
            watch.Restart();
            for (var i = 0; i < 10; i++)
            {
                Apply(graph, npc, i);
                view.Refresh();
            }
            var looks = watch.Elapsed.TotalSeconds / 10;
            UnityEngine.Debug.Log($"graph of {program.StateCount} states, {graph.Edges.Count} arrows: model {model * 1000:0} ms, elements {elements * 1000:0} ms, a look {looks * 1000:0.0} ms");

            Assert.Less(model, 2);
            Assert.Less(elements, 2);
            Assert.Less(looks, 0.1);
            // a brain too big to read at once opens where the NPC is, with words only for what is seen
            Assert.GreaterOrEqual(view.Zoom, 0.5f);
            Assert.Less(view.Q("graph-labels").childCount, graph.Edges.Count / 4);
            AssertTidy(graph, false);
        }
    }
}
