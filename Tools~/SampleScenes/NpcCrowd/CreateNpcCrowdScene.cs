using Loreman.Dialogues.Samples.NpcCrowdExample;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Makes the scene of the NPC Crowd sample. Run: -executeMethod CreateNpcCrowdScene.Create (see ../README.md).
public static class CreateNpcCrowdScene
{
    private const string Path = "Assets/SamplesSrc/NpcCrowd/NpcCrowd.unity";

    private static Transform Primitive(PrimitiveType type, string name, Vector3 position, Vector3 scale)
    {
        var made = GameObject.CreatePrimitive(type);
        made.name = name;
        made.transform.position = position;
        made.transform.localScale = scale;
        Object.DestroyImmediate(made.GetComponent<Collider>());
        return made.transform;
    }

    public static void Create()
    {
        var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
        var camera = Camera.main;
        camera.transform.position = new Vector3(0, 100, 0);
        camera.transform.rotation = Quaternion.Euler(90, 0, 0);
        camera.orthographic = true;
        camera.orthographicSize = 55;
        camera.farClipPlane = 300;

        var floor = Primitive(PrimitiveType.Plane, "Floor", Vector3.zero, new Vector3(21, 1, 21));
        var player = Primitive(PrimitiveType.Cube, "Player", new Vector3(0, 1, 0), new Vector3(2, 2, 2));

        var demo = new GameObject("NPC Crowd").AddComponent<NpcCrowdDemo>();
        var fields = new SerializedObject(demo);
        fields.FindProperty("player").objectReferenceValue = player;
        fields.FindProperty("floor").objectReferenceValue = floor;
        fields.FindProperty("view").objectReferenceValue = camera;
        fields.ApplyModifiedProperties();
        EditorSceneManager.SaveScene(scene, Path);
    }
}
