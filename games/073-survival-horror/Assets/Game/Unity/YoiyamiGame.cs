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
    /// 宵闇館の本体。キー入力を時刻付きの意図にして Flow に渡し、Tick を進め、出来事で音と知らせを出し、
    /// 窓口（<see cref="PlayerView"/>）を Stage と HUD に写す。タイトルと操作説明では、起動時に 1 回作った表示用の試合を描く。
    /// </summary>
    [RequireComponent(typeof(AudioSource))]
    public sealed class YoiyamiGame : MonoBehaviour
    {
        [SerializeField] private YoiyamiSettings _settings;
        [SerializeField] private PanelRenderer _hudRenderer;
        [SerializeField] private Camera _camera;
        [SerializeField] private YoiyamiStage _stage;

        // 種類の違う操作も起きた順に 1 本の列で処理する（012）。
        private readonly List<Intent> _intents = new();
        private readonly List<InputAction> _actions = new();
        private readonly List<AudioClip> _clips = new();
        private readonly List<(FlowEvents Event, AudioClip Clip)> _sounds = new();
        private bool _hasFocus = true;
        private int _nextKey;
        private int _version = -1;
        private Font _font;
        private AudioSource _audio;
        private MansionRun _preview;
        private readonly List<HeardMark> _heardMarks = new();
        private string _toast = string.Empty;
        private long _toastUntil;

        public HorrorFlow Flow { get; private set; }

        public YoiyamiSettings Settings => _settings;

        public YoiyamiStage Stage => _stage;

        public Camera ViewCamera => _camera;

        public YoiyamiHud Hud { get; private set; }

        /// <summary>タイトルと操作説明で描く、起動時に作った表示用の試合（動かさない）。</summary>
        public PlayerView Preview => _preview.View;

        /// <summary>直前のフレームで取り出した出来事。</summary>
        public FlowEvents LastEvents { get; private set; }

        /// <summary>今出している短い知らせ（なければ空）。</summary>
        public string Toast => Flow?.Match != null && Flow.Match.Ticks < _toastUntil ? _toast : string.Empty;

        public Action QuitHandler { get; set; } = Application.Quit;

        public static double Now => Time.realtimeSinceStartupAsDouble;

        private void Awake()
        {
            _settings.Validate();
            var mismatch = _stage.Mismatch(Mansion.Manor());
            if (mismatch != null) { throw new InvalidOperationException("Stage Prefab が Core の洋館と一致しません：" + mismatch); }

            // 再戦は新しいシード（起動時の値から試合ごとに 1 進める。010）。撮影中は固定のシード。
            var seed = EvidenceCapture.IsRunning ? EvidenceCapture.Seed : Environment.TickCount;
            Flow = new HorrorFlow(_settings.Rules, seed);
            _preview = new MansionRun(_settings.Rules, Mansion.Manor(), seed);
            _audio = GetComponent<AudioSource>();
            _audio.playOnAwake = false;
            _audio.volume = _settings.Volume;
            _audio.mute = AudioPolicy.ShouldMute;

            // 1 フレームに複数の出来事が起きたら、この順で最初の 1 つだけ鳴らす。
            _sounds.Add((FlowEvents.Escaped, Tone("Escaped", 440, 880, .9f)));
            _sounds.Add((FlowEvents.Died, Tone("Died", 220, 55, 1f)));
            _sounds.Add((FlowEvents.TimeUp, Tone("TimeUp", 330, 110, 1f)));
            _sounds.Add((FlowEvents.Damaged, Noise("Damaged", .25f, 90)));
            _sounds.Add((FlowEvents.Gunshot, Noise("Gunshot", .18f, 0)));
            _sounds.Add((FlowEvents.Kill, Tone("Kill", 180, 60, .4f)));
            _sounds.Add((FlowEvents.Spotted, Tone("Spotted", 900, 1400, .25f)));
            _sounds.Add((FlowEvents.DoorUnlocked, Tone("Unlocked", 660, 990, .25f)));
            _sounds.Add((FlowEvents.KeyPicked, Tone("Key", 1200, 1600, .2f)));
            _sounds.Add((FlowEvents.Empty, Tone("Empty", 1800, 1700, .03f)));
            _sounds.Add((FlowEvents.DoorOpened, Tone("DoorOpen", 160, 220, .2f)));
            _sounds.Add((FlowEvents.DoorClosed, Tone("DoorClose", 220, 120, .15f)));
            _sounds.Add((FlowEvents.Reloaded, Tone("Reloaded", 500, 700, .06f)));
            _sounds.Add((FlowEvents.ReloadStarted, Tone("ReloadStart", 400, 380, .05f)));
            _sounds.Add((FlowEvents.Healed, Tone("Healed", 520, 780, .3f)));
            _sounds.Add((FlowEvents.Picked, Tone("Picked", 800, 1000, .08f)));
            _sounds.Add((FlowEvents.Refused, Tone("Refused", 200, 180, .08f)));
            _sounds.Add((FlowEvents.Heard, Tone("Heard", 90, 70, .12f)));
            _sounds.Add((FlowEvents.Started, Tone("Start", 330, 220, .4f)));
            _sounds.Add((FlowEvents.Step, Tone("Step", 120, 100, .03f)));

            Bind(IntentKind.Submit, "<Keyboard>/enter", "<Keyboard>/numpadEnter");
            Bind(IntentKind.TogglePause, "<Keyboard>/escape", "<Keyboard>/p");
            Bind(IntentKind.Quit, "<Keyboard>/escape");
            Bind(IntentKind.Restart, "<Keyboard>/r");
            Bind(IntentKind.BackToTitle, "<Keyboard>/t");
            Hold(Control.Left, "<Keyboard>/leftArrow", "<Keyboard>/a");
            Hold(Control.Right, "<Keyboard>/rightArrow", "<Keyboard>/d");
            Hold(Control.Up, "<Keyboard>/upArrow", "<Keyboard>/w");
            Hold(Control.Down, "<Keyboard>/downArrow", "<Keyboard>/s");
            Hold(Control.Run, "<Keyboard>/leftShift", "<Keyboard>/rightShift");
            Hold(Control.Fire, "<Keyboard>/j", "<Keyboard>/k", "<Keyboard>/space");
            Hold(Control.Interact, "<Keyboard>/e");
            Hold(Control.Reload, "<Keyboard>/r");
            Hold(Control.Heal, "<Keyboard>/q");

            _font = Font.CreateDynamicFontFromOSFont(new[] { "Yu Gothic UI", "Yu Gothic", "Meiryo", "MS Gothic" }, 32);
            _hudRenderer.RegisterUIReloadCallback(OnHudReloaded);
            Render();
        }

        private bool AcceptInput() => _hasFocus && !EvidenceCapture.IsRunning;

        private void Bind(IntentKind kind, params string[] bindings) =>
            NewAction(kind.ToString(), bindings).started += context => Queue(Intent.Of(kind, EventTime(context)));

        // 押している間だけ効くキー。物理キーごとに別のアクションにし、番号を付けて押した・離したを時刻つきで列に入れる（035・037・042）。
        private void Hold(Control control, params string[] bindings)
        {
            foreach (var binding in bindings)
            {
                var key = _nextKey++;
                var action = NewAction(control + "#" + key, binding);
                action.started += context => Queue(Intent.Down(control, key, EventTime(context)));
                action.canceled += context => Queue(Intent.Up(control, key, EventTime(context)));
            }
        }

        private static double EventTime(InputAction.CallbackContext context) => Math.Min(context.time, Now);

        private InputAction NewAction(string name, params string[] bindings)
        {
            var action = new InputAction(name, InputActionType.Button);
            foreach (var binding in bindings) { action.AddBinding(binding); }
            action.Enable();
            _actions.Add(action);
            return action;
        }

        private void Queue(Intent intent)
        {
            if (AcceptInput()) { _intents.Add(intent); }
        }

        private void Update()
        {
            if (AcceptInput())
            {
                foreach (var intent in _intents)
                {
                    if (intent.Kind == IntentKind.Quit)
                    {
                        if (Flow.Screen == AppScreen.Title) { QuitHandler(); }
                        continue;
                    }

                    Flow.Apply(intent);
                }
            }

            _intents.Clear();

            // 撮影中は台本が Tick を進める。timeScale が 0 の間（テストが Tick を直接進めるとき）も時計で進めない（015）。
            if (!EvidenceCapture.IsRunning && Time.timeScale > 0) { Flow.Advance(Now); }
            else { Flow.EndFrame(); }
            ConsumeEvents();
            Render();
        }

        private void OnApplicationFocus(bool focus)
        {
            // 撮影中はフォーカスで止めない（038）。
            if (Flow == null || EvidenceCapture.IsRunning) { return; }
            _hasFocus = focus;
            Flow.SetFocus(focus);
            _intents.Clear();
        }

        /// <summary>Flow の出来事を取り出して、音と知らせにする。</summary>
        public void ConsumeEvents()
        {
            var events = Flow.TakeEvents();
            LastEvents = events;
            if ((events & FlowEvents.Started) != 0)
            {
                _toast = string.Empty;
                _toastUntil = 0;
            }

            var view = Flow.View;
            var text = Flow.TakeToast();
            if (view != null)
            {
                if (text.Length > 0)
                {
                    _toast = text;
                    _toastUntil = view.Ticks + _settings.ToastTicks;
                }
            }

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
            var view = Flow.View ?? _preview.View;
            object owner = Flow.Match != null ? Flow.Match : _preview;
            _heardMarks.Clear();
            if (Flow.Match != null) { Flow.TakeHeard(_heardMarks); }
            _stage.Render(view, owner, _heardMarks, _settings.LightRays, _settings.AmbientRays, _settings.HeardShowTicks, _settings.ShotShowTicks);
            Frame(view);
            Hud?.Render(Flow, Toast);
        }

        /// <summary>カメラは斜め上からプレイヤーを追う。</summary>
        private void Frame(PlayerView view)
        {
            var target = _stage.transform.TransformPoint(StageMath.World(view.Center));
            _camera.fieldOfView = _settings.FieldOfView;
            _camera.transform.position = target + new Vector3(0f, _settings.CameraHeight, -_settings.CameraBack);
            _camera.transform.LookAt(target);
        }

        private void OnHudReloaded(PanelRenderer renderer, VisualElement root, int version)
        {
            if (Hud != null && _version == version && Hud.Root == root) { return; }
            _version = version;
            Hud = new YoiyamiHud(root, _font);

            // 作った直後に一度描く（UXML の初期状態を見せない）。
            Hud.Render(Flow, Toast);
        }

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

            return Clip(name, samples);
        }

        // 減衰する雑音（発砲・被弾）。low が正なら低い音を混ぜる。乱数は固定の xorshift で毎回同じ音にする。
        private AudioClip Noise(string name, float seconds, int low)
        {
            var samples = new float[(int)(44100 * seconds)];
            var state = 0x9E3779B9u;
            var phase = 0f;
            for (var i = 0; i < samples.Length; i++)
            {
                state ^= state << 13;
                state ^= state >> 17;
                state ^= state << 5;
                var t = (float)i / samples.Length;
                var noise = ((state & 0xFFFF) / 32768f) - 1f;
                phase += low / 44100f;
                var tone = low > 0 ? (phase % 1f < .5f ? 1f : -1f) : 0f;
                samples[i] = ((noise * .07f) + (tone * .04f)) * (1f - t) * (1f - t);
            }

            return Clip(name, samples);
        }

        private AudioClip Clip(string name, float[] samples)
        {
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
