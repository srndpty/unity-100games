using Game.Unity.Evidence;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;

namespace Game.Unity.Editor
{
    public static class PortalSceneBuilder
    {
        private const string Root = "Assets/Game/Unity/";
        private const string Stages = Root + "Chambers";
        internal const string ScenePath = "Assets/Scenes/GateRelay.unity";
        private const int Solid = 8;
        private const int Box = 9;

        [MenuItem("Game/Build Gate Relay")]
        public static void Build() => BuildScene(false);

        [MenuItem("Game/Regenerate Gate Relay Chambers and Scene")]
        public static void Regenerate() => BuildScene(true);

        private static void BuildScene(bool regenerate)
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            if (!AssetDatabase.IsValidFolder(Stages))
            {
                AssetDatabase.CreateFolder(Root.TrimEnd('/'), "Chambers");
            }

            var settings = Asset<PortalSettings>(Root + "PortalSettings.asset");
            settings.Validate();
            var palette = new Palette();
            var rooms = new PortalRoom[5];
            for (var i = 0; i < rooms.Length; i++)
            {
                var path = $"{Stages}/Chamber-{i + 1:00}.prefab";
                var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (!asset || regenerate)
                {
                    var room = Construct(i, palette);
                    asset = PrefabUtility.SaveAsPrefabAsset(room.gameObject, path);
                    Object.DestroyImmediate(room.gameObject);
                }

                var instance = (GameObject)PrefabUtility.InstantiatePrefab(asset);
                instance.transform.position = new Vector3(i * 170, 0, 0);
                instance.SetActive(i == 0);
                rooms[i] = instance.GetComponent<PortalRoom>();
            }

            var camera = new GameObject("First person view").AddComponent<Camera>();
            camera.tag = "MainCamera";
            camera.fieldOfView = 67;
            camera.nearClipPlane = 0.045f;
            camera.farClipPlane = 94;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.045f, 0.074f, 0.10f);
            camera.transform.SetPositionAndRotation(rooms[0].Spawn.position + Vector3.up * 0.6f, rooms[0].Spawn.rotation);
            camera.gameObject.AddComponent<AudioListener>();

