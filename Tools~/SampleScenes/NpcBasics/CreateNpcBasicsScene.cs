using Loreman.Dialogues.Samples.NpcBasicsExample;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Makes the scene of the NPC Basics sample. Run: -executeMethod CreateNpcBasicsScene.Create (see ../README.md).
public static class CreateNpcBasicsScene
{
    private const string Path = "Assets/SamplesSrc/NpcBasics/NpcBasics.unity";

    // the URP materials that ship with the sample (copied with it, so the scene refers to them by the ids in their .meta; no URP is needed to make the scene)
    private static Material Mat(string name) =>
        AssetDatabase.LoadAssetAtPath<Material>("Assets/SamplesSrc/NpcBasics/Materials/" + name + ".mat") is Material material && material != null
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
        var guard = Primitive(PrimitiveType.Cube, "Guard", new Vector3(-4, 0.5f, 3), Vector3.one);
        var pointA = Primitive(PrimitiveType.Cylinder, "Point A", new Vector3(5, 0.5f, 0), new Vector3(1, 0.05f, 1));
        var pointB = Primitive(PrimitiveType.Cylinder, "Point B", new Vector3(5, 0.5f, 6), new Vector3(1, 0.05f, 1));
        var alarm = Primitive(PrimitiveType.Cylinder, "Alarm Spot", new Vector3(-6, 0.5f, 0), new Vector3(1, 0.05f, 1));

        var demo = new GameObject("NPC Basics").AddComponent<NpcBasicsDemo>();
        var fields = new SerializedObject(demo);
        fields.FindProperty("npcBody").objectReferenceValue = guard;
        fields.FindProperty("floor").objectReferenceValue = floor;
        fields.FindProperty("pointA").objectReferenceValue = pointA;
        fields.FindProperty("pointB").objectReferenceValue = pointB;
        fields.FindProperty("alarmSpot").objectReferenceValue = alarm;
        fields.ApplyModifiedProperties();
        EditorSceneManager.SaveScene(scene, Path);
    }
}
