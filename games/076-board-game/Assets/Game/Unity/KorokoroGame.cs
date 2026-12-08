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
    /// <summary>知らせの色合い。</summary>
    public enum NoticeTone
    {
        Plain,
        Good,
        Bad,
    }

    /// <summary>
    /// シーンの進行役。設定から <see cref="PartyFlow"/> を作り、キーの押下を、起きた時刻と押したときの受付の版を付けた <see cref="Intent"/> にして渡す。
    /// 毎フレーム、意図を当ててから時計を進める（<see cref="PartyFlow.Advance"/>）。
    /// 撮影中は実時間でも入力でも進めず、台本が Tick を進める。テストで実時間を止めた間（timeScale 0）は意図だけを当てる。
    /// </summary>
    public sealed class KorokoroGame : MonoBehaviour
    {
        private const FlowEvents GoodEvents = FlowEvents.CoinsUp | FlowEvents.Lap | FlowEvents.Won;
        private const FlowEvents BadEvents = FlowEvents.CoinsDown | FlowEvents.Rest | FlowEvents.Lost;

        private static int? _seedOverride;
        private static KorokoroSettings? _settingsOverride;

        [SerializeField] private KorokoroSettings? _settings;
        [SerializeField] private PanelRenderer? _hudRenderer;
        [SerializeField] private Camera? _camera;
        [SerializeField] private KorokoroStage? _stage;

        private readonly List<InputAction> _actions = new();
        private KorokoroAudio? _audio;
        private KorokoroHud? _hud;
        private Font? _font;
        private int _hudVersion = -1;
        private int _noticeMatch = -1;
        private bool _quitCalled;

        /// <summary>入力の時刻と Flow の時計（<see cref="InputAction.CallbackContext.time"/> と同じ時計）。</summary>
        public static double Now => Time.realtimeSinceStartupAsDouble;

        /// <summary>終了の処理（PlayMode テストでは差し替えてエディタを閉じない）。</summary>
        public static Action QuitHandler { get; set; } = Application.Quit;

        public PartyFlow Flow { get; private set; } = null!;

        public KorokoroSettings Settings => _settingsOverride ?? _settings!;

        public KorokoroHud? Hud => _hud;

        public KorokoroStage Stage => _stage!;

        public Camera ViewCamera => _camera!;

        /// <summary>下の帯の知らせ（最後に出たもの。試合が替わる・タイトルへ戻ると消える）。</summary>
        public string Notice { get; private set; } = string.Empty;

        public NoticeTone Tone { get; private set; }

        /// <summary>前の描画で取り出した出来事（テスト用）。</summary>
        public FlowEvents LastEvents { get; private set; }

        /// <summary>PlayMode テスト用：シーンを読み直しても同じ最初のシード・設定を使う。</summary>
        public static void SetOverridesForTests(int? firstSeed, KorokoroSettings? settings)
        {
            _seedOverride = firstSeed;
            _settingsOverride = settings;
        }

        /// <summary>最初のシードを差し替えて Flow を作り直す（撮影・テスト）。</summary>
        public void Reinitialize(int firstSeed)
        {
            Flow = CreateFlow(firstSeed);
            Notice = string.Empty;
            Tone = NoticeTone.Plain;
            _noticeMatch = -1;
            Render();
        }

        private PartyFlow CreateFlow(int seed) => new(Settings.ToPartyConfig(), Settings.ToPlayConfig(), seed);

        private void Awake()
        {
            if (_settings == null || _hudRenderer == null || _camera == null || _stage == null)
            {
                throw new InvalidOperationException("KorokoroGame の SerializeField が未設定です。");
            }

            Settings.Validate();
            var stageError = _stage.Mismatch();
            if (stageError != null) { throw new InvalidOperationException("Stage が合いません：" + stageError); }

            // 撮影中は固定のシード。ふだんは起動時の値から試合ごとに進める（010）
            var seed = EvidenceCapture.IsRunning ? EvidenceCapture.Seed : _seedOverride ?? (Environment.TickCount & int.MaxValue);
            Flow = CreateFlow(seed);

            var source = GetComponent<AudioSource>();
            if (source == null) { source = gameObject.AddComponent<AudioSource>(); }
            _audio = new KorokoroAudio(source);

            Bind(InputKey.Up, 0, "<Keyboard>/upArrow", "<Keyboard>/w");
            Bind(InputKey.Down, 0, "<Keyboard>/downArrow", "<Keyboard>/s");
            Bind(InputKey.Confirm, 0, "<Keyboard>/space", "<Keyboard>/enter", "<Keyboard>/numpadEnter");
            Bind(InputKey.Back, 0, "<Keyboard>/escape");
            Bind(InputKey.Die, (int)Core.DieKind.Normal, "<Keyboard>/leftArrow", "<Keyboard>/a", "<Keyboard>/1", "<Keyboard>/numpad1");
            Bind(InputKey.Die, (int)Core.DieKind.Small, "<Keyboard>/rightArrow", "<Keyboard>/d", "<Keyboard>/2", "<Keyboard>/numpad2");
            Bind(InputKey.Fast, 0, "<Keyboard>/f");
            Bind(InputKey.Rematch, 0, "<Keyboard>/r");
            Bind(InputKey.Title, 0, "<Keyboard>/t");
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

            // 試合が替わったら、またタイトル・遊び方では前の試合の知らせを残さない（021・052）
            if (Flow.MatchNumber != _noticeMatch || Flow.Screen is FlowScreen.Title or FlowScreen.HowTo)
            {
                _noticeMatch = Flow.MatchNumber;
                Notice = string.Empty;
                Tone = NoticeTone.Plain;
            }

            if (toast.Length > 0)
            {
                Notice = toast;
                Tone = (events & BadEvents) != 0 ? NoticeTone.Bad : (events & GoodEvents) != 0 ? NoticeTone.Good : NoticeTone.Plain;
            }

            _audio?.Play(events, Settings.Volume);
            var aspect = _camera.aspect > 0.1f ? _camera.aspect : 16f / 9f;
            _camera.orthographicSize = KorokoroLayout.CameraSizeFor(aspect);
            _camera.transform.position = KorokoroLayout.CameraPositionFor(aspect);
            _stage.Show(Flow);
            _hud?.Render(Flow, Notice, Tone, PanelOfWorld, LayoutKey());
        }

        private static int LayoutKey() => (Screen.width * 8192) + Screen.height;

        private void OnHudReloaded(PanelRenderer renderer, VisualElement root, int version)
        {
            if (_hud != null && _hudVersion == version) { return; }
            _hudVersion = version;
            _hud = new KorokoroHud(root, _font, Flow.Board);

            // 作った直後に一度描き、UXML の初期状態を見せない
            _hud.Render(Flow, Notice, Tone, PanelOfWorld, LayoutKey());
        }

        /// <summary>ワールドの点のパネルの座標（マスの札の位置。y を反転、046）。</summary>
        public Vector2? PanelOfWorld(Vector3 world)
        {
            var panel = _hud?.Root.panel;
            if (panel == null || _camera == null) { return null; }
            var screen = _camera.WorldToScreenPoint(world);
            return RuntimePanelUtils.ScreenToPanel(panel, new Vector2(screen.x, Screen.height - screen.y));
        }

        /// <summary>入力イベントが起きた時刻。今より後にはしない。</summary>
        private static double EventTime(InputAction.CallbackContext context) => Math.Min(context.time, Now);

        /// <summary>物理キーごとのアクション（035・037）。押した瞬間だけ、時刻と押したときの受付の版を付けて意図にする。</summary>
        private void Bind(InputKey key, int value, params string[] paths)
        {
            foreach (var path in paths)
            {
                var action = new InputAction($"{key}{value}_{path}", InputActionType.Button, path);
                action.performed += context =>
                {
                    if (Flow == null || EvidenceCapture.IsRunning) { return; }
                    Flow.Enqueue(Intent.Press(key, value, Flow.InputVersion, EventTime(context)));
                };
                _actions.Add(action);
            }
        }
    }
}
