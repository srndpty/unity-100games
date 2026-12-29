using System;
using System.Collections.Generic;
using System.IO;
using Game.App;
using Game.Core;
using Game.Unity.Evidence;
using SaveText;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TextCore.Text;
using UnityEngine.UIElements;
using Cursor = UnityEngine.Cursor;

namespace Game.Unity
{
    /// <summary>
    /// Flow を時計と入力で進め、暗い迷路と音響モデルの結果を描く・鳴らす。
    /// 音量・パン・ローパスは Core の SoundCue をそのまま写す。
    /// 座標は x 右・z 奥で Core と Unity が一致し、マウス上＝上を向く。
    /// </summary>
    [ExecuteAlways]
    public sealed class EchoGame : MonoBehaviour
    {
        internal const string FontFamily = "BIZ UDPGothic";
        internal const string SaveFile = "echowalk-save.txt";

        private static ISaveStore _storeOverride;

        [SerializeField] private EchoSettings settings;
        [SerializeField] private Camera view;
        [SerializeField] private PanelRenderer panel;
        [SerializeField] private AudioSource audioSource;
        [SerializeField] private MeshFilter mazeFilter;
        [SerializeField] private MeshRenderer mazeRenderer;
        [SerializeField] private Transform goalMarker;

        private EchoFlow _flow;
        private EchoHud _hud;
        private FontAsset _font;
        private bool _focused = true;
        private int _drawnScreen = -1;
        private double _confirmDrawnAt;
        private double _mouseDownAt;
        private int _pendingDowns;
        private int _mouseFrame;
        private Button _pressed;
        private double _pressedAt;
        private int _ignoreUntilFrame;
        private float _pitch;
        private int _shownStage = -1;
        private int _shownSeed;
        private Mesh _mazeMesh;
        private Material _mazeMaterial;
        private bool _previewShown;
        private bool _muted;
        private AudioSource _bell;
        private AudioLowPassFilter _bellFilter;
        private readonly List<AudioSource> _landmarkSources = new();
        private readonly List<AudioLowPassFilter> _landmarkFilters = new();
        private AudioSource _echoSource;
        private AudioSource _stepSource;
        private AudioClip _pingClip;
        private AudioClip _thudClip;
        private AudioClip _stepClip;
        private AudioClip _confirmClip;
        private AudioClip _backClip;
        private AudioClip _clearClip;
        private readonly List<AudioClip> _clips = new();
        private float _stepTimer;
        private int _lastX;
        private int _lastZ;

        internal EchoFlow Flow => _flow;

        internal EchoHud Hud => _hud;

        internal EchoSettings Settings => settings;

        internal ISaveStore Store { get; private set; }

        /// <summary>Awake が最初に使った保存先（隔離の確認用。後の差し替えでは変わらない）。</summary>
        internal ISaveStore FirstStore { get; private set; }

        /// <summary>シーンを読み込む前に、最初から使う保存先を決める。テストの後に null で戻す。</summary>
        internal static void SetStoreForTests(ISaveStore store) => _storeOverride = store;

        /// <summary>Domain Reload を切ったエディタでは静的な値が残る。中断したテストの差し替えを、次に遊ぶときへ持ち越さない。</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ClearStoreForTests() => _storeOverride = null;

        /// <summary>最初の保存先。撮影・バッチ実行（差し替えを忘れたテストも）ではファイルを使わず、遊ぶ人のセーブを読みも書きもしない。</summary>
        internal static ISaveStore CreateStore(bool isolated) => isolated
            ? new MemorySaveStore()
            : new FileSaveStore(Path.Combine(Application.persistentDataPath, SaveFile), SaveCodec.MaxFileBytes);

        internal bool Manual { get; set; }

        /// <summary>消音しているか。テストは、出力を絞ってから外し、画面ごとの音量の決め方を確かめる。</summary>
        internal bool Muted
        {
            get => _muted;
            set => _muted = value;
        }

        /// <summary>鳴らした効果音の回数（反響の返りと足音を除く。テスト用）。</summary>
        internal int EffectsPlayed { get; private set; }

        internal IReadOnlyList<AudioSource> LandmarkSources => _landmarkSources;

