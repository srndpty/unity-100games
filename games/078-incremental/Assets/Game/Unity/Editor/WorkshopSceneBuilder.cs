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
    /// ぜんまい工房のスプライト・Stage Prefab・UI 設定・シーンを生成する。
    /// 実行：unity run games/078-incremental -- -executeMethod Game.Unity.Editor.WorkshopSceneBuilder.Build
    /// </summary>
    public static class WorkshopSceneBuilder
    {
        public const string ScenePath = "Assets/Scenes/Workshop.unity";
        private const string UnityRoot = "Assets/Game/Unity/";
        public const string PrefabPath = UnityRoot + "Prefabs/WorkshopStage.prefab";
        private const string PanelSettingsPath = UnityRoot + "UI/WorkshopPanelSettings.asset";
        private const string ThemePath = UnityRoot + "UI/WorkshopTheme.tss";
        private const string UxmlPath = UnityRoot + "UI/Hud.uxml";

        [MenuItem("Game/Rebuild Workshop Scene")]
        public static void Build()
        {
            WorkshopArtGenerator.GenerateIfMissing();
            EnsureFolder(UnityRoot + "Prefabs");
            EnsureFolder(UnityRoot + "UI");

            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) == null
                && AssetDatabase.LoadAssetAtPath<SceneAsset>("Assets/Scenes/SampleScene.unity") != null)
            {
                var moveErr = AssetDatabase.MoveAsset("Assets/Scenes/SampleScene.unity", ScenePath);
                if (!string.IsNullOrEmpty(moveErr)) { throw new InvalidOperationException(moveErr); }
            }

            WriteTextIfMissing(ThemePath, "@import url(\"unity-theme://default\");\n");
            WriteTextIfMissing(
                UxmlPath,
                "<ui:UXML xmlns:ui=\"UnityEngine.UIElements\">\n    <ui:VisualElement name=\"hud\" style=\"flex-grow: 1; position: absolute; left: 0; right: 0; top: 0; bottom: 0;\" />\n</ui:UXML>\n");
            AssetDatabase.Refresh();

            var settings = LoadOrCreate(WorkshopBuildCheck.SettingsPath, () =>
            {
                var s = ScriptableObject.CreateInstance<IncrementalSettings>();
                s.ResetToDefault();
                return s;
            });
            var check = WorkshopBuildCheck.Check(settings);
            if (check != null) { throw new InvalidOperationException(check); }

            BuildStagePrefabIfNeeded();

            LoadOrCreate(PanelSettingsPath, () =>
            {
                var ps = ScriptableObject.CreateInstance<PanelSettings>();
                ps.themeStyleSheet = Required<ThemeStyleSheet>(ThemePath);
                ps.scaleMode = PanelScaleMode.ScaleWithScreenSize;
                ps.referenceResolution = new Vector2Int(1920, 1080);
                ps.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
                ps.match = 1f;
                return ps;
            });
            AssetDatabase.SaveAssets();

            // シーンを開いてからアセットを読む（OpenScene のアンロード対策）
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var loadedSettings = Required<IncrementalSettings>(WorkshopBuildCheck.SettingsPath);
            var loadedPanelSettings = Required<PanelSettings>(PanelSettingsPath);
            var loadedUxml = Required<VisualTreeAsset>(UxmlPath);
            var loadedPrefab = Required<GameObject>(PrefabPath);

            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.GetComponent<WorkshopGame>() != null || root.GetComponent<WorkshopStage>() != null)
                {
                    Object.DestroyImmediate(root);
                }
            }

            var stageObj = (GameObject)PrefabUtility.InstantiatePrefab(loadedPrefab);
            var stage = stageObj.GetComponent<WorkshopStage>();
            var mismatch = stage.Mismatch();
            if (mismatch != null) { throw new InvalidOperationException("WorkshopStage: " + mismatch); }

            var camera = Object.FindAnyObjectByType<Camera>();
            if (camera == null)
            {
                var camObj = new GameObject("Main Camera") { tag = "MainCamera" };
                camera = camObj.AddComponent<Camera>();
            }

            camera.orthographic = true;
            camera.orthographicSize = 5f;
            camera.transform.position = new Vector3(0f, 0f, -10f);
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.08f, 0.09f, 0.12f, 1f);

            var gameObj = new GameObject("WorkshopGame");
            var hud = gameObj.AddComponent<PanelRenderer>();
            hud.panelSettings = loadedPanelSettings;
            hud.visualTreeAsset = loadedUxml;

            var game = gameObj.AddComponent<WorkshopGame>();
            var so = new SerializedObject(game);
            so.FindProperty("_settings").objectReferenceValue = loadedSettings;
            so.FindProperty("_hudRenderer").objectReferenceValue = hud;
            so.FindProperty("_camera").objectReferenceValue = camera;
            so.FindProperty("_stage").objectReferenceValue = stage;
            so.ApplyModifiedPropertiesWithoutUndo();

            gameObj.AddComponent<WorkshopCaptureScenario>();

            EditorSceneManager.SaveScene(scene);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            PlayerSettings.companyName = "100games";
            PlayerSettings.productName = "ZenmaiKobo";
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 720;
            PlayerSettings.resizableWindow = false;
            AssetDatabase.SaveAssets();
            Debug.Log("[WorkshopSceneBuilder] シーンを構築しました: " + ScenePath);
        }

        private static void BuildStagePrefabIfNeeded()
        {
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (existing != null)
            {
                var existingStage = existing.GetComponent<WorkshopStage>();
                if (existingStage != null && existingStage.Mismatch() == null)
                {
                    return;
                }
            }

            var root = new GameObject("WorkshopStage");
            try
            {
                var stage = root.AddComponent<WorkshopStage>();

                var bgObj = new GameObject("Backdrop");
                bgObj.transform.SetParent(root.transform, false);
                bgObj.transform.localPosition = new Vector3(0f, 0f, 1f);
                bgObj.transform.localScale = new Vector3(3.6f, 3.6f, 1f);
                var bgSr = bgObj.AddComponent<SpriteRenderer>();
                bgSr.sprite = Required<Sprite>(WorkshopArtGenerator.BackdropPath);
                bgSr.sortingOrder = -10;

                // 左側プレイエリア（右側 740px がショップパネルなので、左寄り X = -3.4 に大歯車を配置）
                var gearObj = new GameObject("MainGear");
                gearObj.transform.SetParent(root.transform, false);
                gearObj.transform.localPosition = new Vector3(-3.4f, 0.35f, 0f);
                var gearSr = gearObj.AddComponent<SpriteRenderer>();
                gearSr.sprite = Required<Sprite>(WorkshopArtGenerator.MainGearPath);
                gearSr.sortingOrder = 0;

                var slots = new SpriteRenderer[IncrementalConfig.FacilityCount];
                Vector3[] positions =
                {
                    new(-6.6f, 2.2f, 0f),
                    new(-6.6f, -1.3f, 0f),
                    new(-0.3f, 2.2f, 0f),
                    new(-0.3f, -1.3f, 0f),
                    new(-3.4f, 3.0f, 0f),
                };

                for (var i = 0; i < IncrementalConfig.FacilityCount; i++)
                {
                    var slotObj = new GameObject($"FacilitySlot_{i}");
                    slotObj.transform.SetParent(root.transform, false);
                    slotObj.transform.localPosition = positions[i];
                    var sr = slotObj.AddComponent<SpriteRenderer>();
                    sr.sprite = Required<Sprite>(WorkshopArtGenerator.FacilitySpritePath(i));
                    sr.sortingOrder = 1;
                    slots[i] = sr;
                }

                var so = new SerializedObject(stage);
                so.FindProperty("_backdrop").objectReferenceValue = bgSr;
                so.FindProperty("_mainGear").objectReferenceValue = gearObj.transform;
                so.FindProperty("_mainGearRenderer").objectReferenceValue = gearSr;
                var slotsProp = so.FindProperty("_facilitySlots");
                slotsProp.arraySize = IncrementalConfig.FacilityCount;
                for (var i = 0; i < IncrementalConfig.FacilityCount; i++)
                {
                    slotsProp.GetArrayElementAtIndex(i).objectReferenceValue = slots[i];
                }

                so.ApplyModifiedPropertiesWithoutUndo();
                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) { return; }
            Directory.CreateDirectory(path);
        }

        private static void WriteTextIfMissing(string path, string content)
        {
            if (!File.Exists(path))
            {
                File.WriteAllText(path, content);
            }
        }

        private static T LoadOrCreate<T>(string path, Func<T> factory) where T : Object
        {
            var existing = AssetDatabase.LoadAssetAtPath<T>(path);
            if (existing != null) { return existing; }
            var created = factory();
            AssetDatabase.CreateAsset(created, path);
            return created;
        }

        private static T Required<T>(string path) where T : Object
        {
            var asset = AssetDatabase.LoadAssetAtPath<T>(path);
            if (asset == null) { throw new InvalidOperationException($"アセットが見つかりません: {path}"); }
            return asset;
        }
    }
}
