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
    /// シーンの進行役。設定から <see cref="MobaFlow"/> を作り、キーとマウスを時刻付きの意図にして渡す。毎フレーム今の時刻で <see cref="MobaFlow.Advance"/> を呼ぶ
    /// （撮影中と実時間を止めたテストでは時計で進めない）。マウスの押下は、HUD のボタン → HUD の板 → 対戦中ならレーンの順に照合する。
    /// カメラは自分の英雄を横に追う（倒れている間は泉）。タイトルでは飾りの試合（始めの配置のまま）を描く。
    /// </summary>
    public sealed class MobaGame : MonoBehaviour
    {
        /// <summary>タイトルの飾りの試合のシード。</summary>
        public const int TitleSeed = 60;

        private static int? _seedOverride;
        private static MobaSettings? _settingsOverride;

        [SerializeField] private MobaSettings? _settings;
        [SerializeField] private PanelRenderer? _hudRenderer;
        [SerializeField] private Camera? _camera;
        [SerializeField] private MobaStage? _stage;

        private readonly List<InputAction> _actions = new();
        private MobaAudio? _audio;
        private MobaHud? _hud;
        private Font? _font;
        private Match? _title;
        private int _hudVersion = -1;
        private bool _quitCalled;

        public static double Now => Time.realtimeSinceStartupAsDouble;

        /// <summary>終了の処理（PlayMode テストでは差し替えてエディタを閉じない）。</summary>
        public static Action QuitHandler { get; set; } = Application.Quit;

        public MobaFlow Flow { get; private set; } = null!;

        public MobaSettings Settings => _settingsOverride ?? _settings!;

        public MobaHud? Hud => _hud;

        public MobaStage Stage => _stage!;

        public Camera ViewCamera => _camera!;

        /// <summary>撮影・テストで指すマウスの位置（設定すると実際のマウスより優先。スキルの狙いに使う）。</summary>
        public Vec2i? AimOverride { get; set; }

        public static void SetOverridesForTests(int? firstSeed, MobaSettings? settings)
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

        private MobaFlow CreateFlow(int seed) => new(Settings.ToRules(), Settings.ToCpu(), seed, Settings.ToFlowSettings());

        private void Awake()
        {
            if (_settings == null || _hudRenderer == null || _camera == null || _stage == null)
            {
                throw new InvalidOperationException("MobaGame の SerializeField が未設定です。");
            }

            Settings.Validate();
            var stageError = _stage.Mismatch();
            if (stageError != null) { throw new InvalidOperationException("Stage が合いません：" + stageError); }

            var seed = EvidenceCapture.IsRunning ? EvidenceCapture.Seed : _seedOverride ?? Environment.TickCount;
            Flow = CreateFlow(seed);
            _title = new Match(Settings.ToRules(), TitleSeed);

            var source = GetComponent<AudioSource>();
            if (source == null) { source = gameObject.AddComponent<AudioSource>(); }
            _audio = new MobaAudio(source);
            _audio.SyncBaseline(Flow.Cues);

            // 物理キーごとのアクション（035・037・042）。W はスキルなのでメニューは矢印キーだけ。
            Bind(InputButton.Up, "<Keyboard>/upArrow");
            Bind(InputButton.Down, "<Keyboard>/downArrow");
            Bind(InputButton.Confirm, "<Keyboard>/enter", "<Keyboard>/numpadEnter");
            Bind(InputButton.Cancel, "<Keyboard>/escape");
            Bind(InputButton.Stop, "<Keyboard>/s");
            Bind(InputButton.AttackMove, "<Keyboard>/a");
            Bind(InputButton.Shop, "<Keyboard>/b");
            BindSkill(0, "<Keyboard>/q");
            BindSkill(1, "<Keyboard>/w");
            BindSkill(2, "<Keyboard>/e");
            for (var i = 0; i < 3; i++) { BindBuy(i, $"<Keyboard>/{i + 1}"); }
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

            Render();
        }

        public void Render()
        {
            if (Flow == null || _stage == null || _camera == null || _title == null) { return; }
            var aspect = _camera.aspect > 0.1f ? _camera.aspect : 16f / 9f;
            var size = MobaLayout.CameraSizeFor(aspect);
            _camera.orthographicSize = size;
            var x = CameraFocusX();
            var cx = MobaLayout.CameraX(x, aspect, size);
            _camera.transform.position = new Vector3(cx, MobaLayout.CameraY + (size - MobaLayout.CameraSize), -10f);
            _stage.Show(Flow, _title);
            var half = size * aspect;
            _hud?.Render(Flow, cx - half, cx + half);
            _audio?.PlayNew(Flow.Cues, Settings.Volume);
        }

        /// <summary>カメラが追う世界の x（自分の英雄。倒れている間・タイトルでは泉）。</summary>
        private float CameraFocusX()
        {
            var match = Flow.Match;
            var hero = match?.Hero(MobaFlow.Human);
            if (hero == null || hero.Down) { return MobaLayout.World(Lane.HeroSpawn(MobaFlow.Human)).x; }
            return MobaLayout.World(hero.PreviousPosition, hero.Position, Flow.Alpha).x;
        }

        private void OnHudReloaded(PanelRenderer renderer, VisualElement root, int version)
        {
            if (_hud != null && _hudVersion == version) { return; }
            _hudVersion = version;
            _hud = new MobaHud(root, _font);
            Render();
        }

        /// <summary>画面の点をパネルの座標にする（y を反転、046）。</summary>
        public Vector2? PanelPoint(Vector2 screen)
        {
            var panel = _hud?.Root.panel;
            return panel == null ? (Vector2?)null : RuntimePanelUtils.ScreenToPanel(panel, new Vector2(screen.x, Screen.height - screen.y));
        }

        /// <summary>画面の点のレーンの座標（レーンの外も返す）。</summary>
        public Vec2i WorldPoint(Vector2 screen)
        {
            var world = _camera!.ScreenToWorldPoint(new Vector3(screen.x, screen.y, 10f));
            return MobaLayout.Core(world);
        }

        /// <summary>レーンの座標の点の画面の点（テストと撮影）。</summary>
        public Vector2 ScreenOf(Vec2i p)
        {
            var s = _camera!.WorldToScreenPoint(MobaLayout.World(p));
            return new Vector2(s.x, s.y);
        }

        /// <summary>マウスの押下：HUD のボタン → HUD の板（何もしない）→ 対戦中ならレーン。</summary>
        public void PressAt(Vector2 screen, bool right, double time)
        {
            if (Flow == null) { return; }
            if (_hud != null && PanelPoint(screen) is { } p)
            {
                if (!right && _hud.HitTest(p, Flow) is { } intent)
                {
                    // マウスで押したボタンも、フォーカスが戻った直後の 1 回を捨てる対象。押した時刻の Tick に当てる（022）。
                    Flow.Enqueue(intent.AsMouse().At(time));
                    return;
                }

                if (_hud.Blocks(p)) { return; }
            }

            if (Flow.Screen != FlowScreen.Playing) { return; }
            var at = WorldPoint(screen);
            Flow.Enqueue(right ? Intent.Right(at, Flow.Version, time) : Intent.Down(at, Flow.Version, time));
        }

        /// <summary>スキルの狙い（撮影・テストの指定 → マウスの位置）。</summary>
        public Vec2i Aim()
        {
            if (AimOverride is { } a) { return a; }
            var mouse = Mouse.current;
            return mouse != null ? WorldPoint(mouse.position.ReadValue()) : Lane.HeroSpawn(MobaFlow.Computer);
        }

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

        private void BindSkill(int slot, string path)
        {
            var action = new InputAction($"Skill{slot}", InputActionType.Button, path);
            action.performed += context =>
            {
                if (Flow != null && !EvidenceCapture.IsRunning) { Flow.Enqueue(Intent.Skill(slot, Aim(), Flow.ModeVersion, context.time)); }
            };
            _actions.Add(action);
        }

        /// <summary>1・2・3：強化の画面の項目（開いていなければ Flow が無視する）。</summary>
        private void BindBuy(int index, string path)
        {
            var action = new InputAction($"Buy{index}", InputActionType.Button, path);
            action.performed += context =>
            {
                if (Flow != null && !EvidenceCapture.IsRunning) { Flow.Enqueue(Intent.Ui(UiAction.Buy, Flow.Version, index, context.time)); }
            };
            _actions.Add(action);
        }

        private void BindMouse()
        {
            foreach (var right in new[] { false, true })
            {
                var action = new InputAction(right ? "Mouse_right" : "Mouse_left", InputActionType.Button, right ? "<Mouse>/rightButton" : "<Mouse>/leftButton");
                action.performed += context =>
                {
                    if (Flow == null || EvidenceCapture.IsRunning || context.control.device is not Mouse mouse) { return; }
                    PressAt(mouse.position.ReadValue(), right, context.time);
                };
                _actions.Add(action);
            }
        }
    }
}
