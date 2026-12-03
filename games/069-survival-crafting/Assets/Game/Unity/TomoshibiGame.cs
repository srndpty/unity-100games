#nullable enable
using System;
using System.Collections.Generic;
using Game.App;
using Game.Core;
using Game.Unity.Evidence;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace Game.Unity
{
    /// <summary>
    /// シーンの進行役。設定から <see cref="SurvivalFlow"/> を作り、物理キーごとの押下・解放とマウスのクリックを、起きた時刻つきの
    /// <see cref="Intent"/> にして渡す（022・035）。クリックは押した位置をパネルの座標で HUD の要素と照合して読む（046）。
    /// 毎フレーム、今の時刻で <see cref="SurvivalFlow.Advance"/> を呼ぶ。撮影中は実時間でも入力でも進めず、台本が Tick を進める。
    /// </summary>
    public sealed class TomoshibiGame : MonoBehaviour
    {
        private static TomoshibiSettings? _settingsOverride;

        [SerializeField] private TomoshibiSettings? _settings;
        [SerializeField] private PanelRenderer? _hudRenderer;
        [SerializeField] private Camera? _camera;
        [SerializeField] private TomoshibiStage? _stage;

        private readonly List<InputAction> _actions = new();
        private TomoshibiAudio? _audio;
        private TomoshibiHud? _hud;
        private TomoshibiIcons? _icons;
        private Font? _font;
        private SurvivalRun? _startView;
        private int _hudVersion = -1;
        private bool _quitCalled;

        /// <summary>入力の時刻と Flow の時計（<see cref="InputAction.CallbackContext.time"/> と同じ時計）。</summary>
        public static double Now => Time.realtimeSinceStartupAsDouble;

        /// <summary>終了の処理（PlayMode テストでは差し替えてエディタを閉じない）。</summary>
        public static Action QuitHandler { get; set; } = Application.Quit;

        public SurvivalFlow Flow { get; private set; } = null!;

        public TomoshibiSettings Settings => _settingsOverride ?? _settings!;

        public TomoshibiHud? Hud => _hud;

        public TomoshibiStage Stage => _stage!;

        public Camera ViewCamera => _camera!;

        /// <summary>タイトルと遊び方で描く、試合の始めの状態（シード 0。地図の採集物と開始位置はシードに依らない）。</summary>
        public SurvivalRun StartView => _startView!;

        /// <summary>PlayMode テスト用：シーンを読み直しても同じ設定を使う。</summary>
        public static void SetOverridesForTests(TomoshibiSettings? settings) => _settingsOverride = settings;

        /// <summary>Flow を作り直す（撮影・テスト）。</summary>
        public void Reinitialize()
        {
            Flow = CreateFlow();
            _audio?.SyncBaseline(Flow.Cues);
            Render();
        }

        /// <summary>試合のシードは起動時の値から試合ごとに進める（010）。撮影中は撮影のシード。</summary>
        private SurvivalFlow CreateFlow()
        {
            var flow = new SurvivalFlow(Settings.ToConfig(), EvidenceCapture.IsRunning ? EvidenceCapture.Seed : Environment.TickCount, Settings.ToFlowSettings());
            _startView = new SurvivalRun(flow.Rules, 0);
            return flow;
        }

        private void Awake()
        {
            if (_settings == null || _hudRenderer == null || _camera == null || _stage == null)
            {
                throw new InvalidOperationException("TomoshibiGame の SerializeField が未設定です。");
            }

            Settings.Validate();
            var stageError = _stage.Mismatch();
            if (stageError != null) { throw new InvalidOperationException("Stage が合いません：" + stageError); }

            Flow = CreateFlow();

            var source = GetComponent<AudioSource>();
            if (source == null) { source = gameObject.AddComponent<AudioSource>(); }
            _audio = new TomoshibiAudio(source);
            _audio.SyncBaseline(Flow.Cues);

            // 1 つの操作に割り当てた物理キーは、それぞれ別のアクションと番号にする（035・037・042）
            Bind(InputButton.Up, "<Keyboard>/w", "<Keyboard>/upArrow");
            Bind(InputButton.Down, "<Keyboard>/s", "<Keyboard>/downArrow");
            Bind(InputButton.Left, "<Keyboard>/a", "<Keyboard>/leftArrow");
            Bind(InputButton.Right, "<Keyboard>/d", "<Keyboard>/rightArrow");
            Bind(InputButton.Gather, "<Keyboard>/e");
            Bind(InputButton.Confirm, "<Keyboard>/enter", "<Keyboard>/numpadEnter");
            Bind(InputButton.Cancel, "<Keyboard>/escape", "<Keyboard>/space");
            for (var i = 0; i < SurvivalConfig.RecipeCount; i++)
            {
                var digit = (i + 1) % 10;
                BindCraft(i, $"<Keyboard>/{digit}", $"<Keyboard>/numpad{digit}");
            }

            BindMouse(false, "<Mouse>/leftButton");
            BindMouse(true, "<Mouse>/rightButton");
            foreach (var a in _actions) { a.Enable(); }

            var atlas = _stage.Things.Renderer.sharedMaterial.mainTexture as Texture2D;
            if (atlas == null) { throw new InvalidOperationException("タイル帳のテクスチャがありません。"); }
            _icons = new TomoshibiIcons(atlas);
            _font = Font.CreateDynamicFontFromOSFont(new[] { "Yu Gothic UI", "Yu Gothic", "Meiryo", "MS Gothic", "Arial" }, 32);
            _hudRenderer.RegisterUIReloadCallback(OnHudReloaded);
            Render();
        }

        private void OnDestroy()
        {
            foreach (var a in _actions) { a.Dispose(); }
            _actions.Clear();
            _audio?.Dispose();
            _icons?.Dispose();
            if (_font != null)
            {
                Destroy(_font);
                _font = null;
            }
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            // 撮影中はフォーカスで止めない（038）
            if (Flow == null || EvidenceCapture.IsRunning) { return; }
            Flow.OnFocusChanged(hasFocus, Now);
        }

        private void Update()
        {
            // 撮影中とテストで実時間を止めた間（timeScale 0）は時計で進めない（台本とテストが Tick を進める）
            if (!EvidenceCapture.IsRunning && Time.timeScale > 0f) { Flow.Advance(Now); }
            if (Flow.QuitRequested && !_quitCalled)
            {
                _quitCalled = true;
                QuitHandler();
            }

            Render();
        }

        /// <summary>今の Flow の状態を Stage・HUD・音・カメラへ反映する。</summary>
        public void Render()
        {
            if (Flow == null || _stage == null || _camera == null || _startView == null) { return; }
            var aspect = _camera.aspect > 0.1f ? _camera.aspect : 16f / 9f;
            _camera.orthographicSize = TomoshibiLayout.CameraSizeFor(aspect);
            _camera.transform.position = TomoshibiLayout.CameraPositionFor(aspect);
            _stage.Show(Flow, _startView);
            _hud?.Render(Flow);
            _audio?.PlayNew(Flow.Cues, Settings.Volume);
        }

        private void OnHudReloaded(PanelRenderer renderer, VisualElement root, int version)
        {
            if (_hud != null && _hudVersion == version) { return; }
            _hudVersion = version;
            _hud = new TomoshibiHud(root, _font, _icons!);

            // 作った直後に一度描き、UXML の初期状態を見せない
            _hud.Render(Flow);
        }

        /// <summary>画面の点をパネルの座標にする（y を反転、046）。</summary>
        public Vector2? PanelPoint(Vector2 screen)
        {
            var panel = _hud?.Root.panel;
            return panel == null ? (Vector2?)null : RuntimePanelUtils.ScreenToPanel(panel, new Vector2(screen.x, UnityEngine.Screen.height - screen.y));
        }

        /// <summary>パネルの点の画面の点（テストと撮影でクリックする位置）。</summary>
        public Vector2? ScreenOfPanel(Vector2 panelPoint)
        {
            var panel = _hud?.Root.panel;
            if (panel == null) { return null; }
            var a = RuntimePanelUtils.ScreenToPanel(panel, Vector2.zero);
            var b = RuntimePanelUtils.ScreenToPanel(panel, new Vector2(100f, 100f));
            var scale = (b - a) / 100f;
            var flipped = new Vector2((panelPoint.x - a.x) / scale.x, (panelPoint.y - a.y) / scale.y);
            return new Vector2(flipped.x, UnityEngine.Screen.height - flipped.y);
        }

        /// <summary>
        /// ボタンを押した：HUD のメニュー・枠・札なら意図にする（右は枠だけ、1 個捨てる）。フォーカスが戻った前後のクリック
        /// （ウィンドウを選び直すクリック）は捨てる（010。Flow も当てるときに確かめる）。
        /// </summary>
        public void PressAt(Vector2 screen, bool right, double time)
        {
            if (Flow == null || _hud == null || !Flow.AcceptsPointerAt(time) || PanelPoint(screen) is not { } p) { return; }
            if (_hud.HitTest(p, Flow, right) is not { } intent) { return; }
            Flow.Enqueue(WithTime(intent, time));
        }

        /// <summary>HUD が作った意図に、押した時刻を付け直す。</summary>
        private static Intent WithTime(Intent i, double time) => i.Kind switch
        {
            IntentKind.Craft => Intent.Craft(i.Index, time),
            IntentKind.Slot => Intent.Slot(i.Index, i.Item, i.Discard, time),
            IntentKind.Menu => Intent.Menu(i.Index, i.Version, time),
            _ => i.Pressed ? Intent.Press(i.Button, i.Key, time) : Intent.Release(i.Button, i.Key, time),
        };

        /// <summary>入力イベントが起きた時刻。今より後にはしない。</summary>
        private static double EventTime(InputAction.CallbackContext context) => Math.Min(context.time, Now);

        /// <summary>物理キーごとのアクション。押下と解放を、キーの番号と時刻を付けて意図にする。</summary>
        private void Bind(InputButton button, params string[] paths)
        {
            for (var k = 0; k < paths.Length; k++)
            {
                var key = k;
                var action = new InputAction($"{button}_{paths[k]}", InputActionType.Button, paths[k]);
                action.performed += context =>
                {
                    if (Flow == null || EvidenceCapture.IsRunning) { return; }
                    Flow.Enqueue(Intent.Press(button, key, EventTime(context)));
                };
                action.canceled += context =>
                {
                    if (Flow == null || EvidenceCapture.IsRunning) { return; }
                    Flow.Enqueue(Intent.Release(button, key, EventTime(context)));
                };
                _actions.Add(action);
            }
        }

        /// <summary>数字キーのクラフト。押した瞬間だけ意図にする。</summary>
        private void BindCraft(int recipe, params string[] paths)
        {
            foreach (var path in paths)
            {
                var action = new InputAction($"Craft{recipe}_{path}", InputActionType.Button, path);
                action.performed += context =>
                {
                    if (Flow == null || EvidenceCapture.IsRunning) { return; }
                    Flow.Enqueue(Intent.Craft(recipe, EventTime(context)));
                };
                _actions.Add(action);
            }
        }

        private void BindMouse(bool right, string path)
        {
            var action = new InputAction(right ? "Mouse_Right" : "Mouse_Left", InputActionType.Button, path);
            action.performed += context =>
            {
                if (Flow == null || EvidenceCapture.IsRunning || context.control.device is not Mouse { added: true } mouse) { return; }
                PressAt(mouse.position.ReadValue(), right, EventTime(context));
            };
            _actions.Add(action);
        }
    }
}
