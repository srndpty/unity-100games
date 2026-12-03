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
    /// ゆらぎの野の絵・Stage Prefab・UI 設定・シーンを作り、検証する。既にある Prefab と設定アセットは、
    /// Stage の照合（Mismatch）を通る限り上書きしない（手で調整した値を残す）。
    /// 実行：<c>unity run games/071-ecosystem -- -executeMethod Game.Unity.Editor.YuragiSceneBuilder.Build</c>
    /// </summary>
    public static class YuragiSceneBuilder
    {
        public const string ScenePath = "Assets/Scenes/Yuragi.unity";
        private const string UnityRoot = "Assets/Game/Unity/";
        public const string PrefabPath = UnityRoot + "Prefabs/YuragiStage.prefab";

        /// <summary>
        /// Stage の 3 層の初期表示の Mesh（試合の始めの状態を焼いたもの）。1 つのアセットに 3 つ持つ。
        /// メインのアセットは Unity がファイル名に改名するので最初の層（草）とし、残りは層の名前の副アセットで探す。
        /// </summary>
        public const string PreviewPath = UnityRoot + "Prefabs/YuragiStagePreview.asset";
        private const string MaterialPath = YuragiArtGenerator.ArtDir + "Atlas.mat";
        private const string Prefix = "Yuragi";

        /// <summary>Prefab に焼く初期表示のシード。</summary>
        public const int PreviewSeed = 1;

        [MenuItem("Game/Rebuild Yuragi Scene")]
        public static void Build()
        {
            YuragiArtGenerator.GenerateIfMissing();
            EnsureFolder(UnityRoot + "Prefabs");
            EnsureFolder(UnityRoot + "UI");
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) == null && AssetDatabase.LoadAssetAtPath<SceneAsset>("Assets/Scenes/SampleScene.unity") != null)
            {
                var error = AssetDatabase.MoveAsset("Assets/Scenes/SampleScene.unity", ScenePath);
                if (!string.IsNullOrEmpty(error)) { throw new InvalidOperationException(error); }
            }

            WriteTextIfMissing(UnityRoot + "UI/YuragiTheme.tss", "@import url(\"unity-theme://default\");\n");
            WriteTextIfMissing(
                UnityRoot + "UI/Hud.uxml",
                "<ui:UXML xmlns:ui=\"UnityEngine.UIElements\">\n    <ui:VisualElement name=\"hud\" style=\"flex-grow: 1; position: absolute; left: 0; right: 0; top: 0; bottom: 0;\" />\n</ui:UXML>\n");
            AssetDatabase.Refresh();

            LoadOrCreate(YuragiBuildCheck.SettingsPath, ScriptableObject.CreateInstance<YuragiSettings>);
            var check = YuragiBuildCheck.Check();
            if (check != null) { throw new InvalidOperationException(check); }
            var material = LoadOrCreate(MaterialPath, () => new Material(Shader.Find("Sprites/Default")));
            material.mainTexture = YuragiArtGenerator.LoadAtlas();
            EditorUtility.SetDirty(material);
            BuildStagePrefab();
            BakeStartPreview(Required<YuragiSettings>(YuragiBuildCheck.SettingsPath));
            LoadOrCreate(UnityRoot + "UI/YuragiPanelSettings.asset", () =>
            {
                var ps = ScriptableObject.CreateInstance<PanelSettings>();
                ps.themeStyleSheet = Required<ThemeStyleSheet>(UnityRoot + "UI/YuragiTheme.tss");
                ps.scaleMode = PanelScaleMode.ScaleWithScreenSize;
                ps.referenceResolution = new Vector2Int(1920, 1080);
                ps.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
                ps.match = 1f;
                return ps;
            });
            AssetDatabase.SaveAssets();

            // シーンを開いてからアセットを読む（OpenScene のアンロードで参照が切れるのを防ぐ）
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var settings = Required<YuragiSettings>(YuragiBuildCheck.SettingsPath);
            var panelSettings = Required<PanelSettings>(UnityRoot + "UI/YuragiPanelSettings.asset");
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.name.StartsWith(Prefix, StringComparison.Ordinal) || root.GetComponent<YuragiGame>() != null || root.GetComponent<YuragiStage>() != null)
                {
                    Object.DestroyImmediate(root);
                }
            }

            var stageObj = (GameObject)PrefabUtility.InstantiatePrefab(Required<GameObject>(PrefabPath));
            var stage = stageObj.GetComponent<YuragiStage>();
            var mismatch = stage.Mismatch();
            if (mismatch != null) { throw new InvalidOperationException("YuragiStage: " + mismatch); }

            var camera = Object.FindAnyObjectByType<Camera>();
            if (camera == null)
            {
                var camObj = new GameObject("Main Camera") { tag = "MainCamera" };
                camera = camObj.AddComponent<Camera>();
            }

            camera.orthographic = true;
            camera.orthographicSize = YuragiLayout.CameraSizeFor(16f / 9f);
            camera.transform.position = YuragiLayout.CameraPositionFor(16f / 9f);
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.07f, 0.09f, 0.07f, 1f);

            var gameObj = new GameObject(Prefix + "Game");
            var hud = gameObj.AddComponent<PanelRenderer>();
            hud.panelSettings = panelSettings;
            hud.visualTreeAsset = Required<VisualTreeAsset>(UnityRoot + "UI/Hud.uxml");
            var game = gameObj.AddComponent<YuragiGame>();
            var so = new SerializedObject(game);
            so.FindProperty("_settings").objectReferenceValue = settings;
            so.FindProperty("_hudRenderer").objectReferenceValue = hud;
            so.FindProperty("_camera").objectReferenceValue = camera;
            so.FindProperty("_stage").objectReferenceValue = stage;
            so.ApplyModifiedPropertiesWithoutUndo();
            gameObj.AddComponent<YuragiCaptureScenario>();

            EditorSceneManager.SaveScene(scene);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            PlayerSettings.companyName = "100games";
            PlayerSettings.productName = "YuragiField";
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 720;
            PlayerSettings.resizableWindow = false;
            AssetDatabase.SaveAssets();

            var games = 0;
            var stages = 0;
            foreach (var r in scene.GetRootGameObjects())
            {
                if (r.GetComponent<YuragiGame>() != null) { games++; }
                if (r.GetComponent<YuragiStage>() != null) { stages++; }
            }

            if (games != 1 || stages != 1) { throw new InvalidOperationException($"YuragiGame が {games}・YuragiStage が {stages} です。"); }
            Debug.Log("[YuragiSceneBuilder] シーンを作り、検証しました。");
            if (Application.isBatchMode) { EditorApplication.Exit(0); }
        }

        private static void BuildStagePrefab()
        {
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (existing != null && existing.GetComponent<YuragiStage>()?.Mismatch() == null) { return; }
            var material = Required<Material>(MaterialPath);
            var root = new GameObject("YuragiStage");
            try
            {
                var stage = root.AddComponent<YuragiStage>();
                var ground = new GameObject("Ground").AddComponent<SpriteRenderer>();
                ground.transform.SetParent(root.transform, false);
                ground.sprite = YuragiArtGenerator.LoadGround();
                ground.sortingOrder = YuragiStage.GroundOrder;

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

                var cells = YuragiStage.CellCount;
                var grass = Layer("Grass", YuragiStage.GrassOrder, cells);
                var animals = Layer("Animals", YuragiStage.AnimalOrder, cells * YuragiStage.AnimalsPerCell);
                var marks = Layer("Marks", YuragiStage.MarkOrder, YuragiStage.MarkCapacity);

                var so = new SerializedObject(stage);
                so.FindProperty("_ground").objectReferenceValue = ground;
                so.FindProperty("_grass").objectReferenceValue = grass;
                so.FindProperty("_animals").objectReferenceValue = animals;
                so.FindProperty("_marks").objectReferenceValue = marks;
                so.ApplyModifiedPropertiesWithoutUndo();

                var mismatch = stage.Mismatch();
                if (mismatch != null) { throw new InvalidOperationException("YuragiStage を作れません: " + mismatch); }
                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// 試合の始めの状態（設定アセットの規則と既定の開始設定、シード 1）を Stage の 3 層に描き、
        /// 描いた四角形だけを <see cref="PreviewPath"/> の Mesh に写して Prefab の MeshFilter から指す。プレイ前の Scene ビューで配置が見える（068）。
        /// 生成物なので毎回焼き直す（Mesh は名前で探して中身を入れ替え、参照の GUID を保つ）。
        /// </summary>
        public static void BakeStartPreview(YuragiSettings settings)
        {
            var config = settings.ToConfig();
            var eco = Game.Core.Ecosystem.Create(config, Game.Core.EcoSetup.Default(config, PreviewSeed));
            var root = PrefabUtility.LoadPrefabContents(PrefabPath);
            try
            {
                var stage = root.GetComponent<YuragiStage>();
                stage.ShowStart(eco);
                var layers = new[] { stage.Grass, stage.Animals, stage.Marks };
                for (var i = 0; i < layers.Length; i++) { layers[i].BakeInto(PreviewMesh(layers[i].name, i == 0)); }

                AssetDatabase.SaveAssets();
                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static Mesh PreviewMesh(string layer, bool main)
        {
            var existing = AssetDatabase.LoadMainAssetAtPath(PreviewPath);
            if (main)
            {
                if (existing is Mesh first) { return first; }
                if (existing != null) { throw new InvalidOperationException($"{PreviewPath} のメインのアセットが Mesh ではありません"); }
                var created = new Mesh { name = layer };
                AssetDatabase.CreateAsset(created, PreviewPath);
                return created;
            }

            foreach (var o in AssetDatabase.LoadAllAssetRepresentationsAtPath(PreviewPath))
            {
                if (o is Mesh m && m.name == layer) { return m; }
            }

            var mesh = new Mesh { name = layer };
            AssetDatabase.AddObjectToAsset(mesh, PreviewPath);
            return mesh;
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