        /// <summary>鐘・目印の音源とそのローパス（音源ごとに別の GameObject。テストが写し方を確かめる）。</summary>
        internal AudioSource BellSource => _bell;

        internal AudioLowPassFilter BellFilter => _bellFilter;

        /// <summary>直近の反響ピンで予約した返りの音（鳴らさなかったら Audible が false）。</summary>
        internal EchoReturn LastEchoReturn { get; private set; }

        /// <summary>反響ピンを鳴らした回数（返りの音の予約を数えるテスト用）。</summary>
        internal int PingsPlayed { get; private set; }

        /// <summary>予約した返りを鳴らす前に取り消した回数（テスト用）。</summary>
        internal int EchoesCancelled { get; private set; }

        /// <summary>返りの音を予約していて、まだ取り消していないか（テスト用）。</summary>
        internal bool EchoScheduled => _echoPending;

        /// <summary>反響ピン（と返り）の音の長さ（秒、テスト用）。</summary>
        internal float PingClipSeconds => _pingClip != null ? _pingClip.length : 0f;

        private bool _echoPending;
        private bool _audioChanged;
        private double _echoEndsAt;
        private int _echoStage = -1;
        private readonly Queue<PingRecord> _pings = new();

        public void Configure(
            EchoSettings tuning, Camera camera, PanelRenderer renderer, AudioSource sound,
            MeshFilter filter, MeshRenderer meshRenderer, Transform marker)
        {
            settings = tuning;
            view = camera;
            panel = renderer;
            audioSource = sound;
            mazeFilter = filter;
            mazeRenderer = meshRenderer;
            goalMarker = marker;
        }

        public void ValidateConfiguration()
        {
            if (!settings || !view || !panel || !panel.panelSettings || !panel.visualTreeAsset ||
                !audioSource || !mazeFilter || !mazeRenderer || !goalMarker)
            {
                throw new InvalidOperationException("ECHOWALK のシーン参照が不足しています。");
            }

            settings.Validate();
        }

        internal void ReinitializeForCaptureOrTests(ISaveStore store, int seed)
        {
            Manual = true;
            _drawnScreen = -1;
            Store = store;
            _keyboards.Clear();
            _flow = new EchoFlow(settings.Rules, settings.Flow, store, seed);
            _flow.Start(0);
            _shownStage = -1;
            Render();
        }

        internal void Render()
        {
            if (_flow == null)
            {
                return;
            }

            foreach (var ping in _flow.TakePings())
            {
                _pings.Enqueue(ping);
            }

            foreach (var flowEvent in _flow.TakeEvents())
            {
                PlayEvent(flowEvent);
            }

            _pings.Clear();

            // 予約した返りは、迷路で遊んでいる画面の同じ問の間だけ鳴らす
            // （一時停止・フォーカス喪失・タイトル・問の切り替えで取り消す）。
            if (_echoPending && AudioSettings.dspTime >= _echoEndsAt)
            {
                _echoPending = false;
            }

            if (_echoPending &&
                (_flow.Screen != FlowScreen.Play || _flow.Run == null || _flow.Run.Stage != _echoStage))
            {
                CancelEcho();
            }

            // タイトル・あそびかたと結果は、起動直後と同じく最初の問の全景を霧なしで見せる。
            var run = _flow.Run;
            var inMaze = run != null && !run.Finished &&
                _flow.Screen is not (FlowScreen.Title or FlowScreen.HowTo);
            RenderSettings.fog = inMaze;
            if (inMaze)
            {
                if (run.Stage != _shownStage || run.Seed != _shownSeed)
                {
                    _shownStage = run.Stage;
                    _shownSeed = run.Seed;
                    BuildMaze(run.Maze);
                    goalMarker.position = new Vector3(run.GoalX / 4096f, 1.2f, run.GoalZ / 4096f);
                }

                var yawDegrees = run.Yaw * 360f / 65536f;
                view.transform.SetPositionAndRotation(
                    new Vector3(run.PlayerX / 4096f, 1.6f, run.PlayerZ / 4096f),
                    Quaternion.Euler(_pitch, yawDegrees, 0));
                ApplyCues(run);
            }
            else
            {
                // タイトルは最初の問の迷路を上から見せる。
                var maze = Maze.Generate(settings.FirstSeed, 0);
                if (_shownStage != -2)
                {
                    _shownStage = -2;
                    BuildMaze(maze);
                    goalMarker.position = new Vector3(
                        Maze.CenterOf(maze.GoalX) / 4096f, 1.2f, Maze.CenterOf(maze.GoalZ) / 4096f);
                }

                var center = maze.Size * 1f;
                view.transform.SetPositionAndRotation(
                    new Vector3(center, maze.Size * 1.6f, center - (maze.Size * 0.9f)),
                    Quaternion.Euler(52f, 0, 0));
                SilenceLoops();
            }

            _hud?.Show(_flow);
            if (_hud != null && _drawnScreen != _flow.ScreenVersion)
            {
                _pressed = null;
                _drawnScreen = _flow.ScreenVersion;
                if (_flow.Screen == FlowScreen.Confirm) { _confirmDrawnAt = InputState.currentTime; }
            }
        }

