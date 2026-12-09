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
    /// The graph of the NPC Monitor: the layout a build brings (<c>npc/layout.bin</c>, also damaged), where the blocks and frames go (as drawn in Loreman, or arranged), what the colours and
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
            var drawn = Offset(beggar, "Sit", "Beg"); // drawn at (340, 40) from it: moved apart for the words of the arrow, if at all
            Assert.That(drawn.x, Is.InRange(336, 480));
            Assert.That(drawn.y, Is.InRange(32, 48));
            Assert.AreEqual(1, beggar.PlacedLevels);
            Assert.AreEqual(0, beggar.ArrangedLevels);

            var guard = built.Graph(0x401);
            Assert.AreEqual(BrainGraphNodeKind.Frame, At(guard, "Patrol").Kind);
            Assert.AreEqual("sub-brain", At(guard, "Patrol").Subtitle);
            // the sub-brain's own canvas, inside the frame: a row stays a row, in its order, and what was higher stays higher
            Assert.AreEqual(0, Offset(guard, "Patrol/Go out", "Patrol/Rest").y);
            Assert.AreEqual(0, Offset(guard, "Patrol/Go out", "Patrol/Go back").y);
            Assert.Greater(At(guard, "Patrol/Rest").Rect.xMin, At(guard, "Patrol/Go out").Rect.xMax);
            Assert.Greater(At(guard, "Patrol/Go back").Rect.xMin, At(guard, "Patrol/Rest").Rect.xMax);
            Assert.Greater(At(guard, "Patrol/Done").Rect.xMin, At(guard, "Patrol/Go back").Rect.xMax);
            Assert.Less(At(guard, "Patrol/Done").Rect.y, At(guard, "Patrol/Go back").Rect.y);
            Assert.Greater(At(guard, "Patrol/Tired").Rect.y, At(guard, "Patrol/Go back").Rect.y);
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
            CollectionAssert.Contains(labels, "end: Tired", "the named exit of the sub-brain");
            CollectionAssert.Contains(labels, "end: success");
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
            Assert.Greater(At(humming, "Hum").Rect.xMin, At(humming, "Pause").Rect.xMax);
            Assert.AreEqual(-1, humming.Program.FindState("Gossip"));
            // sub-brains in sub-brains: frames in frames
            Assert.AreEqual(BrainGraphNodeKind.Frame, At(warden, "Patrol/Out").Kind);
            Assert.AreEqual(2, At(warden, "Patrol/Out/Walk").Depth);
            Assert.AreEqual(0, Offset(warden, "Patrol/Out/Walk", "Patrol/Out/Linger").y);
            Assert.Greater(At(warden, "Patrol/Out/Linger").Rect.xMin, At(warden, "Patrol/Out/Walk").Rect.xMax);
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
        public void States_all_in_one_spot_are_arranged_states_on_top_of_each_other_are_pulled_apart_and_a_state_without_a_place_goes_below()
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
            AssertTidy(heaped);
            Assert.AreEqual(2, heaped.Edges.Count);
            AssertReadable(heaped, "heaped");

            var part = BrainGraphModel.Build(program, new Dictionary<long, Vector2> { [Key("A")] = new Vector2(0, 0), [Key("B")] = new Vector2(400, 0) });
            Assert.AreEqual(0, Offset(part, "A", "B").y);
            Assert.That(Offset(part, "A", "B").x, Is.InRange(392, 480));
            Assert.Greater(At(part, "C").Rect.yMin, At(part, "A").Rect.yMax);
            AssertTidy(part);

            // far apart, as a hostile or careless layout may have them: still a canvas, still drawn
            var far = BrainGraphModel.Build(program, new Dictionary<long, Vector2> { [Key("A")] = new Vector2(-1_000_000, 0), [Key("B")] = new Vector2(1_000_000, 0), [Key("C")] = new Vector2(0, 1_000_000) });
            var view = new BrainGraphView { FixedSize = new Vector2(800, 600) };
            view.Show(far);
            view.Refresh();
            view.FrameAll();
            Assert.Less(far.Size.x, 4000, "what is absurdly far apart is drawn closer");
            Assert.Less(far.Size.y, 4000);
            AssertReadable(far, "far");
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
            Assert.AreEqual(NpcTransitionVerdict.NoEvent, Edge(graph, "Any time", "Fight").Verdict);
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
            Assert.AreEqual(1, Edge(graph, "Fight", "Resume").Flash);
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
            Assert.AreEqual("Patrol › Rest", root.Q<Label>("state-title").text);
            StringAssert.StartsWith("Action · ", root.Q<Label>("state-kind").text);
            Assert.AreEqual(DisplayStyle.None, root.Q("state-status").style.display.value, "the NPC is not there");
            Assert.AreEqual("Patrol/Rest", root.Q<DropdownField>("enter-state").value);
            Assert.AreEqual(DisplayStyle.Flex, root.Q("state-reason").style.display.value);
            StringAssert.StartsWith("Walk → Rest: ", root.Q<Label>("state-summary").text, "why not, in one line: the way there from Walk");
            Assert.AreEqual(DisplayStyle.None, root.Q("state-rows").style.display.value, "no list that says it again");

            window.Model.ToggleBreakpoint(false);
            window.Refresh();
            var dot = window.GraphElement.Q("state-" + rest).Q("breakpoint-dot");
            Assert.AreEqual(DisplayStyle.Flex, dot.style.display.value);
            Assert.AreEqual("● Breakpoint", root.Q<Button>("graph-breakpoint").text);
            StringAssert.StartsWith("Remove", root.Q<Button>("graph-breakpoint").tooltip);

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
                    if (BrainGraphLattice.Crosses(edge.Line, inner) || BrainGraphLattice.Crosses(edge.Path, inner))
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
            UnityEngine.Debug.Log($"dense level: {graph.Edges.Count} arrows, {graph.Links.Count(l => l.Routed)} lines routed, {graph.Links.Count(l => l.Chip)} chips, {graph.Links.Count(l => l.Badge)} badges, {seconds * 1000:0} ms");
            Assert.Less(seconds, 4);
            Assert.AreEqual(program.TransitionCount, graph.Edges.Count);
            // past the budget of the careful search the rules still hold: no line through a block, on another, or with words on something
            AssertReadable(graph, "dense");
            AssertAround(graph, "dense");
        }

        [Test]
        public void A_far_at_any_time_or_back_arrow_is_a_chip_at_its_state_and_a_near_one_a_line()
        {
            var guard = Load("npc.lorebuild").Graph(0x401);
            var chips = guard.Edges.Where(e => e.Chip).ToList();
            CollectionAssert.AreEquivalent(new[] { "Any time: PlayerTalks", "Any time: Alarm", "end → Resume", "end → Resume" }, chips.Select(e => e.Words));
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
            Assert.IsFalse(near.Edges.Any(e => e.Chip), "its only “Any time” arrow is short");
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

        // ── every arrow can be read ──

        private const float Lane = BrainGraphLattice.Cell - 0.1f;

        private static Rect OfBlock(BrainGraphNode node) => node.Rect;

        // is a point on the line through the corners of a way
        private static bool OnLine(Vector2[] corners, Vector2 point)
        {
            for (var i = 1; i < corners.Length; i++)
            {
                var a = corners[i - 1];
                var b = corners[i];
                if (point.x >= Mathf.Min(a.x, b.x) - 0.6f && point.x <= Mathf.Max(a.x, b.x) + 0.6f && point.y >= Mathf.Min(a.y, b.y) - 0.6f && point.y <= Mathf.Max(a.y, b.y) + 0.6f) return true;
            }
            return false;
        }

        // The rules a graph is read by: every end has a place of its own, no two lines run on or right beside each other, every line has its words on itself and clear of everything else.
        private static void AssertReadable(BrainGraphModel graph, string what)
        {
            var program = graph.Program;
            var ends = new List<(Vector2 At, string Of)>();
            var runs = new List<(bool Across, float At, float Low, float High, int Link)>();
            var words = new List<(Rect Rect, int Link)>();
            var links = graph.Links;
            var pairs = new HashSet<(BrainGraphNode, BrainGraphNode)>();
            Assert.AreEqual(graph.Edges.Count, links.Sum(l => l.Edges.Count), what + ": every transition is on one line");
            for (var n = 0; n < links.Count; n++)
            {
                var link = links[n];
                var name = what + ": " + link;
                if (!pairs.Add((link.From, link.To))) Assert.Fail(name + " is drawn twice: transitions between one pair in one direction share a line");
                if (link.Edges.Any(e => e.From != link.From || e.To != link.To || e.Link != link)) Assert.Fail(name + " holds a transition of another pair");
                if (link.Words.Length == 0) Assert.Fail(name + " has nothing written on it");
                if (link.Chip)
                {
                    ends.Add((link.From.Kind == BrainGraphNodeKind.AnyState ? link.ChipLine[1] : link.ChipLine[0], name));
                    words.Add((link.ChipRect, n));
                    continue;
                }
                if (!link.Routed || link.Shares) Assert.Fail(name + " found no way of its own (routed " + link.Routed + ", shares " + link.Shares + ")");
                var corners = link.Corners;
                ends.Add((corners[0], name + " (start)"));
                ends.Add((corners[corners.Length - 1], name + " (end)"));
                for (var i = 1; i < corners.Length; i++)
                {
                    var a = corners[i - 1];
                    var b = corners[i];
                    var across = Mathf.Abs(a.y - b.y) < 0.5f;
                    if (!across && Mathf.Abs(a.x - b.x) >= 0.5f) Assert.Fail(name + " runs at a slant: " + a + " " + b);
                    runs.Add(across ? (true, a.y, Mathf.Min(a.x, b.x), Mathf.Max(a.x, b.x), n) : (false, a.x, Mathf.Min(a.y, b.y), Mathf.Max(a.y, b.y), n));
                }
                if (link.WordsWidth <= 0) Assert.Fail(name + " has no place for its words");
                if (!OnLine(corners, link.LabelAt)) Assert.Fail(name + ": its words are not on it: " + link.LabelAt + " " + string.Join(" ", corners));
                if (link.Badge && (link.Words != link.Letter || link.WordsWidth > BrainGraphLattice.BadgeWidth)) Assert.Fail(name + " has a badge without its letter");
                words.Add((link.WordsRect, n));
            }
            foreach (var start in graph.Starts) ends.Add((start.To, what + ": a start"));
            Assert.AreEqual(links.Count(l => l.Badge), links.Where(l => l.Badge).Select(l => l.Letter).Distinct().Count(), what + ": letters are told apart");

            ends.Sort((a, b) => a.At.x.CompareTo(b.At.x));
            for (var i = 0; i < ends.Count; i++)
                for (var j = i + 1; j < ends.Count && ends[j].At.x - ends[i].At.x < Lane; j++)
                    if (Vector2.Distance(ends[i].At, ends[j].At) < Lane) Assert.Fail(ends[i].Of + " and " + ends[j].Of + " attach at " + ends[i].At + " " + ends[j].At);

            foreach (var across in new[] { true, false })
            {
                var of = runs.Where(r => r.Across == across).OrderBy(r => r.At).ToList();
                for (var i = 0; i < of.Count; i++)
                    for (var j = i + 1; j < of.Count && of[j].At - of[i].At < Lane; j++)
                    {
                        var a = of[i];
                        var b = of[j];
                        if (a.Link != b.Link && Mathf.Min(a.High, b.High) - Mathf.Max(a.Low, b.Low) > -Lane)
                            Assert.Fail(what + ": " + links[a.Link] + " and " + links[b.Link] + " run together " + (across ? "across at " : "upright at ") + a.At + " " + b.At);
                    }
            }

            var blocks = graph.Blocks.Concat(graph.Frames).Where(x => !x.Hidden).ToList();
            var sorted = words.OrderBy(w => w.Rect.x).ToList();
            for (var i = 0; i < sorted.Count; i++)
            {
                var (rect, n) = sorted[i];
                var link = links[n];
                var inner = Shrunk(rect, 0.5f);
                for (var j = i + 1; j < sorted.Count && sorted[j].Rect.x < rect.xMax; j++)
                    if (inner.Overlaps(Shrunk(sorted[j].Rect, 0.5f))) Assert.Fail(what + ": the words of " + link + " and " + links[sorted[j].Link] + " cover each other " + rect + " " + sorted[j].Rect);
                var around = Around(program, link.From);
                around.UnionWith(Around(program, link.To));
                foreach (var node in blocks)
                {
                    // a frame around an end holds the words of what is inside it
                    if (node.Kind == BrainGraphNodeKind.Frame && around.Contains(node.State) && node != link.From && node != link.To) continue;
                    if (node.Kind == BrainGraphNodeKind.Frame && node.Rect.Contains(rect.min) && node.Rect.Contains(rect.max)) continue;
                    if (inner.Overlaps(OfBlock(node))) Assert.Fail(what + ": the words of " + link + " lie on " + node + " " + rect + " " + node.Rect);
                }
                foreach (var run in runs)
                {
                    if (run.Link == n) continue;
                    var line = run.Across ? Rect.MinMaxRect(run.Low, run.At - 0.5f, run.High, run.At + 0.5f) : Rect.MinMaxRect(run.At - 0.5f, run.Low, run.At + 0.5f, run.High);
                    if (inner.Overlaps(line)) Assert.Fail(what + ": " + links[run.Link] + " passes through the words of " + link + " " + rect);
                }
            }
        }

        [Test]
        public void Every_arrow_of_the_builds_has_ports_a_lane_and_words_of_its_own()
        {
            foreach (var file in new[] { "npc.lorebuild", "npc-stage7.lorebuild", "npc-stage7-edited.lorebuild", "npc-stage7-limits.lorebuild" })
            {
                var built = Load(file);
                var seen = new HashSet<BrainProgram>();
                foreach (var npc in built.Data.Npcs)
                {
                    if (!seen.Add(npc.Program)) continue;
                    AssertReadable(BrainGraphModel.Build(npc.Program, built.Layout.For(npc.Id, npc.Program, out _)), file + " " + npc.Program.Name);
                    if (npc.Program.StateCount < 100) AssertReadable(BrainGraphModel.Build(npc.Program), file + " " + npc.Program.Name + " arranged");
                }
            }
            AssertReadable(Crowded(360, 220), "roomy");
            AssertReadable(Crowded(268, 90), "tight");
            AssertReadable(Crowded(40, 20), "heaped crowd");
        }

        // states strewn over a grid, with arrows between any of them: there and back, several for one pair, to themselves, “any time” and “back”, one composite with states of its own
        private static BrainGraphModel Random(int seed)
        {
            var random = new System.Random(seed);
            var b = new BrainBuilder("random" + seed);
            var go = b.Memory("go", false);
            var memory = b.Memory("somethingWithALongName", 1);
            var count = random.Next(5, 17);
            var states = new List<NpcStateBuilder>();
            var frame = random.Next(count);
            for (var i = 0; i < count; i++)
            {
                if (i != frame)
                {
                    states.Add(b.Probe("S" + i));
                    continue;
                }
                var level = b.Composite("S" + i);
                var one = level.Probe("One");
                var two = level.Probe("Two");
                one.OnSuccess(two);
                two.OnSuccess(one);
                one.To(two).When(NpcWhen.True(go));
                level.Start(one);
                states.Add(level);
            }
            var events = Enumerable.Range(0, 4).Select(i => new NpcEventType("Something" + new string('x', i * 6))).ToArray();
            var arrows = random.Next(count, count * 3);
            for (var i = 0; i < arrows; i++)
            {
                var from = states[random.Next(count)];
                var to = states[random.Next(count)];
                switch (random.Next(4))
                {
                    case 0: from.To(to).When(NpcWhen.True(go)); break;
                    case 1: from.To(to).When(NpcWhen.GreaterOrEqual(memory, i)); break;
                    case 2: from.To(to).On(events[random.Next(events.Length)]); break;
                    default:
                        from.To(to).When(NpcWhen.True(go));
                        to.To(from).When(NpcWhen.True(go));
                        break;
                }
            }
            for (var i = random.Next(3); i > 0; i--) b.Any(states[random.Next(count)]).On(events[0]);
            if (random.Next(2) == 0) states[random.Next(count)].OnFinished(BrainBuilder.Back);
            b.Start(states[0]);
            var program = b.Build();
            var places = new Dictionary<long, Vector2>();
            var columns = random.Next(2, 6);
            for (var i = 0; i < count; i++)
                places[program.State(program.FindState("S" + i)).Key] = new Vector2(i % columns * 340 + random.Next(120), i / columns * 190 + random.Next(70));
            return BrainGraphModel.Build(program, random.Next(5) == 0 ? null : places);
        }

        [Test]
        public void Random_graphs_keep_the_same_rules()
        {
            var badges = 0;
            var lines = 0;
            for (var seed = 1; seed <= 40; seed++)
            {
                var graph = Random(seed);
                AssertReadable(graph, "seed " + seed);
                AssertAround(graph, "seed " + seed);
                AssertTidy(graph);
                badges += graph.Links.Count(l => l.Badge);
                lines += graph.Links.Count;
            }
            UnityEngine.Debug.Log($"random graphs: {lines} lines, {badges} badges");
            Assert.Less(badges, lines / 20, "words nearly always fit on their lines");
        }

        [Test]
        public void Transitions_of_one_pair_in_one_direction_are_one_line_with_a_count_and_the_way_back_is_a_line_of_its_own()
        {
            var b = new BrainBuilder("pairs");
            var go = b.Memory("go", false);
            var walk = b.Probe("Walk");
            var rest = b.Probe("Rest");
            walk.To(rest).On(Shout);
            walk.OnSuccess(rest);
            walk.To(rest).When(NpcWhen.True(go));
            rest.OnSuccess(walk);
            b.Start(walk);
            var rig = new NpcRig();
            var npc = rig.Spawn(b);
            npc.Observe = true;
            rig.Tick();
            var graph = BrainGraphModel.Build(npc.Program, null, i => NpcInspector.Transition(npc, i).Condition);
            AssertReadable(graph, "pairs");

            Assert.AreEqual(4, graph.Edges.Count);
            Assert.AreEqual(2, graph.Links.Count);
            var there = graph.Links.Single(l => l.From.Title == "Walk");
            var back = graph.Links.Single(l => l.From.Title == "Rest");
            Assert.AreEqual(3, there.Edges.Count);
            Assert.AreEqual("×3", there.Words);
            Assert.AreEqual("end: success", back.Words);

            var rows = graph.Edges.Select(e => BrainWhy.Connection(npc.Program, e, NpcInspector.Transition(npc, e.Transition)).ToString()).ToList();
            Assert.AreEqual(4, rows.Count);
            CollectionAssert.Contains(rows, "[×3] Walk → Rest · on Shout");
            CollectionAssert.Contains(rows, "[×3] Walk → Rest · end: success");
            CollectionAssert.Contains(rows, "[×3] Walk → Rest · if go == true");
            Assert.AreEqual("Rest → Walk · end: success", rows[3]);

            var view = new BrainGraphView { FixedSize = new Vector2(1200, 700), Clock = () => 0, Describe = e => "one " + e.Transition };
            view.Show(graph);
            Apply(graph, npc);
            view.Refresh();
            view.SetView(Vector2.zero, 1);
            var tip = view.ArrowTooltip(there.LabelAt, view);
            StringAssert.StartsWith("3 transitions drawn as one line", tip);
            foreach (var edge in there.Edges) StringAssert.Contains("one " + edge.Transition, tip);
        }

        [Test]
        public void An_arrow_to_an_exit_further_out_leaves_the_frames_around_its_state()
        {
            var b = new BrainBuilder("nested");
            var given = b.ExitFailure("Given up");
            var job = b.Composite("Job");
            var fetch = job.Composite("Fetch");
            var walk = fetch.Probe("Walk");
            var take = fetch.Probe("Take");
            walk.OnSuccess(take);
            walk.OnFailure(given);
            take.OnFailure(given);
            take.To(take).On(Shout);
            fetch.Start(walk);
            var bring = job.Probe("Bring");
            fetch.OnSuccess(bring);
            bring.OnSuccess(fetch);
            job.Start(fetch);
            b.Start(job);
            var graph = BrainGraphModel.Build(b.Build());
            AssertReadable(graph, "nested");
            AssertAround(graph, "nested");
            var out0 = graph.Links.Single(l => l.From.Title == "Walk" && l.To.Title == "Given up");
            Assert.IsTrue(At(graph, "Job/Fetch/Walk").Rect.Contains(out0.Corners[0]) || OnSide(At(graph, "Job/Fetch/Walk").Rect, out0.Corners[0]), "it starts at its state");
            Assert.IsTrue(OnSide(At(graph, "Given up").Rect, out0.Corners[out0.Corners.Length - 1]), "and ends at the exit");
            var loop = graph.Links.Single(l => l.From == l.To);
            Assert.IsTrue(OnSide(loop.From.Rect, loop.Corners[0]) && OnSide(loop.From.Rect, loop.Corners[loop.Corners.Length - 1]));
        }

        private static bool OnSide(Rect r, Vector2 p) =>
            p.x >= r.xMin - 0.5f && p.x <= r.xMax + 0.5f && p.y >= r.yMin - 0.5f && p.y <= r.yMax + 0.5f
            && (Mathf.Abs(p.x - r.xMin) < 0.5f || Mathf.Abs(p.x - r.xMax) < 0.5f || Mathf.Abs(p.y - r.yMin) < 0.5f || Mathf.Abs(p.y - r.yMax) < 0.5f);

        [Test]
        public void Where_there_is_no_room_for_words_on_a_line_a_badge_goes_on_it()
        {
            var lattice = new BrainGraphLattice(0, 0, 20, 12);
            var left = new Rect(16, 48, 64, 80);
            var right = new Rect(176, 48, 64, 80);
            lattice.BlockWithPorts(left);
            lattice.BlockWithPorts(right);
            var way = lattice.Find(new BrainGraphLattice.Request
            {
                From = lattice.PortsOf(left, (side, p) => side == 0 ? 0 : 1000), To = lattice.PortsOf(right, (side, p) => side == 2 ? 0 : 1000), Target = right, WordsWidth = 400,
            });
            Assert.IsNotNull(way);
            Assert.IsFalse(way.HasWords, "words wider than the canvas fit nowhere");
            lattice.Mark(way, 1);
            Assert.IsFalse(lattice.PlaceWords(way, 400, 1));
            Assert.IsTrue(lattice.PlaceWords(way, BrainGraphLattice.BadgeWidth, 1));
            var corners = lattice.CornersOf(way);
            Assert.AreEqual(2, corners.Count, "straight across");
            Assert.IsTrue(OnLine(corners.ToArray(), way.WordsAt));
        }

        [Test]
        public void A_hop_is_drawn_where_one_line_goes_over_another_but_not_a_wave_over_many()
        {
            var corners = new[] { new Vector2(0, 0), new Vector2(320, 0) };
            var lone = BrainGraphLattice.Drawn(corners, new[] { new Vector2(64, 0), new Vector2(160, 0) });
            Assert.AreEqual(-6, lone.Min(p => p.y), 0.01f);
            var many = BrainGraphLattice.Drawn(corners, new[] { new Vector2(64, 0), new Vector2(80, 0), new Vector2(96, 0), new Vector2(112, 0) });
            Assert.AreEqual(2, many.Length, "straight through");
        }

        [Test]
        public void Pointing_at_a_state_or_an_arrow_lights_its_arrows_and_picking_one_keeps_it_lit()
        {
            var rig = new NpcRig();
            var npc = rig.Spawn(Guard());
            npc.Observe = true;
            rig.Tick();
            var graph = BrainGraphModel.Build(npc.Program);
            var view = new BrainGraphView { FixedSize = new Vector2(1600, 900), Clock = () => 0 };
            view.Show(graph);
            Apply(graph, npc);
            view.Refresh();
            view.SetView(Vector2.zero, 1);
            Assert.IsFalse(graph.Edges.Any(view.Lit), "nothing is pointed at: all arrows as usual");

            var fight = At(graph, "Fight");
            view.Point(fight.Rect.center);
            foreach (var edge in graph.Edges) Assert.AreEqual(edge.From == fight || edge.To == fight, view.Lit(edge), edge.ToString());
            Assert.AreEqual(0.45f, view.Q("state-" + At(graph, "Patrol/Rest").State).style.opacity.value, 0.001f, "what it does not touch steps back");
            Assert.AreEqual(1f, view.Q("state-" + fight.State).style.opacity.value, 0.001f);

            var back = Edge(graph, "Rest", "Walk");
            view.Point(back.LabelAt);
            foreach (var edge in graph.Edges) Assert.AreEqual(edge == back, view.Lit(edge), edge.ToString());
            Assert.AreEqual(1f, view.Q("state-" + At(graph, "Patrol/Walk").State).style.opacity.value, 0.001f, "both of its ends");

            view.Point(new Vector2(-500, -500));
            Assert.IsFalse(graph.Edges.Any(view.Lit));

            var picked = Edge(graph, "Walk", "Rest");
            graph.Apply(NpcInspector.Snapshot(npc), i => NpcInspector.LastVerdict(npc, i), null, -1, 0, picked.Transition);
            view.Refresh();
            foreach (var edge in graph.Edges) Assert.AreEqual(edge == picked, view.Lit(edge), edge.ToString());

            graph.Apply(NpcInspector.Snapshot(npc), i => NpcInspector.LastVerdict(npc, i), null, fight.State, 0);
            view.Refresh();
            foreach (var edge in graph.Edges) Assert.AreEqual(edge.From == fight || edge.To == fight, view.Lit(edge), "a picked state: " + edge);
        }

        // ── in and out of a state ──

        private static readonly NpcEventType Alarm = new NpcEventType("Alarm");

        private static BrainBuilder Beat()
        {
            var b = new BrainBuilder("beat");
            var go = b.Memory("go", false);
            var patrol = b.Composite("Patrol");
            var walk = patrol.Probe("Walk");
            var rest = patrol.Probe("Rest");
            patrol.Start(walk);
            var fight = b.Probe("Fight");
            var home = b.Probe("Home");
            walk.To(rest).When(NpcWhen.True(go));
            walk.To(rest).On(Shout);
            rest.OnSuccess(walk);
            patrol.To(home).When(NpcWhen.True(go));
            home.OnSuccess(patrol);
            b.Any(fight).On(Alarm).Interrupt();
            fight.OnFinished(BrainBuilder.Back);
            b.Start(patrol);
            return b;
        }

        private static (List<string> In, List<string> Out, string Counts, List<string> Inherited) InOut(NpcInstance npc, string path)
        {
            var sections = BrainWhy.Sections(NpcInspector.Snapshot(npc), npc.Program.FindState(path), i => NpcInspector.Transition(npc, i));
            return (sections.In.Select(r => r.ToString()).ToList(), sections.Out.Select(r => r.ToString()).ToList(), sections.InCount + "/" + sections.OutCount,
                sections.Inherited.Select(r => r.ToString()).ToList());
        }

        private static NpcInstance Watched(BrainBuilder brain)
        {
            var rig = new NpcRig();
            var npc = rig.Spawn(brain);
            npc.Observe = true;
            rig.Tick();
            return npc;
        }

        [Test]
        public void In_and_out_of_a_state_are_its_own_arrows_one_by_one_and_the_inherited_ones_stand_apart()
        {
            var npc = Watched(Beat());

            var walk = InOut(npc, "Patrol/Walk");
            Assert.AreEqual("1/2", walk.Counts);
            CollectionAssert.AreEqual(new[] { "← Rest · end: success", "Start of Patrol" }, walk.In);
            CollectionAssert.AreEqual(new[] { "→ Rest · if go == true [False]", "→ Rest · on Shout [Waiting]" }, walk.Out, "its own arrows only");
            CollectionAssert.AreEqual(new[]
            {
                "In · Into Patrol (starts here)", "← Home · end: success",
                "Out · Any time", "→ Fight · on Alarm [Waiting]",
                "Out · From Patrol", "→ Home · if go == true [False]",
            }, walk.Inherited, "what the states around it give it, apart");

            var rest = InOut(npc, "Patrol/Rest");
            Assert.AreEqual("2/1", rest.Counts);
            CollectionAssert.AreEqual(new[] { "← Walk · if go == true [False]", "← Walk · on Shout [Waiting]" }, rest.In, "two arrows of one pair, one by one");
            Assert.AreEqual("→ Walk · end: success", rest.Out[0], "an arrow that is not looked at needs no badge");

            var patrol = InOut(npc, "Patrol");
            CollectionAssert.AreEqual(new[] { "← Home · end: success", "Start of the brain" }, patrol.In);
            CollectionAssert.AreEqual(new[] { "→ Home · if go == true [False]" }, patrol.Out);
            CollectionAssert.AreEqual(new[] { "Out · Any time", "→ Fight · on Alarm [Waiting]" }, patrol.Inherited);

            var fight = InOut(npc, "Fight");
            Assert.AreEqual("1/1", fight.Counts);
            CollectionAssert.AreEqual(new[] { "← Any time · on Alarm [Waiting]" }, fight.In);
            CollectionAssert.AreEqual(new[] { "→ Resume · end" }, fight.Out, "the “Any time” arrow into it is not listed again");

            var sections = BrainWhy.Sections(NpcInspector.Snapshot(npc), npc.Program.FindState("Fight"), i => NpcInspector.Transition(npc, i));
            Assert.AreEqual(-1, sections.In[0].Jump);
            Assert.AreEqual(-1, sections.Out[0].Jump);
            StringAssert.Contains("Waiting for the event Alarm.", sections.In[0].Detail);
        }

        [Test]
        public void The_exits_of_a_sub_brain_lead_on_by_the_arrows_that_wait_for_them()
        {
            var b = new BrainBuilder("errand");
            var idle = b.Probe("Idle");
            var job = b.SubBrain("Job");
            var look = job.Probe("Look");
            var found = job.Exit("Found");
            var lost = job.ExitFailure("Lost");
            look.OnSuccess(found);
            look.OnFailure(lost);
            job.Start(look);
            job.OnExit("Found", idle);
            job.OnFailure(idle);
            idle.OnSuccess(job);
            b.Start(idle);
            var npc = Watched(b);

            CollectionAssert.AreEqual(new[] { "—", "Ends Job, then", "→ Idle · end: Found" }, InOut(npc, "Job/Found").Out, "what an exit ends is about the exit itself: not folded away");
            CollectionAssert.AreEqual(new[] { "← Look · end: success" }, InOut(npc, "Job/Found").In);
            CollectionAssert.AreEqual(new[] { "—", "Ends Job, then", "→ Idle · end: failure" }, InOut(npc, "Job/Lost").Out);
            CollectionAssert.AreEqual(new[] { "← Job · end: Found", "← Job · end: failure", "Start of the brain" }, InOut(npc, "Idle").In);

            var inside = InOut(npc, "Job/Look");
            CollectionAssert.AreEqual(new[] { "—", "Start of Job" }, inside.In);
            CollectionAssert.AreEqual(new[] { "→ exit Found · end: success", "→ exit Lost · end: failure" }, inside.Out);
            CollectionAssert.AreEqual(new[] { "In · Into Job (starts here)", "← Idle · end: success [Waiting]", "Out · From Job", "→ Idle · end: Found", "→ Idle · end: failure" }, inside.Inherited);
        }

        [Test]
        public void An_exit_further_out_ends_the_level_it_was_entered_from_and_a_side_branch_only_stops()
        {
            var b = new BrainBuilder("nested");
            var given = b.ExitFailure("Given up");
            var job = b.Composite("Job");
            var fetch = job.Composite("Fetch");
            var walk = fetch.Probe("Walk");
            walk.OnFailure(given);
            fetch.Start(walk);
            job.Start(fetch);
            var both = b.Parallel("Both");
            var main = both.Branch("Main");
            main.Start(main.Probe("Work"));
            var side = both.Branch("Side");
            var hum = side.Probe("Hum");
            var done = side.ExitSuccess("Done");
            hum.OnSuccess(done);
            side.Start(hum);
            b.Start(job);
            var npc = Watched(b);

            CollectionAssert.AreEqual(new[] { "← Job › Fetch › Walk · end: failure [Waiting]" }, InOut(npc, "Given up").In);
            CollectionAssert.AreEqual(new[] { "—", "Then the brain starts again" }, InOut(npc, "Given up").Out);
            CollectionAssert.AreEqual(new[] { "—", "Ends the side branch Both › Side: it only stops" }, InOut(npc, "Both/Side/Done").Out);
        }

        [Test]
        public void The_arrows_into_and_out_of_a_picked_state_have_colours_of_their_own()
        {
            var npc = Watched(Beat());
            var graph = BrainGraphModel.Build(npc.Program);
            var walk = npc.Program.FindState("Patrol/Walk");
            Apply(graph, npc, 0, walk);
            var theme = BrainGraphTheme.Dark;

            Assert.IsTrue(graph.ShowsRoles);
            Assert.AreEqual(BrainGraphRole.In, Edge(graph, "Rest", "Walk").Role);
            foreach (var edge in graph.Edges.Where(e => e.From.Title == "Walk")) Assert.AreEqual(BrainGraphRole.Out, edge.Role);
            Assert.AreEqual(BrainGraphRole.AroundOut, Edge(graph, "Patrol", "Home").Role);
            Assert.AreEqual(BrainGraphRole.AroundIn, Edge(graph, "Home", "Patrol").Role);
            Assert.AreEqual(BrainGraphRole.None, Edge(graph, "Fight", "Resume").Role);
            Assert.AreEqual(theme.In, BrainGraphView.ColourOf(Edge(graph, "Rest", "Walk"), theme));
            Assert.AreEqual(theme.Out, BrainGraphView.ColourOf(Edge(graph, "Patrol", "Home"), theme));

            Apply(graph, npc);
            Assert.IsFalse(graph.ShowsRoles);
            Assert.IsTrue(graph.Edges.All(e => e.Role == BrainGraphRole.None));
        }

        [Test]
        public void The_way_of_an_arrow_is_seen_at_any_zoom_a_dot_where_it_leaves_a_head_where_it_arrives()
        {
            foreach (var zoom in new[] { 0.3f, 0.4f, 0.5f, 0.75f, 1f, 1.5f, 2f })
            {
                var marks = BrainGraphView.ArrowMarks.At(zoom, 1.6f);
                Assert.GreaterOrEqual(marks.Head * zoom, 13f, "a head is never a speck on screen (zoom " + zoom + ")");
                Assert.LessOrEqual(marks.HalfWidth * 2, BrainGraphLattice.Cell + 1, "heads at neighbouring ports stay apart");
                Assert.GreaterOrEqual(marks.Dot * zoom, 1.2f);
                Assert.Less(marks.Dot, marks.HalfWidth, "a dot is no head");
                Assert.AreEqual(BrainGraphView.ChevronSpacing, marks.Spacing * zoom, 0.01f, "chevrons are as far apart on screen at any zoom");
            }
            Assert.GreaterOrEqual(BrainGraphView.ArrowMarks.At(1, 1.6f).Head, 16f, "clearly bigger than the old 10");
            // where the words of the arrows are read, the head fits the straight piece every arrow ends with (two cells, less the rounding of a corner)
            foreach (var zoom in new[] { 0.72f, 1f, 2f })
                Assert.LessOrEqual(BrainGraphView.ArrowMarks.At(zoom, 1.6f).Head, BrainGraphLattice.Cell * 2 - 8 + 0.01f);
        }

        [Test]
        public void Every_arrow_goes_into_its_target_straight_across_a_side_with_room_for_its_head()
        {
            var npc = Watched(Beat());
            foreach (var graph in new[] { Load("npc.lorebuild").Graph(0x401), BrainGraphModel.Build(npc.Program), BrainGraphModel.Build(Guard().Build()) })
                foreach (var link in graph.Links.Where(l => l.Routed && !l.Chip))
                {
                    var corners = link.Corners;
                    var tip = corners[corners.Length - 1];
                    var last = tip - corners[corners.Length - 2];
                    Assert.IsTrue(Mathf.Abs(last.x) < 0.01f || Mathf.Abs(last.y) < 0.01f, link + ": the last piece runs straight across");
                    Assert.GreaterOrEqual(last.magnitude, BrainGraphLattice.Cell * 2 - 0.01f, link + ": two cells straight before the head");
                    var target = link.To.Rect;
                    var onSide = Mathf.Abs(tip.x - target.xMin) < 0.5f || Mathf.Abs(tip.x - target.xMax) < 0.5f || Mathf.Abs(tip.y - target.yMin) < 0.5f || Mathf.Abs(tip.y - target.yMax) < 0.5f;
                    Assert.IsTrue(onSide, link + ": the head is at a side of the target");
                    var inside = tip + last.normalized * 4;
                    Assert.IsTrue(target.Contains(inside), link + ": it points into the target");
                    if (link.WordsRect.width > 0)
                        Assert.Greater(Distance(link.WordsRect, tip), BrainGraphView.ArrowMarks.At(1, 1.6f).Head, link + ": its words do not cover its head");
                }
        }

        private static float Distance(Rect r, Vector2 p) => new Vector2(Mathf.Max(0, r.xMin - p.x, p.x - r.xMax), Mathf.Max(0, r.yMin - p.y, p.y - r.yMax)).magnitude;

        [Test]
        public void Chevrons_point_the_way_along_a_long_line_clear_of_its_ends_and_its_words_and_move_when_lit()
        {
            var marks = BrainGraphView.ArrowMarks.At(1, 1.6f);
            var line = new[] { new Vector2(0, 0), new Vector2(1000, 0) };
            var chevrons = BrainGraphView.ChevronsOf(line, marks, Rect.zero, -1);
            Assert.GreaterOrEqual(chevrons.Count, 6);
            Assert.IsTrue(chevrons.All(c => c.Direction == Vector2.right), "they point towards the head");
            Assert.IsTrue(chevrons.All(c => c.At.x > 30 && c.At.x < 1000 - marks.Head - 30), "the dot and the head are not crowded");
            for (var i = 1; i < chevrons.Count; i++) Assert.AreEqual(BrainGraphView.ChevronSpacing, chevrons[i].At.x - chevrons[i - 1].At.x, 0.01f);

            var back = BrainGraphView.ChevronsOf(new[] { new Vector2(1000, 0), new Vector2(0, 0) }, marks, Rect.zero, -1);
            Assert.IsTrue(back.All(c => c.Direction == Vector2.left), "the other way back has them the other way round");

            var words = new Rect(400, -8, 200, 16);
            Assert.IsTrue(BrainGraphView.ChevronsOf(line, marks, words, -1).All(c => c.At.x < words.xMin - 4 || c.At.x > words.xMax + 4), "none on the words");
            Assert.AreEqual(0, BrainGraphView.ChevronsOf(new[] { new Vector2(0, 0), new Vector2(90, 0) }, marks, Rect.zero, -1).Count, "a short line has its dot and head only");

            var corner = BrainGraphLattice.Drawn(new[] { new Vector2(0, 0), new Vector2(480, 0), new Vector2(480, 480) }, null);
            Assert.IsTrue(BrainGraphView.ChevronsOf(corner, marks, Rect.zero, -1).All(c => c.Direction == Vector2.right || c.Direction == Vector2.up * -1 || c.Direction == Vector2.down * -1 || c.Direction == Vector2.up), "only on straight pieces");

            var still = BrainGraphView.ChevronsOf(line, marks, Rect.zero, 0);
            var moved = BrainGraphView.ChevronsOf(line, marks, Rect.zero, 30);
            Assert.AreEqual(still[0].At.x + 30, moved[0].At.x, 0.01f, "lit, they move towards the head");
        }

        [Test]
        public void The_chevrons_of_lit_arrows_move_while_something_is_pointed_at_and_a_moment_after_a_pick()
        {
            var npc = Watched(Beat());
            var graph = BrainGraphModel.Build(npc.Program);
            var now = 0.0;
            var view = new BrainGraphView { FixedSize = new Vector2(1200, 700), Clock = () => now };
            view.Show(graph);
            Apply(graph, npc);
            view.Refresh();
            Assert.IsFalse(view.Flowing, "nothing lit, nothing moves");
            var walk = graph.Node(npc.Program.FindState("Patrol/Walk"));
            view.HoverState(walk);
            Assert.IsTrue(view.Flowing);
            now = 100;
            Assert.IsTrue(view.Flowing, "as long as the pointer is there");
            view.HoverState(null);
            Assert.IsFalse(view.Flowing);

            Apply(graph, npc, 0, walk.State);
            view.Refresh();
            Assert.IsTrue(view.Flowing, "a pick sets them going");
            now = 110;
            Assert.IsFalse(view.Flowing, "and they come to rest: no endless motion");
            Assert.IsTrue(graph.Edges.Any(view.Lit), "still lit");
        }

        [Test]
        public void The_panel_shows_in_and_out_of_the_picked_state_and_walks_to_the_other_end()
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
            var rest = npc.Program.FindState("Patrol/Rest");
            var walk = npc.Program.FindState("Patrol/Walk");
            window.Model.SelectState(rest);
            window.Refresh();
            var root = window.rootVisualElement;
            List<BrainLinkRow> Rows(string name) => root.Q(name).Children().Select(r => (BrainLinkRow)r.userData).ToList();

            Assert.AreEqual(DisplayStyle.Flex, root.Q("state-links").style.display.value);
            var panel = root.Q("state-panel");
            CollectionAssert.AreEqual(new[] { "state-head", "state-sub", "state-reason", "state-links", "section-inherited" }, panel.Children().Take(5).Select(c => c.name).ToList(), "what it is, then its own arrows, the inherited ones last");
            Assert.AreEqual("In (1)", root.Q<Label>("links-in-title").text);
            Assert.AreEqual("Out (1)", root.Q<Label>("links-out-title").text);
            Assert.AreEqual("← Walk", root.Q("links-in-rows").Q<Label>("target").text);
            Assert.AreEqual("if go == true", root.Q("links-in-rows").Q<Label>("trigger").text);
            Assert.AreEqual(DisplayStyle.None, root.Q<Foldout>("section-connections").style.display.value, "not said twice");

            var into = Rows("links-in-rows")[0];
            window.PressLink(into, 1);
            Assert.AreEqual(rest, window.Model.SelectedState, "the state stays");
            var edge = window.GraphElement.Model.EdgeOf(into.Transition);
            Assert.IsTrue(edge.Selected);
            Assert.IsTrue(window.GraphElement.Lit(edge));
            Assert.IsTrue(root.Q("links-in-rows").Q("line").ClassListContains("bm-picked"));
            window.PressLink(into, 1);
            Assert.IsFalse(edge.Selected, "again: not");

            var inherited = root.Q<Foldout>("section-inherited");
            Assert.AreEqual(DisplayStyle.Flex, inherited.style.display.value);
            Assert.AreEqual("Also: 1 inherited", inherited.text, "the “Any time” arrow to Fight");
            Assert.IsFalse(inherited.value, "folded");
            Assert.AreEqual(0, root.Q("inherited-rows").childCount, "made only when unfolded");
            inherited.value = true;
            window.Refresh();
            CollectionAssert.AreEqual(new[] { "Out · Any time", "→ Fight · on Shout [Waiting]" }, root.Q("inherited-rows").Children().Select(r => r.userData.ToString()).ToList());
            inherited.value = false;

            window.PressLink(into, 2);
            Assert.AreEqual(walk, window.Model.SelectedState);
            Assert.AreEqual("← Rest", root.Q("links-in-rows").Q<Label>("target").text);

            window.Model.SelectTransition(into.Transition);
            window.Refresh();
            Assert.AreEqual(DisplayStyle.None, root.Q("state-links").style.display.value, "an arrow, not a state");
            Assert.AreEqual("Drawn as this line (1)", root.Q<Foldout>("section-connections").text);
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
            Assert.Less(model, 1.5, "usable at once");
        }
    }
}
