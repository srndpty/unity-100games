using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.ExceptionServices;
using Game.App;
using Game.Core;
using Game.Unity.Evidence;
using Games100.Input;
using SaveText;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TextCore.Text;
using UnityEngine.UIElements;

namespace Game.Unity
{
    /// <summary>
    /// Flow を時計と入力で進め、フィールドを描く。ホスト／参加モードでは UDP を中継する。
    /// 座標はフィールド左下原点、x 右・y 上で Core と一致する（表示は中心へ寄せる）。
    /// </summary>
    [ExecuteAlways]
    public sealed class RallyGame : MonoBehaviour
    {
        internal const string FontFamily = "BIZ UDPGothic";
        private const string SaveFileName = "rollback-rally-save.txt";

        private static ISaveStore _storeForTests;

        [SerializeField] private RallySettings settings;
        [SerializeField] private Camera view;
        [SerializeField] private PanelRenderer panel;
        [SerializeField] private AudioSource audioSource;
        [SerializeField] private MeshFilter meshFilter;
        [SerializeField] private MeshRenderer meshRenderer;

        private const int KeyboardBindings = 7;
        private KeyboardHolds<FlowKey> _keyboards;
        private RallyFlow _flow;
        private RallyHud _hud;
        private FontAsset _font;
        private bool _focused = true;
        private int _drawnMenu = -1;
        private double _confirmDrawnAt;
        private double? _mouseDownAt;
        private int _mouseFrame = -1;
        private Button _pressed;
        private double _pressedAt;
        private int _ignoreUntilFrame;
        private Mesh _mesh;
        private RollbackSession _displayedSession;
        private float _displayedOpponentY;
        private AudioClip _tone;
        private bool _audioChanged;
        private bool _previewShown;
        private UdpClient _udp;
        private IPEndPoint _remote;
        private long _udpAttempt = -1;

        /// <summary>まだ伝えていない、最初の保存の例外。フレームの残りを終えてから投げ直す。</summary>
        private ExceptionDispatchInfo _saveError;

        internal RallyFlow Flow => _flow;

        internal RallyHud Hud => _hud;

        internal RallySettings Settings => settings;

        internal AudioClip Tone => _tone;

        internal int LocalUdpPort => ((IPEndPoint)_udp.Client.LocalEndPoint).Port;

        internal bool Manual { get; set; }

        /// <summary>Awake が最初に使った保存先（隔離の確認用。後の差し替えでは変わらない）。</summary>
        internal ISaveStore FirstStore { get; private set; }

        /// <summary>シーンを読み込む前に、Awake が使う保存先を決める。null で元に戻す。</summary>
        internal static void UseStoreForTests(ISaveStore store) => _storeForTests = store;

        /// <summary>Domain Reload を切ったエディタでは静的な値が残る。中断したテストの差し替えを、次に遊ぶときへ持ち越さない。</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ClearStoreForTests() => _storeForTests = null;

        /// <summary>撮影とバッチ実行はメモリに置き、本物のセーブに触れない。</summary>
        internal static ISaveStore CreateStore(bool isolated) => isolated
            ? new MemorySaveStore()
            : new FileSaveStore(Path.Combine(Application.persistentDataPath, SaveFileName), SaveCodec.MaxFileBytes);

        public void Configure(
            RallySettings tuning, Camera camera, PanelRenderer renderer,
            AudioSource sound, MeshFilter filter, MeshRenderer renderer3d)
        {
            settings = tuning;
            view = camera;
            panel = renderer;
            audioSource = sound;
            meshFilter = filter;
            meshRenderer = renderer3d;
        }

        public void ValidateConfiguration()
        {
            if (!settings || !view || !panel || !panel.panelSettings || !panel.visualTreeAsset ||
                !audioSource || !meshFilter || !meshRenderer || !meshRenderer.sharedMaterial)
            {
                throw new InvalidOperationException("ROLLBACK RALLY のシーン参照が不足しています。");
            }

            settings.Validate();
        }

