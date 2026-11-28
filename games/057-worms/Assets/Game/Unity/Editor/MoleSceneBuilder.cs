#nullable enable
using System;
using System.IO;
using Game.Core;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Terrain = Game.Core.Terrain;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace Game.Unity.Editor
{
    /// <summary>
    /// モグラ砲兵隊の絵・Stage Prefab・UI 設定・シーンを作り、検証する。既にある Prefab と設定アセットは、Stage の照合を通る限り上書きしない。
    /// 実行：<c>unity run games/057-worms -- -executeMethod Game.Unity.Editor.MoleSceneBuilder.Build</c>
    /// </summary>
    public static class MoleSceneBuilder
    {
        public const string ScenePath = "Assets/Scenes/Mole.unity";
        private const string UnityRoot = "Assets/Game/Unity/";
        private const string ArtRoot = MoleArtGenerator.ArtDir;
        private const string PrefabPath = UnityRoot + "Prefabs/MoleStage.prefab";
        private const string Prefix = "Mole";

        [MenuItem("Game/Rebuild Mole Scene")]
        public static void Build()
        {
            MoleArtGenerator.GenerateIfMissing();
            EnsureFolder(UnityRoot + "Prefabs");
            EnsureFolder(UnityRoot + "UI");
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) == null && AssetDatabase.LoadAssetAtPath<SceneAsset>("Assets/Scenes/SampleScene.unity") != null)
            {
                var error = AssetDatabase.MoveAsset("Assets/Scenes/SampleScene.unity", ScenePath);
                if (!string.IsNullOrEmpty(error)) { throw new InvalidOperationException(error); }
            }

            WriteTextIfMissing(UnityRoot + "UI/MoleTheme.tss", "@import url(\"unity-theme://default\");\n");
            WriteTextIfMissing(
                UnityRoot + "UI/Hud.uxml",
                "<ui:UXML xmlns:ui=\"UnityEngine.UIElements\">\n    <ui:VisualElement name=\"hud\" style=\"flex-grow: 1; position: absolute; left: 0; right: 0; top: 0; bottom: 0;\" />\n</ui:UXML>\n");
            AssetDatabase.Refresh();

            LoadOrCreate(MoleBuildCheck.SettingsPath, ScriptableObject.CreateInstance<MoleSettings>);
            var check = MoleBuildCheck.Check();
            if (check != null) { throw new InvalidOperationException(check); }
            BuildStagePrefab();
            LoadOrCreate(UnityRoot + "UI/MolePanelSettings.asset", () =>
            {
                var ps = ScriptableObject.CreateInstance<PanelSettings>();
                ps.themeStyleSheet = Required<ThemeStyleSheet>(UnityRoot + "UI/MoleTheme.tss");
                ps.scaleMode = PanelScaleMode.ScaleWithScreenSize;
                ps.referenceResolution = new Vector2Int(1920, 1080);
                ps.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
                ps.match = 1f;
                return ps;
            });
            AssetDatabase.SaveAssets();

            // シーンを開いてからアセットを読む（OpenScene のアンロードで参照が切れるのを防ぐ）。
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var settings = Required<MoleSettings>(MoleBuildCheck.SettingsPath);
            var panelSettings = Required<PanelSettings>(UnityRoot + "UI/MolePanelSettings.asset");
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.name.StartsWith(Prefix, StringComparison.Ordinal) || root.GetComponent<MoleGame>() != null || root.GetComponent<MoleStage>() != null)
                {
                    Object.DestroyImmediate(root);
                }
            }

            var stageObj = (GameObject)PrefabUtility.InstantiatePrefab(Required<GameObject>(PrefabPath));
            var stage = stageObj.GetComponent<MoleStage>();
            var mismatch = stage.Mismatch();
            if (mismatch != null) { throw new InvalidOperationException("MoleStage: " + mismatch); }

            var camera = Object.FindAnyObjectByType<Camera>();
            if (camera == null)
            {
                var camObj = new GameObject("Main Camera") { tag = "MainCamera" };
                camera = camObj.AddComponent<Camera>();
            }

            camera.orthographic = true;
            camera.orthographicSize = FieldLayout.CameraSize;
            camera.transform.position = FieldLayout.CameraPosition;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.42f, 0.64f, 0.90f, 1f);

            var gameObj = new GameObject(Prefix + "Game");
            var hud = gameObj.AddComponent<PanelRenderer>();
            hud.panelSettings = panelSettings;
            hud.visualTreeAsset = Required<VisualTreeAsset>(UnityRoot + "UI/Hud.uxml");
            var game = gameObj.AddComponent<MoleGame>();
            var so = new SerializedObject(game);
            so.FindProperty("_settings").objectReferenceValue = settings;
            so.FindProperty("_hudRenderer").objectReferenceValue = hud;
            so.FindProperty("_camera").objectReferenceValue = camera;
            so.FindProperty("_stage").objectReferenceValue = stage;
            so.ApplyModifiedPropertiesWithoutUndo();
            gameObj.AddComponent<MoleCaptureScenario>();

            EditorSceneManager.SaveScene(scene);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            PlayerSettings.companyName = "100games";
            PlayerSettings.productName = "MoleArtillery";
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 720;
            PlayerSettings.resizableWindow = false;
            AssetDatabase.SaveAssets();

            var games = 0;
            var stages = 0;
            foreach (var r in scene.GetRootGameObjects())
            {
                if (r.GetComponent<MoleGame>() != null) { games++; }
                if (r.GetComponent<MoleStage>() != null) { stages++; }
            }

            if (games != 1 || stages != 1) { throw new InvalidOperationException($"MoleGame が {games}・MoleStage が {stages} です。"); }
            Debug.Log("[MoleSceneBuilder] シーンを作り、検証しました。");
            if (Application.isBatchMode) { EditorApplication.Exit(0); }
        }

        private static void BuildStagePrefab()
        {
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (existing != null && existing.GetComponent<MoleStage>()?.Mismatch() == null) { return; }
            var root = new GameObject("MoleStage");
            try
            {
                var stage = root.AddComponent<MoleStage>();
                var sky = Sprite(root.transform, "Sky", Art(MoleArtGenerator.SkyFile), new Vector3(Terrain.Width / 2f, Terrain.Height / 2f, 0f), MoleStage.SkyOrder);
                sky.transform.localScale = new Vector3(Terrain.Width / 16f, Terrain.Height / 64f, 1f);
                var terrain = Sprite(root.transform, "Terrain", null, Vector3.zero, MoleStage.TerrainOrder);
                var rules = BattleRules.From(new BattleConfig());
                var water = Sprite(root.transform, "Water", Art(MoleArtGenerator.WaterFile), new Vector3(Terrain.Width / 2f, rules.WaterLevel / 2f, 0f), MoleStage.WaterOrder);
                water.transform.localScale = new Vector3(Terrain.Width / 16f, rules.WaterLevel / 16f, 1f);

                var moles = new Object[MoleHud.TeamColors.Length];
                for (var t = 0; t < moles.Length; t++) { moles[t] = Art(MoleArtGenerator.MoleFile(t)); }
                var worms = Pool(root.transform, "Worms", "Worm_", FieldLayout.WormSlots, (Sprite)moles[0], MoleStage.WormOrder);
                var projectiles = Pool(root.transform, "Projectiles", "Projectile_", FieldLayout.ProjectileSlots, Art(MoleArtGenerator.ShellFile), MoleStage.ProjectileOrder);
                var blasts = Pool(root.transform, "Blasts", "Blast_", FieldLayout.ProjectileSlots, Art(MoleArtGenerator.BlastFile), MoleStage.BlastOrder);
                var crosshair = Sprite(root.transform, "Crosshair", Art(MoleArtGenerator.CrosshairFile), Vector3.zero, MoleStage.UiOrder);
                crosshair.enabled = false;
                var bar = Sprite(root.transform, "PowerBar", Art(MoleArtGenerator.DotFile), Vector3.zero, MoleStage.UiOrder);
                bar.enabled = false;
                var marker = Sprite(root.transform, "Marker", Art(MoleArtGenerator.MarkerFile), Vector3.zero, MoleStage.UiOrder);
                marker.transform.localRotation = Quaternion.Euler(0f, 0f, 180f);
                marker.enabled = false;

                var so = new SerializedObject(stage);
                so.FindProperty("_sky").objectReferenceValue = sky;
                so.FindProperty("_terrain").objectReferenceValue = terrain;
                so.FindProperty("_water").objectReferenceValue = water;
                Assign(so.FindProperty("_worms"), worms);
                Assign(so.FindProperty("_projectiles"), projectiles);
                Assign(so.FindProperty("_blasts"), blasts);
                so.FindProperty("_crosshair").objectReferenceValue = crosshair;
                so.FindProperty("_powerBar").objectReferenceValue = bar;
                so.FindProperty("_marker").objectReferenceValue = marker;
                Assign(so.FindProperty("_moles"), moles);
                so.FindProperty("_shell").objectReferenceValue = Art(MoleArtGenerator.ShellFile);
                so.FindProperty("_grenade").objectReferenceValue = Art(MoleArtGenerator.GrenadeFile);
                so.FindProperty("_dynamite").objectReferenceValue = Art(MoleArtGenerator.DynamiteFile);
                so.ApplyModifiedPropertiesWithoutUndo();
                var mismatch = stage.Mismatch();
                if (mismatch != null) { throw new InvalidOperationException("MoleStage を作れません: " + mismatch); }
                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        private static Sprite Art(string file) => Required<Sprite>(ArtRoot + file);

        private static Object[] Pool(Transform parent, string group, string prefix, int count, Sprite sprite, int order)
        {
            var g = new GameObject(group).transform;
            g.SetParent(parent, false);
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
