using System;
using System.IO;
using Game.Core;
using IntGeometry;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace Game.Unity.Editor
{
    /// <summary>
    /// 081 タクティカル FPS（BREACH RANGE）の素材・Stage Prefab・UI・設定アセット・シーンを生成する。
    /// 実行：<c>unity run games/081-tactical-fps -- -executeMethod Game.Unity.Editor.TacticalSceneBuilder.Build</c>
    /// </summary>
    public static class TacticalSceneBuilder
    {
        public const string ScenePath = "Assets/Scenes/BreachRange.unity";
        public const string UnityRoot = "Assets/Game/Unity/";
        public const string SettingsPath = UnityRoot + "TacticalSettings.asset";
        public const string StagePrefabPath = UnityRoot + "Prefabs/ArenaStage.prefab";
        private const string ArtRoot = UnityRoot + "Art/";
        private const string UiRoot = UnityRoot + "UI/";

        [MenuItem("Game/Rebuild BreachRange Scene")]
        public static void Build()
        {
            var map = ArenaMap.CreateDefault();
            EnsureFolder(UnityRoot + "Prefabs");
            EnsureFolder(UiRoot.TrimEnd('/'));
            EnsureFolder(ArtRoot.TrimEnd('/'));

            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) == null
                && AssetDatabase.LoadAssetAtPath<SceneAsset>("Assets/Scenes/SampleScene.unity") != null)
            {
                var moved = AssetDatabase.MoveAsset("Assets/Scenes/SampleScene.unity", ScenePath);
                if (!string.IsNullOrEmpty(moved)) { throw new InvalidOperationException(moved); }
            }

            WriteTextIfMissing(UiRoot + "TacticalTheme.tss", "@import url(\"unity-theme://default\");\n");
            WriteTextIfMissing(
                UiRoot + "Hud.uxml",
                "<ui:UXML xmlns:ui=\"UnityEngine.UIElements\">\n    <ui:VisualElement name=\"hud\" style=\"flex-grow: 1; position: absolute; left: 0; right: 0; top: 0; bottom: 0;\" />\n</ui:UXML>\n");
            AssetDatabase.Refresh();

            var settings = LoadOrCreate(SettingsPath, ScriptableObject.CreateInstance<TacticalSettings>);
            settings.Validate();

            var floorMat = CreateLitMaterial(ArtRoot + "MatFloor.mat", new Color(0.24f, 0.27f, 0.31f), 0.25f, null);
            var wallMat = CreateLitMaterial(ArtRoot + "MatFullWall.mat", new Color(0.42f, 0.46f, 0.52f), 0.15f, null);
            var coverMat = CreateLitMaterial(ArtRoot + "MatLowCover.mat", new Color(0.66f, 0.54f, 0.34f), 0.2f, null);
            var enemyBodyMat = CreateLitMaterial(ArtRoot + "MatEnemyBody.mat", new Color(0.82f, 0.24f, 0.22f), 0.3f, null);
            var enemyHeadMat = CreateLitMaterial(ArtRoot + "MatEnemyHead.mat", new Color(0.95f, 0.84f, 0.72f), 0.25f, null);
            var enemyVisorMat = CreateLitMaterial(ArtRoot + "MatEnemyVisor.mat", new Color(0.12f, 0.16f, 0.24f), 0.6f, new Color(0.2f, 0.85f, 1f) * 1.4f);
            var weaponMat = CreateLitMaterial(ArtRoot + "MatWeapon.mat", new Color(0.75f, 0.78f, 0.84f), 0.5f, null);
            var tracerPlayerMat = CreateLitMaterial(ArtRoot + "MatTracerPlayer.mat", new Color(1f, 0.92f, 0.45f), 0.1f, new Color(1f, 0.88f, 0.35f) * 2.2f);
            var tracerEnemyMat = CreateLitMaterial(ArtRoot + "MatTracerEnemy.mat", new Color(1f, 0.32f, 0.22f), 0.1f, new Color(1f, 0.25f, 0.18f) * 2.2f);
            var impactMat = CreateLitMaterial(ArtRoot + "MatImpact.mat", new Color(0.10f, 0.10f, 0.12f), 0.1f, null);

            BuildStagePrefab(map, floorMat, wallMat, coverMat, enemyBodyMat, enemyHeadMat, enemyVisorMat, tracerPlayerMat, tracerEnemyMat, impactMat);

            LoadOrCreate(UiRoot + "TacticalPanelSettings.asset", () =>
            {
                var ps = ScriptableObject.CreateInstance<PanelSettings>();
                ps.themeStyleSheet = Required<ThemeStyleSheet>(UiRoot + "TacticalTheme.tss");
                ps.scaleMode = PanelScaleMode.ScaleWithScreenSize;
                ps.referenceResolution = new Vector2Int(1920, 1080);
                ps.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
                ps.match = 1f;
                return ps;
            });

            AssetDatabase.SaveAssets();

            // シーンを開いてからアセットを読む（OpenScene のアンロードで参照が切れるのを防ぐ）
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            settings = Required<TacticalSettings>(SettingsPath);
            var panelSettings = Required<PanelSettings>(UiRoot + "TacticalPanelSettings.asset");
            var hudUxml = Required<VisualTreeAsset>(UiRoot + "Hud.uxml");
            var stagePrefab = Required<GameObject>(StagePrefabPath);
            weaponMat = Required<Material>(ArtRoot + "MatWeapon.mat");

            foreach (var root in scene.GetRootGameObjects())
            {
                Object.DestroyImmediate(root);
            }

            // 環境光と太陽灯
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.48f, 0.56f, 0.66f);
            RenderSettings.ambientEquatorColor = new Color(0.32f, 0.36f, 0.42f);
            RenderSettings.ambientGroundColor = new Color(0.18f, 0.20f, 0.24f);

            var lightGo = new GameObject("Directional Light");
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.color = new Color(1f, 0.96f, 0.90f);
            light.intensity = 1.25f;
            light.shadows = LightShadows.Soft;
            lightGo.transform.rotation = Quaternion.Euler(52f, -35f, 0f);

            // Stage Prefab インスタンス
            var stageGo = (GameObject)PrefabUtility.InstantiatePrefab(stagePrefab);
            stageGo.name = "ArenaStage";
            var stageView = stageGo.GetComponent<ArenaStageView>();

            // 一人称カメラ + 武器ビューモデル
            var camGo = new GameObject("Main Camera");
            camGo.tag = "MainCamera";
            var cam = camGo.AddComponent<Camera>();
            cam.fieldOfView = 72f;
            cam.nearClipPlane = 0.08f;
            cam.farClipPlane = 80f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.10f, 0.14f, 0.20f);
            camGo.AddComponent<AudioListener>();
            camGo.transform.position = new Vector3(8f, 6.2f, 1.2f);
            camGo.transform.rotation = Quaternion.Euler(26f, 0f, 0f);

            var weaponGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
            weaponGo.name = "WeaponViewModel";
            Object.DestroyImmediate(weaponGo.GetComponent<Collider>());
            weaponGo.transform.SetParent(camGo.transform, false);
            weaponGo.transform.localPosition = new Vector3(0.24f, -0.22f, 0.48f);
            weaponGo.transform.localScale = new Vector3(0.08f, 0.10f, 0.24f);
            var weaponRenderer = weaponGo.GetComponent<MeshRenderer>();
            weaponRenderer.sharedMaterial = weaponMat;
            weaponRenderer.shadowCastingMode = ShadowCastingMode.Off;

            // HUD (PanelRenderer)
            var hudGo = new GameObject("TacticalHud");
            var panelRenderer = hudGo.AddComponent<PanelRenderer>();
            panelRenderer.panelSettings = panelSettings;
            panelRenderer.visualTreeAsset = hudUxml;

            // ゲーム統括
            var gameGo = new GameObject("TacticalGame");
            var audio = gameGo.AddComponent<TacticalAudio>();
            var game = gameGo.AddComponent<TacticalGame>();
            gameGo.AddComponent<TacticalCaptureScenario>();
            game.ConfigureReferences(settings, stageView, cam, weaponGo.transform, weaponRenderer, panelRenderer, audio);

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, ScenePath);

            EditorBuildSettings.scenes = new[]
            {
                new EditorBuildSettingsScene(ScenePath, true),
            };
            PlayerSettings.companyName = "100games";
            PlayerSettings.productName = "BreachRange";
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 720;
            AssetDatabase.SaveAssets();

            var problem = TacticalBuildCheck.CheckAll();
            if (problem != null)
            {
                throw new InvalidOperationException("シーン生成後のビルド検証に失敗しました: " + problem);
            }

            Debug.Log("[TacticalSceneBuilder] BreachRange シーンと Prefab を生成・検証しました。");
            if (Application.isBatchMode) { EditorApplication.Exit(0); }
        }

        private static void BuildStagePrefab(
            ArenaMap map,
            Material floorMat,
            Material wallMat,
            Material coverMat,
            Material enemyBodyMat,
            Material enemyHeadMat,
            Material enemyVisorMat,
            Material tracerPlayerMat,
            Material tracerEnemyMat,
            Material impactMat)
        {
            var root = new GameObject("ArenaStage");
            try
            {
                var stageView = root.AddComponent<ArenaStageView>();

                // 床（16m × 16m）
                var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
                floor.name = "Floor";
                Object.DestroyImmediate(floor.GetComponent<Collider>());
                floor.transform.SetParent(root.transform, false);
                floor.transform.position = new Vector3(map.Width * 0.5f, -0.1f, map.Height * 0.5f);
                floor.transform.localScale = new Vector3(map.Width, 0.2f, map.Height);
                floor.GetComponent<MeshRenderer>().sharedMaterial = floorMat;

                // 遮蔽物（Core の ObstacleBoxes と 1 対 1 対応）
                var obstaclesRoot = new GameObject("Obstacles");
                obstaclesRoot.transform.SetParent(root.transform, false);
                var boxes = map.ObstacleBoxes;
                for (var i = 0; i < boxes.Count; i++)
                {
                    var b = boxes[i];
                    var sizeX = (b.MaxX - b.MinX) * ArenaStageView.UnitsToMeters;
                    var sizeZ = (b.MaxY - b.MinY) * ArenaStageView.UnitsToMeters;
                    var sizeY = (b.MaxZ - b.MinZ) * ArenaStageView.UnitsToMeters;
                    var center = ArenaStageView.CoreToUnity(b.Center);

                    var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    var isFullWall = b.MaxZ >= ArenaMap.FullWallHeight;
                    cube.name = isFullWall ? $"Wall_{i:D3}" : $"Cover_{i:D3}";
                    Object.DestroyImmediate(cube.GetComponent<Collider>());
                    cube.transform.SetParent(obstaclesRoot.transform, false);
                    cube.transform.position = center;
                    cube.transform.localScale = new Vector3(sizeX, sizeY, sizeZ);
                    cube.GetComponent<MeshRenderer>().sharedMaterial = isFullWall ? wallMat : coverMat;
                }

                // 敵 3 体のアバター（胴体・頭部・バイザー）
                var enemiesParent = new GameObject("Enemies");
                enemiesParent.transform.SetParent(root.transform, false);
                var enemyRoots = new Transform[ArenaMap.EnemyCount];
                for (var i = 0; i < ArenaMap.EnemyCount; i++)
                {
                    var enemyGo = new GameObject($"Enemy_{i}");
                    enemyGo.transform.SetParent(enemiesParent.transform, false);
                    enemyGo.transform.position = ArenaStageView.CoreXYToUnity(map.EnemySpawns[i].CenterXY, 0f);
                    enemyGo.transform.rotation = Quaternion.Euler(0f, ArenaStageView.CoreYawToUnityDegrees(Trig.Down), 0f);

                    var body = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    body.name = "Body";
                    Object.DestroyImmediate(body.GetComponent<Collider>());
                    body.transform.SetParent(enemyGo.transform, false);
                    var bodyH = TargetHitbox.BodyMaxZ * ArenaStageView.UnitsToMeters;
                    var bodyW = TargetHitbox.BodyHalfWidth * 2f * ArenaStageView.UnitsToMeters;
                    body.transform.localPosition = new Vector3(0f, bodyH * 0.5f, 0f);
                    body.transform.localScale = new Vector3(bodyW, bodyH, bodyW);
                    body.GetComponent<MeshRenderer>().sharedMaterial = enemyBodyMat;

                    var head = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    head.name = "Head";
                    Object.DestroyImmediate(head.GetComponent<Collider>());
                    head.transform.SetParent(enemyGo.transform, false);
                    var headH = (TargetHitbox.HeadMaxZ - TargetHitbox.HeadMinZ) * ArenaStageView.UnitsToMeters;
                    var headW = TargetHitbox.HeadHalfWidth * 2f * ArenaStageView.UnitsToMeters;
                    head.transform.localPosition = new Vector3(0f, bodyH + (headH * 0.5f), 0f);
                    head.transform.localScale = new Vector3(headW, headH, headW);
                    head.GetComponent<MeshRenderer>().sharedMaterial = enemyHeadMat;

                    var visor = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    visor.name = "Visor";
                    Object.DestroyImmediate(visor.GetComponent<Collider>());
                    visor.transform.SetParent(head.transform, false);
                    visor.transform.localPosition = new Vector3(0f, 0.1f, 0.45f);
                    visor.transform.localScale = new Vector3(0.75f, 0.25f, 0.2f);
                    visor.GetComponent<MeshRenderer>().sharedMaterial = enemyVisorMat;

                    enemyRoots[i] = enemyGo.transform;
                }

                stageView.ConfigureReferences(obstaclesRoot.transform, enemyRoots, tracerPlayerMat, tracerEnemyMat, impactMat);
                PrefabUtility.SaveAsPrefabAsset(root, StagePrefabPath);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        private static Material CreateLitMaterial(string path, Color color, float smoothness, Color? emission)
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            var mat = existing != null ? existing : new Material(shader);
            mat.shader = shader;
            mat.SetColor("_BaseColor", color);
            mat.color = color;
            mat.SetFloat("_Smoothness", smoothness);
            if (emission.HasValue)
            {
                mat.SetColor("_EmissionColor", emission.Value);
                mat.EnableKeyword("_EMISSION");
            }
            else
            {
                mat.DisableKeyword("_EMISSION");
            }

            if (existing == null)
            {
                AssetDatabase.CreateAsset(mat, path);
            }
            else
            {
                EditorUtility.SetDirty(mat);
            }

            // URP 取り込みで _EMISSION が外れる問題（073 の知見）を防ぐため、保存後に再有効化する
            if (emission.HasValue)
            {
                AssetDatabase.SaveAssets();
                mat.EnableKeyword("_EMISSION");
                EditorUtility.SetDirty(mat);
                AssetDatabase.SaveAssets();
            }

            return mat;
        }

        private static T LoadOrCreate<T>(string path, Func<T> factory) where T : Object
        {
            var existing = AssetDatabase.LoadAssetAtPath<T>(path);
            if (existing != null) { return existing; }
            var created = factory();
            AssetDatabase.CreateAsset(created, path);
            return created;
        }

        private static T Required<T>(string path) where T : Object
        {
            var asset = AssetDatabase.LoadAssetAtPath<T>(path);
            if (asset == null) { throw new InvalidOperationException($"必要なアセットが見つかりません: {path}"); }
            return asset;
        }

        private static void EnsureFolder(string assetPath)
        {
            if (AssetDatabase.IsValidFolder(assetPath)) { return; }
            var parent = Path.GetDirectoryName(assetPath)?.Replace('\\', '/');
            var name = Path.GetFileName(assetPath);
            if (!string.IsNullOrEmpty(parent) && !AssetDatabase.IsValidFolder(parent))
            {
                EnsureFolder(parent);
            }

            if (!string.IsNullOrEmpty(parent))
            {
                AssetDatabase.CreateFolder(parent, name);
            }
        }

        private static void WriteTextIfMissing(string assetPath, string content)
        {
            var full = Path.GetFullPath(assetPath);
            if (File.Exists(full)) { return; }
            File.WriteAllText(full, content);
        }
    }
}