        internal void ReinitializeForCaptureOrTests(ISaveStore store)
        {
            Manual = true;
            ClearDevices();
            CloseUdp();
            _saveError = null;
            _flow = new RallyFlow(settings.Rules, settings.Flow, store, EvidenceCapture.Seed);
            _drawnMenu = -1;
            _flow.Start(0);
            Render();
        }

        internal void Render(float deltaTime = 0)
        {
            if (_flow == null)
            {
                return;
            }

            foreach (var flowEvent in _flow.TakeEvents())
            {
                PlayEvent(flowEvent);
            }

            var builder = new MeshBuilder();
            var session = _flow.Session;
            var state = session.State;
            var opponentY = session.LocalPlayer == 0 ? state.RightY : state.LeftY;
            if (_displayedSession != session || _flow.Screen != FlowScreen.Play ||
                Manual || EvidenceCapture.IsRunning)
            {
                _displayedSession = session;
                _displayedOpponentY = opponentY;
            }
            else
            {
                _displayedOpponentY = SmoothOpponent(
                    _displayedOpponentY, opponentY, deltaTime, settings.OpponentHalfLife);
            }

            var leftY = session.LocalPlayer == 0 ? state.LeftY : _displayedOpponentY;
            var rightY = session.LocalPlayer == 0 ? _displayedOpponentY : state.RightY;
            DrawField(builder, state, leftY, rightY);
            builder.Apply(ref _mesh, meshFilter, meshRenderer, Application.isPlaying);
            _hud?.Show(_flow);
            if (_hud != null && _drawnMenu != _flow.MenuVersion)
            {
                _pressed = null;
                _drawnMenu = _flow.MenuVersion;
                _confirmDrawnAt = InputState.currentTime;
            }
        }

        public void OnApplicationFocus(bool value)
        {
            if (!Application.isPlaying || EvidenceCapture.IsRunning || Manual)
            {
                return;
            }

            if (_focused == value) { return; }
            if (value && _flow != null && _flow.InConfirm)
            {
                // 選択を戻した表示を描き直すまで、方向もクリックも選び直しと認めない。
                _drawnMenu = -1;
            }

            if (!value) { ClearDevices(); }
            _focused = value;
            _ignoreUntilFrame = Time.frameCount + 1;
            if (!value)
            {
                _flow?.FocusLost();
            }
            else
            {
                _flow?.DropPendingClicks();
            }
        }

        private void Awake()
        {
            if (!Application.isPlaying)
            {
                return;
            }

            ValidateConfiguration();
            _keyboards = new(KeyboardBindings, AcceptKey,
                (time, key, down, slot, id) => _flow.Key(time, key, down, slot, id));
            FirstStore = SaveIsolation.Choose(_storeForTests, CreateStore);
            _flow = new RallyFlow(settings.Rules, settings.Flow, FirstStore);
            _flow.Start(InputState.currentTime);
            _font = FontAsset.CreateFontAsset(FontFamily, "Regular");
            if (_font == null)
            {
                Debug.LogWarning($"字体 {FontFamily} が見つからないため、既定の字体で表示します。");
            }

            panel.RegisterUIReloadCallback(OnHudReload);
            Render();
        }

        private void OnHudReload(PanelRenderer renderer, VisualElement root, int version)
        {
            if (_font != null)
            {
                root.style.unityFontDefinition = FontDefinition.FromSDFFont(_font);
            }

            _pressed = null;
            _drawnMenu = -1;
            _hud = new RallyHud(root, (version, item) =>
            {
                var now = InputState.currentTime;
                if (AcceptInput && version == _flow.MenuVersion)
                {
                    _flow.MenuClick(now, version, item, _flow.InConfirm ? _pressedAt : now);
                }
            }, ConnectAnswer);
            Render();
        }

        private void OnEnable()
        {
            if (Application.isPlaying)
            {
                if (_flow?.InConfirm == true) { _drawnMenu = -1; }

                InputSystem.onDeviceChange += DeviceChanged;
                InputSystem.onEvent += ReadInputEvent;
                AudioSettings.OnAudioConfigurationChanged += OnAudioConfigurationChanged;
                RebuildTone();
            }
        }

