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
using Shape = Game.Unity.Editor.RhythmArtGenerator.Shape;

namespace Game.Unity.Editor
{
    /// <summary>
    /// 絵・設定アセット・Stage Prefab・UI・シーンを組み立てる。
    /// 実行：<c>unity run games/089-rhythm-minigames -- -executeMethod Game.Unity.Editor.RhythmSceneBuilder.Build</c>
    /// Stage Prefab は配置の正で、既にあれば作り直さない（位置・大きさ・色の調整を保つ）。
    /// </summary>
    public static class RhythmSceneBuilder
    {
        public const string Root = "Assets/Game/Unity/";
        public const string ScenePath = "Assets/Scenes/BeatPocket.unity";
        public const string SettingsPath = Root + "RhythmSettings.asset";
        public const string StagePrefabPath = Root + "Prefabs/RhythmStage.prefab";
        public const string ChartsPath = "Assets/Game/Data/Charts.txt";
        private const string UiRoot = Root + "UI/";
        private const string MaterialPath = RhythmArtGenerator.ArtRoot + "SpriteUnlit.mat";

        private static readonly Color _ink = new(0.10f, 0.10f, 0.14f);
        private static readonly Color _white = new(1f, 0.98f, 0.94f);

        [MenuItem("Game/Rebuild Beat Pocket Scene")]
        public static void Build()
        {
            Directory.CreateDirectory(Root + "Prefabs");
            Directory.CreateDirectory(UiRoot);
            WriteTextIfMissing(UiRoot + "RhythmTheme.tss", "@import url(\"unity-theme://default\");\n");
            WriteTextIfMissing(
                UiRoot + "Hud.uxml",
                "<ui:UXML xmlns:ui=\"UnityEngine.UIElements\">\n    <ui:VisualElement name=\"hud\" style=\"flex-grow: 1;\" />\n</ui:UXML>\n");
            AssetDatabase.Refresh();

            var settings = LoadOrCreate(SettingsPath, ScriptableObject.CreateInstance<RhythmSettings>);
            if (settings.Charts == null) { settings.Charts = Load<TextAsset>(ChartsPath); }
            EditorUtility.SetDirty(settings);
            var error = settings.Validate();
            if (error != null) { throw new InvalidOperationException(error); }

            RhythmArtGenerator.GenerateIfMissing();
            LoadOrCreate(MaterialPath, () =>
                new Material(Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default") ?? throw new InvalidOperationException("Sprite-Unlit-Default がありません。")));
            BuildStage();
            LoadOrCreate(UiRoot + "RhythmPanelSettings.asset", () =>
            {
                var panel = ScriptableObject.CreateInstance<PanelSettings>();
                panel.themeStyleSheet = Load<ThemeStyleSheet>(UiRoot + "RhythmTheme.tss");
                panel.scaleMode = PanelScaleMode.ScaleWithScreenSize;
                panel.referenceResolution = new Vector2Int(RhythmHud.ReferenceWidth, RhythmHud.ReferenceHeight);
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
            camera.orthographicSize = RhythmGame.MinHalfHeight;
            camera.transform.position = new Vector3(0, 0, -10);
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = RhythmPalette.Background;
            camera.gameObject.AddComponent<AudioListener>();

            var stage = (GameObject)PrefabUtility.InstantiatePrefab(Load<GameObject>(StagePrefabPath), scene);
            stage.name = "RhythmStage";

            var game = new GameObject("RhythmGame");
            var panelRenderer = game.AddComponent<PanelRenderer>();
            panelRenderer.panelSettings = Load<PanelSettings>(UiRoot + "RhythmPanelSettings.asset");
            panelRenderer.visualTreeAsset = Load<VisualTreeAsset>(UiRoot + "Hud.uxml");
            var audio = game.AddComponent<RhythmAudio>();
            var component = game.AddComponent<RhythmGame>();
            var serialized = new SerializedObject(component);
            serialized.FindProperty("_settings").objectReferenceValue = Load<RhythmSettings>(SettingsPath);
            serialized.FindProperty("_stage").objectReferenceValue = stage.GetComponent<RhythmStageView>();
            serialized.FindProperty("_panel").objectReferenceValue = panelRenderer;
            serialized.FindProperty("_audio").objectReferenceValue = audio;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            game.AddComponent<RhythmCaptureScenario>();

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            PlayerSettings.companyName = "100games";
            PlayerSettings.productName = "BEAT POCKET";
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 720;
            PlayerSettings.resizableWindow = false;
            PlayerSettings.runInBackground = false;
            AssetDatabase.SaveAssets();
            Debug.Log("[RhythmSceneBuilder] シーンを作りました");
        }

        /// <summary>Stage Prefab が無ければ作る。プレイ前から Scene ビューで見えるよう、最初のゲームの止まった絵を出して保存する。</summary>
        private static void BuildStage()
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(StagePrefabPath) != null) { return; }

            var material = Load<Material>(MaterialPath);
            var sprites = new Dictionary<Shape, Sprite>();
            foreach (Shape shape in Enum.GetValues(typeof(Shape))) { sprites[shape] = Load<Sprite>(RhythmArtGenerator.PathOf(shape)); }
            var kit = new Kit(material, sprites);

            var root = new GameObject("RhythmStage");
            try
            {
                var view = root.AddComponent<RhythmStageView>();
                var backdrop = kit.Part(root.transform, "Backdrop", Shape.Square, Vector2.zero, new Vector2(20f, 11f), RhythmPalette.Backdrop(GameKind.Mimic), -10);
                var floor = kit.Part(root.transform, "Floor", Shape.Square, new Vector2(0, -4f), new Vector2(20f, 3f), RhythmPalette.Floor(GameKind.Mimic), -9);
                var lamps = new List<Object>();
                for (var i = 0; i < RhythmStageView.Lamps; i++)
                {
                    var size = i == 0 ? 0.42f : 0.32f;
                    lamps.Add(kit.Part(root.transform, "Lamp" + i, Shape.Circle, new Vector2(-1.2f + (i * 0.8f), 3.95f), new Vector2(size, size), RhythmPalette.Dim, 5));
                }

                var views = new List<Object>
                {
                    Mimic(kit, root.transform),
                    Hold(kit, root.transform),
                    Side(kit, root.transform),
                    Pose(kit, root.transform),
                    Offbeat(kit, root.transform),
                };

                var serialized = new SerializedObject(view);
                serialized.FindProperty("_backdrop").objectReferenceValue = backdrop;
                serialized.FindProperty("_floor").objectReferenceValue = floor;
                SetArray(serialized.FindProperty("_lamps"), lamps);
                SetArray(serialized.FindProperty("_views"), views);
                serialized.ApplyModifiedPropertiesWithoutUndo();

                var book = ChartBook.Parse(Load<TextAsset>(ChartsPath).text).Require();
                view.Show(RhythmStageView.Idle(book.Charts[0]));
                PrefabUtility.SaveAsPrefabAsset(root, StagePrefabPath);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        private static MimicView Mimic(Kit kit, Transform parent)
        {
            var root = kit.Group(parent, "Mimic", Vector2.zero);
            Bird(kit, root, "Teacher", new Vector2(-4f, -1.4f), new Color(0.98f, 0.62f, 0.30f), false);
            Bird(kit, root, "Player", new Vector2(4f, -1.4f), new Color(0.96f, 0.96f, 0.92f), true);
            for (var row = 0; row < MimicView.Rows; row++)
            {
                for (var i = 0; i < MimicView.Dots; i++)
                {
                    var x = (i - 7.5f) * 0.32f;
                    var y = 1.9f - (row * 0.4f);
                    var size = i % 4 == 0 ? 0.24f : 0.16f;
                    var n = (row * MimicView.Dots) + i;
                    kit.Part(root, "TeacherDot" + n, Shape.Circle, new Vector2(-4f + x, y), new Vector2(size, size), RhythmPalette.Dim, 2);
                    kit.Part(root, "PlayerDot" + n, Shape.Circle, new Vector2(4f + x, y), new Vector2(size, size), RhythmPalette.Dim, 2);
                }
            }

            return root.gameObject.AddComponent<MimicView>();
        }

        private static void Bird(Kit kit, Transform parent, string name, Vector2 at, Color body, bool mirrored)
        {
            var bird = kit.Group(parent, name, at);
            if (mirrored) { bird.localScale = new Vector3(-1, 1, 1); }
            kit.Part(bird, "Body", Shape.Circle, new Vector2(0, 1.2f), new Vector2(2.4f, 2.4f), body, 0);
            kit.Part(bird, "Belly", Shape.Circle, new Vector2(0.15f, 0.85f), new Vector2(1.5f, 1.3f), Color.Lerp(body, Color.white, 0.55f), 1);
            kit.Part(bird, "Eye", Shape.Circle, new Vector2(0.45f, 1.7f), new Vector2(0.34f, 0.34f), _ink, 2);
            kit.Part(bird, "Beak", Shape.Triangle, new Vector2(1.3f, 1.35f), new Vector2(0.6f, 0.6f), new Color(1f, 0.70f, 0.15f), 1, -90f);
            kit.Part(bird, "FootL", Shape.Square, new Vector2(-0.35f, -0.05f), new Vector2(0.14f, 0.3f), new Color(1f, 0.70f, 0.15f), 0);
            kit.Part(bird, "FootR", Shape.Square, new Vector2(0.35f, -0.05f), new Vector2(0.14f, 0.3f), new Color(1f, 0.70f, 0.15f), 0);
        }

        private static HoldView Hold(Kit kit, Transform parent)
        {
            var root = kit.Group(parent, "Hold", Vector2.zero);
            var green = new Color(0.40f, 0.78f, 0.36f);
            var frog = kit.Group(root, "Frog", new Vector2(0, -2.7f));
            kit.Part(frog, "Body", Shape.Circle, new Vector2(0, 0.95f), new Vector2(3f, 1.9f), green, 0);
            kit.Part(frog, "Belly", Shape.Circle, new Vector2(0, 0.7f), new Vector2(1.9f, 1.1f), new Color(0.88f, 0.95f, 0.70f), 1);
            foreach (var side in new[] { -1f, 1f })
            {
                kit.Part(frog, side < 0 ? "EyeL" : "EyeR", Shape.Circle, new Vector2(side * 0.75f, 1.95f), new Vector2(0.8f, 0.8f), green, 0);
                kit.Part(frog, side < 0 ? "WhiteL" : "WhiteR", Shape.Circle, new Vector2(side * 0.75f, 2.0f), new Vector2(0.5f, 0.5f), _white, 1);
                kit.Part(frog, side < 0 ? "PupilL" : "PupilR", Shape.Circle, new Vector2(side * 0.75f, 2.0f), new Vector2(0.24f, 0.24f), _ink, 2);
            }

            kit.Part(root, "Lamp", Shape.Circle, new Vector2(0, 2.3f), new Vector2(0.9f, 0.9f), RhythmPalette.Dim, 2);
            kit.Part(root, "Gauge", Shape.Square, new Vector2(0, -4.15f), new Vector2(3.2f, 0.3f), new Color(0f, 0f, 0f, 0.35f), 1);
            kit.Part(root, "GaugeFill", Shape.Square, new Vector2(0, -4.15f), new Vector2(3.2f, 0.3f), RhythmPalette.Dim, 2);
            return root.gameObject.AddComponent<HoldView>();
        }

        private static SideView Side(Kit kit, Transform parent)
        {
            var root = kit.Group(parent, "Side", Vector2.zero);
            var kid = kit.Group(root, "Kid", new Vector2(0, -2.4f));
            var shirt = new Color(0.25f, 0.45f, 0.80f);
            kit.Part(kid, "Body", Shape.Circle, new Vector2(0, 0.3f), new Vector2(1.6f, 1.9f), shirt, 0);
            kit.Part(kid, "Head", Shape.Circle, new Vector2(0, 1.75f), new Vector2(1.3f, 1.3f), new Color(1f, 0.84f, 0.68f), 1);
            kit.Part(kid, "EyeL", Shape.Circle, new Vector2(-0.25f, 1.8f), new Vector2(0.16f, 0.16f), _ink, 2);
            kit.Part(kid, "EyeR", Shape.Circle, new Vector2(0.25f, 1.8f), new Vector2(0.16f, 0.16f), _ink, 2);
            kit.Part(root, "LeftHand", Shape.Square, new Vector2(-2.6f, -1.6f), new Vector2(1.3f, 0.35f), new Color(0.95f, 0.35f, 0.30f), 1);
            kit.Part(root, "RightHand", Shape.Square, new Vector2(2.6f, -1.6f), new Vector2(1.3f, 0.35f), new Color(0.30f, 0.55f, 0.95f), 1);
            for (var i = 0; i < SideView.Balls; i++)
            {
                var ball = kit.Part(root, "Ball" + i, Shape.Circle, new Vector2(0, 4.2f), new Vector2(0.55f, 0.55f), RhythmPalette.Light, 3);
                ball.enabled = false;
            }

            return root.gameObject.AddComponent<SideView>();
        }

        private static PoseView Pose(Kit kit, Transform parent)
        {
            var root = kit.Group(parent, "Pose", Vector2.zero);
            Robot(kit, root, "Caller", new Vector2(-3.8f, -2.2f), new Color(0.80f, 0.82f, 0.90f), RhythmPalette.Accent(GameKind.Pose));
            Robot(kit, root, "Player", new Vector2(3.8f, -2.2f), new Color(0.95f, 0.85f, 0.45f), new Color(0.50f, 0.95f, 0.80f));
            return root.gameObject.AddComponent<PoseView>();
        }

        private static void Robot(Kit kit, Transform parent, string name, Vector2 at, Color body, Color arrow)
        {
            var robot = kit.Group(parent, name, at);
            kit.Part(robot, "Body", Shape.Square, new Vector2(0, 0.9f), new Vector2(1.8f, 2.0f), body, 0);
            kit.Part(robot, "Head", Shape.Square, new Vector2(0, 2.5f), new Vector2(1.4f, 1.1f), Color.Lerp(body, Color.white, 0.3f), 0);
            kit.Part(robot, "EyeL", Shape.Circle, new Vector2(-0.3f, 2.55f), new Vector2(0.26f, 0.26f), _ink, 1);
            kit.Part(robot, "EyeR", Shape.Circle, new Vector2(0.3f, 2.55f), new Vector2(0.26f, 0.26f), _ink, 1);
            kit.Part(robot, "Antenna", Shape.Circle, new Vector2(0, 3.25f), new Vector2(0.25f, 0.25f), arrow, 1);
            var a = kit.Part(robot, "Arrow", Shape.Arrow, new Vector2(0, 4.3f), new Vector2(1.5f, 1.5f), arrow, 3);
            a.enabled = false;
        }

        private static OffbeatView Offbeat(Kit kit, Transform parent)
        {
            var root = kit.Group(parent, "Offbeat", Vector2.zero);
            var pendulum = kit.Group(root, "Pendulum", new Vector2(0, 2.7f));
            kit.Part(pendulum, "Rod", Shape.Square, new Vector2(0, -1.3f), new Vector2(0.1f, 2.6f), new Color(0.85f, 0.80f, 0.70f), 1);
            kit.Part(pendulum, "Bob", Shape.Circle, new Vector2(0, -2.6f), new Vector2(0.6f, 0.6f), RhythmPalette.Accent(GameKind.Offbeat), 2);
            kit.Part(root, "Drum", Shape.Circle, new Vector2(0, -2.55f), new Vector2(3f, 0.9f), new Color(0.75f, 0.30f, 0.25f), 0);
            kit.Part(root, "LeftPalm", Shape.Circle, new Vector2(-1.7f, -1.4f), new Vector2(0.9f, 1.3f), new Color(1f, 0.82f, 0.66f), 1);
            kit.Part(root, "RightPalm", Shape.Circle, new Vector2(1.7f, -1.4f), new Vector2(0.9f, 1.3f), new Color(1f, 0.82f, 0.66f), 1);
            var shade = kit.Part(root, "Shade", Shape.Square, Vector2.zero, new Vector2(20f, 11f), new Color(0f, 0f, 0f, 0.5f), 4);
            shade.enabled = false;
            return root.gameObject.AddComponent<OffbeatView>();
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

        /// <summary>部品を作る道具。</summary>
        private sealed class Kit
        {
            private readonly Material _material;
            private readonly Dictionary<Shape, Sprite> _sprites;

            public Kit(Material material, Dictionary<Shape, Sprite> sprites)
            {
                _material = material;
                _sprites = sprites;
            }

            public Transform Group(Transform parent, string name, Vector2 at)
            {
                var go = new GameObject(name);
                go.transform.SetParent(parent, false);
                go.transform.localPosition = at;
                return go.transform;
            }

            public SpriteRenderer Part(Transform parent, string name, Shape shape, Vector2 at, Vector2 scale, Color color, int order, float rotation = 0f)
            {
                var go = new GameObject(name);
                go.transform.SetParent(parent, false);
                go.transform.localPosition = at;
                go.transform.localScale = new Vector3(scale.x, scale.y, 1f);
                go.transform.localEulerAngles = new Vector3(0, 0, rotation);
                var renderer = go.AddComponent<SpriteRenderer>();
                renderer.sharedMaterial = _material;
                renderer.sprite = _sprites[shape];
                renderer.color = color;
                renderer.sortingOrder = order;
                return renderer;
            }
        }
    }
}
