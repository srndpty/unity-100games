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
    /// 089 リズムミニゲーム集（ビート ポケット）の統括。物理キーごとの押下・解放に DSP 時刻を付けて <see cref="RhythmFlow"/> へ渡し、
    /// Flow の出来事で伴奏を予約・停止し、ステージと HUD を Flow の状態から描く。補正値は PlayerPrefs に残す。
    /// </summary>
    public sealed class RhythmGame : MonoBehaviour
    {
        public const string OffsetKey = "InputOffsetMs";
        public const string TapSoundKey = "TapSound";

        /// <summary>フォーカスを取り戻してから、この秒数までに押したクリックは捨てる。</summary>
        public const double FocusClickGrace = 0.15;

        public const float MinHalfHeight = 5.4f;
        public const float MinHalfWidth = 5.4f * 16f / 9f;

        private static readonly (Key Key, FlowKey Flow)[] _bindings =
        {
            (Key.Space, FlowKey.Space),
            (Key.F, FlowKey.F),
            (Key.J, FlowKey.J),
            (Key.UpArrow, FlowKey.Up),
            (Key.DownArrow, FlowKey.Down),
            (Key.LeftArrow, FlowKey.Left),
            (Key.RightArrow, FlowKey.Right),
            (Key.Enter, FlowKey.Confirm), (Key.NumpadEnter, FlowKey.Confirm),
            (Key.Escape, FlowKey.Back),
            (Key.T, FlowKey.List),
            (Key.C, FlowKey.Apply),
            (Key.Digit0, FlowKey.Digit0), (Key.Digit1, FlowKey.Digit1), (Key.Digit2, FlowKey.Digit2), (Key.Digit3, FlowKey.Digit3),
            (Key.Digit4, FlowKey.Digit4), (Key.Digit5, FlowKey.Digit5), (Key.Digit6, FlowKey.Digit6), (Key.Digit7, FlowKey.Digit7),
            (Key.Digit8, FlowKey.Digit8), (Key.Digit9, FlowKey.Digit9),
            (Key.Numpad0, FlowKey.Digit0), (Key.Numpad1, FlowKey.Digit1), (Key.Numpad2, FlowKey.Digit2), (Key.Numpad3, FlowKey.Digit3),
            (Key.Numpad4, FlowKey.Digit4), (Key.Numpad5, FlowKey.Digit5), (Key.Numpad6, FlowKey.Digit6), (Key.Numpad7, FlowKey.Digit7),
            (Key.Numpad8, FlowKey.Digit8), (Key.Numpad9, FlowKey.Digit9),
            (Key.Minus, FlowKey.Minus), (Key.NumpadMinus, FlowKey.Minus),
            (Key.Backspace, FlowKey.Erase),
        };

        [SerializeField] private RhythmSettings? _settings;
        [SerializeField] private RhythmStageView? _stage;
        [SerializeField] private PanelRenderer? _panel;
        [SerializeField] private RhythmAudio? _audio;

        private readonly List<InputAction> _actions = new();
        private readonly DspClock _clock = new();
        private Font? _font;
        private bool _focusLost;
        private bool _audioChanged;
        private double _ignoreClicksUntil = double.NegativeInfinity;
        private double _focusRegainedAt = double.NegativeInfinity;
        private int _savedOffset;
        private TapSound _savedTapSound;
        private RhythmFlow? _flow;
        private RhythmHud? _hud;

        public RhythmFlow? Flow => _flow;
        public RhythmSettings? Settings => _settings;
        public RhythmHud? Hud => _hud;
        public RhythmStageView? Stage => _stage;
        public RhythmAudio? Audio => _audio;
        public bool IsHudReady => _hud != null;

        /// <summary>撮影・テストが時刻を直接進めている間は、DSP 時計と入力で進めない。</summary>
        public bool ExternalDriver { get; set; }

        private void Awake()
        {
            if (_settings == null) { throw new InvalidOperationException("RhythmSettings が設定されていません。"); }
            var error = _settings.Validate();
            if (error != null) { throw new InvalidOperationException(error); }

            _savedOffset = EvidenceCapture.IsRunning ? 0 : PlayerPrefs.GetInt(OffsetKey, 0);
            if (!Calibration.ValidOffset(_savedOffset)) { _savedOffset = 0; }
            _flow = new RhythmFlow(_settings.Load(), _settings.Rules, _settings.Flow, _savedOffset);
            if (!EvidenceCapture.IsRunning) { _flow.SetLatency(DspClock.OutputLatency); }
            var tapSound = EvidenceCapture.IsRunning ? 0 : PlayerPrefs.GetInt(TapSoundKey, 0);
            _savedTapSound = Enum.IsDefined(typeof(TapSound), tapSound) ? (TapSound)tapSound : TapSound.OnPress;
            _flow.SetTapSound(_savedTapSound);

            _audio?.Initialize(_settings.MusicVolume, _settings.EffectVolume);
            _font = Font.CreateDynamicFontFromOSFont(new[] { "Yu Gothic UI", "Meiryo", "MS Gothic" }, 24);
            _panel?.RegisterUIReloadCallback(OnUiReload);

            if (_bindings.Length > RhythmFlow.MaxKeySources) { throw new InvalidOperationException("キーの割り当てが Flow の上限を超えています。"); }

            // 物理キーごとに番号（割り当ての順）を付けて Flow に送る。押下・解放はキーごとに Flow が数える。
            for (var i = 0; i < _bindings.Length; i++)
            {
                var (key, flowKey) = _bindings[i];
                var source = i;
                var action = new InputAction(key.ToString(), InputActionType.PassThrough, KeyPath(key));
                action.performed += ctx => OnKey(ctx, source, flowKey);
                action.canceled += ctx => OnKey(ctx, source, flowKey);
                action.Enable();
                _actions.Add(action);
            }

            AudioSettings.OnAudioConfigurationChanged += OnAudioConfigurationChanged;

            var click = new InputAction("Click", InputActionType.PassThrough, "<Mouse>/leftButton");
            click.performed += OnClick;
            click.Enable();
            _actions.Add(click);
        }

        private void Start() => Draw();

        private void OnDestroy()
        {
            AudioSettings.OnAudioConfigurationChanged -= OnAudioConfigurationChanged;
            foreach (var action in _actions)
            {
                action.Disable();
                action.Dispose();
            }

            _actions.Clear();
            _panel?.UnregisterUIReloadCallback(OnUiReload);
            if (_font != null) { Destroy(_font); }
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            if (EvidenceCapture.IsRunning || ExternalDriver || _flow == null) { return; }
            if (hasFocus)
            {
                if (!_focusLost) { return; }
                _focusLost = false;
                _focusRegainedAt = Time.realtimeSinceStartupAsDouble;
                _ignoreClicksUntil = _focusRegainedAt + FocusClickGrace;
                return;
            }

            _focusLost = true;
            _flow.FocusLost();
            Handle(_flow.TakeEvents());
        }

        private void Update()
        {
            if (_flow == null || ExternalDriver || EvidenceCapture.IsRunning) { return; }
            if (_audioChanged) { _clock.Reset(); }
            var now = _clock.Now();
            if (_clock.TakeRestarted() || _audioChanged)
            {
                // 時刻の対応が切れた：出力の遅れを測り直し、演奏・ずれ測定はやめる（伴奏も止める）。
                _audioChanged = false;
                _flow.AudioReset(DspClock.OutputLatency);
                _audio?.ResetAudio();
            }

            _flow.Advance(now);
            Handle(_flow.TakeEvents());
            if (_flow.Offset != _savedOffset)
            {
                _savedOffset = _flow.Offset;
                PlayerPrefs.SetInt(OffsetKey, _savedOffset);
                PlayerPrefs.Save();
            }

            if (_flow.TapSound != _savedTapSound)
            {
                _savedTapSound = _flow.TapSound;
                PlayerPrefs.SetInt(TapSoundKey, (int)_savedTapSound);
                PlayerPrefs.Save();
            }

            Draw();
        }

        /// <summary>出来事で伴奏を予約・停止し、効果音を鳴らす。</summary>
        private void Handle(IReadOnlyList<FlowEvent> events)
        {
            if (_audio == null || _flow == null) { return; }
            foreach (var e in events)
            {
                switch (e)
                {
                    case FlowEvent.PlayStarted:
                        _audio.Schedule(_flow.SongChart, _flow.SongHasHits, _flow.StartDsp);
                        break;
                    case FlowEvent.Resumed:
                        _audio.Resume(_flow.MusicResumeDsp, _flow.MusicResumeSample, _flow.StartDsp);
                        break;
                    case FlowEvent.Paused:
                    case FlowEvent.Aborted:
                        _audio.StopMusic();
                        break;
                    default:
                        break;
                }
            }

            _audio.Play(events);
        }

        /// <summary>出力の機器・バッファが変わった（音声の再初期化）。次の Update で Flow に知らせる。</summary>
        private void OnAudioConfigurationChanged(bool deviceWasChanged) => _audioChanged = true;

        /// <summary>縦 10.8・横 19.2（16:9）の範囲が必ず入る正投影の大きさ。</summary>
        public static float OrthographicSize(float aspect) =>
            Mathf.Max(MinHalfHeight, MinHalfWidth / Mathf.Max(aspect, 0.1f));

        /// <summary>今の Flow の状態を描く。</summary>
        public void Draw()
        {
            if (_flow == null) { return; }
            var camera = Camera.main;
            if (camera != null) { camera.orthographicSize = OrthographicSize(camera.aspect); }
            _hud?.Sync(_flow);
            _stage?.Show(_flow);
        }

        private void OnKey(InputAction.CallbackContext ctx, int source, FlowKey flowKey)
        {
            if (_flow == null || ExternalDriver || EvidenceCapture.IsRunning) { return; }
            var pressed = ctx.phase == InputActionPhase.Performed && ctx.ReadValueAsButton();

            // フォーカスを失っている間の押下と、その間に起きて復帰後に届いた押下は捨てる。解放は捨てない。
            if (pressed && (_focusLost || ctx.time < _focusRegainedAt)) { return; }
            _flow.Key(_clock.FromRealtime(ctx.time), flowKey, pressed, source);
        }

        /// <summary>左ボタンの押下だけを拾う（離した時は見ない：画面が変わった後の離しで次の画面の項目を押さない）。</summary>
        private void OnClick(InputAction.CallbackContext ctx)
        {
            if (_flow == null || _hud == null || ExternalDriver || EvidenceCapture.IsRunning) { return; }
            if (!ctx.ReadValueAsButton() || ctx.control.device is not Mouse mouse) { return; }
            if (_focusLost || ctx.time <= _ignoreClicksUntil) { return; }
            var item = _hud.HitTest(mouse.position.ReadValue());
            if (item >= 0) { _flow.Click(_clock.FromRealtime(ctx.time), _hud.ShownVersion, item); }
        }

        private void OnUiReload(PanelRenderer renderer, VisualElement root, int version)
        {
            if (_flow == null) { return; }
            _hud = new RhythmHud(root, _font);
            _hud.Sync(_flow);
        }

        private static string KeyPath(Key key) => key switch
        {
            Key.UpArrow => "<Keyboard>/upArrow",
            Key.DownArrow => "<Keyboard>/downArrow",
            Key.LeftArrow => "<Keyboard>/leftArrow",
            Key.RightArrow => "<Keyboard>/rightArrow",
            Key.NumpadEnter => "<Keyboard>/numpadEnter",
            Key.NumpadMinus => "<Keyboard>/numpadMinus",
            >= Key.Digit1 and <= Key.Digit0 => "<Keyboard>/" + (key == Key.Digit0 ? 0 : key - Key.Digit1 + 1).ToString(System.Globalization.CultureInfo.InvariantCulture),
            >= Key.Numpad0 and <= Key.Numpad9 => "<Keyboard>/numpad" + (key - Key.Numpad0).ToString(System.Globalization.CultureInfo.InvariantCulture),
            _ => "<Keyboard>/" + key.ToString().ToLowerInvariant(),
        };
    }
}