        private void OnDisable()
        {
            InputSystem.onEvent -= ReadInputEvent;
            InputSystem.onDeviceChange -= DeviceChanged;
            ClearDevices();
            if (_flow?.InConfirm == true) { _flow.FocusLost(); }
            else { _flow?.ResetInput(); }

            AudioSettings.OnAudioConfigurationChanged -= OnAudioConfigurationChanged;
        }

        internal void OnAudioConfigurationChanged(bool deviceWasChanged) => _audioChanged = true;

        private void RebuildTone()
        {
            _audioChanged = false;
            if (_tone != null)
            {
                audioSource.Stop();
                Destroy(_tone);
            }

            var samples = new float[2400];
            for (var i = 0; i < samples.Length; i++)
            {
                samples[i] = Mathf.Sin(i * 2 * Mathf.PI * 880 / 48000f) *
                    (1f - (i / (float)samples.Length)) * 0.5f;
            }

            _tone = AudioClip.Create("Tone", samples.Length, 1, 48000, false);
            _tone.SetData(samples, 0);
        }

        private bool AcceptInput =>
            isActiveAndEnabled && Application.isPlaying && !Manual && !EvidenceCapture.IsRunning && _focused &&
            Time.frameCount > _ignoreUntilFrame && _flow != null;

        private void ObservePress(double time)
        {
            // 同一フレームの古い押下を、後続の新しい押下で有効にしない。
            _mouseDownAt = _mouseFrame == Time.frameCount && _mouseDownAt.HasValue
                ? Math.Min(_mouseDownAt.Value, time) : time;
            _mouseFrame = Time.frameCount;
        }

        private void ConnectAnswer(Button button, Action answer)
        {
            button.RegisterCallback<PointerDownEvent>(e =>
            {
                _pressed = null;
                if (e.button != 0 || !button.worldBound.Contains(e.position) || !AcceptInput || !_flow.InConfirm) { return; }
                // Input System を通らない UI 直接操作でも、押した時点で記録する。
                _pressedAt = _mouseDownAt ?? InputState.currentTime;
                if (CanPress(_pressedAt)) { _pressed = button; }
            }, TrickleDown.TrickleDown);
            button.RegisterCallback<PointerCancelEvent>(_ => _pressed = null, TrickleDown.TrickleDown);
            button.RegisterCallback<PointerCaptureOutEvent>(_ => _pressed = null);
            button.clickable.clickedWithEventInfo += e =>
            {
                var valid = _pressed == button && e is PointerUpEvent && CanPress(_pressedAt);
                _pressed = null;
                if (valid) { answer(); }
            };
        }

        private bool CanPress(double time) =>
            !_flow.InConfirm || (_drawnMenu == _flow.MenuVersion && time >= _confirmDrawnAt);

        private void ReadInputEvent(InputEventPtr inputEvent, InputDevice device)
        {
            // clicked は解放時に届くため、押したイベントの時刻を別に控える。
            if (device is Mouse mouse && mouse.leftButton.ReadValueFromEvent(inputEvent, out var pressed) &&
                pressed >= 0.5f && !mouse.leftButton.isPressed)
            {
                ObservePress(inputEvent.time);
            }

            if (!AcceptInput || device is not Keyboard keyboard)
            {
                return;
            }

            _keyboards.Read(keyboard.upArrowKey, FlowKey.Up, 0, inputEvent);
            _keyboards.Read(keyboard.wKey, FlowKey.Up, 1, inputEvent);
            _keyboards.Read(keyboard.downArrowKey, FlowKey.Down, 2, inputEvent);
            _keyboards.Read(keyboard.sKey, FlowKey.Down, 3, inputEvent);
            _keyboards.Read(keyboard.enterKey, FlowKey.Confirm, 4, inputEvent);
            _keyboards.Read(keyboard.numpadEnterKey, FlowKey.Confirm, 5, inputEvent);
            _keyboards.Read(keyboard.escapeKey, FlowKey.Back, 6, inputEvent);
        }

        private void ClearDevices()
        {
            _keyboards?.Clear();
            _pressed = null;
            _mouseDownAt = null;
        }

