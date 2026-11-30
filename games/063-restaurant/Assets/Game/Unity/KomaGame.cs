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
    /// シーンの進行役。設定から <see cref="DinerFlow"/> を作り、マウスの押下とキーの押下を、起きた時刻つきの <see cref="Intent"/> にして渡す（022）。
    /// 左クリックは HUD（メニューの行・予約の札）を先に照合し、帯の上でなければ店の座標（Core の単位）にする。右クリックは取り消し。
    /// 毎フレーム、今の時刻で <see cref="DinerFlow.Advance"/> を呼ぶ。Stage・HUD・効果音はその Tick の状態を写すだけ。
    /// 撮影中は実時間でも入力でも進めず、台本が Tick を進める。
    /// </summary>
    public sealed class KomaGame : MonoBehaviour
    {
        private static int? _seedOverride;
        private static KomaSettings? _settingsOverride;

        [SerializeField] private KomaSettings? _settings;
        [SerializeField] private PanelRenderer? _hudRenderer;
        [SerializeField] private Camera? _camera;
        [SerializeField] private KomaStage? _stage;

        private readonly List<InputAction> _actions = new();
        private KomaAudio? _audio;
        private KomaHud? _hud;
        private Font? _font;
        private int _hudVersion = -1;
        private bool _quitCalled;

        /// <summary>入力の時刻と Flow の時計（<see cref="InputAction.CallbackContext.time"/> と同じ時計）。</summary>
        public static double Now => Time.realtimeSinceStartupAsDouble;

        /// <summary>終了の処理（PlayMode テストでは差し替えてエディタを閉じない）。</summary>
        public static Action QuitHandler { get; set; } = Application.Quit;

        public DinerFlow Flow { get; private set; } = null!;

        public KomaSettings Settings => _settingsOverride ?? _settings!;

        public KomaHud? Hud => _hud;

        public KomaStage Stage => _stage!;

        public Camera ViewCamera => _camera!;

        /// <summary>撮影・テストで指している物を差し替える（null ならマウスの位置）。</summary>
        public ClickTarget? HoverOverride { get; set; }

        /// <summary>PlayMode テスト用：シーンを読み直しても同じ最初のシード・設定を使う。</summary>
        public static void SetOverridesForTests(int? firstSeed, KomaSettings? settings)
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

        private DinerFlow CreateFlow(int seed) => new(Settings.ToConfig(), seed, Settings.ToFlowSettings());

        private void Awake()
        {
            if (_settings == null || _hudRenderer == null || _camera == null || _stage == null)
            {
                throw new InvalidOperationException("KomaGame の SerializeField が未設定です。");
            }

            Settings.Validate();
            var stageError = _stage.Mismatch();
            if (stageError != null) { throw new InvalidOperationException("Stage が合いません：" + stageError); }

            // 撮影中は固定のシード。ふだんは起動時の値から試合ごとに進める（010）。
            var seed = EvidenceCapture.IsRunning ? EvidenceCapture.Seed : _seedOverride ?? Environment.TickCount;
            Flow = CreateFlow(seed);

            var source = GetComponent<AudioSource>();
            if (source == null) { source = gameObject.AddComponent<AudioSource>(); }
            _audio = new KomaAudio(source);
            _audio.SyncBaseline(Flow.Cues);

            Bind(InputKey.Up, "<Keyboard>/w", "<Keyboard>/upArrow");
            Bind(InputKey.Down, "<Keyboard>/s", "<Keyboard>/downArrow");
            Bind(InputKey.Confirm, "<Keyboard>/enter", "<Keyboard>/numpadEnter", "<Keyboard>/space");
            Bind(InputKey.Cancel, "<Keyboard>/escape");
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
            // 撮影中はフォーカスで止めない（038）。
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
            if (Flow == null || _stage == null || _camera == null) { return; }
            var aspect = _camera.aspect > 0.1f ? _camera.aspect : 16f / 9f;
            _camera.orthographicSize = KomaLayout.CameraSizeFor(aspect);
            _camera.transform.position = KomaLayout.CameraPosition;
            _stage.Show(Flow, HoverOverride ?? CurrentHover());
            _hud?.Render(Flow);
            _audio?.PlayNew(Flow.Cues, Settings.Volume);
        }

        private ClickTarget CurrentHover()
        {
            var mouse = Mouse.current;
            if (mouse == null || EvidenceCapture.IsRunning || Flow.Screen != FlowScreen.Service) { return default; }
            var screen = mouse.position.ReadValue();
            if (_hud != null && PanelPoint(screen) is { } p && _hud.Blocks(p)) { return default; }
            return DinerFlow.Resolve(KomaLayout.Layout, WorldPoint(screen));
        }

        private void OnHudReloaded(PanelRenderer renderer, VisualElement root, int version)
        {
            if (_hud != null && _hudVersion == version) { return; }
            _hudVersion = version;
            _hud = new KomaHud(root, _font);

            // 作った直後に一度描き、UXML の初期状態を見せない。
            _hud.Render(Flow);
        }

        /// <summary>画面の点をパネルの座標にする（y を反転、046）。</summary>
        public Vector2? PanelPoint(Vector2 screen)
        {
            var panel = _hud?.Root.panel;
            return panel == null ? (Vector2?)null : RuntimePanelUtils.ScreenToPanel(panel, new Vector2(screen.x, Screen.height - screen.y));
        }

        /// <summary>画面の点の店の座標（Core の単位）。</summary>
        public Vec2i WorldPoint(Vector2 screen)
        {
            var world = _camera!.ScreenToWorldPoint(new Vector3(screen.x, screen.y, 10f));
            return KomaLayout.Core(world);
        }

        /// <summary>店の座標の点の画面の点（テストと撮影）。</summary>
        public Vector2 ScreenOf(Vec2i p)
        {
            var s = _camera!.WorldToScreenPoint(KomaLayout.World(p));
            return new Vector2(s.x, s.y);
        }

        /// <summary>左クリック：HUD のボタン → HUD の帯（何もしない）→ 営業中なら店の中。右クリック：取り消し。</summary>
        public void PressAt(Vector2 screen, bool right, double time)
        {
            if (Flow == null) { return; }
            if (_hud != null && PanelPoint(screen) is { } p)
            {
                if (!right && _hud.HitTest(p, Flow) is { } intent)
                {
                    Flow.Enqueue(intent.Kind == IntentKind.CancelTask ? Intent.CancelTask(intent.Value, time) : Intent.MenuPick(intent.Value, intent.Version, time));
                    return;
                }

                if (_hud.Blocks(p)) { return; }
            }

            if (Flow.Screen == FlowScreen.HowTo)
            {
                Flow.Enqueue(Intent.Back(time));
                return;
            }

            if (Flow.Screen != FlowScreen.Service) { return; }
            if (right)
            {
                Flow.Enqueue(Intent.Back(time));
                return;
            }

            var at = WorldPoint(screen);
            Flow.Enqueue(Intent.Select(at.X, at.Y, time));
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
                    if (Flow != null && !EvidenceCapture.IsRunning) { Flow.Enqueue(Intent.Press(key, EventTime(context))); }
                };
                _actions.Add(action);
            }
        }

        private void BindMouse()
        {
            foreach (var (path, right) in new[] { ("<Mouse>/leftButton", false), ("<Mouse>/rightButton", true) })
            {
                var action = new InputAction("Mouse_" + path, InputActionType.Button, path);
                action.performed += context =>
                {
                    if (Flow == null || EvidenceCapture.IsRunning || context.control.device is not Mouse mouse) { return; }
                    PressAt(mouse.position.ReadValue(), right, EventTime(context));
                };
                _actions.Add(action);
            }
        }
    }
}
