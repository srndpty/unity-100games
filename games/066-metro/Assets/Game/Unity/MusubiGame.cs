#nullable enable
using System;
using System.Collections.Generic;
using Game.App;
using Game.Unity.Evidence;
using IntGeometry;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace Game.Unity
{
    /// <summary>
    /// シーンの進行役。設定から <see cref="MetroFlow"/> を作り、キーの押下とマウスを、起きた時刻つきの <see cref="Intent"/> にして渡す（022）。
    /// 左ボタンを押した所が HUD ならボタン・メニューの照合（パネルの座標、046）。駅の上なら押す・離す・取り消しを、路線の選択のキーと同じ
    /// 時刻付きの意図の列で Flow へ送る（押した時点の駅・選択・路線の版は Flow が覚える、065）。ドラッグ中は Flow の見積もりをプレビューに描く。
    /// 右クリック・Esc・HUD の上で離すのは取り消し。毎フレーム、今の時刻で <see cref="MetroFlow.Advance"/> を呼ぶ。
    /// 撮影中は実時間でも入力でも進めず、台本が Tick を進める。
    /// </summary>
    public sealed class MusubiGame : MonoBehaviour
    {
        private static int? _seedOverride;
        private static MusubiSettings? _settingsOverride;

        [SerializeField] private MusubiSettings? _settings;
        [SerializeField] private PanelRenderer? _hudRenderer;
        [SerializeField] private Camera? _camera;
        [SerializeField] private MusubiStage? _stage;

        private readonly List<InputAction> _actions = new();
        private MusubiAudio? _audio;
        private MusubiHud? _hud;
        private Font? _font;
        private int _hudVersion = -1;
        private bool _quitCalled;
        private int _dragVersion = -1;

        /// <summary>入力の時刻と Flow の時計（<see cref="InputAction.CallbackContext.time"/> と同じ時計）。</summary>
        public static double Now => Time.realtimeSinceStartupAsDouble;

        /// <summary>終了の処理（PlayMode テストでは差し替えてエディタを閉じない）。</summary>
        public static Action QuitHandler { get; set; } = Application.Quit;

        public MetroFlow Flow { get; private set; } = null!;

        public MusubiSettings Settings => _settingsOverride ?? _settings!;

        public MusubiHud? Hud => _hud;

        public MusubiStage Stage => _stage!;

        public Camera ViewCamera => _camera!;

        /// <summary>左ボタンで駅から引いている途中か（押した画面の版が今と同じ間）。</summary>
        public bool Dragging => _dragVersion >= 0;

        /// <summary>マウスの下の地図の点（HUD の上なら null）。</summary>
        public Vec2i? Pointer { get; private set; }

        /// <summary>PlayMode テスト用：シーンを読み直しても同じ最初のシード・設定を使う。</summary>
        public static void SetOverridesForTests(int? firstSeed, MusubiSettings? settings)
        {
            _seedOverride = firstSeed;
            _settingsOverride = settings;
        }

        /// <summary>最初のシードを差し替えて Flow を作り直す（撮影・テスト）。</summary>
        public void Reinitialize(int firstSeed)
        {
            Flow = CreateFlow(firstSeed);
            _dragVersion = -1;
            _audio?.SyncBaseline(Flow.Cues);
            Render();
        }

        private MetroFlow CreateFlow(int seed) => new(Settings.ToConfig(), seed, Settings.ToFlowSettings());

        private void Awake()
        {
            if (_settings == null || _hudRenderer == null || _camera == null || _stage == null)
            {
                throw new InvalidOperationException("MusubiGame の SerializeField が未設定です。");
            }

            Settings.Validate();
            var stageError = _stage.Mismatch();
            if (stageError != null) { throw new InvalidOperationException("Stage が合いません：" + stageError); }

            // 撮影中は固定のシード。ふだんは起動時の値から試合ごとに進める（010）
            var seed = EvidenceCapture.IsRunning ? EvidenceCapture.Seed : _seedOverride ?? Environment.TickCount;
            Flow = CreateFlow(seed);

            var source = GetComponent<AudioSource>();
            if (source == null) { source = gameObject.AddComponent<AudioSource>(); }
            _audio = new MusubiAudio(source);
            _audio.SyncBaseline(Flow.Cues);

            Bind(InputKey.Up, "<Keyboard>/upArrow", "<Keyboard>/w");
            Bind(InputKey.Down, "<Keyboard>/downArrow", "<Keyboard>/s");
            Bind(InputKey.Confirm, "<Keyboard>/enter", "<Keyboard>/numpadEnter");
            Bind(InputKey.Cancel, "<Keyboard>/escape");
            Bind(InputKey.Stop, "<Keyboard>/space");
            Bind(InputKey.Normal, "<Keyboard>/f1");
            Bind(InputKey.Fast, "<Keyboard>/f2");
            Bind(InputKey.Line1, "<Keyboard>/1", "<Keyboard>/numpad1");
            Bind(InputKey.Line2, "<Keyboard>/2", "<Keyboard>/numpad2");
            Bind(InputKey.Line3, "<Keyboard>/3", "<Keyboard>/numpad3");
            Bind(InputKey.Delete, "<Keyboard>/delete", "<Keyboard>/backspace");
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
            _camera.orthographicSize = MusubiLayout.CameraSizeFor(aspect);
            _camera.transform.position = MusubiLayout.CameraPositionFor(aspect);

            // 画面が替わった・試合が替わったドラッグは捨てる（離しても Flow が版の違いで捨てるが、プレビューも消す）
            if (Dragging && (Flow.Screen != FlowScreen.Playing || Flow.PickVersion != _dragVersion)) { _dragVersion = -1; }
            _stage.Show(Flow, Dragging ? Pointer : null);
            _hud?.Render(Flow, Dragging ? Pointer : null);
            _audio?.PlayNew(Flow.Cues, Settings.Volume);
        }

        private void OnHudReloaded(PanelRenderer renderer, VisualElement root, int version)
        {
            if (_hud != null && _hudVersion == version) { return; }
            _hudVersion = version;
            _hud = new MusubiHud(root, _font);

            // 作った直後に一度描き、UXML の初期状態を見せない
            _hud.Render(Flow, Dragging ? Pointer : null);
        }

        /// <summary>画面の点をパネルの座標にする（y を反転、046）。</summary>
        public Vector2? PanelPoint(Vector2 screen)
        {
            var panel = _hud?.Root.panel;
            return panel == null ? (Vector2?)null : RuntimePanelUtils.ScreenToPanel(panel, new Vector2(screen.x, Screen.height - screen.y));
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
            return new Vector2(flipped.x, Screen.height - flipped.y);
        }

        /// <summary>地図の点の画面の点（テストと撮影でドラッグする位置）。</summary>
        public Vector2 ScreenOfField(Vec2i at) => _camera!.WorldToScreenPoint(MusubiLayout.ToWorld(at));

        /// <summary>駅の中心の画面の点。</summary>
        public Vector2 ScreenOfStation(int station) => ScreenOfField(Flow.Rules.Position(station));

        /// <summary>画面の点が指す地図の点（試合の画面で HUD の上なら null）。</summary>
        public Vec2i? FieldAt(Vector2 screen)
        {
            if (_camera == null) { return null; }
            if (_hud != null && Flow.Screen == FlowScreen.Playing && PanelPoint(screen) is { } p && _hud.IsOverHud(p)) { return null; }
            return MusubiLayout.ToField(_camera.ScreenToWorldPoint(new Vector3(screen.x, screen.y, 10f)));
        }

        /// <summary>左ボタンを押した：HUD ならボタン・メニュー、駅の上ならドラッグを始める。</summary>
        public void PressAt(Vector2 screen, double time)
        {
            if (Flow == null || _hud == null || PanelPoint(screen) is not { } p) { return; }
            if (_hud.HitTest(p, Flow) is { } intent)
            {
                Flow.Enqueue(intent.WithTime(time));
                return;
            }

            // フォーカスが戻った前後のクリック（ウィンドウを選び直すクリック）ではドラッグを始めない（010）
            if (Flow.Screen != FlowScreen.Playing || !Flow.AcceptsPointerAt(time) || FieldAt(screen) is not { } at || Flow.StationAt(at) < 0) { return; }
            Pointer = at;
            _dragVersion = Flow.PickVersion;
            Flow.Enqueue(Intent.DragBegin(at, Flow.PickVersion, time));
        }

        /// <summary>マウスが動いた：ドラッグの先を更新する。</summary>
        public void MoveTo(Vector2 screen)
        {
            if (Flow == null) { return; }
            Pointer = FieldAt(screen);
        }

        /// <summary>左ボタンを離した：地図の上なら 1 回の編集の意図、HUD の上なら取り消し。</summary>
        public void ReleaseAt(Vector2 screen, double time)
        {
            MoveTo(screen);
            if (!Dragging) { return; }
            var version = _dragVersion;
            _dragVersion = -1;
            if (Pointer is { } at)
            {
                Flow.Enqueue(Intent.DragEnd(at, version, time));
            }
            else
            {
                Flow.Enqueue(Intent.DragCancel(time));
            }
        }

        /// <summary>ドラッグを取り消す（右クリック・Esc）。Flow にも時刻付きで取り消しを送る。</summary>
        public void CancelDrag(double time)
        {
            if (!Dragging) { return; }
            _dragVersion = -1;
            Flow.Enqueue(Intent.DragCancel(time));
        }

        /// <summary>入力イベントが起きた時刻。今より後にはしない。</summary>
        private static double EventTime(InputAction.CallbackContext context) => Math.Min(context.time, Now);

        /// <summary>物理キーごとのアクション。押した瞬間だけ、時刻を付けて意図にする。ドラッグ中の Esc は取り消しだけ。</summary>
        private void Bind(InputKey key, params string[] paths)
        {
            foreach (var path in paths)
            {
                var action = new InputAction($"{key}_{path}", InputActionType.Button, path);
                action.performed += context =>
                {
                    if (Flow == null || EvidenceCapture.IsRunning) { return; }
                    if (key == InputKey.Cancel && Dragging)
                    {
                        CancelDrag(EventTime(context));
                        return;
                    }

                    Flow.Enqueue(Intent.Press(key, EventTime(context)));
                };
                _actions.Add(action);
            }
        }

        private void BindMouse()
        {
            var left = new InputAction("Mouse_left", InputActionType.Button, "<Mouse>/leftButton");
            left.performed += context =>
            {
                if (Flow == null || EvidenceCapture.IsRunning || context.control.device is not Mouse { added: true } mouse) { return; }
                PressAt(mouse.position.ReadValue(), EventTime(context));
            };
            left.canceled += context =>
            {
                if (Flow == null || EvidenceCapture.IsRunning || context.control.device is not Mouse mouse) { return; }

                // 押したままマウスが外れた（取り外し・テストの片付け）なら、離したのではなく取り消す
                if (!mouse.added)
                {
                    CancelDrag(EventTime(context));
                    return;
                }

                ReleaseAt(mouse.position.ReadValue(), EventTime(context));
            };
            _actions.Add(left);
            var right = new InputAction("Mouse_right", InputActionType.Button, "<Mouse>/rightButton");
            right.performed += context =>
            {
                if (Flow == null || EvidenceCapture.IsRunning) { return; }
                CancelDrag(EventTime(context));
            };
            _actions.Add(right);
        }
    }
}
