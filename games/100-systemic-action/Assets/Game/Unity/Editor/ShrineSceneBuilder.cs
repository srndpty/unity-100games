using System.Collections.Generic;
using Game.Core;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;
using System.Linq;
using Material = UnityEngine.Material;

namespace Game.Unity.Editor
{
    /// <summary>ELEMENT SHRINE のシーンを作る。祠の配置はここが正本。</summary>
    public static class ShrineSceneBuilder
    {
        private const string Root = "Assets/Game/Unity/";
        internal const string ScenePath = "Assets/Scenes/ElementShrine.unity";
        internal const string SettingsPath = Root + "ShrineSettings.asset";

        [MenuItem("Game/Build Element Shrine")]
        public static void Build()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var settings = Asset<ShrineSettings>(SettingsPath);
            settings.Validate();

            var stone = new Color(0.53f, 0.55f, 0.49f);
            Block("WestBank", new Vector3(-8f, -0.5f, 0), new Vector3(14, 1, 20), stone);
            Block("EastBank", new Vector3(10f, -0.5f, 0), new Vector3(10, 1, 20), stone);
            Block("AltarPlatform", new Vector3(12, -0.04f, 0), new Vector3(5.8f, 0.1f, 4),
                new Color(0.85f, 0.70f, 0.25f));

            var objects = new List<MaterialObject>
            {
                Material(Shrine.Bridge, "WoodBridge", new Vector3(2, -0.2f, 0),
                    new Vector3(6.1f, 0.4f, 2), new Color(0.60f, 0.42f, 0.25f), rigidbody: false),
                Material(Shrine.MetalBox, "MetalBox", new Vector3(-4, 0.6f, 3),
                    Vector3.one * 1.2f, new Color(0.65f, 0.68f, 0.72f), rigidbody: true),
                Material(Shrine.Contact, "Contact", new Vector3(6, 0.6f, 3),
                    Vector3.one, new Color(0.85f, 0.75f, 0.30f), rigidbody: false),
                Material(Shrine.Channel, "WaterChannel", new Vector3(2, -1.45f, -4),
                    new Vector3(6, 0.2f, 3), new Color(0.25f, 0.50f, 0.90f), rigidbody: false),
                Material(Shrine.Plank, "WoodPlank", new Vector3(2, -1.1f, -4),
                    new Vector3(6.1f, 0.3f, 1.5f), new Color(0.70f, 0.52f, 0.32f), rigidbody: false),
                Material(Shrine.Torch, "Torch", new Vector3(-2, 1f, -2),
                    new Vector3(0.4f, 2f, 0.4f), new Color(0.55f, 0.35f, 0.20f), rigidbody: false),
                Material(Shrine.Reflector, "Reflector", new Vector3(8, 1f, -3),
                    Vector3.one, new Color(0.75f, 0.78f, 0.82f), rigidbody: false),
                Material(Shrine.AltarDoor, "AltarDoor", new Vector3(9, 1.5f, 0),
                    new Vector3(0.5f, 3f, 4.5f), new Color(0.35f, 0.49f, 0.46f), rigidbody: false),
            };
            objects[Shrine.Channel].GetComponent<Collider>().isTrigger = true;
            var inlet = Block("ChannelInlet", new Vector3(-2.5f, 0.13f, -4f),
                new Vector3(1.8f, 0.24f, 2.1f), new Color(0.16f, 0.65f, 0.73f));
            inlet.transform.SetParent(objects[Shrine.Channel].transform, true);
            inlet.GetComponent<Collider>().isTrigger = true;
            DressMechanisms(objects, inlet.transform, stone);
            DressShrine(stone);

            var playerObject = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            playerObject.name = "Player";
            playerObject.layer = 2;
            playerObject.transform.position = new Vector3(-8, 1f, 0);
            Object.DestroyImmediate(playerObject.GetComponent<MeshRenderer>());
            Object.DestroyImmediate(playerObject.GetComponent<MeshFilter>());
            var character = PlaceCharacter(playerObject.transform);
            var player = playerObject.AddComponent<Rigidbody>();
            player.mass = 3f;
            player.constraints = RigidbodyConstraints.FreezeRotationX |
                RigidbodyConstraints.FreezeRotationZ;

            var camera = new GameObject("Third person view").AddComponent<Camera>();
            camera.tag = "MainCamera";
            camera.fieldOfView = 60;
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane = 200;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.66f, 0.82f, 0.88f);
            camera.gameObject.AddComponent<AudioListener>();

