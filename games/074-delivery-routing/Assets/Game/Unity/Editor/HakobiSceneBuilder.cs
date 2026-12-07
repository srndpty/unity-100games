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
    /// はこびルートの絵・Stage Prefab・UI 設定・シーンを作り、検証する。既にある Prefab と設定アセットは、
    /// Stage の照合（Mismatch）を通る限り上書きしない（手で調整した値を残す）。
    /// 実行：<c>unity run games/074-delivery-routing -- -executeMethod Game.Unity.Editor.HakobiSceneBuilder.Build</c>
    /// </summary>
    public static class HakobiSceneBuilder
    {
        public const string ScenePath = "Assets/Scenes/Hakobi.unity";
        private const string UnityRoot = "Assets/Game/Unity/";
        public const string PrefabPath = UnityRoot + "Prefabs/HakobiStage.prefab";
        private const string MaterialPath = HakobiArtGenerator.ArtDir + "Unlit.mat";
        private const string Prefix = "Hakobi";

        [MenuItem("Game/Rebuild Hakobi Scene")]
        public static void Build()
        {
            HakobiArtGenerator.GenerateIfMissing();
            EnsureFolder(UnityRoot + "Prefabs");
            EnsureFolder(UnityRoot + "UI");
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) == null && AssetDatabase.LoadAssetAtPath<SceneAsset>("Assets/Scenes/SampleScene.unity") != null)
            {
                var error = AssetDatabase.MoveAsset("Assets/Scenes/SampleScene.unity", ScenePath);
                if (!string.IsNullOrEmpty(error)) { throw new InvalidOperationException(error); }
            }

            WriteTextIfMissing(UnityRoot + "UI/HakobiTheme.tss", "@import url(\"unity-theme://default\");\n");
            WriteTextIfMissing(
                UnityRoot + "UI/Hud.uxml",
                "<ui:UXML xmlns:ui=\"UnityEngine.UIElements\">\n    <ui:VisualElement name=\"hud\" style=\"flex-grow: 1; position: absolute; left: 0; right: 0; top: 0; bottom: 0;\" />\n</ui:UXML>\n");
            AssetDatabase.Refresh();

            LoadOrCreate(HakobiBuildCheck.SettingsPath, ScriptableObject.CreateInstance<HakobiSettings>);
            // 設定だけを先に検証し、欠けた・道路網と食い違う Prefab は作り直してから全体を検証する
            var check = HakobiBuildCheck.CheckSettings();
            if (check != null) { throw new InvalidOperationException(check); }
            LoadOrCreate(MaterialPath, () => new Material(Shader.Find("Sprites/Default")));
            BuildStagePrefab();
            check = HakobiBuildCheck.Check();
            if (check != null) { throw new InvalidOperationException(check); }
            LoadOrCreate(UnityRoot + "UI/HakobiPanelSettings.asset", () =>
            {
                var ps = ScriptableObject.CreateInstance<PanelSettings>();
                ps.themeStyleSheet = Required<ThemeStyleSheet>(UnityRoot + "UI/HakobiTheme.tss");
                ps.scaleMode = PanelScaleMode.ScaleWithScreenSize;
                ps.referenceResolution = new Vector2Int(1920, 1080);
                ps.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
                ps.match = 1f;
                return ps;
            });
            AssetDatabase.SaveAssets();

            // シーンを開いてからアセットを読む（OpenScene のアンロードで参照が切れるのを防ぐ）
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var settings = Required<HakobiSettings>(HakobiBuildCheck.SettingsPath);
            var panelSettings = Required<PanelSettings>(UnityRoot + "UI/HakobiPanelSettings.asset");
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.name.StartsWith(Prefix, StringComparison.Ordinal) || root.GetComponent<HakobiGame>() != null || root.GetComponent<HakobiStage>() != null)
                {
                    Object.DestroyImmediate(root);
                }
            }

            var stageObj = (GameObject)PrefabUtility.InstantiatePrefab(Required<GameObject>(PrefabPath));
            var stage = stageObj.GetComponent<HakobiStage>();
            var mismatch = stage.Mismatch();
            if (mismatch != null) { throw new InvalidOperationException("HakobiStage: " + mismatch); }

            var camera = Object.FindAnyObjectByType<Camera>();
            if (camera == null)
            {
                var camObj = new GameObject("Main Camera") { tag = "MainCamera" };
                camera = camObj.AddComponent<Camera>();
            }

            camera.orthographic = true;
            camera.orthographicSize = HakobiLayout.CameraSizeFor(16f / 9f);
            camera.transform.position = HakobiLayout.CameraPositionFor(16f / 9f);
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.82f, 0.81f, 0.77f, 1f);

            var gameObj = new GameObject(Prefix + "Game");
            var hud = gameObj.AddComponent<PanelRenderer>();
            hud.panelSettings = panelSettings;
            hud.visualTreeAsset = Required<VisualTreeAsset>(UnityRoot + "UI/Hud.uxml");
            var game = gameObj.AddComponent<HakobiGame>();
            var so = new SerializedObject(game);
            so.FindProperty("_settings").objectReferenceValue = settings;
            so.FindProperty("_hudRenderer").objectReferenceValue = hud;
            so.FindProperty("_camera").objectReferenceValue = camera;
            so.FindProperty("_stage").objectReferenceValue = stage;
            so.ApplyModifiedPropertiesWithoutUndo();
            gameObj.AddComponent<HakobiCaptureScenario>();

            EditorSceneManager.SaveScene(scene);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            PlayerSettings.companyName = "100games";
            PlayerSettings.productName = "HakobiRoute";
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 720;
            PlayerSettings.resizableWindow = false;
            AssetDatabase.SaveAssets();

            var games = 0;
            var stages = 0;
            foreach (var r in scene.GetRootGameObjects())
            {
                if (r.GetComponent<HakobiGame>() != null) { games++; }
                if (r.GetComponent<HakobiStage>() != null) { stages++; }
            }

            if (games != 1 || stages != 1) { throw new InvalidOperationException($"HakobiGame が {games}・HakobiStage が {stages} です。"); }
            Debug.Log("[HakobiSceneBuilder] シーンを作り、検証しました。");
            if (Application.isBatchMode) { EditorApplication.Exit(0); }
        }

        private static void BuildStagePrefab()
        {
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (existing != null && existing.GetComponent<HakobiStage>()?.Mismatch() == null) { return; }
            var material = Required<Material>(MaterialPath);
            var map = StandardMap.Create();
            var root = new GameObject("HakobiStage");
            try
            {
                var stage = root.AddComponent<HakobiStage>();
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
                    lr.numCapVertices = 4;
                    lr.numCornerVertices = 4;
                    lr.alignment = LineAlignment.TransformZ;
                    lr.positionCount = 0;
                    lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    lr.receiveShadows = false;
                    return lr;
                }

                var ground = Sprite(root.transform, "Ground", HakobiArtGenerator.Load(HakobiArtGenerator.GroundFile), HakobiStage.GroundOrder, Vector3.zero);

                var roadGroup = Group("Roads");
                var closureSprite = HakobiArtGenerator.Load(HakobiArtGenerator.ClosureFile);
                var roads = new LineRenderer[map.Roads.Count];
                var closures = new SpriteRenderer[map.Roads.Count];
                for (var r = 0; r < roads.Length; r++)
                {
                    roads[r] = Line(roadGroup, "Road" + r, HakobiStage.RoadOrder, HakobiStage.RoadWidth, HakobiStage.RoadColor);
                    roads[r].positionCount = 2;
                    roads[r].SetPosition(0, HakobiStage.NodeWorld(map, map.Roads[r].A));
                    roads[r].SetPosition(1, HakobiStage.NodeWorld(map, map.Roads[r].B));
                    closures[r] = Sprite(roadGroup, "Closure" + r, closureSprite, HakobiStage.ClosureOrder, HakobiStage.RoadMiddle(map, r), enabled: false);
                }

                var depot = HakobiArtGenerator.Load(HakobiArtGenerator.DepotFile);
                var customer = HakobiArtGenerator.Load(HakobiArtGenerator.CustomerFile);
                var siteGroup = Group("Sites");
                var sites = new SpriteRenderer[map.SiteCount];
                for (var s = 0; s < sites.Length; s++)
                {
                    sites[s] = Sprite(siteGroup, map.IsDepot(s) ? "Depot" + s : "Customer" + s, map.IsDepot(s) ? depot : customer, HakobiStage.SiteOrder, HakobiStage.NodeWorld(map, map.NodeOfSite(s)));
                }

                var routeGroup = Group("Routes");
                var truckGroup = Group("Trucks");
                var truck = HakobiArtGenerator.Load(HakobiArtGenerator.TruckFile);
                var routes = new LineRenderer[RoutingConfig.MaxVehicles];
                var trucks = new SpriteRenderer[RoutingConfig.MaxVehicles];
                for (var v = 0; v < routes.Length; v++)
                {
                    routes[v] = Line(routeGroup, "Route" + v, HakobiStage.RouteOrder, HakobiStage.RouteWidth, HakobiStage.VehicleColors[v]);
                    routes[v].enabled = false;
                    trucks[v] = Sprite(truckGroup, "Truck" + v, truck, HakobiStage.TruckOrder, Vector3.zero, enabled: false);
                    trucks[v].color = HakobiStage.VehicleColors[v];
                }

                var parcelGroup = Group("Parcels");
                var parcel = HakobiArtGenerator.Load(HakobiArtGenerator.ParcelFile);
                var parcels = new SpriteRenderer[RoutingConfig.MaxOrders];
                for (var o = 0; o < parcels.Length; o++) { parcels[o] = Sprite(parcelGroup, "Parcel" + o, parcel, HakobiStage.ParcelOrder, Vector3.zero, enabled: false); }

                var so = new SerializedObject(stage);
                so.FindProperty("_ground").objectReferenceValue = ground;
                SetArray(so, "_roads", roads);
                SetArray(so, "_closures", closures);
                SetArray(so, "_sites", sites);
                so.FindProperty("_depotSprite").objectReferenceValue = depot;
                so.FindProperty("_customerSprite").objectReferenceValue = customer;
                SetArray(so, "_routes", routes);
                SetArray(so, "_trucks", trucks);
                SetArray(so, "_parcels", parcels);
                so.ApplyModifiedPropertiesWithoutUndo();

                var mismatch = stage.Mismatch();
                if (mismatch != null) { throw new InvalidOperationException("HakobiStage を作れません: " + mismatch); }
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
