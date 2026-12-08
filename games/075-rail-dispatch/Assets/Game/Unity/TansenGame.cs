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
    /// シーンの進行役。設定から <see cref="DispatchFlow"/> を作り、キーの押下とクリックを、起きた時刻つきの <see cref="Intent"/> にして渡す。
    /// 左クリックは、HUD のボタン・メニューの行（パネルの座標で要素と照合、046）でなければ、路線の信号かセクションのクリックにする（Shift で待ち）。
    /// 右クリックは信号の取り消し。毎フレーム、意図を当ててから時計を進める（<see cref="DispatchFlow.Advance"/>）。
    /// 撮影中は実時間でも入力でも進めず、台本が Tick を進める。テストで実時間を止めた間（timeScale 0）は意図だけを当てる。
    /// </summary>
    public sealed class TansenGame : MonoBehaviour
    {
        private const FlowEvents GoodNotice = FlowEvents.Selected | FlowEvents.RouteSet | FlowEvents.Booked | FlowEvents.Cancelled | FlowEvents.Won;

        private static int? _seedOverride;
        private static TansenSettings? _settingsOverride;

        [SerializeField] private TansenSettings? _settings;
        [SerializeField] private PanelRenderer? _hudRenderer;
        [SerializeField] private Camera? _camera;
        [SerializeField] private TansenStage? _stage;

        private readonly List<InputAction> _actions = new();
        private TansenAudio? _audio;
        private TansenHud? _hud;
        private Font? _font;
        private int _hudVersion = -1;
        private int _noticeMatch = -1;
        private bool _quitCalled;

        /// <summary>入力の時刻と Flow の時計（<see cref="InputAction.CallbackContext.time"/> と同じ時計）。</summary>
        public static double Now => Time.realtimeSinceStartupAsDouble;

        /// <summary>終了の処理（PlayMode テストでは差し替えてエディタを閉じない）。</summary>
        public static Action QuitHandler { get; set; } = Application.Quit;

        public DispatchFlow Flow { get; private set; } = null!;

        public TansenSettings Settings => _settingsOverride ?? _settings!;

        public TansenHud? Hud => _hud;

        public TansenStage Stage => _stage!;

        public Camera ViewCamera => _camera!;

        /// <summary>下の帯の知らせ（最後に出たもの。試合が替わる・タイトルへ戻ると消える）。</summary>
        public string Notice { get; private set; } = string.Empty;

        public bool NoticeGood { get; private set; }

        /// <summary>前のフレームで取り出した出来事（テスト用）。</summary>
        public FlowEvents LastEvents { get; private set; }

        /// <summary>PlayMode テスト用：シーンを読み直しても同じ最初のシード・設定を使う。</summary>
        public static void SetOverridesForTests(int? firstSeed, TansenSettings? settings)
        {
            _seedOverride = firstSeed;
            _settingsOverride = settings;
        }

        /// <summary>最初のシードを差し替えて Flow を作り直す（撮影・テスト）。</summary>
        public void Reinitialize(int firstSeed)
        {
            Flow = CreateFlow(firstSeed);
            Notice = string.Empty;
            Render();
        }

        private DispatchFlow CreateFlow(int seed) => new(Settings.ToRailConfig(), Settings.ToClockConfig(), seed);

        private void Awake()
        {
            if (_settings == null || _hudRenderer == null || _camera == null || _stage == null)
            {
                throw new InvalidOperationException("TansenGame の SerializeField が未設定です。");
            }

            Settings.Validate();
            var stageError = _stage.Mismatch();
            if (stageError != null) { throw new InvalidOperationException("Stage が合いません：" + stageError); }

            // 撮影中は固定のシード。ふだんは起動時の値から試合ごとに進める（010）
            var seed = EvidenceCapture.IsRunning ? EvidenceCapture.Seed : _seedOverride ?? (Environment.TickCount & int.MaxValue);
            Flow = CreateFlow(seed);

            var source = GetComponent<AudioSource>();
            if (source == null) { source = gameObject.AddComponent<AudioSource>(); }
            _audio = new TansenAudio(source);

            Bind(InputKey.Up, 0, "<Keyboard>/upArrow", "<Keyboard>/w");
            Bind(InputKey.Down, 0, "<Keyboard>/downArrow", "<Keyboard>/s");
            Bind(InputKey.Confirm, 0, "<Keyboard>/enter", "<Keyboard>/numpadEnter");
            Bind(InputKey.Back, 0, "<Keyboard>/escape");
            Bind(InputKey.Halt, 0, "<Keyboard>/space");
            for (var i = 0; i < 3; i++) { Bind(InputKey.Speed, i, $"<Keyboard>/{i + 1}", $"<Keyboard>/numpad{i + 1}"); }
            Bind(InputKey.Retry, 0, "<Keyboard>/r");
            Bind(InputKey.Title, 0, "<Keyboard>/t");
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
            Flow.SetFocus(hasFocus);
        }

        private void Update()
        {
            if (!EvidenceCapture.IsRunning) { Flow.Advance(Time.timeScale > 0f ? Now : double.NaN); }
            if (Flow.QuitRequested && !_quitCalled)
            {
                _quitCalled = true;
                QuitHandler();
            }

            Render();
        }

        /// <summary>今の Flow の状態を、知らせ・音・カメラ・Stage・HUD へ反映する。</summary>
        public void Render()
        {
            if (Flow == null || _stage == null || _camera == null) { return; }
            var events = Flow.TakeEvents();
            LastEvents = events;
            var toast = Flow.TakeToast();
            // 試合が替わったら、またタイトル・遊び方では前の試合の知らせを残さない（021）
            if (Flow.Match != _noticeMatch || Flow.Screen is FlowScreen.Title or FlowScreen.HowTo)
            {
                _noticeMatch = Flow.Match;
                Notice = string.Empty;
            }

            if (toast.Length > 0)
            {
                Notice = toast;
                NoticeGood = (events & GoodNotice) != 0 && (events & (FlowEvents.Refused | FlowEvents.Lost)) == 0;
            }

            _audio?.Play(events, Settings.Volume);
            var aspect = _camera.aspect > 0.1f ? _camera.aspect : 16f / 9f;
            _camera.orthographicSize = TansenLayout.CameraSizeFor(aspect);
            _camera.transform.position = TansenLayout.CameraPositionFor(aspect);
            _stage.Show(Flow);
            _hud?.Render(Flow, Notice, NoticeGood, PanelOfWorld, LayoutKey());
        }

        private static int LayoutKey() => (Screen.width * 8192) + Screen.height;

        private void OnHudReloaded(PanelRenderer renderer, VisualElement root, int version)
        {
            if (_hud != null && _hudVersion == version) { return; }
            _hudVersion = version;
            _hud = new TansenHud(root, _font, Flow.Layout);

            // 作った直後に一度描き、UXML の初期状態を見せない
            _hud.Render(Flow, Notice, NoticeGood, PanelOfWorld, LayoutKey());
        }

        /// <summary>画面の点をパネルの座標にする（y を反転、046）。</summary>
        public Vector2? PanelPoint(Vector2 screen)
        {
            var panel = _hud?.Root.panel;
            return panel == null ? (Vector2?)null : RuntimePanelUtils.ScreenToPanel(panel, new Vector2(screen.x, Screen.height - screen.y));
        }

        /// <summary>ワールドの点のパネルの座標（駅名・列車の札の位置）。</summary>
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
        public Vector2? ScreenOfButton(PickTarget target, int value)
        {
            if (_hud == null) { return null; }
            var r = _hud.ButtonBounds(target, value);
            return r.width <= 0f ? null : ScreenOfPanel(r.center);
        }

        /// <summary>メニューの行の中心の画面の点。</summary>
        public Vector2? ScreenOfMenuRow(int row)
        {
            if (_hud == null) { return null; }
            var r = _hud.MenuRowBounds(Flow.Screen, row);
            return r.width <= 0f ? null : ScreenOfPanel(r.center);
        }

        /// <summary>列車の体の中央の画面の点（線路の上にいなければ null）。</summary>
        public Vector2? ScreenOfTrain(int train) =>
            Flow.Run is { } run && TansenStage.TrainMiddle(run, train) is { } middle ? _camera!.WorldToScreenPoint(middle) : null;

        /// <summary>行程の行き先の印の画面の点。</summary>
        public Vector2 ScreenOfMarker(int itinerary) =>
            _camera!.WorldToScreenPoint(TansenStage.MarkerWorld(Flow.Layout, Flow.Layout.ItineraryAt(itinerary).End));

        /// <summary>列車の札の中心の画面の点（見えていなければ null）。</summary>
        public Vector2? ScreenOfTag(int train)
        {
            if (_hud == null) { return null; }
            var tag = _hud.TrainTag(train);
            return tag.resolvedStyle.display != DisplayStyle.Flex || tag.worldBound.width <= 0f ? null : ScreenOfPanel(tag.worldBound.center);
        }

        /// <summary>列車の表の行の画面の点（行の左寄り）。</summary>
        public Vector2? ScreenOfRow(int train)
        {
            if (_hud == null) { return null; }
            var r = _hud.RowBounds(train);
            return r.width <= 0f ? null : ScreenOfPanel(new Vector2(r.xMin + 80f, r.center.y));
        }

        /// <summary>
        /// 左クリック：HUD（ボタン・メニューの行・列車の札・表の行）→ 選んだ列車の行き先の印 → 列車の体の順に当てる。
        /// Shift を押していれば、行き先は急ぎ（空いている所まで進めて残りを予約）。
        /// </summary>
        public void ClickAt(Vector2 screen, double time, bool shift)
        {
            if (Flow == null || _hud == null || PanelPoint(screen) is not { } p) { return; }
            if (_hud.HitTest(p, Flow, time) is { } intent)
            {
                Flow.Enqueue(intent);
                return;
            }

            if (Flow.Screen != FlowScreen.Running || Flow.Run is not { } run || _hud.Covers(p, Flow.Screen)) { return; }
            var world = (Vector2)_camera!.ScreenToWorldPoint(screen);
            if (Flow.SelectedTrain >= 0)
            {
                var itinerary = TansenStage.HitMarker(Flow.Layout, world, Orders.Destinations(run, Flow.SelectedTrain));
                if (itinerary >= 0)
                {
                    Flow.Enqueue(Intent.Pick(PickTarget.Destination, itinerary, Flow.PickVersion, time, shift));
                    return;
                }
            }

            var train = TansenStage.HitTrain(run, world);
            if (train >= 0) { Flow.Enqueue(Intent.Pick(PickTarget.Train, train, Flow.PickVersion, time)); }
        }

        /// <summary>右クリック：列車の札・表の行・列車の体なら、その列車の予約・まだ入っていない進路を取り消す。</summary>
        public void RightClickAt(Vector2 screen, double time)
        {
            if (Flow == null || _hud == null || Flow.Screen != FlowScreen.Running || Flow.Run is not { } run || PanelPoint(screen) is not { } p) { return; }
            if (_hud.CancelHit(p, Flow, time) is { } intent)
            {
                Flow.Enqueue(intent);
                return;
            }

            if (_hud.Covers(p, Flow.Screen)) { return; }
            var train = TansenStage.HitTrain(run, _camera!.ScreenToWorldPoint(screen));
            if (train >= 0) { Flow.Enqueue(Intent.Pick(PickTarget.Cancel, train, Flow.PickVersion, time)); }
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

        private void BindMouse()
        {
            var left = new InputAction("Mouse_left", InputActionType.Button, "<Mouse>/leftButton");
            left.performed += context =>
            {
                if (Flow == null || EvidenceCapture.IsRunning || context.control.device is not Mouse { added: true } mouse) { return; }
                var shift = Keyboard.current != null && Keyboard.current.shiftKey.isPressed;
                ClickAt(mouse.position.ReadValue(), EventTime(context), shift);
            };
            _actions.Add(left);
            var right = new InputAction("Mouse_right", InputActionType.Button, "<Mouse>/rightButton");
            right.performed += context =>
            {
                if (Flow == null || EvidenceCapture.IsRunning || context.control.device is not Mouse { added: true } mouse) { return; }
                RightClickAt(mouse.position.ReadValue(), EventTime(context));
            };
            _actions.Add(right);
        }
    }
}
