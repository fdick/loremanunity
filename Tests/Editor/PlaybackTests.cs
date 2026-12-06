using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Loreman.Dialogues.Tests
{
    /// <summary>Loads from memory and counts what is loaded and released, so the tests can see that nothing leaks.</summary>
    internal sealed class FakeLoader : IAssetLoader
    {
        public readonly Dictionary<string, Object> Assets = new Dictionary<string, Object>();
        public readonly List<string> Loads = new List<string>();
        public readonly List<Object> Released = new List<Object>();
        public TaskCompletionSource<bool> Gate; // when set, loads wait for it

        public async Task<T> LoadAsync<T>(string address, CancellationToken cancellationToken) where T : Object
        {
            Loads.Add(address);
            if (Gate != null) await Gate.Task;
            if (!Assets.TryGetValue(address, out var asset)) throw new InvalidOperationException("no such asset: " + address);
            return (T)asset;
        }

        public Task<IReadOnlyList<string>> FindAddressesAsync(string label, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<string>>(
                label == LoremanNames.CatalogLabel ? Assets.Keys.Where(k => k.StartsWith("loreman/catalog/")).OrderBy(k => k).ToList()
                : label == LoremanNames.ItemCatalogLabel ? Assets.Where(p => p.Value is Loreman.Items.ItemCatalog).Select(p => p.Key).OrderBy(k => k).ToList()
                : label == LoremanNames.QuestCatalogLabel ? Assets.Where(p => p.Value is Loreman.Quests.QuestCatalog).Select(p => p.Key).OrderBy(k => k).ToList()
                : label == LoremanNames.NpcCatalogLabel ? Assets.Where(p => p.Value is Loreman.Npc.NpcCatalog).Select(p => p.Key).OrderBy(k => k).ToList()
                : new List<string>());

        public void Release(Object asset) => Released.Add(asset);
    }

    internal sealed class FakeTexts : IDialogueTextSource
    {
        public readonly Dictionary<long, string> Texts = new Dictionary<long, string>();
        public readonly Dictionary<long, string> Speakers = new Dictionary<long, string>();
        public readonly List<string> Calls = new List<string>();
        public int Prepared;
        public event Action TextsChanged;

        public Task InitializeAsync(IReadOnlyList<DialogueCatalog> catalogs, CancellationToken cancellationToken) { Calls.Add("init"); return Task.CompletedTask; }
        public Task PrepareAsync(Guid dialogueId, CancellationToken cancellationToken) { Prepared++; Calls.Add("prepare"); return Task.CompletedTask; }
        public void Release(Guid dialogueId) { Prepared--; Calls.Add("release"); }
        public string GetText(Guid dialogueId, TextKey key) => Texts.TryGetValue(key.Id, out var t) ? t : "";
        public string GetSpeakerText(Guid projectId, TextKey key) => Speakers.TryGetValue(key.Id, out var t) ? t : "";
        public void Dispose() { }
        public void Change() => TextsChanged?.Invoke();
    }

    internal sealed class FakeAudio : IDialogueAudioSource
    {
        public readonly Dictionary<long, AudioClip> Clips = new Dictionary<long, AudioClip>();
        public readonly List<string> Calls = new List<string>();
        public int Prepared;

        public Task PrepareAsync(Guid dialogueId, CancellationToken cancellationToken) { Prepared++; Calls.Add("prepare"); return Task.CompletedTask; }
        public void Release(Guid dialogueId) { Prepared--; Calls.Add("release"); }
        public TaskCompletionSource<bool> Gate; // when set, clips wait for it
        public async Task<AudioClip> LoadClipAsync(Guid dialogueId, TextKey key, CancellationToken cancellationToken)
        {
            Calls.Add("load " + key.Id);
            if (Gate != null) await Gate.Task;
            return Clips.TryGetValue(key.Id, out var c) ? c : null;
        }
        public void Dispose() { }
    }

    public class PlaybackTests
    {
        private readonly List<Object> _made = new List<Object>();
        private Guid _id;
        private Guid _projectId;
        private FakeLoader _loader;
        private FakeTexts _texts;
        private FakeAudio _audio;
        private DialogueGraph _graph;

        [SetUp]
        public void SetUp()
        {
            _id = Guid.NewGuid();
            _loader = new FakeLoader();
            _texts = new FakeTexts();
            _audio = new FakeAudio();

            // line (Guard) → choice (answers: "Yes" → end, "No" → end)
            byte[] graph;
            using (var file = SampleBuild.Open())
                graph = file.Read(SampleBuild.Gate(file.Manifest).graph);
            var dialogue = DialogueGraphReader.Read(graph);
            _graph = dialogue;
            _id = dialogue.Id;
            var clip = AudioClip.Create("voice", 100, 1, 8000, false);
            _made.Add(clip);
            _audio.Clips[dialogue.Nodes[0].Audio.Id] = clip;

            var asset = ScriptableObject.CreateInstance<DialogueAsset>();
            asset.Populate(_id, "h", graph);
            var catalog = ScriptableObject.CreateInstance<DialogueCatalog>();
            using (var file = SampleBuild.Open())
            {
                var m = file.Manifest;
                _projectId = Guid.Parse(m.projectId);
                catalog.Populate(m.projectId, m.projectName, m.contentHash, m.baseLanguage, new[] { "en" }, m.speakers, m.groups,
                    m.dialogues.Select(d => new CatalogDialogue { id = d.id, name = d.name, hash = d.hash, nodes = d.nodes }));
                _texts.Speakers[m.speakers[dialogue.Nodes[0].Speaker].nameKey] = "Guard";
                _texts.Speakers[m.speakers[dialogue.Nodes[1].AnswerSpeaker].nameKey] = "Hero";
            }
            _texts.Texts[dialogue.Nodes[0].Text.Id] = "Halt!";
            _texts.Texts[dialogue.Nodes[1].Text.Id] = "Pass?";
            _texts.Texts[dialogue.Nodes[1].Options[0].Text.Id] = "Of course";
            _texts.Texts[dialogue.Nodes[1].Options[1].Text.Id] = "Never";
            _texts.Texts[dialogue.Nodes[2].Text.Id] = "Move along.";

            _loader.Assets[LoremanNames.CatalogAddress(_projectId)] = catalog;
            _loader.Assets[LoremanNames.DialogueAddress(_id)] = asset;
            _made.Add(asset);
            _made.Add(catalog);
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var o in _made) Object.DestroyImmediate(o);
            _made.Clear();
        }

        // waits for the task, and throws what the task threw (not an AggregateException around it)
        private static T Run<T>(Task<T> task)
        {
            Run((Task)task);
            return task.Result;
        }

        private static void Run(Task task)
        {
            try
            {
                Assert.IsTrue(task.Wait(TimeSpan.FromSeconds(5)), "the task did not finish");
            }
            catch (AggregateException e)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e.InnerException).Throw();
            }
        }

        private DialogueService Service()
        {
            var s = new DialogueService(_loader, _texts, _audio);
            Run(s.InitializeAsync());
            return s;
        }

        // ── library ──

        [Test]
        public void A_dialogue_is_loaded_only_when_asked_for_and_only_once()
        {
            var library = new DialogueLibrary(_loader);
            Run(library.InitializeAsync(CancellationToken.None));
            Assert.AreEqual(0, library.LoadedCount);
            CollectionAssert.AreEqual(new[] { LoremanNames.CatalogAddress(_projectId) }, _loader.Loads);

            var a = Run(library.AcquireAsync(_id, CancellationToken.None));
            var b = Run(library.AcquireAsync(_id, CancellationToken.None));
            Assert.AreEqual(1, library.LoadedCount);
            Assert.AreEqual(1, _loader.Loads.Count(l => l == LoremanNames.DialogueAddress(_id)));
            Assert.AreSame(a.Graph, b.Graph);
        }

        [Test]
        public void A_dialogue_is_let_go_when_the_last_lease_is_disposed()
        {
            var library = new DialogueLibrary(_loader);
            Run(library.InitializeAsync(CancellationToken.None));
            var a = Run(library.AcquireAsync(_id, CancellationToken.None));
            var b = Run(library.AcquireAsync(_id, CancellationToken.None));
            a.Dispose();
            a.Dispose(); // twice is the same as once
            Assert.IsTrue(library.IsLoaded(_id));
            Assert.IsEmpty(_loader.Released);
            b.Dispose();
            Assert.IsFalse(library.IsLoaded(_id));
            Assert.AreEqual(1, _loader.Released.Count);
        }

        [Test]
        public void Two_requests_made_while_the_first_is_loading_share_one_load()
        {
            var library = new DialogueLibrary(_loader);
            Run(library.InitializeAsync(CancellationToken.None));
            _loader.Gate = new TaskCompletionSource<bool>();
            var first = library.AcquireAsync(_id, CancellationToken.None);
            var second = library.AcquireAsync(_id, CancellationToken.None);
            _loader.Gate.SetResult(true);
            Run(first);
            Run(second);
            Assert.AreEqual(1, _loader.Loads.Count(l => l == LoremanNames.DialogueAddress(_id)));
            first.Result.Dispose();
            Assert.IsTrue(library.IsLoaded(_id)); // the second still holds it
            second.Result.Dispose();
            Assert.IsFalse(library.IsLoaded(_id));
        }

        [Test]
        public void A_dialogue_the_build_does_not_have_is_refused_and_so_is_asking_before_the_start()
        {
            var library = new DialogueLibrary(_loader);
            Assert.Throws<InvalidOperationException>(() => Run(library.AcquireAsync(_id, CancellationToken.None)));
            Run(library.InitializeAsync(CancellationToken.None));
            Assert.Throws<KeyNotFoundException>(() => Run(library.AcquireAsync(Guid.NewGuid(), CancellationToken.None)));
        }

        [Test]
        public void A_load_that_fails_leaves_nothing_behind_and_can_be_tried_again()
        {
            var library = new DialogueLibrary(_loader);
            Run(library.InitializeAsync(CancellationToken.None));
            var asset = _loader.Assets[LoremanNames.DialogueAddress(_id)];
            _loader.Assets.Remove(LoremanNames.DialogueAddress(_id));
            Assert.Throws<InvalidOperationException>(() => Run(library.AcquireAsync(_id, CancellationToken.None)));
            Assert.AreEqual(0, library.LoadedCount);
            _loader.Assets[LoremanNames.DialogueAddress(_id)] = asset;
            Run(library.AcquireAsync(_id, CancellationToken.None)).Dispose();
        }

        [Test]
        public void Disposing_the_library_lets_everything_go()
        {
            var library = new DialogueLibrary(_loader);
            Run(library.InitializeAsync(CancellationToken.None));
            Run(library.AcquireAsync(_id, CancellationToken.None));
            library.Dispose();
            Assert.AreEqual(2, _loader.Released.Count); // the dialogue and the catalog
        }

        // ── several builds ──

        [Test]
        public void The_dialogues_of_every_catalog_are_listed_and_each_belongs_to_its_catalog()
        {
            // a second build of another project, with a dialogue of its own
            var otherProject = Guid.NewGuid();
            var plainId = new Guid("11111111-2222-3333-4444-555555555555");
            var plainAsset = ScriptableObject.CreateInstance<DialogueAsset>();
            plainAsset.Populate(plainId, "h", NoAudioGraph());
            var other = ScriptableObject.CreateInstance<DialogueCatalog>();
            other.Populate(otherProject.ToString("D"), "Other", "h2", "ru", new[] { "ru" }, new CatalogSpeaker[0], new CatalogGroup[0],
                new[] { new CatalogDialogue { id = plainId.ToString("D"), name = "Plain" } });
            _made.Add(plainAsset);
            _made.Add(other);
            _loader.Assets[LoremanNames.CatalogAddress(otherProject)] = other;
            _loader.Assets[LoremanNames.DialogueAddress(plainId)] = plainAsset;

            var library = new DialogueLibrary(_loader);
            Run(library.InitializeAsync(CancellationToken.None));

            Assert.AreEqual(2, library.Catalogs.Count);
            Assert.AreEqual(2, library.Dialogues.Count);
            Assert.AreEqual(_projectId, library.CatalogOf(_id).ProjectGuid);
            Assert.AreEqual(otherProject, library.CatalogOf(plainId).ProjectGuid);
            Assert.IsNull(library.CatalogOf(Guid.NewGuid()));

            // both play, each with its own catalog
            Run(library.AcquireAsync(_id, CancellationToken.None)).Dispose();
            Run(library.AcquireAsync(plainId, CancellationToken.None)).Dispose();
        }

        [Test]
        public void With_no_catalog_at_all_the_library_says_what_to_do()
        {
            _loader.Assets.Remove(LoremanNames.CatalogAddress(_projectId));
            var library = new DialogueLibrary(_loader);
            var e = Assert.Throws<InvalidOperationException>(() => Run(library.InitializeAsync(CancellationToken.None)));
            StringAssert.Contains("no catalog", e.Message);
        }

        // ── service and conversation ──

        [Test]
        public void A_conversation_shows_lines_with_their_speakers_and_leads_through_a_choice()
        {
            var service = Service();
            using (var talk = Run(service.StartAsync(_id)))
            {
                var shown = new List<DialogueView>();
                var finished = 0;
                talk.Presented += shown.Add;
                talk.Finished += () => finished++;

                talk.Start();
                Assert.AreEqual("Halt!", talk.Current.Text);
                Assert.AreEqual("Guard", talk.Current.Speaker.Name);
                Assert.AreEqual(Color.red, talk.Current.Speaker.Color);
                Assert.AreEqual("shout", talk.Current.Note);
                Assert.IsFalse(talk.Current.IsChoice);

                talk.Advance();
                Assert.IsTrue(talk.Current.IsChoice);
                Assert.AreEqual("Pass?", talk.Current.Text);
                Assert.AreEqual("Hero", talk.Current.AnswerSpeaker.Name);
                CollectionAssert.AreEqual(new[] { "Of course", "Never" }, talk.Current.Options.Select(o => o.Text));
                CollectionAssert.AreEqual(new[] { 0, 1 }, talk.Current.Options.Select(o => o.Index));

                talk.Choose(0);
                Assert.AreEqual("Move along.", talk.Current.Text);
                talk.Advance();
                Assert.IsTrue(talk.IsEnded);
                Assert.IsNull(talk.Current);
                Assert.AreEqual(1, finished);
                Assert.AreEqual(3, shown.Count);
            }
        }

        [Test]
        public void Disposing_a_conversation_lets_the_dialogue_and_its_texts_go()
        {
            var service = Service();
            var talk = Run(service.StartAsync(_id));
            Assert.AreEqual(1, service.LoadedCount);
            Assert.AreEqual(1, _texts.Prepared);
            talk.Dispose();
            talk.Dispose();
            Assert.AreEqual(0, service.LoadedCount);
            Assert.AreEqual(0, _texts.Prepared);
        }

        [Test]
        public void Changing_the_language_shows_the_same_line_again_in_the_new_words()
        {
            var service = Service();
            using (var talk = Run(service.StartAsync(_id)))
            {
                var refreshed = new List<DialogueView>();
                talk.Refreshed += refreshed.Add;
                talk.Start();
                var node = talk.Current.NodeId;
                _texts.Texts[_texts.Texts.Keys.First()] = "Стой!";
                _texts.Change();
                Assert.AreEqual(1, refreshed.Count);
                Assert.AreEqual(node, refreshed[0].NodeId);
                Assert.AreEqual("Стой!", talk.Current.Text);
            }
        }

        [Test]
        public void A_preloaded_dialogue_stays_until_the_handle_is_disposed()
        {
            var service = Service();
            var handle = Run(service.PreloadAsync(_id));
            Assert.AreEqual(1, service.LoadedCount);
            using (Run(service.StartAsync(_id))) { }
            Assert.AreEqual(1, service.LoadedCount); // the preload still holds it
            handle.Dispose();
            Assert.AreEqual(0, service.LoadedCount);
        }

        // ── voice-overs ──

        [Test]
        public void A_line_with_a_voice_over_says_so_and_its_clip_is_loaded_only_when_asked_for()
        {
            var service = Service();
            using (var talk = Run(service.StartAsync(_id)))
            {
                talk.Start();
                Assert.IsTrue(talk.Current.HasAudio);
                Assert.AreEqual(1, _audio.Prepared); // ready, but no clip loaded yet
                CollectionAssert.DoesNotContain(_audio.Calls, "load " + _graph.Nodes[0].Audio.Id);

                var clip = Run(talk.LoadAudioAsync(talk.Current));
                Assert.AreSame(_audio.Clips[_graph.Nodes[0].Audio.Id], clip);

                talk.Advance();
                Assert.IsFalse(talk.Current.HasAudio);
                Assert.IsNull(Run(talk.LoadAudioAsync(talk.Current))); // the question has none
                Assert.IsTrue(talk.Current.Options[0].HasAudio);
                Assert.IsFalse(talk.Current.Options[1].HasAudio);
                Assert.IsNull(Run(talk.LoadAudioAsync(talk.Current, 1)));
                Assert.Throws<ArgumentOutOfRangeException>(() => Run(talk.LoadAudioAsync(talk.Current, 5)));
            }
        }

        [Test]
        public void The_voice_overs_are_let_go_with_the_conversation()
        {
            var service = Service();
            var talk = Run(service.StartAsync(_id));
            Assert.AreEqual(1, _audio.Prepared);
            talk.Dispose();
            Assert.AreEqual(0, _audio.Prepared);
            Assert.IsNull(Run(talk.LoadAudioAsync(new DialogueView(Guid.NewGuid(), false, default, default, "", "", "", null)))); // after the end: nothing, no error
        }

        [Test]
        public void A_dialogue_without_any_voice_over_never_asks_for_an_audio_table()
        {
            var plain = DialogueGraphReader.Read(NoAudioGraph());
            var asset = ScriptableObject.CreateInstance<DialogueAsset>();
            asset.Populate(plain.Id, "h", NoAudioGraph());
            _made.Add(asset);
            _loader.Assets[LoremanNames.DialogueAddress(plain.Id)] = asset;
            var catalog = (DialogueCatalog)_loader.Assets[LoremanNames.CatalogAddress(_projectId)];
            catalog.Populate(_projectId.ToString("D"), "p", "h", "en", new[] { "en" }, new CatalogSpeaker[0], new CatalogGroup[0], new[] { new CatalogDialogue { id = plain.Id.ToString("D"), name = "plain" } });

            var service = Service();
            using (Run(service.StartAsync(plain.Id))) { }
            CollectionAssert.IsEmpty(_audio.Calls);
        }

        private static byte[] NoAudioGraph() =>
            new byte[] { (byte)'L', (byte)'D', (byte)'L', (byte)'G', 2 }.Concat(new Guid("11111111-2222-3333-4444-555555555555").ToByteArray()).Concat(new byte[] { 0, 0 }).ToArray();

        [Test]
        public void A_service_without_an_audio_source_plays_without_voice()
        {
            var service = new DialogueService(_loader, _texts);
            Run(service.InitializeAsync());
            using (var talk = Run(service.StartAsync(_id)))
            {
                talk.Start();
                Assert.IsNull(Run(talk.LoadAudioAsync(talk.Current)));
            }
        }

        [Test]
        public void Nothing_starts_before_the_service_is_initialized()
        {
            var service = new DialogueService(_loader, _texts);
            Assert.Throws<InvalidOperationException>(() => Run(service.StartAsync(_id)));
        }

        [Test]
        public void A_conversation_can_carry_on_from_a_saved_node()
        {
            var service = Service();
            using (var talk = Run(service.StartAsync(_id)))
            {
                talk.Start();
                talk.Advance();
                var saved = talk.Current.NodeId;
                talk.Stop();
                Assert.IsTrue(talk.IsEnded);
                Assert.IsTrue(talk.JumpTo(saved));
                Assert.IsTrue(talk.Current.IsChoice);
            }
        }

        // ── the DialoguePlayer component ──

        private DialoguePlayer NewPlayer(DialogueService service)
        {
            var go = new GameObject("player");
            _made.Add(go);
            var player = go.AddComponent<DialoguePlayer>();
            player.UseService(service);
            return player;
        }

        [Test]
        public void The_player_plays_a_dialogue_and_passes_on_what_to_show()
        {
            var player = NewPlayer(Service());
            var shown = new List<DialogueView>();
            var finished = 0;
            player.Presented += shown.Add;
            player.Finished += () => finished++;

            Run(player.InitializeAsync());
            Assert.IsTrue(player.IsReady);
            Assert.AreEqual(1, player.Dialogues.Count);

            Run(player.PlayAsync(_id));
            Assert.IsTrue(player.IsPlaying);
            Assert.AreEqual("Halt!", player.Current.Text);
            player.Advance();
            Assert.IsTrue(player.Current.IsChoice);
            player.Choose(0);
            Assert.AreEqual("Move along.", player.Current.Text);
            player.Advance();

            Assert.IsFalse(player.IsPlaying);
            Assert.IsNull(player.Current);
            Assert.AreEqual(3, shown.Count);
            Assert.AreEqual(1, finished);
        }

        [Test]
        public void Play_without_an_id_plays_the_chosen_dialogue_or_the_first_of_the_catalog()
        {
            var player = NewPlayer(Service());
            Run(player.InitializeAsync());
            player.Play();
            Assert.IsTrue(player.IsPlaying);
            Assert.AreEqual("Halt!", player.Current.Text);
        }

        [Test]
        public void Play_before_the_player_is_ready_waits_for_it()
        {
            var player = NewPlayer(new DialogueService(_loader, _texts, _audio)); // not initialized yet
            player.Play();
            Assert.IsTrue(player.IsReady);
            Assert.IsTrue(player.IsPlaying);
        }

        [Test]
        public void Stop_ends_the_dialogue_and_lets_everything_go()
        {
            var service = Service();
            var player = NewPlayer(service);
            var finished = 0;
            player.Finished += () => finished++;
            Run(player.PlayAsync(_id));
            Assert.AreEqual(1, service.LoadedCount);

            player.Stop();
            Assert.IsFalse(player.IsPlaying);
            Assert.AreEqual(1, finished);
            Assert.AreEqual(0, service.LoadedCount);
            Assert.AreEqual(0, _texts.Prepared);
            Assert.AreEqual(0, _audio.Prepared);
        }

        [Test]
        public void Playing_another_dialogue_replaces_the_one_that_was_playing()
        {
            var service = Service();
            var player = NewPlayer(service);
            Run(player.PlayAsync(_id));
            Run(player.PlayAsync(_id));
            Assert.AreEqual(1, service.LoadedCount, "the first conversation was let go, not kept beside the second");
            Assert.AreEqual(1, _texts.Prepared);
        }

        [Test]
        public void The_player_says_which_dialogue_ended_and_that_it_came_to_its_end()
        {
            var player = NewPlayer(Service());
            var log = new List<string>();
            player.Finished += () => log.Add("finished");
            player.Ended += (id, completed) => log.Add("ended " + (id == _id) + " " + completed);

            Assert.AreEqual(Guid.Empty, player.CurrentDialogueId);
            Run(player.PlayAsync(_id));
            Assert.AreEqual(_id, player.CurrentDialogueId);
            player.Advance();
            player.Choose(0);
            player.Advance();

            Assert.AreEqual(Guid.Empty, player.CurrentDialogueId);
            CollectionAssert.AreEqual(new[] { "finished", "ended True True" }, log);
        }

        [Test]
        public void A_dialogue_that_is_stopped_ends_without_having_come_to_its_end()
        {
            var player = NewPlayer(Service());
            var ended = new List<bool>();
            var finished = 0;
            player.Finished += () => finished++;
            player.Ended += (id, completed) => ended.Add(completed);
            Run(player.PlayAsync(_id));
            player.Stop();
            player.Stop(); // nothing is playing any more
            CollectionAssert.AreEqual(new[] { false }, ended);
            Assert.AreEqual(1, finished, "Finished is raised as before");
        }

        [Test]
        public void A_dialogue_that_is_replaced_ends_without_Finished_and_the_next_one_completes()
        {
            var player = NewPlayer(Service());
            var ended = new List<bool>();
            var finished = 0;
            player.Finished += () => finished++;
            player.Ended += (id, completed) => ended.Add(completed);
            Run(player.PlayAsync(_id));
            Run(player.PlayAsync(_id));
            CollectionAssert.AreEqual(new[] { false }, ended);
            Assert.AreEqual(0, finished, "replacing a dialogue never raised Finished");
            player.Advance();
            player.Choose(1);
            CollectionAssert.AreEqual(new[] { false, true }, ended);
        }

        [Test]
        public void A_dialogue_quest_trigger_hears_the_real_player()
        {
            var player = NewPlayer(Service());
            Run(player.InitializeAsync());
            using (var quests = QuestTestWorld.Create())
            {
                quests.Quests.StartChain(QuestFixture.MainChain);
                var go = new GameObject("trigger");
                _made.Add(go);
                var atEnd = go.AddComponent<Loreman.Quests.QuestDialogueTrigger>();
                atEnd.Player = player;
                atEnd.Dialogue = new DialogueReference(_id);
                atEnd.Command = Loreman.Quests.QuestCommand.Complete(QuestFixture.OpenDoor);
                atEnd.UseSystem(quests.Quests);
                atEnd.Activate();
                var onLine = go.AddComponent<Loreman.Quests.QuestDialogueTrigger>();
                onLine.Player = player;
                onLine.Moment = Loreman.Quests.QuestDialogueMoment.LineShown;
                onLine.LineId = _graph.Nodes[1].Id;
                onLine.Command = Loreman.Quests.QuestCommand.Complete(QuestFixture.FindKey);
                onLine.UseSystem(quests.Quests);
                onLine.Activate();

                Run(player.PlayAsync(_id));
                Assert.AreEqual(Loreman.Quests.QuestState.Active, quests.Quests.StateOf(QuestFixture.FindKey), "the first line is not the one");
                player.Advance();
                Assert.AreEqual(Loreman.Quests.QuestState.Completed, quests.Quests.StateOf(QuestFixture.FindKey));
                Assert.AreEqual(Loreman.Quests.QuestState.Active, quests.Quests.StateOf(QuestFixture.OpenDoor));
                player.Stop();
                Assert.AreEqual(Loreman.Quests.QuestState.Active, quests.Quests.StateOf(QuestFixture.OpenDoor), "a stopped dialogue did not come to its end");

                Run(player.PlayAsync(_id));
                player.Advance();
                player.Choose(1);
                Assert.AreEqual(Loreman.Quests.QuestState.Completed, quests.Quests.StateOf(QuestFixture.OpenDoor));
                atEnd.Deactivate();
                onLine.Deactivate();
            }
        }

        [Test]
        public void A_dialogue_that_is_still_loading_when_Stop_is_called_never_starts()
        {
            var service = Service();
            var player = NewPlayer(service);
            var shown = 0;
            player.Presented += _ => shown++;
            _loader.Gate = new TaskCompletionSource<bool>();

            var loading = player.PlayAsync(_id);
            player.Stop();
            _loader.Gate.SetResult(true);
            Run(loading);

            Assert.AreEqual(0, shown);
            Assert.IsFalse(player.IsPlaying);
            Assert.AreEqual(0, service.LoadedCount);
            Assert.AreEqual(0, _texts.Prepared);
        }

        [Test]
        public void The_voice_over_of_a_line_is_asked_for_when_the_line_appears()
        {
            var player = NewPlayer(Service());
            Run(player.PlayAsync(_id));
            CollectionAssert.Contains(_audio.Calls, "load " + _graph.Nodes[0].Audio.Id);
        }

        [Test]
        public void A_dialogue_that_cannot_be_played_is_reported_not_thrown_from_Play()
        {
            var player = NewPlayer(Service());
            Exception failure = null;
            player.Failed += e => failure = e;
            UnityEngine.TestTools.LogAssert.Expect(LogType.Exception, new System.Text.RegularExpressions.Regex("no dialogue"));
            Run(player.InitializeAsync());
            player.Play(Guid.NewGuid());
            Assert.IsNotNull(failure);
        }

        // ── automatic advance (cutscenes) ──

        [Test]
        public void By_default_the_player_waits_for_Advance()
        {
            var player = NewPlayer(Service());
            Run(player.PlayAsync(_id));
            player.Tick(100f);
            Assert.AreEqual("Halt!", player.Current.Text);
        }

        [Test]
        public void After_seconds_the_player_goes_on_by_itself_but_never_past_a_choice()
        {
            var player = NewPlayer(Service());
            player.SetAutoAdvance(DialogueAutoAdvance.AfterSeconds, 2f);
            Run(player.PlayAsync(_id));
            player.Tick(1f);
            Assert.AreEqual("Halt!", player.Current.Text);
            player.Tick(1.5f);
            Assert.IsTrue(player.Current.IsChoice);
            player.Tick(100f);
            Assert.IsTrue(player.Current.IsChoice, "a choice waits for the player");
        }

        [Test]
        public void After_the_voice_over_the_player_waits_while_the_recording_is_loading()
        {
            var player = NewPlayer(Service());
            player.SetAutoAdvance(DialogueAutoAdvance.AfterVoiceOver, 0.5f);
            _audio.Gate = new TaskCompletionSource<bool>();
            Run(player.PlayAsync(_id));
            Assert.IsTrue(player.IsVoiceBusy);
            player.Tick(10f);
            Assert.AreEqual("Halt!", player.Current.Text, "the line is not said yet");
        }

        [Test]
        public void Auto_advance_settings_are_kept_and_a_negative_pause_is_zero()
        {
            var player = NewPlayer(Service());
            player.SetAutoAdvance(DialogueAutoAdvance.AfterVoiceOver, -4f);
            Assert.AreEqual(DialogueAutoAdvance.AfterVoiceOver, player.AutoAdvance);
            Assert.AreEqual(0f, player.AutoAdvanceSeconds);
        }

        [Test]
        public void A_service_cannot_be_replaced_once_the_player_has_started()
        {
            var player = NewPlayer(Service());
            Run(player.InitializeAsync());
            Assert.Throws<InvalidOperationException>(() => player.UseService(Service()));
        }
    }
}
