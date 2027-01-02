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
    /// Flow を時計と入力で進め、編集グリッド・地形・機械を描く。
    /// 座標は x 右・y 上（メートル）で Core と一致する。
    /// </summary>
    [ExecuteAlways]
    public sealed class ContraptionGame : MonoBehaviour
    {
        internal const string FontFamily = "BIZ UDPGothic";
        internal const string SaveFile = "contraption-save.txt";

        private static ISaveStore _storeOverride;

        [SerializeField] private ContraptionSettings settings;
        [SerializeField] private Camera view;
        [SerializeField] private PanelRenderer panel;
        [SerializeField] private AudioSource audioSource;
        [SerializeField] private MeshFilter meshFilter;
        [SerializeField] private MeshRenderer meshRenderer;

        private const int KeyboardBindings = 21;
        private KeyboardHolds<FlowKey> _keyboards;
        private ContraptionFlow _flow;
        private ContraptionHud _hud;
        private FontAsset _font;
        private bool _focused = true;
        private int _drawnScreen = -1;
        private double _confirmDrawnAt;
        private int _ignoreUntilFrame;
        private Mesh _mesh;
        private AudioClip _tone;
        private bool _audioChanged;
        private bool _previewShown;

        internal ContraptionFlow Flow => _flow;

        internal ContraptionHud Hud => _hud;

        internal ContraptionSettings Settings => settings;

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

        private bool _manual;
        internal bool Manual
        {
            get => _manual;
            set
            {
                _manual = value;
                SyncMouseEvents();
            }
        }

        // 押下と移動が onEvent より前に統合されると、確認先が別の項目になる。
        // 設定は全端末共通。最後の確認が終了した時だけ、自分で変えた値を戻す。
        private static int _confirmations;
        private static InputSettings _changedSettings;
        private bool _trackingPress;

        private void SyncMouseEvents()
        {
            var needed = Application.isPlaying && isActiveAndEnabled && _focused &&
                !Manual && !EvidenceCapture.IsRunning && _flow?.Screen == FlowScreen.Confirm;
            if (needed == _trackingPress) { return; }
            if (!needed)
            {
                ReleaseMouseEvents();
                return;
            }

            _trackingPress = true;
            if (++_confirmations == 1 && !InputSystem.settings.disableRedundantEventsMerging)
            {
                _changedSettings = InputSystem.settings;
                _changedSettings.disableRedundantEventsMerging = true;
            }
        }

        private void ReleaseMouseEvents()
        {
            if (!_trackingPress) { return; }
            _trackingPress = false;
            if (--_confirmations != 0) { return; }

            var settings = _changedSettings;
            _changedSettings = null;
            if (settings != null && settings.disableRedundantEventsMerging)
            {
                settings.disableRedundantEventsMerging = false;
            }
        }

        public void Configure(
            ContraptionSettings tuning, Camera camera, PanelRenderer renderer,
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
                throw new InvalidOperationException("CONTRAPTION のシーン参照が不足しています。");
            }

            settings.Validate();
        }

        internal void ReinitializeForCaptureOrTests(ISaveStore store)
        {
            Manual = true;
            _keyboards?.Clear();
            _drawnScreen = -1;
            Store = store;
            _flow = new ContraptionFlow(settings.Rules, settings.Flow, store);
            _flow.Start(0);
            Render();
        }

        /// <summary>画面座標から編集セルへ。編集画面のカメラ配置と対応する。</summary>
        internal bool CellAt(Vector2 screen, out int cellX, out int cellY)
        {
            var world = view.ScreenToWorldPoint(new Vector3(screen.x, screen.y, 10f));
            cellX = Mathf.FloorToInt(world.x - 2f);
            cellY = Mathf.FloorToInt(world.y - 1f);
            return cellX >= 0 && cellY >= 0 &&
                cellX < Machine.Width && cellY < Machine.Height;
        }

        /// <summary>編集セルの中心の画面座標。<see cref="CellAt"/> の逆（テスト用）。</summary>
        internal Vector2 ScreenOfCell(int cellX, int cellY)
        {
            var screen = view.WorldToScreenPoint(new Vector3(2.5f + cellX, 1.5f + cellY, 0f));
            return new Vector2(screen.x, screen.y);
        }

        internal void Render()
        {
            if (_flow == null)
            {
                return;
            }

            SyncMouseEvents();
            foreach (var flowEvent in _flow.TakeEvents())
            {
                PlayEvent(flowEvent);
            }

            var builder = new MeshBuilder();
            DrawTerrain(builder, _flow.Challenge);
            if (_flow.Screen == FlowScreen.Run && _flow.Simulation != null)
            {
                DrawSimulation(builder, _flow.Simulation);
                var core = _flow.Simulation.CoreParticle();
                var focusX = core != null ? core.X / 4096f : 10f;
                var focusY = core != null ? core.Y / 4096f : 4f;
                view.transform.position = new Vector3(
                    Mathf.Clamp(focusX, 10f, 42f), Mathf.Clamp(focusY + 2f, 5f, 12f), -10f);
                view.orthographicSize = 8f;
            }
            else
            {
                DrawEditGrid(builder, _flow.Machine);
                view.transform.position = new Vector3(10f, 6f, -10f);
                view.orthographicSize = 8f;
            }

            builder.Apply(ref _mesh, meshFilter, meshRenderer, Application.isPlaying);
            _hud?.Show(_flow);
            if (_hud != null && _drawnScreen != _flow.ScreenVersion)
            {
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
            if (value)
            {
                // 復帰後に「やめる」を描き直すまでの操作は、選び直しとして受け付けない。
                _drawnScreen = -1;
            }

            _focused = value;
            SyncMouseEvents();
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
            BuildAudio();

            Store = FirstStore = SaveIsolation.Choose(_storeOverride, CreateStore);
            _flow = new ContraptionFlow(settings.Rules, settings.Flow, Store);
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

            _hud = new ContraptionHud(root);
            Render();
        }

        private void OnEnable()
        {
            if (Application.isPlaying)
            {
                if (_flow?.Screen == FlowScreen.Confirm) { _drawnScreen = -1; }
                SyncMouseEvents();
                InputSystem.onDeviceChange += DeviceChanged;
                InputSystem.onEvent += ReadInputEvent;
                AudioSettings.OnAudioConfigurationChanged += OnAudioConfigurationChanged;
            }
        }

        private void OnDisable()
        {
            ReleaseMouseEvents();
            InputSystem.onEvent -= ReadInputEvent;
            InputSystem.onDeviceChange -= DeviceChanged;
            _keyboards?.Clear();
            // 無効の間の解放・取消・方向は届かないので、押しているキーを忘れ、確認ならフォーカスを失った時と同じに扱う。
            if (_flow?.Screen == FlowScreen.Confirm) { _flow.FocusLost(); }
            else { _flow?.ResetInput(); }

            AudioSettings.OnAudioConfigurationChanged -= OnAudioConfigurationChanged;
        }

        private bool AcceptInput =>
            isActiveAndEnabled && Application.isPlaying && !Manual && !EvidenceCapture.IsRunning && _focused &&
            Time.frameCount > _ignoreUntilFrame && _flow != null;

        private bool CanPress(double time) =>
            _flow.Screen != FlowScreen.Confirm || (_drawnScreen == _flow.ScreenVersion && time >= _confirmDrawnAt);

        private void ReadInputEvent(InputEventPtr inputEvent, InputDevice device)
        {
            if (!AcceptInput)
            {
                return;
            }

            if (device is Keyboard keyboard)
            {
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
                _keyboards.Read(keyboard.rKey, FlowKey.ToggleRun, 11, inputEvent);
                _keyboards.Read(keyboard.tabKey, FlowKey.NextChallenge, 12, inputEvent);
                _keyboards.Read(keyboard.digit1Key, FlowKey.Digit1, 13, inputEvent);
                _keyboards.Read(keyboard.digit2Key, FlowKey.Digit2, 14, inputEvent);
                _keyboards.Read(keyboard.digit3Key, FlowKey.Digit3, 15, inputEvent);
                _keyboards.Read(keyboard.digit4Key, FlowKey.Digit4, 16, inputEvent);
                _keyboards.Read(keyboard.digit5Key, FlowKey.Digit5, 17, inputEvent);
                _keyboards.Read(keyboard.digit6Key, FlowKey.Digit6, 18, inputEvent);
                _keyboards.Read(keyboard.digit7Key, FlowKey.Digit7, 19, inputEvent);
                _keyboards.Read(keyboard.digit8Key, FlowKey.Digit8, 20, inputEvent);
            }
            else if (device is Mouse mouse)
            {
                if (mouse.leftButton.ReadValueFromEvent(inputEvent, out var menuPress) &&
                    menuPress >= 0.5f && !mouse.leftButton.isPressed &&
                    _flow.Screen is not (FlowScreen.Edit or FlowScreen.Run))
                {
                    // 別の所有者が統合を再開した場合、押下位置を保証できない。
                    if (_flow.Screen == FlowScreen.Confirm && !InputSystem.settings.disableRedundantEventsMerging)
                    {
                        return;
                    }

                    var item = _hud?.MenuItemAt(PointerOf(mouse, inputEvent)) ?? -1;
                    if (item >= 0 && CanPress(inputEvent.time))
                    {
                        _flow.MenuClick(inputEvent.time, item);
                    }
                }

                if (mouse.leftButton.ReadValueFromEvent(inputEvent, out var left) && left >= 0.5f &&
                    !mouse.leftButton.isPressed && _flow.Screen == FlowScreen.Edit)
                {
                    // パレットの上ならセルより先に部品の選択として送る（パレットの下に置かない）。
                    var position = PointerOf(mouse, inputEvent);
                    var part = _hud?.PartAt(position) ?? Part.Empty;
                    if (part != Part.Empty)
                    {
                        _flow.PartClick(inputEvent.time, part);
                    }
                    else if (CellAt(position, out var cellX, out var cellY))
                    {
                        _flow.CellClick(inputEvent.time, cellX, cellY, false);
                    }
                }

                if (mouse.rightButton.ReadValueFromEvent(inputEvent, out var right) && right >= 0.5f &&
                    !mouse.rightButton.isPressed && _flow.Screen == FlowScreen.Edit &&
                    CellAt(PointerOf(mouse, inputEvent), out var eraseX, out var eraseY))
                {
                    _flow.CellClick(inputEvent.time, eraseX, eraseY, true);
                }

                if (mouse.scroll.ReadValueFromEvent(inputEvent, out var scroll) && scroll.y != 0)
                {
                    _flow.Wheel(inputEvent.time, scroll.y > 0 ? -1 : 1);
                }
            }
        }

        /// <summary>押下の出来事に位置があればそれを、なければ今の位置を使う。</summary>
        private static Vector2 PointerOf(Mouse mouse, InputEventPtr inputEvent) =>
            mouse.position.ReadValueFromEvent(inputEvent, out var position)
                ? position
                : mouse.position.ReadValue();

        /// <summary>
        /// 端末の最終更新より古い押下は、押し直しか前の状態の再通知かを区別できない。確認では、Escを当て、
        /// 方向は選択が曖昧になった印だけを残し、決定は取消になる時だけ効かせる（<c>LateConfirm</c>）。
        /// </summary>
        private bool AcceptKey(FlowKey key, double time, PressTiming timing)
        {
            if (!CanPress(time)) { return false; }
            if (timing == PressTiming.Current) { return true; }
            if (_flow.Screen == FlowScreen.Confirm)
            {
                if (key is FlowKey.Up or FlowKey.Down) { _flow.UncertainDirection(time); }
                else if (key == FlowKey.Confirm) { _flow.LateConfirm(time); }

                return key == FlowKey.Back;
            }

            // 遅れて届いた保持の通知を短押しにすると、編集・実行の切り替えや課題の変更を何度も繰り返せてしまう。
            return _flow.Screen is not (FlowScreen.Edit or FlowScreen.Run) || key == FlowKey.Back;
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
                _audioChanged = false;
                BuildAudio();
            }

            if (AcceptInput)
            {
                try { _flow.Advance(InputState.currentTime); }
                finally { SyncMouseEvents(); }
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
            DrawTerrain(builder, 0);
            var machine = new Machine();
            machine.Place(4, 2, Part.Core);
            DrawEditGrid(builder, machine);
            builder.Apply(ref _mesh, meshFilter, meshRenderer, false);
        }

        private static void DrawTerrain(MeshBuilder builder, int challenge)
        {
            // 坂が階段に見えないよう、0.25m 刻みの柱で描く。カメラがコアを追うので、
            // 進んでいることが分かるよう 1m ごとに濃淡を変え、5m ごとに杭を立てる。
            const float column = 0.25f;
            for (var i = 0; i < 240; i++)
            {
                var x = -8f + (i * column);
                var height = Challenges.GroundHeight(challenge, (int)(x * 4096)) / 4096f;
                var meter = Mathf.FloorToInt(x);
                var color = (meter & 1) == 0 ? new Color(0.35f, 0.5f, 0.3f) : new Color(0.31f, 0.45f, 0.27f);
                builder.Quad(x, height - 10f, column, 10f, color);
                if (i % 4 == 0 && meter % 5 == 0)
                {
                    builder.Quad(x - 0.05f, height, 0.1f, 0.6f, new Color(0.95f, 0.95f, 0.85f, 0.8f));
                }
            }

            var goalX = Challenges.GoalX(challenge) / 4096f;
            var goalY = Challenges.GroundHeight(challenge, Challenges.GoalX(challenge)) / 4096f;
            builder.Quad(goalX, goalY, 0.15f, 3f, Color.white);
            builder.Quad(goalX + 0.15f, goalY + 2.2f, 1.2f, 0.8f, new Color(0.9f, 0.3f, 0.25f));
        }

        private static void DrawEditGrid(MeshBuilder builder, Machine machine)
        {
            for (var y = 0; y < Machine.Height; y++)
            {
                for (var x = 0; x < Machine.Width; x++)
                {
                    builder.Quad(
                        2 + x + 0.04f, 1 + y + 0.04f, 0.92f, 0.92f,
                        new Color(1f, 1f, 1f, 0.08f));
                    var part = machine.At(x, y);
                    if (part != Part.Empty)
                    {
                        DrawPart(builder, part, 2 + x + 0.5f, 1 + y + 0.5f);
                    }
                }
            }

            foreach (var (a, b) in machine.Edges())
            {
                builder.Line(
                    new Vector2(2 + a.X + 0.5f, 1 + a.Y + 0.5f),
                    new Vector2(2 + b.X + 0.5f, 1 + b.Y + 0.5f),
                    0.08f, new Color(1f, 1f, 1f, 0.5f));
            }
        }

        private static void DrawSimulation(MeshBuilder builder, Simulation simulation)
        {
            foreach (var (a, b, _, spring) in simulation.Constraints)
            {
                var pa = simulation.Particles[a];
                var pb = simulation.Particles[b];
                builder.Line(
                    new Vector2(pa.X / 4096f, pa.Y / 4096f),
                    new Vector2(pb.X / 4096f, pb.Y / 4096f),
                    0.08f, spring ? new Color(0.4f, 0.9f, 0.5f) : new Color(1f, 1f, 1f, 0.5f));
            }

            foreach (var particle in simulation.Particles)
            {
                DrawPart(builder, particle.Part, particle.X / 4096f, particle.Y / 4096f);
            }
        }

        private static void DrawPart(MeshBuilder builder, Part part, float x, float y)
        {
            var color = part switch
            {
                Part.Core => new Color(0.95f, 0.78f, 0.3f),
                Part.Wood => new Color(0.65f, 0.45f, 0.25f),
                Part.Iron => new Color(0.55f, 0.58f, 0.65f),
                Part.Wheel => new Color(0.15f, 0.15f, 0.18f),
                Part.Spring => new Color(0.4f, 0.9f, 0.5f),
                Part.Balloon => new Color(0.9f, 0.4f, 0.55f),
                Part.Weight => new Color(0.3f, 0.3f, 0.45f),
                Part.Propeller => new Color(0.4f, 0.7f, 0.95f),
                _ => Color.white,
            };
            builder.Quad(x - 0.42f, y - 0.42f, 0.84f, 0.84f, color);
            if (part == Part.Wheel)
            {
                builder.Quad(x - 0.12f, y - 0.12f, 0.24f, 0.24f, Color.white);
            }
        }

        /// <summary>
        /// 実行時に作る音（操作音の元の音）を作る。音声の構成が変わると前に作った AudioClip は鳴らなくなるので、
        /// 構成の変更の通知の後にも作り直す（093）。消音中も作り、鳴らすときに消音を見る。
        /// </summary>
        private void BuildAudio()
        {
            if (audioSource != null)
            {
                audioSource.Stop();
            }

            if (_tone != null)
            {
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
            AudioRebuilds++;
        }

        /// <summary>音声の構成が変わった通知（Unity が呼ぶのと同じ口）。次の Update で作り直す。</summary>
        internal void OnAudioConfigurationChanged(bool deviceWasChanged) => _audioChanged = true;

        /// <summary>音を作った回数（テスト用）。</summary>
        internal int AudioRebuilds { get; private set; }

        internal AudioClip Tone => _tone;

        private void PlayEvent(FlowEvent flowEvent)
        {
            if (audioSource == null || _tone == null || AudioPolicy.ShouldMute)
            {
                return;
            }

            audioSource.volume = settings.Volume;
            audioSource.pitch = flowEvent switch
            {
                FlowEvent.Goal => 1.6f,
                FlowEvent.MenuConfirm => 1.2f,
                FlowEvent.MenuBack => 0.7f,
                FlowEvent.Placed => 1.4f,
                FlowEvent.Erased => 0.8f,
                FlowEvent.RunStarted => 1.1f,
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

        /// <summary>
        /// 色付き四角を積む小さなメッシュ生成器。色は頂点カラーで渡し、
        /// シーン生成が用意した Sprites/Default のマテリアルで描く。
        /// </summary>
        private sealed class MeshBuilder
        {
            private static readonly int _rendererColor = Shader.PropertyToID("_RendererColor");
            private static readonly int _flip = Shader.PropertyToID("_Flip");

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

            public void Apply(ref Mesh mesh, MeshFilter filter, MeshRenderer renderer, bool playing)
            {
                if (mesh == null)
                {
                    mesh = new Mesh { name = "Contraption" };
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

                // SpriteRenderer が渡す値は MeshRenderer には渡らないので自分で渡す（030）。
                var block = new MaterialPropertyBlock();
                block.SetColor(_rendererColor, Color.white);
                block.SetVector(_flip, Vector4.one);
                renderer.SetPropertyBlock(block);
            }
        }
    }
}
