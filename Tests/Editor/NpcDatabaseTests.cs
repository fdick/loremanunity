using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Game;
using Loreman.Dialogues;
using Loreman.Dialogues.Editor;
using Loreman.Npc;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using static Loreman.Dialogues.Tests.NpcCodegenFixture;

namespace Loreman.Dialogues.Tests
{
    /// <summary>What the game gets from the NPC catalog: the database that loads it (without Addressables here: a fake loader), the shared one, the reference field.</summary>
    public class NpcDatabaseTests
    {
        private static readonly Guid Guard = new Guid("0197a000-0000-7000-8000-000000000401");
        private static readonly Guid Beggar = new Guid("0197a000-0000-7000-8000-000000000404");

        private sealed class FakeNpcTexts : INpcTextSource
        {
            private readonly Dictionary<string, Dictionary<long, string>> _languages = new Dictionary<string, Dictionary<long, string>>();
            public string Language = "en";
            public bool Disposed;

            public FakeNpcTexts(LoreBuildFile file)
            {
                foreach (var l in file.Manifest.languages)
                {
                    var path = LoreBuildFile.NpcTextsPath(l.code);
                    if (file.Has(path)) _languages[l.code] = StringTableReader.Read(file.Read(path)).ToDictionary(e => e.Id, e => e.Text);
                }
            }

            public event Action TextsChanged;

            public Task InitializeAsync(IReadOnlyList<NpcCatalog> catalogs, CancellationToken cancellationToken) => Task.CompletedTask;

            public string GetText(Guid projectId, TextKey key)
            {
                if (_languages.TryGetValue(Language, out var current) && current.TryGetValue(key.Id, out var text)) return text;
                return _languages.TryGetValue("en", out var fallback) && fallback.TryGetValue(key.Id, out var t) ? t : string.Empty;
            }

            public void Switch(string language)
            {
                Language = language;
                TextsChanged?.Invoke();
            }

            public void Dispose() => Disposed = true;
        }

        private sealed class World : IDisposable
        {
            public readonly FakeLoader Loader = new FakeLoader();
            public readonly NpcCatalog Catalog;
            public readonly FakeNpcTexts Texts;
            public readonly NpcDatabase Database;

            public World(bool initialize = true)
            {
                using (var file = LoreBuildFile.Open(BuildPath))
                {
                    var m = file.Manifest;
                    Catalog = ScriptableObject.CreateInstance<NpcCatalog>();
                    Catalog.Populate(m.projectId, m.projectName, m.npc.hash, m.baseLanguage, file.Read(m.npc.catalog));
                    Texts = new FakeNpcTexts(file);
                }
                Loader.Assets[LoremanNames.NpcCatalogAddress(Project)] = Catalog;
                Database = new NpcDatabase(Loader, Texts);
                if (initialize) Assert.IsTrue(Database.InitializeAsync().Wait(TimeSpan.FromSeconds(5)));
            }

            public void Dispose()
            {
                Database.Dispose();
                UnityEngine.Object.DestroyImmediate(Catalog);
            }
        }

        [Test]
        public void The_database_loads_the_catalogs_with_the_label_and_lists_what_they_hold()
        {
            using (var w = new World())
            {
                Assert.IsTrue(w.Database.IsReady);
                CollectionAssert.AreEqual(new[] { "loreman/npc/" + Project.ToString("N") }, w.Loader.Loads);
                Assert.AreEqual(4, w.Database.Npcs.Count);
                Assert.AreEqual(3, w.Database.Programs.Count);
                CollectionAssert.AreEquivalent(new[] { "Sleep", "Say", "Talk" }, w.Database.Actions.Select(a => a.Name));
                CollectionAssert.AreEquivalent(new[] { "IsNight", "Reputation" }, w.Database.Queries.Select(q => q.Name));
                CollectionAssert.AreEquivalent(new[] { "Alarm", "PlayerTalks" }, w.Database.Events.Select(e => e.Name));
                CollectionAssert.AreEquivalent(new[] { "Gate", "Forge", "Bed" }, w.Database.Markers.Select(m => m.Name));
                Assert.AreEqual("Weather", w.Database.Shared.Single().Name);
            }
        }

        [Test]
        public void The_build_of_each_project_is_there_by_its_project_id_for_the_table_of_that_project()
        {
            using (var w = new World())
            {
                var data = w.Database.DataOf(Project);
                Assert.IsNotNull(data);
                Assert.AreEqual(3, data.Actions.Count);
                Assert.IsNull(w.Database.DataOf(Guid.NewGuid()));
                var log = new UnityNpcLogForTests();
                var report = NpcActionRegistry.Register(new NpcRegistry(), w.Database.DataOf(NpcActionRegistry.ProjectId), log);
                Assert.IsTrue(report.IsComplete);
                Assert.IsEmpty(log.Messages);
            }
        }

