using System;
using System.Collections;
using System.Linq;
using Loreman.Dialogues.Editor;
using Loreman.Quests;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

/// <summary>The Quest Monitor before Play Mode, on the Quests sample with its imported catalog, opened from the menu and refreshing by itself.</summary>
public class SamplesVerifyEditTests
{
    private static Guid Id(int chain, int quest) => new Guid("7c1f0d52-9a3e-4c8b-9b51-2f6d4a8e" + chain + quest.ToString("D3"));

    private static IEnumerator Until(Func<bool> done, float seconds, Func<string> what)
    {
        var end = EditorApplication.timeSinceStartup + seconds;
        while (!done())
        {
            Assert.Less(EditorApplication.timeSinceStartup, end, "timed out: " + what());
            yield return null;
        }
    }

    private static void Press(Button button)
    {
        using (var press = NavigationSubmitEvent.GetPooled())
        {
            press.target = button;
            button.SendEvent(press);
        }
    }

    [UnityTest]
    public IEnumerator The_quest_monitor_lists_what_the_quest_sample_wires_and_follows_the_scene()
    {
        EditorSceneManager.OpenScene("Assets/SamplesSrc/Quests/Quests.unity", OpenSceneMode.Single);
        Assert.IsTrue(EditorApplication.ExecuteMenuItem("Tools/Loreman/Quest Monitor"));
        var window = Resources.FindObjectsOfTypeAll<QuestMonitorWindow>().Single();
        var selected = Selection.objects;
        try
        {
            var root = window.rootVisualElement;
            VisualElement Chain(Guid id) => root.Q("scene-chain-" + id.ToString("D"));
            VisualElement Quest(Guid id) => root.Q("scene-quest-" + id.ToString("D"));
            string[] Uses(VisualElement of) => of == null ? new string[0] : of.Query<Button>("use").ToList().Select(b => b.text).ToArray();
            string Summary() => root.Q<Label>("scene-summary")?.text ?? string.Empty;
            string Everything() => Summary() + "\n" + string.Join("\n", root.Query<Button>().ToList().Select(b => b.text));

            yield return Until(() => Chain(Id(1, 0)) != null, 30f, () => "the list of the scene: " + Everything());
            Debug.Log("scene list:\n" + Everything());
            Assert.AreEqual("The sealed gate", ((Foldout)Chain(Id(1, 0))).text);
            Assert.AreEqual("An urgent letter", ((Foldout)Chain(Id(2, 0))).text);
            StringAssert.StartsWith("8 of 8 quest(s) wired", Summary(), "every quest of the sample is wired");
            Assert.IsNull(root.Q("scene-problems-title"), "the sample has no problems");
            Assert.AreEqual("Meet the guard", Quest(Id(1, 1)).Q<Label>("name").text);
            var meet = Uses(Quest(Id(1, 1)));
            Assert.IsTrue(meet.Any(t => t.StartsWith("Guard   [QuestZoneTrigger]   completes on zone enter")), string.Join("\n", meet));
            Assert.IsTrue(meet.Any(t => t.Contains("[QuestStateListener]   listens")), string.Join("\n", meet));
            var chain = Uses(Chain(Id(1, 0)));
            Assert.IsTrue(chain.Any(t => t.StartsWith("Quests   [QuestSystemComponent]   starts chain when loaded")), string.Join("\n", chain));
            Assert.IsTrue(chain.Any(t => t.StartsWith("Quest Log   [QuestLogPanel]   field “Main Story”")), string.Join("\n", chain));
            var deliver = Uses(Quest(Id(2, 1)));
            Assert.IsTrue(deliver.Any(t => t.StartsWith("Quests/Letter   [QuestTimerTrigger]   fails after 12 s")), string.Join("\n", deliver));

            // a click on a row selects the object
            Selection.activeObject = null;
            Press(Quest(Id(1, 1)).Query<Button>("use").ToList().First(b => b.text.StartsWith("Guard   ")));
            yield return Until(() => Selection.activeGameObject != null, 5f, () => "the row selects");
            Assert.AreEqual("Guard", Selection.activeGameObject.name);

            // by itself: a new object, a reference changed in the inspector, undo, another scene
            Undo.IncrementCurrentGroup();
            var added = new GameObject("Added later");
            Undo.RegisterCreatedObjectUndo(added, "add");
            var trigger = Undo.AddComponent<QuestEventTrigger>(added);
            yield return Until(() => root.Q<Button>("problem-Empty") != null, 10f, () => "the new empty trigger is a problem: " + Everything());

            Undo.IncrementCurrentGroup();
            using (var serialized = new SerializedObject(trigger))
            {
                var command = serialized.FindProperty("command");
                command.FindPropertyRelative("action").intValue = (int)QuestAction.Complete;
                command.FindPropertyRelative("quest").FindPropertyRelative("id").stringValue = Id(1, 1).ToString("D");
                serialized.ApplyModifiedProperties();
            }
            yield return Until(() => Uses(Quest(Id(1, 1))).Any(t => t.StartsWith("Added later")), 10f, () => "a reference picked later is listed: " + Everything());
            Assert.IsNull(root.Q<Button>("problem-Empty"));

            Undo.PerformUndo();
            yield return Until(() => root.Q<Button>("problem-Empty") != null, 10f, () => "undone: " + Everything());

            Object.DestroyImmediate(added);
            yield return Until(() => root.Q<Button>("problem-Empty") == null, 10f, () => "deleted: " + Everything());

            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            yield return Until(() => Chain(Id(1, 0)) == null, 10f, () => "the new scene wires nothing: " + Everything());
            root.Q<Toggle>("show-unwired").value = true;
            yield return Until(() => Quest(Id(1, 1)) != null, 5f, () => "the quests nothing wires are listed: " + Everything());
            StringAssert.EndsWith("not wired in this scene", Quest(Id(1, 1)).Q<Label>("name").text);
            root.Q<Toggle>("show-unwired").value = false;
        }
        finally
        {
            Selection.objects = selected;
            window.Close();
        }
    }
}
