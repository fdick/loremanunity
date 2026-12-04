using System;
using System.Linq;
using Loreman.Quests;
using NUnit.Framework;

namespace Loreman.Dialogues.Tests
{
    public class QuestsReaderTests
    {
        [Test]
        public void The_chains_quests_and_links_of_a_build_are_read_as_written()
        {
            var data = QuestsReader.Read(QuestFixture.Catalog(QuestFixture.Chains()));
            Assert.AreEqual(2, data.Chains.Count);
            var door = data.Chains[0];
            Assert.AreEqual(QuestFixture.MainChain, door.Id);
            Assert.AreEqual(QuestFixture.KeyId("questchain:" + QuestFixture.MainChain.ToString("D") + ":name"), door.Name.Id);
            Assert.IsFalse(door.Description.IsNone);
            CollectionAssert.AreEqual(new[] { QuestFixture.FindKey, QuestFixture.OpenDoor, QuestFixture.FeedCat }, door.Quests.Select(q => q.Id));

            var key = door.Quests[0];
            Assert.AreEqual(QuestFixture.KeyId("quest:" + QuestFixture.FindKey.ToString("D") + ":name"), key.Name.Id);
            Assert.AreEqual("if: has_map", key.Note);
            Assert.IsFalse(key.Optional);
            Assert.AreEqual(QuestStartMode.Auto, key.Start);
            Assert.AreEqual(QuestJoin.All, key.Join);
            Assert.IsTrue(door.Quests[1].Description.IsNone, "0 is no text");
            Assert.IsTrue(door.Quests[2].Optional);
            Assert.AreEqual(QuestStartMode.Manual, door.Quests[2].Start);

            Assert.AreEqual(2, door.Links.Count);
            Assert.AreEqual(0, door.Links[1].From);
            Assert.AreEqual(2, door.Links[1].To);
            Assert.AreEqual(QuestLinkWhen.Completed, door.Links[1].When);
            Assert.AreEqual(QuestLinkWhen.Failed, data.Chains[1].Links[0].When);
            Assert.IsTrue(data.Chains[1].Description.IsNone);
        }

        [Test]
        public void The_demo_build_of_the_quests_sample_is_read_and_its_chains_can_be_played_to_the_end()
        {
            var package = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(QuestsReaderTests).Assembly);
            using (var file = Editor.LoreBuildFile.Open(System.IO.Path.Combine(package.resolvedPath, "Samples~", "Quests", "QuestTown.lorebuild")))
            {
                var data = QuestsReader.Read(file.Read(file.Manifest.quests.catalog));
                Assert.AreEqual(file.Manifest.quests.chains, data.Chains.Count);
                Assert.AreEqual(file.Manifest.quests.count, data.Chains.Sum(c => c.Quests.Count));
                var texts = StringTableReader.Read(file.Read(Editor.LoreBuildFile.QuestTextsPath("en"))).ToDictionary(e => e.Id, e => e);
                foreach (var entry in texts.Values) Assert.AreEqual(QuestFixture.KeyId(entry.Key), entry.Id, entry.Key);

                var journal = new QuestJournal(data.Chains);
                foreach (var chain in data.Chains)
                {
                    Assert.IsTrue(texts.ContainsKey(chain.Name.Id));
                    journal.StartChain(chain.Id);
                    foreach (var quest in chain.Quests)
                    {
                        Assert.IsTrue(texts.ContainsKey(quest.Name.Id));
                        journal.StartQuest(quest.Id);
                        journal.CompleteQuest(quest.Id);
                    }
                    Assert.AreEqual(QuestChainState.Completed, journal.StateOfChain(chain.Id));
                }
            }
        }

        [Test]
        public void The_join_flag_is_read_and_a_note_keeps_its_unicode_and_line_breaks()
        {
            var chains = QuestFixture.Chains();
            chains[0].Quests[1].JoinAny = true;
            chains[0].Quests[1].Note = "Строка 1\nline 2 " + new string('x', 300); // a length of two bytes
            var quest = QuestsReader.Read(QuestFixture.Catalog(chains)).Chains[0].Quests[1];
            Assert.AreEqual(QuestJoin.Any, quest.Join);
            Assert.AreEqual(chains[0].Quests[1].Note, quest.Note);
        }

        [Test]
        public void Fields_a_later_version_adds_at_the_end_of_a_quest_are_skipped()
        {
            var chains = QuestFixture.Chains();
            chains[0].Quests[0].Extra = new byte[] { 1, 2, 3, 4, 5, 6, 7 };
            var data = QuestsReader.Read(QuestFixture.Catalog(chains));
            Assert.AreEqual("if: has_map", data.Chains[0].Quests[0].Note);
            Assert.AreEqual(QuestFixture.OpenDoor, data.Chains[0].Quests[1].Id);
            Assert.AreEqual(2, data.Chains.Count);
        }

        [Test]
        public void A_build_may_have_an_empty_chain_and_no_chains_at_all()
        {
            Assert.AreEqual(0, QuestsReader.Read(QuestFixture.Catalog(new FixtureChain[0])).Chains.Count);
            var data = QuestsReader.Read(QuestFixture.Catalog(new[] { new FixtureChain { Id = Guid.NewGuid() } }));
            Assert.AreEqual(0, data.Chains[0].Quests.Count);
            Assert.IsTrue(data.Chains[0].Name.IsNone);
        }

        [Test]
        public void Data_that_is_not_the_quests_of_a_build_or_of_a_newer_version_is_refused()
        {
            var good = QuestFixture.Catalog(QuestFixture.Chains());
            Assert.Throws<ArgumentNullException>(() => QuestsReader.Read(null));
            Assert.Throws<DialogueFormatException>(() => QuestsReader.Read(new byte[] { (byte)'L', (byte)'I', (byte)'T', (byte)'M', 1, 0 }));
            var newer = (byte[])good.Clone();
            newer[4] = 2;
            var error = Assert.Throws<DialogueFormatException>(() => QuestsReader.Read(newer));
            StringAssert.Contains("version 2", error.Message);
            Assert.Throws<DialogueFormatException>(() => QuestsReader.Read(good.Concat(new byte[] { 0 }).ToArray()), "bytes left over");
        }

        [Test]
        public void Data_that_is_cut_off_anywhere_is_refused_as_damaged()
        {
            var good = QuestFixture.Catalog(QuestFixture.Chains());
            for (var length = 0; length < good.Length; length++)
            {
                var cut = good.Take(length).ToArray();
                Assert.Throws<DialogueFormatException>(() => QuestsReader.Read(cut), "cut to " + length);
            }
        }

        [Test]
        public void A_count_that_cannot_fit_is_refused_before_anything_is_made()
        {
            var bytes = new byte[] { (byte)'L', (byte)'Q', (byte)'S', (byte)'T', 1, 0xFF, 0xFF, 0xFF, 0xFF, 0x07 };
            Assert.Throws<DialogueFormatException>(() => QuestsReader.Read(bytes));
        }

        [Test]
        public void Links_to_quests_that_are_not_there_self_links_cycles_and_repeated_quests_are_refused()
        {
            void Refused(Action<FixtureChain> damage)
            {
                var chains = QuestFixture.Chains();
                damage(chains[0]);
                Assert.Throws<DialogueFormatException>(() => QuestsReader.Read(QuestFixture.Catalog(chains)));
            }
            Refused(c => c.Links.Add((0, 7, false)));
            Refused(c => c.Links.Add((1, 1, false)));
            Refused(c => c.Links.Add((1, 0, false)));
            Refused(c => c.Quests[1].Id = c.Quests[0].Id);
        }
    }
}
