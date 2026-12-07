using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using NUnit.Framework;
using Loreman.Dialogues.Editor;

namespace Loreman.Dialogues.Tests
{
    public class SyncTests
    {
        private static ManifestDialogue D(Guid id, string hash) => new ManifestDialogue { id = id.ToString("D"), name = "d", hash = hash };

        // ── the plan ──

        [Test]
        public void The_plan_adds_what_is_new_updates_what_changed_removes_what_is_gone_and_leaves_the_rest()
        {
            Guid a = Guid.NewGuid(), b = Guid.NewGuid(), c = Guid.NewGuid(), gone = Guid.NewGuid();
            var plan = SyncPlan.Compute(
                new[] { D(a, "1"), D(b, "2"), D(c, "3") },
                new Dictionary<Guid, string> { [b] = "OLD", [c] = "3", [gone] = "x" });
            CollectionAssert.AreEqual(new[] { a }, plan.ToAdd.Select(d => d.Guid));
            CollectionAssert.AreEqual(new[] { b }, plan.ToUpdate.Select(d => d.Guid));
            CollectionAssert.AreEqual(new[] { gone }, plan.ToRemove);
            Assert.AreEqual(1, plan.Unchanged);
            Assert.IsFalse(plan.IsEmpty);
        }

        [Test]
        public void The_plan_of_a_build_the_project_already_has_is_empty()
        {
            var id = Guid.NewGuid();
            Assert.IsTrue(SyncPlan.Compute(new[] { D(id, "1") }, new Dictionary<Guid, string> { [id] = "1" }).IsEmpty);
        }

        [Test]
        public void A_dialogue_listed_twice_or_without_an_id_is_taken_once_or_not_at_all()
        {
            var id = Guid.NewGuid();
            var plan = SyncPlan.Compute(new[] { D(id, "1"), D(id, "1"), new ManifestDialogue { id = "garbage" } }, new Dictionary<Guid, string>());
            Assert.AreEqual(1, plan.ToAdd.Count);
        }

        // ── locale codes ──

        [TestCase("en", "en")]
        [TestCase("ru", "ru")]
        [TestCase("pt-br", "pt-BR")]
        [TestCase("zh-hans", "zh-Hans")]
        public void A_loreman_code_becomes_the_name_unity_uses(string loreman, string unity) => Assert.AreEqual(unity, LocaleCodes.ToUnity(loreman));

        [Test]
        public void The_settings_may_choose_the_locale_of_a_language()
        {
            var map = new Dictionary<string, string> { ["pt-br"] = "pt" };
            Assert.AreEqual("pt", LocaleCodes.ToUnity("pt-br", map));
            Assert.AreEqual("ru", LocaleCodes.ToUnity("ru", map));
        }

        // ── a layout that cannot be read ──

        private static string NpcBuild => NpcCodegenFixture.BuildPath;

        /// <summary>The NPC fixture with another graph layout in it.</summary>
        private static byte[] WithLayout(byte[] layout)
        {
            using (var source = new ZipArchive(new MemoryStream(File.ReadAllBytes(NpcBuild)), ZipArchiveMode.Read))
            using (var result = new MemoryStream())
            {
                using (var zip = new ZipArchive(result, ZipArchiveMode.Create, true))
                {
                    foreach (var entry in source.Entries)
                    {
                        using (var from = entry.Open())
                        using (var to = zip.CreateEntry(entry.FullName).Open())
                        {
                            if (entry.FullName == LoreBuildFile.NpcLayoutPath) to.Write(layout, 0, layout.Length);
                            else from.CopyTo(to);
                        }
                    }
                }
                return result.ToArray();
            }
        }

        /// <summary>The packed bytes of the layout are spoilt: unpacking them fails.</summary>
        private static byte[] WithSpoiltLayout()
        {
            var bytes = File.ReadAllBytes(NpcBuild);
            var name = System.Text.Encoding.ASCII.GetBytes(LoreBuildFile.NpcLayoutPath);
            var at = 0;
            while (!bytes.Skip(at).Take(name.Length).SequenceEqual(name)) at++; // the first time is the header in front of the data
            var data = at + name.Length + (bytes[at - 2] | bytes[at - 1] << 8);
            bytes[data] = 0x07; // a block of a kind that does not exist
            return bytes;
        }