        public void OnApplicationFocus(bool value)
        {
            if (!Application.isPlaying || EvidenceCapture.IsRunning || Manual)
            {
                return;
            }

            if (_focused == value) { return; }
            _pressed = null;
            if (value && _flow?.Screen == FlowScreen.Confirm)
            {
                _confirmDrawnAt = System.Math.Max(_confirmDrawnAt, InputState.currentTime);
            }

            _focused = value;
            _ignoreUntilFrame = Time.frameCount + 1;
            if (!value)
            {
                _keyboards.Clear();
                _flow?.FocusLost();
            }
            else
            {
                _flow?.DropPendingClicks();
            }

            LockPointer();
        }

        private void Awake()
        {
            if (!Application.isPlaying)
            {
                return;
            }

            ValidateConfiguration();
            SetupAudio();
            Store = FirstStore = SaveIsolation.Choose(_storeOverride, CreateStore);
            _keyboards.Clear();
            _flow = new EchoFlow(settings.Rules, settings.Flow, Store, settings.FirstSeed);
            _flow.Start(InputState.currentTime);
            _font = FontAsset.CreateFontAsset(FontFamily, "Regular");
            if (_font == null)
            {
                Debug.LogWarning($"字体 {FontFamily} が見つからないため、既定の字体で表示します。");
            }

            panel.RegisterUIReloadCallback(OnHudReload);
            Render();
        }

        /// <summary>
        /// 音源を作る。ローパスは同じ GameObject の全ての AudioSource にかかるので、
        /// 音源ごとに子の GameObject を分ける。消音のとき（バッチ実行・撮影）も作り、音量を 0 にする。
        /// </summary>
        private void SetupAudio()
        {
            _muted = AudioPolicy.ShouldMute;
            _bell = MakeLoop("Bell", out _bellFilter);
            _landmarkSources.Add(MakeLoop("Water", out var waterFilter));
            _landmarkFilters.Add(waterFilter);
            _landmarkSources.Add(MakeLoop("Wind", out var windFilter));
            _landmarkFilters.Add(windFilter);
            _echoSource = MakeSource("Echo return");
            _echoSource.gameObject.AddComponent<AudioLowPassFilter>().cutoffFrequency = 2400;
            _stepSource = MakeSource("Footsteps");
            CreateClips();
            AudioSettings.OnAudioConfigurationChanged += OnAudioConfigurationChanged;
        }

        /// <summary>実行時に作る音を全て作り、音源に付けてループを鳴らし始める。音声の再初期化の後にも呼ぶ。</summary>
        private void CreateClips()
        {
            _bell.clip = Track(SynthAudio.Bell());
            _landmarkSources[0].clip = Track(SynthAudio.Water());
            _landmarkSources[1].clip = Track(SynthAudio.Wind());
            _pingClip = Track(SynthAudio.Ping());
            _thudClip = Track(SynthAudio.Thud());
            _stepClip = Track(SynthAudio.Step());
            _confirmClip = Track(SynthAudio.Tone("Confirm", 792));
            _backClip = Track(SynthAudio.Tone("Back", 462));
            _clearClip = Track(SynthAudio.Tone("Clear", 1056));
            _echoSource.clip = _pingClip;
            _bell.Play();
            foreach (var source in _landmarkSources)
            {
                source.Play();
            }
        }

