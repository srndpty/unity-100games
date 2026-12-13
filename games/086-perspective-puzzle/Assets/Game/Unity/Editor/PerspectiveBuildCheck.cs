using System;
using System.Linq;
using Game.App;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;

namespace Game.Unity.Editor
{
    /// <summary>ビルドの前に、シーンの参照・Prefab と定義の一致・設定アセットの規則で全区画を完走できるかを確かめる。</summary>
    public sealed class PerspectiveBuildCheck : IPreprocessBuildWithReport
    {
        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report)
        {
            var enabled = EditorBuildSettings.scenes.Where(scene => scene.enabled).ToArray();
            if (enabled.Length != 1 || enabled[0].path != PerspectiveSceneBuilder.ScenePath)
            {
                throw new BuildFailedException("Scale Atelier のシーンだけをビルド対象に設定してください。");
            }

            var scene = SceneManager.GetSceneByPath(PerspectiveSceneBuilder.ScenePath);
            var opened = !scene.isLoaded;
            if (opened)
            {
                scene = EditorSceneManager.OpenScene(PerspectiveSceneBuilder.ScenePath, OpenSceneMode.Additive);
            }

            try
            {
                var games = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<PerspectiveGame>(true)).ToArray();
                if (games.Length != 1)
                {
                    throw new BuildFailedException("Scale Atelier の進行役をシーンに 1 つ置いてください。");
                }

                games[0].ValidateConfiguration();
                Check(games[0].Settings);
            }
            catch (InvalidOperationException error)
            {
                throw new BuildFailedException(error.Message);
            }
            finally
            {
                if (opened)
                {
                    EditorSceneManager.CloseScene(scene, true);
                }
            }
        }

        /// <summary>設定アセットの規則で、操縦役が全区画を完走できなければ例外にする。</summary>
        internal static void Check(PerspectiveSettings settings)
        {
            settings.Validate();
            var problems = Playability.Check(settings.Rules);
            if (problems.Count > 0)
            {
                throw new BuildFailedException("設定の規則では全区画を完走できません：" + string.Join(" / ", problems));
            }
        }
    }
}
