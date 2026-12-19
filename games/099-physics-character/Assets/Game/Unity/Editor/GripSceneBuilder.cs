using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;

namespace Game.Unity.Editor
{
    /// <summary>GRIP CLIMBER のシーンを作る。コースはここが正本。</summary>
    public static class GripSceneBuilder
    {
        private const string Root = "Assets/Game/Unity/";
        internal const string ScenePath = "Assets/Scenes/GripClimber.unity";
        internal const string SettingsPath = Root + "GripSettings.asset";

        [MenuItem("Game/Build Grip Climber")]
        public static void Build()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var settings = Asset<GripSettings>(SettingsPath);
            settings.Validate();

            // ①運搬エリア
            Block("Ground1", new Vector3(0, -0.5f, 0), new Vector3(16, 1, 16),
                new Color(0.35f, 0.45f, 0.35f));
            var box = Block("Box", new Vector3(-3, 0.6f, 0), Vector3.one * 1.2f,
                new Color(0.75f, 0.55f, 0.30f));
            var cargo = box.AddComponent<Rigidbody>();
            cargo.mass = 2f;
            cargo.constraints = RigidbodyConstraints.FreezeRotationX | RigidbodyConstraints.FreezeRotationZ;
            box.AddComponent<GripTarget>().Configure(1);
            var switchZone = Block("Switch", new Vector3(4, 0.1f, 0),
                new Vector3(2, 0.2f, 2), new Color(0.90f, 0.80f, 0.30f));
            Object.DestroyImmediate(switchZone.GetComponent<Collider>());
            var door = Block("Door", new Vector3(8, 2, 0), new Vector3(0.5f, 4, 16),
                new Color(0.55f, 0.35f, 0.20f));

            // ②登攀エリア
            Block("Ground2", new Vector3(16, -0.5f, 0), new Vector3(16, 1, 16),
                new Color(0.40f, 0.40f, 0.50f));
            Block("ClimbWall", new Vector3(22, 4, 0), new Vector3(1, 9, 8),
                new Color(0.50f, 0.42f, 0.38f));
            var targetId = 10;
            for (var row = 0; row < 8; row++)
            {
                for (var column = 0; column < 3; column++)
                {
                    var grip = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                    grip.name = $"Grip {row}-{column}";
                    grip.transform.position = new Vector3(
                        21.1f, 1.5f + (row * 1.3f), -1.2f + (column * 1.2f));
                    grip.transform.localScale = Vector3.one * 0.45f;
                    grip.GetComponent<Collider>().isTrigger = true;
                    grip.GetComponent<MeshRenderer>().sharedMaterial = Material(
                        new Color(0.95f, 0.75f, 0.30f));
                    grip.AddComponent<GripTarget>().Configure(targetId++);
                }
            }

            // ③ゴール台
            var goal = Block("GoalPlatform", new Vector3(26, 8.5f, 0), new Vector3(8, 1, 8),
                new Color(0.85f, 0.70f, 0.25f));

            var checkpoints = new[]
            {
                Marker("Checkpoint0", new Vector3(-6, 1, 0)),
                Marker("Checkpoint1", new Vector3(18, 1, 0)),
                Marker("Checkpoint2", new Vector3(23, 10, 0)),
            };

            var body = Capsule("Body", new Vector3(-6, 1.2f, 0),
                new Color(0.30f, 0.55f, 0.90f));
            body.mass = 3f;
            body.constraints = RigidbodyConstraints.FreezeRotationX |
                RigidbodyConstraints.FreezeRotationZ;
            var leftHand = Hand("LeftHand", new Vector3(-6.7f, 1.6f, 0.8f));
            var rightHand = Hand("RightHand", new Vector3(-5.3f, 1.6f, 0.8f));

            var camera = new GameObject("Third person view").AddComponent<Camera>();
            camera.tag = "MainCamera";
            camera.fieldOfView = 60;
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane = 200;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.55f, 0.75f, 0.95f);
            camera.gameObject.AddComponent<AudioListener>();

            var light = new GameObject("Sun").AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.2f;
            light.transform.rotation = Quaternion.Euler(50, -30, 0);
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.45f, 0.48f, 0.55f);

            var panel = new GameObject("Grip HUD").AddComponent<PanelRenderer>();
            var panelSettings = AssetDatabase.LoadAssetAtPath<PanelSettings>(Root + "GripPanel.asset");
            panelSettings.themeStyleSheet =
                AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(Root + "GripTheme.tss");
            panelSettings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            panelSettings.referenceResolution = new Vector2Int(1280, 720);
            EditorUtility.SetDirty(panelSettings);
            panel.panelSettings = panelSettings;
            panel.visualTreeAsset = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(Root + "GripHud.uxml");

            var game = new GameObject("GripClimber").AddComponent<GripGame>();
            var sound = game.gameObject.AddComponent<AudioSource>();
            sound.playOnAwake = false;
            game.Configure(
                settings, camera, panel, sound, body, leftHand, rightHand,
                checkpoints, door, box.transform, switchZone.transform, goal.GetComponent<Collider>());
            game.gameObject.AddComponent<GripCapture>();
            game.ValidateConfiguration();

            PlayerSettings.productName = "Grip Climber";
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 720;
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            EditorSceneManager.SaveScene(scene, ScenePath);
            AssetDatabase.SaveAssets();
            Debug.Log("GRIP CLIMBER scene built: " + ScenePath);
        }

        private static GameObject Block(
            string name, Vector3 position, Vector3 scale, Color color)
        {
            var block = GameObject.CreatePrimitive(PrimitiveType.Cube);
            block.name = name;
            block.transform.position = position;
            block.transform.localScale = scale;
            block.GetComponent<MeshRenderer>().sharedMaterial = Material(color);
            return block;
        }

        private static Transform Marker(string name, Vector3 position)
        {
            var marker = new GameObject(name);
            marker.transform.position = position;
            return marker.transform;
        }

        private static Rigidbody Capsule(string name, Vector3 position, Color color)
        {
            var capsule = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            capsule.name = name;
            capsule.transform.position = position;
            capsule.GetComponent<MeshRenderer>().sharedMaterial = Material(color);
            return capsule.AddComponent<Rigidbody>();
        }

        private static Rigidbody Hand(string name, Vector3 position)
        {
            var hand = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            hand.name = name;
            hand.transform.position = position;
            hand.transform.localScale = Vector3.one * 0.35f;
            hand.GetComponent<MeshRenderer>().sharedMaterial = Material(
                new Color(0.95f, 0.80f, 0.65f));
            var rigidbody = hand.AddComponent<Rigidbody>();
            rigidbody.mass = 0.5f;
            return rigidbody;
        }

        private static Material Material(Color color) =>
            new(Shader.Find("Universal Render Pipeline/Lit")) { color = color };

        private static T Asset<T>(string path)
            where T : ScriptableObject
        {
            var asset = AssetDatabase.LoadAssetAtPath<T>(path);
            if (asset == null)
            {
                asset = ScriptableObject.CreateInstance<T>();
                AssetDatabase.CreateAsset(asset, path);
            }

            return asset;
        }
    }
}