        /// <summary>
        /// 出力の機器・バッファが変わった（音声の再初期化）。前に作った音は予約しても鳴らなくなるので（089）、
        /// 次の Update で作り直す。音を手掛かりに進む作品なので、遊んでいる間なら一時停止にする。
        /// </summary>
        internal void OnAudioConfigurationChanged(bool deviceWasChanged) => _audioChanged = true;

        /// <summary>音声を作り直した回数（テスト用）。</summary>
        internal int AudioRebuilds { get; private set; }

        internal AudioClip PingClip => _pingClip;

        private void RebuildAudioIfChanged()
        {
            if (!_audioChanged)
            {
                return;
            }

            _audioChanged = false;
            AudioRebuilds++;
            if (_echoPending)
            {
                CancelEcho();
            }

            _pings.Clear();
            _bell.Stop();
            _echoSource.Stop();
            _stepSource.Stop();
            audioSource.Stop();
            foreach (var source in _landmarkSources)
            {
                source.Stop();
            }

            foreach (var clip in _clips)
            {
                if (clip != null)
                {
                    Destroy(clip);
                }
            }

            _clips.Clear();
            CreateClips();
            SilenceLoops();
            _keyboards.Clear();
            // AudioReset は未適用の取消も捨てる。先に押された回答だけを残さない。
            _pressed = null;
            if (_flow?.Screen == FlowScreen.Confirm)
            {
                _confirmDrawnAt = System.Math.Max(_confirmDrawnAt, InputState.currentTime);
            }

            _flow?.AudioReset();
        }

        private float Loudness => _muted ? 0 : settings.Volume;

        private AudioClip Track(AudioClip clip)
        {
            _clips.Add(clip);
            return clip;
        }

        private AudioSource MakeSource(string sourceName)
        {
            var child = new GameObject(sourceName);
            child.transform.SetParent(transform, false);
            var source = child.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 0;
            source.volume = 0;
            return source;
        }

        private AudioSource MakeLoop(string sourceName, out AudioLowPassFilter filter)
        {
            var source = MakeSource(sourceName);
            source.loop = true;
            filter = source.gameObject.AddComponent<AudioLowPassFilter>();
            return source;
        }

        private void ApplyCues(EchoRun run)
        {
            if (_bell == null)
            {
                return;
            }

            var playing = _flow.Screen == FlowScreen.Play;
            ApplyCue(_bell, _bellFilter, run.GoalCue(), playing);
            for (var i = 0; i < _landmarkSources.Count && i < run.Landmarks.Count; i++)
            {
                ApplyCue(_landmarkSources[i], _landmarkFilters[i], run.LandmarkCue(i), playing);
            }
        }

        private void SilenceLoops()
        {
            if (_bell != null)
            {
                _bell.volume = 0;
            }

            foreach (var source in _landmarkSources)
            {
                source.volume = 0;
            }
        }

        private void ApplyCue(AudioSource source, AudioLowPassFilter filter, SoundCue cue, bool playing)
        {
            source.volume = playing ? Loudness * cue.GainPermille / 1000f : 0;
            source.panStereo = cue.PanPermille / 1000f;
            filter.cutoffFrequency = cue.CutoffHz;
        }

        private void OnHudReload(PanelRenderer renderer, VisualElement root, int version)
        {
            if (_font != null)
            {
                root.style.unityFontDefinition = FontDefinition.FromSDFFont(_font);
            }

            _pressed = null;
            _hud = new EchoHud(root, (version, item) =>
            {
                if (AcceptInput)
                {
                    _flow.MenuClick(InputState.currentTime, version, item);
                }
            }, ConnectAnswer);
            Render();
        }

        private void OnEnable()
        {
            if (Application.isPlaying)
            {
                if (_flow?.Screen == FlowScreen.Confirm)
                {
                    _confirmDrawnAt = System.Math.Max(_confirmDrawnAt, InputState.currentTime);
                }

                InputSystem.onEvent += ReadInputEvent;
                InputSystem.onDeviceChange += DeviceChanged;
            }
        }