        private static void AssertSyncedWithoutLayout(byte[] build, string why)
        {
            var target = new FakeTarget();
            using (var file = LoreBuildFile.Open(new MemoryStream(build)))
            {
                var report = BuildSynchronizer.Run(file, target);
                StringAssert.Contains(why, report.LayoutWarning);
                Assert.IsTrue(report.NpcWritten);
            }
            CollectionAssert.IsSubsetOf(new[] { "npc 4", "npc layout", "catalog", "end" }, target.Log);
            foreach (var written in new[] { "write ", "speakers ", "quests " })
                Assert.IsTrue(target.Log.Any(l => l.StartsWith(written)), written + "in " + string.Join(", ", target.Log));
            Assert.IsEmpty(target.NpcLayout, "an empty layout under the code of the build: the old places go and the build is not synced again for it");
        }

        [Test]
        public void A_damaged_or_huge_graph_layout_leaves_the_layout_out_and_syncs_everything_else()
        {
            AssertSyncedWithoutLayout(WithSpoiltLayout(), "cannot be read");
            AssertSyncedWithoutLayout(WithLayout(new byte[NpcLayoutData.MaxBytes + 1]), "too big");

            var target = new FakeTarget();
            using (var file = LoreBuildFile.Open(NpcBuild))
            {
                Assert.IsNull(BuildSynchronizer.Run(file, target).LayoutWarning);
                Assert.IsNotEmpty(target.NpcLayout);
            }
        }

        // ── the synchronizer, against a fake target ──

        private sealed class FakeTarget : ISyncTarget
        {
            public string Hash = "";
            public Dictionary<Guid, string> Existing = new Dictionary<Guid, string>();
            public readonly List<string> Log = new List<string>();
            public readonly Dictionary<Guid, IReadOnlyDictionary<string, IReadOnlyList<StringTableEntry>>> Texts = new Dictionary<Guid, IReadOnlyDictionary<string, IReadOnlyList<StringTableEntry>>>();
            public readonly Dictionary<Guid, IReadOnlyList<SyncAudioFile>> Audio = new Dictionary<Guid, IReadOnlyList<SyncAudioFile>>();
            public IReadOnlyList<string> Languages;
            public bool Ended;

            public string ContentHash => Hash;
            public IReadOnlyDictionary<Guid, string> ExistingDialogues() => Existing;
            public void Begin() => Log.Add("begin");
            public void End() { Log.Add("end"); Ended = true; }
            public void EnsureLocales(IReadOnlyList<string> languages) { Languages = languages; Log.Add("locales"); }
            public void WriteDialogue(ManifestDialogue d, byte[] graph, IReadOnlyDictionary<string, IReadOnlyList<StringTableEntry>> texts, IReadOnlyList<SyncAudioFile> audio) { Log.Add("write " + d.name); Texts[d.Guid] = texts; Audio[d.Guid] = audio; }
            public void RemoveDialogue(Guid id) => Log.Add("remove " + id);
            public void WriteSpeakers(IReadOnlyDictionary<string, IReadOnlyList<StringTableEntry>> texts) => Log.Add("speakers " + string.Join(",", texts.Keys.OrderBy(k => k)));
            public void WriteCatalog(BuildManifest manifest) => Log.Add("catalog");

            public string ItemsHashValue = "";
            public byte[] ItemsCatalog;
            public IReadOnlyDictionary<string, IReadOnlyList<StringTableEntry>> ItemTexts;
            public IReadOnlyList<SyncIconFile> Icons;
            public string ItemsHash => ItemsHashValue;
            public void WriteItems(BuildManifest manifest, byte[] catalog, IReadOnlyDictionary<string, IReadOnlyList<StringTableEntry>> texts, IReadOnlyList<SyncIconFile> icons)
            {
                Log.Add("items " + manifest.items.count);
                ItemsCatalog = catalog;
                ItemTexts = texts;
                Icons = icons;
            }
            public void RemoveItems() => Log.Add("remove items");

