using System;
using System.Collections;
using System.Linq;
using Loreman.Dialogues.Samples.NpcFromLoremanExample;
using Loreman.Npc;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

// Plays the scene of the NPC From Loreman sample (see ../README.md): the NPCs of the build are loaded through Addressables, spawned by their NPC Brain components, ticked by the runner
// that the world makes by itself, and walk between the NPC Markers of the scene.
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
}
