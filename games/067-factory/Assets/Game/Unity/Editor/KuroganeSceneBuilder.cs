#nullable enable
using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace Game.Unity.Editor
{
    /// <summary>
    /// くろがね工房の絵・Stage Prefab・UI 設定・シーンを作り、検証する。既にある Prefab と設定アセットは、
    /// Stage の照合（Mismatch）を通る限り上書きしない（手で調整した値を残す）。
    /// 実行：<c>unity run games/067-factory -- -executeMethod Game.Unity.Editor.KuroganeSceneBuilder.Build</c>
    /// </summary>
    public static class KuroganeSceneBuilder
    {
        public const string ScenePath = "Assets/Scenes/Kurogane.unity";
        private const string UnityRoot = "Assets/Game/Unity/";
        private const string PrefabPath = UnityRoot + "Prefabs/KuroganeStage.prefab";
        private const string MaterialPath = KuroganeArtGenerator.ArtDir + "Atlas.mat";
        private const string Prefix = "Kurogane";

        [MenuItem("Game/Rebuild Kurogane Scene")]
        public static void Build()
        {
            KuroganeArtGenerator.GenerateIfMissing();
            EnsureFolder(UnityRoot + "Prefabs");
            EnsureFolder(UnityRoot + "UI");
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) == null && AssetDatabase.LoadAssetAtPath<SceneAsset>("Assets/Scenes/SampleScene.unity") != null)
            {
                var error = AssetDatabase.MoveAsset("Assets/Scenes/SampleScene.unity", ScenePath);
                if (!string.IsNullOrEmpty(error)) { throw new InvalidOperationException(error); }
            }

            WriteTextIfMissing(UnityRoot + "UI/KuroganeTheme.tss", "@import url(\"unity-theme://default\");\n");
            WriteTextIfMissing(
                UnityRoot + "UI/Hud.uxml",
                "<ui:UXML xmlns:ui=\"UnityEngine.UIElements\">\n    <ui:VisualElement name=\"hud\" style=\"flex-grow: 1; position: absolute; left: 0; right: 0; top: 0; bottom: 0;\" />\n</ui:UXML>\n");
            AssetDatabase.Refresh();

            LoadOrCreate(KuroganeBuildCheck.SettingsPath, ScriptableObject.CreateInstance<KuroganeSettings>);
            var check = KuroganeBuildCheck.Check();
            if (check != null) { throw new InvalidOperationException(check); }
            var material = LoadOrCreate(MaterialPath, () => new Material(Shader.Find("Sprites/Default")));
            material.mainTexture = KuroganeArtGenerator.LoadAtlas();
            EditorUtility.SetDirty(material);
            BuildStagePrefab();
            LoadOrCreate(UnityRoot + "UI/KuroganePanelSettings.asset", () =>
            {
                var ps = ScriptableObject.CreateInstance<PanelSettings>();
                ps.themeStyleSheet = Required<ThemeStyleSheet>(UnityRoot + "UI/KuroganeTheme.tss");
                ps.scaleMode = PanelScaleMode.ScaleWithScreenSize;
                ps.referenceResolution = new Vector2Int(1920, 1080);
                ps.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
                ps.match = 1f;
                return ps;
            });
            AssetDatabase.SaveAssets();

            // シーンを開いてからアセットを読む（OpenScene のアンロードで参照が切れるのを防ぐ）
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var settings = Required<KuroganeSettings>(KuroganeBuildCheck.SettingsPath);
            var panelSettings = Required<PanelSettings>(UnityRoot + "UI/KuroganePanelSettings.asset");
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.name.StartsWith(Prefix, StringComparison.Ordinal) || root.GetComponent<KuroganeGame>() != null || root.GetComponent<KuroganeStage>() != null)
                {
                    Object.DestroyImmediate(root);
                }
            }

            var stageObj = (GameObject)PrefabUtility.InstantiatePrefab(Required<GameObject>(PrefabPath));
            var stage = stageObj.GetComponent<KuroganeStage>();
            var mismatch = stage.Mismatch();
            if (mismatch != null) { throw new InvalidOperationException("KuroganeStage: " + mismatch); }

            var camera = Object.FindAnyObjectByType<Camera>();
            if (camera == null)
            {
                var camObj = new GameObject("Main Camera") { tag = "MainCamera" };
                camera = camObj.AddComponent<Camera>();
            }

            camera.orthographic = true;
            camera.orthographicSize = KuroganeLayout.CameraSizeFor(16f / 9f);
            camera.transform.position = KuroganeLayout.CameraPositionFor(16f / 9f);
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.08f, 0.09f, 0.10f, 1f);

            var gameObj = new GameObject(Prefix + "Game");
            var hud = gameObj.AddComponent<PanelRenderer>();
            hud.panelSettings = panelSettings;
            hud.visualTreeAsset = Required<VisualTreeAsset>(UnityRoot + "UI/Hud.uxml");
            var game = gameObj.AddComponent<KuroganeGame>();
            var so = new SerializedObject(game);
            so.FindProperty("_settings").objectReferenceValue = settings;
            so.FindProperty("_hudRenderer").objectReferenceValue = hud;
            so.FindProperty("_camera").objectReferenceValue = camera;
            so.FindProperty("_stage").objectReferenceValue = stage;
            so.ApplyModifiedPropertiesWithoutUndo();
            gameObj.AddComponent<KuroganeCaptureScenario>();

            EditorSceneManager.SaveScene(scene);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            PlayerSettings.companyName = "100games";
            PlayerSettings.productName = "KuroganeWorks";
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 720;
            PlayerSettings.resizableWindow = false;
            AssetDatabase.SaveAssets();

            var games = 0;
            var stages = 0;
            foreach (var r in scene.GetRootGameObjects())
            {
                if (r.GetComponent<KuroganeGame>() != null) { games++; }
                if (r.GetComponent<KuroganeStage>() != null) { stages++; }
            }

            if (games != 1 || stages != 1) { throw new InvalidOperationException($"KuroganeGame が {games}・KuroganeStage が {stages} です。"); }
            Debug.Log("[KuroganeSceneBuilder] シーンを作り、検証しました。");
            if (Application.isBatchMode) { EditorApplication.Exit(0); }
        }

        private static void BuildStagePrefab()
        {
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (existing != null && existing.GetComponent<KuroganeStage>()?.Mismatch() == null) { return; }
            var material = Required<Material>(MaterialPath);
            var root = new GameObject("KuroganeStage");
            try
            {
                var stage = root.AddComponent<KuroganeStage>();
                var ground = new GameObject("Ground").AddComponent<SpriteRenderer>();
                ground.transform.SetParent(root.transform, false);
                ground.sprite = KuroganeArtGenerator.LoadGround();
                ground.sortingOrder = KuroganeStage.GroundOrder;

                QuadLayer Layer(string name, int order, int capacity)
                {
                    var go = new GameObject(name);
                    go.transform.SetParent(root.transform, false);
                    go.AddComponent<MeshFilter>();
                    var r = go.AddComponent<MeshRenderer>();
                    r.sharedMaterial = material;
                    r.sortingOrder = order;
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    r.receiveShadows = false;
                    var layer = go.AddComponent<QuadLayer>();
                    var lso = new SerializedObject(layer);
                    lso.FindProperty("_capacity").intValue = capacity;
                    lso.ApplyModifiedPropertiesWithoutUndo();
                    return layer;
                }

                var cells = KuroganeStage.CellCount;
                var buildings = Layer("Buildings", KuroganeStage.BuildingOrder, cells);
                var items = Layer("Items", KuroganeStage.ItemOrder, cells * KuroganeStage.ItemsPerCell);
                var marks = Layer("Marks", KuroganeStage.MarkOrder, cells * KuroganeStage.MarksPerCell);

                var so = new SerializedObject(stage);
                so.FindProperty("_ground").objectReferenceValue = ground;
                so.FindProperty("_buildings").objectReferenceValue = buildings;
                so.FindProperty("_items").objectReferenceValue = items;
                so.FindProperty("_marks").objectReferenceValue = marks;
                so.ApplyModifiedPropertiesWithoutUndo();

                var mismatch = stage.Mismatch();
                if (mismatch != null) { throw new InvalidOperationException("KuroganeStage を作れません: " + mismatch); }
                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        private static T LoadOrCreate<T>(string path, Func<T> factory)
            where T : Object
        {
            var existing = AssetDatabase.LoadAssetAtPath<T>(path);
            if (existing != null) { return existing; }
            EnsureFolder(Path.GetDirectoryName(path)!.Replace('\\', '/'));
            var created = factory();
            AssetDatabase.CreateAsset(created, path);
            return created;
        }

        private static T Required<T>(string path)
            where T : Object
        {
            var asset = AssetDatabase.LoadAssetAtPath<T>(path);
            return asset != null ? asset : throw new InvalidOperationException($"アセットがありません: {path}");
        }

        private static void WriteTextIfMissing(string path, string text)
        {
            if (File.Exists(path)) { return; }
            File.WriteAllText(path, text);
            AssetDatabase.ImportAsset(path);
        }

        private static void EnsureFolder(string path)
        {
            path = path.TrimEnd('/');
            if (AssetDatabase.IsValidFolder(path)) { return; }
            var slash = path.LastIndexOf('/');
            var parent = path.Substring(0, slash);
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, path.Substring(slash + 1));
        }
    }
}
