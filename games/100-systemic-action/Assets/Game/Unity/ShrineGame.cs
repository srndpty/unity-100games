using System;
using System.Collections.Generic;
using System.IO;
using Game.App;
using Game.Core;
using Game.Unity.Evidence;
using SaveText;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TextCore.Text;
using UnityEngine.UIElements;
using Cursor = UnityEngine.Cursor;

namespace Game.Unity
{
    /// <summary>
    /// 祠の物理オブジェクトと属性状態の同期。作用・連鎖は Core、
    /// 位置・浮力などの物理は PhysX が持つ。
    /// </summary>
    [ExecuteAlways]
    public sealed class ShrineGame : MonoBehaviour
    {
        internal const string FontFamily = "BIZ UDPGothic";

        private const string SaveFileName = "element-shrine-save.txt";

        private static ISaveStore _storeForTests;

        [SerializeField] private ShrineSettings settings;
        [SerializeField] private Camera view;
        [SerializeField] private PanelRenderer panel;
        [SerializeField] private AudioSource audioSource;
        [SerializeField] private Rigidbody player;
        [SerializeField] private ShrineCharacter character;
        [SerializeField] private MaterialObject[] objects = Array.Empty<MaterialObject>();

        private ShrineFlow _flow;
        private ShrineHud _hud;
        private FontAsset _font;
        private AudioClip _tone;
        private bool _focused = true;
        private int _ignoreUntilFrame;
        private int _drawnMenu = -1;
        private double _confirmDrawnAt;
        private double _mouseDownAt;
        private int _pendingDowns;
        private int _mouseFrame;
        private Button _pressed;
        private double _pressedAt;
        private readonly Dictionary<Keyboard, int> _connections = new();
        private int _nextConnection;
        private readonly Dictionary<UnityEngine.InputSystem.Controls.KeyControl, double> _menuDown = new();
        private float _yaw = 90f;
        private float _pitch = 18f;
        private readonly Dictionary<int, Color> _baseColors = new();
        private MaterialPropertyBlock _properties;
        private int _target = -1;
        private Collider _targetCollider;
        private bool _tabTarget;
        private bool _jumpRequested;
        private Vector3 _moveIntent;
        private CapsuleCollider _playerCapsule;
        private Collider[][] _surfaces;
        private ShrineEffects _effects;
        private float _doorHeight;
        private float _doorTravel;
        private Shrine _shownSession;
        private readonly AudioClip[] _effectTones = new AudioClip[5];
        private Vector3 _spawn;
        private Quaternion _spawnRotation;
        private InputAction _elementInput;
        private readonly List<(Key Key, double Time)> _elementPresses = new();
        private Rigidbody _box;
        private Vector3 _boxSpawn;
        private Quaternion _boxRotation;
        private bool _audioChanged;
        private float? _savedTimeScale;
        private static readonly Key[] MovementKeys = { Key.W, Key.A, Key.S, Key.D };
        private readonly HashSet<Key> _blockedMovement = new();

        internal ShrineFlow Flow => _flow;

        internal ShrineHud Hud => _hud;

        internal ShrineSettings Settings => settings;

        internal AudioClip Tone => _tone;
        internal int Target => _target;
        internal int ActiveEffects => _effects.ActivePulses;

        internal bool Manual { get; set; }

        /// <summary>Awake が最初に読んだ保存先。</summary>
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
            ShrineSettings tuning, Camera camera, PanelRenderer renderer,
            AudioSource sound, Rigidbody playerBody, ShrineCharacter playerVisual, MaterialObject[] materialObjects)
        {
            settings = tuning;
            view = camera;
            panel = renderer;
            audioSource = sound;
            player = playerBody;
            character = playerVisual;
            objects = materialObjects;
        }

        public void ValidateConfiguration()
        {
            if (!settings || !view || !panel || !panel.panelSettings ||
                !panel.visualTreeAsset || !audioSource || !player || !character ||
                objects.Length != 8 || !player.TryGetComponent<CapsuleCollider>(out _))
            {
                throw new InvalidOperationException("ELEMENT SHRINE のシーン参照が不足しています。");
            }

            settings.Validate();
            for (var i = 0; i < objects.Length; i++)
            {
                if (!objects[i] || objects[i].EntityId != i || !objects[i].TryGetComponent<Collider>(out _))
                {
                    throw new InvalidOperationException($"素材 {i} の参照が不正です。");
                }
            }
            if (!objects[Shrine.MetalBox].TryGetComponent<Rigidbody>(out _))
            {
                throw new InvalidOperationException("金属箱に Rigidbody が必要です。");
            }
        }

