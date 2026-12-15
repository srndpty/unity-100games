using Game.Core;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UIElements;

namespace Game.Unity.Editor
{
    /// <summary>
    /// SANDLAB のシーンを作る。盤の Sprite は実行時（エディタではプレビュー）に
    /// 生成関数で作るテクスチャを指す。
    /// </summary>
    public static class SandSceneBuilder
    {
        private const string Root = "Assets/Game/Unity/";
        internal const string ScenePath = "Assets/Scenes/Sandlab.unity";
        internal const string SettingsPath = Root + "SandSettings.asset";

        [MenuItem("Game/Build Sandlab")]
        public static void Build()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var settings = Asset<SandSettings>(SettingsPath);
            settings.Validate();

            var board = new GameObject("Sand board").AddComponent<SpriteRenderer>();
            board.transform.position = Vector3.zero;

            var camera = new GameObject("Main view").AddComponent<Camera>();
            camera.tag = "MainCamera";
            camera.orthographic = true;
            camera.orthographicSize = SandWorld.Height / 2f;
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane = 50;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.06f, 0.08f, 0.12f);
            camera.transform.position = new Vector3(SandWorld.Width / 2f, SandWorld.Height / 2f, -10);
            camera.gameObject.AddComponent<AudioListener>();

            var panel = new GameObject("Sandlab HUD").AddComponent<PanelRenderer>();
            var panelSettings = AssetDatabase.LoadAssetAtPath<PanelSettings>(Root + "SandPanel.asset");
            panelSettings.themeStyleSheet =
                AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(Root + "SandTheme.tss");
            panelSettings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            panelSettings.referenceResolution = new Vector2Int(1280, 720);
            EditorUtility.SetDirty(panelSettings);
            panel.panelSettings = panelSettings;
            panel.visualTreeAsset = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(Root + "SandHud.uxml");

            var game = new GameObject("Sandlab").AddComponent<SandGame>();
            var sound = game.gameObject.AddComponent<AudioSource>();
            sound.playOnAwake = false;
            game.Configure(settings, camera, panel, sound, board);
            game.gameObject.AddComponent<SandCapture>();
            game.ValidateConfiguration();

            PlayerSettings.productName = "Sandlab";
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 720;
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            AssetDatabase.DeleteAsset("Assets/Scenes/SampleScene.unity");
            AssetDatabase.SaveAssets();
        }

        private static T Asset<T>(string path)
            where T : ScriptableObject
        {
            var asset = AssetDatabase.LoadAssetAtPath<T>(path);
            if (!asset)
            {
                asset = ScriptableObject.CreateInstance<T>();
                AssetDatabase.CreateAsset(asset, path);
            }

            return asset;
        }
    }
}
