using UnityEngine;

namespace Loreman.Dialogues.Samples.QuestsExample
{
    /// <summary>
    /// The things of the scene have URP materials. With another render pipeline they are replaced at the start by ones of the colours below (see <see cref="SampleMaterials"/>).
    /// </summary>
    public sealed class QuestScenePainter : MonoBehaviour
    {
        [SerializeField] private Renderer[] paintedRenderers;
        [SerializeField] private Color[] paintColors;

        private void Awake()
        {
            for (var i = 0; i < paintedRenderers.Length && i < paintColors.Length; i++) SampleMaterials.Fit(paintedRenderers[i], paintColors[i]);
        }
    }
}
