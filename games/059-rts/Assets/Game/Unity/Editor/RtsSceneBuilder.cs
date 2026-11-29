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
    /// 砂礫の砦の絵・Stage Prefab・UI 設定・シーンを作り、検証する。既にある Prefab と設定アセットは、Stage の照合を通る限り上書きしない。
    /// 実行：<c>unity run games/059-rts -- -executeMethod Game.Unity.Editor.RtsSceneBuilder.Build</c>
    /// </summary>
    public static class RtsSceneBuilder
    {
        public const string ScenePath = "Assets/Scenes/Rts.unity";
        private const string UnityRoot = "Assets/Game/Unity/";
        private const string ArtRoot = RtsArtGenerator.ArtDir;
        public const string PrefabPath = UnityRoot + "Prefabs/RtsStage.prefab";
        private const string Prefix = "Rts";

        [MenuItem("Game/Rebuild Rts Scene")]
        public static void Build()
        {
            RtsArtGenerator.GenerateIfMissing();
            EnsureFolder(UnityRoot + "Prefabs");
            EnsureFolder(UnityRoot + "UI");
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) == null && AssetDatabase.LoadAssetAtPath<SceneAsset>("Assets/Scenes/SampleScene.unity") != null)
            {
                var error = AssetDatabase.MoveAsset("Assets/Scenes/SampleScene.unity", ScenePath);
                if (!string.IsNullOrEmpty(error)) { throw new InvalidOperationException(error); }
            }

            WriteTextIfMissing(UnityRoot + "UI/RtsTheme.tss", "@import url(\"unity-theme://default\");\n");
            WriteTextIfMissing(
                UnityRoot + "UI/Hud.uxml",
                "<ui:UXML xmlns:ui=\"UnityEngine.UIElements\">\n    <ui:VisualElement name=\"hud\" style=\"flex-grow: 1; position: absolute; left: 0; right: 0; top: 0; bottom: 0;\" />\n</ui:UXML>\n");
            AssetDatabase.Refresh();

            LoadOrCreate(RtsBuildCheck.SettingsPath, ScriptableObject.CreateInstance<RtsSettings>);
            var check = RtsBuildCheck.Check();
            if (check != null) { throw new InvalidOperationException(check); }
            BuildStagePrefab();
            LoadOrCreate(UnityRoot + "UI/RtsPanelSettings.asset", () =>
            {
                var ps = ScriptableObject.CreateInstance<PanelSettings>();
                ps.themeStyleSheet = Required<ThemeStyleSheet>(UnityRoot + "UI/RtsTheme.tss");
                ps.scaleMode = PanelScaleMode.ScaleWithScreenSize;
                ps.referenceResolution = new Vector2Int(1920, 1080);
                ps.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
                ps.match = 1f;
                return ps;
            });
            AssetDatabase.SaveAssets();

            // シーンを開いてからアセットを読む（OpenScene のアンロードで参照が切れるのを防ぐ）。
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var settings = Required<RtsSettings>(RtsBuildCheck.SettingsPath);
            var panelSettings = Required<PanelSettings>(UnityRoot + "UI/RtsPanelSettings.asset");
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.name.StartsWith(Prefix, StringComparison.Ordinal) || root.GetComponent<RtsGame>() != null || root.GetComponent<RtsStage>() != null)
                {
                    Object.DestroyImmediate(root);
                }
            }

            var stageObj = (GameObject)PrefabUtility.InstantiatePrefab(Required<GameObject>(PrefabPath));
            var stage = stageObj.GetComponent<RtsStage>();
            var mismatch = stage.Mismatch();
            if (mismatch != null) { throw new InvalidOperationException("RtsStage: " + mismatch); }

            var camera = Object.FindAnyObjectByType<Camera>();
            if (camera == null)
            {
                var camObj = new GameObject("Main Camera") { tag = "MainCamera" };
                camera = camObj.AddComponent<Camera>();
            }

            camera.orthographic = true;
            camera.orthographicSize = RtsLayout.CameraSize;
            camera.transform.position = RtsLayout.CameraPosition;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.05f, 0.06f, 0.07f, 1f);

            var gameObj = new GameObject(Prefix + "Game");
            var hud = gameObj.AddComponent<PanelRenderer>();
            hud.panelSettings = panelSettings;
            hud.visualTreeAsset = Required<VisualTreeAsset>(UnityRoot + "UI/Hud.uxml");
            var game = gameObj.AddComponent<RtsGame>();
            var so = new SerializedObject(game);
            so.FindProperty("_settings").objectReferenceValue = settings;
            so.FindProperty("_hudRenderer").objectReferenceValue = hud;
            so.FindProperty("_camera").objectReferenceValue = camera;
            so.FindProperty("_stage").objectReferenceValue = stage;
            so.ApplyModifiedPropertiesWithoutUndo();
            gameObj.AddComponent<RtsCaptureScenario>();

            EditorSceneManager.SaveScene(scene);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            PlayerSettings.companyName = "100games";
            PlayerSettings.productName = "SandstoneKeep";
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.defaultScreenWidth = 1600;
            PlayerSettings.defaultScreenHeight = 900;
            PlayerSettings.resizableWindow = false;
            AssetDatabase.SaveAssets();

            var games = 0;
            var stages = 0;
            foreach (var r in scene.GetRootGameObjects())
            {
                if (r.GetComponent<RtsGame>() != null) { games++; }
                if (r.GetComponent<RtsStage>() != null) { stages++; }
            }

            if (games != 1 || stages != 1) { throw new InvalidOperationException($"RtsGame が {games}・RtsStage が {stages} です。"); }
            Debug.Log("[RtsSceneBuilder] シーンを作り、検証しました。");
            if (Application.isBatchMode) { EditorApplication.Exit(0); }
        }

        private static void BuildStagePrefab()
        {
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (existing != null && existing.GetComponent<RtsStage>()?.Mismatch() == null) { return; }
            var root = new GameObject("RtsStage");
            try
            {
                var stage = root.AddComponent<RtsStage>();
                var terrain = Sprite(root.transform, "Terrain", Art(RtsArtGenerator.TerrainFile), new Vector3(RtsLayout.MapLeft + (RtsLayout.MapWidth / 2f), RtsLayout.MapBottom + (RtsLayout.MapHeight / 2f), 0f), RtsStage.TerrainOrder);
                var map = MapData.Default;
                var nodeGroup = Group(root.transform, "Nodes");
                var nodes = new Object[map.Resources.Count];
                for (var i = 0; i < nodes.Length; i++)
                {
                    var (x, y, kind) = map.Resources[i];
                    nodes[i] = Sprite(nodeGroup, $"Node_{i}_{x}_{y}", Art(kind == ResourceKind.Ore ? RtsArtGenerator.OreFile : RtsArtGenerator.WoodFile), RtsLayout.Center(new CellRect(x, y, 1, 1)), RtsStage.NodeOrder);
                }

                var buildings = Pool(root.transform, "Buildings", "Building_", RtsStage.BuildingSlots, Art(RtsArtGenerator.BuildingFile(0, BuildingKind.Base)), RtsStage.BuildingOrder);
                var buildingBars = Pool(root.transform, "BuildingBars", "BuildingBar_", RtsStage.BuildingSlots, Art(RtsArtGenerator.DotFile), RtsStage.BarOrder);
                var rings = Pool(root.transform, "Rings", "Ring_", RtsStage.RingSlots, Art(RtsArtGenerator.RingFile), RtsStage.RingOrder);
                var units = Pool(root.transform, "Units", "Unit_", RtsStage.UnitSlots, Art(RtsArtGenerator.UnitFile(0, UnitKind.Worker)), RtsStage.UnitOrder);
                var unitBars = Pool(root.transform, "UnitBars", "UnitBar_", RtsStage.UnitSlots, Art(RtsArtGenerator.DotFile), RtsStage.BarOrder);
                var box = Sprite(root.transform, "Box", Art(RtsArtGenerator.DotFile), Vector3.zero, RtsStage.OverlayOrder);
                box.enabled = false;
                var ghost = Sprite(root.transform, "Ghost", Art(RtsArtGenerator.BuildingFile(0, BuildingKind.Barracks)), Vector3.zero, RtsStage.OverlayOrder);
                ghost.enabled = false;
                var unitSprites = new Object[8];
                var buildingSprites = new Object[6];
                for (var side = 0; side < 2; side++)
                {
                    foreach (UnitKind k in Enum.GetValues(typeof(UnitKind))) { unitSprites[(side * 4) + (int)k] = Art(RtsArtGenerator.UnitFile(side, k)); }
                    foreach (BuildingKind k in Enum.GetValues(typeof(BuildingKind))) { buildingSprites[(side * 3) + (int)k] = Art(RtsArtGenerator.BuildingFile(side, k)); }
                }

                var so = new SerializedObject(stage);
                so.FindProperty("_terrain").objectReferenceValue = terrain;
                Assign(so.FindProperty("_nodes"), nodes);
                Assign(so.FindProperty("_buildings"), buildings);
                Assign(so.FindProperty("_buildingBars"), buildingBars);
                Assign(so.FindProperty("_units"), units);
                Assign(so.FindProperty("_unitBars"), unitBars);
                Assign(so.FindProperty("_rings"), rings);
                so.FindProperty("_box").objectReferenceValue = box;
                so.FindProperty("_ghost").objectReferenceValue = ghost;
                Assign(so.FindProperty("_unitSprites"), unitSprites);
                Assign(so.FindProperty("_buildingSprites"), buildingSprites);
                so.ApplyModifiedPropertiesWithoutUndo();
                var mismatch = stage.Mismatch();
                if (mismatch != null) { throw new InvalidOperationException("RtsStage を作れません: " + mismatch); }
                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        private static Transform Group(Transform parent, string name)
        {
            var g = new GameObject(name).transform;
            g.SetParent(parent, false);
            return g;
        }

        private static Sprite Art(string file) => Required<Sprite>(ArtRoot + file);

        private static Object[] Pool(Transform parent, string group, string prefix, int count, Sprite sprite, int order)
        {
            var g = Group(parent, group);
            var list = new Object[count];
            for (var i = 0; i < count; i++)
            {
                var r = Sprite(g, prefix + i, sprite, Vector3.zero, order);
                r.enabled = false;
                list[i] = r;
            }

            return list;
        }

        private static SpriteRenderer Sprite(Transform parent, string name, Sprite? sprite, Vector3 position, int order)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = position;
            var r = go.AddComponent<SpriteRenderer>();
            r.sprite = sprite;
            r.sortingOrder = order;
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
