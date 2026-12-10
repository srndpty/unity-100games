#nullable enable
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
    /// 082 スノーボード（SLOPE LINE）のコース 3D メッシュ・マテリアル・Stage Prefab・UI・設定アセット・シーンを生成する。
    /// 実行：<c>unity run games/082-snowboarding -- -executeMethod Game.Unity.Editor.SnowboardSceneBuilder.Build</c>
    /// </summary>
    public static class SnowboardSceneBuilder
    {
        public const string ScenePath = "Assets/Scenes/SlopeLine.unity";
        public const string UnityRoot = "Assets/Game/Unity/";
        public const string SettingsPath = UnityRoot + "SnowboardSettings.asset";
        public const string StagePrefabPath = UnityRoot + "Prefabs/SnowboardStage.prefab";
        private const string ArtRoot = UnityRoot + "Art/";
        private const string UiRoot = UnityRoot + "UI/";
        private const string CourseMeshPath = ArtRoot + "CourseMesh.asset";

        [MenuItem("Game/Rebuild SlopeLine Scene")]
        public static void Build()
        {
            EnsureFolder(UnityRoot + "Prefabs");
            EnsureFolder(UiRoot.TrimEnd('/'));
            EnsureFolder(ArtRoot.TrimEnd('/'));

            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) == null
                && AssetDatabase.LoadAssetAtPath<SceneAsset>("Assets/Scenes/SampleScene.unity") != null)
            {
                var moved = AssetDatabase.MoveAsset("Assets/Scenes/SampleScene.unity", ScenePath);
                if (!string.IsNullOrEmpty(moved))
                {
                    throw new InvalidOperationException(moved);
                }
            }

            WriteTextIfMissing(UiRoot + "SnowboardTheme.tss", "@import url(\"unity-theme://default\");\n");
            WriteTextIfMissing(
                UiRoot + "Hud.uxml",
                "<ui:UXML xmlns:ui=\"UnityEngine.UIElements\">\n    <ui:VisualElement name=\"hud\" style=\"flex-grow: 1; position: absolute; left: 0; right: 0; top: 0; bottom: 0;\" />\n</ui:UXML>\n");
            AssetDatabase.Refresh();

            var settings = LoadOrCreate(SettingsPath, ScriptableObject.CreateInstance<SnowboardSettings>);
            settings.Validate();
            var rules = settings.Config.BuildRules();
            var surface = new SlopeSurface(rules);

            var snowMat = CreateLitMaterial(ArtRoot + "MatSnow.mat", new Color(0.93f, 0.96f, 1.00f), 0.15f, null);
            var kickerMat = CreateLitMaterial(ArtRoot + "MatKicker.mat", new Color(1.00f, 0.52f, 0.12f), 0.25f, new Color(0.8f, 0.3f, 0.05f) * 0.4f);
            var gateIdleMat = CreateLitMaterial(ArtRoot + "MatGateIdle.mat", new Color(0.12f, 0.62f, 0.98f), 0.3f, new Color(0.1f, 0.5f, 0.9f) * 0.4f);
            var gatePassedMat = CreateLitMaterial(ArtRoot + "MatGatePassed.mat", new Color(0.18f, 0.92f, 0.45f), 0.3f, new Color(0.15f, 0.85f, 0.35f) * 0.6f);
            var poleMat = CreateLitMaterial(ArtRoot + "MatPole.mat", new Color(0.90f, 0.22f, 0.20f), 0.2f, null);
            var rockMat = CreateLitMaterial(ArtRoot + "MatRock.mat", new Color(0.32f, 0.34f, 0.38f), 0.1f, null);
            var treeTrunkMat = CreateLitMaterial(ArtRoot + "MatTrunk.mat", new Color(0.36f, 0.24f, 0.16f), 0.1f, null);
            var treeLeafMat = CreateLitMaterial(ArtRoot + "MatPine.mat", new Color(0.12f, 0.34f, 0.22f), 0.15f, null);
            var goalMat = CreateLitMaterial(ArtRoot + "MatGoal.mat", new Color(0.96f, 0.22f, 0.22f), 0.3f, new Color(0.9f, 0.15f, 0.15f) * 0.35f);

            var boardMat = CreateLitMaterial(ArtRoot + "MatBoard.mat", new Color(0.08f, 0.78f, 0.96f), 0.6f, null);
            var jacketMat = CreateLitMaterial(ArtRoot + "MatJacket.mat", new Color(0.92f, 0.24f, 0.20f), 0.25f, null);
            var pantsMat = CreateLitMaterial(ArtRoot + "MatPants.mat", new Color(0.14f, 0.18f, 0.28f), 0.2f, null);
            var helmetMat = CreateLitMaterial(ArtRoot + "MatHelmet.mat", new Color(0.96f, 0.97f, 0.98f), 0.5f, null);
            var goggleMat = CreateLitMaterial(ArtRoot + "MatGoggle.mat", new Color(1.00f, 0.68f, 0.10f), 0.8f, new Color(1f, 0.55f, 0.05f) * 0.4f);

            var courseMesh = BuildAndSaveCourseMesh(surface, rules);
            BuildStagePrefab(
                rules,
                surface,
                courseMesh,
                snowMat,
                kickerMat,
                gateIdleMat,
                gatePassedMat,
                poleMat,
                rockMat,
                treeTrunkMat,
                treeLeafMat,
                goalMat,
                boardMat,
                jacketMat,
                pantsMat,
                helmetMat,
                goggleMat);

            LoadOrCreate(UiRoot + "SnowboardPanelSettings.asset", () =>
            {
                var ps = ScriptableObject.CreateInstance<PanelSettings>();
                ps.themeStyleSheet = Required<ThemeStyleSheet>(UiRoot + "SnowboardTheme.tss");
                ps.scaleMode = PanelScaleMode.ScaleWithScreenSize;
                ps.referenceResolution = new Vector2Int(1920, 1080);
                ps.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
                ps.match = 1f;
                return ps;
            });

            AssetDatabase.SaveAssets();

            // シーンを開いてからアセットを読む（OpenScene のアンロードで参照切れを防ぐ）
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            settings = Required<SnowboardSettings>(SettingsPath);
            var panelSettings = Required<PanelSettings>(UiRoot + "SnowboardPanelSettings.asset");
            var hudUxml = Required<VisualTreeAsset>(UiRoot + "Hud.uxml");
            var stagePrefab = Required<GameObject>(StagePrefabPath);

            foreach (var root in scene.GetRootGameObjects())
            {
                Object.DestroyImmediate(root);
            }

            // 爽やかな冬山の環境光とフォグ
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.62f, 0.78f, 0.96f);
            RenderSettings.ambientEquatorColor = new Color(0.54f, 0.64f, 0.76f);
            RenderSettings.ambientGroundColor = new Color(0.35f, 0.42f, 0.52f);
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = new Color(0.66f, 0.82f, 0.96f);
            RenderSettings.fogStartDistance = 90f;
            RenderSettings.fogEndDistance = 260f;

            var lightGo = new GameObject("Directional Light");
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.color = new Color(1.00f, 0.97f, 0.92f);
            light.intensity = 1.35f;
            light.shadows = LightShadows.Soft;
            lightGo.transform.rotation = Quaternion.Euler(42f, -32f, 0f);

            var stageInstance = (GameObject)PrefabUtility.InstantiatePrefab(stagePrefab, scene);
            stageInstance.name = "SnowboardStage";
            var stageView = stageInstance.GetComponent<SnowboardStageView>();

            var camGo = new GameObject("Main Camera");
            camGo.tag = "MainCamera";
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.52f, 0.76f, 0.96f);
            cam.fieldOfView = 62f;
            cam.nearClipPlane = 0.2f;
            cam.farClipPlane = 350f;
            camGo.AddComponent<AudioListener>();
            camGo.transform.position = new Vector3(-7.5f, 5.2f, -10.5f);
            camGo.transform.LookAt(new Vector3(0f, -1.0f, 18f));

            var uiGo = new GameObject("HudPanel");
            var panelRenderer = uiGo.AddComponent<PanelRenderer>();
            panelRenderer.panelSettings = panelSettings;
            panelRenderer.visualTreeAsset = hudUxml;

            var gameGo = new GameObject("SnowboardGame");
            var audio = gameGo.AddComponent<SnowboardAudio>();
            var game = gameGo.AddComponent<SnowboardGame>();
            game.ConfigureReferences(settings, stageView, cam, panelRenderer, audio);
            gameGo.AddComponent<SnowboardCaptureScenario>();

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            AssetDatabase.SaveAssets();
        }

        private static Mesh BuildAndSaveCourseMesh(SlopeSurface surface, SnowboardRules rules)
        {
            var maxHalfXM = (rules.HalfWidth / Vec3i.Meter) + 4;
            var xSet = new SortedSet<int>();
            for (var xm = -maxHalfXM; xm <= maxHalfXM; xm++)
            {
                xSet.Add(xm * Vec3i.Meter);
            }

            // 全キッカーの横端・テーパー境界・中心を X 分割点に厳密に含める
            for (var i = 0; i < rules.Kickers.Count; i++)
            {
                var k = rules.Kickers[i];
                xSet.Add(k.CenterX);
                xSet.Add(k.CenterX - k.HalfWidth);
                xSet.Add(k.CenterX + k.HalfWidth);
                xSet.Add(k.CenterX - k.HalfWidth + Vec3i.Meter);
                xSet.Add(k.CenterX + k.HalfWidth - Vec3i.Meter);
            }

            var xCoords = new List<int>(xSet);

            // Z 方向の分割点にキッカー開始点・リップを厳密に含め、リップでは上側・下側の頂点行を分離する
            var zSet = new SortedSet<int>();
            var lipSet = new HashSet<int>();
            var maxZM = (rules.CourseLength / Vec3i.Meter) + 50;
            for (var zm = -10; zm <= maxZM; zm += 2)
            {
                zSet.Add(zm * Vec3i.Meter);
            }

            for (var i = 0; i < rules.Kickers.Count; i++)
            {
                var k = rules.Kickers[i];
                zSet.Add(k.StartZ);
                zSet.Add(k.LipZ);
                lipSet.Add(k.LipZ);
            }

            var zRows = new List<(int Z, bool IncludeKicker)>();
            foreach (var zi in zSet)
            {
                if (lipSet.Contains(zi))
                {
                    zRows.Add((zi, true));  // ランプ上端
                    zRows.Add((zi, false)); // リップ直下の段差底（不連続点を分離）
                }
                else
                {
                    zRows.Add((zi, true));
                }
            }

            var cols = xCoords.Count;
            var rows = zRows.Count;
            var verts = new Vector3[cols * rows];
            var uvs = new Vector2[cols * rows];
            var tris = new int[(cols - 1) * (rows - 1) * 6];

            for (var r = 0; r < rows; r++)
            {
                var (zi, includeKicker) = zRows[r];
                var zm = zi / (float)Vec3i.Meter;
                for (var c = 0; c < cols; c++)
                {
                    var xi = xCoords[c];
                    var xm = xi / (float)Vec3i.Meter;
                    var yi = includeKicker ? surface.SampleHeight(xi, zi) : surface.SampleBaseAndBankHeight(xi, zi);
                    var idx = (r * cols) + c;
                    verts[idx] = new Vector3(xm, yi / (float)Vec3i.Meter, zm);
                    uvs[idx] = new Vector2(c / (float)(cols - 1), r / (float)(rows - 1));
                }
            }

            var ti = 0;
            for (var r = 0; r < rows - 1; r++)
            {
                for (var c = 0; c < cols - 1; c++)
                {
                    var bl = (r * cols) + c;
                    var br = bl + 1;
                    var tl = bl + cols;
                    var tr = tl + 1;

                    tris[ti++] = bl;
                    tris[ti++] = tl;
                    tris[ti++] = tr;
                    tris[ti++] = bl;
                    tris[ti++] = tr;
                    tris[ti++] = br;
                }
            }

            var mesh = new Mesh
            {
                name = "CourseSnowMesh",
                indexFormat = IndexFormat.UInt32,
                vertices = verts,
                uv = uvs,
                triangles = tris,
            };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();

            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(CourseMeshPath);
            if (existing != null)
            {
                EditorUtility.CopySerialized(mesh, existing);
                Object.DestroyImmediate(mesh);
                EditorUtility.SetDirty(existing);
                return existing;
            }

            AssetDatabase.CreateAsset(mesh, CourseMeshPath);
            return mesh;
        }

        private static void BuildStagePrefab(
            SnowboardRules rules,
            SlopeSurface surface,
            Mesh courseMesh,
            Material snowMat,
            Material kickerMat,
            Material gateIdleMat,
            Material gatePassedMat,
            Material poleMat,
            Material rockMat,
            Material treeTrunkMat,
            Material treeLeafMat,
            Material goalMat,
            Material boardMat,
            Material jacketMat,
            Material pantsMat,
            Material helmetMat,
            Material goggleMat)
        {
            var root = new GameObject("SnowboardStage");
            try
            {
                var stageView = root.AddComponent<SnowboardStageView>();

                // 1. コース雪面メッシュ
                var terrainGo = new GameObject("CourseTerrain");
                terrainGo.transform.SetParent(root.transform, false);
                var mf = terrainGo.AddComponent<MeshFilter>();
                mf.sharedMesh = courseMesh;
                var mr = terrainGo.AddComponent<MeshRenderer>();
                mr.sharedMaterial = snowMat;

                // 2. キッカー視認マーカー（リップバーと側面ガイド）
                var kickersParent = new GameObject("Kickers").transform;
                kickersParent.SetParent(root.transform, false);
                for (var i = 0; i < rules.Kickers.Count; i++)
                {
                    var k = rules.Kickers[i];
                    var cx = k.CenterX / (float)Vec3i.Meter;
                    var hw = k.HalfWidth / (float)Vec3i.Meter;
                    var lipZ = k.LipZ / (float)Vec3i.Meter;
                    var lipY = surface.SampleHeight(k.CenterX, k.LipZ) / (float)Vec3i.Meter;

                    var lipBar = CreateBox($"KickerLip_{i}", kickersParent, new Vector3(cx, lipY + 0.08f, lipZ - 0.15f), new Vector3(hw * 2f, 0.18f, 0.35f), kickerMat);
                    lipBar.transform.localRotation = Quaternion.identity;

                    var startZ = k.StartZ / (float)Vec3i.Meter;
                    var startY = surface.SampleHeight(k.CenterX, k.StartZ) / (float)Vec3i.Meter;
                    var midZ = (startZ + lipZ) * 0.5f;
                    var midY = (startY + lipY) * 0.5f;
                    var length = Vector3.Distance(new Vector3(0, startY, startZ), new Vector3(0, lipY, lipZ));
                    var pitch = -Mathf.Atan2(lipY - startY, lipZ - startZ) * Mathf.Rad2Deg;

                    var leftRail = CreateBox($"KickerRailL_{i}", kickersParent, new Vector3(cx - hw, midY + 0.12f, midZ), new Vector3(0.28f, 0.24f, length), kickerMat);
                    leftRail.transform.localRotation = Quaternion.Euler(pitch, 0f, 0f);
                    var rightRail = CreateBox($"KickerRailR_{i}", kickersParent, new Vector3(cx + hw, midY + 0.12f, midZ), new Vector3(0.28f, 0.24f, length), kickerMat);
                    rightRail.transform.localRotation = Quaternion.Euler(pitch, 0f, 0f);
                }

                // 3. スラローム旗門 6 箇所
                var gatesParent = new GameObject("Gates").transform;
                gatesParent.SetParent(root.transform, false);
                var gateRenderers = new Renderer[rules.Gates.Count];
                for (var i = 0; i < rules.Gates.Count; i++)
                {
                    var g = rules.Gates[i];
                    var cx = g.CenterX / (float)Vec3i.Meter;
                    var hw = g.HalfWidth / (float)Vec3i.Meter;
                    var z = g.Z / (float)Vec3i.Meter;
                    var leftY = surface.SampleHeight(g.CenterX - g.HalfWidth, g.Z) / (float)Vec3i.Meter;
                    var rightY = surface.SampleHeight(g.CenterX + g.HalfWidth, g.Z) / (float)Vec3i.Meter;
                    var topY = Mathf.Max(leftY, rightY) + 3.4f;

                    CreateBox($"GatePoleL_{i}", gatesParent, new Vector3(cx - hw, leftY + 1.8f, z), new Vector3(0.22f, 3.6f, 0.22f), poleMat);
                    CreateBox($"GatePoleR_{i}", gatesParent, new Vector3(cx + hw, rightY + 1.8f, z), new Vector3(0.22f, 3.6f, 0.22f), poleMat);
                    var banner = CreateBox($"GateBanner_{i}", gatesParent, new Vector3(cx, topY, z), new Vector3(hw * 2f, 0.55f, 0.18f), gateIdleMat);
                    gateRenderers[i] = banner.GetComponent<Renderer>();
                }

                // 4. 障害岩 3 箇所
                var obsParent = new GameObject("Obstacles").transform;
                obsParent.SetParent(root.transform, false);
                for (var i = 0; i < rules.Obstacles.Count; i++)
                {
                    var o = rules.Obstacles[i];
                    var x = o.CenterX / (float)Vec3i.Meter;
                    var z = o.Z / (float)Vec3i.Meter;
                    var y = surface.SampleHeight(o.CenterX, o.Z) / (float)Vec3i.Meter;
                    var r = o.Radius / (float)Vec3i.Meter;

                    var rock = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                    rock.name = $"Rock_{i}";
                    rock.transform.SetParent(obsParent, false);
                    rock.transform.localPosition = new Vector3(x, y + (r * 0.45f), z);
                    rock.transform.localScale = new Vector3(r * 2.0f, r * 1.35f, r * 1.9f);
                    rock.GetComponent<Renderer>().sharedMaterial = rockMat;
                    Object.DestroyImmediate(rock.GetComponent<Collider>());
                }

                // 5. ゴールアーチ
                var goalZ = rules.CourseLength / (float)Vec3i.Meter;
                var goalY = surface.SampleHeight(0, rules.CourseLength) / (float)Vec3i.Meter;
                var goalParent = new GameObject("GoalArch").transform;
                goalParent.SetParent(root.transform, false);
                CreateBox("GoalPillarL", goalParent, new Vector3(-11f, goalY + 3.5f, goalZ), new Vector3(0.8f, 7.0f, 0.8f), goalMat);
                CreateBox("GoalPillarR", goalParent, new Vector3(11f, goalY + 3.5f, goalZ), new Vector3(0.8f, 7.0f, 0.8f), goalMat);
                CreateBox("GoalBeam", goalParent, new Vector3(0f, goalY + 6.6f, goalZ), new Vector3(22.8f, 1.3f, 0.8f), goalMat);

                // 6. コース両脇の針葉樹（スピード感と境界視認）
                var treesParent = new GameObject("Trees").transform;
                treesParent.SetParent(root.transform, false);
                for (var zm = 12; zm <= 492; zm += 18)
                {
                    for (var side = -1; side <= 1; side += 2)
                    {
                        var xm = side * (15 + ((zm / 18) % 3));
                        var y = surface.SampleHeight(xm * Vec3i.Meter, zm * Vec3i.Meter) / (float)Vec3i.Meter;
                        var tree = new GameObject($"Pine_{zm}_{(side < 0 ? "L" : "R")}");
                        tree.transform.SetParent(treesParent, false);
                        tree.transform.localPosition = new Vector3(xm, y, zm);
                        CreateBox("Trunk", tree.transform, new Vector3(0, 0.9f, 0), new Vector3(0.45f, 1.8f, 0.45f), treeTrunkMat);
                        CreateBox("FoliageLow", tree.transform, new Vector3(0, 2.5f, 0), new Vector3(2.4f, 1.9f, 2.4f), treeLeafMat);
                        CreateBox("FoliageTop", tree.transform, new Vector3(0, 4.1f, 0), new Vector3(1.5f, 1.6f, 1.5f), treeLeafMat);
                    }
                }

                // 7. ライダー＆スノーボード（初期スタート位置に配置）
                var riderRoot = new GameObject("RiderRoot").transform;
                riderRoot.SetParent(root.transform, false);
                var riderStartY = surface.SampleHeight(0, 0) / (float)Vec3i.Meter;
                riderRoot.localPosition = new Vector3(0f, riderStartY, 0f);

                var boardPivot = new GameObject("BoardPivot").transform;
                boardPivot.SetParent(riderRoot, false);

                CreateBox("Snowboard", boardPivot, new Vector3(0f, 0.06f, 0f), new Vector3(0.42f, 0.08f, 1.85f), boardMat);
                CreateBox("LegL", boardPivot, new Vector3(-0.08f, 0.46f, -0.26f), new Vector3(0.22f, 0.72f, 0.22f), pantsMat);
                CreateBox("LegR", boardPivot, new Vector3(0.08f, 0.46f, 0.26f), new Vector3(0.22f, 0.72f, 0.22f), pantsMat);

                var torso = new GameObject("Torso").transform;
                torso.SetParent(boardPivot, false);
                torso.localPosition = new Vector3(0f, 0.85f, 0f);
                CreateBox("Jacket", torso, new Vector3(0f, 0.34f, 0f), new Vector3(0.48f, 0.68f, 0.32f), jacketMat);
                CreateBox("ArmL", torso, new Vector3(-0.36f, 0.30f, 0f), new Vector3(0.18f, 0.56f, 0.18f), jacketMat);
                CreateBox("ArmR", torso, new Vector3(0.36f, 0.30f, 0f), new Vector3(0.18f, 0.56f, 0.18f), jacketMat);

                var head = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                head.name = "Helmet";
                head.transform.SetParent(torso, false);
                head.transform.localPosition = new Vector3(0f, 0.88f, 0f);
                head.transform.localScale = Vector3.one * 0.38f;
                head.GetComponent<Renderer>().sharedMaterial = helmetMat;
                Object.DestroyImmediate(head.GetComponent<Collider>());

                CreateBox("Goggles", torso, new Vector3(0f, 0.90f, 0.17f), new Vector3(0.28f, 0.12f, 0.08f), goggleMat);

                stageView.ConfigureBakedReferences(
                    mf,
                    riderRoot,
                    boardPivot,
                    torso,
                    gateRenderers,
                    gateIdleMat,
                    gatePassedMat,
                    rules);

                PrefabUtility.SaveAsPrefabAsset(root, StagePrefabPath);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        private static GameObject CreateBox(string name, Transform parent, Vector3 localPos, Vector3 scale, Material mat)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = scale;
            go.GetComponent<Renderer>().sharedMaterial = mat;
            Object.DestroyImmediate(go.GetComponent<Collider>());
            return go;
        }

        private static Material CreateLitMaterial(string path, Color color, float smoothness, Color? emission)
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            else
            {
                mat.shader = shader;
            }

            mat.SetColor("_BaseColor", color);
            mat.color = color;
            mat.SetFloat("_Smoothness", smoothness);
            if (emission.HasValue)
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", emission.Value);
            }
            else
            {
                mat.DisableKeyword("_EMISSION");
            }

            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static T LoadOrCreate<T>(string path, Func<T> factory) where T : Object
        {
            var existing = AssetDatabase.LoadAssetAtPath<T>(path);
            if (existing != null)
            {
                return existing;
            }

            var created = factory();
            AssetDatabase.CreateAsset(created, path);
            return created;
        }

        private static T Required<T>(string path) where T : Object
        {
            var asset = AssetDatabase.LoadAssetAtPath<T>(path);
            if (asset == null)
            {
                throw new InvalidOperationException($"アセットが見つかりません: {path}");
            }

            return asset;
        }

        private static void EnsureFolder(string assetPath)
        {
            var full = Path.GetFullPath(assetPath);
            if (!Directory.Exists(full))
            {
                Directory.CreateDirectory(full);
            }
        }

        private static void WriteTextIfMissing(string assetPath, string content)
        {
            var full = Path.GetFullPath(assetPath);
            if (!File.Exists(full))
            {
                File.WriteAllText(full, content);
            }
        }
    }
}
