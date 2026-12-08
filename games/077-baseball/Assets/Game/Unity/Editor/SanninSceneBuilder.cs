#nullable enable
using System;
using System.IO;
using Game.Core;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace Game.Unity.Editor
{
    /// <summary>
    /// さんにん野球の素材・Stage Prefab・UI 設定・設定アセット・シーンを作り、検証する。
    /// Stage Prefab は Core の球場（<see cref="FieldLayout"/>）から作り、タイトルの表示で置く（プレイ前から Scene ビューで見える）。
    /// 既にある Prefab・素材・設定アセットは、Stage の照合（<see cref="SanninStage.Mismatch"/>）を通る限り上書きしない（手で調整した値を残す）。
    /// 実行：<c>unity run games/077-baseball -- -executeMethod Game.Unity.Editor.SanninSceneBuilder.Build</c>
    /// </summary>
    public static class SanninSceneBuilder
    {
        public const string ScenePath = "Assets/Scenes/Sannin.unity";
        public const string PrefabPath = UnityRoot + "Prefabs/SanninStage.prefab";
        private const string UnityRoot = "Assets/Game/Unity/";
        private const string ArtRoot = UnityRoot + "Art/";
        private const string Prefix = "Sannin";

        /// <summary>素材の名前と色。既にあれば上書きしない。</summary>
        private static readonly (string Name, Color Color, bool Unlit, float Alpha)[] Materials =
        {
            ("Grass", new Color(0.13f, 0.30f, 0.14f), false, 1f),
            ("Fair", new Color(0.20f, 0.45f, 0.20f), false, 1f),
            ("Dirt", new Color(0.62f, 0.45f, 0.30f), false, 1f),
            ("InfieldGrass", new Color(0.24f, 0.50f, 0.23f), false, 1f),
            ("White", new Color(0.95f, 0.95f, 0.92f), false, 1f),
            ("Fence", new Color(0.10f, 0.22f, 0.16f), false, 1f),
            ("Visitors", new Color(0.25f, 0.50f, 0.95f), false, 1f),
            ("Home", new Color(0.92f, 0.30f, 0.25f), false, 1f),
            ("Bat", new Color(0.60f, 0.42f, 0.22f), false, 1f),
            ("Ball", new Color(1f, 1f, 1f), true, 1f),
            ("Shadow", new Color(0f, 0f, 0f), true, 0.45f),
            ("Zone", new Color(1f, 1f, 1f), true, 0.9f),
            ("Cursor", new Color(1f, 0.85f, 0.2f), true, 0.4f),
            ("CourseMark", new Color(1f, 0.45f, 0.15f), true, 0.7f),
        };

        [MenuItem("Game/Rebuild Sannin Scene")]
        public static void Build()
        {
            EnsureFolder(UnityRoot + "Prefabs");
            EnsureFolder(UnityRoot + "UI");
            EnsureFolder(ArtRoot.TrimEnd('/'));
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) == null && AssetDatabase.LoadAssetAtPath<SceneAsset>("Assets/Scenes/SampleScene.unity") != null)
            {
                var moved = AssetDatabase.MoveAsset("Assets/Scenes/SampleScene.unity", ScenePath);
                if (!string.IsNullOrEmpty(moved)) { throw new InvalidOperationException(moved); }
            }

            WriteTextIfMissing(UnityRoot + "UI/SanninTheme.tss", "@import url(\"unity-theme://default\");\n");
            WriteTextIfMissing(
                UnityRoot + "UI/Hud.uxml",
                "<ui:UXML xmlns:ui=\"UnityEngine.UIElements\">\n    <ui:VisualElement name=\"hud\" style=\"flex-grow: 1; position: absolute; left: 0; right: 0; top: 0; bottom: 0;\" />\n</ui:UXML>\n");
            AssetDatabase.Refresh();

            LoadOrCreate(SanninBuildCheck.SettingsPath, ScriptableObject.CreateInstance<SanninSettings>);
            var check = SanninBuildCheck.CheckSettings();
            if (check != null) { throw new InvalidOperationException(check); }
            CreateMaterials();
            BuildStagePrefab();
            check = SanninBuildCheck.Check();
            if (check != null) { throw new InvalidOperationException(check); }
            LoadOrCreate(UnityRoot + "UI/SanninPanelSettings.asset", () =>
            {
                var ps = ScriptableObject.CreateInstance<PanelSettings>();
                ps.themeStyleSheet = Required<ThemeStyleSheet>(UnityRoot + "UI/SanninTheme.tss");
                ps.scaleMode = PanelScaleMode.ScaleWithScreenSize;
                ps.referenceResolution = new Vector2Int(1920, 1080);
                ps.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
                ps.match = 1f;
                return ps;
            });
            AssetDatabase.SaveAssets();

            // シーンを開いてからアセットを読む（OpenScene のアンロードで参照が切れるのを防ぐ）
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var settings = Required<SanninSettings>(SanninBuildCheck.SettingsPath);
            var panelSettings = Required<PanelSettings>(UnityRoot + "UI/SanninPanelSettings.asset");

            // Prefab を作り直すと古いインスタンスが別名で残ることがあるので、前方一致で消す（018）
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.name.StartsWith(Prefix, StringComparison.Ordinal) || root.GetComponent<SanninGame>() != null || root.GetComponent<SanninStage>() != null)
                {
                    Object.DestroyImmediate(root);
                }
            }

            var stageObj = (GameObject)PrefabUtility.InstantiatePrefab(Required<GameObject>(PrefabPath));
            stageObj.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            var stage = stageObj.GetComponent<SanninStage>();
            var mismatch = stage.Mismatch();
            if (mismatch != null) { throw new InvalidOperationException("SanninStage: " + mismatch); }

            var camera = Object.FindAnyObjectByType<Camera>();
            if (camera == null)
            {
                var camObj = new GameObject("Main Camera") { tag = "MainCamera" };
                camera = camObj.AddComponent<Camera>();
            }

            camera.orthographic = false;
            camera.nearClipPlane = 0.2f;
            camera.farClipPlane = 400f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.45f, 0.62f, 0.82f);
            SanninView.Apply(camera, pitchView: false);

            var light = Object.FindAnyObjectByType<Light>();
            if (light != null)
            {
                light.transform.rotation = Quaternion.Euler(55f, -30f, 0f);
                light.color = new Color(1f, 0.97f, 0.9f);
                light.intensity = 1.1f;
                light.shadows = LightShadows.None;
            }

            RenderSettings.skybox = null;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.45f, 0.48f, 0.52f);
            RenderSettings.fog = false;

            var gameObj = new GameObject(Prefix + "Game");
            var hud = gameObj.AddComponent<PanelRenderer>();
            hud.panelSettings = panelSettings;
            hud.visualTreeAsset = Required<VisualTreeAsset>(UnityRoot + "UI/Hud.uxml");
            var game = gameObj.AddComponent<SanninGame>();
            var so = new SerializedObject(game);
            so.FindProperty("_settings").objectReferenceValue = settings;
            so.FindProperty("_hudRenderer").objectReferenceValue = hud;
            so.FindProperty("_camera").objectReferenceValue = camera;
            so.FindProperty("_stage").objectReferenceValue = stage;
            so.ApplyModifiedPropertiesWithoutUndo();
            gameObj.AddComponent<SanninCaptureScenario>();

            EditorSceneManager.SaveScene(scene);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            PlayerSettings.companyName = "100games";
            PlayerSettings.productName = "SanninYakyu";
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 720;
            PlayerSettings.resizableWindow = false;
            AssetDatabase.SaveAssets();

            var games = 0;
            var stages = 0;
            foreach (var r in scene.GetRootGameObjects())
            {
                if (r.GetComponent<SanninGame>() != null) { games++; }
                if (r.GetComponent<SanninStage>() != null) { stages++; }
            }

            if (games != 1 || stages != 1) { throw new InvalidOperationException($"SanninGame が {games}・SanninStage が {stages} です。"); }
            Debug.Log("[SanninSceneBuilder] シーンを作り、検証しました。");
            if (Application.isBatchMode) { EditorApplication.Exit(0); }
        }

        private static void BuildStagePrefab()
        {
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (existing != null && existing.GetComponent<SanninStage>()?.Mismatch() == null) { return; }
            var root = new GameObject("SanninStage");
            try
            {
                var stage = root.AddComponent<SanninStage>();
                Transform Group(string name)
                {
                    var g = new GameObject(name).transform;
                    g.SetParent(root.transform, false);
                    return g;
                }

                Material M(string name) => Required<Material>(ArtRoot + name + ".mat");

                // 地面
                var ground = Group("Ground");
                Part(PrimitiveType.Cube, "Grass", ground, M("Grass"), new Vector3(0f, -0.06f, 40f), new Vector3(260f, 0.1f, 220f));
                var fair = FieldLayout.FenceDistance / 1000f;
                Flat(Part(PrimitiveType.Cube, "Fair", ground, M("Fair"), new Vector3(0f, -0.02f, fair * 0.7071f), new Vector3(fair, 0.04f, fair)), 45f);
                var diagonal = FieldLayout.BaseDiagonal / 1000f;
                Flat(Part(PrimitiveType.Cube, "InfieldDirt", ground, M("Dirt"), new Vector3(0f, 0f, diagonal), new Vector3(31f, 0.04f, 31f)), 45f);
                Flat(Part(PrimitiveType.Cube, "InfieldGrass", ground, M("InfieldGrass"), new Vector3(0f, 0.01f, diagonal), new Vector3(24f, 0.04f, 24f)), 45f);
                Part(PrimitiveType.Cylinder, "Mound", ground, M("Dirt"), SanninStage.World(FieldLayout.Mound) + new Vector3(0f, 0.04f, 0f), new Vector3(5.5f, 0.06f, 5.5f));
                Part(PrimitiveType.Cylinder, "HomeCircle", ground, M("Dirt"), new Vector3(0f, 0.02f, 0f), new Vector3(8f, 0.03f, 8f));
                var lineLength = FieldLayout.FenceDistance / 1000f;
                foreach (var side in new[] { -1, 1 })
                {
                    var line = Part(PrimitiveType.Cube, side < 0 ? "LeftLine" : "RightLine", ground, M("White"), new Vector3(side * lineLength * 0.3536f, 0.045f, lineLength * 0.3536f), new Vector3(0.12f, 0.02f, lineLength));
                    Flat(line, side * 45f);
                }

                var bases = new Transform[4];
                for (var b = 0; b < 4; b++)
                {
                    var size = b == 0 ? new Vector3(0.45f, 0.03f, 0.45f) : new Vector3(0.6f, 0.1f, 0.6f);
                    bases[b] = Part(PrimitiveType.Cube, b == 0 ? "HomePlate" : "Base" + b, ground, M("White"), SanninStage.World(FieldLayout.Base(b)) + new Vector3(0f, 0.05f, 0f), size).transform;
                    Flat(bases[b].GetComponent<Renderer>(), 45f);
                }

                var fenceGroup = Group("Fence");
                var fence = new Transform[SanninStage.FenceSegments];
                for (var i = 0; i < fence.Length; i++)
                {
                    var (position, angle) = SanninStage.FenceSegment(i);
                    fence[i] = Part(PrimitiveType.Cube, $"Fence{i:00}", fenceGroup, M("Fence"), position, new Vector3(SanninStage.FenceLength, FieldLayout.FenceHeight / 1000f, SanninStage.FenceThickness)).transform;
                    fence[i].localRotation = Quaternion.Euler(0f, angle, 0f);
                }

                // 人
                var people = Group("Players");
                // タイトルの表示（見下ろしの視点）で置く
                var field = SanninStage.FieldPeopleScale;
                var body = SanninStage.Body(1f);
                var fieldBody = SanninStage.Body(field);
                var fielders = new Renderer[FieldLayout.Fielders];
                for (var f = 0; f < fielders.Length; f++) { fielders[f] = Part(PrimitiveType.Capsule, "Fielder_" + (Fielder)f, people, M("Home"), SanninStage.Standing(FieldLayout.FielderHome((Fielder)f), field), fieldBody); }
                var pitcher = Part(PrimitiveType.Capsule, "Pitcher", people, M("Home"), SanninStage.PitcherSpot(field), fieldBody);
                var batter = Part(PrimitiveType.Capsule, "Batter", people, M("Visitors"), SanninStage.BatterBox, body);
                var batPivot = new GameObject("BatPivot").transform;
                batPivot.SetParent(batter.transform, false);
                batPivot.localPosition = new Vector3(0.5f, 0.15f, 0f);
                batPivot.localRotation = SanninStage.BatRest;
                var bat = Part(PrimitiveType.Cube, "Bat", batPivot, M("Bat"), new Vector3(0f, 0.45f, 0f), new Vector3(0.08f, 0.9f, 0.08f));
                bat.transform.localScale = new Vector3(0.08f / SanninStage.PlayerWidth, 0.9f / (SanninStage.PlayerHeight / 2f), 0.08f / SanninStage.PlayerWidth);
                var runners = new Renderer[4];
                for (var r = 0; r < runners.Length; r++) { runners[r] = Part(PrimitiveType.Capsule, "Runner" + r, people, M("Visitors"), SanninStage.RunnerHome(r), fieldBody); }

                // 球・ゾーン・カーソル
                var marks = Group("Marks");
                var ball = Part(PrimitiveType.Sphere, "Ball", marks, M("Ball"), SanninStage.BallInHand, Vector3.one * (SanninStage.BallScale * SanninStage.FieldBallScale)).transform;
                var shadow = Part(PrimitiveType.Cylinder, "BallShadow", marks, M("Shadow"), new Vector3(0f, 0.03f, 0f), new Vector3(SanninStage.ShadowSize * SanninStage.FieldBallScale, 0.005f, SanninStage.ShadowSize * SanninStage.FieldBallScale)).transform;
                var zone = new Transform[4];
                for (var i = 0; i < 4; i++)
                {
                    var (position, scale) = SanninStage.ZoneBar(i);
                    zone[i] = Part(PrimitiveType.Cube, "ZoneBar" + i, marks, M("Zone"), position, scale).transform;
                }

                var cursor = Part(PrimitiveType.Cylinder, "Cursor", marks, M("Cursor"), SanninStage.Plate(FieldLayout.ZoneCenter), new Vector3(0.2f, 0.004f, 0.2f)).transform;
                cursor.localRotation = Quaternion.Euler(90f, 0f, 0f);
                var courseMark = Part(PrimitiveType.Cube, "CourseMark", marks, M("CourseMark"), SanninStage.Plate(FieldLayout.ZoneCenter), new Vector3(FieldLayout.CourseColumn / 1000f, FieldLayout.CourseRow / 1000f, 0.01f)).transform;

                stage.Assign(bases, fence, fielders, pitcher, batter, batPivot, runners, ball, shadow, zone, cursor, courseMark, M("Visitors"), M("Home"));
                stage.ShowStart();
                var mismatch = stage.Mismatch();
                if (mismatch != null) { throw new InvalidOperationException("SanninStage を作れません: " + mismatch); }
                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        private static void CreateMaterials()
        {
            foreach (var (name, color, unlit, alpha) in Materials)
            {
                var path = ArtRoot + name + ".mat";
                if (AssetDatabase.LoadAssetAtPath<Material>(path) != null) { continue; }
                AssetDatabase.CreateAsset(NewMaterial(color, unlit, alpha), path);
            }

            AssetDatabase.SaveAssets();
        }

        /// <summary>素材を 1 つ作る（保存はしない）。半透明なら URP の Transparent にする（073）。</summary>
        public static Material NewMaterial(Color color, bool unlit, float alpha)
        {
            var material = new Material(Shader.Find(unlit ? "Universal Render Pipeline/Unlit" : "Universal Render Pipeline/Lit"));
            material.SetColor("_BaseColor", new Color(color.r, color.g, color.b, alpha));
            if (!unlit)
            {
                material.SetFloat("_Smoothness", 0.1f);
                material.SetFloat("_Metallic", 0f);
            }

            if (alpha < 1f)
            {
                material.SetFloat("_Surface", 1);
                material.SetFloat("_Blend", 0);
                material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                material.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                material.SetFloat("_ZWrite", 0);
                material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                material.SetOverrideTag("RenderType", "Transparent");
                material.renderQueue = (int)RenderQueue.Transparent;
                material.SetShaderPassEnabled("ShadowCaster", false);
            }

            return material;
        }

        private static Renderer Part(PrimitiveType type, string name, Transform parent, Material material, Vector3 position, Vector3 scale)
        {
            var obj = GameObject.CreatePrimitive(type);
            obj.name = name;
            Object.DestroyImmediate(obj.GetComponent<Collider>());
            obj.transform.SetParent(parent, false);
            obj.transform.localPosition = position;
            obj.transform.localScale = scale;
            var renderer = obj.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return renderer;
        }

        private static void Flat(Renderer renderer, float yaw) => renderer.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);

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

        internal static T Required<T>(string path)
            where T : Object
        {
            var asset = AssetDatabase.LoadAssetAtPath<T>(path);
            return asset != null ? asset : throw new InvalidOperationException($"アセットがありません: {path}");
        }

        private static void EnsureFolder(string path)
        {
            path = path.TrimEnd('/');
            if (AssetDatabase.IsValidFolder(path)) { return; }
            var parent = Path.GetDirectoryName(path)!.Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }

        private static void WriteTextIfMissing(string path, string text)
        {
            if (File.Exists(path)) { return; }
            File.WriteAllText(path, text);
            AssetDatabase.ImportAsset(path);
        }
    }
}
