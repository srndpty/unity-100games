#nullable enable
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
    /// <summary>
    /// あけぼの六角記の絵・Stage Prefab・UI 設定・シーンを作り、検証する。既にある Prefab と設定アセットは、Stage の照合を通る限り上書きしない。
    /// 実行：<c>unity run games/058-4x -- -executeMethod Game.Unity.Editor.HexSceneBuilder.Build</c>
    /// </summary>
    public static class HexSceneBuilder
    {
        public const string ScenePath = "Assets/Scenes/Hexa.unity";
        private const string UnityRoot = "Assets/Game/Unity/";
        private const string ArtRoot = HexArtGenerator.ArtDir;
        private const string PrefabPath = UnityRoot + "Prefabs/HexStage.prefab";
        private const string Prefix = "Hex";

        [MenuItem("Game/Rebuild Hexa Scene")]
        public static void Build()
        {
            HexArtGenerator.GenerateIfMissing();
            EnsureFolder(UnityRoot + "Prefabs");
            EnsureFolder(UnityRoot + "UI");
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) == null && AssetDatabase.LoadAssetAtPath<SceneAsset>("Assets/Scenes/SampleScene.unity") != null)
            {
                var error = AssetDatabase.MoveAsset("Assets/Scenes/SampleScene.unity", ScenePath);
                if (!string.IsNullOrEmpty(error)) { throw new InvalidOperationException(error); }
            }

            WriteTextIfMissing(UnityRoot + "UI/HexTheme.tss", "@import url(\"unity-theme://default\");\n");
            WriteTextIfMissing(
                UnityRoot + "UI/Hud.uxml",
                "<ui:UXML xmlns:ui=\"UnityEngine.UIElements\">\n    <ui:VisualElement name=\"hud\" style=\"flex-grow: 1; position: absolute; left: 0; right: 0; top: 0; bottom: 0;\" />\n</ui:UXML>\n");
            AssetDatabase.Refresh();

            LoadOrCreate(HexBuildCheck.SettingsPath, ScriptableObject.CreateInstance<HexSettings>);
            var check = HexBuildCheck.Check();
            if (check != null) { throw new InvalidOperationException(check); }
            BuildStagePrefab();
            LoadOrCreate(UnityRoot + "UI/HexPanelSettings.asset", () =>
            {
                var ps = ScriptableObject.CreateInstance<PanelSettings>();
                ps.themeStyleSheet = Required<ThemeStyleSheet>(UnityRoot + "UI/HexTheme.tss");
                ps.scaleMode = PanelScaleMode.ScaleWithScreenSize;
                ps.referenceResolution = new Vector2Int(1920, 1080);
                ps.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
                ps.match = 1f;
                return ps;
            });
            AssetDatabase.SaveAssets();

            // シーンを開いてからアセットを読む（OpenScene のアンロードで参照が切れるのを防ぐ）。
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var settings = Required<HexSettings>(HexBuildCheck.SettingsPath);
            var panelSettings = Required<PanelSettings>(UnityRoot + "UI/HexPanelSettings.asset");
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.name.StartsWith(Prefix, StringComparison.Ordinal) || root.GetComponent<HexGame>() != null || root.GetComponent<HexStage>() != null)
                {
                    Object.DestroyImmediate(root);
                }
            }

            var stageObj = (GameObject)PrefabUtility.InstantiatePrefab(Required<GameObject>(PrefabPath));
            var stage = stageObj.GetComponent<HexStage>();
            var mismatch = stage.Mismatch();
            if (mismatch != null) { throw new InvalidOperationException("HexStage: " + mismatch); }

            var camera = Object.FindAnyObjectByType<Camera>();
            if (camera == null)
            {
                var camObj = new GameObject("Main Camera") { tag = "MainCamera" };
                camera = camObj.AddComponent<Camera>();
            }

            camera.orthographic = true;
            camera.orthographicSize = HexLayout.CameraSize;
            camera.transform.position = HexLayout.CameraPosition;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.05f, 0.06f, 0.08f, 1f);

            var gameObj = new GameObject(Prefix + "Game");
            var hud = gameObj.AddComponent<PanelRenderer>();
            hud.panelSettings = panelSettings;
            hud.visualTreeAsset = Required<VisualTreeAsset>(UnityRoot + "UI/Hud.uxml");
            var game = gameObj.AddComponent<HexGame>();
            var so = new SerializedObject(game);
            so.FindProperty("_settings").objectReferenceValue = settings;
            so.FindProperty("_hudRenderer").objectReferenceValue = hud;
            so.FindProperty("_camera").objectReferenceValue = camera;
            so.FindProperty("_stage").objectReferenceValue = stage;
            so.ApplyModifiedPropertiesWithoutUndo();
            gameObj.AddComponent<HexCaptureScenario>();

            EditorSceneManager.SaveScene(scene);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            PlayerSettings.companyName = "100games";
            PlayerSettings.productName = "HexaDawn";
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 720;
            PlayerSettings.resizableWindow = false;
            AssetDatabase.SaveAssets();

            var games = 0;
            var stages = 0;
            foreach (var r in scene.GetRootGameObjects())
            {
                if (r.GetComponent<HexGame>() != null) { games++; }
                if (r.GetComponent<HexStage>() != null) { stages++; }
            }

            if (games != 1 || stages != 1) { throw new InvalidOperationException($"HexGame が {games}・HexStage が {stages} です。"); }
            Debug.Log("[HexSceneBuilder] シーンを作り、検証しました。");
            if (Application.isBatchMode) { EditorApplication.Exit(0); }
        }

        private static void BuildStagePrefab()
        {
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (existing != null && existing.GetComponent<HexStage>()?.Mismatch() == null) { return; }
            var root = new GameObject("HexStage");
            try
            {
                var stage = root.AddComponent<HexStage>();
                const int count = HexLayout.Columns * HexLayout.Rows;
                var tiles = new Object[count];
                var highlights = new Object[count];
                var tileGroup = Group(root.transform, "Tiles");
                var highlightGroup = Group(root.transform, "Highlights");
                for (var t = 0; t < count; t++)
                {
                    var tile = Sprite(tileGroup, "Tile_" + t, Art(HexArtGenerator.TerrainFiles[1]), HexLayout.Center(t), HexStage.TileOrder);
                    tile.transform.localScale = new Vector3(HexLayout.SpriteScale, HexLayout.SpriteScale, 1f);
                    tiles[t] = tile;
                    var h = Sprite(highlightGroup, "Highlight_" + t, Art(HexArtGenerator.HighlightFile), HexLayout.Center(t), HexStage.HighlightOrder);
                    h.transform.localScale = new Vector3(HexLayout.SpriteScale, HexLayout.SpriteScale, 1f);
                    h.enabled = false;
                    highlights[t] = h;
                }

                var ruins = Pool(root.transform, "Ruins", "Ruin_", HexStage.RuinSlots, Art(HexArtGenerator.RuinFile), HexStage.RuinOrder);
                var cities = Pool(root.transform, "Cities", "City_", HexStage.CitySlots, Art(HexArtGenerator.CityFile(0)), HexStage.CityOrder);
                var units = Pool(root.transform, "Units", "Unit_", HexStage.UnitSlots, Art(HexArtGenerator.UnitFile(0, 1)), HexStage.UnitOrder);
                var bars = Pool(root.transform, "Bars", "Bar_", HexStage.UnitSlots, Art(HexArtGenerator.DotFile), HexStage.BarOrder);
                var terrains = new Object[HexArtGenerator.TerrainFiles.Length];
                for (var i = 0; i < terrains.Length; i++) { terrains[i] = Art(HexArtGenerator.TerrainFiles[i]); }
                var unitSprites = new Object[12];
                for (var civ = 0; civ < 2; civ++)
                {
                    for (var k = 0; k < 6; k++) { unitSprites[(civ * 6) + k] = Art(HexArtGenerator.UnitFile(civ, k)); }
                }

                var so = new SerializedObject(stage);
                Assign(so.FindProperty("_tiles"), tiles);
                Assign(so.FindProperty("_highlights"), highlights);
                Assign(so.FindProperty("_ruins"), ruins);
                Assign(so.FindProperty("_cities"), cities);
                Assign(so.FindProperty("_units"), units);
                Assign(so.FindProperty("_bars"), bars);
                Assign(so.FindProperty("_terrainSprites"), terrains);
                so.FindProperty("_fog").objectReferenceValue = Art(HexArtGenerator.FogFile);
                Assign(so.FindProperty("_unitSprites"), unitSprites);
                Assign(so.FindProperty("_citySprites"), new Object[] { Art(HexArtGenerator.CityFile(0)), Art(HexArtGenerator.CityFile(1)) });
                so.ApplyModifiedPropertiesWithoutUndo();
                var mismatch = stage.Mismatch();
                if (mismatch != null) { throw new InvalidOperationException("HexStage を作れません: " + mismatch); }
                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        private static Transform Group(Transform parent, string name)
        {
            var g = new GameObject(name).transform;
            g.SetParent(parent, false);
            return g;
        }

        private static Sprite Art(string file) => Required<Sprite>(ArtRoot + file);

        private static Object[] Pool(Transform parent, string group, string prefix, int count, Sprite sprite, int order)
        {
            var g = new GameObject(group).transform;
            g.SetParent(parent, false);
            var list = new Object[count];
            for (var i = 0; i < count; i++)
            {
                var r = Sprite(g, prefix + i, sprite, Vector3.zero, order);
                r.enabled = false;
                list[i] = r;
            }

            return list;
        }

        private static SpriteRenderer Sprite(Transform parent, string name, Sprite? sprite, Vector3 position, int order)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = position;
            var r = go.AddComponent<SpriteRenderer>();
            r.sprite = sprite;
            r.sortingOrder = order;
            return r;
        }

        private static void Assign(SerializedProperty prop, Object[] values)
        {
            prop.arraySize = values.Length;
            for (var i = 0; i < values.Length; i++) { prop.GetArrayElementAtIndex(i).objectReferenceValue = values[i]; }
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
