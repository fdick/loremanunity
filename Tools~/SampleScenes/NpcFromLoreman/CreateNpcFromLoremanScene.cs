using Loreman.Dialogues.Samples.NpcFromLoremanExample;
using Loreman.Npc;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Makes the scene of the NPC From Loreman sample. Run: -executeMethod CreateNpcFromLoremanScene.Create (see ../README.md).
public static class CreateNpcFromLoremanScene
{
    private const string Path = "Assets/SamplesSrc/NpcFromLoreman/NpcFromLoreman.unity";

    // the ids of the NPCs and markers of NpcGuard.lorebuild (the "NPC Basics" project of Loreman)
    private const string Guard = "0197a000-0000-7000-8000-000000000401";
    private const string GateGuard = "0197a000-0000-7000-8000-000000000402";
    private const string Beggar = "0197a000-0000-7000-8000-000000000404";
    private const string Gate = "0197a000-0000-7000-8000-000000000101";
    private const string Forge = "0197a000-0000-7000-8000-000000000102";
    private const string Bed = "0197a000-0000-7000-8000-000000000103";

    // the URP materials that ship with the sample (copied with it, so the scene refers to them by the ids in their .meta; no URP is needed to make the scene)
    private static Material Mat(string name) =>
        AssetDatabase.LoadAssetAtPath<Material>("Assets/SamplesSrc/NpcFromLoreman/Materials/" + name + ".mat") is Material material && material != null
            ? material : throw new System.IO.FileNotFoundException("no material " + name);

    private static GameObject Primitive(PrimitiveType type, string name, Vector3 position, Vector3 scale)
    {
        var made = GameObject.CreatePrimitive(type);
        made.name = name;
        made.GetComponent<Renderer>().sharedMaterial = Mat(name);
        made.transform.position = position;
        made.transform.localScale = scale;
        Object.DestroyImmediate(made.GetComponent<Collider>());
        return made;
    }

    private static Renderer Place(string name, string marker, Vector3 position)
    {
        var made = Primitive(PrimitiveType.Cylinder, name, position, new Vector3(1.2f, 0.05f, 1.2f));
        var component = made.AddComponent<NpcMarker>();
        var fields = new SerializedObject(component);
        fields.FindProperty("marker").FindPropertyRelative("id").stringValue = marker;
        fields.ApplyModifiedProperties();
        return made.GetComponent<Renderer>();
    }

    private static NpcBrain Npc(PrimitiveType shape, string name, string npc, Vector3 position, bool body)
    {
        var made = Primitive(shape, name, position, shape == PrimitiveType.Capsule ? new Vector3(0.8f, 0.8f, 0.8f) : Vector3.one);
        if (body) made.AddComponent<TransformMovement>();
        var brain = made.AddComponent<NpcBrain>(); // it makes its instance id, which stays in the scene
        var fields = new SerializedObject(brain);
        fields.FindProperty("npc").FindPropertyRelative("id").stringValue = npc;
        fields.ApplyModifiedProperties();
        return brain;
    }

    public static void Create()
    {
        var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
        var camera = Camera.main.transform;
        camera.position = new Vector3(0, 15, -9);
        camera.rotation = Quaternion.Euler(60, 0, 0);

        var floor = Primitive(PrimitiveType.Plane, "Floor", Vector3.zero, new Vector3(2, 1, 2));
        var places = new[]
        {
            Place("Gate", Gate, new Vector3(6, 0.5f, 0)),
            Place("Forge", Forge, new Vector3(6, 0.5f, 8)),
            Place("Bed", Bed, new Vector3(-6, 0.5f, 8)),
        };
        var npcs = new[]
        {
            Npc(PrimitiveType.Cube, "Guard", Guard, new Vector3(-6, 0.5f, 0), true),
            Npc(PrimitiveType.Cube, "Gate Guard", GateGuard, new Vector3(-3, 0.5f, 4), true),
            Npc(PrimitiveType.Capsule, "Beggar", Beggar, new Vector3(0, 0.8f, -3), false),
        };

        var demo = new GameObject("NPC From Loreman").AddComponent<NpcFromLoremanDemo>();
        var fieldsOfDemo = new SerializedObject(demo);
        fieldsOfDemo.FindProperty("floor").objectReferenceValue = floor.GetComponent<Renderer>();
        var list = fieldsOfDemo.FindProperty("npcs");
        list.arraySize = npcs.Length;
        for (var i = 0; i < npcs.Length; i++) list.GetArrayElementAtIndex(i).objectReferenceValue = npcs[i];
        var spots = fieldsOfDemo.FindProperty("places");
        spots.arraySize = places.Length;
        for (var i = 0; i < places.Length; i++) spots.GetArrayElementAtIndex(i).objectReferenceValue = places[i];
        fieldsOfDemo.ApplyModifiedProperties();
        EditorSceneManager.SaveScene(scene, Path);
    }
}
