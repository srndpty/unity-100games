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
    /// シーンの進行役。設定から <see cref="RtsFlow"/> を作り、キーとマウスを時刻付きの意図にして渡す。毎フレーム今の時刻で <see cref="RtsFlow.Advance"/> を呼ぶ
    /// （撮影中と実時間を止めたテストでは時計で進めない）。マウスの押下は、HUD のボタン → HUD の板 → 対戦中なら面の順に照合する。
    /// タイトルでは飾りの面（始めの配置のまま）を描く。
    /// </summary>
    public sealed class RtsGame : MonoBehaviour
    {
        /// <summary>タイトルの飾りの面のシード。</summary>
        public const int TitleSeed = 59;

        private static int? _seedOverride;
        private static RtsSettings? _settingsOverride;

        [SerializeField] private RtsSettings? _settings;
        [SerializeField] private PanelRenderer? _hudRenderer;
        [SerializeField] private Camera? _camera;
        [SerializeField] private RtsStage? _stage;

        private readonly List<InputAction> _actions = new();
        private RtsAudio? _audio;
        private RtsHud? _hud;
        private Font? _font;
        private Match? _title;
        private int _hudVersion = -1;
        private bool _quitCalled;
        private bool _boardDown;

        public static double Now => Time.realtimeSinceStartupAsDouble;

        /// <summary>終了の処理（PlayMode テストでは差し替えてエディタを閉じない）。</summary>
        public static Action QuitHandler { get; set; } = Application.Quit;

        public RtsFlow Flow { get; private set; } = null!;

        public RtsSettings Settings => _settingsOverride ?? _settings!;

        public RtsHud? Hud => _hud;

        public RtsStage Stage => _stage!;

        public Camera ViewCamera => _camera!;

        /// <summary>マウスの下の面の点（HUD の上・マウスが無ければ null）。</summary>
        public Vec2i? Hover { get; private set; }

        /// <summary>撮影・テストで指すマウスの下の点（設定すると実際のマウスより優先）。</summary>
        public Vec2i? HoverOverride { get; set; }

        public static void SetOverridesForTests(int? firstSeed, RtsSettings? settings)
        {
            _seedOverride = firstSeed;
            _settingsOverride = settings;
        }

        public void Reinitialize(int firstSeed)
        {
            Flow = CreateFlow(firstSeed);
            _audio?.SyncBaseline(Flow.Cues);
            Render();
        }

        private RtsFlow CreateFlow(int seed) => new(Settings.ToRules(), Settings.ToCpu(), seed, Settings.ToFlowSettings());

        private void Awake()
        {
            if (_settings == null || _hudRenderer == null || _camera == null || _stage == null)
            {
                throw new InvalidOperationException("RtsGame の SerializeField が未設定です。");
            }

            Settings.Validate();
            var stageError = _stage.Mismatch();
            if (stageError != null) { throw new InvalidOperationException("Stage が合いません：" + stageError); }

            var seed = EvidenceCapture.IsRunning ? EvidenceCapture.Seed : _seedOverride ?? Environment.TickCount;
            Flow = CreateFlow(seed);
            _title = Match.Create(Settings.ToRules(), TitleSeed);

            var source = GetComponent<AudioSource>();
            if (source == null) { source = gameObject.AddComponent<AudioSource>(); }
            _audio = new RtsAudio(source);
            _audio.SyncBaseline(Flow.Cues);

            // 物理キーごとのアクション（035・037・042）。S はメニューの下と停止の両方。
            Bind(InputButton.Up, "<Keyboard>/upArrow", "<Keyboard>/w");
            Bind(InputButton.Down, "<Keyboard>/downArrow", "<Keyboard>/s");
            Bind(InputButton.Confirm, "<Keyboard>/enter", "<Keyboard>/numpadEnter");
            Bind(InputButton.Cancel, "<Keyboard>/escape");
            Bind(InputButton.Stop, "<Keyboard>/s");
            Bind(InputButton.AttackMove, "<Keyboard>/a");
            Bind(InputButton.BuildBarracks, "<Keyboard>/b");
            Bind(InputButton.BuildDepot, "<Keyboard>/v");
            Bind(InputButton.SelectArmy, "<Keyboard>/space");
            Bind(InputButton.SelectIdleWorker, "<Keyboard>/tab");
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
            if (!hasFocus) { _boardDown = false; }
            Flow.OnFocusChanged(hasFocus);
        }

        private void Update()
        {
            if (!EvidenceCapture.IsRunning && Time.timeScale > 0f) { Flow.Advance(Now); }
            if (Flow.QuitRequested && !_quitCalled)
            {
                _quitCalled = true;
                QuitHandler();
            }

            var mouse = Mouse.current;
            Hover = HoverOverride ?? (mouse != null && !EvidenceCapture.IsRunning ? BoardPointAt(mouse.position.ReadValue()) : null);
            Render();
        }

        public void Render()
        {
            if (Flow == null || _stage == null || _camera == null || _title == null) { return; }
            var aspect = _camera.aspect > 0.1f ? _camera.aspect : 16f / 9f;
            _camera.orthographicSize = RtsLayout.CameraSizeFor(aspect);
            _camera.transform.position = RtsLayout.CameraPosition;
            var hover = HoverOverride ?? Hover;
            _stage.Show(Flow, _title, hover);
            _hud?.Render(Flow, hover);
            _audio?.PlayNew(Flow.Cues, Settings.Volume);
        }

        private void OnHudReloaded(PanelRenderer renderer, VisualElement root, int version)
        {
            if (_hud != null && _hudVersion == version) { return; }
            _hudVersion = version;
            _hud = new RtsHud(root, _font);
            _hud.Render(Flow, HoverOverride ?? Hover);
        }

        /// <summary>画面の点をパネルの座標にする（y を反転、046）。</summary>
        public Vector2? PanelPoint(Vector2 screen)
        {
            var panel = _hud?.Root.panel;
            return panel == null ? (Vector2?)null : RuntimePanelUtils.ScreenToPanel(panel, new Vector2(screen.x, Screen.height - screen.y));
        }

        /// <summary>画面の点の面の座標（世界の座標から変換。面の外も返す）。</summary>
        public Vec2i WorldPoint(Vector2 screen)
        {
            var world = _camera!.ScreenToWorldPoint(new Vector3(screen.x, screen.y, 10f));
            return RtsLayout.Core(world);
        }

        /// <summary>面の座標の点の画面の点（テストと撮影）。</summary>
        public Vector2 ScreenOf(Vec2i p)
        {
            var s = _camera!.WorldToScreenPoint(RtsLayout.World(p));
            return new Vector2(s.x, s.y);
        }

        /// <summary>画面の点の面の座標（HUD の上・画面の外の板の上は null）。</summary>
        public Vec2i? BoardPointAt(Vector2 screen)
        {
            if (_hud != null && PanelPoint(screen) is { } p && (_hud.Blocks(p) || _hud.HitTest(p, Flow) != null)) { return null; }
            return WorldPoint(screen);
        }

        /// <summary>マウスの左の押下：HUD のボタン → HUD の板（何もしない）→ 対戦中なら面。</summary>
        public void PressAt(Vector2 screen, bool right, bool shift, double time)
        {
            if (Flow == null) { return; }
            if (_hud != null && PanelPoint(screen) is { } p)
            {
                if (!right && _hud.HitTest(p, Flow) is { } intent)
                {
                    // マウスで押したボタンも、面のクリックと同じくフォーカスが戻った直後の 1 回を捨てる対象。
                    // 押した時刻を付け、その時刻を含む Tick に当てる（前のフレームの状態に当てない、022）。
                    Flow.Enqueue(intent.AsMouse().At(time));
                    return;
                }

                if (_hud.Blocks(p)) { return; }
            }

            if (Flow.Screen != FlowScreen.Playing) { return; }
            var at = WorldPoint(screen);
            if (right)
            {
                Flow.Enqueue(Intent.Right(at, Flow.Version, time));
                return;
            }

            _boardDown = true;
            Flow.Enqueue(Intent.Down(at, shift, Flow.Version, time));
        }

        /// <summary>マウスの左の離し：面で押したときだけ（箱選択の終わり）。</summary>
        public void ReleaseAt(Vector2 screen, bool shift, double time)
        {
            if (!_boardDown || Flow == null) { return; }
            _boardDown = false;
            Flow.Enqueue(Intent.Up(WorldPoint(screen), shift, Flow.Version, time));
        }

        private static bool Shift() => Keyboard.current is { } k && (k.leftShiftKey.isPressed || k.rightShiftKey.isPressed);

        /// <summary>物理キーごとのアクション。押した瞬間だけ、時刻を付けて意図にする。</summary>
        private void Bind(InputButton button, params string[] paths)
        {
            foreach (var path in paths)
            {
                var action = new InputAction($"{button}_{path}", InputActionType.Button, path);
                action.performed += context =>
                {
                    if (Flow != null && !EvidenceCapture.IsRunning) { Flow.Press(button, context.time); }
                };
                _actions.Add(action);
            }
        }

        private void BindMouse()
        {
            var left = new InputAction("Mouse_left", InputActionType.Button, "<Mouse>/leftButton");
            left.performed += context =>
            {
                if (Flow == null || EvidenceCapture.IsRunning || context.control.device is not Mouse mouse) { return; }
                PressAt(mouse.position.ReadValue(), false, Shift(), context.time);
            };
            left.canceled += context =>
            {
                if (Flow == null || EvidenceCapture.IsRunning || context.control.device is not Mouse mouse) { return; }
                ReleaseAt(mouse.position.ReadValue(), Shift(), context.time);
            };
            _actions.Add(left);
            var right = new InputAction("Mouse_right", InputActionType.Button, "<Mouse>/rightButton");
            right.performed += context =>
            {
                if (Flow == null || EvidenceCapture.IsRunning || context.control.device is not Mouse mouse) { return; }
                PressAt(mouse.position.ReadValue(), true, false, context.time);
            };
            _actions.Add(right);
        }
    }
}
