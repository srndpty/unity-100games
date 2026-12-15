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
    /// <summary>
    /// ビルドの前に、シーンの参照・設定・操縦役の完走・目標の達成可能性・保存往復を確かめる。
    /// </summary>
    public sealed class VoxelBuildCheck : IPreprocessBuildWithReport
    {
        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report)
        {
            var enabled = EditorBuildSettings.scenes.Where(scene => scene.enabled).ToArray();
            if (enabled.Length != 1 || enabled[0].path != VoxelSceneBuilder.ScenePath)
            {
                throw new BuildFailedException("Chunkfield のシーンだけをビルド対象に設定してください。");
            }

            var scene = SceneManager.GetSceneByPath(VoxelSceneBuilder.ScenePath);
            var opened = !scene.isLoaded;
            if (opened)
            {
                scene = EditorSceneManager.OpenScene(VoxelSceneBuilder.ScenePath, OpenSceneMode.Additive);
            }

            try
            {
                var games = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<VoxelGame>(true)).ToArray();
                if (games.Length != 1)
                {
                    throw new BuildFailedException("Chunkfield の進行役をシーンに 1 つ置いてください。");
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

        /// <summary>設定の規則で操縦役が通しを完走でき、目標が達成可能で、保存往復が同世界でなければ例外にする。</summary>
        internal static void Check(VoxelSettings settings)
        {
            try
            {
                settings.Validate();
            }
            catch (Exception invalid) when (invalid is ArgumentException or InvalidOperationException)
            {
                throw new BuildFailedException("設定が不正です：" + invalid.Message);
            }

            var flow = new VoxelFlow(settings.Rules, settings.Flow, new MemorySaveStore(), settings.FirstSeed);
            flow.Start(0);
            var pilot = new Pilot(flow);
            if (!pilot.RunToEnd())
            {
                throw new BuildFailedException(
                    "操縦役が通しを完走できません：" + string.Join(" / ", pilot.Failures));
            }

            var problems = Playability.CheckSeeds(settings.FirstSeed, 10);
            if (problems.Count > 0)
            {
                throw new BuildFailedException("目標が達成できません：" + string.Join(" / ", problems));
            }

            var text = SaveCodec.Encode(flow.Run, settings.Rules);
            if (!SaveCodec.TryDecode(text, settings.Rules, out var restored, out var error) ||
                restored.WorldHash() != flow.Run.WorldHash())
            {
                throw new BuildFailedException("保存往復で同じ世界に戻りません：" + error);
            }
        }
    }
}
