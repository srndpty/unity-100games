using System.Collections.Generic;
using Game.Core;
using Game.Unity.Evidence;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;

namespace Game.Unity.Editor
{
    /// <summary>RoomCatalog から区画の Prefab とシーンを作る。部品の位置と大きさは RoomLayout の同じ関数で決める。</summary>
    public static class PerspectiveSceneBuilder
    {
        private const string Root = "Assets/Game/Unity/";
        private const string Rooms = Root + "Rooms";
        internal const string ScenePath = "Assets/Scenes/ScaleAtelier.unity";
        internal const string SettingsPath = Root + "PerspectiveSettings.asset";

        [MenuItem("Game/Build Scale Atelier")]
        public static void Build() => BuildScene(false);

        [MenuItem("Game/Regenerate Scale Atelier Rooms and Scene")]
        public static void Regenerate() => BuildScene(true);

        internal static string RoomPath(int index) => $"{Rooms}/Room-{index + 1:00}.prefab";

        private static void BuildScene(bool regenerate)
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            if (!AssetDatabase.IsValidFolder(Rooms))
            {
                AssetDatabase.CreateFolder(Root.TrimEnd('/'), "Rooms");
            }

            var settings = Asset<PerspectiveSettings>(SettingsPath);
            settings.Validate();
            var palette = new Palette();
            var views = new RoomView[RoomCatalog.Count];
            for (var i = 0; i < views.Length; i++)
            {
                var path = RoomPath(i);
                var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (!asset || regenerate || asset.GetComponent<RoomView>().Mismatch(RoomCatalog.Rooms[i]) != null)
                {
                    var built = Construct(i, RoomCatalog.Rooms[i], palette);
                    asset = PrefabUtility.SaveAsPrefabAsset(built.gameObject, path);
                    Object.DestroyImmediate(built.gameObject);
                }

                var instance = (GameObject)PrefabUtility.InstantiatePrefab(asset);
                instance.transform.SetPositionAndRotation(RoomLayout.Origin(i), Quaternion.identity);
                instance.SetActive(i == 0);
                views[i] = instance.GetComponent<RoomView>();
            }

            var first = RoomCatalog.Rooms[0];
            var camera = new GameObject("First person view").AddComponent<Camera>();
            camera.tag = "MainCamera";
            camera.fieldOfView = settings.FieldOfView;
            camera.nearClipPlane = 0.03f;
            camera.farClipPlane = 200;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.60f, 0.66f, 0.72f);
            var eye = first.Start + new Vec3i(0, settings.Rules.EyeHeight, 0);
            camera.transform.SetPositionAndRotation(RoomLayout.Point(eye), RoomLayout.View(first.StartYaw, 0));
            camera.gameObject.AddComponent<AudioListener>();

