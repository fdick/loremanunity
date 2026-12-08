using Loreman.Dialogues.Samples.NpcTalkExample;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Makes the scene of the NPC Talk sample. Run: -executeMethod CreateNpcTalkScene.Create (see ../README.md).
public static class CreateNpcTalkScene
{
    private const string Path = "Assets/SamplesSrc/NpcTalk/NpcTalk.unity";

    // the URP materials that ship with the sample (copied with it, so the scene refers to them by the ids in their .meta; no URP is needed to make the scene)
    private static Material Mat(string name) =>
        AssetDatabase.LoadAssetAtPath<Material>("Assets/SamplesSrc/NpcTalk/Materials/" + name + ".mat") is Material material && material != null
            ? material : throw new System.IO.FileNotFoundException("no material " + name);

    private static Transform Primitive(PrimitiveType type, string name, Vector3 position, Vector3 scale)
    {
        var made = GameObject.CreatePrimitive(type);
        made.name = name;
        made.GetComponent<Renderer>().sharedMaterial = Mat(name);
        made.transform.position = position;
        made.transform.localScale = scale;
        Object.DestroyImmediate(made.GetComponent<Collider>());
        return made.transform;
    }

    public static void Create()
    {
        var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
        var camera = Camera.main.transform;
        camera.position = new Vector3(0, 12, -9);
        camera.rotation = Quaternion.Euler(55, 0, 0);

        var floor = Primitive(PrimitiveType.Plane, "Floor", Vector3.zero, new Vector3(2, 1, 2));
        var villager = Primitive(PrimitiveType.Cube, "Villager", new Vector3(0, 0.5f, 2), Vector3.one);
        var player = Primitive(PrimitiveType.Cube, "Player", new Vector3(0, 0.4f, -4), new Vector3(0.8f, 0.8f, 0.8f));
        var pointA = Primitive(PrimitiveType.Cylinder, "Point A", new Vector3(-6, 0.5f, 2), new Vector3(1, 0.05f, 1));
        var pointB = Primitive(PrimitiveType.Cylinder, "Point B", new Vector3(6, 0.5f, 2), new Vector3(1, 0.05f, 1));

        var demo = new GameObject("NPC Talk").AddComponent<NpcTalkDemo>();
        var fields = new SerializedObject(demo);
        fields.FindProperty("villager").objectReferenceValue = villager;
        fields.FindProperty("player").objectReferenceValue = player;
        fields.FindProperty("floor").objectReferenceValue = floor;
        fields.FindProperty("pointA").objectReferenceValue = pointA;
        fields.FindProperty("pointB").objectReferenceValue = pointB;
        fields.ApplyModifiedProperties();
        EditorSceneManager.SaveScene(scene, Path);
    }
}
