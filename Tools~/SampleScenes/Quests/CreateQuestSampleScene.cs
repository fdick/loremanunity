using System;
using System.Collections.Generic;
using Loreman.Dialogues.Samples.QuestsExample;
using Loreman.Quests;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>Host-only generator of the scene of the Quests sample (run with -executeMethod CreateQuestSampleScene.Create).</summary>
public static class CreateQuestSampleScene
{
    private const string Folder = "Assets/SamplesSrc/Quests";

    private static Guid Id(int chain, int quest) => new Guid("7c1f0d52-9a3e-4c8b-9b51-2f6d4a8e" + chain + quest.ToString("D3"));

    private static readonly List<Renderer> Painted = new List<Renderer>();
    private static readonly List<Color> Colors = new List<Color>();
    private static QuestSystemComponent _quests;

    public static void Create()
    {
        Painted.Clear();
        Colors.Clear();
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        Guid main = Id(1, 0), meet = Id(1, 1), market = Id(1, 2), well = Id(1, 3), gate = Id(1, 4), cat = Id(1, 5);
        Guid courier = Id(2, 0), deliver = Id(2, 1), pay = Id(2, 2), apologise = Id(2, 3);

        var cameraObject = new GameObject("Main Camera") { tag = "MainCamera" };
        var camera = cameraObject.AddComponent<Camera>();
        cameraObject.AddComponent<AudioListener>();
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(0.09f, 0.1f, 0.13f);
        camera.fieldOfView = 50f;
        cameraObject.transform.position = new Vector3(-3.9f, 19.5f, -14.5f);
        cameraObject.transform.rotation = Quaternion.LookRotation(new Vector3(0f, -19.5f, 14.4f));

        var light = new GameObject("Light").AddComponent<Light>();
        light.type = LightType.Directional;
        light.transform.rotation = Quaternion.Euler(55f, -25f, 0f);

        Shape("Ground", PrimitiveType.Cube, null, new Vector3(0f, -0.15f, 0f), new Vector3(18f, 0.2f, 13f), new Color(0.24f, 0.32f, 0.25f));

        var questsObject = new GameObject("Quests");
        _quests = questsObject.AddComponent<QuestSystemComponent>();
        var so = new SerializedObject(_quests);
        so.FindProperty("saveKey").stringValue = "Loreman.Sample.Quests";
        var start = so.FindProperty("startOnReady");
        start.arraySize = 1;
        start.GetArrayElementAtIndex(0).FindPropertyRelative("id").stringValue = main.ToString("D");
        so.ApplyModifiedPropertiesWithoutUndo();

        var postOffice = Place("Post Office", new Vector3(-6f, 0f, -4f), 2.4f, new Color(0.55f, 0.45f, 0.3f));
        Shape("House", PrimitiveType.Cube, postOffice, new Vector3(-1.8f, 0.7f, 0f), new Vector3(1.3f, 1.4f, 1.8f), new Color(0.75f, 0.35f, 0.25f));
        var guard = Place("Guard", new Vector3(-6f, 0f, 3.5f), 2.4f, new Color(0.35f, 0.42f, 0.55f));
        Shape("Body", PrimitiveType.Capsule, guard, new Vector3(-1.4f, 0.8f, 0.3f), new Vector3(0.7f, 0.8f, 0.7f), new Color(0.3f, 0.45f, 0.85f));
        var stall = Place("Market", new Vector3(-0.5f, 0f, 4f), 2.4f, new Color(0.5f, 0.4f, 0.5f));
        Shape("Stall", PrimitiveType.Cube, stall, new Vector3(0f, 0.5f, 1.6f), new Vector3(2.2f, 1f, 0.8f), new Color(0.8f, 0.55f, 0.8f));
        var catPlace = Place("Cat", new Vector3(1.5f, 0f, 0f), 3.4f, new Color(0.5f, 0.46f, 0.34f));
        Shape("Cat Body", PrimitiveType.Sphere, catPlace, new Vector3(-0.4f, 0.35f, -1.2f), new Vector3(0.7f, 0.6f, 0.9f), new Color(0.95f, 0.65f, 0.25f));
        Shape("Cat Head", PrimitiveType.Sphere, catPlace, new Vector3(-0.4f, 0.75f, -0.8f), new Vector3(0.45f, 0.45f, 0.45f), new Color(0.95f, 0.65f, 0.25f));
        var wellPlace = Place("Well", new Vector3(6f, 0f, 3.5f), 2.4f, new Color(0.35f, 0.4f, 0.42f));
        Shape("Stones", PrimitiveType.Cylinder, wellPlace, new Vector3(1.4f, 0.4f, 0.3f), new Vector3(1.1f, 0.4f, 1.1f), new Color(0.65f, 0.65f, 0.7f));
        var gatePlace = Place("Gate", new Vector3(6f, 0f, -4f), 2.4f, new Color(0.42f, 0.36f, 0.28f));
        Shape("Left Post", PrimitiveType.Cube, gatePlace, new Vector3(1.7f, 1.1f, 1.5f), new Vector3(0.6f, 2.2f, 0.6f), new Color(0.55f, 0.55f, 0.6f));
        Shape("Right Post", PrimitiveType.Cube, gatePlace, new Vector3(1.7f, 1.1f, -1.5f), new Vector3(0.6f, 2.2f, 0.6f), new Color(0.55f, 0.55f, 0.6f));
        var door = Shape("Door", PrimitiveType.Cube, gatePlace, new Vector3(1.7f, 0.9f, 0f), new Vector3(0.3f, 1.8f, 2.4f), new Color(0.5f, 0.3f, 0.15f));

        // zones: what happens when the walker comes
        Zone(postOffice, QuestCommand.StartChain(courier));
        Zone(postOffice, QuestCommand.Complete(pay));
        Zone(postOffice, QuestCommand.Complete(apologise));
        Zone(guard, QuestCommand.Complete(meet));
        Zone(stall, QuestCommand.Complete(market));
        Zone(catPlace, QuestCommand.StartQuest(cat));
        Zone(wellPlace, QuestCommand.Complete(well));
        Zone(gatePlace, QuestCommand.Complete(gate));

        // interactions and the timer
        var feed = Trigger<QuestInteractTrigger>(catPlace, QuestCommand.Complete(cat));
        feed.RequireRange = true;
        feed.Filter.RequiredTag = "Player";
        var letter = new GameObject("Letter");
        letter.transform.SetParent(questsObject.transform);
        var hand = Trigger<QuestInteractTrigger>(letter, QuestCommand.Complete(deliver));
        var timer = Trigger<QuestTimerTrigger>(letter, QuestCommand.Fail(deliver));
        timer.Seconds = 12f;

        // the scene follows the quests
        var watchers = new GameObject("Watchers");
        var doorWatcher = Watcher(watchers, "Gate Door", new QuestReference(gate));
        UnityEventTools.AddBoolPersistentListener(doorWatcher.OnCompleted, door.SetActive, false);
        UnityEventTools.AddBoolPersistentListener(doorWatcher.OnActive, door.SetActive, true);
        UnityEventTools.AddBoolPersistentListener(doorWatcher.OnInactive, door.SetActive, true);
        Marker(watchers, guard, meet);
        Marker(watchers, stall, market);
        Marker(watchers, catPlace, cat);
        Marker(watchers, wellPlace, well);
        Marker(watchers, gatePlace, gate);
        Marker(watchers, postOffice, pay);
        Marker(watchers, postOffice, apologise);

        var walkerObject = Shape("Walker", PrimitiveType.Capsule, null, new Vector3(-6f, 0.7f, -4f), new Vector3(0.8f, 0.7f, 0.8f), new Color(0.95f, 0.95f, 0.95f));
        walkerObject.tag = "Player";
        walkerObject.AddComponent<CapsuleCollider>();
        var body = walkerObject.AddComponent<Rigidbody>();
        body.isKinematic = true;
        body.useGravity = false;
        var walker = walkerObject.AddComponent<QuestWalker>();
        var walk = new SerializedObject(walker);
        walk.FindProperty("quests").objectReferenceValue = _quests;
        References(walk.FindProperty("route"), postOffice.transform, guard.transform, stall.transform, catPlace.transform, wellPlace.transform, gatePlace.transform);
        walk.ApplyModifiedPropertiesWithoutUndo();

        var panel = new GameObject("Quest Log").AddComponent<QuestLogPanel>();
        var p = new SerializedObject(panel);
        p.FindProperty("quests").objectReferenceValue = _quests;
        p.FindProperty("walker").objectReferenceValue = walker;
        var chains = p.FindProperty("chains");
        chains.arraySize = 2;
        chains.GetArrayElementAtIndex(0).FindPropertyRelative("id").stringValue = main.ToString("D");
        chains.GetArrayElementAtIndex(1).FindPropertyRelative("id").stringValue = courier.ToString("D");
        p.FindProperty("mainStory").FindPropertyRelative("id").stringValue = main.ToString("D");
        p.FindProperty("deliverLetter").objectReferenceValue = hand;
        p.FindProperty("feedCat").objectReferenceValue = feed;
        p.FindProperty("letterTimer").objectReferenceValue = timer;
        p.FindProperty("view").objectReferenceValue = camera;
        References(p.FindProperty("places"), postOffice.transform, guard.transform, stall.transform, catPlace.transform, wellPlace.transform, gatePlace.transform);
        var names = new[] { "Post office", "Guard", "Market", "Cat", "Well", "Gate" };
        var list = p.FindProperty("placeNames");
        list.arraySize = names.Length;
        for (var i = 0; i < names.Length; i++) list.GetArrayElementAtIndex(i).stringValue = names[i];
        p.ApplyModifiedPropertiesWithoutUndo();

        var painter = new GameObject("Painter").AddComponent<QuestScenePainter>();
        var paint = new SerializedObject(painter);
        var renderers = paint.FindProperty("paintedRenderers");
        var colors = paint.FindProperty("paintColors");
        renderers.arraySize = colors.arraySize = Painted.Count;
        for (var i = 0; i < Painted.Count; i++)
        {
            renderers.GetArrayElementAtIndex(i).objectReferenceValue = Painted[i];
            colors.GetArrayElementAtIndex(i).colorValue = Colors[i];
        }
        paint.ApplyModifiedPropertiesWithoutUndo();

        if (!EditorSceneManager.SaveScene(scene, Folder + "/Quests.unity")) throw new Exception("the scene was not saved");
        AssetDatabase.SaveAssets();
        Debug.Log("Quest sample scene created.");
    }