        private void OnDisable()
        {
            InputSystem.onEvent -= ReadInputEvent;
            InputSystem.onDeviceChange -= DeviceChanged;
            _keyboards.Clear();
            _flow?.ResetInput();
            _pressed = null;
            _pendingDowns = 0;
        }

        private bool AcceptInput =>
            isActiveAndEnabled && Application.isPlaying && !Manual && !EvidenceCapture.IsRunning && _focused &&
            Time.frameCount > _ignoreUntilFrame && _flow != null;

        private void ObservePress(double time)
        {
            // 同一フレームの古い押下を、後続の新しい押下で有効にしない。
            if (_mouseFrame != Time.frameCount) { _pendingDowns = 0; }
            _mouseDownAt = _pendingDowns == 0 ? time : System.Math.Min(_mouseDownAt, time);
            _pendingDowns++;
            _mouseFrame = Time.frameCount;
        }

        private void ConnectAnswer(Button button, int version, int item)
        {
            button.RegisterCallback<PointerDownEvent>(e =>
            {
                _pressed = null;
                if (e.button != 0 || !button.worldBound.Contains(e.position) || !AcceptInput || version != _flow.ScreenVersion || _flow.Screen != FlowScreen.Confirm) { return; }
                // Input System を通らない UI 直接操作でも、押した時点で記録する。
                _pressedAt = _pendingDowns == 0 ? InputState.currentTime : _mouseDownAt;
                if (_pendingDowns > 0) { _pendingDowns--; }
                if (CanPress(_pressedAt)) { _pressed = button; }
            }, TrickleDown.TrickleDown);
            button.RegisterCallback<PointerCancelEvent>(_ => _pressed = null, TrickleDown.TrickleDown);
            button.RegisterCallback<PointerCaptureOutEvent>(_ => _pressed = null, TrickleDown.TrickleDown);
            button.clickable.clickedWithEventInfo += e =>
            {
                var valid = _pressed == button && e is PointerUpEvent && AcceptInput &&
                    version == _flow.ScreenVersion && CanPress(_pressedAt);
                _pressed = null;
                if (valid) { _flow.MenuClick(InputState.currentTime, version, item, _pressedAt); }
            };
        }

        private bool CanPress(double time) =>
            _flow.Screen != FlowScreen.Confirm || (_drawnScreen == _flow.ScreenVersion && time >= _confirmDrawnAt);

        private void ReadInputEvent(InputEventPtr inputEvent, InputDevice device)
        {
            // clicked で受け取れるのは解放時刻。確認には左押下の発生秒を使う。
            if (device is Mouse source && source.leftButton.ReadValueFromEvent(inputEvent, out var pressed) &&
                pressed >= 0.5f && !source.leftButton.isPressed)
            {
                ObservePress(inputEvent.time);
            }

            if (!AcceptInput)
            {
                return;
            }

            if (device is Keyboard keyboard)
            {
                if (!keyboard.added || !keyboard.enabled) { return; }
                ReadKey(keyboard.wKey, FlowKey.Up, 0, inputEvent);
                ReadKey(keyboard.upArrowKey, FlowKey.Up, 1, inputEvent);
                ReadKey(keyboard.sKey, FlowKey.Down, 2, inputEvent);
                ReadKey(keyboard.downArrowKey, FlowKey.Down, 3, inputEvent);
                ReadKey(keyboard.aKey, FlowKey.Left, 4, inputEvent);
                ReadKey(keyboard.leftArrowKey, FlowKey.Left, 5, inputEvent);
                ReadKey(keyboard.dKey, FlowKey.Right, 6, inputEvent);
                ReadKey(keyboard.rightArrowKey, FlowKey.Right, 7, inputEvent);
                ReadKey(keyboard.enterKey, FlowKey.Confirm, 8, inputEvent);
                ReadKey(keyboard.numpadEnterKey, FlowKey.Confirm, 9, inputEvent);
                ReadKey(keyboard.escapeKey, FlowKey.Back, 10, inputEvent);
                ReadKey(keyboard.leftShiftKey, FlowKey.Slow, 11, inputEvent);
                ReadKey(keyboard.rightShiftKey, FlowKey.Slow, 12, inputEvent);
                ReadKey(keyboard.spaceKey, FlowKey.Ping, 13, inputEvent);
                ReadKey(keyboard.hKey, FlowKey.Assist, 14, inputEvent);
                ReadKey(keyboard.f1Key, FlowKey.Debug, 15, inputEvent);
            }
            else if (device is Mouse mouse && _flow.Screen == FlowScreen.Play)
            {
                if (mouse.delta.ReadValueFromEvent(inputEvent, out var delta) && delta != Vector2.zero)
                {
                    _flow.Look(inputEvent.time, Mathf.RoundToInt(delta.x) * settings.MouseSensitivity);
                    _pitch = Mathf.Clamp(_pitch - (delta.y * 0.12f), -70f, 70f);
                }
            }
        }

