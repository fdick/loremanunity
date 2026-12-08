using UnityEngine;
using UnityEngine.Rendering;

namespace Loreman.Dialogues.Samples.NpcFromLoremanExample
{
    /// <summary>
    /// The materials of the sample (the folder Materials) are made for URP. With another pipeline their shader cannot draw (magenta), so at the start each is replaced by the material
    /// of the pipeline in use, in the colour the caller gives (a material whose shader is missing cannot tell its own). URP is recognised by the name of its asset's type: the sample
    /// needs no URP package.
    /// </summary>
    internal static class SampleMaterials
    {
        /// <summary>The material itself in URP; otherwise a stand-in of this colour.</summary>
        public static Material Fit(Material made, Color color)
        {
            var pipeline = GraphicsSettings.currentRenderPipeline;
            if (made == null || (pipeline != null && pipeline.GetType().Name == "UniversalRenderPipelineAsset")) return made;

            var source = pipeline != null ? pipeline.defaultMaterial : null;
            if (source == null)
            {
                // the Built-in pipeline's material is the one a new primitive comes with (a build has it too)
                var probe = GameObject.CreatePrimitive(PrimitiveType.Cube);
                source = probe.GetComponent<Renderer>().sharedMaterial;
                probe.SetActive(false);
                Object.Destroy(probe);
            }
            return new Material(source) { name = made.name, color = color, enableInstancing = made.enableInstancing };
        }

        public static void Fit(Component painted, Color color)
        {
            if (painted != null && painted.TryGetComponent<Renderer>(out var r)) r.sharedMaterial = Fit(r.sharedMaterial, color);
        }
    }
}
