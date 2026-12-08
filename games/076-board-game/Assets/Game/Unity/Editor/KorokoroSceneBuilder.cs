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
    /// ころころ双六の絵・Stage Prefab・UI 設定・シーンを作り、検証する。既にある Prefab と設定アセットは、
    /// Stage の照合（Mismatch）を通る限り上書きしない（手で調整した値を残す）。Prefab は試合の始めの表示で焼く（プレイ前から Scene ビューで見える）。
    /// 実行：<c>unity run games/076-board-game -- -executeMethod Game.Unity.Editor.KorokoroSceneBuilder.Build</c>
    /// </summary>
    public static class KorokoroSceneBuilder
    {
        public const string ScenePath = "Assets/Scenes/Korokoro.unity";
        private const string UnityRoot = "Assets/Game/Unity/";
        public const string PrefabPath = UnityRoot + "Prefabs/KorokoroStage.prefab";
        private const string Prefix = "Korokoro";

        public static readonly Color Background = new(0.07f, 0.09f, 0.12f, 1f);

        [MenuItem("Game/Rebuild Korokoro Scene")]
        public static void Build()
        {
            KorokoroArtGenerator.GenerateIfMissing();
            EnsureFolder(UnityRoot + "Prefabs");
            EnsureFolder(UnityRoot + "UI");
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) == null && AssetDatabase.LoadAssetAtPath<SceneAsset>("Assets/Scenes/SampleScene.unity") != null)
            {
                var error = AssetDatabase.MoveAsset("Assets/Scenes/SampleScene.unity", ScenePath);
                if (!string.IsNullOrEmpty(error)) { throw new InvalidOperationException(error); }
            }

            WriteTextIfMissing(UnityRoot + "UI/KorokoroTheme.tss", "@import url(\"unity-theme://default\");\n");
            WriteTextIfMissing(
                UnityRoot + "UI/Hud.uxml",
                "<ui:UXML xmlns:ui=\"UnityEngine.UIElements\">\n    <ui:VisualElement name=\"hud\" style=\"flex-grow: 1; position: absolute; left: 0; right: 0; top: 0; bottom: 0;\" />\n</ui:UXML>\n");
            AssetDatabase.Refresh();

            LoadOrCreate(KorokoroBuildCheck.SettingsPath, ScriptableObject.CreateInstance<KorokoroSettings>);
            var check = KorokoroBuildCheck.CheckSettings();
            if (check != null) { throw new InvalidOperationException(check); }
            BuildStagePrefab();
            check = KorokoroBuildCheck.Check();
            if (check != null) { throw new InvalidOperationException(check); }
            LoadOrCreate(UnityRoot + "UI/KorokoroPanelSettings.asset", () =>
            {
                var ps = ScriptableObject.CreateInstance<PanelSettings>();
                ps.themeStyleSheet = Required<ThemeStyleSheet>(UnityRoot + "UI/KorokoroTheme.tss");
                ps.scaleMode = PanelScaleMode.ScaleWithScreenSize;
                ps.referenceResolution = new Vector2Int(1920, 1080);
                ps.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
                ps.match = 1f;
                return ps;
            });
            AssetDatabase.SaveAssets();

            // シーンを開いてからアセットを読む（OpenScene のアンロードで参照が切れるのを防ぐ）
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var settings = Required<KorokoroSettings>(KorokoroBuildCheck.SettingsPath);
            var panelSettings = Required<PanelSettings>(UnityRoot + "UI/KorokoroPanelSettings.asset");
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.name.StartsWith(Prefix, StringComparison.Ordinal) || root.GetComponent<KorokoroGame>() != null || root.GetComponent<KorokoroStage>() != null)
                {
                    Object.DestroyImmediate(root);
                }
            }

            var stageObj = (GameObject)PrefabUtility.InstantiatePrefab(Required<GameObject>(PrefabPath));
            var stage = stageObj.GetComponent<KorokoroStage>();
            var mismatch = stage.Mismatch();
            if (mismatch != null) { throw new InvalidOperationException("KorokoroStage: " + mismatch); }

            var camera = Object.FindAnyObjectByType<Camera>();
            if (camera == null)
            {
                var camObj = new GameObject("Main Camera") { tag = "MainCamera" };
                camera = camObj.AddComponent<Camera>();
            }

            camera.orthographic = true;
            camera.orthographicSize = KorokoroLayout.CameraSizeFor(16f / 9f);
            camera.transform.position = KorokoroLayout.CameraPositionFor(16f / 9f);
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Background;

            var gameObj = new GameObject(Prefix + "Game");
            var hud = gameObj.AddComponent<PanelRenderer>();
            hud.panelSettings = panelSettings;
            hud.visualTreeAsset = Required<VisualTreeAsset>(UnityRoot + "UI/Hud.uxml");
            var game = gameObj.AddComponent<KorokoroGame>();
            var so = new SerializedObject(game);
            so.FindProperty("_settings").objectReferenceValue = settings;
            so.FindProperty("_hudRenderer").objectReferenceValue = hud;
            so.FindProperty("_camera").objectReferenceValue = camera;
            so.FindProperty("_stage").objectReferenceValue = stage;
            so.ApplyModifiedPropertiesWithoutUndo();
            gameObj.AddComponent<KorokoroCaptureScenario>();

            EditorSceneManager.SaveScene(scene);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            PlayerSettings.companyName = "100games";
            PlayerSettings.productName = "KorokoroSugoroku";
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 720;
            PlayerSettings.resizableWindow = false;
            AssetDatabase.SaveAssets();

            var games = 0;
            var stages = 0;
            foreach (var r in scene.GetRootGameObjects())
            {
                if (r.GetComponent<KorokoroGame>() != null) { games++; }
                if (r.GetComponent<KorokoroStage>() != null) { stages++; }
            }

            if (games != 1 || stages != 1) { throw new InvalidOperationException($"KorokoroGame が {games}・KorokoroStage が {stages} です。"); }
            Debug.Log("[KorokoroSceneBuilder] シーンを作り、検証しました。");
            if (Application.isBatchMode) { EditorApplication.Exit(0); }
        }

        private static void BuildStagePrefab()
        {
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (existing != null && existing.GetComponent<KorokoroStage>()?.Mismatch() == null) { return; }
            var board = StandardBoard.Create();
            var tileSprite = KorokoroArtGenerator.Load(KorokoroArtGenerator.TileFile);
            var discSprite = KorokoroArtGenerator.Load(KorokoroArtGenerator.DiscFile);
            var ringSprite = KorokoroArtGenerator.Load(KorokoroArtGenerator.RingFile);
            var root = new GameObject("KorokoroStage");
            try
            {
                var stage = root.AddComponent<KorokoroStage>();
                Transform Group(string name)
                {
                    var g = new GameObject(name).transform;
                    g.SetParent(root.transform, false);
                    return g;
                }

                SpriteRenderer Sprite(Transform parent, string name, Sprite sprite, int order, Vector3 at, Color color, float scale)
                {
                    var go = new GameObject(name);
                    go.transform.SetParent(parent, false);
                    go.transform.localPosition = at;
                    go.transform.localScale = new Vector3(scale, scale, 1f);
                    var r = go.AddComponent<SpriteRenderer>();
                    r.sprite = sprite;
                    r.sortingOrder = order;
                    r.color = color;
                    return r;
                }

                var boardGroup = Group("Board");
                var center = KorokoroLayout.FieldCenter;
                var boardBase = Sprite(boardGroup, "Base", tileSprite, KorokoroStage.BaseOrder, new Vector3(center.x, center.y, 0f), KorokoroStage.BaseColor, 1f);
                boardBase.transform.localScale = new Vector3(KorokoroLayout.FieldWidth - 0.1f, KorokoroLayout.FieldHeight - 0.1f, 1f);
                var tiles = new SpriteRenderer[board.Count];
                for (var s = 0; s < tiles.Length; s++)
                {
                    tiles[s] = Sprite(boardGroup, $"Square{s:00}_{board.KindAt(s)}", tileSprite, KorokoroStage.TileOrder, KorokoroLayout.SquareWorld(board, s), KorokoroStage.TileColor(board.KindAt(s)), KorokoroStage.TileScale);
                }

                var landGlow = Sprite(boardGroup, "LandGlow", tileSprite, KorokoroStage.GlowOrder, KorokoroLayout.SquareWorld(board, 0), KorokoroStage.LandGlow, KorokoroStage.GlowScale);

                var pieceGroup = Group("Pieces");
                var moverGlow = Sprite(pieceGroup, "MoverRing", ringSprite, KorokoroStage.MoverOrder, Vector3.zero, KorokoroStage.MoverGlow, KorokoroStage.MoverScale);
                var pieces = new SpriteRenderer[PartyConfig.Players];
                for (var p = 0; p < pieces.Length; p++)
                {
                    pieces[p] = Sprite(pieceGroup, "Piece" + p, discSprite, KorokoroStage.PieceOrder, KorokoroStage.PieceWorld(board, 0, p), KorokoroStage.SeatColors[p], KorokoroStage.PieceScale);
                }

                var you = Sprite(pieceGroup, "YouRing", ringSprite, KorokoroStage.YouOrder, KorokoroStage.PieceWorld(board, 0, 0), KorokoroStage.YouColor, KorokoroStage.YouScale);

                var dieGroup = Group("Die");
                var die = Sprite(dieGroup, "Body", tileSprite, KorokoroStage.DieOrder, KorokoroLayout.InnerCenter, KorokoroStage.NormalDie, KorokoroStage.DieScale);
                var pips = new SpriteRenderer[KorokoroStage.Pips];
                for (var i = 0; i < pips.Length; i++)
                {
                    pips[i] = Sprite(dieGroup, "Pip" + i, discSprite, KorokoroStage.PipOrder, KorokoroLayout.InnerCenter + KorokoroStage.PipOffset(i), KorokoroStage.PipColor, KorokoroStage.PipScale);
                }

                stage.Assign(boardBase, tiles, landGlow, moverGlow, pieces, you, die, pips);
                stage.ShowStart(board);
                var mismatch = stage.Mismatch();
                if (mismatch != null) { throw new InvalidOperationException("KorokoroStage を作れません: " + mismatch); }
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