            public string QuestsHashValue = "";
            public byte[] QuestsCatalog;
            public IReadOnlyDictionary<string, IReadOnlyList<StringTableEntry>> QuestTexts;
            public string QuestsHash => QuestsHashValue;
            public void WriteQuests(BuildManifest manifest, byte[] catalog, IReadOnlyDictionary<string, IReadOnlyList<StringTableEntry>> texts)
            {
                Log.Add("quests " + manifest.quests.count);
                QuestsCatalog = catalog;
                QuestTexts = texts;
            }
            public void RemoveQuests() => Log.Add("remove quests");

            public string NpcHashValue = "";
            public byte[] NpcCatalog;
            public IReadOnlyDictionary<string, IReadOnlyList<StringTableEntry>> NpcTexts;
            public string NpcHash => NpcHashValue;
            public void WriteNpc(BuildManifest manifest, byte[] catalog, IReadOnlyDictionary<string, IReadOnlyList<StringTableEntry>> texts)
            {
                Log.Add("npc " + manifest.npc.npcs);
                NpcCatalog = catalog;
                NpcTexts = texts;
            }
            public void RemoveNpc() => Log.Add("remove npc");

            public string NpcLayoutHashValue = "";
            public byte[] NpcLayout;
            public string NpcLayoutHash => NpcLayoutHashValue;
            public void WriteNpcLayout(BuildManifest manifest, byte[] layout)
            {
                Log.Add("npc layout");
                NpcLayout = layout;
            }
            public void RemoveNpcLayout() => Log.Add("remove npc layout");
        }

        [Test]
        public void A_first_sync_writes_the_dialogue_the_speakers_and_the_catalog_with_the_texts_of_each_language()
        {
            using (var file = SampleBuild.Open())
            {
                var target = new FakeTarget();
                var report = BuildSynchronizer.Run(file, target);
                Assert.AreEqual(1, report.Added);
                Assert.IsFalse(report.WasUpToDate);
                CollectionAssert.AreEqual(new[] { "begin", "locales", "write Gate", "speakers en,ru", "quests 6", "catalog", "end" }, target.Log);
                CollectionAssert.AreEquivalent(new[] { "en", "ru", "de" }, target.Languages);
                var texts = target.Texts[SampleBuild.Gate(file.Manifest).Guid];
                CollectionAssert.AreEquivalent(new[] { "en", "ru" }, texts.Keys); // there is nothing in German
                Assert.AreEqual(6, texts["en"].Count);
                Assert.AreEqual(2, texts["ru"].Count);
            }
        }

        [Test]
        public void The_voice_overs_of_the_dialogue_go_to_the_target_with_a_way_to_read_each_recording()
        {
            using (var file = SampleBuild.Open())
            {
                var target = new FakeTarget();
                BuildSynchronizer.Run(file, target);
                var audio = target.Audio[SampleBuild.Gate(file.Manifest).Guid];
                Assert.AreEqual(3, audio.Count);
                CollectionAssert.AreEquivalent(new[] { "en", "ru", "ru" }, audio.Select(a => a.Language));
                foreach (var a in audio)
                {
                    Assert.AreEqual("wav", a.Extension);
                    var bytes = a.Read();
                    Assert.AreEqual("RIFF", System.Text.Encoding.ASCII.GetString(bytes, 0, 4)); // the recording as it was uploaded
                }
            }
        }

        [Test]
        public void Syncing_the_same_build_again_writes_nothing()
        {
            using (var file = SampleBuild.Open())
            {
                var target = AtTheBuild(file);
                var report = BuildSynchronizer.Run(file, target);
                Assert.IsTrue(report.WasUpToDate);
                Assert.AreEqual(1, report.Unchanged);
                Assert.IsEmpty(target.Log);
            }
        }

