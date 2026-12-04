using UnityEngine;
using UnityEngine.Rendering;

namespace Loreman.Dialogues.Samples.QuestsExample
{
    /// <summary>
    /// Colours the things of the scene at the start. Primitives come with the Built-in pipeline's material, which renders magenta in a URP or HDRP project, so
    /// they are painted with the material of the pipeline that is in use.
    /// </summary>
    public sealed class QuestScenePainter : MonoBehaviour
    {
        [SerializeField] private Renderer[] paintedRenderers;
        [SerializeField] private Color[] paintColors;

        private void Awake()
        {
            for (var i = 0; i < paintedRenderers.Length && i < paintColors.Length; i++)
            {
                var painted = paintedRenderers[i];
                if (painted == null) continue;
                var pipeline = GraphicsSettings.currentRenderPipeline;
                var source = pipeline != null && pipeline.defaultMaterial != null ? pipeline.defaultMaterial : painted.sharedMaterial;
                if (source == null) continue;
                painted.sharedMaterial = new Material(source) { color = paintColors[i] };
            }
        }
    }
}
