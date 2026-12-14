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
    /// 実行：<c>unity run games/088-time-rewind -- -executeMethod Game.Unity.Editor.RewindSceneBuilder.Build</c>
    /// Stage Prefab は配置の正で、既にあれば置き場は保ったまま、絵の表と 1 問目のプレビューだけを作り直す。
    /// </summary>
    public static class RewindSceneBuilder
    {
        public const string Root = "Assets/Game/Unity/";
        public const string ScenePath = "Assets/Scenes/Backtick.unity";
        public const string SettingsPath = Root + "RewindSettings.asset";
        public const string StagePrefabPath = Root + "Prefabs/RewindStage.prefab";
        public const string DataRoot = "Assets/Game/Data/";
        private const string UiRoot = Root + "UI/";
        private const string MaterialPath = RewindArtGenerator.ArtRoot + "SpriteUnlit.mat";

        [MenuItem("Game/Rebuild Backtick Scene")]
        public static void Build()
        {
            Directory.CreateDirectory(Root + "Prefabs");
            Directory.CreateDirectory(UiRoot);
            WriteTextIfMissing(UiRoot + "RewindTheme.tss", "@import url(\"unity-theme://default\");\n");
            WriteTextIfMissing(
                UiRoot + "Hud.uxml",
                "<ui:UXML xmlns:ui=\"UnityEngine.UIElements\">\n    <ui:VisualElement name=\"hud\" style=\"flex-grow: 1;\" />\n</ui:UXML>\n");
            AssetDatabase.Refresh();

            var settings = LoadOrCreate(SettingsPath, ScriptableObject.CreateInstance<RewindSettings>);
            if (settings.Levels == null) { settings.Levels = Load<TextAsset>(DataRoot + "Levels.txt"); }
            if (settings.Solutions == null) { settings.Solutions = Load<TextAsset>(DataRoot + "Solutions.txt"); }
            EditorUtility.SetDirty(settings);
            var error = settings.Validate();
            if (error != null) { throw new InvalidOperationException(error); }
            var (levels, _) = settings.Load();

            RewindArtGenerator.GenerateIfMissing();
            LoadOrCreate(MaterialPath, () =>
                new Material(Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default") ?? throw new InvalidOperationException("Sprite-Unlit-Default がありません。")));
            BuildStage(levels.Levels[0]);
            LoadOrCreate(UiRoot + "RewindPanelSettings.asset", () =>
            {
                var panel = ScriptableObject.CreateInstance<PanelSettings>();
                panel.themeStyleSheet = Load<ThemeStyleSheet>(UiRoot + "RewindTheme.tss");
                panel.scaleMode = PanelScaleMode.ScaleWithScreenSize;
                panel.referenceResolution = new Vector2Int(RewindHud.ReferenceWidth, RewindHud.ReferenceHeight);
                panel.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
                panel.match = 1f;
                return panel;
            });
            AssetDatabase.SaveAssets();

            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) == null)
            {
                var moved = AssetDatabase.MoveAsset("Assets/Scenes/SampleScene.unity", ScenePath);
                if (!string.IsNullOrEmpty(moved)) { throw new InvalidOperationException(moved); }
            }

            // シーンを開くと未使用のアセットがアンロードされるので、シーンに入れるアセットはこの後に読む。
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            foreach (var root in scene.GetRootGameObjects()) { Object.DestroyImmediate(root); }

            var camera = new GameObject("Main Camera").AddComponent<Camera>();
            camera.tag = "MainCamera";
            camera.orthographic = true;
            camera.orthographicSize = RewindGame.MinHalfHeight;
            camera.transform.position = new Vector3(0, 0, -10);
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = RewindPalette.Background;
            camera.gameObject.AddComponent<AudioListener>();

            var stage = (GameObject)PrefabUtility.InstantiatePrefab(Load<GameObject>(StagePrefabPath), scene);
            stage.name = "RewindStage";

            var game = new GameObject("RewindGame");
            var panelRenderer = game.AddComponent<PanelRenderer>();
            panelRenderer.panelSettings = Load<PanelSettings>(UiRoot + "RewindPanelSettings.asset");
            panelRenderer.visualTreeAsset = Load<VisualTreeAsset>(UiRoot + "Hud.uxml");
            var audio = game.AddComponent<RewindAudio>();
            var component = game.AddComponent<RewindGame>();
            var serialized = new SerializedObject(component);
            serialized.FindProperty("_settings").objectReferenceValue = Load<RewindSettings>(SettingsPath);
            serialized.FindProperty("_stage").objectReferenceValue = stage.GetComponent<RewindStageView>();
            serialized.FindProperty("_panel").objectReferenceValue = panelRenderer;
            serialized.FindProperty("_audio").objectReferenceValue = audio;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            game.AddComponent<RewindCaptureScenario>();

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            PlayerSettings.companyName = "100games";
            PlayerSettings.productName = "BACKTICK";
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 720;
            PlayerSettings.resizableWindow = false;
            AssetDatabase.SaveAssets();
            Debug.Log("[RewindSceneBuilder] シーンを作りました");
        }

        /// <summary>Stage Prefab を作る（あれば置き場を保つ）。絵の表と 1 問目のプレビューは毎回作る。</summary>
        private static void BuildStage(Level first)
        {
            var material = Load<Material>(MaterialPath);
            var exists = AssetDatabase.LoadAssetAtPath<GameObject>(StagePrefabPath) != null;
            var root = exists ? PrefabUtility.LoadPrefabContents(StagePrefabPath) : new GameObject("RewindStage");
            try
            {
                var view = root.GetComponent<RewindStageView>() ?? root.AddComponent<RewindStageView>();
                var serialized = new SerializedObject(view);
                if (!exists)
                {
                    var board = new GameObject("Board").transform;
                    board.SetParent(root.transform, false);
                    var backdrop = Renderer(board, "Backdrop", material);
                    serialized.FindProperty("_boardRoot").objectReferenceValue = board;
                    serialized.FindProperty("_backdrop").objectReferenceValue = backdrop;
                    SetArray(serialized.FindProperty("_tiles"), Pool(board, "Tiles", "Tile", RewindStageView.TilePool, material));
                    SetArray(serialized.FindProperty("_platforms"), Pool(board, "Platforms", "Platform", RewindStageView.MoverPool, material));
                    SetArray(serialized.FindProperty("_walkers"), Pool(board, "Walkers", "Walker", RewindStageView.MoverPool, material));
                    serialized.FindProperty("_player").objectReferenceValue = Renderer(board, "Player", material);
                }

                var sprites = new List<Object>();
                foreach (Art art in Enum.GetValues(typeof(Art))) { sprites.Add(Load<Sprite>(RewindArtGenerator.ArtRoot + RewindArtGenerator.FileOf(art))); }
                SetArray(serialized.FindProperty("_sprites"), sprites);
                serialized.ApplyModifiedPropertiesWithoutUndo();

                // プレイ前から Scene ビューで見えるよう、1 問目の始めを描いて保存する。
                RewindGame.ShowStart(view, first);
                PrefabUtility.SaveAsPrefabAsset(root, StagePrefabPath);
            }
            finally
            {
                if (exists) { PrefabUtility.UnloadPrefabContents(root); }
                else { Object.DestroyImmediate(root); }
            }
        }

        private static List<Object> Pool(Transform board, string group, string name, int count, Material material)
        {
            var parent = new GameObject(group).transform;
            parent.SetParent(board, false);
            var pool = new List<Object>();
            for (var i = 0; i < count; i++)
            {
                var r = Renderer(parent, name + i, material);
                r.enabled = false;
                pool.Add(r);
            }

            return pool;
        }

        private static SpriteRenderer Renderer(Transform parent, string name, Material material)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var renderer = go.AddComponent<SpriteRenderer>();
            renderer.sharedMaterial = material;
            return renderer;
        }

        private static void SetArray(SerializedProperty property, List<Object> values)
        {
            property.arraySize = values.Count;
            for (var i = 0; i < values.Count; i++) { property.GetArrayElementAtIndex(i).objectReferenceValue = values[i]; }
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
