using System;
using System.Collections.Generic;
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
    /// 宵闇館の素材・Stage Prefab・UI 設定・設定アセット・シーンを作り、検証する。
    /// Stage Prefab は Core の洋館（<see cref="Mansion.Manor"/>）から作る。壁は地図から作った Mesh のアセット、
    /// 扉・品・敵はマスの中心に置き、名前に種類を入れて照合する（<see cref="YoiyamiStage.Mismatch"/>）。
    /// 既にある Prefab・素材・設定アセットは、洋館と一致する限り上書きしない（手で調整した値を残す）。
    /// 実行：<c>unity run games/073-survival-horror -- -executeMethod Game.Unity.Editor.YoiyamiSceneBuilder.Build</c>
    /// </summary>
    public static class YoiyamiSceneBuilder
    {
        public const string ScenePath = "Assets/Scenes/Yoiyami.unity";
        public const string SettingsPath = UnityRoot + "YoiyamiSettings.asset";
        public const string PrefabPath = UnityRoot + "Prefabs/YoiyamiStage.prefab";
        public const string WallsPath = UnityRoot + "Prefabs/YoiyamiWalls.asset";
        private const string UnityRoot = "Assets/Game/Unity/";
        private const string ArtRoot = UnityRoot + "Art/";
        private const string Prefix = "Yoiyami";

        [MenuItem("Game/Rebuild Yoiyami Scene")]
        public static void Build()
        {
            var mansion = Mansion.Manor();
            EnsureFolder(UnityRoot + "Prefabs");
            EnsureFolder(UnityRoot + "UI");
            EnsureFolder(ArtRoot.TrimEnd('/'));
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) == null && AssetDatabase.LoadAssetAtPath<SceneAsset>("Assets/Scenes/SampleScene.unity") != null)
            {
                var moved = AssetDatabase.MoveAsset("Assets/Scenes/SampleScene.unity", ScenePath);
                if (!string.IsNullOrEmpty(moved)) { throw new InvalidOperationException(moved); }
            }

            WriteTextIfMissing(UnityRoot + "UI/YoiyamiTheme.tss", "@import url(\"unity-theme://default\");\n");
            WriteTextIfMissing(
                UnityRoot + "UI/Hud.uxml",
                "<ui:UXML xmlns:ui=\"UnityEngine.UIElements\">\n    <ui:VisualElement name=\"hud\" style=\"flex-grow: 1; position: absolute; left: 0; right: 0; top: 0; bottom: 0;\" />\n</ui:UXML>\n");
            AssetDatabase.Refresh();

            var settings = LoadOrCreate(SettingsPath, ScriptableObject.CreateInstance<YoiyamiSettings>);
            settings.Validate();
            var problems = MansionBuildCheck.CheckRules(settings.Rules);
            if (problems != null) { throw new InvalidOperationException(problems); }
            CreateMaterials();
            BuildStagePrefab(mansion);
            LoadOrCreate(UnityRoot + "UI/YoiyamiPanelSettings.asset", () =>
            {
                var ps = ScriptableObject.CreateInstance<PanelSettings>();
                ps.themeStyleSheet = Required<ThemeStyleSheet>(UnityRoot + "UI/YoiyamiTheme.tss");
                ps.scaleMode = PanelScaleMode.ScaleWithScreenSize;
                ps.referenceResolution = new Vector2Int(1920, 1080);
                ps.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
                ps.match = 1f;
                return ps;
            });
            AssetDatabase.SaveAssets();

            // シーンを開いてからアセットを読む（OpenScene のアンロードで参照が切れるのを防ぐ）。
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            settings = Required<YoiyamiSettings>(SettingsPath);
            var panelSettings = Required<PanelSettings>(UnityRoot + "UI/YoiyamiPanelSettings.asset");

            // Prefab を作り直すと古いインスタンスが別名で残ることがあるので、前方一致で消す（018）。
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.name.StartsWith(Prefix, StringComparison.Ordinal) || root.GetComponent<YoiyamiGame>() != null || root.GetComponent<YoiyamiStage>() != null)
                {
                    Object.DestroyImmediate(root);
                }
            }

            var stageObj = (GameObject)PrefabUtility.InstantiatePrefab(Required<GameObject>(PrefabPath));
            stageObj.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            var stage = stageObj.GetComponent<YoiyamiStage>();
            var mismatch = stage.Mismatch(mansion);
            if (mismatch != null) { throw new InvalidOperationException("YoiyamiStage: " + mismatch); }

            var camera = Object.FindAnyObjectByType<Camera>();
            if (camera == null)
            {
                var camObj = new GameObject("Main Camera") { tag = "MainCamera" };
                camera = camObj.AddComponent<Camera>();
            }

            camera.orthographic = false;
            camera.fieldOfView = settings.FieldOfView;
            camera.nearClipPlane = 0.3f;
            camera.farClipPlane = 80f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.black;
            var start = StageMath.World(mansion.Start);
            camera.transform.position = start + new Vector3(0f, settings.CameraHeight, -settings.CameraBack);
            camera.transform.LookAt(start);

            // 月明かり（弱く青い）だけ。明るさは床の光の Mesh（視界と同じ判定）で表す。
            var light = Object.FindAnyObjectByType<Light>();
            if (light != null)
            {
                light.transform.rotation = Quaternion.Euler(60f, 30f, 0f);
                light.color = new Color(0.5f, 0.58f, 0.85f);
                light.intensity = 0.35f;
                light.shadows = LightShadows.None;
            }

            RenderSettings.skybox = null;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.07f, 0.07f, 0.1f);
            RenderSettings.fog = false;

            var gameObj = new GameObject(Prefix + "Game");
            var hud = gameObj.AddComponent<PanelRenderer>();
            hud.panelSettings = panelSettings;
            hud.visualTreeAsset = Required<VisualTreeAsset>(UnityRoot + "UI/Hud.uxml");
            var game = gameObj.AddComponent<YoiyamiGame>();
            var so = new SerializedObject(game);
            so.FindProperty("_settings").objectReferenceValue = settings;
            so.FindProperty("_hudRenderer").objectReferenceValue = hud;
            so.FindProperty("_camera").objectReferenceValue = camera;
            so.FindProperty("_stage").objectReferenceValue = stage;
            so.ApplyModifiedPropertiesWithoutUndo();
            var scenario = gameObj.AddComponent<YoiyamiCaptureScenario>();
            var scenarioSo = new SerializedObject(scenario);
            scenarioSo.FindProperty("_game").objectReferenceValue = game;
            scenarioSo.ApplyModifiedPropertiesWithoutUndo();

            EditorSceneManager.SaveScene(scene);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            PlayerSettings.companyName = "100games";
            PlayerSettings.productName = "宵闇館";
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 720;
            PlayerSettings.resizableWindow = false;
            AssetDatabase.SaveAssets();

            var games = 0;
            var stages = 0;
            foreach (var r in scene.GetRootGameObjects())
            {
                if (r.GetComponent<YoiyamiGame>() != null) { games++; }
                if (r.GetComponent<YoiyamiStage>() != null) { stages++; }
            }

            if (games != 1 || stages != 1) { throw new InvalidOperationException($"YoiyamiGame が {games}・YoiyamiStage が {stages} です。"); }
            Debug.Log("[YoiyamiSceneBuilder] シーンを作り、検証しました。");
            if (Application.isBatchMode) { EditorApplication.Exit(0); }
        }

        /// <summary>素材の名前と色。既にあれば上書きしない。</summary>
        private static readonly (string Name, Color Color, Color Emission, bool Unlit, float Alpha)[] Materials =
        {
            ("Floor", new Color(0.09f, 0.075f, 0.065f), Color.black, false, 1f),
            ("Wall", new Color(0.3f, 0.26f, 0.23f), Color.black, false, 1f),
            ("Exit", new Color(0.2f, 0.45f, 0.3f), new Color(0.08f, 0.25f, 0.12f), false, 1f),
            ("DoorWood", new Color(0.36f, 0.2f, 0.1f), new Color(0.04f, 0.02f, 0.01f), false, 1f),
            ("DoorCopper", new Color(0.75f, 0.42f, 0.2f), new Color(0.25f, 0.1f, 0.03f), false, 1f),
            ("DoorSilver", new Color(0.75f, 0.78f, 0.82f), new Color(0.2f, 0.2f, 0.24f), false, 1f),
            ("Ammo", new Color(0.8f, 0.65f, 0.25f), new Color(0.35f, 0.25f, 0.05f), false, 1f),
            ("Herb", new Color(0.3f, 0.7f, 0.3f), new Color(0.08f, 0.3f, 0.08f), false, 1f),
            ("KeyCopper", new Color(0.85f, 0.45f, 0.2f), new Color(0.5f, 0.2f, 0.05f), false, 1f),
            ("KeySilver", new Color(0.85f, 0.88f, 0.92f), new Color(0.4f, 0.42f, 0.45f), false, 1f),
            ("Wanderer", new Color(0.42f, 0.48f, 0.38f), new Color(0.22f, 0.27f, 0.18f), false, 1f),
            ("Stalker", new Color(0.35f, 0.08f, 0.08f), new Color(0.4f, 0.05f, 0.05f), false, 1f),
            ("EyeWanderer", new Color(0.9f, 0.85f, 0.3f), new Color(0.9f, 0.8f, 0.2f), false, 1f),
            ("EyeStalker", new Color(1f, 0.15f, 0.1f), new Color(1.5f, 0.1f, 0.05f), false, 1f),
            ("Player", new Color(0.35f, 0.45f, 0.65f), new Color(0.12f, 0.16f, 0.28f), false, 1f),
            ("Gun", new Color(0.15f, 0.15f, 0.17f), Color.black, false, 1f),
            ("Light", new Color(1f, 0.86f, 0.58f), Color.black, true, 0.42f),
            ("Ambient", new Color(0.55f, 0.58f, 0.7f), Color.black, true, 0.14f),
            ("Shot", new Color(1f, 0.95f, 0.7f), Color.black, true, 1f),
            ("MarkerWalk", new Color(0.7f, 0.7f, 0.7f), Color.black, true, 0.8f),
            ("MarkerRun", new Color(1f, 1f, 1f), Color.black, true, 0.9f),
            ("MarkerGunshot", new Color(1f, 0.35f, 0.25f), Color.black, true, 0.9f),
            ("MarkerDoor", new Color(0.95f, 0.75f, 0.35f), Color.black, true, 0.9f),
            ("MarkerWanderer", new Color(0.75f, 0.85f, 0.4f), Color.black, true, 0.9f),
            ("MarkerStalker", new Color(1f, 0.2f, 0.15f), Color.black, true, 0.95f),
        };

        private static void CreateMaterials()
        {
            foreach (var (name, color, emission, unlit, alpha) in Materials)
            {
                var path = ArtRoot + name + ".mat";
                if (AssetDatabase.LoadAssetAtPath<Material>(path) != null) { continue; }
                SaveMaterial(NewMaterial(color, emission, unlit, alpha), path);
            }

            AssetDatabase.SaveAssets();
        }

        /// <summary>素材を 1 つ作る（保存はしない）。発光する Lit の素材は <c>_EMISSION</c> を有効にする。</summary>
        public static Material NewMaterial(Color color, Color emission, bool unlit, float alpha)
        {
            var material = new Material(Shader.Find(unlit ? "Universal Render Pipeline/Unlit" : "Universal Render Pipeline/Lit"));
            material.SetColor("_BaseColor", new Color(color.r, color.g, color.b, alpha));
            if (!unlit)
            {
                material.SetFloat("_Smoothness", 0.15f);
                material.SetFloat("_Metallic", 0f);
            }

            if (emission != Color.black)
            {
                material.EnableKeyword(new LocalKeyword(material.shader, "_EMISSION"));
                material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
                material.SetColor("_EmissionColor", emission);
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

        /// <summary>
        /// 素材をアセットに保存する。URP は取り込みのときに Lit の素材のキーワードを作り直し、作る前に有効にした <c>_EMISSION</c> が残らない
        /// （073 で全ての発光が効かなかった）。保存した後にもう一度有効にして保存し直す。
        /// </summary>
        public static Material SaveMaterial(Material material, string path)
        {
            if (material == null) { throw new ArgumentNullException(nameof(material)); }
            var emissive = material.IsKeywordEnabled("_EMISSION");
            AssetDatabase.CreateAsset(material, path);
            var saved = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (emissive && !saved.IsKeywordEnabled("_EMISSION"))
            {
                saved.EnableKeyword(new LocalKeyword(saved.shader, "_EMISSION"));
                EditorUtility.SetDirty(saved);
                AssetDatabase.SaveAssetIfDirty(saved);
            }

            return saved;
        }

        private static Material Art(string name) => Required<Material>(ArtRoot + name + ".mat");

        private static void BuildStagePrefab(Mansion mansion)
        {
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (existing != null && existing.GetComponent<YoiyamiStage>()?.Mismatch(mansion) == null) { return; }

            // 壁の Mesh は地図から作り直す（Prefab はこのアセットを指す）。
            var walls = StageMath.WallMesh(mansion.Map);
            var oldWalls = AssetDatabase.LoadAssetAtPath<Mesh>(WallsPath);
            if (oldWalls != null)
            {
                EditorUtility.CopySerialized(walls, oldWalls);
                Object.DestroyImmediate(walls);
                walls = oldWalls;
                EditorUtility.SetDirty(walls);
            }
            else
            {
                AssetDatabase.CreateAsset(walls, WallsPath);
            }

            AssetDatabase.SaveAssets();
            var root = CreateStage(mansion, walls);
            try
            {
                var mismatch = root.GetComponent<YoiyamiStage>().Mismatch(mansion);
                if (mismatch != null) { throw new InvalidOperationException("YoiyamiStage を作れません: " + mismatch); }
                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        /// <summary>Stage の Prefab の中身を作る。</summary>
        private static GameObject CreateStage(Mansion mansion, Mesh walls)
        {
            var map = mansion.Map;
            var root = new GameObject("YoiyamiStage");
            var stage = root.AddComponent<YoiyamiStage>();

            var floor = Primitive(PrimitiveType.Quad, "Floor", root.transform, Art("Floor"));
            floor.transform.localPosition = new Vector3(map.Width / 2f, 0f, map.Height / 2f);
            floor.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            floor.transform.localScale = new Vector3(map.Width, map.Height, 1f);

            var wallObj = new GameObject("Walls");
            wallObj.transform.SetParent(root.transform, false);
            var wallFilter = wallObj.AddComponent<MeshFilter>();
            wallFilter.sharedMesh = walls;
            wallObj.AddComponent<MeshRenderer>().sharedMaterial = Art("Wall");

            var exit = new GameObject("Exit");
            exit.transform.SetParent(root.transform, false);
            exit.transform.localPosition = StageMath.World(mansion.Exit);
            var exitMark = Primitive(PrimitiveType.Quad, "Mark", exit.transform, Art("Exit"));
            exitMark.transform.localPosition = new Vector3(0f, 0.005f, 0f);
            exitMark.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            exitMark.transform.localScale = new Vector3(0.9f, 0.9f, 1f);

            var doors = new Transform[map.Doors.Count];
            var panels = new Renderer[map.Doors.Count];
            var doorRoot = Group("Doors", root.transform);
            for (var i = 0; i < map.Doors.Count; i++)
            {
                var cell = map.Doors[i];
                var door = new GameObject(YoiyamiStage.DoorName(i, map));
                door.transform.SetParent(doorRoot, false);
                door.transform.localPosition = StageMath.World(cell);
                var panel = Primitive(PrimitiveType.Cube, "Panel", door.transform, Art("DoorWood"));
                panel.transform.localPosition = new Vector3(0f, 0.6f, 0f);
                panel.transform.localScale = StageMath.DoorAlongX(map, cell) ? new Vector3(1f, 1.2f, 0.16f) : new Vector3(0.16f, 1.2f, 1f);
                doors[i] = door.transform;
                panels[i] = panel.GetComponent<Renderer>();
            }

            var items = new Transform[mansion.Items.Count];
            var itemRoot = Group("Items", root.transform);
            for (var i = 0; i < mansion.Items.Count; i++)
            {
                var plan = mansion.Items[i];
                var item = new GameObject(YoiyamiStage.ItemName(i, plan));
                item.transform.SetParent(itemRoot, false);
                item.transform.localPosition = StageMath.World(plan.Cell);
                switch (plan.Kind)
                {
                    case ItemKind.Ammo:
                        Part(PrimitiveType.Cube, "Box", item.transform, Art("Ammo"), new Vector3(0f, 0.1f, 0f), new Vector3(0.34f, 0.2f, 0.24f));
                        break;
                    case ItemKind.Herb:
                        Part(PrimitiveType.Cylinder, "Pot", item.transform, Art("Herb"), new Vector3(0f, 0.15f, 0f), new Vector3(0.24f, 0.15f, 0.24f));
                        Part(PrimitiveType.Sphere, "Leaves", item.transform, Art("Herb"), new Vector3(0f, 0.38f, 0f), new Vector3(0.36f, 0.24f, 0.36f));
                        break;
                    default:
                        var art = Art(plan.Key == KeyKind.Copper ? "KeyCopper" : "KeySilver");
                        Part(PrimitiveType.Cube, "Shaft", item.transform, art, new Vector3(0f, 0.15f, 0f), new Vector3(0.42f, 0.06f, 0.08f));
                        Part(PrimitiveType.Sphere, "Bow", item.transform, art, new Vector3(-0.24f, 0.15f, 0f), new Vector3(0.18f, 0.08f, 0.18f));
                        break;
                }

                items[i] = item.transform;
            }

            var enemies = new Transform[mansion.Enemies.Count];
            var enemyRoot = Group("Enemies", root.transform);
            for (var i = 0; i < mansion.Enemies.Count; i++)
            {
                var plan = mansion.Enemies[i];
                var enemy = new GameObject(YoiyamiStage.EnemyName(i, plan));
                enemy.transform.SetParent(enemyRoot, false);
                enemy.transform.localPosition = StageMath.World(plan.Start);
                if (plan.Kind == EnemyKind.Stalker)
                {
                    Part(PrimitiveType.Capsule, "Body", enemy.transform, Art("Stalker"), new Vector3(0f, 0.95f, 0f), new Vector3(0.62f, 0.95f, 0.62f));
                    Part(PrimitiveType.Sphere, "EyeL", enemy.transform, Art("EyeStalker"), new Vector3(-0.12f, 1.6f, 0.27f), Vector3.one * 0.09f);
                    Part(PrimitiveType.Sphere, "EyeR", enemy.transform, Art("EyeStalker"), new Vector3(0.12f, 1.6f, 0.27f), Vector3.one * 0.09f);
                }
                else
                {
                    Part(PrimitiveType.Capsule, "Body", enemy.transform, Art("Wanderer"), new Vector3(0f, 0.6f, 0.05f), new Vector3(0.6f, 0.6f, 0.6f));
                    Part(PrimitiveType.Sphere, "Head", enemy.transform, Art("Wanderer"), new Vector3(0f, 1.05f, 0.2f), Vector3.one * 0.34f);
                    Part(PrimitiveType.Sphere, "EyeL", enemy.transform, Art("EyeWanderer"), new Vector3(-0.08f, 1.08f, 0.35f), Vector3.one * 0.06f);
                    Part(PrimitiveType.Sphere, "EyeR", enemy.transform, Art("EyeWanderer"), new Vector3(0.08f, 1.08f, 0.35f), Vector3.one * 0.06f);
                }

                enemies[i] = enemy.transform;
            }

            var player = new GameObject("Player");
            player.transform.SetParent(root.transform, false);
            player.transform.localPosition = StageMath.World(mansion.Start);
            var playerRenderers = new List<Renderer>
            {
                Part(PrimitiveType.Capsule, "Body", player.transform, Art("Player"), new Vector3(0f, 0.55f, 0f), new Vector3(0.55f, 0.55f, 0.55f)),
                Part(PrimitiveType.Sphere, "Head", player.transform, Art("Player"), new Vector3(0f, 1.2f, 0f), Vector3.one * 0.32f),
            };
            var gun = new GameObject("Gun");
            gun.transform.SetParent(player.transform, false);
            playerRenderers.Add(Part(PrimitiveType.Cube, "Barrel", gun.transform, Art("Gun"), Vector3.zero, new Vector3(0.08f, 0.1f, 0.36f)));

            var lightObj = new GameObject("Light");
            lightObj.transform.SetParent(root.transform, false);
            lightObj.transform.localPosition = new Vector3(0f, 0.02f, 0f);
            var lightFilter = lightObj.AddComponent<MeshFilter>();
            NoShadow(lightObj.AddComponent<MeshRenderer>(), Art("Light"));
            var ambientObj = new GameObject("Ambient");
            ambientObj.transform.SetParent(root.transform, false);
            ambientObj.transform.localPosition = new Vector3(0f, 0.01f, 0f);
            var ambientFilter = ambientObj.AddComponent<MeshFilter>();
            NoShadow(ambientObj.AddComponent<MeshRenderer>(), Art("Ambient"));

            var markerRoot = Group("Markers", root.transform);
            var markers = new Renderer[YoiyamiStage.MarkerCount];
            for (var i = 0; i < markers.Length; i++)
            {
                var marker = Primitive(PrimitiveType.Quad, "Marker" + i, markerRoot, Art("MarkerWalk"));
                marker.transform.localScale = new Vector3(0.14f, 0.42f, 1f);
                var r = marker.GetComponent<Renderer>();
                r.enabled = false;
                markers[i] = r;
            }

            // 音の種類（SoundKind）の順。
            var markerMaterials = new[] { Art("MarkerWalk"), Art("MarkerRun"), Art("MarkerGunshot"), Art("MarkerDoor"), Art("MarkerWanderer"), Art("MarkerStalker") };
            if (markerMaterials.Length != Enum.GetNames(typeof(SoundKind)).Length) { throw new InvalidOperationException("音の印の色の数が音の種類と違います。"); }

            var shotObj = new GameObject("Shot");
            shotObj.transform.SetParent(root.transform, false);
            var shot = shotObj.AddComponent<LineRenderer>();
            shot.useWorldSpace = false;
            shot.positionCount = 2;
            shot.widthMultiplier = 0.05f;
            shot.sharedMaterial = Art("Shot");
            shot.shadowCastingMode = ShadowCastingMode.Off;
            shot.enabled = false;

            var so = new SerializedObject(stage);
            so.FindProperty("_walls").objectReferenceValue = wallFilter;
            var wallCells = StageMath.WallCells(map);
            var cellsProp = so.FindProperty("_wallCells");
            cellsProp.arraySize = wallCells.Length;
            for (var i = 0; i < wallCells.Length; i++) { cellsProp.GetArrayElementAtIndex(i).intValue = wallCells[i]; }
            so.FindProperty("_exit").objectReferenceValue = exit.transform;
            Assign(so.FindProperty("_doors"), doors);
            Assign(so.FindProperty("_doorPanels"), panels);
            so.FindProperty("_doorWood").objectReferenceValue = Art("DoorWood");
            so.FindProperty("_doorCopper").objectReferenceValue = Art("DoorCopper");
            so.FindProperty("_doorSilver").objectReferenceValue = Art("DoorSilver");
            Assign(so.FindProperty("_items"), items);
            Assign(so.FindProperty("_enemies"), enemies);
            so.FindProperty("_player").objectReferenceValue = player.transform;
            Assign(so.FindProperty("_playerRenderers"), playerRenderers);
            so.FindProperty("_gun").objectReferenceValue = gun.transform;
            so.FindProperty("_light").objectReferenceValue = lightFilter;
            so.FindProperty("_ambient").objectReferenceValue = ambientFilter;
            Assign(so.FindProperty("_markers"), markers);
            Assign(so.FindProperty("_markerMaterials"), markerMaterials);
            so.FindProperty("_shot").objectReferenceValue = shot;
            so.ApplyModifiedPropertiesWithoutUndo();
            return root;
        }

        private static Transform Group(string name, Transform parent)
        {
            var group = new GameObject(name);
            group.transform.SetParent(parent, false);
            return group.transform;
        }

        private static GameObject Primitive(PrimitiveType type, string name, Transform parent, Material material)
        {
            var obj = GameObject.CreatePrimitive(type);
            obj.name = name;
            Object.DestroyImmediate(obj.GetComponent<Collider>());
            obj.transform.SetParent(parent, false);
            NoShadow(obj.GetComponent<MeshRenderer>(), material);
            return obj;
        }

        private static Renderer Part(PrimitiveType type, string name, Transform parent, Material material, Vector3 position, Vector3 scale)
        {
            var obj = Primitive(type, name, parent, material);
            obj.transform.localPosition = position;
            obj.transform.localScale = scale;
            return obj.GetComponent<Renderer>();
        }

        private static void NoShadow(MeshRenderer renderer, Material material)
        {
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }

        private static void Assign<T>(SerializedProperty prop, IReadOnlyList<T> values)
            where T : Object
        {
            prop.arraySize = values.Count;
            for (var i = 0; i < values.Count; i++) { prop.GetArrayElementAtIndex(i).objectReferenceValue = values[i]; }
        }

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
            if (AssetDatabase.IsValidFolder(path)) { return; }
            var parent = Path.GetDirectoryName(path)!.Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }

        private static void WriteTextIfMissing(string path, string text)
        {
            if (File.Exists(path)) { return; }
            File.WriteAllText(path, text);
        }
    }
}