        [Test]
        public void A_changed_dialogue_is_written_again_and_one_that_is_gone_is_removed()
        {
            using (var file = SampleBuild.Open())
            {
                var gate = SampleBuild.Gate(file.Manifest);
                var gone = Guid.NewGuid();
                var target = new FakeTarget { Hash = "older", Existing = new Dictionary<Guid, string> { [gate.Guid] = "old hash", [gone] = "x" } };
                var report = BuildSynchronizer.Run(file, target);
                Assert.AreEqual(1, report.Updated);
                Assert.AreEqual(1, report.Removed);
                Assert.Contains("write Gate", target.Log);
                Assert.Contains("remove " + gone, target.Log);
            }
        }

        [Test]
        public void A_forced_sync_writes_everything_even_when_nothing_changed()
        {
            using (var file = SampleBuild.Open())
            {
                var gate = SampleBuild.Gate(file.Manifest);
                var target = new FakeTarget { Hash = file.Manifest.contentHash, Existing = new Dictionary<Guid, string> { [gate.Guid] = gate.hash } };
                BuildSynchronizer.Run(file, target, force: true);
                Assert.Contains("write Gate", target.Log);
            }
        }

        // ── items ──

        [Test]
        public void A_build_with_items_writes_them_with_their_texts_and_pictures_and_a_build_without_leaves_them_alone()
        {
            using (var file = SampleBuild.OpenItems())
            {
                var target = new FakeTarget();
                var report = BuildSynchronizer.Run(file, target);
                Assert.IsTrue(report.ItemsWritten);
                Assert.AreEqual(3, report.Items);
                CollectionAssert.Contains(target.Log, "items 3");
                Assert.Less(target.Log.IndexOf("items 3"), target.Log.IndexOf("catalog"), "the items are in before the catalog says the build is synced");
                Assert.AreEqual(3, Loreman.Items.ItemsReader.Read(target.ItemsCatalog).Items.Count);
                CollectionAssert.AreEquivalent(new[] { "en", "ru" }, target.ItemTexts.Keys);
                Assert.AreEqual(1, target.Icons.Count);
                Assert.AreEqual("png", target.Icons[0].Extension);
                Assert.AreEqual(0x89, target.Icons[0].Read()[0]); // a png as the build has it
            }
            using (var file = SampleBuild.Open())
            {
                var target = new FakeTarget();
                var report = BuildSynchronizer.Run(file, target);
                Assert.IsFalse(report.ItemsWritten);
                Assert.IsFalse(target.Log.Any(l => l.StartsWith("items") || l == "remove items"));
            }
        }

        [Test]
        public void Items_are_written_again_only_when_their_code_changed()
        {
            using (var file = SampleBuild.OpenItems())
            {
                var same = new FakeTarget { Hash = file.Manifest.contentHash, ItemsHashValue = file.Manifest.items.hash };
                var report = BuildSynchronizer.Run(file, same);
                Assert.IsTrue(report.WasUpToDate);
                Assert.IsEmpty(same.Log);

                var changed = new FakeTarget { Hash = file.Manifest.contentHash, ItemsHashValue = "older" };
                Assert.IsFalse(BuildSynchronizer.Run(file, changed).WasUpToDate);
                CollectionAssert.Contains(changed.Log, "items 3");

                var lost = new FakeTarget { Hash = file.Manifest.contentHash, ItemsHashValue = "" }; // the project lost its items (the assets were deleted): they come back
                Assert.IsFalse(BuildSynchronizer.Run(file, lost).WasUpToDate);
                CollectionAssert.Contains(lost.Log, "items 3");

                var forced = new FakeTarget { Hash = file.Manifest.contentHash, ItemsHashValue = file.Manifest.items.hash };
                BuildSynchronizer.Run(file, forced, force: true);
                CollectionAssert.Contains(forced.Log, "items 3");
            }
        }