        private const int KeyboardBindings = 16;

        private sealed class KeyboardHold
        {
            public KeyboardHold(long id) => Id = id;

            public long Id { get; }
            public readonly (FlowKey Key, double Time)?[] Down = new (FlowKey, double)?[KeyboardBindings];
        }

        private readonly Dictionary<Keyboard, KeyboardHold> _keyboards = new();
        private long _nextKeyboard;

        private void DeviceChanged(InputDevice device, InputDeviceChange change)
        {
            if (device is not Keyboard keyboard ||
                change is not (InputDeviceChange.Removed or InputDeviceChange.Disconnected or
                    InputDeviceChange.Disabled or InputDeviceChange.SoftReset or InputDeviceChange.HardReset) ||
                !_keyboards.Remove(keyboard, out var owner)) { return; }

            // 同じ端末がすぐ戻っても、新しい接続と古い解放は別。未適用の押下より前に離さない。
            var now = InputState.currentTime;
            for (var slot = 0; slot < owner.Down.Length; slot++)
            {
                if (owner.Down[slot] is { } press)
                {
                    _flow.Key(System.Math.Max(now, press.Time), press.Key, false, slot, owner.Id);
                }
            }
        }

        private void ReadKey(ButtonControl control, FlowKey key, int source, InputEventPtr inputEvent)
        {
            if (!control.ReadValueFromEvent(inputEvent, out var value)) { return; }
            var keyboard = (Keyboard)control.device;
            // 同一端末の再追加後には isPressed が実値とずれることがある。
            var down = value >= 0.5f;
            if (down == (control.ReadValue() >= 0.5f)) { return; }
            var time = inputEvent.time;
            var late = time < keyboard.lastUpdateTime;
            // 古い状態は端末に反映されない。解放で現在の保持を壊さず、
            // 確認では保持の再通知と区別できない押下を取消に限って通す。
            if (late && !down) { return; }
            if (late && _flow.Screen == FlowScreen.Confirm && key != FlowKey.Back)
            {
                if (key is FlowKey.Up or FlowKey.Down && CanPress(time)) { _flow.UncertainDirection(time); }
                return;
            }

            if (down)
            {
                if (!CanPress(time)) { return; }
                if (!_keyboards.TryGetValue(keyboard, out var owner))
                {
                    owner = new KeyboardHold(++_nextKeyboard);
                    _keyboards.Add(keyboard, owner);
                }

                if (owner.Down[source] != null) { return; }
                _flow.Key(time, key, true, source, owner.Id);
                // 過去の状態通知は端末に反映されず、後続の解放も変化として届かない。
                // 単発操作は発生時刻で届け、実際に押されていないキーを保持しない。
                if (late)
                {
                    _flow.Key(time, key, false, source, owner.Id);
                    return;
                }

                owner.Down[source] = (key, time);
            }
            else if (_keyboards.TryGetValue(keyboard, out var held) &&
                held.Down[source] is { } press && time >= press.Time)
            {
                held.Down[source] = null;
                _flow.Key(time, key, false, source, held.Id);
            }
        }

        private void Update()
        {
            if (!Application.isPlaying)
            {
                ShowPreview();
                return;
            }

            RebuildAudioIfChanged();
            if (AcceptInput)
            {
                _flow.Advance(InputState.currentTime);
                Footsteps();
            }

            LockPointer();
            Render();
        }

