using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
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
    public sealed class CoopGame : MonoBehaviour
    {
        internal const string FontFamily = "BIZ UDPGothic";
        private const string SaveFileName = "two-keys-save.txt";

        private static ISaveStore _storeForTests;

        [SerializeField] private CoopSettings settings;
        [SerializeField] private Camera view;
        [SerializeField] private PanelRenderer panel;
        [SerializeField] private AudioSource audioSource;
        [SerializeField] private MeshFilter meshFilter;
        [SerializeField] private MeshRenderer meshRenderer;

        private const int KeyboardBindings = 15;
        private KeyboardHolds<FlowKey> _keyboards;
        private CoopFlow _flow;
        private CoopHud _hud;
        private FontAsset _font;
        private bool _focused = true;
        private int _ignoreUntilFrame;
        private int _drawnMenu = -1;
        private double _confirmDrawnAt;
        private double _mouseDownAt;
        private int _pendingDowns;
        private int _mouseFrame;
        private Button _pressed;
        private double _pressedAt;
        private Mesh _mesh;
        private AudioClip _tone;
        private bool _audioChanged;
        private bool _previewShown;
        private UdpClient _udp;
        private IPEndPoint _remote;
        private long _udpAttempt = -1;

        internal CoopFlow Flow => _flow;

        internal CoopHud Hud => _hud;

        internal CoopSettings Settings => settings;

        internal AudioClip Tone => _tone;

        internal bool Manual { get; set; }

        /// <summary>Awake で最初に読んだ保存先。</summary>
        internal ISaveStore FirstStore { get; private set; }

        /// <summary>
        /// シーンを読み込む前にテストが保存先を決める（null で戻す）。エディタの画面で流す PlayMode テストは
        /// バッチ実行ではないので、これがないと最初の読み込みが本物のセーブに届く。
        /// </summary>
        internal static void UseStoreForTests(ISaveStore store) => _storeForTests = store;

        /// <summary>Domain Reload を切ったエディタでは静的な値が残る。中断したテストの差し替えを、次に遊ぶときへ持ち越さない。</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ClearStoreForTests() => _storeForTests = null;

        /// <summary>最初の保存先。撮影・バッチ実行ではファイルを使わず、通常プレイのセーブを読みも書きもしない。</summary>
        internal static ISaveStore CreateStore(bool isolated) => isolated
            ? new MemorySaveStore()
            : new FileSaveStore(Path.Combine(Application.persistentDataPath, SaveFileName), SaveCodec.MaxFileBytes);

        public void Configure(
            CoopSettings tuning, Camera camera, PanelRenderer renderer,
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
                throw new InvalidOperationException("TWO KEYS のシーン参照が不足しています。");
            }

            settings.Validate();
        }

        internal void ReinitializeForCaptureOrTests(ISaveStore store)
        {
            Manual = true;
            _keyboards?.Clear();
            CloseUdp();
            _flow = new CoopFlow(settings.Rules, settings.Flow, store, EvidenceCapture.Seed);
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
            DrawRoom(builder, _flow.View, _flow.SelectedDial);
            builder.Apply(ref _mesh, meshFilter, meshRenderer, Application.isPlaying);
            _hud?.Show(_flow);
            if (_hud != null && _drawnMenu != _flow.MenuVersion)
            {
                _pressed = null;
                _drawnMenu = _flow.MenuVersion;
                if (_flow.Screen == FlowScreen.RemakeConfirm) { _confirmDrawnAt = InputState.currentTime; }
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
            if (value && _flow?.Screen == FlowScreen.RemakeConfirm)
            {
                // 選択を戻した表示を描き直すまで、方向もクリックも選び直しと認めない。
                _drawnMenu = -1;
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
            _flow = new CoopFlow(settings.Rules, settings.Flow, FirstStore);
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
            _hud = new CoopHud(root, (menuVersion, item) =>
            {
                if (AcceptInput)
                {
                    // 確認は離した時に成立するが、受付の判定には押した時刻を渡す。
                    var now = InputState.currentTime;
                    _flow.MenuClick(now, menuVersion, item,
                        _flow.Screen == FlowScreen.RemakeConfirm ? _pressedAt : now);
                }
            }, ConnectAnswer);
            Render();
        }

        private void OnEnable()
        {
            if (Application.isPlaying)
            {
                if (_flow?.Screen == FlowScreen.RemakeConfirm) { _drawnMenu = -1; }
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
            _keyboards?.Clear();
            _pendingDowns = 0;
            _pressed = null;
            // 無効の間の解放・取消・方向は届かないので、押しているキーを忘れ、確認ならフォーカスを失った時と同じに扱う。
            if (_flow?.Screen == FlowScreen.RemakeConfirm) { _flow.FocusLost(); }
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
            if (_mouseFrame != Time.frameCount) { _pendingDowns = 0; }
            _mouseDownAt = _pendingDowns == 0 ? time : Math.Min(_mouseDownAt, time);
            _pendingDowns++;
            _mouseFrame = Time.frameCount;
        }

        private void ConnectAnswer(Button button, Action answer)
        {
            var version = _flow.MenuVersion;
            button.RegisterCallback<PointerDownEvent>(e =>
            {
                _pressed = null;
                if (e.button != 0 || !button.worldBound.Contains(e.position) || !AcceptInput || version != _flow.MenuVersion || _flow.Screen != FlowScreen.RemakeConfirm) { return; }
                // Input System を通らない UI 直接操作でも、押した時点で記録する。
                _pressedAt = _pendingDowns == 0 ? InputState.currentTime : _mouseDownAt;
                if (_pendingDowns > 0) { _pendingDowns--; }
                if (CanPress(_pressedAt)) { _pressed = button; }
            }, TrickleDown.TrickleDown);
            button.RegisterCallback<PointerCancelEvent>(_ => _pressed = null, TrickleDown.TrickleDown);
            button.RegisterCallback<PointerCaptureOutEvent>(_ => _pressed = null);
            button.clickable.clickedWithEventInfo += e =>
            {
                var valid = _pressed == button && e is PointerUpEvent && AcceptInput &&
                    version == _flow.MenuVersion && CanPress(_pressedAt);
                _pressed = null;
                if (valid) { answer(); }
            };
        }

        private bool CanPress(double time) =>
            _flow.Screen != FlowScreen.RemakeConfirm || (_drawnMenu == _flow.MenuVersion && time >= _confirmDrawnAt);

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
            _keyboards.Read(keyboard.leftArrowKey, FlowKey.Left, 4, inputEvent);
            _keyboards.Read(keyboard.aKey, FlowKey.Left, 5, inputEvent);
            _keyboards.Read(keyboard.rightArrowKey, FlowKey.Right, 6, inputEvent);
            _keyboards.Read(keyboard.dKey, FlowKey.Right, 7, inputEvent);
            _keyboards.Read(keyboard.enterKey, FlowKey.Confirm, 8, inputEvent);
            _keyboards.Read(keyboard.numpadEnterKey, FlowKey.Confirm, 9, inputEvent);
            _keyboards.Read(keyboard.escapeKey, FlowKey.Back, 10, inputEvent);
            _keyboards.Read(keyboard.digit1Key, FlowKey.Button1, 11, inputEvent);
            _keyboards.Read(keyboard.digit2Key, FlowKey.Button2, 12, inputEvent);
            _keyboards.Read(keyboard.digit3Key, FlowKey.Button3, 13, inputEvent);
            _keyboards.Read(keyboard.digit4Key, FlowKey.Button4, 14, inputEvent);
        }

        /// <summary>
        /// 端末の最終更新より古い押下は、押し直しか前の状態の再通知かを区別できない。確認では、Escを当て、
        /// 方向は選択が曖昧になった印だけを残し、決定は取消になる時だけ効かせる（<c>LateConfirm</c>）。
        /// </summary>
        private bool AcceptKey(FlowKey key, double time, PressTiming timing)
        {
            if (!CanPress(time)) { return false; }
            if (timing == PressTiming.Current) { return true; }
            if (_flow.Screen == FlowScreen.RemakeConfirm)
            {
                if (key is FlowKey.Up or FlowKey.Down or FlowKey.Left or FlowKey.Right) { _flow.UncertainDirection(time); }
                else if (key == FlowKey.Confirm) { _flow.LateConfirm(time); }

                return key == FlowKey.Back;
            }

            // 遅れて届いた保持の通知を短押しにすると、ダイヤルやボタンの操作を何度も送れてしまう。
            return _flow.Screen != FlowScreen.Play || key == FlowKey.Back;
        }

        private void DeviceChanged(InputDevice device, InputDeviceChange change) =>
            _keyboards.DeviceChanged(device, change, InputState.currentTime);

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
                _flow.Advance(InputState.currentTime);
                PumpUdp();
            }

            Render(Time.unscaledDeltaTime);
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
                    if (_remote != null && !_remote.Equals(sender) &&
                        (_flow.Mode != MatchMode.Host || _flow.Session.GuestConnected))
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
            catch (SocketException error) when (error.SocketErrorCode == SocketError.ConnectionReset)
            {
                // Windows では相手の UDP ポートが閉じると ICMP が通知される。次の送信を続ける。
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
            DrawRoom(builder, new CoopSession(settings.Rules, 1).ViewFor(Role.Librarian), 0);
            builder.Apply(ref _mesh, meshFilter, meshRenderer, false);
        }

        private static void DrawRoom(MeshBuilder builder, RoleView view, int selectedDial)
        {
            builder.Quad(-80, -45, 160, 90, new Color(0.10f, 0.09f, 0.14f));
            // 扉3つ
            for (var i = 0; i < 3; i++)
            {
                var x = -45 + (i * 35);
                var open = view.DoorsOpen[i];
                builder.Quad(x, 18, 22, 24, open
                    ? new Color(0.25f, 0.55f, 0.35f)
                    : new Color(0.45f, 0.32f, 0.20f));
                builder.Quad(x + 9, 18, 1.2f, 24, new Color(0.15f, 0.10f, 0.06f));
            }

            if (view.Puzzle == 0)
            {
                for (var i = 0; i < 4; i++)
                {
                    var done = i < view.SymbolProgress;
                    builder.Quad(
                        -42 + (i * 24), -18, 18, 18,
                        done ? new Color(0.35f, 0.75f, 0.45f) : new Color(0.30f, 0.32f, 0.45f));
                }
            }
            else if (view.Puzzle == 1)
            {
                for (var i = 0; i < 3; i++)
                {
                    var selected = i == selectedDial;
                    builder.Quad(
                        -36 + (i * 28), -16, 20, 20,
                        selected ? new Color(0.85f, 0.70f, 0.30f) : new Color(0.32f, 0.34f, 0.42f));
                    builder.Quad(
                        -36 + (i * 28) + 2, -16 + (view.DialCurrent[i] * 1.8f), 16, 2.4f,
                        new Color(0.95f, 0.95f, 0.95f));
                }

                builder.Quad(-52, -34, 16, 10,
                    view.MyConfirm ? new Color(0.35f, 0.75f, 0.45f) : new Color(0.3f, 0.3f, 0.3f));
                builder.Quad(36, -34, 16, 10,
                    view.PartnerConfirm ? new Color(0.35f, 0.75f, 0.45f) : new Color(0.3f, 0.3f, 0.3f));
            }
            else if (view.Puzzle == 2)
            {
                for (var i = 0; i < 4; i++)
                {
                    var done = i < view.MySwitchProgress;
                    builder.Quad(
                        -42 + (i * 24), -18, 18, 18,
                        done ? new Color(0.35f, 0.75f, 0.45f) : new Color(0.45f, 0.32f, 0.30f));
                }
            }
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
                FlowEvent.Door => 1.4f,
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
                    mesh = new Mesh { name = "RollbackCoop" };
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
