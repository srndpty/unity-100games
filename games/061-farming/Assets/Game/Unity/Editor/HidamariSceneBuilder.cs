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
    /// ひだまり農園の絵・Stage Prefab・UI 設定・シーンを作り、検証する。既にある Prefab と設定アセットは、
    /// Stage の照合（Mismatch）を通る限り上書きしない（手で調整した値を残す）。
    /// 実行：<c>unity run games/061-farming -- -executeMethod Game.Unity.Editor.HidamariSceneBuilder.Build</c>
    /// </summary>
    public static class HidamariSceneBuilder
    {
        public const string ScenePath = "Assets/Scenes/Hidamari.unity";
        private const string UnityRoot = "Assets/Game/Unity/";
        private const string ArtRoot = HidamariArtGenerator.ArtDir;
        private const string PrefabPath = UnityRoot + "Prefabs/HidamariStage.prefab";
        private const string Prefix = "Hidamari";

        [MenuItem("Game/Rebuild Hidamari Scene")]
        public static void Build()
        {
            HidamariArtGenerator.GenerateIfMissing();
            EnsureFolder(UnityRoot + "Prefabs");
            EnsureFolder(UnityRoot + "UI");
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) == null && AssetDatabase.LoadAssetAtPath<SceneAsset>("Assets/Scenes/SampleScene.unity") != null)
            {
                var error = AssetDatabase.MoveAsset("Assets/Scenes/SampleScene.unity", ScenePath);
                if (!string.IsNullOrEmpty(error)) { throw new InvalidOperationException(error); }
            }

            WriteTextIfMissing(UnityRoot + "UI/HidamariTheme.tss", "@import url(\"unity-theme://default\");\n");
            WriteTextIfMissing(
                UnityRoot + "UI/Hud.uxml",
                "<ui:UXML xmlns:ui=\"UnityEngine.UIElements\">\n    <ui:VisualElement name=\"hud\" style=\"flex-grow: 1; position: absolute; left: 0; right: 0; top: 0; bottom: 0;\" />\n</ui:UXML>\n");
            AssetDatabase.Refresh();

            LoadOrCreate(HidamariBuildCheck.SettingsPath, ScriptableObject.CreateInstance<HidamariSettings>);
            var check = HidamariBuildCheck.Check();
            if (check != null) { throw new InvalidOperationException(check); }
            BuildStagePrefab();
            LoadOrCreate(UnityRoot + "UI/HidamariPanelSettings.asset", () =>
            {
                var ps = ScriptableObject.CreateInstance<PanelSettings>();
                ps.themeStyleSheet = Required<ThemeStyleSheet>(UnityRoot + "UI/HidamariTheme.tss");
                ps.scaleMode = PanelScaleMode.ScaleWithScreenSize;
                ps.referenceResolution = new Vector2Int(1920, 1080);
                ps.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
                ps.match = 1f;
                return ps;
            });
            AssetDatabase.SaveAssets();

            // シーンを開いてからアセットを読む（OpenScene のアンロードで参照が切れるのを防ぐ）。
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var settings = Required<HidamariSettings>(HidamariBuildCheck.SettingsPath);
            var panelSettings = Required<PanelSettings>(UnityRoot + "UI/HidamariPanelSettings.asset");
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.name.StartsWith(Prefix, StringComparison.Ordinal) || root.GetComponent<HidamariGame>() != null || root.GetComponent<HidamariStage>() != null)
                {
                    Object.DestroyImmediate(root);
                }
            }

            var stageObj = (GameObject)PrefabUtility.InstantiatePrefab(Required<GameObject>(PrefabPath));
            var stage = stageObj.GetComponent<HidamariStage>();
            var mismatch = stage.Mismatch();
            if (mismatch != null) { throw new InvalidOperationException("HidamariStage: " + mismatch); }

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
            camera.backgroundColor = new Color(0.10f, 0.08f, 0.05f, 1f);

            var gameObj = new GameObject(Prefix + "Game");
            var hud = gameObj.AddComponent<PanelRenderer>();
            hud.panelSettings = panelSettings;
            hud.visualTreeAsset = Required<VisualTreeAsset>(UnityRoot + "UI/Hud.uxml");
            var game = gameObj.AddComponent<HidamariGame>();
            var so = new SerializedObject(game);
            so.FindProperty("_settings").objectReferenceValue = settings;
            so.FindProperty("_hudRenderer").objectReferenceValue = hud;
            so.FindProperty("_camera").objectReferenceValue = camera;
            so.FindProperty("_stage").objectReferenceValue = stage;
            so.ApplyModifiedPropertiesWithoutUndo();
            gameObj.AddComponent<HidamariCaptureScenario>();

            EditorSceneManager.SaveScene(scene);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            PlayerSettings.companyName = "100games";
            PlayerSettings.productName = "HidamariFarm";
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 720;
            PlayerSettings.resizableWindow = false;
            AssetDatabase.SaveAssets();

            var games = 0;
            var stages = 0;
            foreach (var r in scene.GetRootGameObjects())
            {
                if (r.GetComponent<HidamariGame>() != null) { games++; }
                if (r.GetComponent<HidamariStage>() != null) { stages++; }
            }

            if (games != 1 || stages != 1) { throw new InvalidOperationException($"HidamariGame が {games}・HidamariStage が {stages} です。"); }
            Debug.Log("[HidamariSceneBuilder] シーンを作り、検証しました。");
            if (Application.isBatchMode) { EditorApplication.Exit(0); }
        }

        private static void BuildStagePrefab()
        {
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (existing != null && existing.GetComponent<HidamariStage>()?.Mismatch() == null) { return; }
            var root = new GameObject("HidamariStage");
            try
            {
                var stage = root.AddComponent<HidamariStage>();
                var tilled = Required<Sprite>(ArtRoot + HidamariArtGenerator.TilledFile);
                var cropSprites = new Object[FarmConfig.CropCount * HidamariStage.Stages];
                for (var c = 0; c < FarmConfig.CropCount; c++)
                {
                    for (var s = 0; s < HidamariStage.Stages; s++) { cropSprites[(c * HidamariStage.Stages) + s] = Required<Sprite>(ArtRoot + HidamariArtGenerator.CropFile(c, s)); }
                }

                var farmerSprites = new Object[4];
                foreach (Dir d in Enum.GetValues(typeof(Dir))) { farmerSprites[(int)d] = Required<Sprite>(ArtRoot + HidamariArtGenerator.FarmerFile(d)); }

                var ground = Sprite(root.transform, "Ground", Required<Sprite>(ArtRoot + HidamariArtGenerator.GroundFile), StageLayout.MapCenter, HidamariStage.GroundOrder, true);
                var soilRoot = Child(root.transform, "Soils");
                var cropRoot = Child(root.transform, "Crops");
                var n = HidamariStage.FieldIndices.Count;
                var soils = new Object[n];
                var crops = new Object[n];
                for (var i = 0; i < n; i++)
                {
                    var index = HidamariStage.FieldIndices[i];
                    var at = StageLayout.World(index % FarmMap.Width, index / FarmMap.Width);
                    soils[i] = Sprite(soilRoot, "Soil_" + index, tilled, at, HidamariStage.SoilOrder, false);
                    crops[i] = Sprite(cropRoot, "Crop_" + index, (Sprite)cropSprites[0], at, HidamariStage.CropOrder, false);
                }

                var cursor = Sprite(root.transform, "Cursor", Required<Sprite>(ArtRoot + HidamariArtGenerator.CursorFile), Vector3.zero, HidamariStage.CursorOrder, false);
                var farmer = Sprite(root.transform, "Farmer", (Sprite)farmerSprites[(int)Dir.Down], StageLayout.World(FarmMap.StartX, FarmMap.StartY), HidamariStage.FarmerOrder, true);

                var so = new SerializedObject(stage);
                so.FindProperty("_ground").objectReferenceValue = ground;
                Assign(so.FindProperty("_soils"), soils);
                Assign(so.FindProperty("_crops"), crops);
                so.FindProperty("_farmer").objectReferenceValue = farmer;
                so.FindProperty("_cursor").objectReferenceValue = cursor;
                so.FindProperty("_tilled").objectReferenceValue = tilled;
                so.FindProperty("_wet").objectReferenceValue = Required<Sprite>(ArtRoot + HidamariArtGenerator.WetFile);
                Assign(so.FindProperty("_cropSprites"), cropSprites);
                Assign(so.FindProperty("_farmerSprites"), farmerSprites);
                so.ApplyModifiedPropertiesWithoutUndo();
                var mismatch = stage.Mismatch();
                if (mismatch != null) { throw new InvalidOperationException("HidamariStage を作れません: " + mismatch); }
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
