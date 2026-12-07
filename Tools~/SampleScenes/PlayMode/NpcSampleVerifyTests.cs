using System;
using System.Collections;
using System.IO;
using System.Linq;
using Loreman.Dialogues.Samples.NpcCrowdExample;
using Loreman.Dialogues.Samples.NpcFromLoremanExample;
using Loreman.Dialogues.Samples.NpcTalkExample;
using Loreman.Npc;
using Loreman.Quests;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

// Plays the scenes of the NPC samples (see ../README.md). NPC From Loreman: the NPCs of the build are loaded through Addressables, spawned by their NPC Brain components, ticked by the runner
// that the world makes by itself, and walk between the NPC Markers of the scene. NPC Talk: a real dialogue of the sample's build interrupts the patrol and gives a quest. NPC Crowd: a thousand
// NPCs, the counters, a save and a load.
public class NpcSampleVerifyTests
{
    private static IEnumerator Until(Func<bool> done, float seconds, string what)
    {
        var end = Time.realtimeSinceStartup + seconds;
        while (!done())
        {
            Assert.Less(Time.realtimeSinceStartup, end, "timed out: " + what);
            yield return null;
        }
    }

    [TearDown]
    public void TearDown()
    {
        Time.timeScale = 1f;
        GameState.Reset();
        NpcWorlds.Release();
        LoremanNpcs.Release();
        LoremanQuests.Release();
    }

