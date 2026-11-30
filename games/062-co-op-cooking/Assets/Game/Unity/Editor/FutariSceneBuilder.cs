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
    /// ふたり厨房の絵・Stage Prefab・UI 設定・シーンを作り、検証する。既にある Prefab と設定アセットは、
    /// Stage の照合（Mismatch）を通る限り上書きしない（手で調整した値を残す）。
    /// 実行：<c>unity run games/062-co-op-cooking -- -executeMethod Game.Unity.Editor.FutariSceneBuilder.Build</c>
    /// </summary>
    public static class FutariSceneBuilder
    {
        public const string ScenePath = "Assets/Scenes/Futari.unity";
        private const string UnityRoot = "Assets/Game/Unity/";
        private const string ArtRoot = FutariArtGenerator.ArtDir;
        private const string PrefabPath = UnityRoot + "Prefabs/FutariStage.prefab";
        private const string Prefix = "Futari";

        [MenuItem("Game/Rebuild Futari Scene")]
        public static void Build()
        {
            FutariArtGenerator.GenerateIfMissing();
            EnsureFolder(UnityRoot + "Prefabs");
            EnsureFolder(UnityRoot + "UI");
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) == null && AssetDatabase.LoadAssetAtPath<SceneAsset>("Assets/Scenes/SampleScene.unity") != null)
            {
                var error = AssetDatabase.MoveAsset("Assets/Scenes/SampleScene.unity", ScenePath);
                if (!string.IsNullOrEmpty(error)) { throw new InvalidOperationException(error); }
            }

            WriteTextIfMissing(UnityRoot + "UI/FutariTheme.tss", "@import url(\"unity-theme://default\");\n");
            WriteTextIfMissing(
                UnityRoot + "UI/Hud.uxml",
                "<ui:UXML xmlns:ui=\"UnityEngine.UIElements\">\n    <ui:VisualElement name=\"hud\" style=\"flex-grow: 1; position: absolute; left: 0; right: 0; top: 0; bottom: 0;\" />\n</ui:UXML>\n");
            AssetDatabase.Refresh();

            LoadOrCreate(FutariBuildCheck.SettingsPath, ScriptableObject.CreateInstance<FutariSettings>);
            var check = FutariBuildCheck.Check();
            if (check != null) { throw new InvalidOperationException(check); }
            BuildStagePrefab();
            LoadOrCreate(UnityRoot + "UI/FutariPanelSettings.asset", () =>
            {
                var ps = ScriptableObject.CreateInstance<PanelSettings>();
                ps.themeStyleSheet = Required<ThemeStyleSheet>(UnityRoot + "UI/FutariTheme.tss");
                ps.scaleMode = PanelScaleMode.ScaleWithScreenSize;
                ps.referenceResolution = new Vector2Int(1920, 1080);
                ps.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
                ps.match = 1f;
                return ps;
            });
            AssetDatabase.SaveAssets();

            // シーンを開いてからアセットを読む（OpenScene のアンロードで参照が切れるのを防ぐ）。
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var settings = Required<FutariSettings>(FutariBuildCheck.SettingsPath);
            var panelSettings = Required<PanelSettings>(UnityRoot + "UI/FutariPanelSettings.asset");
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.name.StartsWith(Prefix, StringComparison.Ordinal) || root.GetComponent<FutariGame>() != null || root.GetComponent<FutariStage>() != null)
                {
                    Object.DestroyImmediate(root);
                }
            }

            var stageObj = (GameObject)PrefabUtility.InstantiatePrefab(Required<GameObject>(PrefabPath));
            var stage = stageObj.GetComponent<FutariStage>();
            var mismatch = stage.Mismatch();
            if (mismatch != null) { throw new InvalidOperationException("FutariStage: " + mismatch); }

            var camera = Object.FindAnyObjectByType<Camera>();
            if (camera == null)
            {
                var camObj = new GameObject("Main Camera") { tag = "MainCamera" };
                camera = camObj.AddComponent<Camera>();
            }

            camera.orthographic = true;
            camera.orthographicSize = StageLayout.CameraSize;
            camera.transform.position = StageLayout.CameraPosition;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.08f, 0.07f, 0.10f, 1f);

            var gameObj = new GameObject(Prefix + "Game");
            var hud = gameObj.AddComponent<PanelRenderer>();
            hud.panelSettings = panelSettings;
            hud.visualTreeAsset = Required<VisualTreeAsset>(UnityRoot + "UI/Hud.uxml");
            var game = gameObj.AddComponent<FutariGame>();
            var so = new SerializedObject(game);
            so.FindProperty("_settings").objectReferenceValue = settings;
            so.FindProperty("_hudRenderer").objectReferenceValue = hud;
            so.FindProperty("_camera").objectReferenceValue = camera;
            so.FindProperty("_stage").objectReferenceValue = stage;
            so.ApplyModifiedPropertiesWithoutUndo();
            gameObj.AddComponent<FutariCaptureScenario>();

            EditorSceneManager.SaveScene(scene);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            PlayerSettings.companyName = "100games";
            PlayerSettings.productName = "FutariKitchen";
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 720;
            PlayerSettings.resizableWindow = false;
            AssetDatabase.SaveAssets();

            var games = 0;
            var stages = 0;
            foreach (var r in scene.GetRootGameObjects())
            {
                if (r.GetComponent<FutariGame>() != null) { games++; }
                if (r.GetComponent<FutariStage>() != null) { stages++; }
            }

            if (games != 1 || stages != 1) { throw new InvalidOperationException($"FutariGame が {games}・FutariStage が {stages} です。"); }
            Debug.Log("[FutariSceneBuilder] シーンを作り、検証しました。");
            if (Application.isBatchMode) { EditorApplication.Exit(0); }
        }

        private static void BuildStagePrefab()
        {
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (existing != null && existing.GetComponent<FutariStage>()?.Mismatch() == null) { return; }
            var root = new GameObject("FutariStage");
            try
            {
                var stage = root.AddComponent<FutariStage>();
                var book = FutariStage.Book;
                var layout = FutariStage.Layout;
                var foods = new Object[book.NodeCount];
                for (var f = 0; f < foods.Length; f++) { foods[f] = Required<Sprite>(ArtRoot + FutariArtGenerator.FoodFile(book.NodeId(f))); }
                var chefs = new Object[2 * FutariStage.Facings];
                for (var c = 0; c < 2; c++)
                {
                    for (var f = 0; f < FutariStage.Facings; f++) { chefs[(c * FutariStage.Facings) + f] = Required<Sprite>(ArtRoot + FutariArtGenerator.ChefFile(c, f)); }
                }

                var plate = Required<Sprite>(ArtRoot + FutariArtGenerator.PlateFile);
                var gauge = Required<Sprite>(ArtRoot + FutariArtGenerator.GaugeFile);
                var warnSprite = Required<Sprite>(ArtRoot + FutariArtGenerator.WarnFile);
                var cursorSprite = Required<Sprite>(ArtRoot + FutariArtGenerator.CursorFile);

                var floor = Sprite(root.transform, "Floor", Required<Sprite>(ArtRoot + FutariArtGenerator.FloorFile), Vector3.zero, FutariStage.FloorOrder, true);
                var stationRoot = Child(root.transform, "Stations");
                var n = layout.Stations.Count;
                var items = new Object[n];
                var parts = new Object[n * PlateItems.Capacity];
                var backs = new Object[n];
                var fills = new Object[n];
                var warns = new Object[n];
                for (var i = 0; i < n; i++)
                {
                    var spot = layout.Stations[i];
                    var at = StageLayout.Cell(spot.Column, spot.Row);
                    var holder = Child(stationRoot, $"Station_{i}_{spot.Kind}");
                    items[i] = Sprite(holder, "Item", plate, at, FutariStage.ItemOrder, false);
                    for (var k = 0; k < PlateItems.Capacity; k++)
                    {
                        var part = Sprite(holder, "Part" + k, (Sprite)foods[0], at + FutariStage.PartOffset(k), FutariStage.PartOrder, false);
                        part.transform.localScale = Vector3.one * FutariStage.PartScale;
                        parts[(i * PlateItems.Capacity) + k] = part;
                    }

                    var back = Sprite(holder, "GaugeBack", gauge, at + FutariStage.GaugeOffset, FutariStage.GaugeOrder, false);
                    back.transform.localScale = new Vector3(FutariStage.GaugeWidth + 0.06f, FutariStage.GaugeHeight + 0.06f, 1f);
                    back.color = new Color(0.1f, 0.08f, 0.08f, 0.9f);
                    backs[i] = back;
                    var fill = Sprite(holder, "GaugeFill", gauge, at + FutariStage.GaugeOffset, FutariStage.GaugeOrder + 1, false);
                    fill.transform.localScale = new Vector3(FutariStage.GaugeWidth, FutariStage.GaugeHeight, 1f);
                    fills[i] = fill;
                    var warn = Sprite(holder, "Warn", warnSprite, at + FutariStage.WarnOffset, FutariStage.WarnOrder, false);
                    warn.transform.localScale = Vector3.one * 0.55f;
                    warns[i] = warn;
                }

                var spawns = new[] { layout.Spawn1, layout.Spawn2 };
                var chefRenderers = new Object[2];
                var hands = new Object[2];
                var handParts = new Object[2 * PlateItems.Capacity];
                var cursors = new Object[2];
                for (var c = 0; c < 2; c++)
                {
                    var at = StageLayout.Cell(spawns[c].X, spawns[c].Y);
                    var holder = Child(root.transform, "Chef" + (c + 1));
                    chefRenderers[c] = Sprite(holder, "Body", (Sprite)chefs[c * FutariStage.Facings], at, FutariStage.ChefOrder, true);
                    var hand = Sprite(holder, "Hand", plate, at, FutariStage.HandOrder, false);
                    hand.transform.localScale = Vector3.one * 0.8f;
                    hands[c] = hand;
                    for (var k = 0; k < PlateItems.Capacity; k++)
                    {
                        var part = Sprite(holder, "HandPart" + k, (Sprite)foods[0], at + FutariStage.PartOffset(k), FutariStage.HandPartOrder, false);
                        part.transform.localScale = Vector3.one * FutariStage.PartScale;
                        handParts[(c * PlateItems.Capacity) + k] = part;
                    }

                    cursors[c] = Sprite(holder, "Cursor", cursorSprite, at, FutariStage.CursorOrder, false);
                }

                var so = new SerializedObject(stage);
                so.FindProperty("_floor").objectReferenceValue = floor;
                Assign(so.FindProperty("_items"), items);
                Assign(so.FindProperty("_parts"), parts);
                Assign(so.FindProperty("_gaugeBacks"), backs);
                Assign(so.FindProperty("_gaugeFills"), fills);
                Assign(so.FindProperty("_warns"), warns);
                Assign(so.FindProperty("_chefs"), chefRenderers);
                Assign(so.FindProperty("_hands"), hands);
                Assign(so.FindProperty("_handParts"), handParts);
                Assign(so.FindProperty("_cursors"), cursors);
                Assign(so.FindProperty("_foodSprites"), foods);
                so.FindProperty("_plateSprite").objectReferenceValue = plate;
                Assign(so.FindProperty("_chefSprites"), chefs);
                so.ApplyModifiedPropertiesWithoutUndo();
                var mismatch = stage.Mismatch();
                if (mismatch != null) { throw new InvalidOperationException("FutariStage を作れません: " + mismatch); }
                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        private static Transform Child(Transform parent, string name)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            return t;
        }

        private static SpriteRenderer Sprite(Transform parent, string name, Sprite sprite, Vector3 position, int order, bool enabled)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = position;
            var r = go.AddComponent<SpriteRenderer>();
            r.sprite = sprite;
            r.sortingOrder = order;
            r.enabled = enabled;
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