            var sun = new GameObject("Skylight").AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.intensity = 1.25f;
            sun.color = new Color(1, 0.95f, 0.86f);
            sun.shadows = LightShadows.Soft;
            sun.transform.rotation = Quaternion.Euler(58, -28, 0);
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.55f, 0.52f, 0.5f);

            var panel = new GameObject("Scale Atelier HUD").AddComponent<PanelRenderer>();
            var panelSettings = Asset<PanelSettings>(Root + "PerspectivePanel.asset");
            panelSettings.themeStyleSheet = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(Root + "PerspectiveTheme.tss");
            panelSettings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            panelSettings.referenceResolution = new Vector2Int(1280, 720);
            EditorUtility.SetDirty(panelSettings);
            panel.panelSettings = panelSettings;
            panel.visualTreeAsset = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(Root + "PerspectiveHud.uxml");

            var game = new GameObject("Scale Atelier").AddComponent<PerspectiveGame>();
            var sound = game.gameObject.AddComponent<AudioSource>();
            sound.playOnAwake = false;
            game.Configure(settings, views, camera, panel, sound, palette.Box, palette.Held, palette.Blocked);
            game.gameObject.AddComponent<PerspectiveCapture>();
            game.ValidateConfiguration();

            PlayerSettings.productName = "Scale Atelier";
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 720;
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            AssetDatabase.DeleteAsset("Assets/Scenes/SampleScene.unity");
            AssetDatabase.SaveAssets();
        }

        private static RoomView Construct(int index, RoomDefinition definition, Palette palette)
        {
            var view = new GameObject($"Room {index + 1:00} {definition.Id}").AddComponent<RoomView>();
            var root = view.transform;
            var solids = new List<Transform>();
            for (var i = 0; i < definition.Solids.Count; i++)
            {
                var solid = definition.Solids[i];
                var flat = solid.Size.Y < Vec3i.Meter;
                solids.Add(Cuboid(root, flat ? $"Floor {i}" : $"Wall {i}", solid, flat ? palette.Floor : palette.Wall));
            }

            var boxes = new List<Transform>();
            for (var i = 0; i < definition.Boxes.Count; i++)
            {
                var box = Cuboid(root, $"Box {(char)('A' + i)}", definition.Boxes[i].Box, palette.Box);
                Band(box, palette.Band, new Vector3(1.012f, 0.09f, 1.012f));
                Band(box, palette.Band, new Vector3(0.09f, 1.012f, 1.012f));
                boxes.Add(box);
            }

            var plates = new List<Transform>();
            for (var i = 0; i < definition.Plates.Count; i++)
            {
                var (center, size) = RoomLayout.Plate(definition.Plates[i]);
                var plate = Primitive(root, $"Plate {i}", palette.Plate);
                plate.localPosition = center;
                plate.localScale = size;
                plates.Add(plate);
            }

            var doors = new List<Transform>();
            for (var i = 0; i < definition.Doors.Count; i++)
            {
                var door = Cuboid(root, $"Door {i}", definition.Doors[i].Box, palette.Door);
                Band(door, palette.Plate, new Vector3(1.01f, 0.06f, 1.04f));
                doors.Add(door);
            }

            var exit = new GameObject("Exit").transform;
            exit.SetParent(root, false);
            RoomLayout.Place(exit, definition.Exit);
            ExitMarker(exit, RoomLayout.Size(definition.Exit), palette.Exit);
            view.Configure(definition.Id, solids.ToArray(), boxes.ToArray(), plates.ToArray(), doors.ToArray(), exit);
            return view;
        }

        /// <summary>出口：床の印と四隅の柱。親は出口の箱に合わせて伸ばしてあるので、子の大きさは親の大きさで割る。</summary>
        private static void ExitMarker(Transform exit, Vector3 size, Material paint)
        {
            const float post = 0.1f;
            const float floor = 0.02f;
            var mark = Primitive(exit, "Exit floor", paint);
            mark.localScale = new Vector3(1, floor / size.y, 1);
            mark.localPosition = new Vector3(0, -0.5f + (floor / 2 / size.y) + (0.004f / size.y), 0);
            for (var corner = 0; corner < 4; corner++)
            {
                var x = (corner & 1) == 0 ? -1 : 1;
                var z = (corner & 2) == 0 ? -1 : 1;
                var pole = Primitive(exit, "Exit post", paint);
                pole.localScale = new Vector3(post / size.x, 1, post / size.z);
                pole.localPosition = new Vector3(x * (0.5f - (post / 2 / size.x)), 0, z * (0.5f - (post / 2 / size.z)));
            }
        }

        private static void Band(Transform parent, Material paint, Vector3 scale)
        {
            var band = Primitive(parent, "Band", paint);
            band.localScale = scale;
        }

        private static Transform Cuboid(Transform root, string name, Box3i box, Material paint)
        {
            var shape = Primitive(root, name, paint);
            RoomLayout.Place(shape, box);
            return shape;
        }

        private static Transform Primitive(Transform parent, string name, Material paint)
        {
            var shape = GameObject.CreatePrimitive(PrimitiveType.Cube);
            shape.name = name;
            Object.DestroyImmediate(shape.GetComponent<Collider>());
            shape.transform.SetParent(parent, false);
            shape.GetComponent<MeshRenderer>().sharedMaterial = paint;
            return shape.transform;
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
            public Material Floor { get; } = Paint("Floor", new Color(0.62f, 0.56f, 0.50f));
            public Material Wall { get; } = Paint("Plaster", new Color(0.86f, 0.83f, 0.78f));
            public Material Box { get; } = Paint("Box", new Color(0.86f, 0.46f, 0.24f));
            public Material Band { get; } = Paint("Band", new Color(0.30f, 0.20f, 0.15f));
            public Material Held { get; } = Paint("Held", new Color(0.98f, 0.70f, 0.36f), new Color(0.30f, 0.17f, 0.05f));
            public Material Blocked { get; } = Paint("Blocked", new Color(0.92f, 0.28f, 0.24f), new Color(0.35f, 0.05f, 0.04f));
            public Material Plate { get; } = Paint("Plate", new Color(0.30f, 0.72f, 0.60f), new Color(0.05f, 0.20f, 0.16f));
            public Material Door { get; } = Paint("Door", new Color(0.24f, 0.30f, 0.38f));
            public Material Exit { get; } = Paint("Exit", new Color(0.50f, 0.95f, 0.58f), new Color(0.20f, 0.55f, 0.24f));

            private static Material Paint(string name, Color color, Color? emission = null)
            {
                var path = $"{Rooms}/{name}.mat";
                var material = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (!material)
                {
                    material = new Material(Shader.Find("Universal Render Pipeline/Lit")) { color = color };
                    material.SetFloat("_Smoothness", 0.18f);
                    if (emission.HasValue)
                    {
                        material.EnableKeyword("_EMISSION");
                        material.SetColor("_EmissionColor", emission.Value);
                        material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
                    }

                    AssetDatabase.CreateAsset(material, path);
                }

                return material;
            }
        }
    }
}
