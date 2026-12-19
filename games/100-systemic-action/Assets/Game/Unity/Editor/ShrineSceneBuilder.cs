using System.Collections.Generic;
using Game.Core;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;

namespace Game.Unity.Editor
{
    /// <summary>ELEMENT SHRINE のシーンを作る。祠の配置はここが正本。</summary>
    public static class ShrineSceneBuilder
    {
        private const string Root = "Assets/Game/Unity/";
        internal const string ScenePath = "Assets/Scenes/ElementShrine.unity";
        internal const string SettingsPath = Root + "ShrineSettings.asset";

        [MenuItem("Game/Build Element Shrine")]
        public static void Build()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var settings = Asset<ShrineSettings>(SettingsPath);
            settings.Validate();

            Block("Floor", new Vector3(0, -0.5f, 0), new Vector3(30, 1, 20),
                new Color(0.45f, 0.42f, 0.38f));
            Block("AltarPlatform", new Vector3(12, 0.5f, 0), new Vector3(6, 2, 6),
                new Color(0.85f, 0.70f, 0.25f));

            var objects = new List<MaterialObject>
            {
                Material(Shrine.Bridge, "WoodBridge", new Vector3(2, 0.3f, 0),
                    new Vector3(6, 0.4f, 2), new Color(0.60f, 0.42f, 0.25f), rigidbody: false),
                Material(Shrine.MetalBox, "MetalBox", new Vector3(-4, 0.6f, 3),
                    Vector3.one * 1.2f, new Color(0.65f, 0.68f, 0.72f), rigidbody: true),
                Material(Shrine.Contact, "Contact", new Vector3(6, 0.6f, 3),
                    Vector3.one, new Color(0.85f, 0.75f, 0.30f), rigidbody: false),
                Material(Shrine.Channel, "WaterChannel", new Vector3(2, 0.1f, -4),
                    new Vector3(8, 0.2f, 3), new Color(0.25f, 0.50f, 0.90f), rigidbody: false),
                Material(Shrine.Plank, "WoodPlank", new Vector3(2, 0.4f, -4),
                    new Vector3(3, 0.3f, 1.5f), new Color(0.70f, 0.52f, 0.32f), rigidbody: true),
                Material(Shrine.Torch, "Torch", new Vector3(-2, 1f, -2),
                    new Vector3(0.4f, 2f, 0.4f), new Color(0.55f, 0.35f, 0.20f), rigidbody: false),
                Material(Shrine.Reflector, "Reflector", new Vector3(8, 1f, -3),
                    Vector3.one, new Color(0.75f, 0.78f, 0.82f), rigidbody: false),
                Material(Shrine.AltarDoor, "AltarDoor", new Vector3(9, 1.5f, 0),
                    new Vector3(0.5f, 3f, 4f), new Color(0.50f, 0.45f, 0.40f), rigidbody: false),
            };

            var playerObject = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            playerObject.name = "Player";
            playerObject.transform.position = new Vector3(-8, 1.2f, 0);
            playerObject.GetComponent<MeshRenderer>().sharedMaterial = Material(
                new Color(0.30f, 0.55f, 0.90f));
            var player = playerObject.AddComponent<Rigidbody>();
            player.mass = 3f;
            player.constraints = RigidbodyConstraints.FreezeRotationX |
                RigidbodyConstraints.FreezeRotationZ;

            var camera = new GameObject("Third person view").AddComponent<Camera>();
            camera.tag = "MainCamera";
            camera.fieldOfView = 60;
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane = 200;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.55f, 0.75f, 0.95f);
            camera.gameObject.AddComponent<AudioListener>();

            var light = new GameObject("Sun").AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.2f;
            light.transform.rotation = Quaternion.Euler(50, -30, 0);
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.45f, 0.48f, 0.55f);

            var panel = new GameObject("Shrine HUD").AddComponent<PanelRenderer>();
            var panelSettings = AssetDatabase.LoadAssetAtPath<PanelSettings>(Root + "ShrinePanel.asset");
            panelSettings.themeStyleSheet =
                AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(Root + "ShrineTheme.tss");
            panelSettings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            panelSettings.referenceResolution = new Vector2Int(1280, 720);
            EditorUtility.SetDirty(panelSettings);
            panel.panelSettings = panelSettings;
            panel.visualTreeAsset = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(Root + "ShrineHud.uxml");

            var game = new GameObject("ElementShrine").AddComponent<ShrineGame>();
            var sound = game.gameObject.AddComponent<AudioSource>();
            sound.playOnAwake = false;
            game.Configure(settings, camera, panel, sound, player, objects.ToArray());
            game.gameObject.AddComponent<ShrineCapture>();
            game.ValidateConfiguration();

            PlayerSettings.productName = "Element Shrine";
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 720;
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            EditorSceneManager.SaveScene(scene, ScenePath);
            AssetDatabase.SaveAssets();
            Debug.Log("ELEMENT SHRINE scene built: " + ScenePath);
        }

        private static MaterialObject Material(
            int entityId, string name, Vector3 position, Vector3 scale,
            Color color, bool rigidbody)
        {
            var block = Block(name, position, scale, color);
            if (rigidbody)
            {
                block.AddComponent<Rigidbody>().mass = 2f;
            }

            var materialObject = block.AddComponent<MaterialObject>();
            materialObject.Configure(entityId);
            return materialObject;
        }

        private static GameObject Block(
            string name, Vector3 position, Vector3 scale, Color color)
        {
            var block = GameObject.CreatePrimitive(PrimitiveType.Cube);
            block.name = name;
            block.transform.position = position;
            block.transform.localScale = scale;
            block.GetComponent<MeshRenderer>().sharedMaterial = Material(color);
            return block;
        }

        private static Material Material(Color color) =>
            new(Shader.Find("Universal Render Pipeline/Lit")) { color = color };

        private static T Asset<T>(string path)
            where T : ScriptableObject
        {
            var asset = AssetDatabase.LoadAssetAtPath<T>(path);
            if (asset == null)
            {
                asset = ScriptableObject.CreateInstance<T>();
                AssetDatabase.CreateAsset(asset, path);
            }

            return asset;
        }
    }
}
