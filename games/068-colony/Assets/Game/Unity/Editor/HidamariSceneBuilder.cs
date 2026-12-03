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
    /// ひだまり開拓地の絵・Stage Prefab・UI 設定・シーンを作り、検証する。既にある Prefab と設定アセットは、
    /// Stage の照合（Mismatch）を通る限り上書きしない（手で調整した値を残す）。
    /// 実行：<c>unity run games/068-colony -- -executeMethod Game.Unity.Editor.HidamariSceneBuilder.Build</c>
    /// </summary>
    public static class HidamariSceneBuilder
    {
        public const string ScenePath = "Assets/Scenes/Hidamari.unity";
        private const string UnityRoot = "Assets/Game/Unity/";
        public const string PrefabPath = UnityRoot + "Prefabs/HidamariStage.prefab";

        /// <summary>
        /// Stage の 4 層の初期表示の Mesh（試合の始めの状態を焼いたもの）。1 つのアセットに 4 つ持つ。
        /// メインのアセットは Unity がファイル名に改名するので最初の層（設備）とし、残りは層の名前の副アセットで探す。
        /// </summary>
        public const string PreviewPath = UnityRoot + "Prefabs/HidamariStagePreview.asset";
        private const string MaterialPath = HidamariArtGenerator.ArtDir + "Atlas.mat";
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
            var material = LoadOrCreate(MaterialPath, () => new Material(Shader.Find("Sprites/Default")));
            material.mainTexture = HidamariArtGenerator.LoadAtlas();
            EditorUtility.SetDirty(material);
            BuildStagePrefab();
            BakeStartPreview(Required<HidamariSettings>(HidamariBuildCheck.SettingsPath));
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

            // シーンを開いてからアセットを読む（OpenScene のアンロードで参照が切れるのを防ぐ）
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
            camera.orthographicSize = HidamariLayout.CameraSizeFor(16f / 9f);
            camera.transform.position = HidamariLayout.CameraPositionFor(16f / 9f);
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.08f, 0.10f, 0.08f, 1f);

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
            PlayerSettings.productName = "HidamariColony";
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
            var material = Required<Material>(MaterialPath);
            var root = new GameObject("HidamariStage");
            try
            {
                var stage = root.AddComponent<HidamariStage>();
                var ground = new GameObject("Ground").AddComponent<SpriteRenderer>();
                ground.transform.SetParent(root.transform, false);
                ground.sprite = HidamariArtGenerator.LoadGround();
                ground.sortingOrder = HidamariStage.GroundOrder;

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

                var cells = HidamariStage.CellCount;
                var structures = Layer("Structures", HidamariStage.StructureOrder, cells * HidamariStage.StructuresPerCell);
                var things = Layer("Things", HidamariStage.ThingOrder, HidamariStage.ThingCapacity);
                var night = Layer("Night", HidamariStage.NightOrder, cells);
                var marks = Layer("Marks", HidamariStage.MarkOrder, cells * HidamariStage.MarksPerCell);

                var so = new SerializedObject(stage);
                so.FindProperty("_ground").objectReferenceValue = ground;
                so.FindProperty("_structures").objectReferenceValue = structures;
                so.FindProperty("_things").objectReferenceValue = things;
                so.FindProperty("_night").objectReferenceValue = night;
                so.FindProperty("_marks").objectReferenceValue = marks;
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

        /// <summary>
        /// 試合の始めの状態（設定アセットの規則、シード 0。木・初期の山・住民の位置はシードに依らない）を Stage の 4 層に描き、
        /// 描いた四角形だけを <see cref="PreviewPath"/> の Mesh に写して Prefab の MeshFilter から指す。プレイ前の Scene ビューで配置が見える。
        /// 生成物なので毎回焼き直す（Mesh は名前で探して中身を入れ替え、参照の GUID を保つ）。
        /// </summary>
        public static void BakeStartPreview(HidamariSettings settings)
        {
            var run = new Game.Core.ColonyRun(Game.Core.ColonyRules.Create(settings.ToConfig()), 0);
            var root = PrefabUtility.LoadPrefabContents(PrefabPath);
            try
            {
                var stage = root.GetComponent<HidamariStage>();
                stage.ShowStart(run);
                var layers = new[] { stage.Structures, stage.Things, stage.Night, stage.Marks };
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
