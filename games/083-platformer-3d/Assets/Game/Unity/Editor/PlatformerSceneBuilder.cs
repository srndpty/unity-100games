using System;
using System.IO;
using Game.Core;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace Game.Unity.Editor
{
    public static class PlatformerSceneBuilder
    {
        private const string Root = "Assets/Game/Unity/";
        private const string Stage = Root + "Terrace.prefab";
        private const string ScenePath = "Assets/Scenes/WindTerrace.unity";
        private const int TerrainLayer = 8;

        [MenuItem("Game/Rebuild Wind Terrace")]
        public static void Build()
        {
            File.WriteAllText(Root + "TerraceTheme.tss", "@import url(\"unity-theme://default\");\n");
            File.WriteAllText(Root + "TerraceHud.uxml", @"<ui:UXML xmlns:ui=""UnityEngine.UIElements"">
    <ui:Label text=""© Unity Technologies Japan/UCL"" style=""position: absolute; bottom: 12px; right: 16px; color: white; background-color: rgba(15,35,45,0.86); padding: 4px;"" />
    <ui:VisualElement style=""position: absolute; left: 24px; top: 24px; padding: 16px; background-color: rgba(15,35,45,0.94); color: rgb(238,249,240);"">
        <ui:Label name=""heading"" style=""font-size: 28px; -unity-font-style: bold;"" />
        <ui:Label name=""stats"" style=""font-size: 22px; color: rgb(255,219,131);"" />
        <ui:Label name=""help"" style=""font-size: 15px; margin-top: 8px;"" />
    </ui:VisualElement>
</ui:UXML>" + "\n");
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var settings = Asset<PlatformerSettings>("PlatformerSettings.asset");
            settings.Validate();
            var panelSettings = Asset<PanelSettings>("TerracePanel.asset");
            panelSettings.themeStyleSheet = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(Root + "TerraceTheme.tss");
            EditorUtility.SetDirty(panelSettings);

            if (!AssetDatabase.LoadAssetAtPath<GameObject>(Stage))
            {
                CreateStage();
            }

            var stage = (GameObject)PrefabUtility.InstantiatePrefab(
                AssetDatabase.LoadAssetAtPath<GameObject>(Stage));
            var items = new Transform[PlatformerRound.CollectibleCount];
            for (var id = 0; id < items.Length; id++)
            {
                items[id] = stage.transform.Find($"Beacon {id + 1:00}");
                if (!items[id])
                {
                    throw new InvalidOperationException($"収集物 {id + 1} がありません。");
                }
            }

            var spawn = new Vector3(0f, 0.04f, -3f);
            var player = new GameObject("Runner") { layer = 2 };
            player.transform.position = spawn;
            var capsule = player.AddComponent<CharacterController>();
            capsule.center = Vector3.up * 0.8f;
            capsule.height = 1.6f;
            capsule.radius = 0.31f;
            capsule.skinWidth = 0.035f;
            capsule.minMoveDistance = 0f;
            var motor = player.AddComponent<PlatformerMotor>();
            var character = PlatformerCharacterBuilder.Place(player.transform);

            var camera = new GameObject("Orbit Camera").AddComponent<Camera>();
            camera.tag = "MainCamera";
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.57f, 0.76f, 0.79f);
            camera.nearClipPlane = 0.06f;
            camera.transform.SetPositionAndRotation(new Vector3(0f, 2.8f, -7.7f), Quaternion.Euler(19f, 0f, 0f));
            var sun = new GameObject("Sun").AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.intensity = 1.6f;
            sun.shadows = LightShadows.Soft;
            sun.transform.rotation = Quaternion.Euler(45f, -35f, 0f);
            RenderSettings.ambientLight = new Color(0.57f, 0.65f, 0.68f);

            var panel = new GameObject("HUD").AddComponent<PanelRenderer>();
            panel.panelSettings = panelSettings;
            panel.visualTreeAsset = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(Root + "TerraceHud.uxml");
            var game = new GameObject("Wind Terrace").AddComponent<PlatformerGame>();
            game.Configure(settings, motor, character, camera, panel, items, spawn);
            game.gameObject.AddComponent<PlatformerCapture>();
            PlayerSettings.productName = "Wind Terrace";

            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            AssetDatabase.SaveAssets();
        }

        private static void CreateStage()
        {
            var root = new GameObject("Wind Terrace Stage");
            var grass = Material("TerraceTurf", new Color(0.27f, 0.56f, 0.39f));
            var stone = Material("TerraceStone", new Color(0.34f, 0.39f, 0.46f));
            var wood = Material("TerraceWood", new Color(0.75f, 0.53f, 0.29f));
            var beacon = Material("Beacon", new Color(1f, 0.68f, 0.12f));

            Block(root, "Start terrace", new Vector3(0, -0.5f, 0), new Vector3(10, 1, 10), grass);
            Block(root, "Low step", new Vector3(-3, 0.1f, -1), new Vector3(2, 0.2f, 2), wood);
            Block(root, "Shade wall", new Vector3(1.1f, 1.45f, 0), new Vector3(0.24f, 2.9f, 4), stone);
            Block(root, "Walkable ramp", new Vector3(-2.3f, 0.88f, 5.3f), new Vector3(3, 0.32f, 4.0f), wood, -27f);
            Block(root, "Steep face", new Vector3(2.5f, 1.35f, 5.5f), new Vector3(2.2f, 0.36f, 3.1f), stone, -61f);
            Block(root, "Upper terrace", new Vector3(0, 1.34f, 8.65f), new Vector3(8, 0.8f, 3.2f), grass);
            Block(root, "Jump terrace", new Vector3(0, 1.34f, 13.25f), new Vector3(6, 0.8f, 3.7f), grass);
            Block(root, "Return terrace", new Vector3(6.25f, 0.40f, 9.7f), new Vector3(3, 0.8f, 10.6f), wood);
            Block(root, "Return landing", new Vector3(5.6f, -0.4f, 3.0f), new Vector3(3, 0.8f, 3.0f), grass);

            var positions = new[]
            {
                new Vector3(0, 0.7f, -2), new Vector3(-3, 0.9f, -1),
                new Vector3(-3.0f, 0.7f, 2.4f), new Vector3(2.6f, 0.7f, 2.7f),
                new Vector3(-2.3f, 1.62f, 5.3f), new Vector3(-2.3f, 2.44f, 8.3f),
                new Vector3(1.8f, 2.44f, 9.3f), new Vector3(0, 2.44f, 12.4f),
                new Vector3(2.1f, 2.44f, 14.2f), new Vector3(6, 1.5f, 11.1f),
            };
            for (var i = 0; i < positions.Length; i++)
            {
                var gem = Block(root, $"Beacon {i + 1:00}", positions[i], Vector3.one * 0.45f, beacon);
                gem.transform.rotation = Quaternion.Euler(31f, 45f, 29f);
                Object.DestroyImmediate(gem.GetComponent<Collider>());
            }

            PrefabUtility.SaveAsPrefabAsset(root, Stage);
            Object.DestroyImmediate(root);
        }

        private static GameObject Block(GameObject parent, string title, Vector3 position,
            Vector3 size, Material material, float pitch = 0f)
        {
            var block = GameObject.CreatePrimitive(PrimitiveType.Cube);
            block.name = title;
            block.layer = TerrainLayer;
            block.transform.SetParent(parent.transform, false);
            block.transform.SetLocalPositionAndRotation(position, Quaternion.Euler(pitch, 0f, 0f));
            block.transform.localScale = size;
            block.GetComponent<Renderer>().sharedMaterial = material;
            return block;
        }

        private static T Asset<T>(string file) where T : ScriptableObject
        {
            var path = Root + file;
            var asset = AssetDatabase.LoadAssetAtPath<T>(path);
            if (!asset)
            {
                asset = ScriptableObject.CreateInstance<T>();
                AssetDatabase.CreateAsset(asset, path);
            }

            return asset;
        }

        private static Material Material(string name, Color color)
        {
            var path = Root + name + ".mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!material)
            {
                material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                material.color = color;
                AssetDatabase.CreateAsset(material, path);
            }

            return material;
        }
    }
}
