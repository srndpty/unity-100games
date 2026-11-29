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
    /// シーンの進行役。設定から <see cref="MatchFlow"/> を作り、キーとマウスを意図にして渡す。毎フレーム今の時刻で <see cref="MatchFlow.Advance"/> を呼ぶ
    /// （撮影中と実時間を止めたテストでは時計で進めない）。マウスのボタンは、押した位置を HUD のボタン → HUD の板 → 盤のマスの順に照合する。
    /// タイトルでは飾りの地図（固定のシード、全て見える）を描く。
    /// </summary>
    public sealed class HexGame : MonoBehaviour
    {
        /// <summary>タイトルの飾りの地図のシード。</summary>
        public const int TitleSeed = 58;

        private static int? _seedOverride;
        private static HexSettings? _settingsOverride;

        [SerializeField] private HexSettings? _settings;
        [SerializeField] private PanelRenderer? _hudRenderer;
        [SerializeField] private Camera? _camera;
        [SerializeField] private HexStage? _stage;

        private readonly List<InputAction> _actions = new();
        private HexAudio? _audio;
        private HexHud? _hud;
        private Font? _font;
        private Match? _title;
        private int _hudVersion = -1;
        private bool _quitCalled;

        public static double Now => Time.realtimeSinceStartupAsDouble;

        /// <summary>終了の処理（PlayMode テストでは差し替えてエディタを閉じない）。</summary>
        public static Action QuitHandler { get; set; } = Application.Quit;

        public MatchFlow Flow { get; private set; } = null!;

        public HexSettings Settings => _settingsOverride ?? _settings!;

        public HexHud? Hud => _hud;

        public HexStage Stage => _stage!;

        public Camera ViewCamera => _camera!;

        /// <summary>マウスの下のマス（盤の外・HUD の上は −1）。</summary>
        public int HoverTile { get; private set; } = -1;

        public static void SetOverridesForTests(int? firstSeed, HexSettings? settings)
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

        private MatchFlow CreateFlow(int seed) => new(Settings.ToConfig(), Settings.ToAi(), seed, Settings.ToFlowSettings());

        private void Awake()
        {
            if (_settings == null || _hudRenderer == null || _camera == null || _stage == null)
            {
                throw new InvalidOperationException("HexGame の SerializeField が未設定です。");
            }

            Settings.Validate();
            var stageError = _stage.Mismatch();
            if (stageError != null) { throw new InvalidOperationException("Stage が合いません：" + stageError); }

            var seed = EvidenceCapture.IsRunning ? EvidenceCapture.Seed : _seedOverride ?? Environment.TickCount;
            Flow = CreateFlow(seed);
            _title = Match.Create(Settings.ToConfig(), TitleSeed);

            var source = GetComponent<AudioSource>();
            if (source == null) { source = gameObject.AddComponent<AudioSource>(); }
            _audio = new HexAudio(source);
            _audio.SyncBaseline(Flow.Cues);

            Bind(InputButton.Up, "<Keyboard>/w", "<Keyboard>/upArrow");
            Bind(InputButton.Down, "<Keyboard>/s", "<Keyboard>/downArrow");
            Bind(InputButton.Confirm, "<Keyboard>/enter", "<Keyboard>/numpadEnter");
            Bind(InputButton.Cancel, "<Keyboard>/escape");
            Bind(InputButton.NextUnit, "<Keyboard>/space");
            Bind(InputButton.Found, "<Keyboard>/f");
            BindMouse("<Mouse>/leftButton", right: false);
            BindMouse("<Mouse>/rightButton", right: true);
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
            HoverTile = mouse != null && !EvidenceCapture.IsRunning ? BoardTileAt(mouse.position.ReadValue()) : -1;
            Render();
        }

        public void Render()
        {
            if (Flow == null || _stage == null || _camera == null || _title == null) { return; }
            var aspect = _camera.aspect > 0.1f ? _camera.aspect : 16f / 9f;
            _camera.orthographicSize = HexLayout.CameraSizeFor(aspect);
            _camera.transform.position = HexLayout.CameraPosition;
            _stage.Show(Flow, _title);
            _hud?.Render(Flow, _camera, HoverTile);
            _audio?.PlayNew(Flow.Cues, Settings.Volume);
        }

        private void OnHudReloaded(PanelRenderer renderer, VisualElement root, int version)
        {
            if (_hud != null && _hudVersion == version) { return; }
            _hudVersion = version;
            _hud = new HexHud(root, _font);
            _hud.Render(Flow, _camera!, HoverTile);
        }

        /// <summary>画面の点をパネルの座標にする（y を反転、046）。</summary>
        public Vector2? PanelPoint(Vector2 screen)
        {
            var panel = _hud?.Root.panel;
            return panel == null ? (Vector2?)null : RuntimePanelUtils.ScreenToPanel(panel, new Vector2(screen.x, Screen.height - screen.y));
        }

        /// <summary>画面の点の盤のマス（HUD の上・盤の外は −1）。</summary>
        public int BoardTileAt(Vector2 screen)
        {
            if (_hud != null && PanelPoint(screen) is { } p && (_hud.Blocks(p) || _hud.HitTest(p, Flow) != null)) { return -1; }
            var world = _camera!.ScreenToWorldPoint(new Vector3(screen.x, screen.y, 10f));
            return HexLayout.TileAt(world);
        }

        /// <summary>マウスのボタン：HUD のボタン → HUD の板（何もしない）→ 対戦中なら盤のマス。</summary>
        public void PressAt(Vector2 screen, bool right)
        {
            if (Flow == null) { return; }
            if (_hud != null && PanelPoint(screen) is { } p)
            {
                if (!right && _hud.HitTest(p, Flow) is { } intent)
                {
                    // マウスで押したボタンは、盤のクリックと同じくフォーカスが戻った直後の 1 回を捨てる対象
                    Flow.Enqueue(intent.AsMouse());
                    return;
                }

                if (_hud.Blocks(p)) { return; }
            }

            if (Flow.Screen != FlowScreen.Playing) { return; }
            var world = _camera!.ScreenToWorldPoint(new Vector3(screen.x, screen.y, 10f));
            Flow.Enqueue(Intent.Click(HexLayout.TileAt(world), Flow.Version, right));
        }

        /// <summary>物理キーごとのアクション。押した瞬間だけ意図にする。</summary>
        private void Bind(InputButton button, params string[] paths)
        {
            foreach (var path in paths)
            {
                var action = new InputAction($"{button}_{path}", InputActionType.Button, path);
                action.performed += _ =>
                {
                    if (Flow != null && !EvidenceCapture.IsRunning) { Flow.Press(button); }
                };
                _actions.Add(action);
            }
        }

        private void BindMouse(string path, bool right)
        {
            var action = new InputAction($"Mouse_{path}", InputActionType.Button, path);
            action.performed += context =>
            {
                if (Flow == null || EvidenceCapture.IsRunning || context.control.device is not Mouse mouse) { return; }
                PressAt(mouse.position.ReadValue(), right);
            };
            _actions.Add(action);
        }
    }
}
