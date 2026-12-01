#nullable enable
using System;
using System.IO;
using Game.Core;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Tilemaps;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace Game.Unity.Editor
{
    /// <summary>
    /// あかり町の絵とタイル・Stage Prefab・UI 設定・シーンを作り、検証する。既にある Prefab と設定アセットは、
    /// Stage の照合（Mismatch）を通る限り上書きしない（手で調整した値を残す）。
    /// 実行：<c>unity run games/065-city-builder -- -executeMethod Game.Unity.Editor.AkariSceneBuilder.Build</c>
    /// </summary>
    public static class AkariSceneBuilder
    {
        public const string ScenePath = "Assets/Scenes/Akari.unity";
        private const string UnityRoot = "Assets/Game/Unity/";
        private const string PrefabPath = UnityRoot + "Prefabs/AkariStage.prefab";
        private const string Prefix = "Akari";

        [MenuItem("Game/Rebuild Akari Scene")]
        public static void Build()
        {
            AkariArtGenerator.GenerateIfMissing();
            EnsureFolder(UnityRoot + "Prefabs");
            EnsureFolder(UnityRoot + "UI");
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) == null && AssetDatabase.LoadAssetAtPath<SceneAsset>("Assets/Scenes/SampleScene.unity") != null)
            {
                var error = AssetDatabase.MoveAsset("Assets/Scenes/SampleScene.unity", ScenePath);
                if (!string.IsNullOrEmpty(error)) { throw new InvalidOperationException(error); }
            }

            WriteTextIfMissing(UnityRoot + "UI/AkariTheme.tss", "@import url(\"unity-theme://default\");\n");
            WriteTextIfMissing(
                UnityRoot + "UI/Hud.uxml",
                "<ui:UXML xmlns:ui=\"UnityEngine.UIElements\">\n    <ui:VisualElement name=\"hud\" style=\"flex-grow: 1; position: absolute; left: 0; right: 0; top: 0; bottom: 0;\" />\n</ui:UXML>\n");
            AssetDatabase.Refresh();

            LoadOrCreate(AkariBuildCheck.SettingsPath, ScriptableObject.CreateInstance<AkariSettings>);
            var check = AkariBuildCheck.Check();
            if (check != null) { throw new InvalidOperationException(check); }
            BuildStagePrefab();
            LoadOrCreate(UnityRoot + "UI/AkariPanelSettings.asset", () =>
            {
                var ps = ScriptableObject.CreateInstance<PanelSettings>();
                ps.themeStyleSheet = Required<ThemeStyleSheet>(UnityRoot + "UI/AkariTheme.tss");
                ps.scaleMode = PanelScaleMode.ScaleWithScreenSize;
                ps.referenceResolution = new Vector2Int(1920, 1080);
                ps.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
                ps.match = 1f;
                return ps;
            });
            AssetDatabase.SaveAssets();

            // シーンを開いてからアセットを読む（OpenScene のアンロードで参照が切れるのを防ぐ）
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var settings = Required<AkariSettings>(AkariBuildCheck.SettingsPath);
            var panelSettings = Required<PanelSettings>(UnityRoot + "UI/AkariPanelSettings.asset");
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.name.StartsWith(Prefix, StringComparison.Ordinal) || root.GetComponent<AkariGame>() != null || root.GetComponent<AkariStage>() != null)
                {
                    Object.DestroyImmediate(root);
                }
            }

            var stageObj = (GameObject)PrefabUtility.InstantiatePrefab(Required<GameObject>(PrefabPath));
            var stage = stageObj.GetComponent<AkariStage>();
            var mismatch = stage.Mismatch();
            if (mismatch != null) { throw new InvalidOperationException("AkariStage: " + mismatch); }

            var camera = Object.FindAnyObjectByType<Camera>();
            if (camera == null)
            {
                var camObj = new GameObject("Main Camera") { tag = "MainCamera" };
                camera = camObj.AddComponent<Camera>();
            }

            camera.orthographic = true;
            camera.orthographicSize = AkariLayout.CameraSizeFor(16f / 9f);
            camera.transform.position = AkariLayout.CameraPositionFor(16f / 9f);
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.04f, 0.05f, 0.09f, 1f);

            var gameObj = new GameObject(Prefix + "Game");
            var hud = gameObj.AddComponent<PanelRenderer>();
            hud.panelSettings = panelSettings;
            hud.visualTreeAsset = Required<VisualTreeAsset>(UnityRoot + "UI/Hud.uxml");
            var game = gameObj.AddComponent<AkariGame>();
            var so = new SerializedObject(game);
            so.FindProperty("_settings").objectReferenceValue = settings;
            so.FindProperty("_hudRenderer").objectReferenceValue = hud;
            so.FindProperty("_camera").objectReferenceValue = camera;
            so.FindProperty("_stage").objectReferenceValue = stage;
            so.ApplyModifiedPropertiesWithoutUndo();
            gameObj.AddComponent<AkariCaptureScenario>();

            EditorSceneManager.SaveScene(scene);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            PlayerSettings.companyName = "100games";
            PlayerSettings.productName = "AkariTown";
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 720;
            PlayerSettings.resizableWindow = false;
            AssetDatabase.SaveAssets();

            var games = 0;
            var stages = 0;
            foreach (var r in scene.GetRootGameObjects())
            {
                if (r.GetComponent<AkariGame>() != null) { games++; }
                if (r.GetComponent<AkariStage>() != null) { stages++; }
            }

            if (games != 1 || stages != 1) { throw new InvalidOperationException($"AkariGame が {games}・AkariStage が {stages} です。"); }
            Debug.Log("[AkariSceneBuilder] シーンを作り、検証しました。");
            if (Application.isBatchMode) { EditorApplication.Exit(0); }
        }

        private static void BuildStagePrefab()
        {
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (existing != null && existing.GetComponent<AkariStage>()?.Mismatch() == null) { return; }
            var tiles = Required<AkariTileSet>(AkariArtGenerator.TileSetPath);
            var root = new GameObject("AkariStage");
            try
            {
                var grid = root.AddComponent<Grid>();
                grid.cellSize = Vector3.one;
                var stage = root.AddComponent<AkariStage>();
                Tilemap Layer(string name, int order)
                {
                    var go = new GameObject(name);
                    go.transform.SetParent(root.transform, false);
                    var map = go.AddComponent<Tilemap>();
                    var r = go.AddComponent<TilemapRenderer>();
                    r.sortingOrder = order;
                    r.mode = TilemapRenderer.Mode.Chunk;
                    return map;
                }

                var so = new SerializedObject(stage);
                so.FindProperty("_tiles").objectReferenceValue = tiles;
                so.FindProperty("_grid").objectReferenceValue = grid;
                so.FindProperty("_ground").objectReferenceValue = Layer("Ground", AkariStage.GroundOrder);
                so.FindProperty("_roads").objectReferenceValue = Layer("Roads", AkariStage.RoadOrder);
                so.FindProperty("_zones").objectReferenceValue = Layer("Zones", AkariStage.ZoneOrder);
                so.FindProperty("_lines").objectReferenceValue = Layer("Lines", AkariStage.LineOrder);
                so.FindProperty("_icons").objectReferenceValue = Layer("Icons", AkariStage.IconOrder);
                so.FindProperty("_overlay").objectReferenceValue = Layer("Overlay", AkariStage.OverlayOrder);
                so.FindProperty("_preview").objectReferenceValue = Layer("Preview", AkariStage.PreviewOrder);
                so.FindProperty("_cursor").objectReferenceValue = Layer("Cursor", AkariStage.CursorOrder);
                so.ApplyModifiedPropertiesWithoutUndo();

                // 地面は既定の固定マップで焼く（プレイ前から Scene ビューで見える）
                stage.PaintGround(CityRules.Default);
                var mismatch = stage.Mismatch();
                if (mismatch != null) { throw new InvalidOperationException("AkariStage を作れません: " + mismatch); }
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
