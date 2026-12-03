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
    /// 灯火の三夜の絵・Stage Prefab・UI 設定・シーンを作り、検証する。既にある Prefab と設定アセットは、
    /// Stage の照合（Mismatch）を通る限り上書きしない（手で調整した値を残す）。
    /// 実行：<c>unity run games/069-survival-crafting -- -executeMethod Game.Unity.Editor.TomoshibiSceneBuilder.Build</c>
    /// </summary>
    public static class TomoshibiSceneBuilder
    {
        public const string ScenePath = "Assets/Scenes/Tomoshibi.unity";
        private const string UnityRoot = "Assets/Game/Unity/";
        public const string PrefabPath = UnityRoot + "Prefabs/TomoshibiStage.prefab";

        /// <summary>
        /// Stage の物と印の層の初期表示の Mesh（試合の始めの状態を焼いたもの）。1 つのアセットに 2 つ持つ。
        /// メインのアセットは Unity がファイル名に改名するので最初の層（物）とし、残りは層の名前の副アセットで探す。
        /// </summary>
        public const string PreviewPath = UnityRoot + "Prefabs/TomoshibiStagePreview.asset";
        private const string MaterialPath = TomoshibiArtGenerator.ArtDir + "Atlas.mat";
        private const string Prefix = "Tomoshibi";

        [MenuItem("Game/Rebuild Tomoshibi Scene")]
        public static void Build()
        {
            TomoshibiArtGenerator.GenerateIfMissing();
            EnsureFolder(UnityRoot + "Prefabs");
            EnsureFolder(UnityRoot + "UI");
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) == null && AssetDatabase.LoadAssetAtPath<SceneAsset>("Assets/Scenes/SampleScene.unity") != null)
            {
                var error = AssetDatabase.MoveAsset("Assets/Scenes/SampleScene.unity", ScenePath);
                if (!string.IsNullOrEmpty(error)) { throw new InvalidOperationException(error); }
            }

            WriteTextIfMissing(UnityRoot + "UI/TomoshibiTheme.tss", "@import url(\"unity-theme://default\");\n");
            WriteTextIfMissing(
                UnityRoot + "UI/Hud.uxml",
                "<ui:UXML xmlns:ui=\"UnityEngine.UIElements\">\n    <ui:VisualElement name=\"hud\" style=\"flex-grow: 1; position: absolute; left: 0; right: 0; top: 0; bottom: 0;\" />\n</ui:UXML>\n");
            AssetDatabase.Refresh();

            LoadOrCreate(TomoshibiBuildCheck.SettingsPath, ScriptableObject.CreateInstance<TomoshibiSettings>);
            var check = TomoshibiBuildCheck.Check();
            if (check != null) { throw new InvalidOperationException(check); }
            var material = LoadOrCreate(MaterialPath, () => new Material(Shader.Find("Sprites/Default")));
            material.mainTexture = TomoshibiArtGenerator.LoadAtlas();
            EditorUtility.SetDirty(material);
            BuildStagePrefab();
            BakeStartPreview(Required<TomoshibiSettings>(TomoshibiBuildCheck.SettingsPath));
            LoadOrCreate(UnityRoot + "UI/TomoshibiPanelSettings.asset", () =>
            {
                var ps = ScriptableObject.CreateInstance<PanelSettings>();
                ps.themeStyleSheet = Required<ThemeStyleSheet>(UnityRoot + "UI/TomoshibiTheme.tss");
                ps.scaleMode = PanelScaleMode.ScaleWithScreenSize;
                ps.referenceResolution = new Vector2Int(1920, 1080);
                ps.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
                ps.match = 1f;
                return ps;
            });
            AssetDatabase.SaveAssets();

            // シーンを開いてからアセットを読む（OpenScene のアンロードで参照が切れるのを防ぐ）
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var settings = Required<TomoshibiSettings>(TomoshibiBuildCheck.SettingsPath);
            var panelSettings = Required<PanelSettings>(UnityRoot + "UI/TomoshibiPanelSettings.asset");
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.name.StartsWith(Prefix, StringComparison.Ordinal) || root.GetComponent<TomoshibiGame>() != null || root.GetComponent<TomoshibiStage>() != null)
                {
                    Object.DestroyImmediate(root);
                }
            }

            var stageObj = (GameObject)PrefabUtility.InstantiatePrefab(Required<GameObject>(PrefabPath));
            var stage = stageObj.GetComponent<TomoshibiStage>();
            var mismatch = stage.Mismatch();
            if (mismatch != null) { throw new InvalidOperationException("TomoshibiStage: " + mismatch); }

            var camera = Object.FindAnyObjectByType<Camera>();
            if (camera == null)
            {
                var camObj = new GameObject("Main Camera") { tag = "MainCamera" };
                camera = camObj.AddComponent<Camera>();
            }

            camera.orthographic = true;
            camera.orthographicSize = TomoshibiLayout.CameraSizeFor(16f / 9f);
            camera.transform.position = TomoshibiLayout.CameraPositionFor(16f / 9f);
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.05f, 0.06f, 0.08f, 1f);

            var gameObj = new GameObject(Prefix + "Game");
            var hud = gameObj.AddComponent<PanelRenderer>();
            hud.panelSettings = panelSettings;
            hud.visualTreeAsset = Required<VisualTreeAsset>(UnityRoot + "UI/Hud.uxml");
            var game = gameObj.AddComponent<TomoshibiGame>();
            var so = new SerializedObject(game);
            so.FindProperty("_settings").objectReferenceValue = settings;
            so.FindProperty("_hudRenderer").objectReferenceValue = hud;
            so.FindProperty("_camera").objectReferenceValue = camera;
            so.FindProperty("_stage").objectReferenceValue = stage;
            so.ApplyModifiedPropertiesWithoutUndo();
            gameObj.AddComponent<TomoshibiCaptureScenario>();

            EditorSceneManager.SaveScene(scene);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            PlayerSettings.companyName = "100games";
            PlayerSettings.productName = "TomoshibiNights";
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 720;
            PlayerSettings.resizableWindow = false;
            AssetDatabase.SaveAssets();

            var games = 0;
            var stages = 0;
            foreach (var r in scene.GetRootGameObjects())
            {
                if (r.GetComponent<TomoshibiGame>() != null) { games++; }
                if (r.GetComponent<TomoshibiStage>() != null) { stages++; }
            }

            if (games != 1 || stages != 1) { throw new InvalidOperationException($"TomoshibiGame が {games}・TomoshibiStage が {stages} です。"); }
            Debug.Log("[TomoshibiSceneBuilder] シーンを作り、検証しました。");
            if (Application.isBatchMode) { EditorApplication.Exit(0); }
        }

        private static void BuildStagePrefab()
        {
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (existing != null && existing.GetComponent<TomoshibiStage>()?.Mismatch() == null) { return; }
            var material = Required<Material>(MaterialPath);
            var root = new GameObject("TomoshibiStage");
            try
            {
                var stage = root.AddComponent<TomoshibiStage>();
                var ground = new GameObject("Ground").AddComponent<SpriteRenderer>();
                ground.transform.SetParent(root.transform, false);
                ground.sprite = TomoshibiArtGenerator.LoadGround();
                ground.sortingOrder = TomoshibiStage.GroundOrder;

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

                var things = Layer("Things", TomoshibiStage.ThingOrder, TomoshibiStage.ThingCapacity);
                var darkGo = new GameObject("Darkness");
                darkGo.transform.SetParent(root.transform, false);
                darkGo.AddComponent<MeshFilter>();
                var dr = darkGo.AddComponent<MeshRenderer>();
                dr.sharedMaterial = material;
                dr.sortingOrder = TomoshibiStage.DarknessOrder;
                dr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                dr.receiveShadows = false;
                var darkness = darkGo.AddComponent<DarknessLayer>();
                var marks = Layer("Marks", TomoshibiStage.MarkOrder, TomoshibiStage.MarkCapacity);

                var so = new SerializedObject(stage);
                so.FindProperty("_ground").objectReferenceValue = ground;
                so.FindProperty("_things").objectReferenceValue = things;
                so.FindProperty("_darkness").objectReferenceValue = darkness;
                so.FindProperty("_marks").objectReferenceValue = marks;
                so.ApplyModifiedPropertiesWithoutUndo();

                var mismatch = stage.Mismatch();
                if (mismatch != null) { throw new InvalidOperationException("TomoshibiStage を作れません: " + mismatch); }
                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// 試合の始めの状態（設定アセットの規則、シード 0。採集物と開始位置はシードに依らない）を Stage の物と印の層に描き、
        /// 描いた四角形だけを <see cref="PreviewPath"/> の Mesh に写して Prefab の MeshFilter から指す。プレイ前の Scene ビューで配置が見える。
        /// 闇の層は始め（昼）には何も描かないので焼かない。生成物なので毎回焼き直す（Mesh は名前で探して中身を入れ替え、参照の GUID を保つ）。
        /// </summary>
        public static void BakeStartPreview(TomoshibiSettings settings)
        {
            var run = new Game.Core.SurvivalRun(Game.Core.SurvivalRules.Create(settings.ToConfig()), 0);
            var root = PrefabUtility.LoadPrefabContents(PrefabPath);
            try
            {
                var stage = root.GetComponent<TomoshibiStage>();
                stage.ShowStart(run);
                var layers = new[] { stage.Things, stage.Marks };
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
