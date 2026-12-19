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
    public sealed class ShrineBuildCheck : IPreprocessBuildWithReport
    {
        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report)
        {
            var enabled = EditorBuildSettings.scenes.Where(scene => scene.enabled).ToArray();
            if (enabled.Length != 1 || enabled[0].path != ShrineSceneBuilder.ScenePath)
            {
                throw new BuildFailedException("Shrine のシーンだけをビルド対象に設定してください。");
            }

            var scene = SceneManager.GetSceneByPath(ShrineSceneBuilder.ScenePath);
            var opened = !scene.isLoaded;
            if (opened)
            {
                scene = EditorSceneManager.OpenScene(ShrineSceneBuilder.ScenePath, OpenSceneMode.Additive);
            }

            try
            {
                var games = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<ShrineGame>(true)).ToArray();
                if (games.Length != 1)
                {
                    throw new BuildFailedException("Shrine の進行役をシーンに 1 つ置いてください。");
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

        internal static void Check(ShrineSettings settings)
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
                throw new BuildFailedException("攻略設定が不正です：" + string.Join(" / ", failures));
            }

            var store = new MemorySaveStore();
            var flow = new ShrineFlow(settings.Rules, settings.Flow, store);
            flow.Start(0);
            var pilot = new Pilot(flow);
            for (var i = 0; i < 600 && !pilot.Done; i++)
            {
                pilot.Step();
            }
            if (!pilot.Finish())
            {
                throw new BuildFailedException(
                    "操縦役が通しを完走できません：" + string.Join(" / ", pilot.Failures));
            }
        }
    }
}
