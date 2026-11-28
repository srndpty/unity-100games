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
    /// はなび広場の絵・Stage Prefab・UI 設定・シーンを作り、検証する。既にある Prefab と設定アセットは、
    /// Stage の照合（Mismatch）を通る限り上書きしない（手で調整した値を残す）。
    /// 実行：<c>unity run games/056-bomberman -- -executeMethod Game.Unity.Editor.HanabiSceneBuilder.Build</c>
    /// </summary>
    public static class HanabiSceneBuilder
    {
        public const string ScenePath = "Assets/Scenes/Hanabi.unity";
        private const string UnityRoot = "Assets/Game/Unity/";
        private const string ArtRoot = HanabiArtGenerator.ArtDir;
        private const string PrefabPath = UnityRoot + "Prefabs/HanabiStage.prefab";
        private const string Prefix = "Hanabi";

        [MenuItem("Game/Rebuild Hanabi Scene")]
        public static void Build()
        {
            HanabiArtGenerator.GenerateIfMissing();
            EnsureFolder(UnityRoot + "Prefabs");
            EnsureFolder(UnityRoot + "UI");
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) == null && AssetDatabase.LoadAssetAtPath<SceneAsset>("Assets/Scenes/SampleScene.unity") != null)
            {
                var error = AssetDatabase.MoveAsset("Assets/Scenes/SampleScene.unity", ScenePath);
                if (!string.IsNullOrEmpty(error)) { throw new InvalidOperationException(error); }
            }

            WriteTextIfMissing(UnityRoot + "UI/HanabiTheme.tss", "@import url(\"unity-theme://default\");\n");
            WriteTextIfMissing(
                UnityRoot + "UI/Hud.uxml",
                "<ui:UXML xmlns:ui=\"UnityEngine.UIElements\">\n    <ui:VisualElement name=\"hud\" style=\"flex-grow: 1; position: absolute; left: 0; right: 0; top: 0; bottom: 0;\" />\n</ui:UXML>\n");
            AssetDatabase.Refresh();

            LoadOrCreate(HanabiBuildCheck.SettingsPath, ScriptableObject.CreateInstance<HanabiSettings>);
            var check = HanabiBuildCheck.Check();
            if (check != null) { throw new InvalidOperationException(check); }
            BuildStagePrefab();
            LoadOrCreate(UnityRoot + "UI/HanabiPanelSettings.asset", () =>
            {
                var ps = ScriptableObject.CreateInstance<PanelSettings>();
                ps.themeStyleSheet = Required<ThemeStyleSheet>(UnityRoot + "UI/HanabiTheme.tss");
                ps.scaleMode = PanelScaleMode.ScaleWithScreenSize;
                ps.referenceResolution = new Vector2Int(1920, 1080);
                ps.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
                ps.match = 1f;
                return ps;
            });
            AssetDatabase.SaveAssets();

            // シーンを開いてからアセットを読む（OpenScene のアンロードで参照が切れるのを防ぐ）。
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var settings = Required<HanabiSettings>(HanabiBuildCheck.SettingsPath);
            var panelSettings = Required<PanelSettings>(UnityRoot + "UI/HanabiPanelSettings.asset");
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.name.StartsWith(Prefix, StringComparison.Ordinal) || root.GetComponent<HanabiGame>() != null || root.GetComponent<HanabiStage>() != null)
                {
                    Object.DestroyImmediate(root);
                }
            }

            var stageObj = (GameObject)PrefabUtility.InstantiatePrefab(Required<GameObject>(PrefabPath));
            var stage = stageObj.GetComponent<HanabiStage>();
            var mismatch = stage.Mismatch();
            if (mismatch != null) { throw new InvalidOperationException("HanabiStage: " + mismatch); }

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
            camera.backgroundColor = new Color(0.07f, 0.06f, 0.13f, 1f);

            var gameObj = new GameObject(Prefix + "Game");
            var hud = gameObj.AddComponent<PanelRenderer>();
            hud.panelSettings = panelSettings;
            hud.visualTreeAsset = Required<VisualTreeAsset>(UnityRoot + "UI/Hud.uxml");
            var game = gameObj.AddComponent<HanabiGame>();
            var so = new SerializedObject(game);
            so.FindProperty("_settings").objectReferenceValue = settings;
            so.FindProperty("_hudRenderer").objectReferenceValue = hud;
            so.FindProperty("_camera").objectReferenceValue = camera;
            so.FindProperty("_stage").objectReferenceValue = stage;
            so.ApplyModifiedPropertiesWithoutUndo();
            gameObj.AddComponent<HanabiCaptureScenario>();

            EditorSceneManager.SaveScene(scene);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            PlayerSettings.companyName = "100games";
            PlayerSettings.productName = "HanabiPlaza";
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 720;
            PlayerSettings.resizableWindow = false;
            AssetDatabase.SaveAssets();

            var games = 0;
            var stages = 0;
            foreach (var r in scene.GetRootGameObjects())
            {
                if (r.GetComponent<HanabiGame>() != null) { games++; }
                if (r.GetComponent<HanabiStage>() != null) { stages++; }
            }

            if (games != 1 || stages != 1) { throw new InvalidOperationException($"HanabiGame が {games}・HanabiStage が {stages} です。"); }
            Debug.Log("[HanabiSceneBuilder] シーンを作り、検証しました。");
            if (Application.isBatchMode) { EditorApplication.Exit(0); }
        }

        private static void BuildStagePrefab()
        {
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (existing != null && existing.GetComponent<HanabiStage>()?.Mismatch() == null) { return; }
            var root = new GameObject("HanabiStage");
            try
            {
                var stage = root.AddComponent<HanabiStage>();
                var crate = Required<Sprite>(ArtRoot + HanabiArtGenerator.CrateFile);
                var itemFire = Required<Sprite>(ArtRoot + HanabiArtGenerator.ItemFireFile);
                var flame = Required<Sprite>(ArtRoot + HanabiArtGenerator.FlameCrossFile);
                var bombSprite = Required<Sprite>(ArtRoot + HanabiArtGenerator.BombFile);
                var n = StageLayout.CellCount;
                var blocks = new Object[n];
                var fires = new Object[n];
                var board = Sprite(root.transform, "Board", Required<Sprite>(ArtRoot + HanabiArtGenerator.BoardFile), HanabiStage.BoardCenter, HanabiStage.FloorOrder, true);
                var blockRoot = Child(root.transform, "Blocks");
                var fireRoot = Child(root.transform, "Fires");
                for (var cell = 0; cell < n; cell++)
                {
                    var at = StageLayout.WorldOfCell(cell);
                    blocks[cell] = Sprite(blockRoot, "Block_" + cell, crate, at, HanabiStage.BlockOrder, false);
                    fires[cell] = Sprite(fireRoot, "Fire_" + cell, flame, at, HanabiStage.FireOrder, false);
                }

                var bombRoot = Child(root.transform, "Bombs");
                var bombs = new Object[StageLayout.BombSlots];
                for (var i = 0; i < bombs.Length; i++) { bombs[i] = Sprite(bombRoot, "Bomb_" + i, bombSprite, Vector3.zero, HanabiStage.BombOrder, false); }

                var fighterRoot = Child(root.transform, "Fighters");
                var fighters = new Object[Match.Seats];
                for (var s = 0; s < Match.Seats; s++)
                {
                    var at = StageLayout.World(Arena.SpawnColumn(StageLayout.Width, s), Arena.SpawnRow(StageLayout.Height, s));
                    fighters[s] = Sprite(fighterRoot, "Fighter_" + s, Required<Sprite>(ArtRoot + HanabiArtGenerator.FighterFile(s)), at, HanabiStage.FighterOrder, true);
                }

                var so = new SerializedObject(stage);
                so.FindProperty("_board").objectReferenceValue = board;
                Assign(so.FindProperty("_blocks"), blocks);
                Assign(so.FindProperty("_fires"), fires);
                Assign(so.FindProperty("_bombs"), bombs);
                Assign(so.FindProperty("_fighters"), fighters);
                so.FindProperty("_pillar").objectReferenceValue = Required<Sprite>(ArtRoot + HanabiArtGenerator.PillarFile);
                so.FindProperty("_crate").objectReferenceValue = crate;
                so.FindProperty("_itemFire").objectReferenceValue = itemFire;
                so.FindProperty("_itemBomb").objectReferenceValue = Required<Sprite>(ArtRoot + HanabiArtGenerator.ItemBombFile);
                so.FindProperty("_flameCross").objectReferenceValue = flame;
                so.FindProperty("_flameH").objectReferenceValue = Required<Sprite>(ArtRoot + HanabiArtGenerator.FlameHFile);
                so.FindProperty("_flameV").objectReferenceValue = Required<Sprite>(ArtRoot + HanabiArtGenerator.FlameVFile);
                so.ApplyModifiedPropertiesWithoutUndo();
                var mismatch = stage.Mismatch();
                if (mismatch != null) { throw new InvalidOperationException("HanabiStage を作れません: " + mismatch); }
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
