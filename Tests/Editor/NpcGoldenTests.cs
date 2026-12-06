using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using Loreman.Dialogues.Editor;
using Loreman.Npc;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.PackageManager;
using static Loreman.Dialogues.Tests.NpcCodegenFixture;

namespace Loreman.Dialogues.Tests
{
    /// <summary>
    /// What the generator makes of the NPCs of the fixture build, against the files kept in <c>Tests/Editor/NpcGame/Generated</c> (which are compiled with these tests: so the golden text is also
    /// proved to compile), and a compile of everything it makes, the classes for the game too, by the compiler of Unity when it can be reached.
    /// <c>LOREMAN_WRITE_NPC_GOLDEN=1</c> writes the golden files again (read the diff).
    /// </summary>
    public class NpcGoldenTests
    {
        private static string GameFolder
        {
            get
            {
                var info = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(NpcGoldenTests).Assembly);
                return Path.Combine(info.resolvedPath, "Tests", "Editor", "NpcGame");
            }
        }

        private static string Normal(string text) => text.Replace("\r\n", "\n");

        [Test]
        public void The_files_the_generator_makes_for_the_fixture_are_the_golden_files()
        {
            var plan = Generate(Data(), new MemoryCodegenFiles());
            var write = Environment.GetEnvironmentVariable("LOREMAN_WRITE_NPC_GOLDEN") == "1";
            var generated = plan.Files.Where(f => f.Kind != CodegenKind.Yours).ToList();
            foreach (var file in generated)
            {
                var path = Path.Combine(GameFolder, file.Path.Replace('/', Path.DirectorySeparatorChar));
                if (write)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    File.WriteAllText(path, file.Content, new UTF8Encoding(false));
                    continue;
                }
                Assert.IsTrue(File.Exists(path), "no golden file " + path + " (LOREMAN_WRITE_NPC_GOLDEN=1 makes them)");
                Assert.AreEqual(Normal(File.ReadAllText(path)), file.Content, file.Path);
            }
            Assert.AreEqual(8, generated.Count);
            if (write) Assert.Inconclusive("The golden files were written again.");
        }

        // ── does it compile ──

        [Test]
        public void Everything_the_generator_makes_for_the_fixture_compiles_with_the_C_sharp_9_of_Unity_against_the_core()
        {
            var plan = Generate(Data(), new MemoryCodegenFiles());
            var sources = plan.Files.Where(f => f.Path.EndsWith(".cs")).Select(f => f.Content).ToList();
            Assert.AreEqual(12, sources.Count);
            var errors = NpcRoslyn.Errors(sources);
            if (errors == null)
            {
                // Roslyn is out of reach: look at what a compiler would trip over at least
                foreach (var source in sources) Assert.AreEqual(source.Count(c => c == '{'), source.Count(c => c == '}'), "braces");
                Assert.Ignore("The compiler of Unity could not be used from the test; the files were only counted for braces.");
            }
            CollectionAssert.IsEmpty(errors, string.Join("\n", errors));
        }

        [Test]
        public void The_compile_check_catches_an_error_so_a_pass_means_something()
        {
            var errors = NpcRoslyn.Errors(new[] { "public sealed class Broken : Loreman.Npc.NpcAction { }" });
            if (errors == null) Assert.Ignore("The compiler of Unity could not be used from the test.");
            Assert.IsNotEmpty(errors);
        }

        [Test]
        public void A_parameter_that_was_removed_makes_the_class_that_uses_it_stop_compiling_which_is_the_signal()
        {
            var files = new MemoryCodegenFiles();
            Generate(Data(), files);
            var data = Data();
            var plan = Generate(With(data, data.Actions.Select(a => a.Id == Sleep ? Changed(a, parameters: new NpcParam[0], signature: a.Signature + 1) : a)), files);
            var sources = new List<string> { Text(plan, "Generated/SleepActionBase.g.cs"), files.Files["Actions/SleepAction.cs"].Replace("return NpcStatus.Failure;", "return Hours > 1 ? NpcStatus.Success : NpcStatus.Failure;") };
            var errors = NpcRoslyn.Errors(sources);
            if (errors == null) Assert.Ignore("The compiler of Unity could not be used from the test.");
            Assert.IsTrue(errors.Any(e => e.Contains("Hours")), string.Join("\n", errors));
        }

        [Test]
        public void Fields_whose_names_differ_in_case_only_or_equal_their_arguments_still_make_an_event_that_compiles()
        {
            NpcParam F(string name, NpcValueType type = NpcValueType.Bool, NpcValue? value = null) => value.HasValue ? new NpcParam(name, type, value.Value, Guid.NewGuid()) : new NpcParam(name, type, default, Guid.NewGuid());
            var fields = new[]
            {
                F("foo"), F("Foo"), F("_count", NpcValueType.Int), F("数"), F("Event", NpcValueType.Entity), F("Object", NpcValueType.Position), F("fields", NpcValueType.Int), F("Fields"),
                F("TypeId"), F("note", NpcValueType.Text, NpcValue.Text("a" + (char)0x2028 + "b" + (char)0x85 + "c" + (char)34 + "d" + (char)92 + "e" + (char)13 + (char)10 + "f")), F("speed", NpcValueType.Float, NpcValue.Float(1.5f)),
            };
            var data = NpcCodegenFixture.Data();
            var plan = Generate(With(data, events: data.Events.Concat(new[] { new NpcEventType("Mixed", fields, 0, Guid.NewGuid(), 9) })), new MemoryCodegenFiles());
            Assert.IsFalse(plan.HasErrors, string.Join("\n", plan.Errors));
            var text = Text(plan, "Generated/NpcEvents.g.cs");
            StringAssert.Contains("this.Foo = foo;", text);
            StringAssert.Contains("this.Foo2 = foo2;", text);
            StringAssert.Contains("this._count = _countValue;", text);
            StringAssert.Contains("this.数 = 数Value;", text);
            StringAssert.Contains("this.Event = @event;", text);
            StringAssert.Contains("this.Object = @object;", text);
            StringAssert.DoesNotContain("_count = _count;", text);
            Assert.IsFalse(text.Any(c => c == (char)0x2028 || c == (char)0x85 || c == (char)0x2029), "no raw line separator of C# in the file");
            var sources = plan.Files.Where(f => f.Path.EndsWith(".cs")).Select(f => f.Content).ToList();
            var errors = NpcRoslyn.Errors(sources);
            if (errors == null) Assert.Ignore("The compiler of Unity could not be used from the test.");
            CollectionAssert.IsEmpty(errors, string.Join("\n", errors) + "\n" + text);
        }
    }
}