        private void DeviceChanged(InputDevice device, InputDeviceChange change) =>
            _keyboards.DeviceChanged(device, change, InputState.currentTime);

        private bool AcceptKey(FlowKey key, double time, PressTiming timing)
        {
            if (!CanPress(time)) { return false; }
            if (timing == PressTiming.Current || !_flow.InConfirm) { return true; }
            if (key is FlowKey.Up or FlowKey.Down) { _flow.UncertainDirection(time); }
            return key == FlowKey.Back;
        }

        private void Update()
        {
            if (!Application.isPlaying)
            {
                ShowPreview();
                return;
            }

            if (_audioChanged)
            {
                RebuildTone();
            }

            if (AcceptInput || (!Manual && _flow.UsesUdp))
            {
                PlayFrame(InputState.currentTime);
            }
            else
            {
                Render(Time.unscaledDeltaTime);
            }
        }

        /// <summary>
        /// 1 フレーム分の進行・送受信・描画。保存の例外は全て終えてから、最初の 1 つを元のまま伝える。
        /// ほかの例外は、状態が整っているとは限らないので、その場で伝える。
        /// 保存するのは進行の中だけで、届いたパケットを当てる間には保存しない。
        /// </summary>
        internal void PlayFrame(double now)
        {
            _flow.Advance(now, out var saveError);
            _saveError ??= saveError;
            PumpUdp();
            Render(Time.unscaledDeltaTime);
            var error = _saveError;
            _saveError = null;
            error?.Throw();
        }

        internal void PumpUdp()
        {
            if (!_flow.UsesUdp)
            {
                if (_udp != null)
                {
                    CloseUdp();
                }

                return;
            }

            if (_udpAttempt != _flow.NetworkAttempt)
            {
                OpenUdp(_flow.Mode);
            }

            if (_udp == null)
            {
                return;
            }

            try
            {
                while (_udp.Available > 0)
                {
                    var sender = new IPEndPoint(IPAddress.Any, 0);
                    var data = _udp.Receive(ref sender);
                    if (_remote != null && !_remote.Equals(sender))
                    {
                        continue;
                    }

                    if (_flow.ReceivePacket(data, out var reply))
                    {
                        _remote = sender;
                    }

                    if (reply != null)
                    {
                        _udp.Send(reply, reply.Length, sender);
                    }
                }

                foreach (var packet in _flow.TakeOutgoing())
                {
                    if (_remote != null)
                    {
                        _udp.Send(packet, packet.Length, _remote);
                    }
                }
            }
            catch (SocketException error)
            {
                _flow.FailTransport($"UDP 通信に失敗しました：{error.Message}");
                CloseUdp();
            }
        }

        private void OpenUdp(MatchMode mode)
        {
            CloseUdp();
            try
            {
                if (mode == MatchMode.Host)
                {
                    _udp = new UdpClient(settings.Port);
                    _remote = null;
                }
                else
                {
                    _udp = new UdpClient(0);
                    _remote = new IPEndPoint(IPAddress.Parse(settings.HostAddress), settings.Port);
                }

                _udpAttempt = _flow.NetworkAttempt;
            }
            catch (Exception error) when (error is SocketException or FormatException)
            {
                _flow.FailTransport($"UDP を開けません：{error.Message}");
                CloseUdp();
            }
        }

        private void CloseUdp()
        {
            _udp?.Dispose();
            _udp = null;
            _remote = null;
            _udpAttempt = -1;
        }

        private void ShowPreview()
        {
            if (_previewShown || !settings || !meshFilter)
            {
                return;
            }

            _previewShown = true;
            var builder = new MeshBuilder();
            var state = new RollbackSession(settings.Rules, 1, 0).State;
            DrawField(builder, state, state.LeftY, state.RightY);
            builder.Apply(ref _mesh, meshFilter, meshRenderer, false);
        }

        internal static float SmoothOpponent(float shown, float target, float deltaTime, float halfLife) =>
            halfLife == 0 || Mathf.Abs(shown - target) <= 1
                ? target
                : target + ((shown - target) * Mathf.Pow(0.5f, deltaTime / halfLife));

