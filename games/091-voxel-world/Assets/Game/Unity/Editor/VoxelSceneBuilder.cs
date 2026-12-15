using System.Collections.Generic;
using System.IO;
using Game.Core;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;

namespace Game.Unity.Editor
{
    /// <summary>
    /// CHUNKFIELD のシーンを作る。チャンクの描画オブジェクトは空のまま置き、
    /// メッシュは実行時（エディタではプレビュー）に生成関数で作る。アトラスは生成関数から PNG に焼いてマテリアルに付ける
    /// （実行時にアセットのマテリアルへテクスチャを差し込むと、エディタで遊んだ後に参照が切れて保存される）。
    /// </summary>
    public static class VoxelSceneBuilder
    {
        private const string Root = "Assets/Game/Unity/";
        internal const string ScenePath = "Assets/Scenes/Chunkfield.unity";
        internal const string SettingsPath = Root + "VoxelSettings.asset";
        internal const string AtlasPath = Root + "BlockAtlas.png";
        internal const string MaterialPath = Root + "BlockMaterial.mat";

        [MenuItem("Game/Build Chunkfield")]
        public static void Build()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var settings = Asset<VoxelSettings>(SettingsPath);
            settings.Validate();
            var material = BlockMaterial();

            var worldRoot = new GameObject("Voxel world");
            var chunks = new List<ChunkView>();
            for (var cy = 0; cy < VoxelWorld.ChunksY; cy++)
            {
                for (var cz = 0; cz < VoxelWorld.ChunksZ; cz++)
                {
                    for (var cx = 0; cx < VoxelWorld.ChunksX; cx++)
                    {
                        var coord = new ChunkCoord(cx, cy, cz);
                        var chunkObject = new GameObject($"Chunk {cx},{cy},{cz}");
                        chunkObject.transform.SetParent(worldRoot.transform, false);
                        chunkObject.AddComponent<MeshFilter>();
                        chunkObject.AddComponent<MeshRenderer>();
                        var chunk = chunkObject.AddComponent<ChunkView>();
                        chunk.Configure(coord, material);
                        chunks.Add(chunk);
                    }
                }
            }

            var camera = new GameObject("First person view").AddComponent<Camera>();
            camera.tag = "MainCamera";
            camera.fieldOfView = settings.FieldOfView;
            camera.nearClipPlane = 0.05f;
            camera.farClipPlane = 300;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.55f, 0.72f, 0.88f);
            camera.transform.SetPositionAndRotation(
                new Vector3(VoxelWorld.SizeX / 2f, 34f, -16f),
                Quaternion.Euler(38f, 0f, 0f));
            camera.gameObject.AddComponent<AudioListener>();

            var sun = new GameObject("Sun").AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.intensity = 1.1f;
            sun.color = new Color(1, 0.96f, 0.88f);
            sun.shadows = LightShadows.Soft;
            sun.transform.rotation = Quaternion.Euler(52, -32, 0);
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.62f, 0.64f, 0.60f);
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = new Color(0.55f, 0.72f, 0.88f);
            RenderSettings.fogStartDistance = 70;
            RenderSettings.fogEndDistance = 160;

            var panel = new GameObject("Chunkfield HUD").AddComponent<PanelRenderer>();
            var panelSettings = AssetDatabase.LoadAssetAtPath<PanelSettings>(Root + "VoxelPanel.asset");
            panelSettings.themeStyleSheet =
                AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(Root + "VoxelTheme.tss");
            panelSettings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            panelSettings.referenceResolution = new Vector2Int(1280, 720);
            EditorUtility.SetDirty(panelSettings);
            panel.panelSettings = panelSettings;
            panel.visualTreeAsset = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(Root + "VoxelHud.uxml");

            var targetBox = new GameObject("Target box").AddComponent<LineRenderer>();
            targetBox.useWorldSpace = true;
            targetBox.loop = false;
            targetBox.startWidth = 0.02f;
            targetBox.endWidth = 0.02f;
            targetBox.material = new Material(Shader.Find("Universal Render Pipeline/Unlit"))
            {
                color = new Color(0.12f, 0.14f, 0.10f),
            };
            targetBox.gameObject.SetActive(false);

            var game = new GameObject("Chunkfield").AddComponent<VoxelGame>();
            var sound = game.gameObject.AddComponent<AudioSource>();
            sound.playOnAwake = false;
            game.Configure(settings, chunks.ToArray(), camera, panel, sound, material, targetBox);
            game.gameObject.AddComponent<VoxelCapture>();
            game.ValidateConfiguration();

            PlayerSettings.productName = "Chunkfield";
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 720;
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            AssetDatabase.DeleteAsset("Assets/Scenes/SampleScene.unity");
            AssetDatabase.SaveAssets();
        }

        private static Material BlockMaterial()
        {
            var material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if (!material)
            {
                material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                material.SetFloat("_Smoothness", 0.05f);
                AssetDatabase.CreateAsset(material, MaterialPath);
            }

            material.mainTexture = BakeAtlas();
            EditorUtility.SetDirty(material);
            return material;
        }

        /// <summary>アトラスを生成関数から PNG に書き、点補間・無圧縮で取り込む。</summary>
        private static Texture2D BakeAtlas()
        {
            var texture = AtlasTexture.Create();
            try
            {
                File.WriteAllBytes(AtlasPath, texture.EncodeToPNG());
            }
            finally
            {
                Object.DestroyImmediate(texture);
            }

            AssetDatabase.ImportAsset(AtlasPath, ImportAssetOptions.ForceUpdate);
            var importer = (TextureImporter)AssetImporter.GetAtPath(AtlasPath);
            importer.textureType = TextureImporterType.Default;
            importer.sRGBTexture = true;
            importer.filterMode = FilterMode.Point;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.mipmapEnabled = true;
            importer.anisoLevel = 4;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(AtlasPath);
        }

        private static T Asset<T>(string path) where T : ScriptableObject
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
