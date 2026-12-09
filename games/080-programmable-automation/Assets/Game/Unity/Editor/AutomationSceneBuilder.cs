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
    /// シンクロ工房のスプライト・Stage Prefab・UI 設定・シーンを生成する。
    /// 実行：unity run games/080-programmable-automation -- -executeMethod Game.Unity.Editor.AutomationSceneBuilder.Build
    /// </summary>
    public static class AutomationSceneBuilder
    {
        public const string ScenePath = "Assets/Scenes/Automation.unity";
        private const string UnityRoot = "Assets/Game/Unity/";
        private const string PanelSettingsPath = UnityRoot + "UI/AutomationPanelSettings.asset";
        private const string ThemePath = UnityRoot + "UI/AutomationTheme.tss";
        private const string UxmlPath = UnityRoot + "UI/Hud.uxml";

        [MenuItem("Game/Rebuild Automation Scene")]
        public static void Build()
        {
            AutomationArtGenerator.GenerateIfMissing();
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
                "    background-color: rgb(15, 20, 28);\n" +
                "    color: rgb(240, 245, 247);\n" +
                "}\n");
            WriteTextIfMissing(
                UxmlPath,
                "<ui:UXML xmlns:ui=\"UnityEngine.UIElements\">\n    <ui:VisualElement name=\"hud\" style=\"flex-grow: 1; position: absolute; left: 0; right: 0; top: 0; bottom: 0;\" />\n</ui:UXML>\n");
            AssetDatabase.Refresh();

            var settings = LoadOrCreate(AutomationBuildCheck.SettingsPath, () =>
            {
                var s = ScriptableObject.CreateInstance<AutomationSettings>();
                s.ResetToDefault();
                return s;
            });

            var settingsCheck = AutomationBuildCheck.Check(settings, checkStagePrefab: false);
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

            var fullCheck = AutomationBuildCheck.Check(settings, checkStagePrefab: true);
            if (fullCheck != null)
            {
                throw new InvalidOperationException(fullCheck);
            }

            // シーンを開いてからアセットを読む（OpenScene のアンロード対策）
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var loadedSettings = Required<AutomationSettings>(AutomationBuildCheck.SettingsPath);
            var loadedPanelSettings = Required<PanelSettings>(PanelSettingsPath);
            var loadedUxml = Required<VisualTreeAsset>(UxmlPath);
            var loadedPrefab = Required<GameObject>(AutomationBuildCheck.PrefabPath);

            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.GetComponent<AutomationGame>() != null || root.GetComponent<AutomationStage>() != null)
                {
                    Object.DestroyImmediate(root);
                }
            }

            var stageObj = (GameObject)PrefabUtility.InstantiatePrefab(loadedPrefab);
            var stage = stageObj.GetComponent<AutomationStage>();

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
            camera.backgroundColor = new Color(0.05f, 0.08f, 0.11f, 1f);

            var gameObj = new GameObject("AutomationGame");
            var hud = gameObj.AddComponent<PanelRenderer>();
            hud.panelSettings = loadedPanelSettings;
            hud.visualTreeAsset = loadedUxml;

            var game = gameObj.AddComponent<AutomationGame>();
            var so = new SerializedObject(game);
            so.FindProperty("_settings").objectReferenceValue = loadedSettings;
            so.FindProperty("_hudRenderer").objectReferenceValue = hud;
            so.FindProperty("_camera").objectReferenceValue = camera;
            so.FindProperty("_stage").objectReferenceValue = stage;
            so.ApplyModifiedPropertiesWithoutUndo();

            gameObj.AddComponent<AutomationCaptureScenario>();

            EditorSceneManager.SaveScene(scene);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            PlayerSettings.companyName = "100games";
            PlayerSettings.productName = "SynchroKobo";
            AssetDatabase.SaveAssets();
            Debug.Log("[AutomationSceneBuilder] シーンとアセットの生成が完了しました。");
        }

        private static void BuildStagePrefabIfNeeded()
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(AutomationBuildCheck.PrefabPath) != null)
            {
                return;
            }

            var root = new GameObject("AutomationStage");
            try
            {
                var stage = root.AddComponent<AutomationStage>();
                var boardBg = CreateSpriteChild(root.transform, "BoardBg", Required<Sprite>(AutomationArtGenerator.BoardBgPath), 0);

                var tilesParent = new GameObject("Tiles").transform;
                tilesParent.SetParent(root.transform, false);
                var itemsParent = new GameObject("Items").transform;
                itemsParent.SetParent(root.transform, false);
                var botsParent = new GameObject("Bots").transform;
                botsParent.SetParent(root.transform, false);

                var tiles = new SpriteRenderer[AutomationStage.MaxCells];
                var items = new SpriteRenderer[AutomationStage.MaxCells];
                var floorSprite = Required<Sprite>(AutomationArtGenerator.FloorPath);
                var itemSprite = Required<Sprite>(AutomationArtGenerator.ItemPath);
                for (int i = 0; i < AutomationStage.MaxCells; i++)
                {
                    tiles[i] = CreateSpriteChild(tilesParent, $"Tile_{i:D2}", floorSprite, 1);
                    items[i] = CreateSpriteChild(itemsParent, $"Item_{i:D2}", itemSprite, 2);
                }

                var bots = new SpriteRenderer[AutomationStage.MaxBots];
                var carries = new SpriteRenderer[AutomationStage.MaxBots];
                var rings = new SpriteRenderer[AutomationStage.MaxBots];
                var conflicts = new SpriteRenderer[AutomationStage.MaxBots];
                var botSprite = Required<Sprite>(AutomationArtGenerator.BotPath);
                var ringSprite = Required<Sprite>(AutomationArtGenerator.RingPath);
                var conflictSprite = Required<Sprite>(AutomationArtGenerator.ConflictPath);

                for (int i = 0; i < AutomationStage.MaxBots; i++)
                {
                    bots[i] = CreateSpriteChild(botsParent, $"Bot_{i}", botSprite, 4);
                    carries[i] = CreateSpriteChild(botsParent, $"BotCarry_{i}", itemSprite, 5);
                    rings[i] = CreateSpriteChild(botsParent, $"BotSyncRing_{i}", ringSprite, 3);
                    conflicts[i] = CreateSpriteChild(botsParent, $"Conflict_{i}", conflictSprite, 6);
                }

                var so = new SerializedObject(stage);
                so.FindProperty("_boardBg").objectReferenceValue = boardBg;
                AssignArray(so.FindProperty("_tileRenderers"), tiles);
                AssignArray(so.FindProperty("_itemRenderers"), items);
                AssignArray(so.FindProperty("_botRenderers"), bots);
                AssignArray(so.FindProperty("_botCarryRenderers"), carries);
                AssignArray(so.FindProperty("_botSyncRings"), rings);
                AssignArray(so.FindProperty("_conflictMarkers"), conflicts);

                so.FindProperty("_floorSprite").objectReferenceValue = floorSprite;
                so.FindProperty("_wallSprite").objectReferenceValue = Required<Sprite>(AutomationArtGenerator.WallPath);
                so.FindProperty("_inputSprite").objectReferenceValue = Required<Sprite>(AutomationArtGenerator.InputPath);
                so.FindProperty("_processorSprite").objectReferenceValue = Required<Sprite>(AutomationArtGenerator.ProcessorPath);
                so.FindProperty("_combinerSprite").objectReferenceValue = Required<Sprite>(AutomationArtGenerator.CombinerPath);
                so.FindProperty("_outputSprite").objectReferenceValue = Required<Sprite>(AutomationArtGenerator.OutputPath);
                so.FindProperty("_itemSprite").objectReferenceValue = itemSprite;
                so.FindProperty("_botSprite").objectReferenceValue = botSprite;
                so.FindProperty("_ringSprite").objectReferenceValue = ringSprite;
                so.FindProperty("_conflictSprite").objectReferenceValue = conflictSprite;
                so.ApplyModifiedPropertiesWithoutUndo();

                // プレイ前から Scene ビューで見えるように P05 の初期盤面を焼く
                stage.RenderPreview(PuzzleCatalog.Get(4));

                PrefabUtility.SaveAsPrefabAsset(root, AutomationBuildCheck.PrefabPath);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        private static SpriteRenderer CreateSpriteChild(Transform parent, string name, Sprite sprite, int sortingOrder)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = sprite;
            sr.sortingOrder = sortingOrder;
            return sr;
        }

        private static void AssignArray(SerializedProperty prop, SpriteRenderer[] items)
        {
            prop.arraySize = items.Length;
            for (int i = 0; i < items.Length; i++)
            {
                prop.GetArrayElementAtIndex(i).objectReferenceValue = items[i];
            }
        }

        private static void EnsureFolder(string path)
        {
            var trimmed = path.TrimEnd('/');
            if (AssetDatabase.IsValidFolder(trimmed)) { return; }
            var parent = Path.GetDirectoryName(trimmed)!.Replace('\\', '/');
            var name = Path.GetFileName(trimmed);
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, name);
        }

        private static void WriteTextIfMissing(string path, string content)
        {
            if (File.Exists(path)) { return; }
            File.WriteAllText(path, content);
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
            if (asset == null)
            {
                throw new InvalidOperationException($"必要なアセットが見つかりません: {path}");
            }

            return asset;
        }
    }
}
