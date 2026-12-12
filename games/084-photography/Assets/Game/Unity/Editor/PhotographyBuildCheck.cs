using System;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Unity.Editor
{
    public sealed class PhotographyBuildCheck : IPreprocessBuildWithReport
    {
        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report)
        {
            if (Array.FindAll(EditorBuildSettings.scenes, scene => scene.enabled).Length != 1
                || !Array.Exists(EditorBuildSettings.scenes, scene => scene.enabled && scene.path == PhotographySceneBuilder.ScenePath))
            {
                throw new BuildFailedException("Alder Reserve のシーンをビルド対象に設定してください。");
            }

            var scene = SceneManager.GetSceneByPath(PhotographySceneBuilder.ScenePath);
            var opened = !scene.isLoaded;
            if (opened)
            {
                scene = EditorSceneManager.OpenScene(PhotographySceneBuilder.ScenePath, OpenSceneMode.Additive);
            }

            try
            {
                Validate(scene);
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

        private static void Validate(Scene scene)
        {
            PhotographyGame game = null;
            foreach (var root in scene.GetRootGameObjects())
            {
                foreach (var candidate in root.GetComponentsInChildren<PhotographyGame>())
                {
                    if (game)
                    {
                        throw new InvalidOperationException("撮影シーンのゲーム進行役が重複しています。");
                    }

                    game = candidate;
                }

                foreach (var renderer in root.GetComponentsInChildren<MeshRenderer>())
                {
                    var mesh = renderer.GetComponent<MeshFilter>();
                    var collider = renderer.GetComponent<MeshCollider>();
                    if (!mesh || !mesh.sharedMesh || !collider || !collider.enabled || collider.isTrigger
                        || collider.sharedMesh != mesh.sharedMesh || renderer.gameObject.layer != PhotographyGame.OccluderLayer)
                    {
                        throw new InvalidOperationException($"描画と撮影用コライダーが一致しません: {renderer.name}");
                    }
                }
            }

            if (!game)
            {
                throw new InvalidOperationException("撮影シーンのゲーム進行役がありません。");
            }

            game.ValidateSurveyViews();
        }
    }
}
