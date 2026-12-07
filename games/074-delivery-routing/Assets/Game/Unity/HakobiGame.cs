#nullable enable
using System;
using System.Collections.Generic;
using Game.App;
using Game.Unity.Evidence;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace Game.Unity
{
    /// <summary>
    /// シーンの進行役。設定から <see cref="RoutingFlow"/> を作り、キーの押下とクリックを、起きた時刻つきの <see cref="Intent"/> にして渡す。
    /// 左クリックは押した位置をパネルの座標で HUD の要素と照合する（046）。右クリックは計画の画面で末尾を外す。
    /// 毎フレーム、意図を当ててから再生の時計を進める（<see cref="RoutingFlow.Advance"/>）。撮影中は実時間でも入力でも進めず、台本が Tick を進める。
    /// </summary>
    public sealed class HakobiGame : MonoBehaviour
    {
        private static int? _seedOverride;
        private static HakobiSettings? _settingsOverride;

        [SerializeField] private HakobiSettings? _settings;
        [SerializeField] private PanelRenderer? _hudRenderer;
        [SerializeField] private Camera? _camera;
        [SerializeField] private HakobiStage? _stage;

        private readonly List<InputAction> _actions = new();
        private HakobiAudio? _audio;
        private HakobiHud? _hud;
        private Font? _font;
        private int _hudVersion = -1;
        private bool _quitCalled;

        /// <summary>入力の時刻と Flow のフォーカスの時計（<see cref="InputAction.CallbackContext.time"/> と同じ時計）。</summary>
        public static double Now => Time.realtimeSinceStartupAsDouble;

        /// <summary>終了の処理（PlayMode テストでは差し替えてエディタを閉じない）。</summary>
        public static Action QuitHandler { get; set; } = Application.Quit;

        public RoutingFlow Flow { get; private set; } = null!;

        public HakobiSettings Settings => _settingsOverride ?? _settings!;

        public HakobiHud? Hud => _hud;

        public HakobiStage Stage => _stage!;

        public Camera ViewCamera => _camera!;

        /// <summary>PlayMode テスト用：シーンを読み直しても同じ最初のシード・設定を使う。</summary>
        public static void SetOverridesForTests(int? firstSeed, HakobiSettings? settings)
        {
            _seedOverride = firstSeed;
            _settingsOverride = settings;
        }

        /// <summary>最初のシードを差し替えて Flow を作り直す（撮影・テスト）。</summary>
        public void Reinitialize(int firstSeed)
        {
            Flow = CreateFlow(firstSeed);
            _audio?.SyncBaseline(Flow.Cues);
            Render();
        }

        private RoutingFlow CreateFlow(int seed) => new(Settings.ToConfig(), seed, Settings.ToFlowSettings());

        private void Awake()
        {
            if (_settings == null || _hudRenderer == null || _camera == null || _stage == null)
            {
                throw new InvalidOperationException("HakobiGame の SerializeField が未設定です。");
            }

            Settings.Validate();
            var stageError = _stage.Mismatch();
            if (stageError != null) { throw new InvalidOperationException("Stage が合いません：" + stageError); }

            // 撮影中は固定のシード。ふだんは起動時の値から試合ごとに進める（010）
            var seed = EvidenceCapture.IsRunning ? EvidenceCapture.Seed : _seedOverride ?? (Environment.TickCount & int.MaxValue);
            Flow = CreateFlow(seed);

            var source = GetComponent<AudioSource>();
            if (source == null) { source = gameObject.AddComponent<AudioSource>(); }
            _audio = new HakobiAudio(source);
            _audio.SyncBaseline(Flow.Cues);

            Bind(InputKey.Up, 0, "<Keyboard>/upArrow", "<Keyboard>/w");
            Bind(InputKey.Down, 0, "<Keyboard>/downArrow", "<Keyboard>/s");
            Bind(InputKey.Confirm, 0, "<Keyboard>/enter", "<Keyboard>/numpadEnter");
            Bind(InputKey.Back, 0, "<Keyboard>/escape");
            for (var v = 0; v < 4; v++) { Bind(InputKey.Vehicle, v, $"<Keyboard>/{v + 1}", $"<Keyboard>/numpad{v + 1}"); }
            Bind(InputKey.RemoveLast, 0, "<Keyboard>/backspace", "<Keyboard>/delete");
            Bind(InputKey.Skip, 0, "<Keyboard>/space");
            Bind(InputKey.NextView, 0, "<Keyboard>/tab");
            BindEditKeys();
            BindMouse();
            foreach (var a in _actions) { a.Enable(); }

            _font = Font.CreateDynamicFontFromOSFont(new[] { "Yu Gothic UI", "Yu Gothic", "Meiryo", "MS Gothic", "Arial" }, 32);
            _hudRenderer.RegisterUIReloadCallback(OnHudReloaded);
            Render();
        }

        private void OnDestroy()
        {
            foreach (var a in _actions) { a.Dispose(); }
            _actions.Clear();
            _audio?.Dispose();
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
            // 撮影中とテストで実時間を止めた間（timeScale 0）は時計で進めない（台本とテストが Tick を進める）。意図はいつも当てる
            if (!EvidenceCapture.IsRunning)
            {
                if (Time.timeScale > 0f) { Flow.Advance(Time.unscaledDeltaTime); }
                else { Flow.FlushIntents(); }
            }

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
            if (Flow == null || _stage == null || _camera == null) { return; }
            var aspect = _camera.aspect > 0.1f ? _camera.aspect : 16f / 9f;
            _camera.orthographicSize = HakobiLayout.CameraSizeFor(aspect);
            _camera.transform.position = HakobiLayout.CameraPositionFor(aspect);
            _stage.Show(Flow);
            _hud?.Render(Flow, PanelOfWorld, LayoutKey());
            _audio?.PlayNew(Flow.Cues, Settings.Volume);
        }

        private static int LayoutKey() => (Screen.width * 8192) + Screen.height;

        private void OnHudReloaded(PanelRenderer renderer, VisualElement root, int version)
        {
            if (_hud != null && _hudVersion == version) { return; }
            _hudVersion = version;
            _hud = new HakobiHud(root, _font, Flow.Map.SiteCount);

            // 作った直後に一度描き、UXML の初期状態を見せない
            _hud.Render(Flow, PanelOfWorld, LayoutKey());
        }

        /// <summary>画面の点をパネルの座標にする（y を反転、046）。</summary>
        public Vector2? PanelPoint(Vector2 screen)
        {
            var panel = _hud?.Root.panel;
            return panel == null ? (Vector2?)null : RuntimePanelUtils.ScreenToPanel(panel, new Vector2(screen.x, Screen.height - screen.y));
        }

        /// <summary>ワールドの点のパネルの座標（拠点の名前を置く位置）。</summary>
        public Vector2? PanelOfWorld(Vector3 world) => _camera == null ? null : PanelPoint(_camera.WorldToScreenPoint(world));

        /// <summary>パネルの点の画面の点（テストと撮影でクリックする位置）。</summary>
        public Vector2? ScreenOfPanel(Vector2 panelPoint)
        {
            var panel = _hud?.Root.panel;
            if (panel == null) { return null; }
            var a = RuntimePanelUtils.ScreenToPanel(panel, Vector2.zero);
            var b = RuntimePanelUtils.ScreenToPanel(panel, new Vector2(100f, 100f));
            var scale = (b - a) / 100f;
            var flipped = new Vector2((panelPoint.x - a.x) / scale.x, (panelPoint.y - a.y) / scale.y);
            return new Vector2(flipped.x, Screen.height - flipped.y);
        }

        /// <summary>HUD のボタンの中心の画面の点（見えていなければ null）。</summary>
        public Vector2? ScreenOfButton(PickTarget target, int value, int index = 0)
        {
            if (_hud == null) { return null; }
            var r = _hud.ButtonBounds(target, value, index);
            return r.width <= 0f ? null : ScreenOfPanel(r.center);
        }

        /// <summary>メニューの行の中心の画面の点。</summary>
        public Vector2? ScreenOfMenuRow(int row)
        {
            if (_hud == null) { return null; }
            var r = _hud.MenuRowBounds(Flow.Screen, row);
            return r.width <= 0f ? null : ScreenOfPanel(r.center);
        }

        /// <summary>左クリック：HUD のボタン・メニューの行なら意図にする。</summary>
        public void ClickAt(Vector2 screen, double time)
        {
            if (Flow == null || _hud == null || PanelPoint(screen) is not { } p) { return; }
            if (_hud.HitTest(p, Flow, time) is { } intent) { Flow.Enqueue(intent); }
        }

        /// <summary>右クリック：計画の画面で選んだ車両の末尾を外す（押した時点の版を持つ）。</summary>
        public void RightClickAt(double time)
        {
            if (Flow == null || Flow.Screen != FlowScreen.Planning) { return; }
            Flow.Enqueue(Intent.Pick(PickTarget.RemoveLast, 0, Flow.PickVersion, time));
        }

        /// <summary>入力イベントが起きた時刻。今より後にはしない。</summary>
        private static double EventTime(InputAction.CallbackContext context) => Math.Min(context.time, Now);

        /// <summary>物理キーごとのアクション（035・037）。押した瞬間だけ、時刻を付けて意図にする。</summary>
        private void Bind(InputKey key, int value, params string[] paths)
        {
            foreach (var path in paths)
            {
                var action = new InputAction($"{key}{value}_{path}", InputActionType.Button, path);
                action.performed += context =>
                {
                    if (Flow == null || EvidenceCapture.IsRunning) { return; }
                    Flow.Enqueue(Intent.KeyPress(key, value, EventTime(context)));
                };
                _actions.Add(action);
            }
        }

        /// <summary>Ctrl+Z（Shift 付きならやり直す）と Ctrl+Y。Ctrl を押していない Z・Y は何もしない。</summary>
        private void BindEditKeys()
        {
            var z = new InputAction("Undo_z", InputActionType.Button, "<Keyboard>/z");
            z.performed += context =>
            {
                if (Flow == null || EvidenceCapture.IsRunning || context.control.device is not Keyboard k || !k.ctrlKey.isPressed) { return; }
                Flow.Enqueue(Intent.KeyPress(k.shiftKey.isPressed ? InputKey.Redo : InputKey.Undo, 0, EventTime(context)));
            };
            _actions.Add(z);
            var y = new InputAction("Redo_y", InputActionType.Button, "<Keyboard>/y");
            y.performed += context =>
            {
                if (Flow == null || EvidenceCapture.IsRunning || context.control.device is not Keyboard k || !k.ctrlKey.isPressed) { return; }
                Flow.Enqueue(Intent.KeyPress(InputKey.Redo, 0, EventTime(context)));
            };
            _actions.Add(y);
        }

        private void BindMouse()
        {
            var left = new InputAction("Mouse_left", InputActionType.Button, "<Mouse>/leftButton");
            left.performed += context =>
            {
                if (Flow == null || EvidenceCapture.IsRunning || context.control.device is not Mouse { added: true } mouse) { return; }
                ClickAt(mouse.position.ReadValue(), EventTime(context));
            };
            _actions.Add(left);
            var right = new InputAction("Mouse_right", InputActionType.Button, "<Mouse>/rightButton");
            right.performed += context =>
            {
                if (Flow == null || EvidenceCapture.IsRunning) { return; }
                RightClickAt(EventTime(context));
            };
            _actions.Add(right);
        }
    }
}
