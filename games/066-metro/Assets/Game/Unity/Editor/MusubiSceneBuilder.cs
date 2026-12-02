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
    /// むすび線の絵・Stage Prefab・UI 設定・シーンを作り、検証する。既にある Prefab と設定アセットは、
    /// Stage の照合（Mismatch）を通る限り上書きしない（手で調整した値を残す）。
    /// 実行：<c>unity run games/066-metro -- -executeMethod Game.Unity.Editor.MusubiSceneBuilder.Build</c>
    /// </summary>
    public static class MusubiSceneBuilder
    {
        public const string ScenePath = "Assets/Scenes/Musubi.unity";
        private const string UnityRoot = "Assets/Game/Unity/";
        private const string PrefabPath = UnityRoot + "Prefabs/MusubiStage.prefab";
        private const string MaterialPath = MusubiArtGenerator.ArtDir + "Unlit.mat";
        private const string Prefix = "Musubi";

        [MenuItem("Game/Rebuild Musubi Scene")]
        public static void Build()
        {
            MusubiArtGenerator.GenerateIfMissing();
            EnsureFolder(UnityRoot + "Prefabs");
            EnsureFolder(UnityRoot + "UI");
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) == null && AssetDatabase.LoadAssetAtPath<SceneAsset>("Assets/Scenes/SampleScene.unity") != null)
            {
                var error = AssetDatabase.MoveAsset("Assets/Scenes/SampleScene.unity", ScenePath);
                if (!string.IsNullOrEmpty(error)) { throw new InvalidOperationException(error); }
            }

            WriteTextIfMissing(UnityRoot + "UI/MusubiTheme.tss", "@import url(\"unity-theme://default\");\n");
            WriteTextIfMissing(
                UnityRoot + "UI/Hud.uxml",
                "<ui:UXML xmlns:ui=\"UnityEngine.UIElements\">\n    <ui:VisualElement name=\"hud\" style=\"flex-grow: 1; position: absolute; left: 0; right: 0; top: 0; bottom: 0;\" />\n</ui:UXML>\n");
            AssetDatabase.Refresh();

            LoadOrCreate(MusubiBuildCheck.SettingsPath, ScriptableObject.CreateInstance<MusubiSettings>);
            var check = MusubiBuildCheck.Check();
            if (check != null) { throw new InvalidOperationException(check); }
            LoadOrCreate(MaterialPath, () => new Material(Shader.Find("Sprites/Default")));
            BuildStagePrefab();
            LoadOrCreate(UnityRoot + "UI/MusubiPanelSettings.asset", () =>
            {
                var ps = ScriptableObject.CreateInstance<PanelSettings>();
                ps.themeStyleSheet = Required<ThemeStyleSheet>(UnityRoot + "UI/MusubiTheme.tss");
                ps.scaleMode = PanelScaleMode.ScaleWithScreenSize;
                ps.referenceResolution = new Vector2Int(1920, 1080);
                ps.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
                ps.match = 1f;
                return ps;
            });
            AssetDatabase.SaveAssets();

            // シーンを開いてからアセットを読む（OpenScene のアンロードで参照が切れるのを防ぐ）
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var settings = Required<MusubiSettings>(MusubiBuildCheck.SettingsPath);
            var panelSettings = Required<PanelSettings>(UnityRoot + "UI/MusubiPanelSettings.asset");
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.name.StartsWith(Prefix, StringComparison.Ordinal) || root.GetComponent<MusubiGame>() != null || root.GetComponent<MusubiStage>() != null)
                {
                    Object.DestroyImmediate(root);
                }
            }

            var stageObj = (GameObject)PrefabUtility.InstantiatePrefab(Required<GameObject>(PrefabPath));
            var stage = stageObj.GetComponent<MusubiStage>();
            var mismatch = stage.Mismatch();
            if (mismatch != null) { throw new InvalidOperationException("MusubiStage: " + mismatch); }

            var camera = Object.FindAnyObjectByType<Camera>();
            if (camera == null)
            {
                var camObj = new GameObject("Main Camera") { tag = "MainCamera" };
                camera = camObj.AddComponent<Camera>();
            }

            camera.orthographic = true;
            camera.orthographicSize = MusubiLayout.CameraSizeFor(16f / 9f);
            camera.transform.position = MusubiLayout.CameraPositionFor(16f / 9f);
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.86f, 0.85f, 0.81f, 1f);

            var gameObj = new GameObject(Prefix + "Game");
            var hud = gameObj.AddComponent<PanelRenderer>();
            hud.panelSettings = panelSettings;
            hud.visualTreeAsset = Required<VisualTreeAsset>(UnityRoot + "UI/Hud.uxml");
            var game = gameObj.AddComponent<MusubiGame>();
            var so = new SerializedObject(game);
            so.FindProperty("_settings").objectReferenceValue = settings;
            so.FindProperty("_hudRenderer").objectReferenceValue = hud;
            so.FindProperty("_camera").objectReferenceValue = camera;
            so.FindProperty("_stage").objectReferenceValue = stage;
            so.ApplyModifiedPropertiesWithoutUndo();
            gameObj.AddComponent<MusubiCaptureScenario>();

            EditorSceneManager.SaveScene(scene);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            PlayerSettings.companyName = "100games";
            PlayerSettings.productName = "MusubiLine";
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 720;
            PlayerSettings.resizableWindow = false;
            AssetDatabase.SaveAssets();

            var games = 0;
            var stages = 0;
            foreach (var r in scene.GetRootGameObjects())
            {
                if (r.GetComponent<MusubiGame>() != null) { games++; }
                if (r.GetComponent<MusubiStage>() != null) { stages++; }
            }

            if (games != 1 || stages != 1) { throw new InvalidOperationException($"MusubiGame が {games}・MusubiStage が {stages} です。"); }
            Debug.Log("[MusubiSceneBuilder] シーンを作り、検証しました。");
            if (Application.isBatchMode) { EditorApplication.Exit(0); }
        }

        private static void BuildStagePrefab()
        {
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (existing != null && existing.GetComponent<MusubiStage>()?.Mismatch() == null) { return; }
            var material = Required<Material>(MaterialPath);
            var rules = MetroRules.Default;
            var root = new GameObject("MusubiStage");
            try
            {
                var stage = root.AddComponent<MusubiStage>();
                Transform Group(string name)
                {
                    var g = new GameObject(name).transform;
                    g.SetParent(root.transform, false);
                    return g;
                }

                SpriteRenderer Sprite(Transform parent, string name, Sprite sprite, int order, Vector3 at, bool enabled = true)
                {
                    var go = new GameObject(name);
                    go.transform.SetParent(parent, false);
                    go.transform.localPosition = at;
                    var r = go.AddComponent<SpriteRenderer>();
                    r.sprite = sprite;
                    r.sortingOrder = order;
                    r.enabled = enabled;
                    return r;
                }

                LineRenderer Line(Transform parent, string name, int order, float width, Color color)
                {
                    var go = new GameObject(name);
                    go.transform.SetParent(parent, false);
                    var lr = go.AddComponent<LineRenderer>();
                    lr.sharedMaterial = material;
                    lr.useWorldSpace = true;
                    lr.sortingOrder = order;
                    lr.startWidth = width;
                    lr.endWidth = width;
                    lr.startColor = color;
                    lr.endColor = color;
                    lr.numCapVertices = 6;
                    lr.numCornerVertices = 6;
                    lr.alignment = LineAlignment.TransformZ;
                    lr.positionCount = 0;
                    lr.enabled = false;
                    lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    lr.receiveShadows = false;
                    return lr;
                }

                var shapes = new Sprite[MetroConfig.Shapes];
                var riders = new Sprite[MetroConfig.Shapes];
                for (var k = 0; k < MetroConfig.Shapes; k++)
                {
                    shapes[k] = MusubiArtGenerator.Load(MusubiArtGenerator.StationFile(k));
                    riders[k] = MusubiArtGenerator.Load(MusubiArtGenerator.RiderFile(k));
                }

                var ground = Sprite(root.transform, "Ground", MusubiArtGenerator.Load(MusubiArtGenerator.GroundFile), MusubiStage.GroundOrder, Vector3.zero);

                var lineGroup = Group("Lines");
                var lines = new LineRenderer[MetroConfig.MaxLines];
                for (var k = 0; k < lines.Length; k++) { lines[k] = Line(lineGroup, "Line" + k, MusubiStage.LineOrder, MusubiStage.LineWidth, MusubiStage.LineColors[k]); }
                var preview = Line(root.transform, "Preview", MusubiStage.PreviewOrder, 0.1f, MusubiStage.PreviewOk);

                var n = rules.StationCount;
                var stationGroup = Group("Stations");
                var waitingGroup = Group("Waiting");
                var stations = new SpriteRenderer[n];
                var crowd = new LineRenderer[n];
                var waiting = new SpriteRenderer[n * MusubiStage.WaitingSlots];
                for (var s = 0; s < n; s++)
                {
                    var at = MusubiLayout.ToWorld(rules.Position(s));
                    stations[s] = Sprite(stationGroup, "Station" + s, shapes[(int)rules.ShapeOf(s)], MusubiStage.StationOrder, at);
                    crowd[s] = Line(stations[s].transform, "Crowd", MusubiStage.CrowdOrder, 0.09f, MusubiStage.CrowdColor);
                    for (var i = 0; i < MusubiStage.WaitingSlots; i++)
                    {
                        var w = Sprite(waitingGroup, $"Waiting{s}_{i}", riders[0], MusubiStage.WaitingOrder, at + MusubiStage.WaitingOffset(i), enabled: false);
                        w.color = MusubiStage.RiderColor;
                        waiting[(s * MusubiStage.WaitingSlots) + i] = w;
                    }
                }

                var trainGroup = Group("Trains");
                var trainSprite = MusubiArtGenerator.Load(MusubiArtGenerator.TrainFile);
                var trains = new SpriteRenderer[MetroConfig.MaxLines];
                var trainRiders = new SpriteRenderer[MetroConfig.MaxLines * MusubiStage.TrainSlots];
                for (var k = 0; k < trains.Length; k++)
                {
                    trains[k] = Sprite(trainGroup, "Train" + k, trainSprite, MusubiStage.TrainOrder, Vector3.zero, enabled: false);
                    trains[k].color = MusubiStage.LineColors[k];
                    for (var i = 0; i < MusubiStage.TrainSlots; i++)
                    {
                        var r = Sprite(trains[k].transform, "Rider" + i, riders[0], MusubiStage.TrainRiderOrder, MusubiStage.TrainRiderOffset(i), enabled: false);
                        r.transform.localScale = Vector3.one * MusubiStage.TrainRiderScale;
                        trainRiders[(k * MusubiStage.TrainSlots) + i] = r;
                    }
                }

                var so = new SerializedObject(stage);
                SetArray(so, "_shapeSprites", shapes);
                SetArray(so, "_riderSprites", riders);
                so.FindProperty("_ground").objectReferenceValue = ground;
                SetArray(so, "_stations", stations);
                SetArray(so, "_crowd", crowd);
                SetArray(so, "_waiting", waiting);
                SetArray(so, "_lines", lines);
                SetArray(so, "_trains", trains);
                SetArray(so, "_trainRiders", trainRiders);
                so.FindProperty("_preview").objectReferenceValue = preview;
                so.ApplyModifiedPropertiesWithoutUndo();

                var mismatch = stage.Mismatch();
                if (mismatch != null) { throw new InvalidOperationException("MusubiStage を作れません: " + mismatch); }
                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        private static void SetArray(SerializedObject so, string name, Object[] values)
        {
            var p = so.FindProperty(name);
            p.arraySize = values.Length;
            for (var i = 0; i < values.Length; i++) { p.GetArrayElementAtIndex(i).objectReferenceValue = values[i]; }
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
