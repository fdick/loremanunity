using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Loreman.Dialogues.Editor;
using Loreman.Dialogues.Samples.QuestsExample;
using Loreman.Items;
using Loreman.Quests;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Localization.Settings;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

public class GuiProbe : MonoBehaviour
{
    public int Calls;
    private void OnGUI() => Calls++;
}

public class SamplesVerifyTests
{
    private static Guid Id(int chain, int quest) => new Guid("7c1f0d52-9a3e-4c8b-9b51-2f6d4a8e" + chain + quest.ToString("D3"));

    private static readonly Guid Main = Id(1, 0), Meet = Id(1, 1), Market = Id(1, 2), Well = Id(1, 3), Gate = Id(1, 4), Cat = Id(1, 5);
    private static readonly Guid Courier = Id(2, 0), Deliver = Id(2, 1), Pay = Id(2, 2), Apologise = Id(2, 3);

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
        PlayerPrefs.DeleteKey("Loreman.Sample.Quests");
        LoremanQuests.Release();
        LoremanItems.Release();
    }

    private static void Shot(Camera camera, string path)
    {
        if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null) return;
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
        var log = new List<string>();
        foreach (var name in new[] { "Post Office", "Guard", "Market", "Cat", "Well", "Gate" })
            log.Add(name + " " + camera.WorldToViewportPoint(GameObject.Find(name).transform.position));
        Debug.Log("viewport: " + string.Join("; ", log));
    }

    [UnityTest]
    public IEnumerator The_quest_sample_plays_by_itself_and_its_buttons_work()
    {
        LogAssert.ignoreFailingMessages = false;
        PlayerPrefs.DeleteKey("Loreman.Sample.Quests");
        yield return EditorSceneManager.LoadSceneAsyncInPlayMode("Assets/SamplesSrc/Quests/Quests.unity", new LoadSceneParameters(LoadSceneMode.Single));
        var component = Object.FindFirstObjectByType<QuestSystemComponent>();
        var panel = Object.FindFirstObjectByType<QuestLogPanel>();
        var walker = Object.FindFirstObjectByType<QuestWalker>();
        var probe = new GameObject("probe").AddComponent<GuiProbe>();
        var camera = Camera.main;
        var interactions = Object.FindObjectsByType<QuestInteractTrigger>(FindObjectsSortMode.None);
        var deliver = interactions.Single(i => i.Command.Target == Deliver);
        var feed = interactions.Single(i => i.Command.Target == Cat);
        var timer = Object.FindFirstObjectByType<QuestTimerTrigger>();
        var door = GameObject.Find("Gate").transform.Find("Door").gameObject;
        var guardMarker = GameObject.Find("Guard").transform.Find("Marker").gameObject;

        yield return Until(() => component.IsReady, 60f, "the quests load");
        var quests = component.Quests;
        Assert.GreaterOrEqual(quests.Chains.Count, 2, "the sample's two chains (other samples' builds in the project add their own)");
        yield return null;
        Assert.AreEqual(QuestState.Active, quests.StateOf(Meet));
        Assert.IsTrue(guardMarker.activeSelf, "the marker of the active quest");
        Assert.IsTrue(door.activeSelf);
        var english = quests.Get(Meet).Name;
        Assert.IsNotEmpty(english);
        Assert.IsNotEmpty(quests.Get(Meet).Description);
        yield return Until(() => quests.StateOfChain(Courier) == QuestChainState.Active, 10f, "the post office starts the letter");
        Assert.IsTrue(deliver.CanInteract);
        Assert.IsTrue(timer.IsRunning);
        Shot(camera, Path.Combine(Application.temporaryCachePath, "quests_scene.png"));

        // no input at all
        Time.timeScale = 4f;
        yield return Until(() => quests.StateOfChain(Main) == QuestChainState.Completed, 60f, "the walker finishes the main chain");
        Assert.AreEqual(QuestState.Completed, quests.StateOf(Gate));
        Assert.AreEqual(QuestState.Cancelled, quests.StateOf(Cat), "nobody fed the cat");
        Assert.IsFalse(door.activeSelf, "the gate is open");
        Assert.IsFalse(guardMarker.activeSelf);
        yield return Until(() => quests.StateOfChain(Courier) == QuestChainState.Completed, 60f, "the letter fails and the walker apologises");
        Assert.AreEqual(QuestState.Failed, quests.StateOf(Deliver));
        Assert.AreEqual(QuestState.Completed, quests.StateOf(Apologise));
        Assert.AreEqual(QuestState.Cancelled, quests.StateOf(Pay));
        component.SaveToPlayerPrefs();

        // with the buttons
        panel.Restart();
        Assert.AreEqual(QuestState.Active, quests.StateOf(Meet));
        Assert.IsTrue(door.activeSelf, "closed again");
        yield return Until(() => quests.StateOfChain(Courier) == QuestChainState.Active, 20f, "the post office starts the letter again after Restart");
        deliver.Interact();
        Assert.AreEqual(QuestState.Completed, quests.StateOf(Deliver));
        Assert.AreEqual(QuestState.Active, quests.StateOf(Pay));
        yield return Until(() => feed.CanInteract, 60f, "the walker reaches the cat");
        feed.Interact();
        Assert.AreEqual(QuestState.Completed, quests.StateOf(Cat));
        yield return Until(() => quests.StateOfChain(Main) == QuestChainState.Completed && quests.StateOfChain(Courier) == QuestChainState.Completed, 60f, "both chains end");
        Assert.AreEqual(QuestState.Completed, quests.StateOf(Pay));

        // load what was saved after the first round
        Assert.IsTrue(component.TryLoadFromPlayerPrefs());
        yield return null;
        Assert.AreEqual(QuestState.Failed, quests.StateOf(Deliver));
        Assert.AreEqual(QuestState.Cancelled, quests.StateOf(Cat));
        Assert.IsFalse(door.activeSelf);

        // the language
        var russian = LocalizationSettings.AvailableLocales.Locales.Single(l => l.Identifier.Code == "ru");
        var english_ = LocalizationSettings.AvailableLocales.Locales.Single(l => l.Identifier.Code == "en");
        var changed = 0;
        quests.TextsChanged += () => changed++;
        var target = LocalizationSettings.SelectedLocale == russian ? english_ : russian;
        LocalizationSettings.SelectedLocale = target;
        yield return Until(() => changed > 0, 30f, "the texts change");
        Assert.AreNotEqual(english, quests.Get(Meet).Name);
        Debug.Log("names: " + english + " -> " + quests.Get(Meet).Name);
        LocalizationSettings.SelectedLocale = english_;
        yield return Until(() => changed > 1, 30f, "back");
        Assert.AreEqual("Meet the guard", quests.Get(Meet).Name);
        Debug.Log("OnGUI calls: " + probe.Calls);
    }

    private static void Press(Button button)
    {
        Assert.IsTrue(button.enabledInHierarchy, button.name + " is enabled");
        using (var press = NavigationSubmitEvent.GetPooled())
        {
            press.target = button;
            button.SendEvent(press);
        }
    }

    [UnityTest]
    public IEnumerator The_quest_monitor_watches_the_quest_sample_and_its_buttons_move_the_quests_on()
    {
        LoremanQuests.Release();
        Assert.IsTrue(EditorApplication.ExecuteMenuItem("Tools/Loreman/Quest Monitor"));
        var window = Resources.FindObjectsOfTypeAll<QuestMonitorWindow>().Single();
        try
        {
            yield return null;
            yield return null;
            var root = window.rootVisualElement;
            VisualElement Chain(Guid id) => root.Q("chain-" + id.ToString("D"));
            VisualElement Quest(Guid id) => root.Q("quest-" + id.ToString("D"));

            Assert.AreEqual(DisplayStyle.None, root.Q("scene").style.display.value, "the list of the scene is for edit mode");

            // nobody has asked for quests: the window offers to load them
            Assert.AreEqual("Nothing has asked for quests yet.", root.Q<HelpBox>("message").text);
            Press(root.Q<Button>("load"));
            yield return Until(() => Chain(Main) != null, 60f, "the monitor lists the loaded quests");
            Assert.AreEqual("Locked", Quest(Meet).Q<Label>("state").text);
            LoremanQuests.Release();
            yield return Until(() => root.Q<HelpBox>("message").text == "Nothing has asked for quests yet.", 5f, "the released system leaves the monitor");

            // the sample: the monitor listens from the start, so the chain the scene starts is in its log
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode("Assets/SamplesSrc/Quests/Quests.unity", new LoadSceneParameters(LoadSceneMode.Single));
            var component = Object.FindFirstObjectByType<QuestSystemComponent>();
            Object.FindFirstObjectByType<QuestWalker>().IsStopped = true;
            yield return Until(() => component.IsReady, 60f, "the quests load");
            var quests = component.Quests;
            yield return Until(() => Quest(Meet) != null && Quest(Meet).Q<Label>("state").text == "Active", 5f, "the first quest is shown active");
            var log = root.Q<Label>("log-text");
            yield return Until(() => log.text.Contains("NotStarted \u2192 Active"), 5f, "the start of the chain is in the log: " + log.text);
            Debug.Log("monitor log:\n" + log.text);

            // a button of the window moves the game on, and the window follows
            Press(Quest(Meet).Q<Button>("complete"));
            Assert.AreEqual(QuestState.Completed, quests.StateOf(Meet));
            yield return Until(() => Quest(Meet).Q<Label>("state").text == "Completed", 5f, "the window is drawn again");
            Assert.IsFalse(Quest(Meet).Q<Button>("complete").enabledSelf);
            Assert.AreEqual("Active", Quest(Market).Q<Label>("state").text);
            StringAssert.StartsWith("waits for: ", Quest(Gate).Q<Label>("waiting").text);

            // changes made by the game are followed too
            quests.ResetChain(Main);
            yield return Until(() => Quest(Meet).Q<Label>("state").text == "Locked", 5f, "a reset by the game is shown");
            Press(Chain(Main).Q<Button>("start"));
            yield return Until(() => Quest(Meet).Q<Label>("state").text == "Active", 5f, "started by the button of the chain");
            Press(Chain(Main).Q<Button>("fail"));
            yield return Until(() => Quest(Meet).Q<Label>("state").text == "Cancelled", 5f, "failed by the button of the chain");
            Press(Chain(Main).Q<Button>("reset"));

            // was it laid out and painted? (told, not required: a machine without a display may not do either)
            var painted = 0;
            yield return Until(() => Quest(Meet).Q<Label>("state").text == "Locked", 5f, "reset by the button of the chain");
            var badge = Quest(Meet).Q<Label>("state");
            badge.generateVisualContent += _ => painted++;
            badge.MarkDirtyRepaint();
            window.Repaint();
            for (var i = 0; i < 30; i++) yield return null;
            Debug.Log("monitor drawing: panel " + (root.panel != null) + ", window " + root.worldBound + ", badge " + badge.worldBound + ", painted " + painted
                      + ", graphics " + SystemInfo.graphicsDeviceType);
        }
        finally
        {
            window.Close();
        }
    }

    [UnityTest]
    public IEnumerator The_inventory_sample_still_reads_its_item_texts_and_follows_the_language()
    {
        yield return EditorSceneManager.LoadSceneAsyncInPlayMode("Assets/SamplesSrc/Inventory/Inventory.unity", new LoadSceneParameters(LoadSceneMode.Single));
        var bag = Object.FindFirstObjectByType<InventoryComponent>();
        yield return Until(() => bag.IsReady, 60f, "the items load");
        var items = bag.Database;
        var english = LocalizationSettings.AvailableLocales.Locales.Single(l => l.Identifier.Code == "en");
        var russian = LocalizationSettings.AvailableLocales.Locales.Single(l => l.Identifier.Code == "ru");
        var changed = 0;
        items.TextsChanged += () => changed++;
        if (LocalizationSettings.SelectedLocale != english)
        {
            LocalizationSettings.SelectedLocale = english;
            yield return Until(() => changed > 0, 30f, "english");
        }
        var before = items.All.Select(i => i.Name).ToList();
        Assert.AreEqual(7, before.Count);
        Assert.IsTrue(before.All(n => n.Length > 0));
        var count = changed;
        LocalizationSettings.SelectedLocale = russian;
        yield return Until(() => changed > count, 30f, "russian");
        var after = items.All.Select(i => i.Name).ToList();
        Assert.IsTrue(after.All(n => n.Length > 0));
        CollectionAssert.AreNotEqual(before, after);
        Debug.Log("items: " + string.Join(", ", after));
        LocalizationSettings.SelectedLocale = english;
        yield return null;
    }
}
