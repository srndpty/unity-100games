using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;

namespace Game.Unity.Editor
{
    /// <summary>
    /// ECHOWALK のシーンを作る。迷路のメッシュは実行時（エディタではプレビュー）に生成する。
    /// 暗闇は霧で作る（視界の届く距離は設定）。
    /// </summary>
    public static class EchoSceneBuilder
    {
        private const string Root = "Assets/Game/Unity/";
        internal const string ScenePath = "Assets/Scenes/Echowalk.unity";
        internal const string SettingsPath = Root + "EchoSettings.asset";

        [MenuItem("Game/Build Echowalk")]
        public static void Build()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var settings = Asset<EchoSettings>(SettingsPath);
            settings.Validate();

            var mazeObject = new GameObject("Maze");
            var filter = mazeObject.AddComponent<MeshFilter>();
            var renderer = mazeObject.AddComponent<MeshRenderer>();

            var marker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            marker.name = "Goal bell";
            marker.transform.localScale = Vector3.one * 0.5f;
            Object.DestroyImmediate(marker.GetComponent<Collider>());
            var markerMaterial = new Material(Shader.Find("Universal Render Pipeline/Lit"))
            {
                color = new Color(0.95f, 0.78f, 0.3f),
            };
            marker.GetComponent<MeshRenderer>().sharedMaterial = markerMaterial;

            var camera = new GameObject("First person view").AddComponent<Camera>();
            camera.tag = "MainCamera";
            camera.fieldOfView = 72;
            camera.nearClipPlane = 0.05f;
            camera.farClipPlane = 120;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.02f, 0.02f, 0.04f);
            camera.gameObject.AddComponent<AudioListener>();

            var light = new GameObject("Dim light").AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 0.55f;
            light.color = new Color(0.75f, 0.82f, 1f);
            light.transform.rotation = Quaternion.Euler(55, -30, 0);
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.22f, 0.24f, 0.3f);
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = new Color(0.02f, 0.02f, 0.04f);
            RenderSettings.fogStartDistance = 0.5f;
            RenderSettings.fogEndDistance = settings.ViewDistance;

            var panel = new GameObject("Echowalk HUD").AddComponent<PanelRenderer>();
            var panelSettings = AssetDatabase.LoadAssetAtPath<PanelSettings>(Root + "EchoPanel.asset");
            panelSettings.themeStyleSheet =
                AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(Root + "EchoTheme.tss");
            panelSettings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            panelSettings.referenceResolution = new Vector2Int(1280, 720);
            EditorUtility.SetDirty(panelSettings);
            panel.panelSettings = panelSettings;
            panel.visualTreeAsset = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(Root + "EchoHud.uxml");

            var game = new GameObject("Echowalk").AddComponent<EchoGame>();
            var sound = game.gameObject.AddComponent<AudioSource>();
            sound.playOnAwake = false;
            game.Configure(settings, camera, panel, sound, filter, renderer, marker.transform);
            game.gameObject.AddComponent<EchoCapture>();
            game.ValidateConfiguration();

            PlayerSettings.productName = "Echowalk";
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
