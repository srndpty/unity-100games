#nullable enable
using System;
using System.IO;
using Game.Core;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace Game.Unity.Editor
{
    /// <summary>
    /// こまねずみ食堂の絵・Stage Prefab・UI 設定・シーンを作り、検証する。既にある Prefab と設定アセットは、
    /// Stage の照合（Mismatch）を通る限り上書きしない（手で調整した値を残す）。
    /// 実行：<c>unity run games/063-restaurant -- -executeMethod Game.Unity.Editor.KomaSceneBuilder.Build</c>
    /// </summary>
    public static class KomaSceneBuilder
    {
        public const string ScenePath = "Assets/Scenes/Komanezumi.unity";
        private const string UnityRoot = "Assets/Game/Unity/";
        private const string ArtRoot = KomaArtGenerator.ArtDir;
        private const string PrefabPath = UnityRoot + "Prefabs/KomaStage.prefab";
        private const string Prefix = "Koma";

        [MenuItem("Game/Rebuild Komanezumi Scene")]
        public static void Build()
        {
            KomaArtGenerator.GenerateIfMissing();
            EnsureFolder(UnityRoot + "Prefabs");
            EnsureFolder(UnityRoot + "UI");
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) == null && AssetDatabase.LoadAssetAtPath<SceneAsset>("Assets/Scenes/SampleScene.unity") != null)
            {
                var error = AssetDatabase.MoveAsset("Assets/Scenes/SampleScene.unity", ScenePath);
                if (!string.IsNullOrEmpty(error)) { throw new InvalidOperationException(error); }
            }

            WriteTextIfMissing(UnityRoot + "UI/KomaTheme.tss", "@import url(\"unity-theme://default\");\n");
            WriteTextIfMissing(
                UnityRoot + "UI/Hud.uxml",
                "<ui:UXML xmlns:ui=\"UnityEngine.UIElements\">\n    <ui:VisualElement name=\"hud\" style=\"flex-grow: 1; position: absolute; left: 0; right: 0; top: 0; bottom: 0;\" />\n</ui:UXML>\n");
            AssetDatabase.Refresh();

            LoadOrCreate(KomaBuildCheck.SettingsPath, ScriptableObject.CreateInstance<KomaSettings>);
            var check = KomaBuildCheck.Check();
            if (check != null) { throw new InvalidOperationException(check); }
            BuildStagePrefab();
            LoadOrCreate(UnityRoot + "UI/KomaPanelSettings.asset", () =>
            {
                var ps = ScriptableObject.CreateInstance<PanelSettings>();
                ps.themeStyleSheet = Required<ThemeStyleSheet>(UnityRoot + "UI/KomaTheme.tss");
                ps.scaleMode = PanelScaleMode.ScaleWithScreenSize;
                ps.referenceResolution = new Vector2Int(1920, 1080);
                ps.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
                ps.match = 1f;
                return ps;
            });
            AssetDatabase.SaveAssets();

            // シーンを開いてからアセットを読む（OpenScene のアンロードで参照が切れるのを防ぐ）。
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var settings = Required<KomaSettings>(KomaBuildCheck.SettingsPath);
            var panelSettings = Required<PanelSettings>(UnityRoot + "UI/KomaPanelSettings.asset");
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.name.StartsWith(Prefix, StringComparison.Ordinal) || root.GetComponent<KomaGame>() != null || root.GetComponent<KomaStage>() != null)
                {
                    Object.DestroyImmediate(root);
                }
            }

            var stageObj = (GameObject)PrefabUtility.InstantiatePrefab(Required<GameObject>(PrefabPath));
            var stage = stageObj.GetComponent<KomaStage>();
            var mismatch = stage.Mismatch();
            if (mismatch != null) { throw new InvalidOperationException("KomaStage: " + mismatch); }

            var camera = Object.FindAnyObjectByType<Camera>();
            if (camera == null)
            {
                var camObj = new GameObject("Main Camera") { tag = "MainCamera" };
                camera = camObj.AddComponent<Camera>();
            }

            camera.orthographic = true;
            camera.orthographicSize = KomaLayout.CameraSize;
            camera.transform.position = KomaLayout.CameraPosition;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.10f, 0.07f, 0.06f, 1f);

            var gameObj = new GameObject(Prefix + "Game");
            var hud = gameObj.AddComponent<PanelRenderer>();
            hud.panelSettings = panelSettings;
            hud.visualTreeAsset = Required<VisualTreeAsset>(UnityRoot + "UI/Hud.uxml");
            var game = gameObj.AddComponent<KomaGame>();
            var so = new SerializedObject(game);
            so.FindProperty("_settings").objectReferenceValue = settings;
            so.FindProperty("_hudRenderer").objectReferenceValue = hud;
            so.FindProperty("_camera").objectReferenceValue = camera;
            so.FindProperty("_stage").objectReferenceValue = stage;
            so.ApplyModifiedPropertiesWithoutUndo();
            gameObj.AddComponent<KomaCaptureScenario>();

            EditorSceneManager.SaveScene(scene);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            PlayerSettings.companyName = "100games";
            PlayerSettings.productName = "KomanezumiDiner";
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 720;
            PlayerSettings.resizableWindow = false;
            AssetDatabase.SaveAssets();

            var games = 0;
            var stages = 0;
            foreach (var r in scene.GetRootGameObjects())
            {
                if (r.GetComponent<KomaGame>() != null) { games++; }
                if (r.GetComponent<KomaStage>() != null) { stages++; }
            }

            if (games != 1 || stages != 1) { throw new InvalidOperationException($"KomaGame が {games}・KomaStage が {stages} です。"); }
            Debug.Log("[KomaSceneBuilder] シーンを作り、検証しました。");
            if (Application.isBatchMode) { EditorApplication.Exit(0); }
        }

        private static void BuildStagePrefab()
        {
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (existing != null && existing.GetComponent<KomaStage>()?.Mismatch() == null) { return; }
            var root = new GameObject("KomaStage");
            try
            {
                var stage = root.AddComponent<KomaStage>();
                var layout = KomaLayout.Layout;
                var customers = new Object[DinerConfig.TypeCount];
                var dishes = new Object[DinerConfig.TypeCount];
                for (var k = 0; k < DinerConfig.TypeCount; k++)
                {
                    customers[k] = Required<Sprite>(ArtRoot + KomaArtGenerator.CustomerFile((CustomerKind)k));
                    dishes[k] = Required<Sprite>(ArtRoot + KomaArtGenerator.DishFile((CustomerKind)k));
                }

                var bubbles = new Object[KomaStage.BubbleKinds];
                for (var b = 0; b < bubbles.Length; b++) { bubbles[b] = Required<Sprite>(ArtRoot + KomaArtGenerator.BubbleFile((KomaStage.BubbleKind)b)); }
                var digits = new Object[KomaHud.TaskCards];
                for (var i = 0; i < digits.Length; i++) { digits[i] = Required<Sprite>(ArtRoot + KomaArtGenerator.DigitFile(i + 1)); }
                var dirty = Required<Sprite>(ArtRoot + KomaArtGenerator.DirtyFile);
                var gauge = Required<Sprite>(ArtRoot + KomaArtGenerator.GaugeFile);
                var ring = Required<Sprite>(ArtRoot + KomaArtGenerator.RingFile);
                var person = (Sprite)customers[0];
                var dish = (Sprite)dishes[0];

                var floor = Sprite(root.transform, "Floor", Required<Sprite>(ArtRoot + KomaArtGenerator.FloorFile), Vector3.zero, KomaStage.FloorOrder, true);

                // 席
                var tablesRoot = Child(root.transform, "Tables");
                var n = layout.Tables.Count;
                var seats = new Object[n * KomaStage.MaxPartySize];
                var tableDishes = new Object[n];
                var tableDirty = new Object[n];
                var bubblesR = new Object[n];
                var tBacks = new Object[n];
                var tFills = new Object[n];
                for (var t = 0; t < n; t++)
                {
                    var holder = Child(tablesRoot, $"Table_{KomaHud.TableName(t)}");
                    var at = KomaStage.TableCenter(t);
                    for (var k = 0; k < KomaStage.MaxPartySize; k++)
                    {
                        var s = Sprite(holder, "Guest" + k, person, KomaStage.SeatPosition(t, k), KomaStage.PersonOrder, false);
                        s.transform.localScale = Vector3.one * KomaStage.PersonScale;
                        seats[(t * KomaStage.MaxPartySize) + k] = s;
                    }

                    var d = Sprite(holder, "Dish", dish, at, KomaStage.DishOrder, false);
                    d.transform.localScale = Vector3.one * KomaStage.DishScale;
                    tableDishes[t] = d;
                    var dd = Sprite(holder, "Dirty", dirty, at, KomaStage.DirtyOrder, false);
                    dd.transform.localScale = Vector3.one * KomaStage.DishScale;
                    tableDirty[t] = dd;
                    var bb = Sprite(holder, "Bubble", (Sprite)bubbles[0], KomaStage.TableBubble(t), KomaStage.BubbleOrder, false);
                    bb.transform.localScale = Vector3.one * 0.7f;
                    bubblesR[t] = bb;
                    (tBacks[t], tFills[t]) = Gauge(holder, gauge, KomaStage.TableGauge(t));
                }

                // 行列
                var queueRoot = Child(root.transform, "Queue");
                var q = layout.QueueSlots.Count;
                var people = new Object[q * KomaStage.MaxPartySize];
                var qBacks = new Object[q];
                var qFills = new Object[q];
                var rings = new Object[q];
                for (var s = 0; s < q; s++)
                {
                    var holder = Child(queueRoot, "Slot" + s);
                    for (var k = 0; k < KomaStage.MaxPartySize; k++)
                    {
                        var p = Sprite(holder, "Guest" + k, person, KomaStage.QueuePerson(s, k), KomaStage.PersonOrder, false);
                        p.transform.localScale = Vector3.one * KomaStage.QueuePersonScale;
                        people[(s * KomaStage.MaxPartySize) + k] = p;
                    }

                    (qBacks[s], qFills[s]) = Gauge(holder, gauge, KomaStage.QueueGauge(s));
                    var r = Sprite(holder, "Ring", ring, KomaStage.QueueCenter(s), KomaStage.RingOrder, false);
                    r.transform.localScale = new Vector3(1.9f, 1f, 1f);
                    r.color = new Color(1f, 0.85f, 0.25f, 1f);
                    rings[s] = r;
                }

                // 料理口
                var passRoot = Child(root.transform, "Pass");
                var passes = new Object[layout.PassSlots.Count];
                for (var s = 0; s < passes.Length; s++)
                {
                    var p = Sprite(passRoot, "Dish" + s, dish, KomaStage.PassCenter(s), KomaStage.DishOrder, false);
                    p.transform.localScale = Vector3.one * KomaStage.DishScale;
                    passes[s] = p;
                }

                // 給仕・案内中の組・料理人
                var staff = Child(root.transform, "Staff");
                var start = KomaLayout.World(layout.Nodes[DinerLayout.HostNode]);
                var waiter = Sprite(staff, "Waiter", Required<Sprite>(ArtRoot + KomaArtGenerator.WaiterFile), start, KomaStage.StaffOrder, true);
                var hand = Sprite(staff, "Hand", dish, start + KomaStage.HandOffset, KomaStage.HandOrder, false);
                hand.transform.localScale = Vector3.one * 0.55f;
                var escort = new Object[KomaStage.MaxPartySize];
                for (var k = 0; k < escort.Length; k++)
                {
                    var e = Sprite(staff, "Escort" + k, person, start + KomaStage.EscortOffset(k), KomaStage.PersonOrder, false);
                    e.transform.localScale = Vector3.one * KomaStage.PersonScale;
                    escort[k] = e;
                }

                var chef = Sprite(staff, "Chef", Required<Sprite>(ArtRoot + KomaArtGenerator.ChefFile), KomaStage.ChefCenter, KomaStage.StaffOrder, true);
                var pot = Sprite(staff, "Pot", Required<Sprite>(ArtRoot + KomaArtGenerator.PotFile), KomaStage.PotCenter, KomaStage.DishOrder, false);
                pot.transform.localScale = Vector3.one * 0.8f;
                var (cookBack, cookFill) = Gauge(staff, gauge, KomaStage.CookGauge);

                // 予約の番号札と、指している物の枠
                var markersRoot = Child(root.transform, "Markers");
                var markers = new Object[KomaHud.TaskCards];
                for (var i = 0; i < markers.Length; i++)
                {
                    var m = Sprite(markersRoot, "Marker" + (i + 1), (Sprite)digits[i], Vector3.zero, KomaStage.MarkerOrder, false);
                    m.transform.localScale = Vector3.one * 0.6f;
                    markers[i] = m;
                }

                var hover = Sprite(root.transform, "Hover", ring, Vector3.zero, KomaStage.RingOrder, false);
                hover.color = new Color(1f, 1f, 1f, 0.75f);

                var so = new SerializedObject(stage);
                so.FindProperty("_floor").objectReferenceValue = floor;
                Assign(so.FindProperty("_seats"), seats);
                Assign(so.FindProperty("_tableDishes"), tableDishes);
                Assign(so.FindProperty("_tableDirty"), tableDirty);
                Assign(so.FindProperty("_tableBubbles"), bubblesR);
                Assign(so.FindProperty("_tableGaugeBacks"), tBacks);
                Assign(so.FindProperty("_tableGaugeFills"), tFills);
                Assign(so.FindProperty("_queuePeople"), people);
                Assign(so.FindProperty("_queueGaugeBacks"), qBacks);
                Assign(so.FindProperty("_queueGaugeFills"), qFills);
                Assign(so.FindProperty("_queueRings"), rings);
                Assign(so.FindProperty("_passDishes"), passes);
                Assign(so.FindProperty("_escort"), escort);
                so.FindProperty("_waiter").objectReferenceValue = waiter;
                so.FindProperty("_hand").objectReferenceValue = hand;
                so.FindProperty("_chef").objectReferenceValue = chef;
                so.FindProperty("_pot").objectReferenceValue = pot;
                so.FindProperty("_cookBack").objectReferenceValue = cookBack;
                so.FindProperty("_cookFill").objectReferenceValue = cookFill;
                Assign(so.FindProperty("_markers"), markers);
                so.FindProperty("_hover").objectReferenceValue = hover;
                Assign(so.FindProperty("_customerSprites"), customers);
                Assign(so.FindProperty("_dishSprites"), dishes);
                Assign(so.FindProperty("_bubbleSprites"), bubbles);
                Assign(so.FindProperty("_digitSprites"), digits);
                so.FindProperty("_dirtySprite").objectReferenceValue = dirty;
                so.ApplyModifiedPropertiesWithoutUndo();
                var mismatch = stage.Mismatch();
                if (mismatch != null) { throw new InvalidOperationException("KomaStage を作れません: " + mismatch); }
                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        private static (SpriteRenderer Back, SpriteRenderer Fill) Gauge(Transform parent, Sprite gauge, Vector3 at)
        {
            var back = Sprite(parent, "GaugeBack", gauge, at, KomaStage.GaugeOrder, false);
            back.transform.localScale = new Vector3(KomaStage.GaugeWidth + 0.06f, KomaStage.GaugeHeight + 0.06f, 1f);
            back.color = new Color(0.12f, 0.1f, 0.1f, 0.85f);
            var fill = Sprite(parent, "GaugeFill", gauge, at, KomaStage.GaugeOrder + 1, false);
            fill.transform.localScale = new Vector3(KomaStage.GaugeWidth, KomaStage.GaugeHeight, 1f);
            return (back, fill);
        }

        private static Transform Child(Transform parent, string name)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            return t;
        }

        private static SpriteRenderer Sprite(Transform parent, string name, Sprite sprite, Vector3 position, int order, bool enabled)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = position;
            var r = go.AddComponent<SpriteRenderer>();
            r.sprite = sprite;
            r.sortingOrder = order;
            r.enabled = enabled;
            return r;
        }

        private static void Assign(SerializedProperty prop, Object[] values)
        {
            prop.arraySize = values.Length;
            for (var i = 0; i < values.Length; i++) { prop.GetArrayElementAtIndex(i).objectReferenceValue = values[i]; }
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

        private static T Required<T>(string path)
            where T : Object
        {
            var asset = AssetDatabase.LoadAssetAtPath<T>(path);
            return asset != null ? asset : throw new InvalidOperationException($"アセットがありません: {path}");
        }

        private static void WriteTextIfMissing(string path, string text)
        {
            if (File.Exists(path)) { return; }
            File.WriteAllText(path, text);
            AssetDatabase.ImportAsset(path);
        }

        private static void EnsureFolder(string path)
        {
            path = path.TrimEnd('/');
            if (AssetDatabase.IsValidFolder(path)) { return; }
            var slash = path.LastIndexOf('/');
            var parent = path.Substring(0, slash);
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, path.Substring(slash + 1));
        }
    }
}
