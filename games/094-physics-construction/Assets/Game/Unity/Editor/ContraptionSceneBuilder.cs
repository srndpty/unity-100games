using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;

namespace Game.Unity.Editor
{
    /// <summary>CONTRAPTION のシーンを作る。描画は実行時メッシュ。</summary>
    public static class ContraptionSceneBuilder
    {
        private const string Root = "Assets/Game/Unity/";
        internal const string ScenePath = "Assets/Scenes/Contraption.unity";
        internal const string SettingsPath = Root + "ContraptionSettings.asset";
        internal const string MaterialPath = Root + "ContraptionMesh.mat";

        [MenuItem("Game/Build Contraption")]
        public static void Build()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var settings = Asset<ContraptionSettings>(SettingsPath);
            settings.Validate();

            var board = new GameObject("Board");
            var filter = board.AddComponent<MeshFilter>();
            var renderer = board.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = MeshMaterial();

            var camera = new GameObject("Camera").AddComponent<Camera>();
            camera.tag = "MainCamera";
            camera.orthographic = true;
            camera.orthographicSize = 8;
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane = 50;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.55f, 0.75f, 0.9f);
            camera.transform.position = new Vector3(10, 6, -10);
            camera.gameObject.AddComponent<AudioListener>();

            var light = new GameObject("Light").AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1f;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = Color.white;

            var panel = new GameObject("Contraption HUD").AddComponent<PanelRenderer>();
            var panelSettings = AssetDatabase.LoadAssetAtPath<PanelSettings>(Root + "ContraptionPanel.asset");
            panelSettings.themeStyleSheet =
                AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(Root + "ContraptionTheme.tss");
            panelSettings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            panelSettings.referenceResolution = new Vector2Int(1280, 720);
            EditorUtility.SetDirty(panelSettings);
            panel.panelSettings = panelSettings;
            panel.visualTreeAsset = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(Root + "ContraptionHud.uxml");

            var game = new GameObject("Contraption").AddComponent<ContraptionGame>();
            var sound = game.gameObject.AddComponent<AudioSource>();
            sound.playOnAwake = false;
            game.Configure(settings, camera, panel, sound, filter, renderer);
            game.gameObject.AddComponent<ContraptionCapture>();
            game.ValidateConfiguration();

            PlayerSettings.productName = "Contraption";
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 720;
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            AssetDatabase.DeleteAsset("Assets/Scenes/SampleScene.unity");
            AssetDatabase.SaveAssets();
        }

        /// <summary>
        /// 頂点カラーで描くマテリアル。実行時に Shader.Find で探すとビルドでは削られていて null になるので、
        /// アセットとして保存してシーンから参照する。
        /// </summary>
        private static Material MeshMaterial()
        {
            var material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if (!material)
            {
                material = new Material(Shader.Find("Sprites/Default"));
                AssetDatabase.CreateAsset(material, MaterialPath);
            }

            return material;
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