        internal void ReinitializeForCaptureOrTests(ISaveStore store)
        {
            Manual = true;
            _menuDown.Clear();
            _connections.Clear();
            _flow = new ShrineFlow(settings.Rules, settings.Flow, store);
            _drawnMenu = -1;
            _flow.Start(0);
            _target = -1;
            _targetCollider = null;
            _tabTarget = false;
            SyncVisuals();
            Render();
        }

        internal void Render(float seconds = 0f)
        {
            if (_flow == null)
            {
                return;
            }

            if (_shownSession != _flow.Session)
            {
                _shownSession = _flow.Session;
                _effects.Clear();
                character.ResetPose();
                _doorTravel = 0f;
            }
            foreach (var impact in _flow.TakeImpacts())
            {
                Present(impact);
            }
            foreach (var effect in _flow.TakeFreeCasts())
            {
                PresentFreeCast(effect);
            }
            foreach (var flowEvent in _flow.TakeEvents())
            {
                PlayEvent(flowEvent);
            }

            SyncVisuals(seconds);
            if (seconds > 0f && EvidenceCapture.IsRunning)
            {
                Physics.SyncTransforms();
            }
            character.Draw(player.linearVelocity, _moveIntent,
                _flow.Screen != FlowScreen.Play || Manual || EvidenceCapture.IsRunning || IsGrounded(), seconds);
            _effects.Begin(seconds);
            if (_flow.Screen == FlowScreen.Play || EvidenceCapture.IsRunning)
            {
                foreach (var item in objects)
                {
                    if (_flow.Session.World.Get(item.EntityId).Burning)
                    {
                        _effects.Flame(item.GetComponent<Collider>().bounds);
                    }
                }
                if (_targetCollider != null && _target >= 0)
                {
                    _effects.Outline(_targetCollider.bounds, ShrineEffects.Tint(_flow.Selected));
                }
                if (_flow.Session.AltarReady && _flow.Route != CrossingRoute.None)
                {
                    _effects.Altar(new Vector3(12.8f, 0.07f, 0f));
                }
            }
            _effects.End();
            _hud?.Show(_flow, _target);
            if (_hud != null && _drawnMenu != _flow.MenuVersion)
            {
                _pressed = null;
                _drawnMenu = _flow.MenuVersion;
                if (_flow.Screen == FlowScreen.RemakeConfirm) { _confirmDrawnAt = InputState.currentTime; }
            }
        }

        private void Present(Impact impact)
        {
            var destination = ImpactPoint(impact.Target);
            var direct = impact.Source < 0 && impact.Change != Change.BurnedOut;
            if (direct)
            {
                character.CastTowards(destination);
            }
            var source = impact.Source >= 0 ? ImpactPoint(impact.Source) :
                direct ? character.Hand : destination;
            var rejected = impact.Change == Change.None;
            _effects.Add(impact.Effect, source, destination, rejected, impact.Depth);
            if (direct && !AudioPolicy.ShouldMute)
            {
                audioSource.volume = settings.Volume;
                audioSource.PlayOneShot(_effectTones[rejected ? 4 : (int)impact.Effect]);
            }
        }

        private Vector3 ImpactPoint(int id) => objects[id].transform.position + Vector3.up * 0.4f;

        internal void CastWithoutTarget()
        {
            if (_flow.Screen != FlowScreen.Play)
            {
                return;
            }
            _flow.ReportFreeCast();
            PresentFreeCast(_flow.Selected);
        }

        private void PresentFreeCast(Effect effect)
        {
            var direction = Quaternion.Euler(0f, _yaw, 0f) * Vector3.forward;
            var destination = player.position + Vector3.up * 0.5f + direction * 3f;
            character.CastTowards(destination);
            _effects.Add(effect, character.Hand, destination);
            if (!AudioPolicy.ShouldMute)
            {
                audioSource.volume = settings.Volume;
                audioSource.PlayOneShot(_effectTones[(int)effect]);
            }
        }