        [Test]
        public void A_build_without_items_removes_the_items_an_older_build_left()
        {
            using (var file = SampleBuild.Open())
            {
                var target = new FakeTarget { Hash = file.Manifest.contentHash, ItemsHashValue = "from an older build" };
                var report = BuildSynchronizer.Run(file, target);
                Assert.IsTrue(report.ItemsRemoved);
                CollectionAssert.Contains(target.Log, "remove items");
            }
        }

        // ── quests ──

        /// <summary>A project that is exactly at the sample build.</summary>
        private static FakeTarget AtTheBuild(LoreBuildFile file)
        {
            var gate = SampleBuild.Gate(file.Manifest);
            return new FakeTarget { Hash = file.Manifest.contentHash, Existing = new Dictionary<Guid, string> { [gate.Guid] = gate.hash }, QuestsHashValue = file.Manifest.quests.hash };
        }

        [Test]
        public void A_build_with_quests_writes_them_with_their_texts_before_the_catalog()
        {
            using (var file = SampleBuild.Open())
            {
                var target = new FakeTarget();
                var report = BuildSynchronizer.Run(file, target);
                Assert.IsTrue(report.QuestsWritten);
                Assert.AreEqual(6, report.Quests);
                Assert.AreEqual(1, report.QuestChains);
                CollectionAssert.Contains(target.Log, "quests 6");
                Assert.Less(target.Log.IndexOf("quests 6"), target.Log.IndexOf("catalog"), "the quests are in before the catalog says the build is synced");
                Assert.AreEqual(1, Loreman.Quests.QuestsReader.Read(target.QuestsCatalog).Chains.Count);
                CollectionAssert.AreEquivalent(new[] { "en", "ru" }, target.QuestTexts.Keys); // nothing is translated into German: no table
                Assert.AreEqual(13, target.QuestTexts["en"].Count);
                Assert.AreEqual(13, target.QuestTexts["ru"].Count);
                StringAssert.Contains("quests: 6 in 1 chain(s) written", report.ToString());
            }
        }

        [Test]
        public void Quests_are_written_again_only_when_their_code_changed()
        {
            using (var file = SampleBuild.Open())
            {
                var changed = AtTheBuild(file);
                changed.QuestsHashValue = "older";
                Assert.IsFalse(BuildSynchronizer.Run(file, changed).WasUpToDate);
                CollectionAssert.Contains(changed.Log, "quests 6");

                var lost = AtTheBuild(file);
                lost.QuestsHashValue = ""; // the assets were deleted: they come back
                BuildSynchronizer.Run(file, lost);
                CollectionAssert.Contains(lost.Log, "quests 6");

                var unchanged = AtTheBuild(file);
                unchanged.Hash = "older"; // something else of the build changed
                var report = BuildSynchronizer.Run(file, unchanged);
                Assert.IsFalse(report.QuestsWritten);
                Assert.IsFalse(unchanged.Log.Any(l => l.StartsWith("quests")));
                StringAssert.Contains("quests: 6 unchanged", report.ToString());

                var forced = AtTheBuild(file);
                BuildSynchronizer.Run(file, forced, force: true);
                CollectionAssert.Contains(forced.Log, "quests 6");
            }
        }

        [Test]
        public void A_build_without_quests_removes_the_quests_an_older_build_left_and_otherwise_does_not_touch_them()
        {
            using (var file = SampleBuild.OpenItems()) // a build with items and no quests
            {
                var none = new FakeTarget();
                var report = BuildSynchronizer.Run(file, none);
                Assert.IsFalse(report.QuestsWritten);
                Assert.IsFalse(none.Log.Any(l => l.StartsWith("quests") || l == "remove quests"));

                var older = new FakeTarget { Hash = file.Manifest.contentHash, ItemsHashValue = file.Manifest.items.hash, QuestsHashValue = "from an older build" };
                report = BuildSynchronizer.Run(file, older);
                Assert.IsTrue(report.QuestsRemoved);
                CollectionAssert.Contains(older.Log, "remove quests");
                StringAssert.Contains("quests: removed", report.ToString());
            }
        }

