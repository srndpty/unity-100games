using System;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine.SceneManagement;

namespace Game.Unity.Editor
{
    public sealed class PlatformerBuildCheck : IPreprocessBuildWithReport, IProcessSceneWithReport
    {
        private const string ScenePath = "Assets/Scenes/WindTerrace.unity";

        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report)
        {
            var settings = AssetDatabase.LoadAssetAtPath<PlatformerSettings>(
                "Assets/Game/Unity/PlatformerSettings.asset");
            if (settings == null || !Array.Exists(EditorBuildSettings.scenes, scene => scene.enabled && scene.path == ScenePath))
            {
                throw new BuildFailedException("Wind Terrace のシーンを生成し、ビルド対象に設定してください。");
            }

            try
            {
                settings.Validate();
            }
            catch (ArgumentOutOfRangeException error)
            {
                throw new BuildFailedException(error);
            }
        }

        public void OnProcessScene(Scene scene, BuildReport report)
        {
            if (report == null || scene.path != ScenePath)
            {
                return;
            }

            ValidateScene(scene);
        }

        public static void ValidateScene(Scene scene)
        {
            PlatformerGame game = null;
            foreach (var root in scene.GetRootGameObjects())
            {
                foreach (var candidate in root.GetComponentsInChildren<PlatformerGame>())
                {
                    if (game != null)
                    {
                        throw new BuildFailedException("PlatformerGame が複数あります。");
                    }

                    game = candidate;
                }
            }

            if (game == null)
            {
                throw new BuildFailedException("PlatformerGame が接続されていません。");
            }

            try
            {
                game.ValidateScene();
            }
            catch (Exception error) when (error is InvalidOperationException or ArgumentOutOfRangeException)
            {
                throw new BuildFailedException(error);
            }
        }
    }
}
