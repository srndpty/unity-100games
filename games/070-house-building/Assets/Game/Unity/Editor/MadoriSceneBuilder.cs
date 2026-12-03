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
    /// 間取り工房の絵・Stage Prefab・UI 設定・シーンを作り、検証する。既にある Prefab と設定アセットは、
    /// Stage の照合（Mismatch）を通る限り上書きしない（手で調整した値を残す）。
    /// 実行：<c>unity run games/070-house-building -- -executeMethod Game.Unity.Editor.MadoriSceneBuilder.Build</c>
    /// </summary>
    public static class MadoriSceneBuilder
    {
        public const string ScenePath = "Assets/Scenes/Madori.unity";
        private const string UnityRoot = "Assets/Game/Unity/";
        public const string PrefabPath = UnityRoot + "Prefabs/MadoriStage.prefab";

        /// <summary>
        /// Stage の床・家具・辺・印の層の初期表示の Mesh（タイトルの家を焼いたもの）。1 つのアセットに 4 つ持つ。
        /// メインのアセットは Unity がファイル名に改名するので最初の層（床）とし、残りは層の名前の副アセットで探す。
        /// </summary>
        public const string PreviewPath = UnityRoot + "Prefabs/MadoriStagePreview.asset";
        private const string MaterialPath = MadoriArtGenerator.ArtDir + "Atlas.mat";
        private const string Prefix = "Madori";

        [MenuItem("Game/Rebuild Madori Scene")]
        public static void Build()
        {
            MadoriArtGenerator.GenerateIfMissing();
            EnsureFolder(UnityRoot + "Prefabs");
            EnsureFolder(UnityRoot + "UI");
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) == null && AssetDatabase.LoadAssetAtPath<SceneAsset>("Assets/Scenes/SampleScene.unity") != null)
            {
                var error = AssetDatabase.MoveAsset("Assets/Scenes/SampleScene.unity", ScenePath);
                if (!string.IsNullOrEmpty(error)) { throw new InvalidOperationException(error); }
            }

            WriteTextIfMissing(UnityRoot + "UI/MadoriTheme.tss", "@import url(\"unity-theme://default\");\n");
            WriteTextIfMissing(
                UnityRoot + "UI/Hud.uxml",
                "<ui:UXML xmlns:ui=\"UnityEngine.UIElements\">\n    <ui:VisualElement name=\"hud\" style=\"flex-grow: 1; position: absolute; left: 0; right: 0; top: 0; bottom: 0;\" />\n</ui:UXML>\n");
            AssetDatabase.Refresh();

            LoadOrCreate(MadoriBuildCheck.SettingsPath, ScriptableObject.CreateInstance<MadoriSettings>);
            var check = MadoriBuildCheck.Check();
            if (check != null) { throw new InvalidOperationException(check); }
            var material = LoadOrCreate(MaterialPath, () => new Material(Shader.Find("Sprites/Default")));
            material.mainTexture = MadoriArtGenerator.LoadAtlas();
            EditorUtility.SetDirty(material);
            BuildStagePrefab();
            BakeStartPreview(Required<MadoriSettings>(MadoriBuildCheck.SettingsPath));
            LoadOrCreate(UnityRoot + "UI/MadoriPanelSettings.asset", () =>
            {
                var ps = ScriptableObject.CreateInstance<PanelSettings>();
                ps.themeStyleSheet = Required<ThemeStyleSheet>(UnityRoot + "UI/MadoriTheme.tss");
                ps.scaleMode = PanelScaleMode.ScaleWithScreenSize;
                ps.referenceResolution = new Vector2Int(1920, 1080);
                ps.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
                ps.match = 1f;
                return ps;
            });
            AssetDatabase.SaveAssets();

            // シーンを開いてからアセットを読む（OpenScene のアンロードで参照が切れるのを防ぐ）
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var settings = Required<MadoriSettings>(MadoriBuildCheck.SettingsPath);
            var panelSettings = Required<PanelSettings>(UnityRoot + "UI/MadoriPanelSettings.asset");
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.name.StartsWith(Prefix, StringComparison.Ordinal) || root.GetComponent<MadoriGame>() != null || root.GetComponent<MadoriStage>() != null)
                {
                    Object.DestroyImmediate(root);
                }
            }

            var stageObj = (GameObject)PrefabUtility.InstantiatePrefab(Required<GameObject>(PrefabPath));
            var stage = stageObj.GetComponent<MadoriStage>();
            var mismatch = stage.Mismatch();
            if (mismatch != null) { throw new InvalidOperationException("MadoriStage: " + mismatch); }

            var camera = Object.FindAnyObjectByType<Camera>();
            if (camera == null)
            {
                var camObj = new GameObject("Main Camera") { tag = "MainCamera" };
                camera = camObj.AddComponent<Camera>();
            }

            camera.orthographic = true;
            camera.orthographicSize = MadoriLayout.CameraSizeFor(16f / 9f);
            camera.transform.position = MadoriLayout.CameraPositionFor(16f / 9f);
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.20f, 0.27f, 0.18f, 1f);

            var gameObj = new GameObject(Prefix + "Game");
            var hud = gameObj.AddComponent<PanelRenderer>();
            hud.panelSettings = panelSettings;
            hud.visualTreeAsset = Required<VisualTreeAsset>(UnityRoot + "UI/Hud.uxml");
            var game = gameObj.AddComponent<MadoriGame>();
            var so = new SerializedObject(game);
            so.FindProperty("_settings").objectReferenceValue = settings;
            so.FindProperty("_hudRenderer").objectReferenceValue = hud;
            so.FindProperty("_camera").objectReferenceValue = camera;
            so.FindProperty("_stage").objectReferenceValue = stage;
            so.ApplyModifiedPropertiesWithoutUndo();
            gameObj.AddComponent<MadoriCaptureScenario>();

            EditorSceneManager.SaveScene(scene);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            PlayerSettings.companyName = "100games";
            PlayerSettings.productName = "MadoriKobo";
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 720;
            PlayerSettings.resizableWindow = false;
            AssetDatabase.SaveAssets();

            var games = 0;
            var stages = 0;
            foreach (var r in scene.GetRootGameObjects())
            {
                if (r.GetComponent<MadoriGame>() != null) { games++; }
                if (r.GetComponent<MadoriStage>() != null) { stages++; }
            }

            if (games != 1 || stages != 1) { throw new InvalidOperationException($"MadoriGame が {games}・MadoriStage が {stages} です。"); }
            Debug.Log("[MadoriSceneBuilder] シーンを作り、検証しました。");
            if (Application.isBatchMode) { EditorApplication.Exit(0); }
        }

        private static void BuildStagePrefab()
        {
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (existing != null && existing.GetComponent<MadoriStage>()?.Mismatch() == null) { return; }
            var material = Required<Material>(MaterialPath);
            var root = new GameObject("MadoriStage");
            try
            {
                var stage = root.AddComponent<MadoriStage>();
                var ground = new GameObject("Ground").AddComponent<SpriteRenderer>();
                ground.transform.SetParent(root.transform, false);
                ground.sprite = MadoriArtGenerator.LoadGround();
                ground.sortingOrder = MadoriStage.GroundOrder;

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

                var floors = Layer("Floors", MadoriStage.FloorOrder, MadoriStage.FloorCapacity);
                var furniture = Layer("Furniture", MadoriStage.FurnitureOrder, MadoriStage.FurnitureCapacity);
                var edges = Layer("Edges", MadoriStage.EdgeOrder, MadoriStage.EdgeCapacity);
                var marks = Layer("Marks", MadoriStage.MarkOrder, MadoriStage.MarkCapacity);

                var so = new SerializedObject(stage);
                so.FindProperty("_ground").objectReferenceValue = ground;
                so.FindProperty("_floors").objectReferenceValue = floors;
                so.FindProperty("_furniture").objectReferenceValue = furniture;
                so.FindProperty("_edges").objectReferenceValue = edges;
                so.FindProperty("_marks").objectReferenceValue = marks;
                so.ApplyModifiedPropertiesWithoutUndo();

                var mismatch = stage.Mismatch();
                if (mismatch != null) { throw new InvalidOperationException("MadoriStage を作れません: " + mismatch); }
                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// タイトルの家（設定アセットの規則で、ふたり暮らしの設計図を建てたもの）を Stage の各層に描き、描いた四角形だけを
        /// <see cref="PreviewPath"/> の Mesh に写して Prefab の MeshFilter から指す。プレイ前の Scene ビューで家が見える（068）。
        /// 生成物なので毎回焼き直す（Mesh は名前で探して中身を入れ替え、参照の GUID を保つ）。
        /// </summary>
        public static void BakeStartPreview(MadoriSettings settings)
        {
            var house = MadoriGame.TitleHouse(Game.Core.HouseRules.Create(settings.ToConfig()));
            var root = PrefabUtility.LoadPrefabContents(PrefabPath);
            try
            {
                var stage = root.GetComponent<MadoriStage>();
                stage.Show(house, null);
                var layers = new[] { stage.Floors, stage.Furniture, stage.Edges, stage.Marks };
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