        [Test]
        public void A_build_whose_quests_are_damaged_changes_nothing()
        {
            var chains = QuestFixture.Chains();
            chains[0].Links.Add((1, 0, false)); // a cycle
            using (var file = LoreBuildFile.Open(new System.IO.MemoryStream(QuestFixture.Build(chains))))
            {
                var target = new FakeTarget();
                Assert.Throws<DialogueFormatException>(() => BuildSynchronizer.Run(file, target));
                Assert.IsEmpty(target.Log);
            }
        }

        [Test]
        public void The_target_is_always_told_that_the_sync_is_over()
        {
            using (var file = SampleBuild.Open())
            {
                var target = new ThrowingTarget();
                Assert.Throws<InvalidOperationException>(() => BuildSynchronizer.Run(file, target));
                Assert.IsTrue(target.Ended);
            }
        }

        // ── NPCs ──

        [Test]
        public void With_the_NPCs_left_out_the_rest_is_synced_and_the_NPCs_are_neither_written_nor_removed()
        {
            using (var file = LoreBuildFile.Open(NpcCodegenFixture.BuildPath))
            {
                var target = new FakeTarget();
                var report = BuildSynchronizer.Run(file, target, includeNpc: false);
                Assert.IsFalse(report.NpcWritten);
                Assert.AreEqual(0, report.Npcs);
                Assert.IsFalse(target.Log.Any(l => l.StartsWith("npc")), string.Join(",", target.Log));
                CollectionAssert.Contains(target.Log, "catalog");
                CollectionAssert.Contains(target.Log, "quests 6");

                var withNpc = new FakeTarget();
                Assert.IsTrue(BuildSynchronizer.Run(file, withNpc).NpcWritten);
                CollectionAssert.Contains(withNpc.Log, "npc 4");
            }
            using (var file = SampleBuild.Open())
            {
                var older = new FakeTarget { Hash = file.Manifest.contentHash, NpcHashValue = "from an older build" };
                BuildSynchronizer.Run(file, older, includeNpc: false);
                Assert.IsFalse(older.Log.Contains("remove npc"), "a build without NPCs does not take them away while they are left out");
                BuildSynchronizer.Run(file, older);
                CollectionAssert.Contains(older.Log, "remove npc");
            }
        }

        private sealed class ThrowingTarget : ISyncTarget
        {
            public bool Ended;
            public string ContentHash => "";
            public IReadOnlyDictionary<Guid, string> ExistingDialogues() => new Dictionary<Guid, string>();
            public void Begin() { }
            public void End() => Ended = true;
            public void EnsureLocales(IReadOnlyList<string> languages) => throw new InvalidOperationException("no locale");
            public void WriteDialogue(ManifestDialogue d, byte[] graph, IReadOnlyDictionary<string, IReadOnlyList<StringTableEntry>> texts, IReadOnlyList<SyncAudioFile> audio) { }
            public void RemoveDialogue(Guid id) { }
            public void WriteSpeakers(IReadOnlyDictionary<string, IReadOnlyList<StringTableEntry>> texts) { }
            public void WriteCatalog(BuildManifest manifest) { }
            public string ItemsHash => "";
            public void WriteItems(BuildManifest manifest, byte[] catalog, IReadOnlyDictionary<string, IReadOnlyList<StringTableEntry>> texts, IReadOnlyList<SyncIconFile> icons) { }
            public void RemoveItems() { }
            public string QuestsHash => "";
            public void WriteQuests(BuildManifest manifest, byte[] catalog, IReadOnlyDictionary<string, IReadOnlyList<StringTableEntry>> texts) { }
            public void RemoveQuests() { }
            public string NpcHash => "";
            public void WriteNpc(BuildManifest manifest, byte[] catalog, IReadOnlyDictionary<string, IReadOnlyList<StringTableEntry>> texts) { }
            public void RemoveNpc() { }
            public string NpcLayoutHash => "";
            public void WriteNpcLayout(BuildManifest manifest, byte[] layout) { }
            public void RemoveNpcLayout() { }
        }
    }
}
