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
    public sealed class SandBuildCheck : IPreprocessBuildWithReport
    {
        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report)
        {
            var enabled = EditorBuildSettings.scenes.Where(scene => scene.enabled).ToArray();
            if (enabled.Length != 1 || enabled[0].path != SandSceneBuilder.ScenePath)
            {
                throw new BuildFailedException("Sandlab のシーンだけをビルド対象に設定してください。");
            }

            var scene = SceneManager.GetSceneByPath(SandSceneBuilder.ScenePath);
            var opened = !scene.isLoaded;
            if (opened)
            {
                scene = EditorSceneManager.OpenScene(SandSceneBuilder.ScenePath, OpenSceneMode.Additive);
            }

            try
            {
                var games = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<SandGame>(true)).ToArray();
                if (games.Length != 1)
                {
                    throw new BuildFailedException("Sandlab の進行役をシーンに 1 つ置いてください。");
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

        internal static void Check(SandSettings settings)
        {
            try
            {
                settings.Validate();
            }
            catch (Exception invalid) when (invalid is ArgumentException or InvalidOperationException)
            {
                throw new BuildFailedException("設定が不正です：" + invalid.Message);
            }

            var flow = new SandFlow(settings.Rules, settings.Flow, new MemorySaveStore(), settings.FirstSeed);
            flow.Start(0);
            var pilot = new Pilot(flow);
            pilot.RunToEnd();
            if (!pilot.Finish())
            {
                throw new BuildFailedException(
                    "操縦役が通しを完走できません：" + string.Join(" / ", pilot.Failures));
            }

            var failures = Playability.CheckSeeds(settings.FirstSeed, 10, settings.Rules);
            if (failures.Count > 0)
            {
                throw new BuildFailedException("目標が達成可能でないシードがあります：" + string.Join(" / ", failures));
            }

            var text = SaveCodec.Encode(flow.Run!, settings.Rules);
            if (!SaveCodec.TryDecode(text, settings.Rules, out var loaded, out var reason) ||
                loaded!.Hash() != flow.Run!.Hash())
            {
                throw new BuildFailedException("保存往復で世界が一致しません：" + reason);
            }
        }
    }
}
