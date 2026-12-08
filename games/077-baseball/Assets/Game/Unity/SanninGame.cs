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
    /// <summary>カメラの 2 つの視点。投打の場面は捕手の後ろ、打球の後とメニューは球場の見下ろし。どちらも Core の状態だけから決める。</summary>
    public static class SanninView
    {
        public static readonly Vector3 PitchPosition = new(0f, 1.9f, -5.2f);
        public static readonly Vector3 PitchTarget = new(0f, 1.0f, 9f);
        public const float PitchFov = 36f;

        /// <summary>見下ろしの視点。右の欄に球場が隠れないよう、少し一塁側から見る。</summary>
        public static readonly Vector3 FieldPosition = new(6f, 44f, -32f);
        public static readonly Vector3 FieldTarget = new(6f, 0f, 40f);
        public const float FieldFov = 50f;

        /// <summary>捕手の後ろの視点を使うか（投球を選ぶ・ワインドアップ・投球中・1 球の判定）。</summary>
        public static bool PitchViewFor(BallFlow flow)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            var game = flow.Game;
            if (game == null || flow.Screen == FlowScreen.Title || flow.Screen == FlowScreen.HowTo || flow.Screen == FlowScreen.Result) { return false; }
            return game.Phase is BallPhase.PitchSelect or BallPhase.Windup or BallPhase.InFlight or BallPhase.PitchResult;
        }

        public static void Apply(Camera camera, bool pitchView)
        {
            if (camera == null) { throw new ArgumentNullException(nameof(camera)); }
            var position = pitchView ? PitchPosition : FieldPosition;
            camera.transform.position = position;
            camera.transform.rotation = Quaternion.LookRotation((pitchView ? PitchTarget : FieldTarget) - position, Vector3.up);
            camera.fieldOfView = pitchView ? PitchFov : FieldFov;
        }
    }

    /// <summary>
    /// シーンの進行役。設定から <see cref="BallFlow"/> を作り、キーの押下（矢印は解放も）を、起きた時刻と押したときの受付の版を付けた <see cref="Intent"/> にして渡す。
    /// 毎フレーム、意図を当ててから時計を進める（<see cref="BallFlow.Advance"/>）。
    /// 撮影中は実時間でも入力でも進めず、台本が Tick を進める。テストで実時間を止めた間（timeScale 0）は意図だけを当てる。
    /// </summary>
    public sealed class SanninGame : MonoBehaviour
    {
        private const FlowEvents GoodEvents = FlowEvents.Hit | FlowEvents.HomeRun | FlowEvents.Won;
        private const FlowEvents BadEvents = FlowEvents.Lost;

        private static int? _seedOverride;
        private static SanninSettings? _settingsOverride;

        [SerializeField] private SanninSettings? _settings;
        [SerializeField] private PanelRenderer? _hudRenderer;
        [SerializeField] private Camera? _camera;
        [SerializeField] private SanninStage? _stage;

        private readonly List<InputAction> _actions = new();
        private SanninAudio? _audio;
        private SanninHud? _hud;
        private Font? _font;
        private int _hudVersion = -1;
        private int _noticeMatch = -1;
        private bool _quitCalled;

        /// <summary>入力の時刻と Flow の時計（<see cref="InputAction.CallbackContext.time"/> と同じ時計）。</summary>
        public static double Now => Time.realtimeSinceStartupAsDouble;

        /// <summary>終了の処理（PlayMode テストでは差し替えてエディタを閉じない）。</summary>
        public static Action QuitHandler { get; set; } = Application.Quit;

        public BallFlow Flow { get; private set; } = null!;

        public SanninSettings Settings => _settingsOverride ?? _settings!;

        public SanninHud? Hud => _hud;

        public SanninStage Stage => _stage!;

        public Camera ViewCamera => _camera!;

        /// <summary>下の帯の知らせ（最後に出たもの。試合が替わる・タイトルへ戻ると消える）。</summary>
        public string Notice { get; private set; } = string.Empty;

        public NoticeTone Tone { get; private set; }

        /// <summary>前の描画で取り出した出来事（テスト・撮影用）。</summary>
        public FlowEvents LastEvents { get; private set; }

        /// <summary>PlayMode テスト用：シーンを読み直しても同じ最初のシード・設定を使う。</summary>
        public static void SetOverridesForTests(int? firstSeed, SanninSettings? settings)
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

        private BallFlow CreateFlow(int seed) => new(Settings.ToBallConfig(), Settings.ToFlowConfig(), seed);

        private void Awake()
        {
            if (_settings == null || _hudRenderer == null || _camera == null || _stage == null)
            {
                throw new InvalidOperationException("SanninGame の SerializeField が未設定です。");
            }

            Settings.Validate();
            var stageError = _stage.Mismatch();
            if (stageError != null) { throw new InvalidOperationException("Stage が合いません：" + stageError); }

            // 撮影中は固定のシード。ふだんは起動時の値から試合ごとに進める（010）
            var seed = EvidenceCapture.IsRunning ? EvidenceCapture.Seed : _seedOverride ?? (Environment.TickCount & int.MaxValue);
            Flow = CreateFlow(seed);

            var source = GetComponent<AudioSource>();
            if (source == null) { source = gameObject.AddComponent<AudioSource>(); }
            _audio = new SanninAudio(source);

            Bind(InputKey.Up, 0, true, "<Keyboard>/upArrow");
            Bind(InputKey.Down, 0, true, "<Keyboard>/downArrow");
            Bind(InputKey.Left, 0, true, "<Keyboard>/leftArrow");
            Bind(InputKey.Right, 0, true, "<Keyboard>/rightArrow");
            Bind(InputKey.Confirm, 0, false, "<Keyboard>/space", "<Keyboard>/enter", "<Keyboard>/numpadEnter");
            Bind(InputKey.Back, 0, false, "<Keyboard>/escape");
            Bind(InputKey.Kind, (int)PitchKind.Straight, false, "<Keyboard>/1", "<Keyboard>/numpad1");
            Bind(InputKey.Kind, (int)PitchKind.Curve, false, "<Keyboard>/2", "<Keyboard>/numpad2");
            Bind(InputKey.Kind, (int)PitchKind.Slow, false, "<Keyboard>/3", "<Keyboard>/numpad3");
            Bind(InputKey.Fast, 0, false, "<Keyboard>/f");
            Bind(InputKey.Rematch, 0, false, "<Keyboard>/r");
            Bind(InputKey.Title, 0, false, "<Keyboard>/t");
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
            var pitchView = SanninView.PitchViewFor(Flow);
            SanninView.Apply(_camera, pitchView);
            _stage.Show(Flow, pitchView);
            _hud?.Render(Flow, Notice, Tone);
        }

        private void OnHudReloaded(PanelRenderer renderer, VisualElement root, int version)
        {
            if (_hud != null && _hudVersion == version) { return; }
            _hudVersion = version;
            _hud = new SanninHud(root, _font, Settings.ToBallConfig());

            // 作った直後に一度描き、UXML の初期状態を見せない
            _hud.Render(Flow, Notice, Tone);
        }

        /// <summary>入力イベントが起きた時刻。今より後にはしない。</summary>
        private static double EventTime(InputAction.CallbackContext context) => Math.Min(context.time, Now);

        /// <summary>
        /// 物理キーごとのアクション（035・037）。矢印は Flow が押している状態をキーごとに持つので、1 つの意図に 1 つの物理キーだけを割り当てる。押した瞬間に、時刻と押したときの受付の版を付けて意図にする。
        /// <paramref name="release"/> なら離した瞬間も送る（押している間カーソルが動く矢印）。
        /// </summary>
        private void Bind(InputKey key, int value, bool release, params string[] paths)
        {
            foreach (var path in paths)
            {
                var action = new InputAction($"{key}{value}_{path}", InputActionType.Button, path);
                action.performed += context =>
                {
                    if (Flow == null || EvidenceCapture.IsRunning) { return; }
                    Flow.Enqueue(Intent.Press(key, release ? 1 : value, Flow.InputVersion, EventTime(context)));
                };
                if (release)
                {
                    action.canceled += context =>
                    {
                        if (Flow == null || EvidenceCapture.IsRunning) { return; }
                        Flow.Enqueue(Intent.Release(key, Flow.InputVersion, EventTime(context)));
                    };
                }

                _actions.Add(action);
            }
        }
    }
}
