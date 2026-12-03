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
    /// シーンの進行役。設定から <see cref="EcoFlow"/> を作り、キーの押下とマウスを、起きた時刻つきの <see cref="Intent"/> にして渡す（022）。
    /// 押した所が HUD ならボタン・メニューの照合（パネルの座標、046）。地図の上なら左ボタンのドラッグを、道具のキーと同じ時刻付きの意図の列で Flow へ送る
    /// （押した時点の道具は Flow が覚える、065）。ドラッグ中の右ボタンは取り消し。HUD の上・地図の外で離すと取り消し。
    /// 毎フレーム、今の時刻で <see cref="EcoFlow.Advance"/> を呼ぶ。撮影中は実時間でも入力でも進めず、台本が Tick を進める。
    /// </summary>
    public sealed class YuragiGame : MonoBehaviour
    {
        private static YuragiSettings? _settingsOverride;

        [SerializeField] private YuragiSettings? _settings;
        [SerializeField] private PanelRenderer? _hudRenderer;
        [SerializeField] private Camera? _camera;
        [SerializeField] private YuragiStage? _stage;

        private readonly List<InputAction> _actions = new();
        private YuragiAudio? _audio;
        private YuragiHud? _hud;
        private Font? _font;
        private int _hudVersion = -1;
        private bool _quitCalled;
        private int _dragVersion = -1;

        /// <summary>入力の時刻と Flow の時計（<see cref="InputAction.CallbackContext.time"/> と同じ時計）。</summary>
        public static double Now => Time.realtimeSinceStartupAsDouble;

        /// <summary>終了の処理（PlayMode テストでは差し替えてエディタを閉じない）。</summary>
        public static Action QuitHandler { get; set; } = Application.Quit;

        public EcoFlow Flow { get; private set; } = null!;

        public YuragiSettings Settings => _settingsOverride ?? _settings!;

        public YuragiHud? Hud => _hud;

        public YuragiStage Stage => _stage!;

        public Camera ViewCamera => _camera!;

        /// <summary>マウスの下のマス（地図の外・試合の画面で HUD の上は −1）。</summary>
        public int Pointer { get; private set; } = -1;

        /// <summary>左ボタンでドラッグ中か（Unity 側の記録。Flow も同じ規則で持つ）。</summary>
        public bool Dragging => _dragVersion >= 0;

        /// <summary>PlayMode テスト用：シーンを読み直しても同じ設定を使う。</summary>
        public static void SetOverridesForTests(YuragiSettings? settings) => _settingsOverride = settings;

        /// <summary>Flow を作り直す（撮影・テスト）。</summary>
        public void Reinitialize()
        {
            Flow = CreateFlow();
            _dragVersion = -1;
            _audio?.SyncBaseline(Flow.Cues);
            Render();
        }

        /// <summary>試合のシードは起動時の値から試合ごとに進める（010）。撮影中は撮影のシード。</summary>
        private EcoFlow CreateFlow() => new(Settings.ToConfig(), EvidenceCapture.IsRunning ? EvidenceCapture.Seed : Environment.TickCount, Settings.ToFlowSettings());

        private void Awake()
        {
            if (_settings == null || _hudRenderer == null || _camera == null || _stage == null)
            {
                throw new InvalidOperationException("YuragiGame の SerializeField が未設定です。");
            }

            Settings.Validate();
            var stageError = _stage.Mismatch();
            if (stageError != null) { throw new InvalidOperationException("Stage が合いません：" + stageError); }

            Flow = CreateFlow();

            var source = GetComponent<AudioSource>();
            if (source == null) { source = gameObject.AddComponent<AudioSource>(); }
            _audio = new YuragiAudio(source);
            _audio.SyncBaseline(Flow.Cues);

            Bind(InputKey.Up, "<Keyboard>/upArrow", "<Keyboard>/w");
            Bind(InputKey.Down, "<Keyboard>/downArrow", "<Keyboard>/s");
            Bind(InputKey.Left, "<Keyboard>/leftArrow", "<Keyboard>/a");
            Bind(InputKey.Right, "<Keyboard>/rightArrow", "<Keyboard>/d");
            Bind(InputKey.Confirm, "<Keyboard>/enter", "<Keyboard>/numpadEnter");
            Bind(InputKey.Cancel, "<Keyboard>/escape");
            Bind(InputKey.Stop, "<Keyboard>/space");
            Bind(InputKey.Speed1, "<Keyboard>/f1");
            Bind(InputKey.Speed4, "<Keyboard>/f2");
            Bind(InputKey.Speed16, "<Keyboard>/f3");
            Bind(InputKey.Backspace, "<Keyboard>/backspace");
            for (var d = 0; d <= 9; d++) { Bind(InputKey.Digit0 + d, $"<Keyboard>/{d}", $"<Keyboard>/numpad{d}"); }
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

            // Flow がドラッグを手放した（取り消し・画面の切り替え）なら Unity 側も忘れる
            if (Flow.DragCell < 0 && _dragVersion >= 0 && _dragVersion != Flow.PickVersion) { _dragVersion = -1; }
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
            _camera.orthographicSize = YuragiLayout.CameraSizeFor(aspect);
            _camera.transform.position = YuragiLayout.CameraPositionFor(aspect);
            _stage.Show(Flow, Pointer);
            _hud?.Render(Flow, Pointer);
            _audio?.PlayNew(Flow.Cues, Settings.Volume);
        }

        private void OnHudReloaded(PanelRenderer renderer, VisualElement root, int version)
        {
            if (_hud != null && _hudVersion == version) { return; }
            _hudVersion = version;
            _hud = new YuragiHud(root, _font);

            // 作った直後に一度描き、UXML の初期状態を見せない
            _hud.Render(Flow, Pointer);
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
        public Vector2 ScreenOfCell(int cell) => _camera!.WorldToScreenPoint(YuragiLayout.CellCenter(Flow.Map, cell));

        /// <summary>画面の点が指すマス（試合の画面で HUD の上・地図の外なら −1）。</summary>
        public int CellAt(Vector2 screen)
        {
            if (_camera == null) { return -1; }
            if (_hud != null && Flow.Screen == FlowScreen.Playing && PanelPoint(screen) is { } p && _hud.IsOverHud(p)) { return -1; }
            return YuragiLayout.CellAt(Flow.Map, _camera.ScreenToWorldPoint(new Vector3(screen.x, screen.y, 10f)));
        }

        /// <summary>
        /// ボタンを押した：ドラッグ中の右ボタンは取り消し。HUD ならボタン・メニュー、地図の上の左ボタンならドラッグを始める。
        /// ドラッグ中（左を離すまで）は、別のボタンの押下で HUD も含めて何も始めない（ドラッグは最初に押したボタンが持つ、067）。
        /// </summary>
        public void PressAt(Vector2 screen, PointerButton button, double time)
        {
            if (Flow == null || _hud == null) { return; }
            if (_dragVersion >= 0)
            {
                if (button == PointerButton.Right)
                {
                    _dragVersion = -1;
                    Flow.Enqueue(Intent.DragCancel(time));
                }

                return;
            }

            if (PanelPoint(screen) is not { } p) { return; }
            if (_hud.HitTest(p, Flow, button) is { } intent)
            {
                Flow.Enqueue(intent.WithTime(time));
                return;
            }

            // フォーカスが戻った前後のクリック（ウィンドウを選び直すクリック）ではドラッグを始めない（010）
            if (button != PointerButton.Left || Flow.Screen != FlowScreen.Playing || !Flow.AcceptsPointerAt(time)) { return; }
            var cell = CellAt(screen);
            if (cell < 0) { return; }
            Pointer = cell;
            _dragVersion = Flow.PickVersion;
            Flow.Enqueue(Intent.DragBegin(cell, PointerButton.Left, Flow.PickVersion, time));
        }

        /// <summary>マウスが動いた：マウスの下のマスを更新する。</summary>
        public void MoveTo(Vector2 screen)
        {
            if (Flow == null) { return; }
            Pointer = CellAt(screen);
        }

        /// <summary>ボタンを離した：左ボタンのドラッグなら、離したマスで 1 つの介入（HUD の上・地図の外なら取り消し）。</summary>
        public void ReleaseAt(Vector2 screen, PointerButton button, double time)
        {
            MoveTo(screen);
            if (_dragVersion < 0 || button != PointerButton.Left) { return; }
            var version = _dragVersion;
            _dragVersion = -1;
            Flow.Enqueue(Intent.DragEnd(Pointer, PointerButton.Left, version, time));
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

                    // Esc でドラッグを取り消すなら Unity 側も忘れる
                    if (key == InputKey.Cancel && Flow.Screen == FlowScreen.Playing) { _dragVersion = -1; }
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
