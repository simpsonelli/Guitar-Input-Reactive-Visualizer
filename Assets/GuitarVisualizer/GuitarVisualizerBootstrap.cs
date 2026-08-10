using UnityEngine;

namespace GuitarVisualizer
{
    /// <summary>
    /// Ensures SampleScene is immediately playable: creates the input + UI rig
    /// if the scene does not already contain one.
    /// </summary>
    public static class GuitarVisualizerBootstrap
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void EnsureRig()
        {
            if (Object.FindFirstObjectByType<GuitarInputController>() != null)
                return;

            var go = new GameObject("GuitarVisualizer");
            go.AddComponent<AudioSource>();
            go.AddComponent<GuitarInputController>();
            go.AddComponent<GuitarVisualizerUI>();
        }
    }
}