        internal void FreezeCapturePose(Vector3? position = null)
        {
            player.isKinematic = true;
            player.transform.SetPositionAndRotation(position ?? _spawn, Quaternion.identity);
            _box.isKinematic = true;
            _box.transform.SetPositionAndRotation(_boxSpawn, _boxRotation);
            Physics.SyncTransforms();
            UpdateCamera();
        }

        internal void CaptureCast(int id, Effect effect)
        {
            _target = id;
            _targetCollider = _surfaces[id][0];
            _flow.SelectEffect(effect);
            _flow.ApplyEffect(id);
            Render(0.22f);
        }

        /// <summary>属性状態を見た目と物理へ反映する（不整合防止の同期規則）。</summary>
        internal void SyncVisuals(float seconds = 0f)
        {
            if (_flow == null)
            {
                return;
            }

            foreach (var materialObject in objects)
            {
                if (materialObject == null)
                {
                    continue;
                }

                var entity = _flow.Session.World.Get(materialObject.EntityId);
                materialObject.gameObject.SetActive(!entity.Gone);
                if (entity.Id == Shrine.AltarDoor)
                {
                    var powered = _flow.Session.DoorPowered;
                    if (powered && _doorTravel == 0f && seconds > 0f && !AudioPolicy.ShouldMute)
                    {
                        audioSource.volume = settings.Volume;
                        audioSource.PlayOneShot(_effectTones[(int)Effect.Electric], 0.7f);
                    }
                    _doorTravel = powered ? Mathf.MoveTowards(_doorTravel, 4f, seconds * 9f) : 0f;
                    materialObject.GetComponent<Collider>().enabled = !powered;
                    var doorPosition = materialObject.transform.position;
                    doorPosition.y = _doorHeight + _doorTravel;
                    materialObject.transform.position = doorPosition;
                }
                if (entity.Id == Shrine.Plank)
                {
                    var position = materialObject.transform.position;
                    var height = entity.Floating ? -0.15f : -1.1f;
                    var sideways = entity.MovedByWind ? -3.7f : -4f;
                    position.y = seconds > 0f ? Mathf.MoveTowards(position.y, height, seconds * 4f) : position.y;
                    position.z = seconds > 0f ? Mathf.MoveTowards(position.z, sideways, seconds * 1.5f) : position.z;
                    if (_flow.Screen == FlowScreen.Title)
                    {
                        position.y = height;
                        position.z = sideways;
                    }
                    materialObject.transform.position = position;
                }
                var renderer = materialObject.GetComponent<MeshRenderer>();
                if (renderer == null)
                {
                    continue;
                }

                if (!_baseColors.TryGetValue(entity.Id, out var baseColor))
                {
                    baseColor = renderer.sharedMaterial.color;
                    _baseColors[entity.Id] = baseColor;
                }

                var color = entity.Burning
                    ? new Color(0.95f, 0.45f, 0.15f)
                    : entity.Electrified
                        ? new Color(0.95f, 0.90f, 0.35f)
                        : entity.Wet
                            ? baseColor * 0.6f
                            : baseColor;
                _properties.SetColor("_BaseColor", color);
                foreach (var surface in _surfaces[entity.Id])
                {
                    if (surface.TryGetComponent<MeshRenderer>(out var surfaceRenderer))
                    {
                        surfaceRenderer.SetPropertyBlock(_properties);
                    }
                }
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
            _menuDown.Clear();
            _connections.Clear();
            if (value && _flow?.Screen == FlowScreen.RemakeConfirm)
            {
                _confirmDrawnAt = Math.Max(_confirmDrawnAt, InputState.currentTime);
            }

            _elementPresses.Clear();
            _focused = value;
            _ignoreUntilFrame = Time.frameCount + 1;
            UpdateCursor();
            if (!value)
            {
                _flow?.FocusLost();
                if (_flow != null)
                {
                    UpdatePause();
                }
            }
        }

        private void Awake()
        {
            if (!Application.isPlaying)
            {
                return;
            }

            ValidateConfiguration();
            _properties = new MaterialPropertyBlock();
            _surfaces = new Collider[objects.Length][];
            for (var i = 0; i < objects.Length; i++)
            {
                _surfaces[i] = objects[i].GetComponentsInChildren<Collider>();
            }
            _doorHeight = objects[Shrine.AltarDoor].transform.position.y;
            _effects = new ShrineEffects(transform);
            FirstStore = SaveIsolation.Choose(_storeForTests, CreateStore);
            _menuDown.Clear();
            _connections.Clear();
            _flow = new ShrineFlow(settings.Rules, settings.Flow, FirstStore);
            _flow.Start(InputState.currentTime);
            _spawn = player.position;
            _spawnRotation = player.rotation;
            _elementInput = new InputAction(type: InputActionType.PassThrough);
            _elementInput.AddBinding("<Keyboard>/1");
            _elementInput.AddBinding("<Keyboard>/2");
            _elementInput.AddBinding("<Keyboard>/3");
            _elementInput.AddBinding("<Keyboard>/4");
            _elementInput.AddBinding("<Keyboard>/e");
            _elementInput.performed += RecordElementPress;
            _playerCapsule = player.GetComponent<CapsuleCollider>();
            _box = objects[Shrine.MetalBox].GetComponent<Rigidbody>();
            _boxSpawn = _box.position;
            _boxRotation = _box.rotation;
            _font = FontAsset.CreateFontAsset(FontFamily, "Regular");
            panel.RegisterUIReloadCallback(OnHudReload);
            SetupAudio();
        }

        private void OnEnable()
        {
            if (Application.isPlaying)
            {
                if (_flow?.Screen == FlowScreen.RemakeConfirm) { _confirmDrawnAt = InputState.currentTime; }
                InputSystem.onDeviceChange += DeviceChanged;
                InputSystem.onEvent += ReadInputEvent;
                AudioSettings.OnAudioConfigurationChanged += OnAudioConfigurationChanged;
                _elementInput.Enable();
            }
        }

        private void OnDisable()
        {
            InputSystem.onEvent -= ReadInputEvent;
            InputSystem.onDeviceChange -= DeviceChanged;
            if (_flow?.Screen == FlowScreen.RemakeConfirm)
            {
                _flow.FocusLost();
            }
            else if (_menuDown.Count != 0)
            {
                foreach (var device in InputSystem.devices)
                {
                    if (device is Keyboard keyboard) { ReadMenuKeys(keyboard, InputState.currentTime, reset: true); }
                }
            }

            _pendingDowns = 0;
            _menuDown.Clear();
            _connections.Clear();
            _pressed = null;
            AudioSettings.OnAudioConfigurationChanged -= OnAudioConfigurationChanged;
            _elementInput?.Disable();
            _elementPresses.Clear();
            RestoreTimeScale();
            if (Application.isPlaying)
            {
                SetCursorLocked(false);
            }
        }

        internal void OnAudioConfigurationChanged(bool deviceWasChanged) => _audioChanged = true;

        private void Update()
        {
            if (!Application.isPlaying || _flow == null)
            {
                return;
            }

            if (!Manual && !EvidenceCapture.IsRunning)
            {
                var previous = _flow.Session;
                RefreshMovementBlocks();
                ReadInput();
                try
                {
                    _flow.Advance(InputState.currentTime);
                }
                finally
                {
                    // 保存の例外で抜けるときも、済んだ画面の移動とやり直しに体と箱を合わせる
                    FollowFlow(previous);
                }
            }

            if (_audioChanged)
            {
                SetupAudio();
            }

            UpdateCamera();
            Render(Manual || EvidenceCapture.IsRunning ? 0f : Time.deltaTime);
        }

        private void FollowFlow(Shrine previous)
        {
            UpdatePause();
            UpdateCursor();
            if (previous != _flow.Session || player.position.y < -3f)
            {
                _flow.ResetCrossing();
                player.position = _spawn;
                player.rotation = _spawnRotation;
                player.linearVelocity = Vector3.zero;
                player.angularVelocity = Vector3.zero;
                _target = -1;
                _targetCollider = null;
                _tabTarget = false;
                _jumpRequested = false;
                _moveIntent = Vector3.zero;
                _yaw = 90f;
                _pitch = 18f;
                BlockHeldMovement();
            }
            if (previous != _flow.Session || _box.position.y < -3f)
            {
                _box.position = _boxSpawn;
                _box.rotation = _boxRotation;
                _box.linearVelocity = Vector3.zero;
                _box.angularVelocity = Vector3.zero;
            }
            if (previous != _flow.Session)
            {
                SyncVisuals();
                Physics.SyncTransforms();
            }
        }

        private void UpdateCursor() =>
            SetCursorLocked(_focused && _flow?.Screen == FlowScreen.Play);

        private static void SetCursorLocked(bool locked)
        {
            if (Application.isBatchMode || EvidenceCapture.IsRunning)
            {
                return;
            }

            Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible = !locked;
        }

        private void UpdatePause()
        {
            if (_flow.Screen == FlowScreen.Paused)
            {
                if (!_savedTimeScale.HasValue)
                {
                    _jumpRequested = false;
                    _savedTimeScale = Time.timeScale;
                    Time.timeScale = 0f;
                }
            }
            else
            {
                RestoreTimeScale();
            }
        }

        private void RestoreTimeScale()
        {
            if (_savedTimeScale is float scale)
            {
                Time.timeScale = scale;
                _savedTimeScale = null;
            }
        }

        private void BlockHeldMovement()
        {
            _blockedMovement.Clear();
            var keyboard = Keyboard.current;
            if (keyboard != null)
            {
                foreach (var key in MovementKeys)
                {
                    if (keyboard[key].isPressed)
                    {
                        _blockedMovement.Add(key);
                    }
                }
            }
        }

        private void RefreshMovementBlocks()
        {
            var keyboard = Keyboard.current;
            foreach (var key in MovementKeys)
            {
                if (keyboard == null || !keyboard[key].isPressed || keyboard[key].wasReleasedThisFrame)
                {
                    _blockedMovement.Remove(key);
                }
            }
        }

        private void FixedUpdate()
        {
            if (!Application.isPlaying || _flow == null ||
                _flow.Screen != FlowScreen.Play || Manual ||
                EvidenceCapture.IsRunning)
            {
                return;
            }

            MovePlayer();
            if (_jumpRequested && Mathf.Abs(player.linearVelocity.y) <= 0.12f && IsGrounded())
            {
                player.AddForce(Vector3.up * settings.JumpSpeed, ForceMode.VelocityChange);
            }
            _jumpRequested = false;
            ObserveCrossing();
            if (player.position.x > 10f && Mathf.Abs(player.position.z) < 2f)
            {
                _flow.ReachAltar();
            }
        }

        private void ObserveCrossing()
        {
            if (!TryGround(out var hit))
            {
                return;
            }
            if (player.position.x < -1.05f)
            {
                _flow.ObserveCrossingBank(east: false);
            }
            else if (player.position.x > 5.05f)
            {
                _flow.ObserveCrossingBank(east: true);
            }
            else if (hit.collider == _surfaces[Shrine.Bridge][0])
            {
                _flow.ObserveCrossingSupport(CrossingRoute.Bridge);
            }
            else if (hit.collider == _surfaces[Shrine.Plank][0] &&
                _flow.Session.World.Get(Shrine.Plank).Floating)
            {
                _flow.ObserveCrossingSupport(CrossingRoute.FloatingPlank);
            }
        }

        private void RecordElementPress(InputAction.CallbackContext context)
        {
            if (!Manual && !EvidenceCapture.IsRunning && _focused &&
                Time.frameCount > _ignoreUntilFrame && _flow.Screen == FlowScreen.Play &&
                context.ReadValueAsButton() &&
                context.control is UnityEngine.InputSystem.Controls.KeyControl key)
            {
                _elementPresses.Add((key.keyCode, context.time));
            }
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

            if (!AcceptInput || device is not Keyboard keyboard || !keyboard.added || !keyboard.enabled ||
                inputEvent.handled || (!inputEvent.IsA<StateEvent>() && !inputEvent.IsA<DeltaStateEvent>()) ||
                !double.IsFinite(inputEvent.time)) { return; }

            // 確認中は current に依存せず、画面を出た後も元の端末の解放を拾う。
            if (_flow.Screen == FlowScreen.RemakeConfirm || _menuDown.Count != 0)
            {
                ReadMenuKeys(keyboard, inputEvent.time, inputEvent);
            }
        }

        private void DeviceChanged(InputDevice device, InputDeviceChange change)
        {
            if (device is Keyboard keyboard && _connections.ContainsKey(keyboard) &&
                change is InputDeviceChange.Disconnected or InputDeviceChange.Removed or
                    InputDeviceChange.Disabled or InputDeviceChange.SoftReset or InputDeviceChange.HardReset)
            {
                ReadMenuKeys(keyboard, InputState.currentTime, reset: true);
                _connections.Remove(keyboard);
            }
        }

        private void ReadInput()
        {
            var keyboard = Keyboard.current;
            var mouse = Mouse.current;
            if (keyboard == null || !_focused || Time.frameCount <= _ignoreUntilFrame)
            {
                return;
            }

            var now = InputState.currentTime;
            if (_flow.Screen != FlowScreen.RemakeConfirm) { ReadMenuKeys(keyboard, now); }

            if (_flow.Screen != FlowScreen.Play)
            {
                return;
            }

            if (mouse != null)
            {
                var delta = mouse.delta.ReadValue();
                if (delta.sqrMagnitude > 0f)
                {
                    _tabTarget = false;
                    _yaw += delta.x * 0.12f;
                    _pitch = Mathf.Clamp(_pitch - (delta.y * 0.12f), -20f, 60f);
                    UpdateCamera();
                }
            }
            UpdateTarget(keyboard.tabKey.wasPressedThisFrame);
            if (!keyboard.escapeKey.wasPressedThisFrame)
            {
                _jumpRequested |= keyboard.spaceKey.wasPressedThisFrame;
            }

            foreach (var press in _elementPresses)
            {
                switch (press.Key)
                {
                    case Key.Digit1: _flow.SelectEffect(Effect.Fire); break;
                    case Key.Digit2: _flow.SelectEffect(Effect.Water); break;
                    case Key.Digit3: _flow.SelectEffect(Effect.Wind); break;
                    case Key.Digit4: _flow.SelectEffect(Effect.Electric); break;
                    case Key.E: _flow.QueueCast(press.Time, _target, _flow.Selected); break;
                }
            }

            _elementPresses.Clear();
        }

        private void ReadMenuKeys(Keyboard keyboard, double now, InputEventPtr inputEvent = default, bool reset = false)
        {
            ReadKey(keyboard.upArrowKey, FlowKey.Up, 0, now, inputEvent, reset);
            ReadKey(keyboard.wKey, FlowKey.Up, 1, now, inputEvent, reset, menuOnly: true);
            ReadKey(keyboard.downArrowKey, FlowKey.Down, 2, now, inputEvent, reset);
            ReadKey(keyboard.sKey, FlowKey.Down, 3, now, inputEvent, reset, menuOnly: true);
            ReadKey(keyboard.enterKey, FlowKey.Confirm, 4, now, inputEvent, reset);
            ReadKey(keyboard.escapeKey, FlowKey.Back, 5, now, inputEvent, reset);
        }

        private void ReadKey(
            UnityEngine.InputSystem.Controls.KeyControl key, FlowKey flowKey, int slot,
            double now, InputEventPtr inputEvent, bool reset, bool menuOnly = false)
        {
            // 端末ごとに6つの割り当てを区別し、確認をまたぐときも同じ番号で離す。
            var keyboard = (Keyboard)key.device;
            if (!_connections.TryGetValue(keyboard, out var connection))
            {
                if (reset) { return; }
                connection = ++_nextConnection;
                _connections.Add(keyboard, connection);
            }

            var source = (connection << 3) | slot;
            if (inputEvent.valid)
            {
                if (!key.ReadValueFromEvent(inputEvent, out var value)) { return; }
                var down = value >= 0.5f;
                // 再追加直後は isPressed だけが押下のまま残ることがある。
                if (down == (key.ReadValue() >= 0.5f)) { return; }
                if (now < keyboard.lastUpdateTime)
                {
                    // 実値に反映されない過去の状態。解放は現在の保持に触れない。
                    if (down && _flow.Screen == FlowScreen.RemakeConfirm && CanPress(now))
                    {
                        if (flowKey is FlowKey.Up or FlowKey.Down) { _flow.UncertainDirection(now); }
                        if (flowKey == FlowKey.Back && !_menuDown.ContainsKey(key))
                        {
                            _flow.Key(now, flowKey, true, source);
                            _flow.Key(now, flowKey, false, source);
                        }
                    }

                    return;
                }

                if (down)
                {
                    if (_flow.Screen == FlowScreen.RemakeConfirm && CanPress(now) && _menuDown.TryAdd(key, now))
                    {
                        _flow.Key(now, flowKey, true, source);
                    }

                    return;
                }
            }
            else if (!reset)
            {
                if (key.wasPressedThisFrame && (!menuOnly || _flow.Screen != FlowScreen.Play))
                {
                    _menuDown[key] = now;
                    _flow.Key(now, flowKey, true, source);
                }

                if (!key.wasReleasedThisFrame || key.isPressed) { return; }
            }

            // 通常画面での押下の登録秒は、次の更新で届く物理解放の発生秒より遅いことがある。
            // 同秒なら Flow は登録順なので、対応する押下の直前に解放が割り込まない。
            if (_menuDown.Remove(key, out var pressedAt))
            {
                _flow.Key(Math.Max(now, pressedAt), flowKey, false, source);
            }
        }

        private void UpdateTarget(bool cycle)
        {
            if (cycle)
            {
                SelectNextTarget();
                return;
            }
            if (_tabTarget && _target >= 0 && FindSurface(_target) is Collider focused)
            {
                _targetCollider = focused;
                return;
            }
            _tabTarget = false;
            _targetCollider = FindAimedSurface(view.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0)));
            _target = _targetCollider != null
                ? _targetCollider.GetComponentInParent<MaterialObject>().EntityId : -1;
        }

        internal Collider FindAimedSurface(Ray ray) =>
            Physics.Raycast(ray, out var hit, 16f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Collide) &&
            hit.collider.GetComponentInParent<MaterialObject>() != null && CanTarget(hit.collider, hit.point)
                ? hit.collider : null;

        private void SelectNextTarget()
        {
            var candidates = new List<(int Id, Collider Surface, float Distance)>();
            for (var id = 0; id < objects.Length; id++)
            {
                var surface = FindSurface(id);
                if (surface != null)
                {
                    candidates.Add((id, surface, Vector3.Distance(player.position, surface.ClosestPoint(player.position))));
                }
            }
            candidates.Sort((left, right) =>
            {
                var distance = left.Distance.CompareTo(right.Distance);
                return distance != 0 ? distance : left.Id.CompareTo(right.Id);
            });
            var index = candidates.FindIndex(candidate => candidate.Id == _target);
            if (candidates.Count > 0)
            {
                var choice = candidates[(index + 1) % candidates.Count];
                _target = choice.Id;
                _targetCollider = choice.Surface;
                _tabTarget = true;
            }
            else
            {
                _target = -1;
                _targetCollider = null;
            }
        }

        private Collider FindSurface(int id)
        {
            Collider closest = null;
            var best = float.MaxValue;
            foreach (var surface in _surfaces[id])
            {
                if (!surface.enabled || !surface.gameObject.activeInHierarchy)
                {
                    continue;
                }
                var aim = surface.bounds.center;
                if (CanTarget(surface, aim))
                {
                    var distance = (surface.ClosestPoint(player.position) - player.position).sqrMagnitude;
                    if (distance < best)
                    {
                        best = distance;
                        closest = surface;
                    }
                }
            }
            return closest;
        }

        private bool CanTarget(Collider surface, Vector3 aim)
        {
            if ((surface.ClosestPoint(player.position) - player.position).sqrMagnitude >= 36f)
            {
                return false;
            }
            var handHeight = player.position + Vector3.up * 0.55f;
            return !Physics.Linecast(handHeight, aim, out var hit,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) ||
                hit.collider.GetComponentInParent<MaterialObject>() == surface.GetComponentInParent<MaterialObject>();
        }

        private void MovePlayer()
        {
            _moveIntent = Vector3.zero;
            var keyboard = Keyboard.current;
            if (keyboard == null)
            {
                return;
            }

            var forward = Quaternion.Euler(0, _yaw, 0) * Vector3.forward;
            var right = Quaternion.Euler(0, _yaw, 0) * Vector3.right;
            var move = Vector3.zero;
            if (keyboard.wKey.isPressed && !_blockedMovement.Contains(Key.W))
            {
                move += forward;
            }

            if (keyboard.sKey.isPressed && !_blockedMovement.Contains(Key.S))
            {
                move -= forward;
            }

            if (keyboard.dKey.isPressed && !_blockedMovement.Contains(Key.D))
            {
                move += right;
            }

            if (keyboard.aKey.isPressed && !_blockedMovement.Contains(Key.A))
            {
                move -= right;
            }

            _moveIntent = move.normalized;
            player.AddForce(_moveIntent * settings.MoveForce -
                Vector3.ProjectOnPlane(player.linearVelocity, Vector3.up) * 8f, ForceMode.Force);
        }

        private bool IsGrounded() => TryGround(out _);

        private bool TryGround(out RaycastHit hit)
        {
            hit = default;
            var foot = new Vector3(player.position.x, _playerCapsule.bounds.min.y, player.position.z);
            return player.linearVelocity.y <= 0.12f &&
                Physics.Raycast(foot + Vector3.up * 0.08f, Vector3.down, out hit, 0.12f,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) && hit.normal.y >= 0.65f;
        }

        private void UpdateCamera()
        {
            if (view == null || player == null)
            {
                return;
            }

            var rotation = Quaternion.Euler(_pitch - 12f, _yaw, 0);
            var pivot = player.position + Vector3.up * 0.8f + (rotation * Vector3.right * 0.65f);
            var backwards = rotation * Vector3.back;
            var distance = 5.3f;
            if (Physics.SphereCast(pivot, 0.2f, backwards, out var obstruction, distance,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                distance = Mathf.Max(0.18f, obstruction.distance - 0.08f);
            }
            view.transform.SetPositionAndRotation(pivot + backwards * distance, rotation);
        }

        private void OnHudReload(PanelRenderer renderer, VisualElement root, int version)
        {
            if (_font != null)
            {
                root.style.unityFontDefinition = FontDefinition.FromSDFFont(_font);
            }
            _pressed = null;
            _hud = new ShrineHud(root, (version, index) =>
            {
                if (AcceptInput)
                {
                    // 確認は解放時に成立するが、待ち時間の判定には押下時刻を渡す。
                    var now = InputState.currentTime;
                    _flow.MenuClick(now, version, index,
                        _flow.Screen == FlowScreen.RemakeConfirm ? _pressedAt : now);
                }
            }, ConnectAnswer);
            Render();
        }

        private void SetupAudio()
        {
            _audioChanged = false;
            if (_tone != null)
            {
                audioSource.Stop();
                Destroy(_tone);
                foreach (var clip in _effectTones)
                {
                    Destroy(clip);
                }
            }
            _tone = MakeTone("Shrine chime", 660f, 1.5f);
            _effectTones[0] = MakeTone("Ignite", 220f, 0.68f);
            _effectTones[1] = MakeTone("Water", 920f, 0.58f);
            _effectTones[2] = MakeTone("Gust", 300f, 1.25f);
            _effectTones[3] = MakeTone("Conduct", 460f, 2f);
            _effectTones[4] = MakeTone("Dull impact", 160f, 0.85f);
        }

        private static AudioClip MakeTone(string name, float frequency, float sweep)
        {
            const int sampleRate = 44100;
            var samples = new float[sampleRate / 4];
            for (var i = 0; i < samples.Length; i++)
            {
                var t = i / (float)sampleRate;
                var phase = 2f * Mathf.PI * frequency * t * Mathf.Lerp(1f, sweep, t * 4f);
                samples[i] = (Mathf.Sin(phase) + Mathf.Sin(phase * 1.48f) * 0.28f) *
                    Mathf.Min(1f, t * 200f) * Mathf.Exp(-t * 14f) * 0.32f;
            }

            var tone = AudioClip.Create(name, samples.Length, 1, sampleRate, false);
            tone.SetData(samples, 0);
            return tone;
        }

        private void PlayEvent(FlowEvent flowEvent)
        {
            if (AudioPolicy.ShouldMute || audioSource == null || _tone == null)
            {
                return;
            }

            audioSource.volume = settings.Volume;
            audioSource.PlayOneShot(_tone, flowEvent == FlowEvent.Goal ? 1.5f : 1f);
        }

        private void OnDestroy()
        {
            _elementInput?.Dispose();
            _effects?.Dispose();
            foreach (var clip in _effectTones)
            {
                if (clip != null)
                {
                    Destroy(clip);
                }
            }
            if (_tone != null)
            {
                Destroy(_tone);
            }

            if (_font != null)
            {
                Destroy(_font);
            }
        }
    }
}