    private static void References(SerializedProperty list, params Object[] values)
    {
        list.arraySize = values.Length;
        for (var i = 0; i < values.Length; i++) list.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
    }

    private static GameObject Shape(string name, PrimitiveType type, GameObject parent, Vector3 position, Vector3 scale, Color color)
    {
        var shape = GameObject.CreatePrimitive(type);
        shape.name = name;
        Object.DestroyImmediate(shape.GetComponent<Collider>());
        if (parent != null) shape.transform.SetParent(parent.transform);
        shape.transform.localPosition = position;
        shape.transform.localScale = scale;
        var renderer = shape.GetComponent<Renderer>();
        renderer.sharedMaterial = MaterialOf(name, parent);
        Painted.Add(renderer);
        Colors.Add(color); // the same colour as the material, for a project without URP (QuestScenePainter)
        return shape;
    }

    // the URP materials that ship with the sample (copied with it, so the scene refers to them by the ids in their .meta; no URP is needed to make the scene)
    private static Material MaterialOf(string shape, GameObject parent)
    {
        var name = shape == "Pad" ? parent.name + " Pad"
            : shape == "Body" ? "Guard"
            : shape == "Cat Body" || shape == "Cat Head" ? "Cat"
            : shape == "Left Post" || shape == "Right Post" ? "Gate Post"
            : shape;
        var material = AssetDatabase.LoadAssetAtPath<Material>(Folder + "/Materials/" + name + ".mat");
        return material != null ? material : throw new Exception("no material " + name);
    }