        private static void DrawField(MeshBuilder builder, PongState state, float leftY, float rightY)
        {
            const float scale = 1f / PongMatch.Scale;
            var width = PongMatch.FieldWidth * scale;
            var height = PongMatch.FieldHeight * scale;
            builder.Quad(-width / 2, -height / 2, width, height, new Color(0.05f, 0.08f, 0.12f));
            for (var y = -height / 2; y < height / 2; y += 6f)
            {
                builder.Quad(-0.3f, y, 0.6f, 3f, new Color(0.5f, 0.55f, 0.6f));
            }

            var paddleHeight = PongMatch.PaddleHeight * scale;
            builder.Quad(
                -width / 2 + (PongMatch.PaddleX * scale) - 0.8f,
                (leftY * scale) - (height / 2) - (paddleHeight / 2),
                1.6f, paddleHeight, new Color(0.4f, 0.85f, 1f));
            builder.Quad(
                width / 2 - (PongMatch.PaddleX * scale) - 0.8f,
                (rightY * scale) - (height / 2) - (paddleHeight / 2),
                1.6f, paddleHeight, new Color(1f, 0.6f, 0.4f));
            builder.Quad(
                (state.BallX * scale) - (width / 2) - 1f,
                (state.BallY * scale) - (height / 2) - 1f,
                2f, 2f, Color.white);
        }

        private void PlayEvent(FlowEvent flowEvent)
        {
            if (AudioPolicy.ShouldMute || audioSource == null || _tone == null)
            {
                return;
            }

            audioSource.volume = settings.Volume;
            audioSource.pitch = flowEvent switch
            {
                FlowEvent.Score => 1.4f,
                FlowEvent.Goal => 1.8f,
                FlowEvent.MenuConfirm => 1.2f,
                FlowEvent.MenuBack => 0.7f,
                _ => 0f,
            };
            if (audioSource.pitch > 0)
            {
                audioSource.PlayOneShot(_tone);
            }

            audioSource.pitch = 1f;
        }

        private void OnDestroy()
        {
            CloseUdp();
            if (_tone != null)
            {
                Destroy(_tone);
            }

            if (_font != null)
            {
                Destroy(_font);
            }

            if (_mesh != null)
            {
                if (Application.isPlaying)
                {
                    Destroy(_mesh);
                }
                else
                {
                    DestroyImmediate(_mesh);
                }
            }

        }

        /// <summary>色付き四角を積む小さなメッシュ生成器。</summary>
        private sealed class MeshBuilder
        {
            private readonly List<Vector3> _vertices = new();
            private readonly List<Color> _colors = new();
            private readonly List<int> _indices = new();

            public void Quad(float x, float y, float width, float height, Color color)
            {
                var start = _vertices.Count;
                _vertices.Add(new Vector3(x, y, 0));
                _vertices.Add(new Vector3(x, y + height, 0));
                _vertices.Add(new Vector3(x + width, y + height, 0));
                _vertices.Add(new Vector3(x + width, y, 0));
                for (var i = 0; i < 4; i++)
                {
                    _colors.Add(color);
                }

                _indices.AddRange(new[] { start, start + 1, start + 2, start, start + 2, start + 3 });
            }

            public void Apply(
                ref Mesh mesh, MeshFilter filter,
                MeshRenderer renderer, bool playing)
            {
                if (mesh == null)
                {
                    mesh = new Mesh { name = "RollbackRally" };
                    if (!playing)
                    {
                        mesh.hideFlags = HideFlags.DontSave;
                    }
                }

                mesh.Clear();
                mesh.SetVertices(_vertices);
                mesh.SetColors(_colors);
                mesh.SetTriangles(_indices, 0);
                mesh.RecalculateBounds();
                filter.sharedMesh = mesh;
                var block = new MaterialPropertyBlock();
                block.SetColor("_RendererColor", Color.white);
                block.SetVector("_Flip", Vector4.one);
                renderer.SetPropertyBlock(block);
            }
        }
    }
}
