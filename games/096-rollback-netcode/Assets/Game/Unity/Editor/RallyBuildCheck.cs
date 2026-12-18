using System;
using System.Linq;
using Game.App;
using SaveText;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;

namespace Game.Unity.Editor
{
    /// <summary>ビルドの前に、シーンの参照・設定・操縦役の完走・保存往復を確かめる。</summary>
    public sealed class RallyBuildCheck : IPreprocessBuildWithReport
    {
        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report)
        {
            var enabled = EditorBuildSettings.scenes.Where(scene => scene.enabled).ToArray();
            if (enabled.Length != 1 || enabled[0].path != RallySceneBuilder.ScenePath)
            {
                throw new BuildFailedException("Rally のシーンだけをビルド対象に設定してください。");
            }

            var scene = SceneManager.GetSceneByPath(RallySceneBuilder.ScenePath);
            var opened = !scene.isLoaded;
            if (opened)
            {
                scene = EditorSceneManager.OpenScene(RallySceneBuilder.ScenePath, OpenSceneMode.Additive);
            }

            try
            {
                var games = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<RallyGame>(true)).ToArray();
                if (games.Length != 1)
                {
                    throw new BuildFailedException("Rally の進行役をシーンに 1 つ置いてください。");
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

        internal static void Check(RallySettings settings)
        {
            try
            {
                settings.Validate();
            }
            catch (Exception invalid) when (invalid is ArgumentException or InvalidOperationException)
            {
                throw new BuildFailedException("設定が不正です：" + invalid.Message);
            }

            var failures = Playability.Check(settings.Rules);
            if (failures.Count > 0)
            {
                throw new BuildFailedException("軌道設定が不正です：" + string.Join(" / ", failures));
            }

            var store = new MemorySaveStore();
            var flow = new RallyFlow(settings.Rules, settings.Flow, store);
            flow.Start(0);
            var pilot = new Pilot(flow);
            pilot.RunToEnd();
            if (!pilot.Finish())
            {
                throw new BuildFailedException(
                    "操縦役が通しを完走できません：" + string.Join(" / ", pilot.Failures));
            }
        }
    }
}