        private void Footsteps()
        {
            var run = _flow.Run;
            if (run == null || _flow.Screen != FlowScreen.Play || _stepClip == null)
            {
                return;
            }

            var dx = run.PlayerX - _lastX;
            var dz = run.PlayerZ - _lastZ;
            _lastX = run.PlayerX;
            _lastZ = run.PlayerZ;
            var moved = Mathf.Sqrt(((float)dx * dx) + ((float)dz * dz)) / Acoustics.UnitsPerMeter;
            if (moved > 2f)
            {
                // 問の切り替え・読み込みで位置が飛んだ。歩いた距離に数えない。
                return;
            }

            _stepTimer -= moved;
            if (_stepTimer <= 0 && moved > 0)
            {
                _stepTimer = 1.6f;
                // Shift でゆっくり歩くと足音も小さくする。
                _stepSource.volume = Loudness * (_flow.Slow ? 0.18f : 0.35f);
                _stepSource.PlayOneShot(_stepClip);
            }
        }

        private void LockPointer()
        {
            var locked = _flow != null && _flow.Screen == FlowScreen.Play && _focused && !Manual &&
                !Application.isBatchMode && !EvidenceCapture.IsRunning;
            Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible = !locked;
        }

        private void ShowPreview()
        {
            if (_previewShown || !settings || !mazeFilter)
            {
                return;
            }

            _previewShown = true;
            BuildMaze(Maze.Generate(settings.FirstSeed, 0));
        }

        private void BuildMaze(Maze maze)
        {
            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var colors = new List<Color>();
            var indices = new List<int>();
            for (var z = 0; z < maze.Size; z++)
            {
                for (var x = 0; x < maze.Size; x++)
                {
                    if (maze.IsWall(x, z))
                    {
                        AddBox(vertices, normals, colors, indices, x * 2f, z * 2f, 2f, 3f,
                            new Color(0.36f, 0.38f, 0.44f));
                    }
                    else
                    {
                        AddFloor(vertices, normals, colors, indices, x * 2f, z * 2f,
                            new Color(0.16f, 0.17f, 0.2f));
                    }
                }
            }

            if (_mazeMesh == null)
            {
                _mazeMesh = new Mesh { name = "Maze" };
                if (!Application.isPlaying)
                {
                    _mazeMesh.hideFlags = HideFlags.DontSave;
                }
            }

            _mazeMesh.Clear();
            _mazeMesh.SetVertices(vertices);
            _mazeMesh.SetNormals(normals);
            _mazeMesh.SetColors(colors);
            _mazeMesh.SetTriangles(indices, 0);
            _mazeMesh.RecalculateBounds();
            mazeFilter.sharedMesh = _mazeMesh;
            if (_mazeMaterial == null)
            {
                _mazeMaterial = new Material(Shader.Find("Universal Render Pipeline/Lit"))
                {
                    color = Color.white,
                };
                if (!Application.isPlaying)
                {
                    _mazeMaterial.hideFlags = HideFlags.DontSave;
                }

                mazeRenderer.sharedMaterial = _mazeMaterial;
            }
        }

        private static void AddFloor(
            List<Vector3> vertices, List<Vector3> normals, List<Color> colors,
            List<int> indices, float x, float z, Color color)
        {
            var start = vertices.Count;
            vertices.Add(new Vector3(x, 0, z));
            vertices.Add(new Vector3(x, 0, z + 2));
            vertices.Add(new Vector3(x + 2, 0, z + 2));
            vertices.Add(new Vector3(x + 2, 0, z));
            for (var i = 0; i < 4; i++)
            {
                normals.Add(Vector3.up);
                colors.Add(color);
            }

            indices.AddRange(new[] { start, start + 1, start + 2, start, start + 2, start + 3 });
        }

