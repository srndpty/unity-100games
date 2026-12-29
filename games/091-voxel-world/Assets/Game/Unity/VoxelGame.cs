using System.Collections.Generic;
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
    /// Flow を時計と入力で進め、Core の整数の状態をそのまま描く。
    /// 編集で汚れたチャンクだけメッシュを作り直す。当たり判定は Core が正で、Unity の物理は使わない。
    /// エディタでは、タイトルと同じ世界（最初のシードの地形）を Scene ビューに出す（メッシュは保存しない。
    /// 可視面 1 万 6 千の焼き込みはファイルの上限を超えるため）。アトラスはシーン生成が PNG に焼いてマテリアルに付ける。
    /// </summary>
    [ExecuteAlways]
    public sealed class VoxelGame : MonoBehaviour
    {
        internal const string FontFamily = "BIZ UDPGothic";
        internal const string SaveFile = "chunkfield-save.txt";

        private static ISaveStore storeOverride;

        [SerializeField] private VoxelSettings settings;
        [SerializeField] private ChunkView[] chunks;
        [SerializeField] private Camera view;
        [SerializeField] private PanelRenderer panel;
        [SerializeField] private AudioSource audioSource;
        [SerializeField] private Material blockMaterial;
        [SerializeField] private LineRenderer targetBox;

        private VoxelFlow flow;
        private VoxelHud display;
        private AudioClip tone;
        private FontAsset font;
        private bool focused = true;
        private int _drawnScreen = -1;
        private double _confirmDrawnAt;
        private double _mouseDownAt;
        private int _pendingDowns;
        private int _mouseFrame;
        private Button _pressed;
        private double _pressedAt;
        private int ignoreUntilFrame;
        private VoxelRun shownRun;
        private VoxelWorld titleWorld;
        private bool titleShown;
        private bool previewShown;

        internal VoxelFlow Flow => flow;

        internal VoxelHud Hud => display;

        internal ISaveStore Store { get; private set; }

        /// <summary>Awake が最初に使った保存先（隔離の確認用。後の差し替えでは変わらない）。</summary>
        internal ISaveStore FirstStore { get; private set; }

        internal VoxelSettings Settings => settings;

        internal ChunkView[] Chunks => chunks;

        /// <summary>撮影・テストが Tick を直接進めるとき、時計と人の入力を止める。</summary>
        internal bool Manual { get; set; }

        /// <summary>撮影用のカメラ上書き（全景など）。null で通常の一人称。</summary>
        internal (Vector3 Position, Quaternion Rotation)? CameraOverride { get; set; }

        /// <summary>シーンを読み込む前に、最初から使う保存先を決める。テストの後に null で戻す。</summary>
        internal static void SetStoreForTests(ISaveStore store) => storeOverride = store;

        /// <summary>Domain Reload を切ったエディタでは静的な値が残る。中断したテストの差し替えを、次に遊ぶときへ持ち越さない。</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ClearStoreForTests() => storeOverride = null;

        /// <summary>最初の保存先。撮影・バッチ実行（差し替えを忘れたテストも）ではファイルを使わず、遊ぶ人のセーブを読みも書きもしない。</summary>
        internal static ISaveStore CreateStore(bool isolated) => isolated
            ? new MemorySaveStore()
            : new FileSaveStore(System.IO.Path.Combine(Application.persistentDataPath, SaveFile), SaveCodec.MaxFileBytes);

        public void Configure(VoxelSettings tuning, ChunkView[] views, Camera camera, PanelRenderer renderer,
            AudioSource sound, Material material, LineRenderer box)
        {
            settings = tuning;
            chunks = views;
            view = camera;
            panel = renderer;
            audioSource = sound;
            blockMaterial = material;
            targetBox = box;
        }

        /// <summary>シーンの参照を照合する（ビルド前検証と起動時）。</summary>
        public void ValidateConfiguration()
        {
            if (!settings || !view || !panel || !panel.panelSettings || !panel.visualTreeAsset || !audioSource ||
                !blockMaterial || !blockMaterial.mainTexture || !targetBox || chunks == null || chunks.Length != VoxelWorld.ChunkCount)
            {
                throw new System.InvalidOperationException("CHUNKFIELD のシーン参照が不足しています。");
            }

            settings.Validate();
            var seen = new HashSet<ChunkCoord>();
            foreach (var chunk in chunks)
            {
                if (!chunk || !seen.Add(chunk.Coord) || !VoxelWorld.ContainsChunk(chunk.Coord))
                {
                    throw new System.InvalidOperationException("チャンクの割り当てが不正です。");
                }
            }
        }

        private void Awake()
        {
            if (!Application.isPlaying)
            {
                ShowPreview();
                return;
            }

            ValidateConfiguration();
            Store = FirstStore = SaveIsolation.Choose(storeOverride, CreateStore);
            flow = new VoxelFlow(settings.Rules, settings.Flow, Store, settings.FirstSeed);
            flow.Start(InputState.currentTime);
            view.fieldOfView = settings.FieldOfView;
            if (!AudioPolicy.ShouldMute)
            {
                tone = AudioClip.Create("Chunkfield tone", 4800, 1, 48000, false);
                var samples = new float[tone.samples];
                for (var i = 0; i < samples.Length; i++)
                {
                    var fade = 1f - ((float)i / samples.Length);
                    samples[i] = 0.12f * Mathf.Sin(i * (2 * Mathf.PI * 520 / 48000)) * fade * fade;
                }

                tone.SetData(samples, 0);
            }

            font = FontAsset.CreateFontAsset(FontFamily, "Regular");
            if (!font)
            {
                Debug.LogWarning($"字体 {FontFamily} が見つからないため、既定の字体で表示します。");
            }

            panel.RegisterUIReloadCallback(OnHudReload);
            Render();
        }

        /// <summary>エディタ用：タイトルと同じ世界を描く（保存はしない）。</summary>
        private void ShowPreview()
        {
            if (previewShown || !settings || chunks == null)
            {
                return;
            }

            previewShown = true;
            var world = TitleWorld(settings);
            foreach (var chunk in chunks)
            {
                if (chunk)
                {
                    chunk.Rebuild(world);
                }
            }
        }

        /// <summary>撮影・テスト用：保存領域とシードを差し替えてタイトルから始める（実時間・人の入力は止める）。</summary>
        internal void ReinitializeForCaptureOrTests(ISaveStore store, int seed)
        {
            Manual = true;
            _drawnScreen = -1;
            Store = store;
            _keyboards.Clear();
            flow = new VoxelFlow(settings.Rules, settings.Flow, store, seed);
            flow.Start(0);
            shownRun = null;
            titleShown = false;
            Render();
        }

        private void OnHudReload(PanelRenderer renderer, VisualElement root, int version)
        {
            if (font)
            {
                root.style.unityFontDefinition = FontDefinition.FromSDFFont(font);
            }

            _pressed = null;
            display = new VoxelHud(root, ClickItem, ConnectAnswer);
            Render();
        }

        private void ClickItem(int version, int item)
        {
            if (!AcceptInput)
            {
                return;
            }

            flow.Click(InputState.currentTime, version, item);
        }

        private void OnEnable()
        {
            if (Application.isPlaying)
            {
                if (flow?.Screen == FlowScreen.Confirm)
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
            flow?.ResetInput();
            _pressed = null;
            _pendingDowns = 0;
        }

        private bool AcceptInput =>
            isActiveAndEnabled && Application.isPlaying && !Manual && !EvidenceCapture.IsRunning && focused &&
            Time.frameCount > ignoreUntilFrame && flow != null;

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
                if (e.button != 0 || !button.worldBound.Contains(e.position) || !AcceptInput || version != flow.ScreenVersion || flow.Screen != FlowScreen.Confirm) { return; }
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
                    version == flow.ScreenVersion && CanPress(_pressedAt);
                _pressed = null;
                if (valid) { flow.Click(InputState.currentTime, version, item, _pressedAt); }
            };
        }

        private bool CanPress(double time) =>
            flow.Screen != FlowScreen.Confirm || (_drawnScreen == flow.ScreenVersion && time >= _confirmDrawnAt);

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
                // 物理キーごとに source を分ける（W と ↑ を同時に離しても片方が残る）。
                ReadKey(keyboard.wKey, FlowKey.Up, 0, inputEvent);
                ReadKey(keyboard.upArrowKey, FlowKey.Up, 1, inputEvent);
                ReadKey(keyboard.sKey, FlowKey.Down, 2, inputEvent);
                ReadKey(keyboard.downArrowKey, FlowKey.Down, 3, inputEvent);
                ReadKey(keyboard.aKey, FlowKey.Left, 4, inputEvent);
                ReadKey(keyboard.leftArrowKey, FlowKey.Left, 5, inputEvent);
                ReadKey(keyboard.dKey, FlowKey.Right, 6, inputEvent);
                ReadKey(keyboard.rightArrowKey, FlowKey.Right, 7, inputEvent);
                ReadKey(keyboard.spaceKey, FlowKey.Jump, 8, inputEvent);
                ReadKey(keyboard.rKey, FlowKey.Respawn, 9, inputEvent);
                ReadKey(keyboard.enterKey, FlowKey.Confirm, 10, inputEvent);
                ReadKey(keyboard.numpadEnterKey, FlowKey.Confirm, 11, inputEvent);
                ReadKey(keyboard.escapeKey, FlowKey.Back, 12, inputEvent);
                ReadKey(keyboard.digit1Key, FlowKey.Digit1, 13, inputEvent);
                ReadKey(keyboard.digit2Key, FlowKey.Digit2, 14, inputEvent);
                ReadKey(keyboard.digit3Key, FlowKey.Digit3, 15, inputEvent);
                ReadKey(keyboard.digit4Key, FlowKey.Digit4, 16, inputEvent);
                ReadKey(keyboard.digit5Key, FlowKey.Digit5, 17, inputEvent);
                ReadKey(keyboard.digit6Key, FlowKey.Digit6, 18, inputEvent);
            }
            else if (device is Mouse mouse)
            {
                // ボタンの押下・解放は画面に関係なく渡す。一時停止の間に離したことが Flow に届かないと、
                // 再開した後の最初の押下を「押したまま」とみなして捨ててしまう。
                ReadKey(mouse.leftButton, FlowKey.Mine, 19, inputEvent);
                ReadKey(mouse.rightButton, FlowKey.Place, 20, inputEvent);
                if (flow.Screen == FlowScreen.Play)
                {
                    if (mouse.delta.ReadValueFromEvent(inputEvent, out var delta) && delta != Vector2.zero)
                    {
                        flow.Look(inputEvent.time, Mathf.RoundToInt(delta.x), Mathf.RoundToInt(delta.y));
                    }

                    if (mouse.scroll.ReadValueFromEvent(inputEvent, out var scroll) && scroll.y != 0)
                    {
                        // 奥へ回すと前（左）のブロック、手前へ回すと次（右）のブロック。
                        flow.Wheel(inputEvent.time, scroll.y > 0 ? -1 : 1);
                    }
                }
            }
        }

        private sealed class KeyboardHold
        {
            public KeyboardHold(long id) => Id = id;

            public long Id { get; }
            public readonly (FlowKey Key, double Time)?[] Down = new (FlowKey, double)?[VoxelFlow.MaxKeySources];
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
                    flow.Key(System.Math.Max(now, press.Time), press.Key, false, slot, owner.Id);
                }
            }
        }

        private void ReadKey(ButtonControl control, FlowKey key, int source, InputEventPtr inputEvent)
        {
            if (!control.ReadValueFromEvent(inputEvent, out var value)) { return; }
            if (control.device is Keyboard keyboard)
            {
                // 同一端末の再追加後には isPressed が実値とずれることがある。
                var down = value >= 0.5f;
                if (down == (control.ReadValue() >= 0.5f)) { return; }
                var time = inputEvent.time;
                var late = time < keyboard.lastUpdateTime;
                // 古い状態は端末に反映されない。解放で現在の保持を壊さず、
                // 確認では保持の再通知と区別できない押下を取消に限って通す。
                if (late && !down) { return; }
                if (late && flow.Screen == FlowScreen.Confirm && key != FlowKey.Back)
                {
                    if (key is FlowKey.Up or FlowKey.Left && CanPress(time)) { flow.UncertainDirection(time); }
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
                    flow.Key(time, key, true, source, owner.Id);
                    // 過去の状態通知は端末に反映されず、後続の解放も変化として届かない。
                    // 単発操作は発生時刻で届け、実際に押されていないキーを保持しない。
                    if (late)
                    {
                        flow.Key(time, key, false, source, owner.Id);
                        return;
                    }

                    owner.Down[source] = (key, time);
                }
                else if (_keyboards.TryGetValue(keyboard, out var held) &&
                    held.Down[source] is { } press && time >= press.Time)
                {
                    held.Down[source] = null;
                    flow.Key(time, key, false, source, held.Id);
                }

                return;
            }

            if ((value >= 0.5f) != control.isPressed)
            {
                if (value >= 0.5f && !CanPress(inputEvent.time)) { return; }
                flow.Key(inputEvent.time, key, value >= 0.5f, source);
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
                flow.Advance(InputState.currentTime);
            }

            Render();
        }

        public void OnApplicationFocus(bool value)
        {
            if (!Application.isPlaying || EvidenceCapture.IsRunning || Manual)
            {
                return;
            }

            if (focused == value) { return; }
            _pressed = null;
            if (value && flow?.Screen == FlowScreen.Confirm)
            {
                _confirmDrawnAt = System.Math.Max(_confirmDrawnAt, InputState.currentTime);
            }

            focused = value;
            ignoreUntilFrame = Time.frameCount + 1;
            if (!value)
            {
                _keyboards.Clear();
                flow?.FocusLost();
            }
            else
            {
                // フォーカスを取り戻すクリックでメニューが動かないよう、溜まったクリックを捨てる。
                flow?.DropPendingClicks();
            }

            LockPointer();
        }

        private void LockPointer()
        {
            var locked = flow != null && flow.Screen == FlowScreen.Play && focused && !Manual &&
                !Application.isBatchMode && !EvidenceCapture.IsRunning;
            Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible = !locked;
        }

        /// <summary>Core の状態を描く。撮影とテストは Tick を進めた後に直接呼ぶ。</summary>
        internal void Render()
        {
            if (flow == null)
            {
                return;
            }

            foreach (var flowEvent in flow.TakeEvents())
            {
                Play(flowEvent);
            }

            var run = flow.Run;
            if (run != shownRun || (run == null && !titleShown))
            {
                shownRun = run;
                titleShown = run == null;
                if (run != null)
                {
                    run.MarkAllChunksDirty();
                }
                else
                {
                    // タイトルは最初のシードの地形（シーン生成が焼いた見た目と同じ）。試合から戻っても同じに描き直す。
                    titleWorld ??= TitleWorld(settings);
                    foreach (var chunk in chunks)
                    {
                        chunk.Rebuild(titleWorld);
                    }
                }
            }

            if (run != null)
            {
                foreach (var coord in run.TakeDirtyChunks())
                {
                    ChunkAt(coord).Rebuild(run.World);
                }
            }

            UpdateCamera(run);
            UpdateTargetBox(run);
            display?.Show(flow);
            if (display != null && _drawnScreen != flow.ScreenVersion)
            {
                _pressed = null;
                _drawnScreen = flow.ScreenVersion;
                if (flow.Screen == FlowScreen.Confirm) { _confirmDrawnAt = InputState.currentTime; }
            }
            LockPointer();
        }

        /// <summary>タイトルとプレイ前の Scene ビューに見せる世界。シーン生成もこれを焼く。</summary>
        internal static VoxelWorld TitleWorld(VoxelSettings tuning) => TerrainGenerator.Generate(tuning.FirstSeed);

        private ChunkView ChunkAt(ChunkCoord coord)
        {
            foreach (var chunk in chunks)
            {
                if (chunk.Coord == coord)
                {
                    return chunk;
                }
            }

            throw new System.InvalidOperationException($"チャンク {coord} の描画がありません。");
        }

        private void UpdateCamera(VoxelRun run)
        {
            if (CameraOverride.HasValue)
            {
                view.transform.SetPositionAndRotation(CameraOverride.Value.Position, CameraOverride.Value.Rotation);
                return;
            }

            if (run == null)
            {
                // タイトルは世界の全景。
                view.transform.SetPositionAndRotation(
                    new Vector3(VoxelWorld.SizeX / 2f, 34f, -16f),
                    Quaternion.Euler(38f, 0f, 0f));
                return;
            }

            run.PlayerPosition(out var x, out var y, out var z);
            var unit = (float)VoxelConfig.UnitsPerBlock;
            var eye = new Vector3(x / unit, (y + PlayerBody.EyeHeight) / unit, z / unit);
            // Core は Unity と同じ左手系：Yaw 0 は +Z、増えると右（+X）を向く。Pitch は正で上。
            var yawDegrees = run.Yaw * 360f / 65536f;
            var pitchDegrees = run.Pitch * 360f / 65536f;
            view.transform.SetPositionAndRotation(eye, Quaternion.Euler(-pitchDegrees, yawDegrees, 0f));
        }

        private void UpdateTargetBox(VoxelRun run)
        {
            var show = run != null && flow.Screen == FlowScreen.Play && run.TryTarget(out var hit);
            targetBox.gameObject.SetActive(show);
            if (!show)
            {
                return;
            }

            run.TryTarget(out hit);
            const float pad = 0.002f;
            var min = new Vector3(hit.X - pad, hit.Y - pad, hit.Z - pad);
            var max = new Vector3(hit.X + 1 + pad, hit.Y + 1 + pad, hit.Z + 1 + pad);
            // 立方体の 12 辺を一筆書きで描く。
            var corners = new[]
            {
                new Vector3(min.x, min.y, min.z), new Vector3(max.x, min.y, min.z),
                new Vector3(max.x, min.y, max.z), new Vector3(min.x, min.y, max.z),
                new Vector3(min.x, max.y, min.z), new Vector3(max.x, max.y, min.z),
                new Vector3(max.x, max.y, max.z), new Vector3(min.x, max.y, max.z),
            };
            var path = new[] { 0, 1, 2, 3, 0, 4, 5, 1, 5, 6, 2, 6, 7, 3, 7, 4 };
            targetBox.positionCount = path.Length;
            for (var i = 0; i < path.Length; i++)
            {
                targetBox.SetPosition(i, corners[path[i]]);
            }
        }

        private void Play(FlowEvent flowEvent)
        {
            if (!tone)
            {
                return;
            }

            var pitch = flowEvent switch
            {
                FlowEvent.Mined => 0.8f,
                FlowEvent.Placed => 1.1f,
                FlowEvent.Refused => 0.5f,
                FlowEvent.GoalAchieved => 1.6f,
                FlowEvent.MenuMove => 1.3f,
                FlowEvent.MenuConfirm => 1.45f,
                FlowEvent.MenuBack => 0.9f,
                FlowEvent.Landed => 0.65f,
                FlowEvent.Respawned => 1.2f,
                FlowEvent.Saved => 1.5f,
                FlowEvent.SaveFailed => 0.45f,
                FlowEvent.Loaded => 1.35f,
                _ => 1f,
            };
            audioSource.pitch = pitch;
            audioSource.PlayOneShot(tone, settings.Volume);
        }

        private void OnDestroy()
        {
            if (tone)
            {
                Destroy(tone);
            }

            if (font)
            {
                Destroy(font);
            }

            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }
    }
}