        [Test]
        public void An_NPC_is_found_by_id_by_reference_and_by_name_in_the_current_language()
        {
            using (var w = new World())
            {
                var guard = w.Database.Get(Guard);
                Assert.AreEqual("Guard", w.Database.NameOf(guard));
                Assert.AreEqual("Keeps the city gate.", w.Database.DescriptionOf(guard));
                Assert.AreEqual("Guard", w.Database.SpeakerNameOf(guard));
                Assert.AreSame(guard, w.Database.Get(new NpcReference(Guard)));
                Assert.AreSame(guard, w.Database.Get((NpcReference)guard));
                Assert.AreSame(guard, w.Database.Find(" guard "));
                Assert.IsTrue(w.Database.TryGet(Beggar, out _));
                Assert.IsFalse(w.Database.TryGet(Guid.NewGuid(), out var none));
                Assert.IsNull(none);
                Assert.IsNull(w.Database.Find("nobody"));
                Assert.IsNull(w.Database.Find(" "));
                Assert.Throws<KeyNotFoundException>(() => w.Database.Get(Guid.NewGuid()));
                Assert.AreSame(w.Catalog, w.Database.CatalogOf(Guard));

                var gateGuard = w.Database.Get(new Guid("0197a000-0000-7000-8000-000000000402"));
                var english = w.Database.NameOf(gateGuard);
                Assert.IsNotEmpty(english);
                w.Texts.Switch("ru");
                Assert.AreEqual("Стражник", w.Database.NameOf(guard));
                Assert.AreEqual(english, w.Database.NameOf(gateGuard), "what is not translated falls back to the language of the project");
            }
        }

        [Test]
        public void A_line_a_brain_gives_an_action_is_read_by_the_NPC_that_runs_it()
        {
            using (var w = new World())
            {
                var guard = w.Database.Get(Guard);
                var shout = guard.Values.Single(v => v.Value.Type == NpcValueType.Line).Value.AsLine;
                Assert.AreEqual("Stop right there!", w.Database.TextOf(guard, shout));
                Assert.AreEqual("Stop right there!", w.Database.TextOf(Guard, shout));
                Assert.AreEqual(string.Empty, w.Database.TextOf(Guid.NewGuid(), shout));
                Assert.AreEqual(string.Empty, w.Database.TextOf(guard, TextKey.None));
            }
        }

        [Test]
        public void The_texts_changing_is_told_to_whoever_listens()
        {
            using (var w = new World())
            {
                var told = 0;
                w.Database.TextsChanged += () => told++;
                w.Texts.Switch("ru");
                Assert.AreEqual(1, told);
            }
        }

        [Test]
        public void An_NPC_of_the_database_spawns_into_a_world_with_the_classes_the_generator_made()
        {
            using (var w = new World())
            {
                GameProbe.Reset();
                var registry = new NpcRegistry();
                var log = new UnityNpcLogForTests();
                var report = NpcActionRegistry.Register(registry, w.Database.Actions, w.Database.Queries, log);
                Assert.IsTrue(report.IsComplete);
                var world = new NpcWorld(registry, log);
                var beggar = w.Database.Get(Beggar).Spawn(world);
                Assert.AreEqual(Beggar, beggar.NpcId);
                world.Update(0);
                world.Update(6);
                Assert.IsNotEmpty(GameProbe.Said, "the Say class of the generated table was run");
                Assert.IsEmpty(log.Messages);
            }
        }

        [Test]
        public void The_database_binds_its_declarations_to_a_table_and_tells_what_is_missing()
        {
            using (var w = new World())
            {
                var log = new UnityNpcLogForTests();
                var registry = new NpcRegistry();
                var report = w.Database.Bind(registry, NpcActionRegistry.Actions.Where(a => a.CodeName != "Say").ToList(), NpcActionRegistry.Queries, log);
                Assert.AreEqual(1, report.Count(NpcBindStatus.Missing));
                Assert.AreEqual(1, log.Messages.Count);
            }
        }

        private sealed class UnityNpcLogForTests : INpcLog
        {
            public readonly List<string> Messages = new List<string>();

            public void Warning(string message) => Messages.Add("warning: " + message);

            public void Error(string message, Exception exception) => Messages.Add("error: " + message);
        }

        [Test]
        public void A_database_that_is_disposed_lets_the_catalogs_go_and_refuses_to_load_again()
        {
            var w = new World();
            w.Database.Dispose();
            CollectionAssert.Contains(w.Loader.Released, w.Catalog);
            Assert.IsTrue(w.Texts.Disposed);
            Assert.IsFalse(w.Database.IsReady);
            Assert.Throws<ObjectDisposedException>(() => w.Database.InitializeAsync());
            UnityEngine.Object.DestroyImmediate(w.Catalog);
        }

