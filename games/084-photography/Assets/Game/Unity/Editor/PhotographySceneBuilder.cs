using Game.Core;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UIElements;

namespace Game.Unity.Editor
{
    public static class PhotographySceneBuilder
    {
        private const string Root = "Assets/Game/Unity/";
        private const string Stage = Root + "Reserve.prefab";
        public const string ScenePath = "Assets/Scenes/AlderReserve.unity";
        private const int Occluder = PhotographyGame.OccluderLayer;

        [MenuItem("Game/Rebuild Alder Reserve")]
        public static void Build()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var settings = Asset<PhotographySettings>("PhotographySettings.asset");
            settings.Validate();
            var panelSettings = Asset<PanelSettings>("ReservePanel.asset");
            panelSettings.themeStyleSheet = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(Root + "ReserveTheme.tss");
            panelSettings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            panelSettings.referenceResolution = new Vector2Int(1280, 720);
            EditorUtility.SetDirty(panelSettings);

            if (!AssetDatabase.LoadAssetAtPath<GameObject>(Stage))
            {
                CreateStage();
            }

            var stage = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(Stage));
            var subjects = new PhotoSubject[PhotoAlbum.SpeciesCount];
            for (var i = 0; i < subjects.Length; i++)
            {
                subjects[i] = stage.transform.Find($"Subject{i}").GetComponent<PhotoSubject>();
            }

