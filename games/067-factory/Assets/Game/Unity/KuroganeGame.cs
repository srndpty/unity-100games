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
    /// シーンの進行役。設定から <see cref="FactoryFlow"/> を作り、キーの押下とマウスを、起きた時刻つきの <see cref="Intent"/> にして渡す（022）。
    /// 左ボタンを押した所が HUD ならボタン・メニューの照合（パネルの座標、046）。地図の上なら左右のボタンのドラッグを、道具・向きのキーと同じ
    /// 時刻付きの意図の列で Flow へ送る（押した時点の道具と向きは Flow が覚える、065）。HUD の上で離すと取り消し（地図の外で離したのと同じ）。
    /// 毎フレーム、今の時刻で <see cref="FactoryFlow.Advance"/> を呼ぶ。撮影中は実時間でも入力でも進めず、台本が Tick を進める。
    /// </summary>
    public sealed class KuroganeGame : MonoBehaviour
    {
        private static KuroganeSettings? _settingsOverride;

        [SerializeField] private KuroganeSettings? _settings;
        [SerializeField] private PanelRenderer? _hudRenderer;
        [SerializeField] private Camera? _camera;
        [SerializeField] private KuroganeStage? _stage;

        private readonly List<InputAction> _actions = new();
        private KuroganeAudio? _audio;
        private KuroganeHud? _hud;
        private Font? _font;
        private int _hudVersion = -1;
        private bool _quitCalled;
        private int _dragVersion = -1;
        private PointerButton _dragButton;
        private FactoryReport? _report;
        private (int Serial, long Ticks, int Edits) _reportKey = (-1, -1, -1);

        /// <summary>入力の時刻と Flow の時計（<see cref="InputAction.CallbackContext.time"/> と同じ時計）。</summary>
        public static double Now => Time.realtimeSinceStartupAsDouble;

        /// <summary>終了の処理（PlayMode テストでは差し替えてエディタを閉じない）。</summary>
        public static Action QuitHandler { get; set; } = Application.Quit;

        public FactoryFlow Flow { get; private set; } = null!;

        public KuroganeSettings Settings => _settingsOverride ?? _settings!;

        public KuroganeHud? Hud => _hud;

        public KuroganeStage Stage => _stage!;

        public Camera ViewCamera => _camera!;

        /// <summary>マウスの下のマス（地図の外・試合の画面で HUD の上は −1）。</summary>
        public int Pointer { get; private set; } = -1;

        /// <summary>今の計測（試合がなければ null）。Tick・試合・建設が変わったときだけ作り直す。</summary>
        public FactoryReport? Report => _report;

        /// <summary>PlayMode テスト用：シーンを読み直しても同じ設定を使う。</summary>
        public static void SetOverridesForTests(KuroganeSettings? settings) => _settingsOverride = settings;

        /// <summary>Flow を作り直す（撮影・テスト）。</summary>
        public void Reinitialize()
        {
            Flow = CreateFlow();
            _dragVersion = -1;
            _reportKey = (-1, -1, -1);
            _audio?.SyncBaseline(Flow.Cues);
            Render();
        }

        private FactoryFlow CreateFlow() => new(Settings.ToConfig(), Settings.ToFlowSettings());

        private void Awake()
        {
            if (_settings == null || _hudRenderer == null || _camera == null || _stage == null)
            {
                throw new InvalidOperationException("KuroganeGame の SerializeField が未設定です。");
            }

            Settings.Validate();
            var stageError = _stage.Mismatch();
            if (stageError != null) { throw new InvalidOperationException("Stage が合いません：" + stageError); }

            // 乱数を使わないので、撮影中も同じ設定から作るだけで毎回同じ画面になる
            Flow = CreateFlow();

            var source = GetComponent<AudioSource>();
            if (source == null) { source = gameObject.AddComponent<AudioSource>(); }
            _audio = new KuroganeAudio(source);
            _audio.SyncBaseline(Flow.Cues);

            Bind(InputKey.Up, "<Keyboard>/upArrow", "<Keyboard>/w");
            Bind(InputKey.Down, "<Keyboard>/downArrow", "<Keyboard>/s");
            Bind(InputKey.Confirm, "<Keyboard>/enter", "<Keyboard>/numpadEnter");
            Bind(InputKey.Cancel, "<Keyboard>/escape");
            Bind(InputKey.Stop, "<Keyboard>/space");
            Bind(InputKey.Normal, "<Keyboard>/f1");
            Bind(InputKey.Fast, "<Keyboard>/f2");
            Bind(InputKey.Tool1, "<Keyboard>/1", "<Keyboard>/numpad1");
            Bind(InputKey.Tool2, "<Keyboard>/2", "<Keyboard>/numpad2");
            Bind(InputKey.Tool3, "<Keyboard>/3", "<Keyboard>/numpad3");
            Bind(InputKey.Tool4, "<Keyboard>/4", "<Keyboard>/numpad4");
            Bind(InputKey.Tool5, "<Keyboard>/5", "<Keyboard>/numpad5");
            Bind(InputKey.Rotate, "<Keyboard>/r");
            Bind(InputKey.Overlay, "<Keyboard>/tab");
            BindMouse(PointerButton.Left, "<Mouse>/leftButton");
            BindMouse(PointerButton.Right, "<Mouse>/rightButton");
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
            if (!hasFocus) { _dragVersion = -1; }
            Flow.OnFocusChanged(hasFocus, Now);
        }

        private void Update()
        {
            if (!EvidenceCapture.IsRunning && Mouse.current is { added: true } mouse) { MoveTo(mouse.position.ReadValue()); }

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
            if (Flow == null || _stage == null || _camera == null) { return; }
            var aspect = _camera.aspect > 0.1f ? _camera.aspect : 16f / 9f;
            _camera.orthographicSize = KuroganeLayout.CameraSizeFor(aspect);
            _camera.transform.position = KuroganeLayout.CameraPositionFor(aspect);
            UpdateReport();
            _stage.Show(Flow, Pointer, _report);
            _hud?.Render(Flow, Pointer, _report);
            _audio?.PlayNew(Flow.Cues, Settings.Volume);
        }

        private void UpdateReport()
        {
            var run = Flow.Run;
            if (run == null)
            {
                _report = null;
                _reportKey = (-1, -1, -1);
                return;
            }

            var key = (Flow.Serial, run.Ticks, run.Edits);
            if (key == _reportKey) { return; }
            _reportKey = key;
            _report = run.Report();
        }

        private void OnHudReloaded(PanelRenderer renderer, VisualElement root, int version)
        {
            if (_hud != null && _hudVersion == version) { return; }
            _hudVersion = version;
            _hud = new KuroganeHud(root, _font);

            // 作った直後に一度描き、UXML の初期状態を見せない
            UpdateReport();
            _hud.Render(Flow, Pointer, _report);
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

        /// <summary>マスの中心の画面の点（テストと撮影でドラッグする位置）。</summary>
        public Vector2 ScreenOfCell(int cell) => _camera!.WorldToScreenPoint(KuroganeLayout.CellCenter(Flow.Rules.Map, cell));

        /// <summary>画面の点が指すマス（試合の画面で HUD の上・地図の外なら −1）。</summary>
        public int CellAt(Vector2 screen)
        {
            if (_camera == null) { return -1; }
            if (_hud != null && Flow.Screen == FlowScreen.Playing && PanelPoint(screen) is { } p && _hud.IsOverHud(p)) { return -1; }
            return KuroganeLayout.CellAt(Flow.Rules.Map, _camera.ScreenToWorldPoint(new Vector3(screen.x, screen.y, 10f)));
        }

        /// <summary>
        /// ボタンを押した：左で HUD ならボタン・メニュー、地図の上ならドラッグを始める。ドラッグ中（押したボタンを離すまで）は、
        /// 別のボタンの押下を HUD も含めて無視する（ドラッグは最初に押したボタンが持つ。Flow も同じ規則で守る）。
        /// </summary>
        public void PressAt(Vector2 screen, PointerButton button, double time)
        {
            if (Flow == null || _hud == null || _dragVersion >= 0 || PanelPoint(screen) is not { } p) { return; }
            if (button == PointerButton.Left && _hud.HitTest(p, Flow) is { } intent)
            {
                Flow.Enqueue(intent.WithTime(time));
                return;
            }

            // フォーカスが戻った前後のクリック（ウィンドウを選び直すクリック）ではドラッグを始めない（010）
            if (Flow.Screen != FlowScreen.Playing || !Flow.AcceptsPointerAt(time)) { return; }
            var cell = CellAt(screen);
            if (cell < 0) { return; }
            Pointer = cell;
            _dragVersion = Flow.PickVersion;
            _dragButton = button;
            Flow.Enqueue(Intent.DragBegin(cell, button, Flow.PickVersion, time));
        }

        /// <summary>マウスが動いた：マウスの下のマスを更新する。</summary>
        public void MoveTo(Vector2 screen)
        {
            if (Flow == null) { return; }
            Pointer = CellAt(screen);
        }

        /// <summary>ボタンを離した：押したボタンなら、離したマスで 1 つの命令（HUD の上・地図の外なら取り消し）。</summary>
        public void ReleaseAt(Vector2 screen, PointerButton button, double time)
        {
            MoveTo(screen);
            if (_dragVersion < 0 || button != _dragButton) { return; }
            var version = _dragVersion;
            _dragVersion = -1;
            Flow.Enqueue(Intent.DragEnd(Pointer, button, version, time));
        }

        /// <summary>入力イベントが起きた時刻。今より後にはしない。</summary>
        private static double EventTime(InputAction.CallbackContext context) => Math.Min(context.time, Now);

        /// <summary>物理キーごとのアクション。押した瞬間だけ、時刻を付けて意図にする（ドラッグ中の Esc の取り消しは Flow が決める）。</summary>
        private void Bind(InputKey key, params string[] paths)
        {
            foreach (var path in paths)
            {
                var action = new InputAction($"{key}_{path}", InputActionType.Button, path);
                action.performed += context =>
                {
                    if (Flow == null || EvidenceCapture.IsRunning) { return; }
                    Flow.Enqueue(Intent.Press(key, EventTime(context)));
                };
                _actions.Add(action);
            }
        }

        private void BindMouse(PointerButton button, string path)
        {
            var action = new InputAction($"Mouse_{button}", InputActionType.Button, path);
            action.performed += context =>
            {
                if (Flow == null || EvidenceCapture.IsRunning || context.control.device is not Mouse { added: true } mouse) { return; }
                PressAt(mouse.position.ReadValue(), button, EventTime(context));
            };
            action.canceled += context =>
            {
                if (Flow == null || EvidenceCapture.IsRunning || context.control.device is not Mouse mouse) { return; }

                // 押したままマウスが外れた（取り外し・テストの片付け）なら、離したのではなく取り消す
                if (!mouse.added)
                {
                    if (_dragVersion >= 0) { Flow.Enqueue(Intent.DragCancel(EventTime(context))); }
                    _dragVersion = -1;
                    return;
                }

                ReleaseAt(mouse.position.ReadValue(), button, EventTime(context));
            };
            _actions.Add(action);
        }
    }
}
