using System.Collections.Generic;
using System.Linq;
using Loreman.Dialogues.Editor;
using NUnit.Framework;
using UnityEngine;

namespace Loreman.Dialogues.Tests
{
    public class NpcSearchTests
    {
        private static NpcEntry E(string id, string name, string group = "", string description = "", string info = "") => new NpcEntry(id, name, group, description, info);

        private static List<NpcEntry> Sample() => NpcSearch.Sort(new[]
        {
            E("1", "Night Guard", "", "Sleeps longer.", "template"),
            E("2", "Beggar", "", "Asks for coins at the gate."),
            E("3", "Guard", "", "Keeps the city gate."),
            E("4", "Blacksmith", "Other"),
        });

        [Test]
        public void NPCs_are_sorted_by_project_and_then_by_name()
        {
            CollectionAssert.AreEqual(new[] { "2", "3", "1", "4" }, Sample().Select(e => e.Id));
        }

        [Test]
        public void Every_word_must_be_in_the_name_the_project_or_the_description_and_names_come_first()
        {
            CollectionAssert.AreEqual(new[] { "3", "1" }, NpcSearch.Filter(Sample(), "guard").Select(e => e.Id), "begins with it, then contains it");
            CollectionAssert.AreEqual(new[] { "2", "3" }, NpcSearch.Filter(Sample(), "gate").Select(e => e.Id), "the description");
            CollectionAssert.AreEqual(new[] { "4" }, NpcSearch.Filter(Sample(), "other black").Select(e => e.Id));
            Assert.IsEmpty(NpcSearch.Filter(Sample(), "guard banana"));
            Assert.AreEqual(4, NpcSearch.Filter(Sample(), "  ").Count);
        }

        [Test]
        public void A_field_shows_the_name_or_that_the_NPC_is_missing()
        {
            Assert.AreEqual("(none)", NpcSearch.Label(Sample(), ""));
            Assert.AreEqual("Guard", NpcSearch.Label(Sample(), "3"));
            Assert.AreEqual("Other / Blacksmith", NpcSearch.Label(Sample(), "4"));
            Assert.AreEqual("(missing) 9", NpcSearch.Label(Sample(), "9"));
        }

        [Test]
        public void The_picker_lists_narrows_and_picks()
        {
            string picked = null;
            var window = NpcPickerWindow.Create(Sample(), "3", id => picked = id);
            try
            {
                window.CreateGUI();
                Assert.AreEqual(4, window.Shown.Count);
                window.Refilter("beg");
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