            var key = new GameObject("Overhead light").AddComponent<Light>();
            key.type = LightType.Directional;
            key.intensity = 1.4f;
            key.color = new Color(0.81f, 0.9f, 1);
            key.shadows = LightShadows.Soft;
            key.transform.rotation = Quaternion.Euler(50, -31, 0);
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.51f, 0.58f, 0.65f);

            var panel = new GameObject("Gate Relay HUD").AddComponent<PanelRenderer>();
            var panelSettings = Asset<PanelSettings>(Root + "PortalPanel.asset");
            panelSettings.themeStyleSheet = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(Root + "PortalTheme.tss");
            panelSettings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            panelSettings.referenceResolution = new Vector2Int(1280, 720);
            EditorUtility.SetDirty(panelSettings);
            panel.panelSettings = panelSettings;
            panel.visualTreeAsset = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(Root + "PortalHud.uxml");

            var game = new GameObject("Gate Relay").AddComponent<PortalGame>();
            var sound = game.gameObject.AddComponent<AudioSource>();
            sound.playOnAwake = false;
            game.Configure(settings, rooms, camera, panel,
                AssetDatabase.LoadAssetAtPath<Shader>(Root + "PortalWindow.shader"), sound);
            game.gameObject.AddComponent<PortalCapture>();
            game.ValidateConfiguration();

            PlayerSettings.productName = "Gate Relay";
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 720;
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            AssetDatabase.DeleteAsset("Assets/Scenes/SampleScene.unity");
            AssetDatabase.SaveAssets();
        }

        private static PortalRoom Construct(int index, Palette palette)
        {
            var room = new GameObject($"Chamber {index + 1:00}").AddComponent<PortalRoom>();
            var root = room.transform;
            var launch = index == 2 || index == 4;
            var relay = index == 3;
            var withBox = index == 1 || index == 4;
            var name = new[] { "Crossing", "Cargo", "Momentum", "Relay", "Dispatch" }[index];
            var hint = new[]
            {
                "背後と対岸の白い面をつなぐ",
                "箱を運び、緑の受け皿に置く",
                "床と壁をつなぎ、縁を越えたらWを離す",
                "中継足場から青を対岸へ撃ち直す",
                "箱を先に床へ落とし、自分も続く"
            }[index];
            var spawn = new GameObject("Player spawn").transform;
            spawn.SetParent(root);
            spawn.localPosition = launch ? new Vector3(0, 9.288f, 0) : new Vector3(0, 0.788f, 2);
            Transform crate = null;
            Transform gate = null;
            BoxCollider pad = null;
            Vector3 goal;
            if (launch)
            {
                Deck(root, palette, "Drop balcony", 0, 8.5f, 0, 7, 6.7f);
                Face(root, palette, "Floor receiver", new Vector3(0, 0, 5.9f), Vector3.up, Vector3.forward, 5.2f, 5.4f);
                Face(root, palette, "Launch wall", new Vector3(-4.4f, 8.7f, 5.9f), Vector3.right, Vector3.up, 7, 4.8f);
                Deck(root, palette, "Arrival runway", 17.7f, 0, 5.9f, 14, 5.4f);
                goal = new Vector3(22.2f, 0, 5.9f);
                if (withBox)
                {
                    crate = CreateCrate(root, palette, new Vector3(-1, 8.77f, 2.8f));
                    pad = Pad(root, palette, new Vector3(18.0f, 0, 5.9f));
                    gate = Gate(root, palette, new Vector3(20.4f, 0, 5.9f), true);
                }
            }
            else
            {
                Deck(root, palette, "Departure deck", 0, 0, 1.5f, 9, 9);
                Face(root, palette, "Departure wall", new Vector3(0, 1.3f, -3), Vector3.forward, Vector3.up, 7.4f, 2.6f, true);
                if (relay)
                {
                    Deck(root, palette, "Relay island", 0, 0, 16, 8.6f, 4);
                    Face(root, palette, "Relay wall", new Vector3(-1, 1.3f, 18), Vector3.back, Vector3.up, 4, 2.6f, true);
                    Deck(root, palette, "Terminal deck", 6, 0, 49, 8, 8);
                    Face(root, palette, "Terminal wall", new Vector3(6, 1.3f, 53), Vector3.back, Vector3.up, 6, 2.6f, true);
                    goal = new Vector3(6, 0, 47);
                }
                else
                {
                    Deck(root, palette, "Arrival deck", 0, 0, 18, 9, 8);
                    Face(root, palette, "Arrival wall", new Vector3(0, 1.3f, 22), Vector3.back, Vector3.up, 7.4f, 2.6f, true);
                    goal = new Vector3(0, 0, 15);
                }

                if (withBox)
                {
                    crate = CreateCrate(root, palette, new Vector3(1, 0.27f, 0.5f));
                    pad = Pad(root, palette, new Vector3(0, 0, 18.6f));
                    gate = Gate(root, palette, new Vector3(0, 0, 16.7f), false);
                }
            }

            var finish = Cuboid(root, "Exit sensor", goal + Vector3.up, new Vector3(1.65f, 2, 1.65f), palette.Green, -1);
            var sensor = finish.GetComponent<BoxCollider>();
            sensor.isTrigger = true;
            finish.GetComponent<MeshRenderer>().enabled = false;
            ExitFrame(root, palette, goal, launch);
            var bottom = Cuboid(root, "Void basin", new Vector3(2, -7, relay ? 24 : 8),
                new Vector3(43, 0.4f, relay ? 69 : 39), palette.Void, -1);
            Object.DestroyImmediate(bottom.GetComponent<Collider>());
            room.Configure(name, hint, spawn, sensor, crate, gate, pad, -5.8f);
            return room;
        }

        private static void Deck(Transform root, Palette p, string name, float x, float y, float z, float width, float length)
        {
            Cuboid(root, name, new Vector3(x, y - 0.38f, z), new Vector3(width, 0.76f, length), p.Floor, Solid);
            for (var side = -1; side <= 1; side += 2)
            {
                Detail(root, "Guide light", new Vector3(x + side * (width / 2 - 0.14f), y + 0.012f, z),
                    new Vector3(0.12f, 0.025f, length - 0.35f), p.Green);
                for (var unit = -1; unit <= 1; unit++)
                {
                    Detail(root, "Deck plates", new Vector3(x + side * width * 0.31f, y + 0.005f, z + unit * length / 3),
                        new Vector3(width * 0.22f, 0.014f, length * 0.26f), p.Slate);
                }
            }
        }

        private static void Face(Transform root, Palette p, string name, Vector3 center, Vector3 normal,
            Vector3 up, float width, float height, bool floorAligned = false)
        {
            var backing = Cuboid(root, name, center - normal * 0.18f, new Vector3(width, height, 0.36f), p.White, Solid);
            backing.transform.rotation = Quaternion.LookRotation(normal, up);
            var surface = backing.AddComponent<PortalSurface>();
            surface.Configure(center, normal, up, new Vector2(width / 2, height / 2), floorAligned);
            var right = Vector3.Cross(up, normal);
            for (var side = -1; side <= 1; side += 2)
            {
                var stripe = Detail(root, "Receiver edge", center + right * side * (width / 2 - 0.04f) + normal * 0.007f,
                    new Vector3(0.07f, height, 0.013f), p.Slate);
                stripe.transform.rotation = backing.transform.rotation;
            }
        }

        private static Transform CreateCrate(Transform root, Palette p, Vector3 center)
        {
            var body = Cuboid(root, "Cargo cube", center, Vector3.one * 0.52f, p.Crate, Box);
            var mark = Detail(root, "Cargo band", center, new Vector3(0.526f, 0.12f, 0.526f), p.Green);
            mark.transform.SetParent(body.transform, true);
            return body.transform;
        }

        private static BoxCollider Pad(Transform root, Palette p, Vector3 center)
        {
            Detail(root, "Pressure pad", center + Vector3.up * 0.025f, new Vector3(1.9f, 0.05f, 1.9f), p.Green);
            var pad = Cuboid(root, "Cargo pad sensor", center + Vector3.up * 0.33f, new Vector3(1.85f, 0.72f, 1.85f),
                p.Green, -1);
            pad.GetComponent<MeshRenderer>().enabled = false;
            var sensor = pad.GetComponent<BoxCollider>();
            sensor.isTrigger = true;
            return sensor;
        }

        private static Transform Gate(Transform root, Palette p, Vector3 center, bool acrossX)
        {
            var gate = Cuboid(root, "Cargo interlock", center + Vector3.up * 0.55f,
                acrossX ? new Vector3(0.4f, 1.1f, 5.4f) : new Vector3(9, 1.1f, 0.4f), p.Slate, Solid);
            var band = Detail(root, "Interlock warning", center + Vector3.up * 0.84f,
                acrossX ? new Vector3(0.43f, 0.30f, 5.4f) : new Vector3(9, 0.30f, 0.43f), p.Crate);
            band.transform.SetParent(gate.transform, true);
            return gate.transform;
        }

        private static void ExitFrame(Transform root, Palette p, Vector3 center, bool acrossX)
        {
            var edge = acrossX ? Vector3.forward : Vector3.right;
            for (var side = -1; side <= 1; side += 2)
            {
                Detail(root, "Exit stanchion", center + edge * side * 1.03f + Vector3.up * 1.18f,
                    new Vector3(0.16f, 2.36f, 0.16f), p.Green);
            }

            Detail(root, "Exit lintel", center + Vector3.up * 2.39f,
                acrossX ? new Vector3(0.16f, 0.16f, 2.21f) : new Vector3(2.21f, 0.16f, 0.16f), p.Green);
            Detail(root, "Exit threshold", center + Vector3.up * 0.016f,
                acrossX ? new Vector3(0.24f, 0.03f, 2.21f) : new Vector3(2.21f, 0.03f, 0.24f), p.Green);
        }

        private static GameObject Detail(Transform root, string name, Vector3 center, Vector3 size, Material paint)
        {
            var shape = Cuboid(root, name, center, size, paint, -1);
            Object.DestroyImmediate(shape.GetComponent<Collider>());
            return shape;
        }

        private static GameObject Cuboid(Transform root, string name, Vector3 center, Vector3 size, Material paint, int layer)
        {
            var shape = GameObject.CreatePrimitive(PrimitiveType.Cube);
            shape.name = name;
            shape.transform.SetParent(root);
            shape.transform.SetPositionAndRotation(center, Quaternion.identity);
            shape.transform.localScale = size;
            shape.GetComponent<MeshRenderer>().sharedMaterial = paint;
            shape.layer = layer >= 0 ? layer : 0;
            return shape;
        }

        private static T Asset<T>(string path) where T : ScriptableObject
        {
            var asset = AssetDatabase.LoadAssetAtPath<T>(path);
            if (!asset)
            {
                asset = ScriptableObject.CreateInstance<T>();
                AssetDatabase.CreateAsset(asset, path);
            }

            return asset;
        }

        private sealed class Palette
        {
            public Material Floor { get; } = Paint("Deck", new Color(0.26f, 0.33f, 0.38f));
            public Material Slate { get; } = Paint("Graphite", new Color(0.11f, 0.18f, 0.23f));
            public Material White { get; } = Paint("Receiver", new Color(0.81f, 0.86f, 0.84f));
            public Material Green { get; } = Paint("Signal", new Color(0.31f, 0.88f, 0.72f));
            public Material Crate { get; } = Paint("Cargo", new Color(0.89f, 0.57f, 0.21f));
            public Material Void { get; } = Paint("Basin", new Color(0.065f, 0.093f, 0.13f));

            private static Material Paint(string name, Color color)
            {
                var path = $"{Stages}/{name}.mat";
                var material = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (!material)
                {
                    material = new Material(Shader.Find("Universal Render Pipeline/Lit")) { color = color };
                    material.SetFloat("_Smoothness", 0.22f);
                    AssetDatabase.CreateAsset(material, path);
                }

                return material;
            }
        }
    }
}
