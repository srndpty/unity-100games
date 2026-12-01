#nullable enable
using System;
using System.Collections.Generic;
using Game.App;
using Game.Core;
using Game.Unity.Evidence;
using IntGeometry;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace Game.Unity
{
    /// <summary>
    /// シーンの進行役。設定から <see cref="CityFlow"/> を作り、キーの押下とマウスを、起きた時刻つきの <see cref="Intent"/> にして渡す（022）。
    /// 左ボタンを押した所が HUD ならボタン・メニューの照合（パネルの座標、046）。マップなら押す・離す・取り消しを、道具の選択のキーと同じ
    /// 時刻付きの意図の列で Flow へ送る（押した時点の道具は Flow が覚えるので、同じフレームで先に押した道具のキーも効く）。
    /// ドラッグ中は Core の見積もりをプレビューに描く。右クリック・Esc・マップの外や HUD の上で離すのは取り消し。
    /// 毎フレーム、今の時刻で <see cref="CityFlow.Advance"/> を呼ぶ。撮影中は実時間でも入力でも進めず、台本が Tick を進める。
    /// </summary>
    public sealed class AkariGame : MonoBehaviour
    {
        private static int? _seedOverride;
        private static AkariSettings? _settingsOverride;

        [SerializeField] private AkariSettings? _settings;
        [SerializeField] private PanelRenderer? _hudRenderer;
        [SerializeField] private Camera? _camera;
        [SerializeField] private AkariStage? _stage;

        private readonly List<InputAction> _actions = new();
        private AkariAudio? _audio;
        private AkariHud? _hud;
        private Font? _font;
        private int _hudVersion = -1;
        private bool _quitCalled;
        private DragState? _drag;
        private BuildPlan? _plan;
        private (BuildTool, Vec2i, Vec2i, int, int) _planKey;

        /// <summary>入力の時刻と Flow の時計（<see cref="InputAction.CallbackContext.time"/> と同じ時計）。</summary>
        public static double Now => Time.realtimeSinceStartupAsDouble;

        /// <summary>終了の処理（PlayMode テストでは差し替えてエディタを閉じない）。</summary>
        public static Action QuitHandler { get; set; } = Application.Quit;

        public CityFlow Flow { get; private set; } = null!;

        public AkariSettings Settings => _settingsOverride ?? _settings!;

        public AkariHud? Hud => _hud;

        public AkariStage Stage => _stage!;

        public Camera ViewCamera => _camera!;

        /// <summary>ドラッグ中なら押したときの道具・始点・今の終点・画面の版。</summary>
        public DragState? Drag => _drag;

        /// <summary>マウスの下のマス（マップの外・HUD の上なら null）。</summary>
        public Vec2i? Hover { get; private set; }

        /// <summary>PlayMode テスト用：シーンを読み直しても同じ最初のシード・設定を使う。</summary>
        public static void SetOverridesForTests(int? firstSeed, AkariSettings? settings)
        {
            _seedOverride = firstSeed;
            _settingsOverride = settings;
        }

        /// <summary>最初のシードを差し替えて Flow を作り直す（撮影・テスト）。</summary>
        public void Reinitialize(int firstSeed)
        {
            Flow = CreateFlow(firstSeed);
            _drag = null;
            _plan = null;
            _audio?.SyncBaseline(Flow.Cues);
            Render();
        }

        private CityFlow CreateFlow(int seed) => new(Settings.ToConfig(), seed, Settings.ToFlowSettings());

        private void Awake()
        {
            if (_settings == null || _hudRenderer == null || _camera == null || _stage == null)
            {
                throw new InvalidOperationException("AkariGame の SerializeField が未設定です。");
            }

            Settings.Validate();
            var stageError = _stage.Mismatch();
            if (stageError != null) { throw new InvalidOperationException("Stage が合いません：" + stageError); }

            // 撮影中は固定のシード。ふだんは起動時の値から試合ごとに進める（010）
            var seed = EvidenceCapture.IsRunning ? EvidenceCapture.Seed : _seedOverride ?? Environment.TickCount;
            Flow = CreateFlow(seed);

            var source = GetComponent<AudioSource>();
            if (source == null) { source = gameObject.AddComponent<AudioSource>(); }
            _audio = new AkariAudio(source);
            _audio.SyncBaseline(Flow.Cues);

            Bind(InputKey.Up, "<Keyboard>/upArrow", "<Keyboard>/w");
            Bind(InputKey.Down, "<Keyboard>/downArrow", "<Keyboard>/s");
            Bind(InputKey.Confirm, "<Keyboard>/enter", "<Keyboard>/numpadEnter");
            Bind(InputKey.Cancel, "<Keyboard>/escape");
            Bind(InputKey.Stop, "<Keyboard>/space");
            Bind(InputKey.Normal, "<Keyboard>/f1");
            Bind(InputKey.Fast, "<Keyboard>/f2");
            Bind(InputKey.Overlay, "<Keyboard>/p");
            Bind(InputKey.ToolRoad, "<Keyboard>/1", "<Keyboard>/numpad1");
            Bind(InputKey.ToolLine, "<Keyboard>/2", "<Keyboard>/numpad2");
            Bind(InputKey.ToolResidential, "<Keyboard>/3", "<Keyboard>/numpad3");
            Bind(InputKey.ToolCommercial, "<Keyboard>/4", "<Keyboard>/numpad4");
            Bind(InputKey.ToolIndustrial, "<Keyboard>/5", "<Keyboard>/numpad5");
            Bind(InputKey.ToolPlant, "<Keyboard>/6", "<Keyboard>/numpad6");
            Bind(InputKey.ToolBulldoze, "<Keyboard>/0", "<Keyboard>/numpad0", "<Keyboard>/delete");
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
            if (!hasFocus) { CancelDrag(); }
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
            _camera.orthographicSize = AkariLayout.CameraSizeFor(aspect);
            _camera.transform.position = AkariLayout.CameraPositionFor(aspect);

            // 画面が替わった・試合が替わったドラッグは捨てる（離しても Flow が版の違いで捨てるが、プレビューも消す）
            if (_drag is { } d && (Flow.Screen != FlowScreen.Playing || Flow.PickVersion != d.Version)) { CancelDrag(); }
            _stage.Show(Flow, CurrentPlan(), Hover);
            _hud?.Render(Flow, Flow.Screen == FlowScreen.Playing ? Hover : null);
            _audio?.PlayNew(Flow.Cues, Settings.Volume);
        }

        /// <summary>ドラッグ中の見積もり（道具・範囲・建設の数・試合が変わったときだけ作り直す）。</summary>
        private BuildPlan? CurrentPlan()
        {
            if (_drag is not { } d || Flow.Screen != FlowScreen.Playing)
            {
                _plan = null;
                return null;
            }

            // 押した時点の道具は Flow が覚える（押す意図を当てる前のフレームでは今の道具で見せる）
            var tool = Flow.DragTool ?? Flow.Tool;
            var key = (tool, d.From, d.To, Flow.Executed, Flow.Serial);
            if (_plan == null || key != _planKey)
            {
                _planKey = key;
                _plan = Flow.Preview(tool, d.From, d.To);
            }

            return _plan;
        }

        private void OnHudReloaded(PanelRenderer renderer, VisualElement root, int version)
        {
            if (_hud != null && _hudVersion == version) { return; }
            _hudVersion = version;
            _hud = new AkariHud(root, _font);

            // 作った直後に一度描き、UXML の初期状態を見せない
            _hud.Render(Flow, null);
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

        /// <summary>マスの中心の画面の点（テストでドラッグする位置）。</summary>
        public Vector2 ScreenOfCell(int x, int y) => _camera!.WorldToScreenPoint(AkariLayout.CellCenter(x, y));

        /// <summary>画面の点が指すマス（HUD の上・マップの外なら null）。</summary>
        public Vec2i? CellAtScreen(Vector2 screen)
        {
            if (_camera == null) { return null; }
            if (_hud != null && Flow.Screen == FlowScreen.Playing && PanelPoint(screen) is { } p && _hud.IsOverHud(p)) { return null; }
            return AkariLayout.CellAt(_camera.ScreenToWorldPoint(new Vector3(screen.x, screen.y, 10f)));
        }

        /// <summary>左ボタンを押した：HUD ならボタン・メニュー、マップならドラッグを始める。</summary>
        public void PressAt(Vector2 screen, double time)
        {
            if (Flow == null || _hud == null || PanelPoint(screen) is not { } p) { return; }
            if (_hud.HitTest(p, Flow) is { } intent)
            {
                Flow.Enqueue(intent.At(time));
                return;
            }

            // フォーカスが戻った前後のクリック（ウィンドウを選び直すクリック）ではドラッグを始めない（010）
            if (Flow.Screen != FlowScreen.Playing || !Flow.AcceptsPointerAt(time) || CellAtScreen(screen) is not { } cell) { return; }
            _drag = new DragState(Flow.Tool, cell, cell, Flow.PickVersion);
            Flow.Enqueue(Intent.DragBegin(cell, Flow.PickVersion, time));
        }

        /// <summary>マウスが動いた：マスの案内とドラッグの終点を更新する。</summary>
        public void MoveTo(Vector2 screen)
        {
            if (Flow == null) { return; }
            var cell = CellAtScreen(screen);
            Hover = cell;
            if (_drag is { } d && cell is { } c) { _drag = d.WithEnd(c); }
        }

        /// <summary>左ボタンを離した：マップの上なら 1 回の建設の意図、マップの外・HUD の上なら取り消し。</summary>
        public void ReleaseAt(Vector2 screen, double time)
        {
            MoveTo(screen);
            if (_drag is not { } d) { return; }
            _drag = null;
            _plan = null;
            if (CellAtScreen(screen) is { } cell)
            {
                Flow.Enqueue(Intent.DragEnd(d.From, cell, d.Version, time));
            }
            else
            {
                Flow.Enqueue(Intent.DragCancel(time));
            }
        }

        /// <summary>ドラッグを取り消す（右クリック・Esc）。Flow にも時刻付きで取り消しを送る。</summary>
        public void CancelDrag(double time)
        {
            if (_drag == null) { return; }
            CancelDrag();
            Flow.Enqueue(Intent.DragCancel(time));
        }

        /// <summary>見せているドラッグを消す（画面の切り替え・フォーカス喪失。Flow 側は画面の切り替えで捨てる）。</summary>
        public void CancelDrag()
        {
            _drag = null;
            _plan = null;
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
                    if (key == InputKey.Cancel && _drag != null)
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

    /// <summary>見せているドラッグ（押したときの道具・始点・今の終点・押したときの画面の版）。建てる道具は Flow が押す意図を当てた時点で決める。</summary>
    public readonly struct DragState
    {
        public DragState(BuildTool tool, Vec2i from, Vec2i to, int version)
        {
            Tool = tool;
            From = from;
            To = to;
            Version = version;
        }

        public BuildTool Tool { get; }
        public Vec2i From { get; }
        public Vec2i To { get; }
        public int Version { get; }

        public DragState WithEnd(Vec2i to) => new(Tool, From, to, Version);
    }
}