            var camera = new GameObject("Survey Camera").AddComponent<Camera>();
            camera.tag = "MainCamera";
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.56f, 0.76f, 0.75f);
            camera.farClipPlane = 105;
            camera.nearClipPlane = 0.12f;
            camera.transform.SetPositionAndRotation(new Vector3(0, 2.6f, 0), Quaternion.Euler(5, 0, 0));
            camera.gameObject.AddComponent<AudioListener>();

            var light = new GameObject("Afternoon sun").AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.4f;
            light.color = new Color(1, 0.93f, 0.79f);
            light.shadows = LightShadows.Soft;
            light.transform.rotation = Quaternion.Euler(39, -30, 0);
            RenderSettings.fog = true;
            RenderSettings.fogColor = camera.backgroundColor;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogStartDistance = 26;
            RenderSettings.fogEndDistance = 87;
            RenderSettings.ambientLight = new Color(0.54f, 0.64f, 0.61f);

            var panel = new GameObject("Field HUD").AddComponent<PanelRenderer>();
            panel.panelSettings = panelSettings;
            panel.visualTreeAsset = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(Root + "ReserveHud.uxml");
            var game = new GameObject("Alder Reserve").AddComponent<PhotographyGame>();
            var audio = game.gameObject.AddComponent<AudioSource>();
            audio.playOnAwake = false;
            game.Configure(settings, camera, panel, subjects, audio, 1 << Occluder);
            game.gameObject.AddComponent<PhotographyCapture>();
            PlayerSettings.productName = "Alder Reserve";
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 720;
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            AssetDatabase.SaveAssets();
        }

        [MenuItem("Game/Regenerate Reserve Prefabs and Scene")]
        public static void Regenerate()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            CreateStage();
            Build();
        }

        private static void CreateStage()
        {
            var stage = new GameObject("Alder Reserve Course");
            var meadow = Paint("Meadow", 0.32f, 0.52f, 0.32f);
            var trail = Paint("Trail", 0.59f, 0.48f, 0.3f);
            var wetland = Paint("Water", 0.22f, 0.57f, 0.59f);
            var rock = Paint("Slate", 0.37f, 0.49f, 0.51f);
            var bark = Paint("Bark", 0.32f, 0.23f, 0.15f);
            var pine = Paint("Pine", 0.19f, 0.40f, 0.32f);
            var alder = Paint("Alder", 0.37f, 0.59f, 0.31f);
            var pale = Paint("Cream", 0.96f, 0.86f, 0.64f);
            var dark = Paint("Eyes", 0.15f, 0.18f, 0.15f);

            Shape(stage.transform, "Valley floor", PrimitiveType.Cube, new Vector3(0, -0.7f, 39), new Vector3(65, 1.4f, 117), meadow);
            Shape(stage.transform, "Survey track", PrimitiveType.Cube, new Vector3(0, 0.01f, 39), new Vector3(3.6f, 0.04f, 102), trail);
            Shape(stage.transform, "Wetland", PrimitiveType.Cube, new Vector3(-9.3f, 0.025f, 51), new Vector3(10, 0.03f, 16), wetland);
            for (var i = 0; i < 32; i++)
            {
                var side = i % 2 == 0 ? 1 : -1;
                var x = side * (10f + i % 5 * 2.1f);
                var z = i * 3.1f - 4;
                var height = 3.6f + i % 4 * 0.5f;
                Shape(stage.transform, "Alder trunk", PrimitiveType.Cylinder, new Vector3(x, height * 0.5f, z),
                    new Vector3(0.53f, height * 0.5f, 0.53f), bark);
                Shape(stage.transform, "Alder crown", PrimitiveType.Sphere, new Vector3(x, height, z),
                    new Vector3(3.7f, 3.8f, 3.2f), i % 3 == 0 ? alder : pine);
                Shape(stage.transform, "Ridge", PrimitiveType.Sphere, new Vector3(x * 2, -2, z + 12),
                    new Vector3(12, 12 + i % 4, 15), rock);
            }

            var coats = new[]
            {
                Paint("Rust", 0.81f, 0.34f, 0.15f), Paint("Moss", 0.65f, 0.68f, 0.4f),
                Paint("Indigo", 0.27f, 0.46f, 0.72f), Paint("Shell", 0.38f, 0.49f, 0.24f),
                Paint("Amber", 0.72f, 0.48f, 0.24f)
            };
            for (var id = 0; id < coats.Length; id++)
            {
                var side = id % 2 == 0 ? 1 : -1;
                var z = 14 + id * 13;
                var subject = CreateSubject(id, coats[id], pale, dark);
                subject.transform.SetParent(stage.transform, false);
                subject.transform.SetLocalPositionAndRotation(new Vector3(side * 5.6f, id == 2 ? 2.4f : 0.05f, z),
                    Quaternion.Euler(0, side > 0 ? -145 : 145, 0));
                Shape(stage.transform, "Shelter rock", PrimitiveType.Cube, new Vector3(side * 5.7f, 1.3f, z - 3.25f),
                    new Vector3(1.45f, 2.6f, 1.65f), rock).transform.localRotation = Quaternion.Euler(0, 16, 6);
                Shape(stage.transform, "Trail marker", PrimitiveType.Cube, new Vector3(side * 2.1f, 0.48f, z - 9.5f),
                    new Vector3(0.14f, 0.96f, 0.14f), bark);
                Shape(stage.transform, "Survey marker", PrimitiveType.Cube, new Vector3(side * 2.1f, 1f, z - 9.5f),
                    new Vector3(0.30f, 0.22f, 0.16f), coats[id]);
            }

            PrefabUtility.SaveAsPrefabAsset(stage, Stage);
            Object.DestroyImmediate(stage);
        }

        private static GameObject CreateSubject(int id, Material coat, Material pale, Material dark)
        {
            var animal = new GameObject($"Subject{id}");
            var root = animal.transform;
            var bodyHeight = new[] { 0.83f, 0.65f, 0.32f, 0.42f, 1.28f }[id];
            var bodyWidth = new[] { 0.83f, 0.76f, 0.58f, 1.12f, 0.97f }[id];
            var bodyDepth = new[] { 1.4f, 0.93f, 0.64f, 1.33f, 1.65f }[id];
            var bodyCenter = new Vector3(0, bodyHeight, 0);
            Shape(root, "Body", PrimitiveType.Sphere, bodyCenter, new Vector3(bodyWidth, bodyWidth * 0.82f, bodyDepth), coat);
            var headAnchor = bodyCenter + new Vector3(0, id == 3 ? 0.04f : 0.28f, bodyDepth * 0.54f);
            var pivot = Point(root, "Head pivot", headAnchor);
            var headSize = id == 4 ? 0.62f : 0.44f;
            Shape(pivot, "Head", PrimitiveType.Sphere, Vector3.zero, Vector3.one * headSize, coat);
            Shape(pivot, "Muzzle", PrimitiveType.Sphere, new Vector3(0, -0.06f, 0.23f),
                new Vector3(0.28f, 0.2f, 0.36f), pale);
            for (var side = -1; side <= 1; side += 2)
            {
                Shape(pivot, "Eye", PrimitiveType.Sphere, new Vector3(side * headSize * 0.34f, 0.05f, headSize * 0.32f),
                    Vector3.one * 0.085f, dark);
                Shape(pivot, "Ear or crest", PrimitiveType.Sphere, new Vector3(side * 0.14f, id == 1 ? 0.38f : 0.25f, -0.06f),
                    new Vector3(0.13f, id == 1 ? 0.48f : 0.23f, 0.12f), id == 4 ? pale : coat);
                if (id == 2)
                {
                    Shape(root, "Wing", PrimitiveType.Sphere, bodyCenter + Vector3.right * side * 0.4f,
                        new Vector3(0.7f, 0.14f, 0.38f), pale);
                    continue;
                }

                for (var end = -1; end <= 1; end += 2)
                {
                    Shape(root, "Foot", PrimitiveType.Sphere,
                        new Vector3(side * bodyWidth * 0.34f, bodyHeight * 0.35f, end * bodyDepth * 0.29f),
                        new Vector3(0.20f, bodyHeight * 0.80f, 0.24f), id == 3 ? pale : coat);
                }
            }

            var tail = bodyCenter + new Vector3(0, 0.02f, -bodyDepth * 0.56f);
            Shape(root, "Tail", PrimitiveType.Sphere, tail, new Vector3(0.22f, 0.23f, id == 0 ? 0.85f : 0.38f), pale);
            animal.AddComponent<PhotoSubject>().Configure(new[]
            {
                Point(pivot, "Head sample", Vector3.zero), Point(root, "Body sample", bodyCenter),
                Point(root, "Left sample", bodyCenter - Vector3.right * bodyWidth * 0.44f),
                Point(root, "Right sample", bodyCenter + Vector3.right * bodyWidth * 0.44f),
                Point(root, "Tail sample", tail)
            }, pivot);
            var path = Root + $"Subject{id}.prefab";
            var prefab = PrefabUtility.SaveAsPrefabAsset(animal, path);
            Object.DestroyImmediate(animal);
            return (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        }

        private static Transform Point(Transform parent, string name, Vector3 position)
        {
            var item = new GameObject(name).transform;
            item.SetParent(parent, false);
            item.localPosition = position;
            return item;
        }

        private static GameObject Shape(Transform parent, string name, PrimitiveType primitive,
            Vector3 position, Vector3 scale, Material material)
        {
            var item = GameObject.CreatePrimitive(primitive);
            item.name = name;
            item.transform.SetParent(parent, false);
            item.transform.localPosition = position;
            item.transform.localScale = scale;
            item.GetComponent<MeshRenderer>().sharedMaterial = material;
            item.layer = Occluder;
            Object.DestroyImmediate(item.GetComponent<Collider>());
            item.AddComponent<MeshCollider>().sharedMesh = item.GetComponent<MeshFilter>().sharedMesh;

            return item;
        }

        private static Material Paint(string name, float r, float g, float b)
        {
            var path = Root + name + ".mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!material)
            {
                material = new Material(Shader.Find("Universal Render Pipeline/Lit")) { color = new Color(r, g, b) };
                material.SetFloat("_Smoothness", 0.17f);
                AssetDatabase.CreateAsset(material, path);
            }

            return material;
        }

        private static T Asset<T>(string filename) where T : ScriptableObject
        {
            var path = Root + filename;
            var asset = AssetDatabase.LoadAssetAtPath<T>(path);
            if (!asset)
            {
                asset = ScriptableObject.CreateInstance<T>();
                AssetDatabase.CreateAsset(asset, path);
            }

            return asset;
        }
    }
}