        [Test]
        public void A_failed_load_is_tried_again_and_leaves_nothing_behind()
        {
            var w = new World(false);
            w.Loader.Assets.Clear();
            w.Loader.Assets["loreman/npc/broken"] = ScriptableObject.CreateInstance<NpcCatalog>(); // an empty catalog: damaged data
            Assert.Throws<AggregateException>(() => w.Database.InitializeAsync().Wait(TimeSpan.FromSeconds(5)));
            Assert.AreEqual(0, w.Database.Npcs.Count);
            Assert.IsFalse(w.Database.IsReady);
            w.Loader.Assets.Clear();
            w.Loader.Assets[LoremanNames.NpcCatalogAddress(Project)] = w.Catalog;
            Assert.IsTrue(w.Database.InitializeAsync().Wait(TimeSpan.FromSeconds(5)));
            Assert.AreEqual(4, w.Database.Npcs.Count);
            w.Dispose();
        }

        [Test]
        public void The_shared_database_is_made_once_and_can_be_replaced_and_released()
        {
            using (var w = new World())
            {
                LoremanNpcs.Use(w.Database);
                try
                {
                    Assert.IsTrue(LoremanNpcs.IsReady);
                    Assert.AreSame(w.Database, LoremanNpcs.Database);
                    Assert.AreSame(w.Database, LoremanNpcs.GetAsync().Result);
                    Assert.AreSame(w.Database, LoremanNpcs.GetAsync().Result);
                    Assert.AreEqual(1, w.Loader.Loads.Count, "loaded once");
                }
                finally
                {
                    LoremanNpcs.Release();
                }
                Assert.IsNull(LoremanNpcs.Database);
                Assert.IsFalse(LoremanNpcs.IsReady);
            }
        }

        private static IEnumerator Until(Task task)
        {
            for (var frame = 0; frame < 300 && !task.IsCompleted; frame++) yield return null; // (the continuations of a task come back on the main thread, one frame at a time)
        }

        [UnityTest]
        public IEnumerator One_caller_giving_up_does_not_stop_the_loading_the_others_wait_for()
        {
            using (var w = new World(false))
            {
                w.Loader.Gate = new TaskCompletionSource<bool>();
                LoremanNpcs.Use(w.Database);
                try
                {
                    var cancel = new CancellationTokenSource();
                    var giver = LoremanNpcs.GetAsync(cancel.Token);
                    var waiter = LoremanNpcs.GetAsync();
                    cancel.Cancel();
                    yield return Until(giver);
                    Assert.IsTrue(giver.IsCanceled, "the caller that gave up is told so");
                    Assert.IsFalse(waiter.IsCompleted, "the loading goes on");
                    w.Loader.Gate.SetResult(true);
                    yield return Until(waiter);
                    Assert.IsTrue(waiter.IsCompletedSuccessfully);
                    Assert.AreSame(w.Database, waiter.Result);
                    Assert.IsTrue(w.Database.IsReady);
                    var later = LoremanNpcs.GetAsync(new CancellationTokenSource().Token);
                    yield return Until(later);
                    Assert.AreSame(w.Database, later.Result, "a token that is never used changes nothing");
                }
                finally
                {
                    LoremanNpcs.Release();
                }
            }
        }

        [Test]
        public void Entering_play_mode_lets_the_shared_database_of_the_last_run_go()
        {
            var w = new World();
            LoremanNpcs.Use(w.Database);
            LoremanNpcs.Reset();
            Assert.IsNull(LoremanNpcs.Database);
            Assert.IsTrue(w.Texts.Disposed, "its text source (the language listener) and its catalogs are let go of");
            CollectionAssert.Contains(w.Loader.Released, w.Catalog);
            UnityEngine.Object.DestroyImmediate(w.Catalog);
        }

        // ── the reference ──

        [Test]
        public void An_NPC_reference_keeps_the_id_and_converts_both_ways()
        {
            Assert.IsFalse(default(NpcReference).IsSet);
            Assert.AreEqual(Guid.Empty, (Guid)default(NpcReference));
            Assert.AreEqual("(no NPC)", default(NpcReference).ToString());
            var reference = new NpcReference(Guard);
            Assert.IsTrue(reference.IsSet);
            Assert.AreEqual(Guard, (Guid)reference);
            Assert.AreEqual(Guard.ToString("D"), reference.ToString());
            Assert.AreEqual(Guard, JsonUtility.FromJson<Holder>(JsonUtility.ToJson(new Holder { npc = reference })).npc.Guid, "it is serialized by Unity as the id");
            Assert.IsFalse(new NpcReference(Guid.Empty).IsSet);
            Assert.IsFalse(new NpcReference((NpcDefinition)null).IsSet);
        }

        [Serializable]
        private sealed class Holder
        {
            public NpcReference npc;
        }
    }
}
