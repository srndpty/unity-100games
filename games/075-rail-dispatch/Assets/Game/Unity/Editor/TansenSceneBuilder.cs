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
    /// たんせん指令の絵・Stage Prefab・UI 設定・シーンを作り、検証する。既にある Prefab と設定アセットは、
    /// Stage の照合（Mismatch）を通る限り上書きしない（手で調整した値を残す）。
    /// 実行：<c>unity run games/075-rail-dispatch -- -executeMethod Game.Unity.Editor.TansenSceneBuilder.Build</c>
    /// </summary>
    public static class TansenSceneBuilder
    {
        public const string ScenePath = "Assets/Scenes/Tansen.unity";
        private const string UnityRoot = "Assets/Game/Unity/";
        public const string PrefabPath = UnityRoot + "Prefabs/TansenStage.prefab";
        private const string MaterialPath = TansenArtGenerator.ArtDir + "Unlit.mat";
        private const string Prefix = "Tansen";

        [MenuItem("Game/Rebuild Tansen Scene")]
        public static void Build()
        {
            TansenArtGenerator.GenerateIfMissing();
            EnsureFolder(UnityRoot + "Prefabs");
            EnsureFolder(UnityRoot + "UI");
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) == null && AssetDatabase.LoadAssetAtPath<SceneAsset>("Assets/Scenes/SampleScene.unity") != null)
            {
                var error = AssetDatabase.MoveAsset("Assets/Scenes/SampleScene.unity", ScenePath);
                if (!string.IsNullOrEmpty(error)) { throw new InvalidOperationException(error); }
            }

            WriteTextIfMissing(UnityRoot + "UI/TansenTheme.tss", "@import url(\"unity-theme://default\");\n");
            WriteTextIfMissing(
                UnityRoot + "UI/Hud.uxml",
                "<ui:UXML xmlns:ui=\"UnityEngine.UIElements\">\n    <ui:VisualElement name=\"hud\" style=\"flex-grow: 1; position: absolute; left: 0; right: 0; top: 0; bottom: 0;\" />\n</ui:UXML>\n");
            AssetDatabase.Refresh();

            LoadOrCreate(TansenBuildCheck.SettingsPath, ScriptableObject.CreateInstance<TansenSettings>);
            var check = TansenBuildCheck.CheckSettings();
            if (check != null) { throw new InvalidOperationException(check); }
            LoadOrCreate(MaterialPath, () => new Material(Shader.Find("Sprites/Default")));
            BuildStagePrefab();
            check = TansenBuildCheck.Check();
            if (check != null) { throw new InvalidOperationException(check); }
            LoadOrCreate(UnityRoot + "UI/TansenPanelSettings.asset", () =>
            {
                var ps = ScriptableObject.CreateInstance<PanelSettings>();
                ps.themeStyleSheet = Required<ThemeStyleSheet>(UnityRoot + "UI/TansenTheme.tss");
                ps.scaleMode = PanelScaleMode.ScaleWithScreenSize;
                ps.referenceResolution = new Vector2Int(1920, 1080);
                ps.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
                ps.match = 1f;
                return ps;
            });
            AssetDatabase.SaveAssets();

            // シーンを開いてからアセットを読む（OpenScene のアンロードで参照が切れるのを防ぐ）
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var settings = Required<TansenSettings>(TansenBuildCheck.SettingsPath);
            var panelSettings = Required<PanelSettings>(UnityRoot + "UI/TansenPanelSettings.asset");
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.name.StartsWith(Prefix, StringComparison.Ordinal) || root.GetComponent<TansenGame>() != null || root.GetComponent<TansenStage>() != null)
                {
                    Object.DestroyImmediate(root);
                }
            }

            var stageObj = (GameObject)PrefabUtility.InstantiatePrefab(Required<GameObject>(PrefabPath));
            var stage = stageObj.GetComponent<TansenStage>();
            var mismatch = stage.Mismatch();
            if (mismatch != null) { throw new InvalidOperationException("TansenStage: " + mismatch); }

            var camera = Object.FindAnyObjectByType<Camera>();
            if (camera == null)
            {
                var camObj = new GameObject("Main Camera") { tag = "MainCamera" };
                camera = camObj.AddComponent<Camera>();
            }

            camera.orthographic = true;
            camera.orthographicSize = TansenLayout.CameraSizeFor(16f / 9f);
            camera.transform.position = TansenLayout.CameraPositionFor(16f / 9f);
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.07f, 0.09f, 0.13f, 1f);

            var gameObj = new GameObject(Prefix + "Game");
            var hud = gameObj.AddComponent<PanelRenderer>();
            hud.panelSettings = panelSettings;
            hud.visualTreeAsset = Required<VisualTreeAsset>(UnityRoot + "UI/Hud.uxml");
            var game = gameObj.AddComponent<TansenGame>();
            var so = new SerializedObject(game);
            so.FindProperty("_settings").objectReferenceValue = settings;
            so.FindProperty("_hudRenderer").objectReferenceValue = hud;
            so.FindProperty("_camera").objectReferenceValue = camera;
            so.FindProperty("_stage").objectReferenceValue = stage;
            so.ApplyModifiedPropertiesWithoutUndo();
            gameObj.AddComponent<TansenCaptureScenario>();

            EditorSceneManager.SaveScene(scene);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            PlayerSettings.companyName = "100games";
            PlayerSettings.productName = "TansenDispatch";
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 720;
            PlayerSettings.resizableWindow = false;
            AssetDatabase.SaveAssets();

            var games = 0;
            var stages = 0;
            foreach (var r in scene.GetRootGameObjects())
            {
                if (r.GetComponent<TansenGame>() != null) { games++; }
                if (r.GetComponent<TansenStage>() != null) { stages++; }
            }

            if (games != 1 || stages != 1) { throw new InvalidOperationException($"TansenGame が {games}・TansenStage が {stages} です。"); }
            Debug.Log("[TansenSceneBuilder] シーンを作り、検証しました。");
            if (Application.isBatchMode) { EditorApplication.Exit(0); }
        }

        private static void BuildStagePrefab()
        {
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (existing != null && existing.GetComponent<TansenStage>()?.Mismatch() == null) { return; }
            var material = Required<Material>(MaterialPath);
            var layout = StandardLayout.Create();
            var root = new GameObject("TansenStage");
            try
            {
                var stage = root.AddComponent<TansenStage>();
                Transform Group(string name)
                {
                    var g = new GameObject(name).transform;
                    g.SetParent(root.transform, false);
                    return g;
                }

                SpriteRenderer Sprite(Transform parent, string name, Sprite sprite, int order, Vector3 at, Color color, bool enabled = true)
                {
                    var go = new GameObject(name);
                    go.transform.SetParent(parent, false);
                    go.transform.localPosition = at;
                    var r = go.AddComponent<SpriteRenderer>();
                    r.sprite = sprite;
                    r.sortingOrder = order;
                    r.color = color;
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
                    lr.numCapVertices = 0;
                    lr.numCornerVertices = 3;
                    lr.alignment = LineAlignment.TransformZ;
                    lr.positionCount = 0;
                    lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    lr.receiveShadows = false;
                    return lr;
                }

                var trackGroup = Group("Sections");
                var sections = new LineRenderer[layout.SectionCount];
                for (var s = 0; s < sections.Length; s++)
                {
                    sections[s] = Line(trackGroup, "Section_" + layout.SectionAt(s).Name, TansenStage.TrackOrder, TansenStage.TrackWidth, TansenStage.FreeColor);
                    var line = TansenStage.SectionLine(layout, s);
                    sections[s].positionCount = line.Length;
                    sections[s].SetPositions(line);
                }

                var arrowSprite = TansenArtGenerator.Load(TansenArtGenerator.ArrowFile);
                var arrowGroup = Group("Arrows");
                var arrows = new SpriteRenderer[TansenStage.GroupCount(layout)];
                for (var g = 0; g < arrows.Length; g++)
                {
                    arrows[g] = Sprite(arrowGroup, "Arrow" + g, arrowSprite, TansenStage.ArrowOrder, TansenStage.ArrowWorld(layout, g), TansenStage.ArrowColor, enabled: false);
                    arrows[g].transform.localScale = new Vector3(2.2f, 2.2f, 1f);
                }

                var plateSprite = TansenArtGenerator.Load(TansenArtGenerator.PlateFile);
                var signalGroup = Group("Signals");
                var plates = new SpriteRenderer[layout.SignalCount];
                var lamps = new SpriteRenderer[layout.SignalCount];
                for (var s = 0; s < lamps.Length; s++)
                {
                    var at = TansenStage.SignalWorld(layout, s);
                    var shown = TansenStage.ShowsSignal(layout, s);
                    var name = layout.SignalAt(s).Name;
                    plates[s] = Sprite(signalGroup, "Plate_" + name, plateSprite, TansenStage.PlateOrder, at, Color.white, shown);
                    plates[s].transform.localScale = new Vector3(1.2f, 1.2f, 1f);
                    lamps[s] = Sprite(signalGroup, "Lamp_" + name, arrowSprite, TansenStage.LampOrder, at, TansenStage.StopLamp, shown);
                    lamps[s].flipX = layout.SignalAt(s).Heading == Heading.West;
                    lamps[s].transform.localScale = new Vector3(1.05f, 1.05f, 1f);
                }

                var trainGroup = Group("Trains");
                var glows = new LineRenderer[RailConfig.MaxTrains];
                var trains = new LineRenderer[RailConfig.MaxTrains];
                var heads = new SpriteRenderer[RailConfig.MaxTrains];
                for (var t = 0; t < trains.Length; t++)
                {
                    glows[t] = Line(trainGroup, "Glow" + t, TansenStage.GlowOrder, TansenStage.GlowWidth, TansenStage.SelectedGlow);
                    glows[t].enabled = false;
                    trains[t] = Line(trainGroup, "Train" + t, TansenStage.TrainOrder, TansenStage.TrainWidth, TansenStage.TrainColors[t]);
                    trains[t].enabled = false;
                    heads[t] = Sprite(trainGroup, "Head" + t, arrowSprite, TansenStage.HeadOrder, Vector3.zero, TansenStage.TrainColors[t], enabled: false);
                    heads[t].transform.localScale = new Vector3(1.4f, 1.4f, 1f);
                }

                var markerSprite = TansenArtGenerator.Load(TansenArtGenerator.MarkerFile);
                var markerGroup = Group("Markers");
                var markerSections = TansenStage.MarkerSections(layout);
                var markers = new SpriteRenderer[markerSections.Length];
                for (var m = 0; m < markers.Length; m++)
                {
                    var section = markerSections[m];
                    markers[m] = Sprite(markerGroup, "Marker_" + layout.SectionAt(section).Name, markerSprite, TansenStage.MarkerOrder, TansenStage.MarkerWorld(layout, section), TansenStage.MarkerClear, enabled: false);
                    markers[m].transform.localScale = new Vector3(1.3f, 1.3f, 1f);
                }

                var so = new SerializedObject(stage);
                SetArray(so, "_sections", sections);
                SetArray(so, "_arrows", arrows);
                SetArray(so, "_plates", plates);
                SetArray(so, "_lamps", lamps);
                SetArray(so, "_glows", glows);
                SetArray(so, "_trains", trains);
                SetArray(so, "_heads", heads);
                SetArray(so, "_markers", markers);
                so.ApplyModifiedPropertiesWithoutUndo();

                var mismatch = stage.Mismatch();
                if (mismatch != null) { throw new InvalidOperationException("TansenStage を作れません: " + mismatch); }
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