    // a picture of what the main camera sees (it is not made without a graphics device); OnGUI is not in it
    private static void Shot(string path)
    {
        if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null) return;
        var camera = Camera.main;
        var target = new RenderTexture(1280, 720, 24);
        camera.targetTexture = target;
        camera.Render();
        RenderTexture.active = target;
        var picture = new Texture2D(1280, 720, TextureFormat.RGB24, false);
        picture.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
        picture.Apply();
        camera.targetTexture = null;
        RenderTexture.active = null;
        File.WriteAllBytes(path, picture.EncodeToPNG());
        Debug.Log("picture: " + path);
    }

    [UnityTest]
    public IEnumerator The_NPCs_of_the_build_walk_between_the_markers_of_the_scene_and_react_to_the_buttons()
    {
        yield return EditorSceneManager.LoadSceneAsyncInPlayMode("Assets/SamplesSrc/NpcFromLoreman/NpcFromLoreman.unity", new LoadSceneParameters(LoadSceneMode.Single));
        Time.timeScale = 4f;
        var brains = Object.FindObjectsByType<NpcBrain>(FindObjectsSortMode.None).ToDictionary(b => b.name);
        Assert.AreEqual(3, brains.Count);
        yield return Until(() => brains.Values.All(b => b.IsSpawned), 20, "the NPCs are spawned");
        Assert.IsNotNull(Object.FindFirstObjectByType<NpcWorldRunner>(), "the world made its runner by itself");
        Assert.AreSame(NpcWorlds.Default, brains["Guard"].World);

        var guard = brains["Guard"];
        var gateGuard = brains["Gate Guard"];
        Vector3 Place(string name) => GameObject.Find(name).transform.position;

        // the guard goes to the gate and rests, then goes to the forge; the gate guard walks to the bed
        yield return Until(() => guard.Instance.IsActive("Patrol/Rest") && Vector3.Distance(guard.transform.position, Place("Gate")) < 0.3f, 30, "the guard rests at the gate");
        yield return Until(() => Vector3.Distance(guard.transform.position, Place("Forge")) < 0.3f, 40, "the guard walks to the forge");
        yield return Until(() => Vector3.Distance(gateGuard.transform.position, Place("Bed")) < 0.3f, 40, "the gate guard walks to the bed");
        yield return Until(() => GameState.Said.Any(s => s.Contains("Spare a coin?")), 30, "the beggar speaks");
        Debug.Log("said: " + string.Join(" | ", GameState.Said));

        // an alarm: the brain sets its memory, and the NPC goes on
        Assert.IsFalse(guard.Instance.Get("alert").AsBool);
        Assert.IsTrue(guard.Send("Alarm"));
        yield return Until(() => guard.Instance.Get("alert").AsBool, 10, "the alarm is heard");

        // a talk interrupts the patrol and the guard goes back to it
        Assert.IsTrue(guard.Send("PlayerTalks"));
        yield return Until(() => guard.Instance.IsActive("Chat"), 10, "the guard talks");
        yield return Until(() => !guard.Instance.IsActive("Chat") && guard.Instance.InterruptDepth == 0, 20, "the guard is back on his patrol");

        // the night: the guard sleeps
        GameState.Night = true;
        yield return Until(() => guard.Instance.IsActive("Sleep"), 40, "the guard goes to sleep");
        Debug.Log("guard: " + guard.Instance.DescribeActive() + " gate guard: " + gateGuard.Instance.DescribeActive());
    }
    [UnityTest]
    public IEnumerator The_villager_patrols_a_talk_interrupts_it_a_real_dialogue_is_played_a_quest_is_given_and_it_goes_back()
    {
        LogAssert.ignoreFailingMessages = false;
        yield return EditorSceneManager.LoadSceneAsyncInPlayMode("Assets/SamplesSrc/NpcTalk/NpcTalk.unity", new LoadSceneParameters(LoadSceneMode.Single));
        Time.timeScale = 3f;
        var demo = Object.FindFirstObjectByType<NpcTalkDemo>();
        yield return Until(() => demo.Npc != null && demo.Dialogues != null && demo.Dialogues.IsReady && demo.QuestsReady, 30, "the dialogue and the quests are loaded");
        var npc = demo.Npc;
        var body = GameObject.Find("Villager").transform;
        Assert.AreSame(demo.World, npc.World);

        // it patrols: to the point A, a rest, then to the point B
        yield return Until(() => npc.IsActive("WaitA") && Vector3.Distance(body.position, GameObject.Find("Point A").transform.position) < 0.3f, 30, "it rests at A");
        yield return Until(() => npc.IsActive("GoToB"), 10, "it sets off for B");
        yield return new WaitForSeconds(0.5f);

        // the player comes up and presses Talk: the patrol is put aside
        var player = demo.Player;
        player.position = body.position + new Vector3(0, 0, -2.5f);
        Assert.LessOrEqual(demo.DistanceToVillager, 4f);
        demo.Talk();
        yield return Until(() => npc.IsActive("Talk"), 5, "the villager talks");
        Assert.IsTrue(npc.IsSuspended("GoToB"), "the walk is put aside, not dropped");
        Assert.AreEqual(1, npc.InterruptDepth);
        var stoppedAt = body.position;

        // the real dialogue of the build is on the screen, said by its speaker
        yield return Until(() => demo.Dialogues.IsPlaying && demo.Dialogues.Current != null, 20, "the dialogue starts");
        Assert.AreEqual(NpcTalkDemo.DialogueId, demo.Dialogues.CurrentDialogueId);
        var said = new System.Collections.Generic.List<string>();
        var lines = 0;
        while (demo.Dialogues.IsPlaying && lines++ < 10)
        {
            var view = demo.Dialogues.Current;
            said.Add(view.Speaker.Name + ": " + view.Text);
            yield return new WaitForSeconds(0.4f);
            Assert.IsTrue(npc.IsActive("Talk"), "it stays with the player while the dialogue goes on");
            Assert.LessOrEqual(Vector3.Distance(body.position, stoppedAt), 0.01f, "it stands");
            demo.Dialogues.Advance();
            yield return null;
        }
        Debug.Log("dialogue: " + string.Join(" | ", said));
        Assert.AreEqual(3, said.Count);
        Assert.IsTrue(said[0].StartsWith("Villager: "), said[0]);

        // the dialogue ended: the adapter told the villager, who gave the quest and went back to exactly the walk it had left
        yield return Until(() => !npc.IsActive("Talk") && npc.InterruptDepth == 0, 10, "it is back");
        Assert.AreEqual(QuestChainState.Active, LoremanQuests.Shared.StateOfChain(NpcTalkDemo.ChainId), "a dialogue heard to the end gives the quest");
        Assert.AreEqual(QuestState.Active, LoremanQuests.Shared.StateOf(NpcTalkDemo.QuestId));
        yield return Until(() => npc.IsActive("GoToB") || npc.IsActive("WaitB"), 10, "it goes on to B");
        yield return Until(() => npc.IsActive("WaitB") && Vector3.Distance(body.position, GameObject.Find("Point B").transform.position) < 0.3f, 30, "it reaches B");

        // handing the letter in is told to the villager, who thanks the player and goes back to the patrol
        demo.DeliverLetter();
        yield return Until(() => npc.IsActive("Thanks"), 5, "it thanks the player");
        yield return Until(() => !npc.IsActive("Thanks") && npc.InterruptDepth == 0, 10, "and goes on");
        Assert.AreEqual(QuestState.Completed, LoremanQuests.Shared.StateOf(NpcTalkDemo.QuestId));

        // a dialogue that is cut short gives nothing
        LoremanQuests.Shared.ResetChain(NpcTalkDemo.ChainId);
        demo.Talk();
        yield return Until(() => npc.IsActive("Talk") && demo.Dialogues.IsPlaying && demo.Dialogues.Current != null, 20, "the second talk");
        demo.Dialogues.Stop();
        yield return Until(() => !npc.IsActive("Talk") && npc.InterruptDepth == 0, 10, "it is back");
        Assert.AreEqual(QuestChainState.NotStarted, LoremanQuests.Shared.StateOfChain(NpcTalkDemo.ChainId), "a dialogue that was cut short gives no quest");
        Shot(Path.Combine(Application.dataPath, "..", "s9b-talk.png"));
    }

    [UnityTest]
    public IEnumerator The_crowd_ticks_by_class_the_counters_move_and_a_save_is_loaded_back()
    {
        LogAssert.ignoreFailingMessages = false;
        yield return EditorSceneManager.LoadSceneAsyncInPlayMode("Assets/SamplesSrc/NpcCrowd/NpcCrowd.unity", new LoadSceneParameters(LoadSceneMode.Single));
        var demo = Object.FindFirstObjectByType<NpcCrowdDemo>();
        yield return null; // Start has run
        Assert.IsNotNull(demo.Crowd);
        Assert.AreEqual(1000, demo.Crowd.Count);
        yield return new WaitForSeconds(4f);

        var stats = demo.Crowd.Stats();
        Debug.Log("crowd: active " + stats.Active + " near " + stats.Near + " far " + stats.Far + " asleep " + stats.Asleep + "; ticked " + stats.Ticked + "; Update " +
                  stats.LastMs.ToString("0.000") + " ms, mean " + stats.AverageMs.ToString("0.000") + ", worst " + stats.WorstMs.ToString("0.000") + "; laps " + stats.Laps);
        Assert.AreEqual(1000, stats.Active + stats.Near + stats.Far + stats.Asleep);
        Assert.Greater(stats.Active, 0);
        Assert.Greater(stats.Near, 0);
        Assert.Greater(stats.Asleep, 0);
        Assert.Greater(stats.Ticked, 0);
        Assert.Greater(stats.AverageMs, 0);
        // the crowd is drawn in LateUpdate for the cameras that render in that frame: draw it again right before this camera is rendered by hand
        typeof(NpcCrowdDemo).GetMethod("Draw", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(demo, null);
        Shot(Path.Combine(Application.dataPath, "..", "s9b-crowd.png"));

        // everybody Active, with a budget: some have to wait
        demo.Crowd.UseDistancePolicy = false;
        demo.Crowd.BudgetMilliseconds = 0.02;
        yield return new WaitForSeconds(1f);
        var busy = demo.Crowd.Stats();
        Assert.AreEqual(1000, busy.Active);
        Assert.Greater(busy.Deferred, 0, "a budget of 0.02 ms cannot tick a thousand");
        demo.Crowd.BudgetMilliseconds = 0;
        demo.Crowd.UseDistancePolicy = true;
        yield return new WaitForSeconds(1.5f);

        // save, let them walk on, load: the crowd is back as it was
        demo.Save();
        Assert.IsNotNull(demo.SavedText);
        var lapsAtSave = demo.Crowd.Stats().Laps;
        yield return new WaitForSeconds(6f);
        Assert.Greater(demo.Crowd.Stats().Laps, lapsAtSave - 1);
        demo.Load();
        Debug.Log("load: " + demo.Message);
        Assert.IsTrue(demo.Message.Contains("Loaded 1000 NPCs"), demo.Message);
        Assert.IsTrue(demo.Message.Contains("the same") && !demo.Message.Contains("NOT"), demo.Message);
        Assert.AreEqual(1000, demo.Crowd.Count);
        Assert.AreEqual(lapsAtSave, demo.Crowd.Stats().Laps, "the memory is what it was when it was saved");
        Assert.IsTrue(CrowdWorld.Same(demo.SavedText, demo.Crowd.Save()));

        // a smaller crowd, then a load brings the saved size back
        demo.Spawn(500);
        Assert.AreEqual(500, demo.Crowd.Count);
        demo.Load();
        Assert.AreEqual(1000, demo.Crowd.Count);
        yield return new WaitForSeconds(0.5f);
        File.Delete(NpcCrowdDemo.SavePath);
    }
}
