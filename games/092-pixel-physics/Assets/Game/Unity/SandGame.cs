using System;
using System.IO;
using Game.App;
using Game.Core;
using Game.Unity.Evidence;
using Games100.Input;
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
    /// Flow を時計と入力で進め、グリッドを Texture2D に描いて拡大表示する。
    /// 座標は x 右・y 上で Core と Unity が一致する（テクスチャの行も y 上）。
    /// エディタでは最初のシードの地形を Scene ビューに出す（テクスチャは保存しない）。
    /// </summary>
    [ExecuteAlways]
    public sealed class SandGame : MonoBehaviour
    {
        internal const string FontFamily = "BIZ UDPGothic";
        internal const string SaveFile = "sandlab-save.txt";

        private static ISaveStore _storeOverride;

        [SerializeField] private SandSettings settings;
        [SerializeField] private Camera view;
        [SerializeField] private PanelRenderer panel;
        [SerializeField] private AudioSource audioSource;
        [SerializeField] private SpriteRenderer board;

        private SandFlow _flow;
        private SandHud _hud;
        private Texture2D _texture;
        private Sprite _sprite;
        private Color32[] _pixels;
        private AudioClip _tone;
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
        private SandRun _shownRun;
        private SandWorld _titleWorld;
        private bool _previewShown;

        internal SandFlow Flow => _flow;

        internal SandHud Hud => _hud;

        internal SandSettings Settings => settings;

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

        /// <summary>撮影・テストが Tick を直接進めるとき、時計と人の入力を止める。</summary>
        internal bool Manual { get; set; }

        public void Configure(
            SandSettings tuning, Camera camera, PanelRenderer renderer,
            AudioSource sound, SpriteRenderer boardRenderer)
        {
            settings = tuning;
            view = camera;
            panel = renderer;
            audioSource = sound;
            board = boardRenderer;
        }

        public void ValidateConfiguration()
        {
            if (!settings || !view || !panel || !panel.panelSettings || !panel.visualTreeAsset ||
                !audioSource || !board)
            {
                throw new InvalidOperationException("SANDLAB のシーン参照が不足しています。");
            }

            settings.Validate();
        }

        internal void ReinitializeForCaptureOrTests(ISaveStore store, int seed)
        {
            Manual = true;
            _drawnScreen = -1;
            Store = store;
            _keyboards?.Clear();
            _flow = new SandFlow(settings.Rules, settings.Flow, store, seed);
            _flow.Start(0);
            _shownRun = null;
            Render();
        }

        /// <summary>画面座標をセル座標へ。範囲外は端に寄せる。</summary>
        internal (int X, int Y) CellAt(Vector2 screenPosition)
        {
            var world = view.ScreenToWorldPoint(new Vector3(screenPosition.x, screenPosition.y, 10));
            return (
                Mathf.Clamp(Mathf.FloorToInt(world.x), 0, SandWorld.Width - 1),
                Mathf.Clamp(Mathf.FloorToInt(world.y), 0, SandWorld.Height - 1));
        }

        internal void Render()
        {
            if (_flow == null)
            {
                return;
            }

            foreach (var flowEvent in _flow.TakeEvents())
            {
                Play(flowEvent);
            }

            var run = _flow.Run;
            if (run != null)
            {
                _shownRun = run;
                DrawWorld(run.World);
            }
            else
            {
                _shownRun = null;
                _titleWorld ??= TerrainGenerator.Generate(settings.Rules, settings.FirstSeed);
                DrawWorld(_titleWorld);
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
            if (value)
            {
                // 復帰後に「やめる」を描き直すまでの操作は、選び直しとして受け付けない。
                _drawnScreen = -1;
            }

            _focused = value;
            _ignoreUntilFrame = Time.frameCount + 1;
            if (!value)
            {
                _keyboards?.Clear();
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

            _keyboards = new(KeyboardBindings, AcceptKey,
                (time, key, down, slot, id) => _flow.Key(time, key, down, slot, id));
            ValidateConfiguration();
            EnsureTexture();
            Store = FirstStore = SaveIsolation.Choose(_storeOverride, CreateStore);
            _flow = new SandFlow(settings.Rules, settings.Flow, Store, settings.FirstSeed);
            _flow.Start(InputState.currentTime);
            if (!AudioPolicy.ShouldMute)
            {
                _tone = AudioClip.Create("Sandlab tone", 4800, 1, 48000, false);
                var samples = new float[4800];
                for (var i = 0; i < samples.Length; i++)
                {
                    samples[i] = Mathf.Sin(i * 2 * Mathf.PI * 660 / 48000) * (1f - (i / (float)samples.Length));
                }

                _tone.SetData(samples, 0);
            }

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
            _hud = new SandHud(root, (version, item) =>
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
            _keyboards?.Clear();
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
                _keyboards.Read(keyboard.upArrowKey, FlowKey.Up, 0, inputEvent);
                _keyboards.Read(keyboard.wKey, FlowKey.Up, 1, inputEvent);
                _keyboards.Read(keyboard.downArrowKey, FlowKey.Down, 2, inputEvent);
                _keyboards.Read(keyboard.sKey, FlowKey.Down, 3, inputEvent);
                _keyboards.Read(keyboard.enterKey, FlowKey.Confirm, 4, inputEvent);
                _keyboards.Read(keyboard.numpadEnterKey, FlowKey.Confirm, 5, inputEvent);
                _keyboards.Read(keyboard.escapeKey, FlowKey.Back, 6, inputEvent);
                _keyboards.Read(keyboard.digit1Key, FlowKey.Digit1, 7, inputEvent);
                _keyboards.Read(keyboard.digit2Key, FlowKey.Digit2, 8, inputEvent);
                _keyboards.Read(keyboard.digit3Key, FlowKey.Digit3, 9, inputEvent);
                _keyboards.Read(keyboard.digit4Key, FlowKey.Digit4, 10, inputEvent);
                _keyboards.Read(keyboard.digit5Key, FlowKey.Digit5, 11, inputEvent);
                _keyboards.Read(keyboard.qKey, FlowKey.BrushSmaller, 12, inputEvent);
                _keyboards.Read(keyboard.eKey, FlowKey.BrushLarger, 13, inputEvent);
                _keyboards.Read(keyboard.spaceKey, FlowKey.PauseToggle, 14, inputEvent);
                _keyboards.Read(keyboard.periodKey, FlowKey.StepOnce, 15, inputEvent);
                _keyboards.Read(keyboard.cKey, FlowKey.Reset, 16, inputEvent);
            }
            else if (device is Mouse mouse)
            {
                // 位置はこのイベントの値を読む（Mouse.current はイベントを当てる前の値）。
                var moved = mouse.position.ReadValueFromEvent(inputEvent, out var position);
                var (x, y) = CellAt(moved ? position : mouse.position.ReadValue());
                if (moved)
                {
                    _flow.BrushPointer(inputEvent.time, x, y, 0, false, isMove: true);
                }

                // 解放は画面に関係なく渡す（091 の教訓）。
                ReadMouseButton(mouse.leftButton, 0, x, y, inputEvent);
                ReadMouseButton(mouse.rightButton, 1, x, y, inputEvent);

                if (_flow.Screen == FlowScreen.Play &&
                    mouse.scroll.ReadValueFromEvent(inputEvent, out var scroll) && scroll.y != 0)
                {
                    _flow.Wheel(inputEvent.time, scroll.y > 0 ? -1 : 1);
                }
            }
        }

        private const int KeyboardBindings = 17;

        private KeyboardHolds<FlowKey> _keyboards;

        private void DeviceChanged(InputDevice device, InputDeviceChange change) =>
            _keyboards.DeviceChanged(device, change, InputState.currentTime);

        private bool AcceptKey(FlowKey key, double time, PressTiming timing)
        {
            if (!CanPress(time)) { return false; }
            if (timing == PressTiming.Current || _flow.Screen != FlowScreen.Confirm) { return true; }

            // 保持の再通知と区別できない方向で、直後の決定が誤承認にならないようにする。
            if (key is FlowKey.Up or FlowKey.Down) { _flow.UncertainDirection(time); }
            if (key == FlowKey.Confirm) { _flow.LateConfirm(time); }
            return key == FlowKey.Back;
        }

        private void ReadMouseButton(ButtonControl control, int button, int x, int y, InputEventPtr inputEvent)
        {
            if (control.ReadValueFromEvent(inputEvent, out var value) && (value >= 0.5f) != control.isPressed)
            {
                _flow.BrushPointer(inputEvent.time, x, y, button, value >= 0.5f);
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
            }

            Render();
        }

        private void ShowPreview()
        {
            if (_previewShown || !settings || !board)
            {
                return;
            }

            _previewShown = true;
            EnsureTexture();
            _titleWorld ??= TerrainGenerator.Generate(settings.Rules, settings.FirstSeed);
            DrawWorld(_titleWorld);
        }

        private void EnsureTexture()
        {
            if (_texture != null)
            {
                return;
            }

            _texture = new Texture2D(SandWorld.Width, SandWorld.Height, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
            };
            if (!Application.isPlaying)
            {
                _texture.hideFlags = HideFlags.DontSave;
            }

            _pixels = new Color32[SandWorld.CellCount];
            _sprite = Sprite.Create(
                _texture,
                new Rect(0, 0, SandWorld.Width, SandWorld.Height),
                new Vector2(0, 0),
                1);
            if (!Application.isPlaying)
            {
                _sprite.hideFlags = HideFlags.DontSave;
            }

            board.sprite = _sprite;
        }

        private void DrawWorld(SandWorld world)
        {
            EnsureTexture();
            for (var y = 0; y < SandWorld.Height; y++)
            {
                for (var x = 0; x < SandWorld.Width; x++)
                {
                    _pixels[x + (SandWorld.Width * y)] = MaterialColors.Of(world.At(x, y), x, y);
                }
            }

            _texture.SetPixels32(_pixels);
            _texture.Apply(false);
        }

        private void Play(FlowEvent flowEvent)
        {
            if (_tone == null || audioSource == null)
            {
                return;
            }

            audioSource.pitch = flowEvent switch
            {
                FlowEvent.MenuMove => 0.8f,
                FlowEvent.MenuConfirm => 1.2f,
                FlowEvent.MenuBack => 0.6f,
                FlowEvent.GoalAchieved => 1.8f,
                FlowEvent.SaveFailed => 0.4f,
                _ => 1f,
            };
            audioSource.volume = settings.Volume;
            audioSource.PlayOneShot(_tone);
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

            if (_sprite != null)
            {
                if (Application.isPlaying)
                {
                    Destroy(_sprite);
                }
                else
                {
                    DestroyImmediate(_sprite);
                }
            }

            if (_texture != null)
            {
                if (Application.isPlaying)
                {
                    Destroy(_texture);
                }
                else
                {
                    DestroyImmediate(_texture);
                }
            }
        }
    }
}
