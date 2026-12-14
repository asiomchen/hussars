#nullable enable
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Hussars.EditorTools
{
    /// <summary>
    /// Plays the skirmish inside the editor. Menu: Hussars/Play skirmish. Headless on Windows (shots to HUSSARS_SKIRMISH_OUT):
    /// <c>Unity.exe -batchmode -projectPath unity -executeMethod Hussars.EditorTools.SkirmishRun.Batch -logFile skirmish.log</c>
    /// (no -nographics: the screenshots need the GPU).
    /// </summary>
    [InitializeOnLoad]
    public static class SkirmishRun
    {
        public const string ScenePath = "Assets/Hussars/Scenes/Skirmish.unity";

        static SkirmishRun()
        {
            // in batch mode the player quitting only leaves play mode; end the editor process with it
            EditorApplication.playModeStateChanged += state =>
            {
                if (Application.isBatchMode && state == PlayModeStateChange.EnteredEditMode) EditorApplication.Exit(0);
            };
        }

        [MenuItem("Hussars/Play skirmish")]
        public static void Play()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            new GameObject("Skirmish").AddComponent<Hussars.Game.SkirmishGame>();
            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorApplication.EnterPlaymode();
        }

        public static void Batch() => Play();
    }
}
