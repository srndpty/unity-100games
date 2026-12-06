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
    /// シーンの進行役。設定から <see cref="LifeFlow"/> を作り、キーの押下とクリックを、起きた時刻つきの <see cref="Intent"/> にして渡す（022）。
    /// 押した所が HUD ならボタン・メニュー・札の照合（パネルの座標、046）。間取りの上なら、住人のマスは住人を選ぶ、家具（と家具の席）は
    /// 押した時に選んでいた住人を載せて指示を積む（063）、それ以外は選択を外す。物理キーごとにアクションを分ける（035・042）。
    /// 毎フレーム、今の時刻で <see cref="LifeFlow.Advance"/> を呼ぶ。撮影中は実時間でも入力でも進めず、台本が Tick を進める。
    /// </summary>
    public sealed class HinataGame : MonoBehaviour
    {
        private static HinataSettings? _settingsOverride;

        [SerializeField] private HinataSettings? _settings;
        [SerializeField] private PanelRenderer? _hudRenderer;
        [SerializeField] private Camera? _camera;
        [SerializeField] private HinataStage? _stage;

        private readonly List<InputAction> _actions = new();
        private HinataAudio? _audio;
        private HinataHud? _hud;
        private Font? _font;
        private int _hudVersion = -1;
        private bool _quitCalled;

        /// <summary>入力の時刻と Flow の時計（<see cref="InputAction.CallbackContext.time"/> と同じ時計）。</summary>
        public static double Now => Time.realtimeSinceStartupAsDouble;

        /// <summary>終了の処理（PlayMode テストでは差し替えてエディタを閉じない）。</summary>
        public static Action QuitHandler { get; set; } = Application.Quit;

        public LifeFlow Flow { get; private set; } = null!;

        public HinataSettings Settings => _settingsOverride ?? _settings!;

        public HinataHud? Hud => _hud;

        public HinataStage Stage => _stage!;

        public Camera ViewCamera => _camera!;

        /// <summary>マウスの下のマス（間取りの外・試合の画面で HUD の上は −1）。</summary>
        public int Pointer { get; private set; } = -1;

        /// <summary>PlayMode テスト用：シーンを読み直しても同じ設定を使う。</summary>
        public static void SetOverridesForTests(HinataSettings? settings) => _settingsOverride = settings;

        /// <summary>Flow を作り直す（撮影・テスト）。</summary>
        public void Reinitialize()
        {
            Flow = CreateFlow();
            _audio?.SyncBaseline(Flow.Cues);
            Render();
        }

        /// <summary>試合のシードは起動時の値から試合ごとに進める（010）。撮影中は撮影のシード。</summary>
        private LifeFlow CreateFlow() => new(Settings.ToConfig(), EvidenceCapture.IsRunning ? EvidenceCapture.Seed : Environment.TickCount, Settings.ToFlowSettings());

        private void Awake()
        {
            if (_settings == null || _hudRenderer == null || _camera == null || _stage == null)
            {
                throw new InvalidOperationException("HinataGame の SerializeField が未設定です。");
            }

            Settings.Validate();
            var stageError = _stage.Mismatch();
            if (stageError != null) { throw new InvalidOperationException("Stage が合いません：" + stageError); }

            Flow = CreateFlow();

            var source = GetComponent<AudioSource>();
            if (source == null) { source = gameObject.AddComponent<AudioSource>(); }
            _audio = new HinataAudio(source);
            _audio.SyncBaseline(Flow.Cues);

            Bind(InputKey.Up, "<Keyboard>/upArrow", "<Keyboard>/w");
            Bind(InputKey.Down, "<Keyboard>/downArrow", "<Keyboard>/s");
            Bind(InputKey.Confirm, "<Keyboard>/enter", "<Keyboard>/numpadEnter");
            Bind(InputKey.Cancel, "<Keyboard>/escape");
            Bind(InputKey.Stop, "<Keyboard>/space");
            Bind(InputKey.Normal, "<Keyboard>/f1");
            Bind(InputKey.Fast, "<Keyboard>/f2");
            Bind(InputKey.Faster, "<Keyboard>/f3");
            Bind(InputKey.NextResident, "<Keyboard>/tab");
            Bind(InputKey.DropLast, "<Keyboard>/delete", "<Keyboard>/backspace");
            Bind(InputKey.LogOlder, "<Keyboard>/pageUp");
            Bind(InputKey.LogNewer, "<Keyboard>/pageDown");
            BindWheel();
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
            _camera.orthographicSize = HinataLayout.CameraSizeFor(aspect);
            _camera.transform.position = HinataLayout.CameraPositionFor(aspect);
            _stage.Show(Flow, Pointer);
            _hud?.Render(Flow, Pointer);
            _audio?.PlayNew(Flow.Cues, Settings.Volume);
        }

        private void OnHudReloaded(PanelRenderer renderer, VisualElement root, int version)
        {
            if (_hud != null && _hudVersion == version) { return; }
            _hudVersion = version;
            _hud = new HinataHud(root, _font);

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

        /// <summary>マスの中心の画面の点（テストと撮影でクリックする位置）。</summary>
        public Vector2 ScreenOfCell(int cell) => _camera!.WorldToScreenPoint(HinataLayout.CellCenter(Flow.Rules.Map, cell));

        /// <summary>家具の最初のマスの画面の点。</summary>
        public Vector2 ScreenOfFurniture(int furniture) => ScreenOfCell(Flow.Rules.Map.Furniture[furniture].Cells[0]);

        /// <summary>画面の点が指すマス（試合の画面で HUD の上・間取りの外なら −1）。</summary>
        public int CellAt(Vector2 screen)
        {
            if (_camera == null) { return -1; }
            if (_hud != null && Flow.Screen == FlowScreen.Playing && PanelPoint(screen) is { } p && _hud.IsOverHud(p)) { return -1; }
            return HinataLayout.CellAt(Flow.Rules.Map, _camera.ScreenToWorldPoint(new Vector3(screen.x, screen.y, 10f)));
        }

        /// <summary>左ボタンを押した：HUD ならボタン・メニュー・札、間取りの上なら住人・家具・床。</summary>
        public void PressAt(Vector2 screen, double time)
        {
            if (Flow == null || _hud == null || PanelPoint(screen) is not { } p) { return; }
            if (_hud.HitTest(p, Flow) is { } intent)
            {
                Flow.Enqueue(intent.WithTime(time));
                return;
            }

            if (Flow.Screen != FlowScreen.Playing || Flow.Run is not { } run) { return; }
            var cell = CellAt(screen);
            Pointer = cell;
            if (cell < 0)
            {
                if (!_hud.IsOverHud(p)) { Flow.Enqueue(Intent.Pick(PickTarget.Floor, 0, Flow.PickVersion, time)); }
                return;
            }

            var resident = HinataLayout.ResidentAt(run, cell);
            if (resident >= 0)
            {
                Flow.Enqueue(Intent.Pick(PickTarget.Resident, resident, Flow.PickVersion, time));
                return;
            }

            var furniture = HinataStage.FurnitureUnder(run.Rules.Map, cell);
            Flow.Enqueue(furniture >= 0
                ? Intent.PickFurniture(furniture, Flow.Selected, Flow.PickVersion, time)
                : Intent.Pick(PickTarget.Floor, 0, Flow.PickVersion, time));
        }

        /// <summary>マウスが動いた：マウスの下のマスを更新する。</summary>
        public void MoveTo(Vector2 screen)
        {
            if (Flow == null) { return; }
            Pointer = CellAt(screen);
        }

        /// <summary>入力イベントが起きた時刻。今より後にはしない。</summary>
        private static double EventTime(InputAction.CallbackContext context) => Math.Min(context.time, Now);

        /// <summary>物理キーごとのアクション。押した瞬間だけ、時刻を付けて意図にする。</summary>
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

        /// <summary>ホイール：上で古い記録へ、下で新しい記録へ（ログ送りのキーと同じ意図）。</summary>
        private void BindWheel()
        {
            var action = new InputAction("Wheel", InputActionType.PassThrough, "<Mouse>/scroll/y");
            action.performed += context =>
            {
                if (Flow == null || EvidenceCapture.IsRunning) { return; }
                var v = context.ReadValue<float>();
                if (v > 0f) { Flow.Enqueue(Intent.Press(InputKey.LogOlder, EventTime(context))); }
                else if (v < 0f) { Flow.Enqueue(Intent.Press(InputKey.LogNewer, EventTime(context))); }
            };
            _actions.Add(action);
        }

        private void BindMouse()
        {
            var action = new InputAction("Mouse_Left", InputActionType.Button, "<Mouse>/leftButton");
            action.performed += context =>
            {
                if (Flow == null || EvidenceCapture.IsRunning || context.control.device is not Mouse { added: true } mouse) { return; }
                PressAt(mouse.position.ReadValue(), EventTime(context));
            };
            _actions.Add(action);
        }
    }
}
