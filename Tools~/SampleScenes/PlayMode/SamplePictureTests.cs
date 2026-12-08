using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

// Plays every sample scene that was copied into Assets/SamplesSrc for a few seconds, checks that no renderer has a material the pipeline cannot draw, and (with a graphics
// device) saves a picture to <scratch>/sample-pictures and looks for magenta in it. Run it in a URP project (the materials as they are) and in a Built-in one (the stand-ins).
public class SamplePictureTests
{
    private static readonly string[] Samples =
    {
        "BasicDialogue", "PreloadAndResume", "CanvasDialogue", "UiToolkitDialogue", "TimelineDialogue", "Inventory", "Quests", "NpcBasics", "NpcFromLoreman", "NpcTalk", "NpcCrowd",
    };

    [UnityTest]
    public IEnumerator The_sample_draws_with_the_pipeline_of_the_project([ValueSource(nameof(Samples))] string sample)
    {
        var path = "Assets/SamplesSrc/" + sample + "/" + sample + ".unity";
        if (!File.Exists(path)) Assert.Ignore(sample + " is not in this project");
        yield return EditorSceneManager.LoadSceneAsyncInPlayMode(path, new LoadSceneParameters(LoadSceneMode.Single));
        yield return new WaitForSeconds(3f);

        var pipeline = GraphicsSettings.currentRenderPipeline;
        foreach (var renderer in Object.FindObjectsByType<Renderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            var material = renderer.sharedMaterial;
            Assert.IsNotNull(material, renderer.name + " has no material");
            Assert.IsTrue(material.shader.isSupported && material.shader.name != "Hidden/InternalErrorShader", renderer.name + ": " + material.shader.name);
            Assert.AreEqual(pipeline != null, material.shader.name.StartsWith("Universal Render Pipeline/") || material.shader.name.StartsWith("HDRP/"), renderer.name + ": " + material.shader.name);
            // a stand-in made from a material whose shader is missing would be black
            if (material.HasProperty("_Color") || material.HasProperty("_BaseColor")) Assert.Greater(material.color.maxColorComponent, 0.1f, renderer.name + " is black");
        }

        if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) yield break;
        var camera = Camera.main;
        var target = new RenderTexture(1280, 720, 24);
        camera.targetTexture = target;
        // the crowd is drawn in LateUpdate for the cameras of that frame: draw it again right before rendering by hand
        foreach (var behaviour in Object.FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None).Where(b => b.GetType().Name == "NpcCrowdDemo"))
        {
            foreach (var material in (Material[])behaviour.GetType().GetField("_materials", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(behaviour))
                Assert.Greater(material.color.maxColorComponent, 0.1f, "the crowd's " + material.name + " is black");
            behaviour.GetType().GetMethod("Draw", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(behaviour, null);
        }
        camera.Render();
        RenderTexture.active = target;
        var picture = new Texture2D(1280, 720, TextureFormat.RGB24, false);
        picture.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
        picture.Apply();
        camera.targetTexture = null;
        RenderTexture.active = null;
        var folder = Path.Combine(Application.dataPath, "..", "sample-pictures");
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, sample + ".png"), picture.EncodeToPNG());
        var magenta = picture.GetPixels32().Count(c => c.r > 200 && c.g < 60 && c.b > 200);
        Assert.AreEqual(0, magenta, "magenta pixels in the picture of " + sample);
    }
}