        /// <summary>箱の 5 面（底面は描かない）。上面は外積の向き（−Z）に合わせ、原点を奥の辺（z + size）に置く。</summary>
        internal static void AddBox(
            List<Vector3> vertices, List<Vector3> normals, List<Color> colors,
            List<int> indices, float x, float z, float size, float height, Color color)
        {
            var faces = new[]
            {
                (new Vector3(0, 0, 1), new Vector3(x, 0, z + size)),
                (new Vector3(0, 0, -1), new Vector3(x + size, 0, z)),
                (new Vector3(1, 0, 0), new Vector3(x + size, 0, z + size)),
                (new Vector3(-1, 0, 0), new Vector3(x, 0, z)),
                (new Vector3(0, 1, 0), new Vector3(x, height, z + size)),
            };
            foreach (var (normal, origin) in faces)
            {
                var right = Vector3.Cross(Vector3.up, normal);
                if (normal == Vector3.up)
                {
                    right = Vector3.right;
                }

                var up = Vector3.Cross(normal, right);
                var width = size;
                var depth = normal == Vector3.up ? size : height;
                var start = vertices.Count;
                vertices.Add(origin);
                vertices.Add(origin + (right * width));
                vertices.Add(origin + (right * width) + (up * depth));
                vertices.Add(origin + (up * depth));
                for (var i = 0; i < 4; i++)
                {
                    normals.Add(normal);
                    colors.Add(color);
                }

                indices.AddRange(new[] { start, start + 1, start + 2, start, start + 2, start + 3 });
            }
        }

        /// <summary>保存の成否は音にしない：鐘と反響を聞き分ける作品なので、知らせは文字だけにする（クリアの音と同じ Tick にも起きる）。</summary>
        private void PlayEvent(FlowEvent flowEvent)
        {
            if (audioSource == null || _pingClip == null)
            {
                return;
            }

            audioSource.volume = Loudness;
            switch (flowEvent)
            {
                case FlowEvent.Collision:
                    PlayEffect(_thudClip);
                    break;
                case FlowEvent.Ping:
                    PlayPing();
                    break;
                case FlowEvent.StageClear:
                    PlayEffect(_clearClip);
                    break;
                case FlowEvent.MenuConfirm:
                    PlayEffect(_confirmClip);
                    break;
                case FlowEvent.MenuBack:
                    PlayEffect(_backClip);
                    break;
            }
        }

        /// <summary>
        /// 反響ピン：鳴らした音に続けて、壁までの距離で決まる遅れと大きさで返りの音を予約する。
        /// </summary>
        /// <remarks>
        /// 返りの音源は 1 つ。設定の検証で、再使用待ちは最も遅い返りが鳴り終わるまで
        /// （80 + 60 × 10m = 680ms ＋ 音の長さ 250ms = 930ms → 56 Tick 以上。既定 60 Tick = 1 秒）に限るので、
        /// 次のピンが前の返りを打ち切ることはない。
        /// 同じ Tick にゴールへ着いたピンは前の問のものなので、返りを予約しない（ピンの音だけ鳴らす）。
        /// </remarks>
        private void PlayPing()
        {
            PlayEffect(_pingClip);
            PingsPlayed++;
            if (_pings.Count == 0)
            {
                return;
            }

            var ping = _pings.Dequeue();
            LastEchoReturn = ping.Echo;
            if (!LastEchoReturn.Audible || _flow.Run == null || _flow.Run.Stage != ping.Stage)
            {
                return;
            }

            _echoSource.volume = Loudness * 0.7f * LastEchoReturn.GainPermille / 1000f;
            var at = AudioSettings.dspTime + (LastEchoReturn.DelayMs / 1000.0);
            _echoSource.PlayScheduled(at);
            _echoEndsAt = at + _pingClip.length;
            _echoPending = true;
            _echoStage = ping.Stage;
        }

        private void PlayEffect(AudioClip clip)
        {
            audioSource.PlayOneShot(clip);
            EffectsPlayed++;
        }

        private void CancelEcho()
        {
            _echoSource.Stop();
            _echoPending = false;
            EchoesCancelled++;
        }

        private void OnDestroy()
        {
            AudioSettings.OnAudioConfigurationChanged -= OnAudioConfigurationChanged;
            foreach (var clip in _clips)
            {
                if (clip != null)
                {
                    Destroy(clip);
                }
            }

            if (_font != null)
            {
                Destroy(_font);
            }

            if (_mazeMesh != null)
            {
                if (Application.isPlaying)
                {
                    Destroy(_mazeMesh);
                }
                else
                {
                    DestroyImmediate(_mazeMesh);
                }
            }

            if (_mazeMaterial != null)
            {
                if (Application.isPlaying)
                {
                    Destroy(_mazeMaterial);
                }
                else
                {
                    DestroyImmediate(_mazeMaterial);
                }
            }
        }
    }
}