    private static GameObject Place(string name, Vector3 position, float size, Color color)
    {
        var place = new GameObject(name);
        place.transform.position = position;
        var zone = place.AddComponent<BoxCollider>();
        zone.isTrigger = true;
        zone.center = new Vector3(0f, 1f, 0f);
        zone.size = new Vector3(size, 2f, size);
        Shape("Pad", PrimitiveType.Cylinder, place, new Vector3(0f, 0f, 0f), new Vector3(size * 0.8f, 0.03f, size * 0.8f), color);
        return place;
    }

    private static T Trigger<T>(GameObject on, QuestCommand command) where T : QuestTrigger
    {
        var trigger = on.AddComponent<T>();
        var so = new SerializedObject(trigger);
        so.FindProperty("questSystem").objectReferenceValue = _quests;
        so.ApplyModifiedPropertiesWithoutUndo();
        trigger.Command = command;
        return trigger;
    }

    private static void Zone(GameObject place, QuestCommand command) => Trigger<QuestZoneTrigger>(place, command).Filter.RequiredTag = "Player";

    private static QuestStateListener Watcher(GameObject parent, string name, QuestReference quest)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent.transform);
        var listener = go.AddComponent<QuestStateListener>();
        var so = new SerializedObject(listener);
        so.FindProperty("questSystem").objectReferenceValue = _quests;
        so.ApplyModifiedPropertiesWithoutUndo();
        listener.Quest = quest;
        return listener;
    }

    /// <summary>A yellow ball over a place while its quest is active.</summary>
    private static void Marker(GameObject watchers, GameObject place, Guid quest)
    {
        var marker = Shape("Marker", PrimitiveType.Sphere, place, new Vector3(0f, 2.6f, 0f), new Vector3(0.5f, 0.5f, 0.5f), new Color(1f, 0.85f, 0.2f));
        marker.SetActive(false);
        var listener = Watcher(watchers, place.name + " Marker", new QuestReference(quest));
        UnityEventTools.AddBoolPersistentListener(listener.OnActive, marker.SetActive, true);
        UnityEventTools.AddBoolPersistentListener(listener.OnCompleted, marker.SetActive, false);
        UnityEventTools.AddBoolPersistentListener(listener.OnFailed, marker.SetActive, false);
        UnityEventTools.AddBoolPersistentListener(listener.OnInactive, marker.SetActive, false);
    }
}
