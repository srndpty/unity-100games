using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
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

        [SerializeField] private RallySettings settings;
        [SerializeField] private Camera view;
        [SerializeField] private PanelRenderer panel;
        [SerializeField] private AudioSource audioSource;
        [SerializeField] private MeshFilter meshFilter;
        [SerializeField] private MeshRenderer meshRenderer;

        private RallyFlow _flow;
        private RallyHud _hud;
        private FontAsset _font;
        private bool _focused = true;
        private int _ignoreUntilFrame;
        private Mesh _mesh;
        private AudioClip _tone;
        private bool _previewShown;
        private UdpClient _udp;
        private IPEndPoint _remote;
        private MatchMode _udpMode = MatchMode.Virtual;

        internal RallyFlow Flow => _flow;

        internal RallyHud Hud => _hud;

        internal RallySettings Settings => settings;

        internal bool Manual { get; set; }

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
            CloseUdp();
            _flow = new RallyFlow(settings.Rules, settings.Flow, store);
            _flow.Start(0);
            Render();
        }

        internal void Render()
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
            DrawField(builder, _flow.Session.State);
            builder.Apply(ref _mesh, meshFilter, meshRenderer, Application.isPlaying);
            _hud?.Show(_flow);
        }

        public void OnApplicationFocus(bool value)
        {
            if (!Application.isPlaying || EvidenceCapture.IsRunning || Manual)
            {
                return;
            }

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
            if (!AudioPolicy.ShouldMute)
            {
                var samples = new float[2400];
                for (var i = 0; i < samples.Length; i++)
                {
                    samples[i] = Mathf.Sin(i * 2 * Mathf.PI * 880 / 48000f) *
                        (1f - (i / (float)samples.Length)) * 0.5f;
                }

                _tone = AudioClip.Create("Tone", samples.Length, 1, 48000, false);
                _tone.SetData(samples, 0);
            }

            var store = new FileSaveStore(
                Path.Combine(Application.persistentDataPath, "rollback-rally-save.txt"));
            _flow = new RallyFlow(settings.Rules, settings.Flow, store);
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

            _hud = new RallyHud(root, item =>
            {
                if (_flow != null && !Manual)
                {
                    _flow.MenuClick(InputState.currentTime, item);
                }
            });
            Render();
        }

        private void OnEnable()
        {
            if (Application.isPlaying)
            {
                InputSystem.onEvent += ReadInputEvent;
            }
        }

        private void OnDisable() => InputSystem.onEvent -= ReadInputEvent;

        private bool AcceptInput =>
            Application.isPlaying && !Manual && !EvidenceCapture.IsRunning && _focused &&
            Time.frameCount > _ignoreUntilFrame && _flow != null;

        private void ReadInputEvent(InputEventPtr inputEvent, InputDevice device)
        {
            if (!AcceptInput || device is not Keyboard keyboard)
            {
                return;
            }

            ReadKey(keyboard.upArrowKey, FlowKey.Up, 0, inputEvent);
            ReadKey(keyboard.wKey, FlowKey.Up, 1, inputEvent);
            ReadKey(keyboard.downArrowKey, FlowKey.Down, 2, inputEvent);
            ReadKey(keyboard.sKey, FlowKey.Down, 3, inputEvent);
            ReadKey(keyboard.enterKey, FlowKey.Confirm, 4, inputEvent);
            ReadKey(keyboard.numpadEnterKey, FlowKey.Confirm, 5, inputEvent);
            ReadKey(keyboard.escapeKey, FlowKey.Back, 6, inputEvent);
        }

        private void ReadKey(ButtonControl control, FlowKey key, int source, InputEventPtr inputEvent)
        {
            if (control.ReadValueFromEvent(inputEvent, out var value) && (value >= 0.5f) != control.isPressed)
            {
                _flow.Key(inputEvent.time, key, value >= 0.5f, source);
            }
        }

        private void Update()
        {
            if (!Application.isPlaying)
            {
                ShowPreview();
                return;
            }

            if (AcceptInput)
            {
                _flow.Advance(InputState.currentTime);
                PumpUdp();
            }

            Render();
        }

        private void PumpUdp()
        {
            if (_flow.Screen != FlowScreen.Play || _flow.Mode == MatchMode.Virtual)
            {
                if (_udp != null && _flow.Screen == FlowScreen.Title)
                {
                    CloseUdp();
                }

                return;
            }

            if (_udp == null || _udpMode != _flow.Mode)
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
                    _remote = sender;
                    _flow.ReceivePacket(data);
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
                Debug.LogWarning($"UDP エラー: {error.Message}");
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

                _udpMode = mode;
            }
            catch (Exception error) when (error is SocketException or FormatException)
            {
                Debug.LogWarning($"UDP を開けません: {error.Message}");
                _udp = null;
            }
        }

        private void CloseUdp()
        {
            _udp?.Dispose();
            _udp = null;
            _remote = null;
            _udpMode = MatchMode.Virtual;
        }

        private void ShowPreview()
        {
            if (_previewShown || !settings || !meshFilter)
            {
                return;
            }

            _previewShown = true;
            var builder = new MeshBuilder();
            DrawField(builder, new RollbackSession(settings.Rules, 1, 0).State);
            builder.Apply(ref _mesh, meshFilter, meshRenderer, false);
        }

        private static void DrawField(MeshBuilder builder, PongState state)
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
                (state.LeftY * scale) - (height / 2) - (paddleHeight / 2),
                1.6f, paddleHeight, new Color(0.4f, 0.85f, 1f));
            builder.Quad(
                width / 2 - (PongMatch.PaddleX * scale) - 0.8f,
                (state.RightY * scale) - (height / 2) - (paddleHeight / 2),
                1.6f, paddleHeight, new Color(1f, 0.6f, 0.4f));
            builder.Quad(
                (state.BallX * scale) - (width / 2) - 1f,
                (state.BallY * scale) - (height / 2) - 1f,
                2f, 2f, Color.white);
        }

        private void PlayEvent(FlowEvent flowEvent)
        {
            if (audioSource == null || _tone == null)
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
