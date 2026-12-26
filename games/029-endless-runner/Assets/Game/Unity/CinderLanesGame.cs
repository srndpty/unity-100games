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
    /// 入力・カメラ・HUD・音をつなぐ。キーの押下と画面の操作は、起きた時刻つきの意図（<see cref="Intent"/>）の 1 本の列にして App へ渡す。
    /// </summary>
    [RequireComponent(typeof(AudioSource))]
    public sealed class CinderLanesGame : MonoBehaviour
    {
        [SerializeField] private CinderLanesSettings _settings;
        [SerializeField] private PanelRenderer _hudRenderer;
        [SerializeField] private Camera _camera;
        [SerializeField] private CinderLanesStage _stage;

        /// <summary>カメラの自機からの位置（m）。横は自機の横位置の <see cref="CameraFollow"/> 倍だけ追う。</summary>
        public static readonly Vector3 CameraOffset = new(0, 2.8f, -5f);

        public const float CameraFollow = .45f;

        /// <summary>ぶつかったときのカメラの揺れの長さ（秒）と大きさ（m）。</summary>
        public const float ShakeSeconds = .45f;

        public const float ShakeAmplitude = .22f;

        /// <summary>ぶつかってから結果のパネルを出すまでの秒数（倒れる様子を見せる。操作はすぐ受け付ける）。</summary>
        public const float ResultPanelDelay = .8f;

        // 種類の違う操作も起きた順に 1 本の列で処理する。Pointer は HUD のボタン由来（フォーカス復帰直後は捨てる）。
        // ReceivedOn は受け取った時の画面の版：列を処理する間に画面が替わったら、前の画面への操作は Flow が捨てる。
        private readonly List<(Intent Intent, bool Pointer, int ReceivedOn)> _intents = new();
        private readonly List<InputAction> _actions = new();
        private readonly List<AudioClip> _clips = new();
        private readonly List<(FlowEvents Event, AudioClip Clip)> _sounds = new();
        private bool _hasFocus = true;
        private int _focusRestoredFrame = -2;
        private VisualElement _root;
        private int _version = -1;
        private object _shownHud;
        private Font _font;
        private AudioSource _audio;

        public RunnerFlow Flow { get; private set; }

        public CinderLanesSettings Settings => _settings;

        public CinderLanesStage Stage => _stage;

        public Camera ViewCamera => _camera;

        public VisualElement HudRoot => _root;

        /// <summary>直前に <see cref="ConsumeEvents"/> で取り出した出来事（撮影台本が場面を待つのに使う）。</summary>
        public FlowEvents LastEvents { get; private set; }

        /// <summary>終了ボタンの処理。エディタでは Application.Quit が働かないので、テストが差し替えて確かめる。</summary>
        public Action QuitHandler { get; set; } = Application.Quit;

        /// <summary>入力と時刻の時計（秒）。Input System のイベントの時刻と同じ時計。</summary>
        public static double Now => Time.realtimeSinceStartupAsDouble;

        private void Awake()
        {
            var rules = _settings.BuildRules();
            _stage.Initialize(rules);

            // 遠くのチャンクの出現を隠すフォグは、設定の先読み距離から決める（シーンの値より設定を優先する）。
            (RenderSettings.fogStartDistance, RenderSettings.fogEndDistance) = FogRange(rules.Config.LookAheadMeters);

            // 再戦は新しいシード（起動時の値から試合ごとに 1 進める。010 の知見）。撮影中は固定のシード。
            Flow = new RunnerFlow(rules, EvidenceCapture.IsRunning ? EvidenceCapture.Seed : Environment.TickCount, _settings.ResultGuardTicks);
            _audio = GetComponent<AudioSource>();
            _audio.playOnAwake = false;
            _audio.volume = _settings.Volume;
            _audio.mute = AudioPolicy.ShouldMute;

            // 1 フレームに複数の出来事が起きたら、この順で最初の 1 つだけ鳴らす。
            _sounds.Add((FlowEvents.Crashed, Tone("Crash", 300, 60, .5f)));
            _sounds.Add((FlowEvents.SpedUp, Tone("SpeedUp", 600, 1200, .25f)));
            _sounds.Add((FlowEvents.Started, Tone("Start", 520, 780, .12f)));
            _sounds.Add((FlowEvents.Jumped, Tone("Jump", 420, 840, .1f)));
            _sounds.Add((FlowEvents.Slid, Tone("Slide", 500, 220, .1f)));
            _sounds.Add((FlowEvents.Steered, Tone("Steer", 700, 760, .04f)));
            _sounds.Add((FlowEvents.Landed, Tone("Land", 160, 120, .04f)));

            Bind(IntentKind.Submit, "<Keyboard>/enter", "<Keyboard>/numpadEnter");
            Bind(IntentKind.SharedSubmit, "<Keyboard>/space");
            Bind(IntentKind.TogglePause, "<Keyboard>/escape", "<Keyboard>/p");
            Bind(IntentKind.Restart, "<Keyboard>/r");
            Bind(IntentKind.BackToTitle, "<Keyboard>/t");

            // Space はタイトル・結果では決定、プレイ中はジャンプ（Flow がそれぞれの画面で片方だけを受け付ける）。
            // 遊ぶ操作と兼用の決定は Space だけなので、結果で待たせるのも Space だけ。
            Press(RunMove.Left, "<Keyboard>/a", "<Keyboard>/leftArrow");
            Press(RunMove.Right, "<Keyboard>/d", "<Keyboard>/rightArrow");
            Press(RunMove.Jump, "<Keyboard>/w", "<Keyboard>/upArrow", "<Keyboard>/space");
            Press(RunMove.Slide, "<Keyboard>/s", "<Keyboard>/downArrow");

            _font = Font.CreateDynamicFontFromOSFont("Yu Gothic", 24);
            _hudRenderer.RegisterUIReloadCallback(OnHudReloaded);
            Render();
        }

        private bool AcceptInput() => _hasFocus && !EvidenceCapture.IsRunning;

        private void Bind(IntentKind kind, params string[] bindings) =>
            NewAction(kind.ToString(), bindings).performed += context => Queue(Intent.Of(kind, EventTime(context)), false);

        private void Press(RunMove move, params string[] bindings) =>
            NewAction(move.ToString(), bindings).performed += context => Queue(Intent.Press(move, EventTime(context)), false);

        /// <summary>入力イベントが起きた時刻。今より後にはしない。</summary>
        private static double EventTime(InputAction.CallbackContext context) => Math.Min(context.time, Now);

        private InputAction NewAction(string name, params string[] bindings)
        {
            var action = new InputAction(name, InputActionType.Button);
            foreach (var binding in bindings) { action.AddBinding(binding); }
            action.Enable();
            _actions.Add(action);
            return action;
        }

        private void Queue(Intent intent, bool pointer)
        {
            if (AcceptInput()) { _intents.Add((intent, pointer, Flow.ScreenVersion)); }
        }

        private void Update()
        {
            if (AcceptInput())
            {
                var justRestored = Time.frameCount <= _focusRestoredFrame + 1;
                foreach (var (intent, pointer, receivedOn) in _intents)
                {
                    // ウィンドウを選び直すクリックで HUD のボタンを押さない。
                    if (pointer && justRestored) { continue; }
                    if (intent.Kind == IntentKind.Quit)
                    {
                        if (Flow.Screen == AppScreen.Title && receivedOn == Flow.ScreenVersion) { QuitHandler(); }
                        continue;
                    }

                    Flow.Apply(intent, receivedOn);
                }
            }

            _intents.Clear();

            // 撮影中は台本が Tick を進める。timeScale が 0 の間（テストが Tick を直接進めるとき）も時計で進めない。
            if (!EvidenceCapture.IsRunning && Time.timeScale > 0) { Flow.Advance(Now); }
            else { Flow.EndFrame(); }
            ConsumeEvents();

            // ぶつかった後の倒れるモーションは表示の時計で進める（撮影中は台本が進める）。
            if (!EvidenceCapture.IsRunning && Flow.Screen == AppScreen.Result) { _stage.AdvanceCrash(Time.unscaledDeltaTime); }
            Render();
        }

        private void OnApplicationFocus(bool focus)
        {
            _hasFocus = focus;
            if (Flow == null || EvidenceCapture.IsRunning) { return; }
            Flow.SetFocus(focus, Now);
            _intents.Clear();
            if (focus) { _focusRestoredFrame = Time.frameCount; }
        }

        /// <summary>出来事を音にする。撮影台本も Tick を進めた後に呼ぶ。</summary>
        public void ConsumeEvents()
        {
            var events = Flow.TakeEvents();
            LastEvents = events;
            foreach (var pair in _sounds)
            {
                if ((events & pair.Event) == 0) { continue; }
                _audio.PlayOneShot(pair.Clip);
                break;
            }
        }

        /// <summary>今の状態を描く。補間せず、その Tick の状態をそのまま描く。</summary>
        public void Render()
        {
            if (Flow == null) { return; }
            var run = Flow.Run;
            if (run == null) { _stage.RenderInitial(); }
            else { _stage.Render(run); }
            Frame();
            RenderHud();
        }

        /// <summary>カメラは自機の後ろ上から前を見る。横は自機に少し遅れて追う（自機の横位置の一定の割合）。</summary>
        private void Frame()
        {
            var x = _stage.Runner.localPosition.x * CameraFollow;
            var origin = _stage.transform.TransformPoint(new Vector3(x, 0, 0));
            _camera.transform.position = origin + CameraOffset;
            _camera.transform.LookAt(origin + new Vector3(0, 1.2f, 10f));
            if (Flow.Run != null && Flow.Run.IsOver) { _camera.transform.position += _camera.transform.rotation * Shake(_stage.CrashElapsed); }
        }

        /// <summary>
        /// フォグの始まりと終わり（m）。先読み距離の 0.42 倍から 0.93 倍で濃くなり、並べた先の端（先読み距離）より手前で隠しきる。
        /// 割合で決めるので、どの先読み距離でも始まりより終わりが遠い。
        /// </summary>
        public static (float Start, float End) FogRange(int lookAheadMeters)
        {
            if (lookAheadMeters <= 0) { throw new ArgumentOutOfRangeException(nameof(lookAheadMeters), lookAheadMeters, "正の値にしてください。"); }
            return (lookAheadMeters * .42f, lookAheadMeters * .93f);
        }

        /// <summary>
        /// ぶつかってから <paramref name="elapsed"/> 秒のカメラの揺れ（カメラから見た横・縦の m）。周期の違う 2 つの正弦波を 2 乗で減らし、
        /// <see cref="ShakeSeconds"/> で 0 になる。乱数と実時間を使わないので撮影は同じ絵になる。
        /// </summary>
        public static Vector3 Shake(float elapsed)
        {
            if (elapsed >= ShakeSeconds || elapsed < 0) { return Vector3.zero; }
            var fade = 1 - (elapsed / ShakeSeconds);
            var amount = ShakeAmplitude * fade * fade;
            return new Vector3(Mathf.Sin(elapsed * 61f) * amount, Mathf.Sin((elapsed * 47f) + 1.3f) * amount * .7f, 0);
        }

        private void OnHudReloaded(PanelRenderer renderer, VisualElement root, int version)
        {
            if (_root != null && _version == version) { return; }
            _root = root;
            _version = version;
            _shownHud = null;
            root.style.unityFont = _font;
            Connect("submit", IntentKind.Submit);
            Connect("pause", IntentKind.TogglePause);
            Connect("restart", IntentKind.Restart);
            Connect("title", IntentKind.BackToTitle);
            Connect("quit", IntentKind.Quit);
            root.Query<Button>().ForEach(button => button.focusable = false);
            RenderHud();
        }

        private void Connect(string name, IntentKind kind) => _root.Q<Button>(name).clicked += () => Queue(Intent.Of(kind, Now), true);

        // 文字とボタンは表示が変わるときだけ書き換える。距離は m 単位でしか変わらない。
        private void RenderHud()
        {
            if (_root == null) { return; }
            var run = Flow.Run;
            var screen = Flow.Screen;
            var level = run?.SpeedLevel ?? 0;
            var panel = screen == AppScreen.Title || screen == AppScreen.Paused || (screen == AppScreen.Result && _stage.CrashElapsed >= ResultPanelDelay);
            var state = (screen, run?.Meters ?? 0, level, Flow.BestMeters, Flow.IsNewBest, panel);
            if (Equals(_shownHud, state)) { return; }
            _shownHud = state;
            var config = Flow.Rules.Config;
            _root.Q("stats").style.display = run == null ? DisplayStyle.None : DisplayStyle.Flex;
            if (run != null)
            {
                _root.Q<Label>("distance").text = $"{run.Meters} m";
                _root.Q<Label>("speed").text = $"SPEED {level + 1} / {config.MaxSpeedLevel + 1}";
                _root.Q<Label>("best").text = $"BEST {Math.Max(Flow.BestMeters, screen == AppScreen.Result ? 0 : run.Meters)} m";
            }

            _root.Q("panel").style.display = panel ? DisplayStyle.Flex : DisplayStyle.None;
            _root.Q<Label>("headline").text = Headline(screen);
            _root.Q<Label>("message").text = Message(screen, run, Flow.BestMeters, Flow.IsNewBest, config);
            Show("submit", screen != AppScreen.Playing);
            _root.Q<Button>("submit").text = screen switch
            {
                AppScreen.Title => "はじめる  /  Enter",
                AppScreen.Paused => "つづける  /  Enter",
                _ => "もう一度  /  Enter",
            };
            Show("pause", screen == AppScreen.Playing);
            Show("restart", screen == AppScreen.Paused || screen == AppScreen.Result);
            Show("title", screen == AppScreen.Paused || screen == AppScreen.Result);
            Show("quit", screen == AppScreen.Title);
        }

        public static string Headline(AppScreen screen) => screen switch
        {
            AppScreen.Title => "CINDER LANES",
            AppScreen.Paused => "一時停止",
            AppScreen.Result => "ぶつかった！",
            _ => string.Empty,
        };

        public static string Message(AppScreen screen, RunnerRun run, long best, bool newBest, RunConfig config)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            const string controls = "← →：レーンを移る    ↑ / Space：ジャンプ    ↓：スライド    Esc：一時停止";
            switch (screen)
            {
                case AppScreen.Title:
                    return "燃えさしの道を走り続けろ。ぶつかったら終わり、進んだ距離が記録になる。\n" +
                        "低い柵は跳び越え、頭上の梁はスライドでくぐり、壁はレーンを移ってよける。\n" +
                        $"速さは {Difficulty.CapMeters(config)} m まで少しずつ上がる。\n\n" + controls;
                case AppScreen.Paused:
                    return "R：最初から    T：タイトルへ";
                case AppScreen.Result when run != null:
                    var record = newBest ? "  （最高記録！）" : string.Empty;
                    return $"距離  {run.Meters} m{record}\n最高記録  {best} m\n\nR：最初から    T：タイトルへ";
                default:
                    return string.Empty;
            }
        }

        private void Show(string name, bool visible) =>
            _root.Q<Button>(name).style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;

        // 音程を from から to へ動かす矩形波。振幅は控えめ。
        private AudioClip Tone(string name, int from, int to, float seconds)
        {
            var samples = new float[(int)(44100 * seconds)];
            var phase = 0f;
            for (var i = 0; i < samples.Length; i++)
            {
                var t = (float)i / samples.Length;
                phase += Mathf.Lerp(from, to, t) / 44100f;
                samples[i] = (phase % 1f < .5f ? .05f : -.05f) * (1f - t);
            }

            var clip = AudioClip.Create(name, samples.Length, 1, 44100, false);
            clip.SetData(samples, 0);
            _clips.Add(clip);
            return clip;
        }

        private void OnDestroy()
        {
            foreach (var action in _actions) { action.Dispose(); }
            if (_hudRenderer != null) { _hudRenderer.UnregisterUIReloadCallback(OnHudReloaded); }
            Destroy(_font);
            foreach (var clip in _clips) { Destroy(clip); }
        }
    }
}
