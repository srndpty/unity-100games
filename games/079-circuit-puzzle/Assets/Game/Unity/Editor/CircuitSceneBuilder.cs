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
    /// TINY-16 回路設計工房のスプライト・Stage Prefab・UI 設定・シーンを生成する。
    /// 実行：unity run games/079-circuit-puzzle -- -executeMethod Game.Unity.Editor.CircuitSceneBuilder.Build
    /// </summary>
    public static class CircuitSceneBuilder
    {
        public const string ScenePath = "Assets/Scenes/Circuit.unity";
        private const string UnityRoot = "Assets/Game/Unity/";
        private const string PanelSettingsPath = UnityRoot + "UI/CircuitPanelSettings.asset";
        private const string ThemePath = UnityRoot + "UI/CircuitTheme.tss";
        private const string UxmlPath = UnityRoot + "UI/Hud.uxml";

        [MenuItem("Game/Rebuild Circuit Scene")]
        public static void Build()
        {
            CircuitArtGenerator.GenerateIfMissing();
            EnsureFolder(UnityRoot + "Prefabs");
            EnsureFolder(UnityRoot + "UI");

            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) == null
                && AssetDatabase.LoadAssetAtPath<SceneAsset>("Assets/Scenes/SampleScene.unity") != null)
            {
                var moveErr = AssetDatabase.MoveAsset("Assets/Scenes/SampleScene.unity", ScenePath);
                if (!string.IsNullOrEmpty(moveErr))
                {
                    throw new InvalidOperationException(moveErr);
                }
            }

            WriteTextIfMissing(
                ThemePath,
                "@import url(\"unity-theme://default\");\n\n" +
                "#code-editor .unity-base-text-field__input,\n" +
                "#code-editor .unity-text-element__inner-input-field-component,\n" +
                ".unity-text-field__input {\n" +
                "    --unity-cursor-color: rgb(90, 235, 198);\n" +
                "    --unity-selection-color: rgba(90, 217, 184, 0.35);\n" +
                "    color: rgb(240, 245, 247);\n" +
                "}\n");
            WriteTextIfMissing(
                UxmlPath,
                "<ui:UXML xmlns:ui=\"UnityEngine.UIElements\">\n    <ui:VisualElement name=\"hud\" style=\"flex-grow: 1; position: absolute; left: 0; right: 0; top: 0; bottom: 0;\" />\n</ui:UXML>\n");
            AssetDatabase.Refresh();

            var settings = LoadOrCreate(CircuitBuildCheck.SettingsPath, () =>
            {
                var s = ScriptableObject.CreateInstance<CircuitSettings>();
                s.ResetToDefault();
                return s;
            });

            // 先に設定と Playability だけを検証（Prefab 生成前）
            var settingsCheck = CircuitBuildCheck.Check(settings, checkStagePrefab: false);
            if (settingsCheck != null)
            {
                throw new InvalidOperationException(settingsCheck);
            }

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

            var fullCheck = CircuitBuildCheck.Check(settings, checkStagePrefab: true);
            if (fullCheck != null)
            {
                throw new InvalidOperationException(fullCheck);
            }

            // シーンを開いてからアセットを読む（OpenScene のアンロード対策）
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var loadedSettings = Required<CircuitSettings>(CircuitBuildCheck.SettingsPath);
            var loadedPanelSettings = Required<PanelSettings>(PanelSettingsPath);
            var loadedUxml = Required<VisualTreeAsset>(UxmlPath);
            var loadedPrefab = Required<GameObject>(CircuitBuildCheck.PrefabPath);

            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.GetComponent<CircuitGame>() != null || root.GetComponent<CircuitStage>() != null)
                {
                    Object.DestroyImmediate(root);
                }
            }

            var stageObj = (GameObject)PrefabUtility.InstantiatePrefab(loadedPrefab);
            var stage = stageObj.GetComponent<CircuitStage>();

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
            camera.backgroundColor = new Color(0.05f, 0.08f, 0.10f, 1f);

            var gameObj = new GameObject("CircuitGame");
            var hud = gameObj.AddComponent<PanelRenderer>();
            hud.panelSettings = loadedPanelSettings;
            hud.visualTreeAsset = loadedUxml;

            var game = gameObj.AddComponent<CircuitGame>();
            var so = new SerializedObject(game);
            so.FindProperty("_settings").objectReferenceValue = loadedSettings;
            so.FindProperty("_hudRenderer").objectReferenceValue = hud;
            so.FindProperty("_camera").objectReferenceValue = camera;
            so.FindProperty("_stage").objectReferenceValue = stage;
            so.ApplyModifiedPropertiesWithoutUndo();

            gameObj.AddComponent<CircuitCaptureScenario>();

            EditorSceneManager.SaveScene(scene);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            PlayerSettings.companyName = "100games";
            PlayerSettings.productName = "Tiny16Circuit";
            AssetDatabase.SaveAssets();
            Debug.Log("[CircuitSceneBuilder] シーンとアセットの生成が完了しました。");
        }

        private static void BuildStagePrefabIfNeeded()
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(CircuitBuildCheck.PrefabPath) != null)
            {
                return;
            }

            var boardSprite = Required<Sprite>(CircuitArtGenerator.BoardPath);
            var chipSprite = Required<Sprite>(CircuitArtGenerator.ChipPath);
            var ledSprite = Required<Sprite>(CircuitArtGenerator.PortLedPath);

            var root = new GameObject("CircuitStage");
            try
            {
                var stage = root.AddComponent<CircuitStage>();

                var board = CreateSpriteChild(root.transform, "Board", boardSprite, Vector3.zero, -10);
                var chip = CreateSpriteChild(root.transform, "Chip", chipSprite, new Vector3(0.4f, 0f, 0f), 0);
                var in0 = CreateSpriteChild(root.transform, "In0Led", ledSprite, new Vector3(-1.3f, 0.8f, 0f), 1);
                var in1 = CreateSpriteChild(root.transform, "In1Led", ledSprite, new Vector3(-1.3f, -0.8f, 0f), 1);
                var outLed = CreateSpriteChild(root.transform, "OutLed", ledSprite, new Vector3(2.1f, 0f, 0f), 1);

                var so = new SerializedObject(stage);
                so.FindProperty("_boardRenderer").objectReferenceValue = board;
                so.FindProperty("_chipRenderer").objectReferenceValue = chip;
                so.FindProperty("_in0Led").objectReferenceValue = in0;
                so.FindProperty("_in1Led").objectReferenceValue = in1;
                so.FindProperty("_outLed").objectReferenceValue = outLed;
                so.ApplyModifiedPropertiesWithoutUndo();

                PrefabUtility.SaveAsPrefabAsset(root, CircuitBuildCheck.PrefabPath);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        private static SpriteRenderer CreateSpriteChild(
            Transform parent,
            string name,
            Sprite sprite,
            Vector3 localPos,
            int sortingOrder)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = sprite;
            sr.sortingOrder = sortingOrder;
            return sr;
        }

        private static void EnsureFolder(string path)
        {
            if (!Directory.Exists(path))
            {
                Directory.CreateDirectory(path);
            }
        }

        private static void WriteTextIfMissing(string path, string content)
        {
            if (!File.Exists(path))
            {
                File.WriteAllText(path, content);
            }
        }

        private static T LoadOrCreate<T>(string path, Func<T> factory) where T : ScriptableObject
        {
            var existing = AssetDatabase.LoadAssetAtPath<T>(path);
            if (existing != null)
            {
                return existing;
            }

            var asset = factory();
            AssetDatabase.CreateAsset(asset, path);
            return asset;
        }

        private static T Required<T>(string path) where T : Object
        {
            var asset = AssetDatabase.LoadAssetAtPath<T>(path);
            if (asset == null)
            {
                throw new InvalidOperationException($"必須アセットが見つかりません: {path}");
            }

            return asset;
        }
    }
}
