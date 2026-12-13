#nullable enable
using System;
using System.Collections.Generic;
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
    /// 絵・設定アセット・Stage Prefab・UI・シーンを組み立てる。
    /// 実行：<c>unity run games/087-rule-rewrite -- -executeMethod Game.Unity.Editor.RuleSceneBuilder.Build</c>
    /// Stage Prefab は配置の正で、既にあれば置き場は保ったまま、絵の表と 1 問目のプレビューだけを語データから作り直す。
    /// </summary>
    public static class RuleSceneBuilder
    {
        public const string Root = "Assets/Game/Unity/";
        public const string ScenePath = "Assets/Scenes/Rulewright.unity";
        public const string SettingsPath = Root + "RuleSettings.asset";
        public const string StagePrefabPath = Root + "Prefabs/RuleStage.prefab";
        public const string DataRoot = "Assets/Game/Data/";
        private const string UiRoot = Root + "UI/";
        private const string MaterialPath = RuleArtGenerator.ArtRoot + "SpriteUnlit.mat";

        [MenuItem("Game/Rebuild Rulewright Scene")]
        public static void Build()
        {
            Directory.CreateDirectory(Root + "Prefabs");
            Directory.CreateDirectory(UiRoot);
            WriteTextIfMissing(UiRoot + "RuleTheme.tss", "@import url(\"unity-theme://default\");\n");
            WriteTextIfMissing(
                UiRoot + "Hud.uxml",
                "<ui:UXML xmlns:ui=\"UnityEngine.UIElements\">\n    <ui:VisualElement name=\"hud\" style=\"flex-grow: 1;\" />\n</ui:UXML>\n");
            AssetDatabase.Refresh();

            var settings = LoadOrCreate(SettingsPath, ScriptableObject.CreateInstance<RuleSettings>);
            if (settings.Words == null) { settings.Words = Load<TextAsset>(DataRoot + "Words.txt"); }
            if (settings.Levels == null) { settings.Levels = Load<TextAsset>(DataRoot + "Levels.txt"); }
            if (settings.Solutions == null) { settings.Solutions = Load<TextAsset>(DataRoot + "Solutions.txt"); }
            EditorUtility.SetDirty(settings);
            string? error = settings.Validate();
            if (error != null) { throw new InvalidOperationException(error); }
            var (words, levels, _) = settings.Load();

            RuleArtGenerator.GenerateIfMissing(words);
            LoadOrCreate(MaterialPath, () =>
                new Material(Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default") ?? throw new InvalidOperationException("Sprite-Unlit-Default がありません。")));
            BuildStage(words, levels.Levels[0]);
            LoadOrCreate(UiRoot + "RulePanelSettings.asset", () =>
            {
                var panel = ScriptableObject.CreateInstance<PanelSettings>();
                panel.themeStyleSheet = Load<ThemeStyleSheet>(UiRoot + "RuleTheme.tss");
                panel.scaleMode = PanelScaleMode.ScaleWithScreenSize;
                panel.referenceResolution = new Vector2Int(RuleHud.ReferenceWidth, RuleHud.ReferenceHeight);
                panel.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
                panel.match = 1f;
                return panel;
            });
            AssetDatabase.SaveAssets();

            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) == null)
            {
                string moved = AssetDatabase.MoveAsset("Assets/Scenes/SampleScene.unity", ScenePath);
                if (!string.IsNullOrEmpty(moved)) { throw new InvalidOperationException(moved); }
            }

            // シーンを開くと未使用のアセットがアンロードされるので、シーンに入れるアセットはこの後に読む。
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            foreach (var root in scene.GetRootGameObjects()) { Object.DestroyImmediate(root); }

            var camera = new GameObject("Main Camera").AddComponent<Camera>();
            camera.tag = "MainCamera";
            camera.orthographic = true;
            camera.orthographicSize = 7.5f;
            camera.transform.position = new Vector3(0, 0, -10);
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = RulePalette.Background;
            camera.gameObject.AddComponent<AudioListener>();

            var stage = (GameObject)PrefabUtility.InstantiatePrefab(Load<GameObject>(StagePrefabPath), scene);
            stage.name = "RuleStage";

            var game = new GameObject("RuleGame");
            var panelRenderer = game.AddComponent<PanelRenderer>();
            panelRenderer.panelSettings = Load<PanelSettings>(UiRoot + "RulePanelSettings.asset");
            panelRenderer.visualTreeAsset = Load<VisualTreeAsset>(UiRoot + "Hud.uxml");
            var audio = game.AddComponent<RuleAudio>();
            var component = game.AddComponent<RuleGame>();
            var serialized = new SerializedObject(component);
            serialized.FindProperty("_settings").objectReferenceValue = Load<RuleSettings>(SettingsPath);
            serialized.FindProperty("_stage").objectReferenceValue = stage.GetComponent<RuleStageView>();
            serialized.FindProperty("_panel").objectReferenceValue = panelRenderer;
            serialized.FindProperty("_audio").objectReferenceValue = audio;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            game.AddComponent<RuleCaptureScenario>();

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            PlayerSettings.companyName = "100games";
            PlayerSettings.productName = "RULEWRIGHT";
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 720;
            PlayerSettings.resizableWindow = false;
            AssetDatabase.SaveAssets();
            Debug.Log("[RuleSceneBuilder] シーンを作りました");
        }

        /// <summary>Stage Prefab を作る（あれば置き場を保つ）。絵の表と 1 問目のプレビューは毎回語データから作る。</summary>
        private static void BuildStage(WordBook words, Level first)
        {
            var material = Load<Material>(MaterialPath);
            bool exists = AssetDatabase.LoadAssetAtPath<GameObject>(StagePrefabPath) != null;
            var root = exists ? PrefabUtility.LoadPrefabContents(StagePrefabPath) : new GameObject("RuleStage");
            try
            {
                var view = root.GetComponent<RuleStageView>() ?? root.AddComponent<RuleStageView>();
                var serialized = new SerializedObject(view);
                if (!exists)
                {
                    var board = new GameObject("Board").transform;
                    board.SetParent(root.transform, false);
                    var floor = Renderer(board, "Floor", Load<Sprite>(RuleArtGenerator.ArtRoot + RuleArtGenerator.FloorFile), material);
                    floor.drawMode = SpriteDrawMode.Tiled;
                    var pieces = new GameObject("Pieces").transform;
                    pieces.SetParent(board, false);
                    var pool = new List<Object>();
                    for (int i = 0; i < RuleStageView.PoolSize; i++)
                    {
                        var piece = Renderer(pieces, "Piece" + i, null, material);
                        piece.enabled = false;
                        pool.Add(piece);
                    }

                    serialized.FindProperty("_boardRoot").objectReferenceValue = board;
                    serialized.FindProperty("_floor").objectReferenceValue = floor;
                    SetArray(serialized.FindProperty("_pieces"), pool);
                }

                var keys = new List<string>(RuleStageView.RequiredKeys(words));
                var sprites = new List<Object>();
                foreach (string key in keys)
                {
                    string name = key.Substring(key.IndexOf(':') + 1);
                    string file = key.StartsWith("thing:", StringComparison.Ordinal) ? RuleArtGenerator.ThingFile(name) : RuleArtGenerator.TextFile(name);
                    sprites.Add(Load<Sprite>(RuleArtGenerator.ArtRoot + file));
                }

                var keyProperty = serialized.FindProperty("_spriteKeys");
                keyProperty.arraySize = keys.Count;
                for (int i = 0; i < keys.Count; i++) { keyProperty.GetArrayElementAtIndex(i).stringValue = keys[i]; }
                SetArray(serialized.FindProperty("_sprites"), sprites);
                serialized.ApplyModifiedPropertiesWithoutUndo();

                // プレイ前から Scene ビューで見えるよう、1 問目の始めの盤を描いて保存する。
                RuleGame.ShowStart(view, first, words);
                PrefabUtility.SaveAsPrefabAsset(root, StagePrefabPath);
            }
            finally
            {
                if (exists) { PrefabUtility.UnloadPrefabContents(root); }
                else { Object.DestroyImmediate(root); }
            }
        }

        private static SpriteRenderer Renderer(Transform parent, string name, Sprite? sprite, Material material)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var renderer = go.AddComponent<SpriteRenderer>();
            renderer.sprite = sprite;
            renderer.sharedMaterial = material;
            return renderer;
        }

        private static void SetArray(SerializedProperty property, List<Object> values)
        {
            property.arraySize = values.Count;
            for (int i = 0; i < values.Count; i++) { property.GetArrayElementAtIndex(i).objectReferenceValue = values[i]; }
        }

        private static T Load<T>(string path)
            where T : Object =>
            AssetDatabase.LoadAssetAtPath<T>(path) ?? throw new InvalidOperationException("アセットがありません: " + path);

        private static T LoadOrCreate<T>(string path, Func<T> factory)
            where T : Object
        {
            var asset = AssetDatabase.LoadAssetAtPath<T>(path);
            if (asset != null) { return asset; }
            asset = factory();
            AssetDatabase.CreateAsset(asset, path);
            return asset;
        }

        private static void WriteTextIfMissing(string path, string content)
        {
            if (!File.Exists(path)) { File.WriteAllText(path, content); }
        }
    }
}
