using System.Collections.Generic;
using System.Linq;
using Loreman.Dialogues.Editor;
using NUnit.Framework;
using UnityEngine;

namespace Loreman.Dialogues.Tests
{
    public class QuestSearchTests
    {
        private static QuestEntry E(string id, string name, string group, string description = "") => new QuestEntry(id, name, group, description, "");

        private static List<QuestEntry> Sample() => QuestSearch.Sort(new[]
        {
            E("1", "Meet the guard", "The gate"),
            E("2", "Open the gate", "The gate"),
            E("3", "Deliver a letter", "Courier", "Run to the guard house."),
            E("4", "Apologise", "Courier"),
        });

        [Test]
        public void Quests_are_grouped_by_chain_and_keep_the_order_they_are_played_in()
        {
            CollectionAssert.AreEqual(new[] { "3", "4", "1", "2" }, Sample().Select(e => e.Id));
        }

        [Test]
        public void Every_word_must_be_in_the_name_the_chain_or_the_description_and_names_come_first()
        {
            CollectionAssert.AreEqual(new[] { "2", "1" }, QuestSearch.Filter(Sample(), "gate").Select(e => e.Id), "the name, then the chain");
            CollectionAssert.AreEqual(new[] { "1", "3" }, QuestSearch.Filter(Sample(), "GUARD").Select(e => e.Id), "the name, then the description");
            CollectionAssert.AreEqual(new[] { "4" }, QuestSearch.Filter(Sample(), "cour apo").Select(e => e.Id));
            Assert.IsEmpty(QuestSearch.Filter(Sample(), "guard banana"));
            Assert.AreEqual(4, QuestSearch.Filter(Sample(), "  ").Count);
        }

        [Test]
        public void A_field_shows_the_name_the_chain_or_that_the_quest_is_missing()
        {
            Assert.AreEqual("(none)", QuestSearch.Label(Sample(), ""));
            Assert.AreEqual("Courier / Apologise", QuestSearch.Label(Sample(), "4"));
            Assert.AreEqual("(missing) 9", QuestSearch.Label(Sample(), "9"));
            Assert.AreEqual("Alone", E("5", "Alone", "").FullName);
        }

        [Test]
        public void The_picker_lists_narrows_and_picks()
        {
            string picked = null;
            var window = QuestPickerWindow.Create(false, Sample(), "1", id => picked = id);
            try
            {
                window.CreateGUI();
                Assert.AreEqual(4, window.Shown.Count);
                window.Refilter("open");
                CollectionAssert.AreEqual(new[] { "2" }, window.Shown.Select(e => e.Id));
                window.Choose(5);
                Assert.IsNull(picked);
                window.Choose(0);
                Assert.AreEqual("2", picked);
            }
            finally
            {
                Object.DestroyImmediate(window);
            }
        }
    }
}
