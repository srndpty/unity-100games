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
    /// こがね商店の絵・Stage Prefab・UI 設定・シーンを作り、検証する。既にある Prefab と設定アセットは、
    /// Stage の照合（Mismatch）を通る限り上書きしない（手で調整した値を残す）。
    /// 実行：<c>unity run games/064-shopkeeper -- -executeMethod Game.Unity.Editor.KoganeSceneBuilder.Build</c>
    /// </summary>
    public static class KoganeSceneBuilder
    {
        public const string ScenePath = "Assets/Scenes/Kogane.unity";
        private const string UnityRoot = "Assets/Game/Unity/";
        private const string ArtRoot = KoganeArtGenerator.ArtDir;
        private const string PrefabPath = UnityRoot + "Prefabs/KoganeStage.prefab";
        private const string Prefix = "Kogane";

        [MenuItem("Game/Rebuild Kogane Scene")]
        public static void Build()
        {
            KoganeArtGenerator.GenerateIfMissing();
            EnsureFolder(UnityRoot + "Prefabs");
            EnsureFolder(UnityRoot + "UI");
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) == null && AssetDatabase.LoadAssetAtPath<SceneAsset>("Assets/Scenes/SampleScene.unity") != null)
            {
                var error = AssetDatabase.MoveAsset("Assets/Scenes/SampleScene.unity", ScenePath);
                if (!string.IsNullOrEmpty(error)) { throw new InvalidOperationException(error); }
            }

            WriteTextIfMissing(UnityRoot + "UI/KoganeTheme.tss", "@import url(\"unity-theme://default\");\n");
            WriteTextIfMissing(
                UnityRoot + "UI/Hud.uxml",
                "<ui:UXML xmlns:ui=\"UnityEngine.UIElements\">\n    <ui:VisualElement name=\"hud\" style=\"flex-grow: 1; position: absolute; left: 0; right: 0; top: 0; bottom: 0;\" />\n</ui:UXML>\n");
            AssetDatabase.Refresh();

            LoadOrCreate(KoganeBuildCheck.SettingsPath, ScriptableObject.CreateInstance<KoganeSettings>);
            var check = KoganeBuildCheck.Check();
            if (check != null) { throw new InvalidOperationException(check); }
            BuildStagePrefab();
            LoadOrCreate(UnityRoot + "UI/KoganePanelSettings.asset", () =>
            {
                var ps = ScriptableObject.CreateInstance<PanelSettings>();
                ps.themeStyleSheet = Required<ThemeStyleSheet>(UnityRoot + "UI/KoganeTheme.tss");
                ps.scaleMode = PanelScaleMode.ScaleWithScreenSize;
                ps.referenceResolution = new Vector2Int(1920, 1080);
                ps.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
                ps.match = 1f;
                return ps;
            });
            AssetDatabase.SaveAssets();

            // シーンを開いてからアセットを読む（OpenScene のアンロードで参照が切れるのを防ぐ）。
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var settings = Required<KoganeSettings>(KoganeBuildCheck.SettingsPath);
            var panelSettings = Required<PanelSettings>(UnityRoot + "UI/KoganePanelSettings.asset");
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.name.StartsWith(Prefix, StringComparison.Ordinal) || root.GetComponent<KoganeGame>() != null || root.GetComponent<KoganeStage>() != null)
                {
                    Object.DestroyImmediate(root);
                }
            }

            var stageObj = (GameObject)PrefabUtility.InstantiatePrefab(Required<GameObject>(PrefabPath));
            var stage = stageObj.GetComponent<KoganeStage>();
            var mismatch = stage.Mismatch();
            if (mismatch != null) { throw new InvalidOperationException("KoganeStage: " + mismatch); }

            var camera = Object.FindAnyObjectByType<Camera>();
            if (camera == null)
            {
                var camObj = new GameObject("Main Camera") { tag = "MainCamera" };
                camera = camObj.AddComponent<Camera>();
            }

            camera.orthographic = true;
            camera.orthographicSize = KoganeLayout.CameraSize;
            camera.transform.position = KoganeLayout.CameraPosition;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.10f, 0.07f, 0.05f, 1f);

            var gameObj = new GameObject(Prefix + "Game");
            var hud = gameObj.AddComponent<PanelRenderer>();
            hud.panelSettings = panelSettings;
            hud.visualTreeAsset = Required<VisualTreeAsset>(UnityRoot + "UI/Hud.uxml");
            var game = gameObj.AddComponent<KoganeGame>();
            var so = new SerializedObject(game);
            so.FindProperty("_settings").objectReferenceValue = settings;
            so.FindProperty("_hudRenderer").objectReferenceValue = hud;
            so.FindProperty("_camera").objectReferenceValue = camera;
            so.FindProperty("_stage").objectReferenceValue = stage;
            so.ApplyModifiedPropertiesWithoutUndo();
            gameObj.AddComponent<KoganeCaptureScenario>();

            EditorSceneManager.SaveScene(scene);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            PlayerSettings.companyName = "100games";
            PlayerSettings.productName = "KoganeShop";
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 720;
            PlayerSettings.resizableWindow = false;
            AssetDatabase.SaveAssets();

            var games = 0;
            var stages = 0;
            foreach (var r in scene.GetRootGameObjects())
            {
                if (r.GetComponent<KoganeGame>() != null) { games++; }
                if (r.GetComponent<KoganeStage>() != null) { stages++; }
            }

            if (games != 1 || stages != 1) { throw new InvalidOperationException($"KoganeGame が {games}・KoganeStage が {stages} です。"); }
            Debug.Log("[KoganeSceneBuilder] シーンを作り、検証しました。");
            if (Application.isBatchMode) { EditorApplication.Exit(0); }
        }

        private static void BuildStagePrefab()
        {
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (existing != null && existing.GetComponent<KoganeStage>()?.Mismatch() == null) { return; }
            var root = new GameObject("KoganeStage");
            try
            {
                var stage = root.AddComponent<KoganeStage>();
                var items = new Object[ShopConfig.ItemCount];
                for (var i = 0; i < items.Length; i++) { items[i] = Required<Sprite>(ArtRoot + KoganeArtGenerator.ItemFile(i)); }
                var customers = new Object[ShopConfig.TypeCount];
                for (var k = 0; k < customers.Length; k++) { customers[k] = Required<Sprite>(ArtRoot + KoganeArtGenerator.CustomerFile(k)); }
                var digits = new Object[KoganeStage.MaxCountDigit];
                for (var n = 0; n < digits.Length; n++) { digits[n] = Required<Sprite>(ArtRoot + KoganeArtGenerator.DigitFile(n + 1)); }

                var background = Sprite(root.transform, "Shop", Required<Sprite>(ArtRoot + KoganeArtGenerator.BackgroundFile), Vector3.zero, KoganeStage.BackgroundOrder, true);
                var keeper = Sprite(root.transform, "Keeper", Required<Sprite>(ArtRoot + KoganeArtGenerator.KeeperFile), KoganeLayout.Keeper, KoganeStage.PersonOrder, true);
                keeper.transform.localScale = Vector3.one * KoganeStage.PersonScale;

                var shelf = new GameObject("Shelf").transform;
                shelf.SetParent(root.transform, false);
                var slotItems = new Object[ShopConfig.ShelfKinds];
                var slotCounts = new Object[ShopConfig.ShelfKinds];
                for (var i = 0; i < ShopConfig.ShelfKinds; i++)
                {
                    var s = Sprite(shelf, "Slot" + i, (Sprite)items[0], KoganeLayout.Slot(i), KoganeStage.ShelfOrder, false);
                    s.transform.localScale = Vector3.one * KoganeStage.ItemScale;
                    slotItems[i] = s;
                    var c = Sprite(shelf, "Count" + i, (Sprite)digits[0], KoganeLayout.SlotCount(i), KoganeStage.CountOrder, false);
                    c.transform.localScale = Vector3.one * 0.5f;
                    slotCounts[i] = c;
                }

                var customer = Sprite(root.transform, "Customer", (Sprite)customers[0], KoganeLayout.Door, KoganeStage.PersonOrder, false);
                customer.transform.localScale = Vector3.one * KoganeStage.PersonScale;
                var hand = Sprite(root.transform, "Hand", (Sprite)items[0], KoganeLayout.Door, KoganeStage.HandOrder, false);
                hand.transform.localScale = Vector3.one * 0.9f;

                var so = new SerializedObject(stage);
                so.FindProperty("_background").objectReferenceValue = background;
                so.FindProperty("_keeper").objectReferenceValue = keeper;
                so.FindProperty("_customer").objectReferenceValue = customer;
                so.FindProperty("_hand").objectReferenceValue = hand;
                Assign(so.FindProperty("_slotItems"), slotItems);
                Assign(so.FindProperty("_slotCounts"), slotCounts);
                Assign(so.FindProperty("_itemSprites"), items);
                Assign(so.FindProperty("_customerSprites"), customers);
                Assign(so.FindProperty("_digitSprites"), digits);
                so.ApplyModifiedPropertiesWithoutUndo();
                var mismatch = stage.Mismatch();
                if (mismatch != null) { throw new InvalidOperationException("KoganeStage を作れません: " + mismatch); }
                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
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