            var light = new GameObject("Sun").AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.2f;
            light.transform.rotation = Quaternion.Euler(50, -30, 0);
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.45f, 0.48f, 0.55f);

            var panel = new GameObject("Shrine HUD").AddComponent<PanelRenderer>();
            var panelSettings = AssetDatabase.LoadAssetAtPath<PanelSettings>(Root + "ShrinePanel.asset");
            panelSettings.themeStyleSheet =
                AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(Root + "ShrineTheme.tss");
            panelSettings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            panelSettings.referenceResolution = new Vector2Int(1280, 720);
            EditorUtility.SetDirty(panelSettings);
            panel.panelSettings = panelSettings;
            panel.visualTreeAsset = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(Root + "ShrineHud.uxml");

            var game = new GameObject("ElementShrine").AddComponent<ShrineGame>();
            var sound = game.gameObject.AddComponent<AudioSource>();
            sound.playOnAwake = false;
            game.Configure(settings, camera, panel, sound, player, character, objects.ToArray());
            game.gameObject.AddComponent<ShrineCapture>();
            game.ValidateConfiguration();

            PlayerSettings.productName = "Element Shrine";
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 720;
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            EditorSceneManager.SaveScene(scene, ScenePath);
            AssetDatabase.SaveAssets();
            Debug.Log("ELEMENT SHRINE scene built: " + ScenePath);
        }

        private static void DressMechanisms(List<MaterialObject> objects, Transform inlet, Color stone)
        {
            var trim = Material(new Color(0.27f, 0.43f, 0.38f));
            var brass = Material(new Color(0.76f, 0.55f, 0.22f));
            var limestone = Material(new Color(0.73f, 0.71f, 0.58f));
            foreach (var side in new[] { -1f, 1f })
            {
                Block("扉の脇壁", new Vector3(9.02f, 1.35f, side * 6.15f),
                    new Vector3(0.65f, 2.7f, 7.8f), stone);
                Decor("脇壁の笠石", new Vector3(9.02f, 2.76f, side * 6.15f),
                    new Vector3(0.81f, 0.19f, 7.8f), limestone);
                Decor("門の柱", new Vector3(8.94f, 1.63f, side * 2.3f),
                    new Vector3(1.01f, 3.25f, 0.42f), limestone);
                foreach (var offset in new[] { 3.2f, 4.8f, 6.4f, 8f, 9.6f })
                {
                    Decor("壁の控え柱", new Vector3(8.61f, 1.18f, side * offset),
                        new Vector3(0.18f, 2.35f, 0.2f), trim);
                }
                Decor("水盤の縁", inlet.position + new Vector3(side * 0.92f, 0.14f, 0),
                    new Vector3(0.12f, 0.18f, 2.22f), limestone);
                Decor("水盤の縁", inlet.position + new Vector3(0, 0.14f, side * 1.08f),
                    new Vector3(1.84f, 0.18f, 0.12f), limestone);
            }
            Decor("門のまぐさ", new Vector3(8.95f, 3.36f, 0), new Vector3(1.03f, 0.32f, 5.05f), limestone);
            var door = objects[Shrine.AltarDoor].transform;
            foreach (var offset in new[] { -1.75f, -0.88f, 0, 0.88f, 1.75f })
            {
                Decor("扉の縦桟", door.position + new Vector3(-0.28f, 0, offset),
                    new Vector3(0.09f, 2.7f, 0.12f), brass).transform.SetParent(door, true);
            }
            Decor("扉の紋", door.position + new Vector3(-0.34f, 0, 0),
                new Vector3(0.08f, 0.65f, 0.65f), brass).transform.SetParent(door, true);
            var box = objects[Shrine.MetalBox].transform;
            foreach (var y in new[] { -0.4f, 0.4f })
            {
                Decor("金属箱の補強", box.position + Vector3.up * y,
                    new Vector3(1.23f, 0.16f, 1.23f), trim).transform.SetParent(box, true);
            }
        }

        private static ShrineCharacter PlaceCharacter(Transform parent)
        {
            const string art = Root + "UnityChanArt/";
            var model = (GameObject)PrefabUtility.InstantiatePrefab(
                AssetDatabase.LoadAssetAtPath<GameObject>("Assets/UnityChan/Models/unitychan.fbx"));
            model.transform.SetParent(parent, false);
            model.transform.localPosition = Vector3.down;
            foreach (var renderer in model.GetComponentsInChildren<Renderer>(true))
            {
                renderer.sharedMaterials = renderer.sharedMaterials.Select(material =>
                    AssetDatabase.LoadAssetAtPath<Material>(art + material.name + ".mat") ??
                    throw new System.InvalidOperationException($"ユニティちゃんの素材がありません: {material.name}"))
                    .ToArray();
            }
            var animator = model.GetComponent<Animator>();
            animator.runtimeAnimatorController = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(
                art + "WindTerraceRunner.controller");
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            return model.AddComponent<ShrineCharacter>();
        }

        private static void DressShrine(Color stone)
        {
            var tiles = Material(new Color(0.68f, 0.67f, 0.56f));
            var trim = Material(new Color(0.22f, 0.43f, 0.41f));
            var gold = Material(new Color(0.98f, 0.74f, 0.26f));
            var pillars = Material(stone);
            var cliff = Material(new Color(0.31f, 0.42f, 0.41f));
            var moss = Material(new Color(0.33f, 0.48f, 0.32f));
            foreach (var x in new[] { -12f, -7f, -2f, 6f, 11f, 14f })
            {
                foreach (var z in new[] { -7f, 7f })
                {
                    Decor("石柱", new Vector3(x, 1.4f, z), new Vector3(0.8f, 2.8f, 0.8f), pillars);
                    Decor("柱頭", new Vector3(x, 2.85f, z), new Vector3(1.05f, 0.26f, 1.05f), trim);
                    Decor("柱脚", new Vector3(x, 0.15f, z), new Vector3(1.04f, 0.3f, 1.04f), tiles);
                }
            }
            foreach (var x in new[] { -12f, -10f, -8f, -6f, -4f, -2f, 6f, 8f, 10f, 12f, 14f })
            {
                foreach (var z in new[] { -4f, -2f, 0f, 2f, 4f })
                {
                    Decor("石畳", new Vector3(x, 0.011f, z), new Vector3(1.93f, 0.02f, 1.93f), tiles);
                }
                Decor("道標", new Vector3(x, 0.025f, 0), new Vector3(1.4f, 0.02f, 0.18f), gold);
                Decor("水路の道標", new Vector3(x, 0.026f, -4), new Vector3(1.4f, 0.02f, 0.18f), trim);
            }
            Decor("祭壇の紋章", new Vector3(12.8f, 0.045f, 0), new Vector3(2.5f, 0.03f, 2.5f), gold)
                .transform.rotation = Quaternion.Euler(0, 45, 0);
            foreach (var z in new[] { -2.35f, 2.35f })
            {
                Decor("祭壇の灯標", new Vector3(12.3f, 1.1f, z), new Vector3(0.48f, 2.2f, 0.48f), trim);
                Decor("灯標の結晶", new Vector3(12.3f, 2.45f, z), Vector3.one * 0.45f, gold)
                    .transform.rotation = Quaternion.Euler(28f, 45f, 24f);
            }
            Decor("祭壇の梁", new Vector3(12.3f, 2.9f, 0f), new Vector3(0.55f, 0.4f, 5.4f), pillars);
            Decor("祭壇の梁飾り", new Vector3(12.3f, 3.17f, 0f), new Vector3(0.75f, 0.15f, 5.5f), trim);
            foreach (var side in new[] { -1f, 1f })
            {
                for (var i = 0; i < 8; i++)
                {
                    var x = -18f + i * 5f;
                    var z = side * (12f + Mathf.Sin(i * 1.7f) * 1.6f);
                    var height = 4f + (Mathf.Sin((i + side) * 1.56f) + 1f) * 2f;
                    var rock = Decor("谷の岩棚", new Vector3(x, -(height * 0.52f) - 1f, z),
                        new Vector3(4.4f, height, 3.8f), cliff);
                    rock.transform.rotation = Quaternion.Euler(4f * i, 13f * i, side * 9f);
                    Decor("岩棚の苔", new Vector3(x, -1.05f, z), new Vector3(3.3f, 0.26f, 3f), moss)
                        .transform.rotation = Quaternion.Euler(0, i * 13f, 0);
                }
            }
        }

        private static GameObject Decor(string name, Vector3 position, Vector3 scale, Material material)
        {
            var block = GameObject.CreatePrimitive(PrimitiveType.Cube);
            block.name = name;
            block.transform.SetPositionAndRotation(position, Quaternion.identity);
            block.transform.localScale = scale;
            block.GetComponent<MeshRenderer>().sharedMaterial = material;
            Object.DestroyImmediate(block.GetComponent<Collider>());
            return block;
        }

        private static MaterialObject Material(
            int entityId, string name, Vector3 position, Vector3 scale,
            Color color, bool rigidbody)
        {
            var block = Block(name, position, scale, color);
            if (rigidbody)
            {
                block.AddComponent<Rigidbody>().mass = 2f;
            }

            var materialObject = block.AddComponent<MaterialObject>();
            materialObject.Configure(entityId);
            return materialObject;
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
