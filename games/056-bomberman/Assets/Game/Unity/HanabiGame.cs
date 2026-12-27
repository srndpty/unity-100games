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
    /// シーンの進行役。設定から <see cref="BombFlow"/> を作り、物理キーごとの押下と解放を、起きた時刻つきの <see cref="Intent"/> にして渡す（035・037・042）。
    /// 毎フレーム、今の時刻で <see cref="BombFlow.Advance"/> を呼び、入力はその時刻を含む Tick に効く（フレームの長さに依らない、022）。
    /// Stage・HUD・効果音はその Tick の状態を写すだけ。撮影中は実時間でも入力でも進めず、台本が Tick を進める。
    /// </summary>
    public sealed class HanabiGame : MonoBehaviour
    {
        private static int? _seedOverride;
        private static HanabiSettings? _settingsOverride;

        [SerializeField] private HanabiSettings? _settings;
        [SerializeField] private PanelRenderer? _hudRenderer;
        [SerializeField] private Camera? _camera;
        [SerializeField] private HanabiStage? _stage;

        private readonly List<InputAction> _actions = new();
        private HanabiAudio? _audio;
        private HanabiHud? _hud;
        private Font? _font;
        private int _hudVersion = -1;
        private int _renderedScreen = -1;
        private bool _quitCalled;

        /// <summary>入力の時刻と Flow の時計（<see cref="InputAction.CallbackContext.time"/> と同じ時計）。</summary>
        public static double Now => Time.realtimeSinceStartupAsDouble;

        /// <summary>終了の処理（PlayMode テストでは差し替えてエディタを閉じない）。</summary>
        public static Action QuitHandler { get; set; } = Application.Quit;

        public BombFlow Flow { get; private set; } = null!;

        public HanabiSettings Settings => _settingsOverride ?? _settings!;

        public HanabiHud? Hud => _hud;

        public HanabiStage Stage => _stage!;

        public Camera ViewCamera => _camera!;

        /// <summary>PlayMode テスト用：シーンを読み直しても同じ最初のシードと設定を使う。</summary>
        public static void SetOverridesForTests(int? firstSeed, HanabiSettings? settings)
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

        private BombFlow CreateFlow(int seed) => new(Settings.ToConfig(), Settings.ToCpu(), seed, Settings.ToFlowSettings());

        private void Awake()
        {
            if (_settings == null || _hudRenderer == null || _camera == null || _stage == null)
            {
                throw new InvalidOperationException("HanabiGame の SerializeField が未設定です。");
            }

            Settings.Validate();
            var stageError = _stage.Mismatch();
            if (stageError != null) { throw new InvalidOperationException("Stage が合いません：" + stageError); }

            // 撮影中は固定のシード。ふだんは起動時の値から試合ごとに進める（010）。
            var seed = EvidenceCapture.IsRunning ? EvidenceCapture.Seed : _seedOverride ?? Environment.TickCount;
            Flow = CreateFlow(seed);

            var source = GetComponent<AudioSource>();
            if (source == null) { source = gameObject.AddComponent<AudioSource>(); }
            _audio = new HanabiAudio(source);
            _audio.SyncBaseline(Flow.Cues);

            Bind(InputButton.Up, "<Keyboard>/w", "<Keyboard>/upArrow");
            Bind(InputButton.Down, "<Keyboard>/s", "<Keyboard>/downArrow");
            Bind(InputButton.Left, "<Keyboard>/a", "<Keyboard>/leftArrow");
            Bind(InputButton.Right, "<Keyboard>/d", "<Keyboard>/rightArrow");
            Bind(InputButton.Bomb, "<Keyboard>/space", "<Keyboard>/j");
            Bind(InputButton.Confirm, "<Keyboard>/enter", "<Keyboard>/numpadEnter");
            Bind(InputButton.Cancel, "<Keyboard>/escape");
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
            _camera.orthographicSize = StageLayout.CameraSizeFor(aspect);
            _camera.transform.position = StageLayout.CameraPosition;
            _stage.Show(Flow);
            if (_hud != null)
            {
                _hud.Render(Flow);
                _renderedScreen = Flow.ScreenVersion;
            }
            _audio?.PlayNew(Flow.Cues, Settings.Volume);
        }

        private void OnHudReloaded(PanelRenderer renderer, VisualElement root, int version)
        {
            if (_hud != null && _hudVersion == version) { return; }
            _hudVersion = version;
            _hud = new HanabiHud(root, _font);

            // 作った直後に一度描き、UXML の初期状態を見せない。
            _hud.Render(Flow);
            _renderedScreen = Flow.ScreenVersion;
        }

        /// <summary>入力イベントが起きた時刻。今より後にはしない。</summary>
        private static double EventTime(InputAction.CallbackContext context) => Math.Min(context.time, Now);

        /// <summary>物理キーごとのアクション。押下と解放を、キーの番号と起きた時刻つきで送る。</summary>
        private void Bind(InputButton button, params string[] paths)
        {
            for (var key = 0; key < paths.Length; key++)
            {
                var id = key;
                var action = new InputAction($"{button}_{paths[key]}", InputActionType.Button, paths[key]);
                action.performed += context =>
                {
                    if (Flow != null && !EvidenceCapture.IsRunning) { Flow.EnqueueReceived(Intent.Press(button, id, EventTime(context)), _renderedScreen); }
                };
                action.canceled += context =>
                {
                    if (Flow != null && !EvidenceCapture.IsRunning) { Flow.EnqueueReceived(Intent.Release(button, id, EventTime(context)), _renderedScreen); }
                };
                _actions.Add(action);
            }
        }
    }
}
