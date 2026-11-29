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
    /// 双塔の小径の絵・Stage Prefab・UI 設定・シーンを作り、検証する。既にある Prefab と設定アセットは、Stage の照合を通る限り上書きしない。
    /// 実行：<c>unity run games/060-moba -- -executeMethod Game.Unity.Editor.MobaSceneBuilder.Build</c>
    /// </summary>
    public static class MobaSceneBuilder
    {
        public const string ScenePath = "Assets/Scenes/Moba.unity";
        private const string UnityRoot = "Assets/Game/Unity/";
        private const string ArtRoot = MobaArtGenerator.ArtDir;
        public const string PrefabPath = UnityRoot + "Prefabs/MobaStage.prefab";
        private const string Prefix = "Moba";

        [MenuItem("Game/Rebuild Moba Scene")]
        public static void Build()
        {
            MobaArtGenerator.GenerateIfMissing();
            EnsureFolder(UnityRoot + "Prefabs");
            EnsureFolder(UnityRoot + "UI");
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) == null && AssetDatabase.LoadAssetAtPath<SceneAsset>("Assets/Scenes/SampleScene.unity") != null)
            {
                var error = AssetDatabase.MoveAsset("Assets/Scenes/SampleScene.unity", ScenePath);
                if (!string.IsNullOrEmpty(error)) { throw new InvalidOperationException(error); }
            }

            WriteTextIfMissing(UnityRoot + "UI/MobaTheme.tss", "@import url(\"unity-theme://default\");\n");
            WriteTextIfMissing(
                UnityRoot + "UI/Hud.uxml",
                "<ui:UXML xmlns:ui=\"UnityEngine.UIElements\">\n    <ui:VisualElement name=\"hud\" style=\"flex-grow: 1; position: absolute; left: 0; right: 0; top: 0; bottom: 0;\" />\n</ui:UXML>\n");
            AssetDatabase.Refresh();

            LoadOrCreate(MobaBuildCheck.SettingsPath, ScriptableObject.CreateInstance<MobaSettings>);
            var check = MobaBuildCheck.Check();
            if (check != null) { throw new InvalidOperationException(check); }
            BuildStagePrefab();
            LoadOrCreate(UnityRoot + "UI/MobaPanelSettings.asset", () =>
            {
                var ps = ScriptableObject.CreateInstance<PanelSettings>();
                ps.themeStyleSheet = Required<ThemeStyleSheet>(UnityRoot + "UI/MobaTheme.tss");
                ps.scaleMode = PanelScaleMode.ScaleWithScreenSize;
                ps.referenceResolution = new Vector2Int(1920, 1080);
                ps.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
                ps.match = 1f;
                return ps;
            });
            AssetDatabase.SaveAssets();

            // シーンを開いてからアセットを読む（OpenScene のアンロードで参照が切れるのを防ぐ）。
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var settings = Required<MobaSettings>(MobaBuildCheck.SettingsPath);
            var panelSettings = Required<PanelSettings>(UnityRoot + "UI/MobaPanelSettings.asset");
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.name.StartsWith(Prefix, StringComparison.Ordinal) || root.GetComponent<MobaGame>() != null || root.GetComponent<MobaStage>() != null)
                {
                    Object.DestroyImmediate(root);
                }
            }

            var stageObj = (GameObject)PrefabUtility.InstantiatePrefab(Required<GameObject>(PrefabPath));
            var stage = stageObj.GetComponent<MobaStage>();
            var mismatch = stage.Mismatch();
            if (mismatch != null) { throw new InvalidOperationException("MobaStage: " + mismatch); }

            var camera = Object.FindAnyObjectByType<Camera>();
            if (camera == null)
            {
                var camObj = new GameObject("Main Camera") { tag = "MainCamera" };
                camera = camObj.AddComponent<Camera>();
            }

            camera.orthographic = true;
            camera.orthographicSize = MobaLayout.CameraSize;
            camera.transform.position = new Vector3(MobaLayout.ScreenWidth / 2f, MobaLayout.CameraY, -10f);
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.05f, 0.06f, 0.07f, 1f);

            var gameObj = new GameObject(Prefix + "Game");
            var hud = gameObj.AddComponent<PanelRenderer>();
            hud.panelSettings = panelSettings;
            hud.visualTreeAsset = Required<VisualTreeAsset>(UnityRoot + "UI/Hud.uxml");
            var game = gameObj.AddComponent<MobaGame>();
            var so = new SerializedObject(game);
            so.FindProperty("_settings").objectReferenceValue = settings;
            so.FindProperty("_hudRenderer").objectReferenceValue = hud;
            so.FindProperty("_camera").objectReferenceValue = camera;
            so.FindProperty("_stage").objectReferenceValue = stage;
            so.ApplyModifiedPropertiesWithoutUndo();
            gameObj.AddComponent<MobaCaptureScenario>();

            EditorSceneManager.SaveScene(scene);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            PlayerSettings.companyName = "100games";
            PlayerSettings.productName = "TwinSpireLane";
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.defaultScreenWidth = 1600;
            PlayerSettings.defaultScreenHeight = 900;
            PlayerSettings.resizableWindow = false;
            AssetDatabase.SaveAssets();

            var games = 0;
            var stages = 0;
            foreach (var r in scene.GetRootGameObjects())
            {
                if (r.GetComponent<MobaGame>() != null) { games++; }
                if (r.GetComponent<MobaStage>() != null) { stages++; }
            }

            if (games != 1 || stages != 1) { throw new InvalidOperationException($"MobaGame が {games}・MobaStage が {stages} です。"); }
            Debug.Log("[MobaSceneBuilder] シーンを作り、検証しました。");
            if (Application.isBatchMode) { EditorApplication.Exit(0); }
        }

        private static void BuildStagePrefab()
        {
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (existing != null && existing.GetComponent<MobaStage>()?.Mismatch() == null) { return; }
            var root = new GameObject("MobaStage");
            try
            {
                var stage = root.AddComponent<MobaStage>();
                var terrain = Sprite(root.transform, "Terrain", Art(MobaArtGenerator.TerrainFile), new Vector3(MobaLayout.LaneWidth / 2f, MobaLayout.LaneHeight / 2f, 0f), MobaStage.TerrainOrder);
                terrain.transform.localScale = new Vector3(MobaStage.TerrainScale, MobaStage.TerrainScale, 1f);
                var structureGroup = Group(root.transform, "Structures");
                var structures = new Object[MobaStage.StructureSlots];
                for (var i = 0; i < structures.Length; i++)
                {
                    var (t, k) = MobaStage.StructureSlot(i);
                    var r = Sprite(structureGroup, $"{k}_{t}", Art(MobaArtGenerator.StructureFile(t, k == ActorKind.Base)), MobaLayout.World(MobaStage.StructurePosition(i)), MobaStage.StructureOrder);
                    var size = GameRules.Default.Radius(k) * 2f * MobaLayout.Scale * MobaStage.VisualScale / MobaStage.StructureSpritePixels;
                    r.transform.localScale = new Vector3(size, size, 1f);
                    structures[i] = r;
                }

                var structureBars = Pool(root.transform, "StructureBars", "StructureBar_", MobaStage.StructureSlots, Art(MobaArtGenerator.DotFile), MobaStage.BarOrder);
                var actors = Pool(root.transform, "Actors", "Actor_", MobaStage.ActorSlots, Art(MobaArtGenerator.MinionFile(Team.Blue, MinionKind.Melee)), MobaStage.ActorOrder);
                var actorBars = Pool(root.transform, "ActorBars", "ActorBar_", MobaStage.ActorSlots, Art(MobaArtGenerator.DotFile), MobaStage.BarOrder);
                var projectiles = Pool(root.transform, "Projectiles", "Projectile_", MobaStage.ProjectileSlots, Art(MobaArtGenerator.ProjectileFile), MobaStage.ProjectileOrder);
                var beams = Pool(root.transform, "Beams", "Beam_", MobaStage.BeamSlots, Art(MobaArtGenerator.DotFile), MobaStage.BeamOrder);
                var hits = Pool(root.transform, "Hits", "Hit_", MobaStage.HitSlots, Art(MobaArtGenerator.RingFile), MobaStage.RingOrder);
                var heroRing = Sprite(root.transform, "HeroRing", Art(MobaArtGenerator.RingFile), Vector3.zero, MobaStage.RingOrder);
                heroRing.enabled = false;
                var targetRing = Sprite(root.transform, "TargetRing", Art(MobaArtGenerator.RingFile), Vector3.zero, MobaStage.RingOrder);
                targetRing.enabled = false;
                var rangeRing = Sprite(root.transform, "RangeRing", Art(MobaArtGenerator.RingFile), Vector3.zero, MobaStage.RangeOrder);
                rangeRing.enabled = false;
                var heroSprites = new Object[4];
                var minionSprites = new Object[4];
                var structureSprites = new Object[4];
                foreach (Team t in Enum.GetValues(typeof(Team)))
                {
                    foreach (HeroKind k in Enum.GetValues(typeof(HeroKind))) { heroSprites[((int)t * 2) + (int)k] = Art(MobaArtGenerator.HeroFile(t, k)); }
                    foreach (MinionKind k in Enum.GetValues(typeof(MinionKind))) { minionSprites[((int)t * 2) + (int)k] = Art(MobaArtGenerator.MinionFile(t, k)); }
                    structureSprites[(int)t * 2] = Art(MobaArtGenerator.StructureFile(t, true));
                    structureSprites[((int)t * 2) + 1] = Art(MobaArtGenerator.StructureFile(t, false));
                }

                var so = new SerializedObject(stage);
                so.FindProperty("_terrain").objectReferenceValue = terrain;
                Assign(so.FindProperty("_structures"), structures);
                Assign(so.FindProperty("_structureBars"), structureBars);
                Assign(so.FindProperty("_actors"), actors);
                Assign(so.FindProperty("_actorBars"), actorBars);
                Assign(so.FindProperty("_projectiles"), projectiles);
                Assign(so.FindProperty("_beams"), beams);
                Assign(so.FindProperty("_hits"), hits);
                so.FindProperty("_heroRing").objectReferenceValue = heroRing;
                so.FindProperty("_targetRing").objectReferenceValue = targetRing;
                so.FindProperty("_rangeRing").objectReferenceValue = rangeRing;
                Assign(so.FindProperty("_heroSprites"), heroSprites);
                Assign(so.FindProperty("_minionSprites"), minionSprites);
                Assign(so.FindProperty("_structureSprites"), structureSprites);
                so.ApplyModifiedPropertiesWithoutUndo();
                var mismatch = stage.Mismatch();
                if (mismatch != null) { throw new InvalidOperationException("MobaStage を作れません: " + mismatch); }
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
