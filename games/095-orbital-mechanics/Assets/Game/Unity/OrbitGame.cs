using System;
using System.Collections.Generic;
using System.IO;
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
    /// Flow を時計と入力で進め、惑星・機体・予測線を描く。
    /// 座標は惑星中心原点、x 右・y 上で Core と一致する。
    /// </summary>
    [ExecuteAlways]
    public sealed class OrbitGame : MonoBehaviour
    {
        internal const string FontFamily = "BIZ UDPGothic";
        internal const string SaveFile = "orbital-save.txt";

        private static ISaveStore _storeOverride;

        [SerializeField] private OrbitSettings settings;
        [SerializeField] private Camera view;
        [SerializeField] private PanelRenderer panel;
        [SerializeField] private AudioSource audioSource;
        [SerializeField] private MeshFilter meshFilter;
        [SerializeField] private MeshRenderer meshRenderer;

        private const int KeyboardBindings = 21;
        private KeyboardHolds<FlowKey> _keyboards;
        private OrbitFlow _flow;
        private OrbitHud _hud;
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
        private AudioClip _tone;
        private bool _audioChanged;

        internal AudioClip Tone => _tone;
        private bool _previewShown;

        internal OrbitFlow Flow => _flow;

        internal OrbitHud Hud => _hud;

        internal OrbitSettings Settings => settings;

        internal bool Manual { get; set; }

        public void Configure(
            OrbitSettings tuning, Camera camera, PanelRenderer renderer,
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
                throw new InvalidOperationException("ORBITAL のシーン参照が不足しています。");
            }

            settings.Validate();
        }

        internal ISaveStore Store { get; private set; }

        /// <summary>Awake が最初に使った保存先（隔離の確認用。後の差し替えでは変わらない）。</summary>
        internal ISaveStore FirstStore { get; private set; }

        /// <summary>シーンを読み込む前に、最初から使う保存先を決める。テストの後に null で戻す。</summary>
        internal static void SetStoreForTests(ISaveStore store) => _storeOverride = store;

        /// <summary>Domain Reload を切ったエディタでは静的な値が残る。中断したテストの差し替えを、次に遊ぶときへ持ち越さない。</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ClearStoreForTests() => _storeOverride = null;

        /// <summary>最初の保存先。撮影・バッチ実行（差し替えを忘れたテストも）ではファイルを使わず、遊ぶ人のセーブを読みも書きもしない（070・097）。</summary>
        internal static ISaveStore CreateStore(bool isolated) => isolated
            ? new MemorySaveStore()
            : new FileSaveStore(Path.Combine(Application.persistentDataPath, SaveFile), SaveCodec.MaxFileBytes);

        internal void ReinitializeForCaptureOrTests(ISaveStore store)
        {
            Manual = true;
            _keyboards?.Clear();
            Store = store;
            _flow = new OrbitFlow(settings.Rules, settings.Flow, store);
            _drawnMenu = -1;
            _mouseDownAt = null;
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
            DrawStars(builder);
            var radius = settings.Rules.PlanetRadius;
            DrawPlanet(builder, radius);
            var ship = _flow.Ship;
            var position = new Vector2(ship.X, ship.Y) / Spacecraft.Scale;
            var bounds = new Bounds(Vector3.zero, Vector3.one * (2 * radius));
            bounds.Encapsulate(position);
            var lap = _flow.Lap;
            if (lap != null)
            {
                for (var i = 0; i < 256; i++)
                {
                    bounds.Encapsulate(LapPoint(lap, i / 256.0));
                }
            }
            else if (_flow.ShowPrediction && _flow.Screen == FlowScreen.Flight && ship.Tick > 0 && !ship.Stopped)
            {
                var previous = position;
                foreach (var point in ship.Predict(60 * 90, 15))
                {
                    var next = new Vector2((float)point.X, (float)point.Y);
                    bounds.Encapsulate(next);
                    builder.Line(previous, next, 1f, new Color(0.5f, 0.85f, 1f, 0.8f));

                    previous = next;
                }
            }

            // 上部の計器と下部の操作案内の間に軌道を収める。脱出時は機体を追う。
            var size = Mathf.Max(bounds.extents.y / 0.7f, bounds.extents.x / (view.aspect * 0.92f));
            var center = lap == null && size > 550f ? position : (Vector2)bounds.center;
            view.orthographicSize = lap == null ? Mathf.Min(size, 550f) : size;
            view.transform.position = new Vector3(center.x, center.y + (view.orthographicSize * 0.12f), -10f);
            var scale = Mathf.Max(1f, view.orthographicSize / 160f);
            if (lap == null)
            {
                DrawShip(builder, ship, scale);
            }
            else
            {
                DrawLap(builder, lap, scale);
            }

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
            if (value)
            {
                // 復帰後に「やめる」を描き直すまでの操作は、選び直しとして受け付けない。
                _drawnMenu = -1;
            }

            if (!value) { _pressed = null; }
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
            Store = FirstStore = SaveIsolation.Choose(_storeOverride, CreateStore);
            _flow = new OrbitFlow(settings.Rules, settings.Flow, Store);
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

            _hud = new OrbitHud(root, (version, item) =>
            {
                var now = InputState.currentTime;
                if (AcceptInput && version == _flow.MenuVersion)
                {
                    // 確認は離した時に成立するが、受付の判定には押した時刻を渡す。
                    _flow.MenuClick(now, item, _flow.InConfirm ? _pressedAt : now);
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
            _keyboards?.Clear();
            _pressed = null;
            // 無効の間の解放・取消・方向は届かないので、押しているキーを忘れ、確認ならフォーカスを失った時と同じに扱う。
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

            var samples = new float[4800];
            for (var i = 0; i < samples.Length; i++)
            {
                samples[i] = Mathf.Sin(i * 2 * Mathf.PI * 660 / 48000f) *
                    (1f - (i / (float)samples.Length));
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
            _keyboards.Read(keyboard.leftArrowKey, FlowKey.Left, 4, inputEvent);
            _keyboards.Read(keyboard.aKey, FlowKey.Left, 5, inputEvent);
            _keyboards.Read(keyboard.rightArrowKey, FlowKey.Right, 6, inputEvent);
            _keyboards.Read(keyboard.dKey, FlowKey.Right, 7, inputEvent);
            _keyboards.Read(keyboard.enterKey, FlowKey.Confirm, 8, inputEvent);
            _keyboards.Read(keyboard.numpadEnterKey, FlowKey.Confirm, 9, inputEvent);
            _keyboards.Read(keyboard.escapeKey, FlowKey.Back, 10, inputEvent);
            _keyboards.Read(keyboard.leftShiftKey, FlowKey.ThrottleUp, 11, inputEvent);
            _keyboards.Read(keyboard.rightShiftKey, FlowKey.ThrottleUp, 12, inputEvent);
            _keyboards.Read(keyboard.leftCtrlKey, FlowKey.ThrottleDown, 13, inputEvent);
            _keyboards.Read(keyboard.rightCtrlKey, FlowKey.ThrottleDown, 14, inputEvent);
            _keyboards.Read(keyboard.spaceKey, FlowKey.ThrustToggle, 15, inputEvent);
            _keyboards.Read(keyboard.digit1Key, FlowKey.Warp1, 16, inputEvent);
            _keyboards.Read(keyboard.digit2Key, FlowKey.Warp2, 17, inputEvent);
            _keyboards.Read(keyboard.digit3Key, FlowKey.Warp3, 18, inputEvent);
            _keyboards.Read(keyboard.pKey, FlowKey.Prediction, 19, inputEvent);
            _keyboards.Read(keyboard.rKey, FlowKey.Retry, 20, inputEvent);
        }

        /// <summary>
        /// 端末の最終更新より古い押下は、押し直しか前の状態の再通知かを区別できない。確認では、Escを当て、
        /// 方向は選択が曖昧になった印だけを残し、決定は取消になる時だけ効かせる（<c>LateConfirm</c>）。
        /// </summary>
        private bool AcceptKey(FlowKey key, double time, PressTiming timing)
        {
            if (!CanPress(time)) { return false; }
            if (timing == PressTiming.Current) { return true; }
            if (_flow.InConfirm)
            {
                if (key is FlowKey.Up or FlowKey.Down or FlowKey.Left or FlowKey.Right) { _flow.UncertainDirection(time); }
                else if (key == FlowKey.Confirm) { _flow.LateConfirm(time); }

                return key == FlowKey.Back;
            }

            // 遅れて届いた保持の通知を短押しにすると、推力の切り替えややり直しを何度も繰り返せてしまう。
            return _flow.Screen != FlowScreen.Flight || key == FlowKey.Back;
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

            if (AcceptInput)
            {
                _flow.Advance(InputState.currentTime);
            }

            Render();
        }

        private void ShowPreview()
        {
            if (_previewShown || !settings || !meshFilter)
            {
                return;
            }

            _previewShown = true;
            var builder = new MeshBuilder();
            DrawStars(builder);
            DrawPlanet(builder, settings.Rules.PlanetRadius);
            DrawShip(builder, new Spacecraft(settings.Rules));
            builder.Apply(ref _mesh, meshFilter, meshRenderer, false);
        }

        private static void DrawStars(MeshBuilder builder)
        {
            var state = 123456789u;
            for (var i = 0; i < 220; i++)
            {
                state = (state * 1664525u) + 1013904223u;
                var x = ((state >> 9) / 4194304f - 1f) * 420f;
                state = (state * 1664525u) + 1013904223u;
                var y = ((state >> 9) / 4194304f - 1f) * 420f;
                if (x * x + y * y < 110f * 110f)
                {
                    continue;
                }

                builder.Quad(x, y, 1.2f, 1.2f, new Color(1f, 1f, 1f, 0.75f));
            }
        }

        private static void DrawPlanet(MeshBuilder builder, int radius)
        {
            const int segments = 72;
            for (var i = 0; i < segments; i++)
            {
                var a0 = i * 2 * Mathf.PI / segments;
                var a1 = (i + 1) * 2 * Mathf.PI / segments;
                var shade = 0.55f + (0.35f * Mathf.Cos(a0 - 0.8f));
                builder.Triangle(
                    Vector2.zero,
                    new Vector2(Mathf.Cos(a0), Mathf.Sin(a0)) * radius,
                    new Vector2(Mathf.Cos(a1), Mathf.Sin(a1)) * radius,
                    new Color(0.25f * shade + 0.1f, 0.5f * shade + 0.12f, 0.85f * shade + 0.1f));
            }

            // 発射台
            builder.Quad(-3f, radius, 6f, 1.2f, new Color(0.8f, 0.8f, 0.85f));
        }

        private static Vector2 LapPoint(VictoryLap lap, double phase)
        {
            var point = lap.Point(phase);
            return new Vector2((float)point.X, (float)point.Y);
        }

        private static void DrawLap(MeshBuilder builder, VictoryLap lap, float scale)
        {
            var position = LapPoint(lap, lap.Phase);
            var previous = position;
            var gold = new Color(1f, 0.72f, 0.19f);
            for (var i = 1; i <= 256; i++)
            {
                var phase = lap.Phase - (i / 256.0);
                var next = LapPoint(lap, phase);
                var trail = Mathf.Max(0, 1f - (i / 48f));
                var line = lap.Complete || phase >= 0 ? gold : new Color(0.35f, 0.6f, 0.85f);
                builder.Line(previous, next, scale * (0.8f + (2f * trail)), Color.Lerp(line, Color.white, trail));
                previous = next;
            }

            var direction = (LapPoint(lap, lap.Phase + 0.001) - LapPoint(lap, lap.Phase - 0.001)).normalized;
            DrawTriangleShip(builder, position, direction * (scale * 1.4f), false);
        }

        private static void DrawShip(MeshBuilder builder, Spacecraft ship, float scale = 1f)
        {
            var center = new Vector2(
                ship.X / (float)Spacecraft.Scale, ship.Y / (float)Spacecraft.Scale);
            var angle = ship.Heading / 65536f * 2 * Mathf.PI;
            var forward = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * scale;
            DrawTriangleShip(builder, center, forward, ship.Thrusting && !ship.Stopped);
        }

        private static void DrawTriangleShip(MeshBuilder builder, Vector2 center, Vector2 forward, bool thrusting)
        {
            var side = new Vector2(-forward.y, forward.x);
            builder.Triangle(
                center + (forward * 4f),
                center - (forward * 3f) + (side * 2.2f),
                center - (forward * 3f) - (side * 2.2f),
                new Color(0.95f, 0.9f, 0.85f));
            if (thrusting)
            {
                builder.Triangle(
                    center - (forward * 3f) + (side * 1.4f),
                    center - (forward * 9f),
                    center - (forward * 3f) - (side * 1.4f),
                    new Color(1f, 0.55f, 0.2f));
            }
        }

        private void PlayEvent(FlowEvent flowEvent)
        {
            if (AudioPolicy.ShouldMute || audioSource == null || _tone == null)
            {
                return;
            }

            audioSource.volume = settings.Volume * 0.1f;
            audioSource.pitch = flowEvent switch
            {
                FlowEvent.Goal => 1.6f,
                FlowEvent.Crash => 0.4f,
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

        /// <summary>色付き図形を積む小さなメッシュ生成器。</summary>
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

            public void Triangle(Vector2 a, Vector2 b, Vector2 c, Color color)
            {
                var start = _vertices.Count;
                _vertices.Add(a);
                _vertices.Add(b);
                _vertices.Add(c);
                for (var i = 0; i < 3; i++)
                {
                    _colors.Add(color);
                }

                _indices.AddRange(new[] { start, start + 1, start + 2 });
            }

            public void Line(Vector2 a, Vector2 b, float thickness, Color color)
            {
                var direction = (b - a).normalized;
                var normal = new Vector2(-direction.y, direction.x) * (thickness / 2f);
                var start = _vertices.Count;
                _vertices.Add(a - normal);
                _vertices.Add(a + normal);
                _vertices.Add(b + normal);
                _vertices.Add(b - normal);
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
                    mesh = new Mesh { name = "Orbital" };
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
