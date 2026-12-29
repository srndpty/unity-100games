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
    /// 胴体＋両手の Rigidbody 制御。掴みは FixedJoint で結び、
    /// 拘束の合法性・解放・暴走判定は Core に委ねる。
    /// </summary>
    [ExecuteAlways]
    public sealed class GripGame : MonoBehaviour
    {
        internal const string FontFamily = "BIZ UDPGothic";

        private const string SaveFileName = "grip-climber-save.txt";

        private static ISaveStore _storeForTests;

        [SerializeField] private GripSettings settings;
        [SerializeField] private Camera view;
        [SerializeField] private PanelRenderer panel;
        [SerializeField] private AudioSource audioSource;
        [SerializeField] private Rigidbody body;
        [SerializeField] private Rigidbody leftHand;
        [SerializeField] private Rigidbody rightHand;
        [SerializeField] private Transform[] checkpoints = Array.Empty<Transform>();
        [SerializeField] private GameObject door;
        [SerializeField] private Transform box;
        [SerializeField] private Transform switchZone;
        [SerializeField] private Collider goal;

        private GripFlow _flow;
        private GripHud _hud;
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
        private float _pitch;
        private readonly FixedJoint[] _joints = new FixedJoint[2];
        private readonly GripTarget[] _targets = new GripTarget[2];
        private readonly bool[] _gripArmed = new bool[2];
        private readonly bool[] _releasedDuringPause = new bool[2];
        private readonly RaycastHit[] _supports = new RaycastHit[16];
        private float? _timeScaleBeforePause;
        private CapsuleCollider _bodyCollider;
        private Rigidbody _boxBody;
        private Vector3 _boxSpawn;
        private Quaternion _boxRotation;
        private GripTarget[] _courseTargets;
        private bool _jumpQueued;
        private bool _audioChanged;
        private static readonly Key[] MovementKeys = { Key.W, Key.A, Key.S, Key.D };
        private readonly HashSet<Key> _blockedMovement = new();

        internal GripFlow Flow => _flow;

        internal GripHud Hud => _hud;

        internal GripSettings Settings => settings;

        internal AudioClip Tone => _tone;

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

        internal bool HasJoint(Hand hand) => _joints[(int)hand] != null;

        public void Configure(
            GripSettings tuning, Camera camera, PanelRenderer renderer,
            AudioSource sound, Rigidbody bodyRigidbody, Rigidbody left, Rigidbody right,
            Transform[] checkpointTransforms, GameObject doorObject,
            Transform boxTransform, Transform switchTransform, Collider goalPlatform)
        {
            settings = tuning;
            view = camera;
            panel = renderer;
            audioSource = sound;
            body = bodyRigidbody;
            leftHand = left;
            rightHand = right;
            checkpoints = checkpointTransforms;
            door = doorObject;
            box = boxTransform;
            switchZone = switchTransform;
            goal = goalPlatform;
        }

        public void ValidateConfiguration()
        {
            if (!settings || !view || !panel || !panel.panelSettings ||
                !panel.visualTreeAsset || !audioSource || !body || !leftHand ||
                !rightHand || body == leftHand || body == rightHand || leftHand == rightHand ||
                checkpoints.Length != 3 || Array.Exists(checkpoints, point => !point) ||
                !door || !box || !switchZone || goal is not BoxCollider || goal.isTrigger ||
                !body.TryGetComponent<CapsuleCollider>(out _) || !box.TryGetComponent<Rigidbody>(out _))
            {
                throw new InvalidOperationException("GRIP CLIMBER のシーン参照が不足しています。");
            }

            settings.Validate();
        }

        internal void ReinitializeForCaptureOrTests(ISaveStore store)
        {
            Manual = true;
            RestorePhysicsClock();
            ReleaseJoint(Hand.Left);
            ReleaseJoint(Hand.Right);
            _menuDown.Clear();
            _connections.Clear();
            _flow = new GripFlow(settings.Rules, settings.Flow, store);
            _drawnMenu = -1;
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

            if (door != null)
            {
                door.SetActive(!_flow.Session.DoorOpen);
            }

            _hud?.Show(_flow);
            if (_hud != null && _drawnMenu != _flow.MenuVersion)
            {
                _pressed = null;
                _drawnMenu = _flow.MenuVersion;
                if (_flow.Screen == FlowScreen.RemakeConfirm) { _confirmDrawnAt = InputState.currentTime; }
            }
        }

        /// <summary>テスト・撮影用に掴みを試みる。</summary>
        internal bool TryGrip(Hand hand, GripTarget target)
        {
            if (_flow.Screen != FlowScreen.Play || target == null)
            {
                return false;
            }

            var handBody = hand == Hand.Left ? leftHand : rightHand;
            var targetBody = target.GetComponent<Rigidbody>();
            var targetPosition = targetBody != null ? targetBody.position : target.transform.position;
            var distance = Vector3.Distance(handBody.position, targetPosition);
            if (!_flow.Session.PressGrip(
                    hand, target.Id, new GripObservation(true, distance, 0f)))
            {
                return false;
            }

            ReleaseJoint(hand);
            var joint = handBody.gameObject.AddComponent<FixedJoint>();
            joint.autoConfigureConnectedAnchor = false;
            joint.connectedBody = targetBody;
            if (targetBody != null)
            {
                joint.connectedAnchor = targetBody.transform.InverseTransformVector(handBody.position - targetBody.position);
            }
            else
            {
                joint.connectedAnchor = handBody.position;
            }

            joint.breakForce = float.PositiveInfinity;
            _joints[(int)hand] = joint;
            _targets[(int)hand] = target;
            return true;
        }

        internal void ReleaseHand(Hand hand)
        {
            _flow.Session.ReleaseGrip(hand);
            ReleaseJoint(hand);
        }

        internal void PoseForCapture(int section)
        {
            var pose = checkpoints[section].position;
            body.isKinematic = true;
            leftHand.isKinematic = true;
            rightHand.isKinematic = true;
            _boxBody.isKinematic = true;
            _boxBody.transform.SetPositionAndRotation(_boxSpawn, _boxRotation);
            body.transform.SetPositionAndRotation(pose, Quaternion.identity);
            _yaw = 90f;
            leftHand.transform.SetPositionAndRotation(pose + new Vector3(0.8f, 0.4f, 0.7f), Quaternion.identity);
            rightHand.transform.SetPositionAndRotation(pose + new Vector3(0.8f, 0.4f, -0.7f), Quaternion.identity);
            Physics.SyncTransforms();
            UpdateCamera();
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

            _focused = value;
            _ignoreUntilFrame = Time.frameCount + 1;
            if (!value)
            {
                if (_flow != null)
                {
                    _flow.FocusLost(InputState.currentTime);
                    UpdatePhysicsPause();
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
            _bodyCollider = body.GetComponent<CapsuleCollider>();
            _boxBody = box.GetComponent<Rigidbody>();
            _boxSpawn = _boxBody.position;
            _boxRotation = _boxBody.rotation;
            _courseTargets = FindObjectsByType<GripTarget>();
            var leftCollider = leftHand.GetComponent<Collider>();
            var rightCollider = rightHand.GetComponent<Collider>();
            Physics.IgnoreCollision(_bodyCollider, leftCollider);
            Physics.IgnoreCollision(_bodyCollider, rightCollider);
            Physics.IgnoreCollision(leftCollider, rightCollider);
            FirstStore = SaveIsolation.Choose(_storeForTests, CreateStore);
            _menuDown.Clear();
            _connections.Clear();
            _flow = new GripFlow(settings.Rules, settings.Flow, FirstStore);
            _flow.Start(InputState.currentTime);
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
            }
        }

        private void OnDisable()
        {
            InputSystem.onEvent -= ReadInputEvent;
            InputSystem.onDeviceChange -= DeviceChanged;
            if (_flow?.Screen == FlowScreen.RemakeConfirm)
            {
                _flow.FocusLost(InputState.currentTime);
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
            RestorePhysicsClock();
            if (Application.isPlaying)
            {
                Cursor.lockState = CursorLockMode.None;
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
                RefreshMovementBlocks();
                var previous = _flow.Session;
                var screen = _flow.Screen;
                ReadInput();
                _flow.Advance(InputState.currentTime);
                UpdatePhysicsPause();
                if (_flow.Session != previous)
                {
                    ResetBox();
                    TeleportToCheckpoint(0);
                }
                else if (screen == FlowScreen.Paused && _flow.Screen == FlowScreen.Title)
                {
                    ClearPhysicalInput();
                }

                if (!Application.isBatchMode)
                {
                    Cursor.lockState = _focused && _flow.Screen == FlowScreen.Play
                        ? CursorLockMode.Locked
                        : CursorLockMode.None;
                }
            }

            if (_audioChanged)
            {
                SetupAudio();
            }

            UpdateCamera();
            Render();
        }

        private void UpdatePhysicsPause()
        {
            if (_flow.Screen == FlowScreen.Paused)
            {
                if (!_timeScaleBeforePause.HasValue)
                {
                    _timeScaleBeforePause = Time.timeScale;
                    Time.timeScale = 0f;
                    _jumpQueued = false;
                    Array.Clear(_releasedDuringPause, 0, _releasedDuringPause.Length);
                    return;
                }

                _releasedDuringPause[0] |= Mouse.current?.leftButton.isPressed != true;
                _releasedDuringPause[1] |= Mouse.current?.rightButton.isPressed != true;
            }
            else if (_timeScaleBeforePause.HasValue)
            {
                if (_flow.Screen == FlowScreen.Play)
                {
                    ReconcileGrip(Hand.Left, Mouse.current?.leftButton.isPressed == true);
                    ReconcileGrip(Hand.Right, Mouse.current?.rightButton.isPressed == true);
                }

                RestorePhysicsClock();
            }
        }

        private void ReconcileGrip(Hand hand, bool pressed)
        {
            if (!pressed || _releasedDuringPause[(int)hand])
            {
                _gripArmed[(int)hand] = false;
                ReleaseHand(hand);
            }
        }

        private void RestorePhysicsClock()
        {
            if (_timeScaleBeforePause is float scale)
            {
                Time.timeScale = scale;
                _timeScaleBeforePause = null;
            }
        }

        private void FixedUpdate()
        {
            if (!Application.isPlaying || _flow == null ||
                _flow.Screen != FlowScreen.Play || EvidenceCapture.IsRunning)
            {
                return;
            }

            if (!Manual && !EvidenceCapture.IsRunning)
            {
                MoveBody();
                MoveHands();
            }

            CheckGrips();
            var checkpoint = _flow.ObserveBody(new BodyObservation(
                body.position.x, body.position.y, body.position.z,
                body.linearVelocity.magnitude));
            if (checkpoint >= 0)
            {
                TeleportToCheckpoint(checkpoint);
                return;
            }

            if (!Manual && !EvidenceCapture.IsRunning)
            {
                ObserveCourse();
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

            if (_flow.Screen != FlowScreen.Play || !_focused ||
                Time.frameCount <= _ignoreUntilFrame)
            {
                return;
            }

            if (keyboard.rKey.wasPressedThisFrame)
            {
                TeleportToCheckpoint(_flow.Session.Checkpoint);
                return;
            }

            _jumpQueued |= keyboard.spaceKey.wasPressedThisFrame;
            if (mouse != null)
            {
                var delta = mouse.delta.ReadValue();
                _yaw += delta.x * 0.12f;
                _pitch = Mathf.Clamp(_pitch + (delta.y * 0.12f), -20f, 60f);
                ReadGripButton(Hand.Left, mouse.leftButton.wasPressedThisFrame,
                    mouse.leftButton.wasReleasedThisFrame);
                ReadGripButton(Hand.Right, mouse.rightButton.wasPressedThisFrame,
                    mouse.rightButton.wasReleasedThisFrame);
            }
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

        private void ReadGripButton(Hand hand, bool pressed, bool released)
        {
            if (released)
            {
                _gripArmed[(int)hand] = false;
                ReleaseHand(hand);
            }

            if (pressed && !released)
            {
                _gripArmed[(int)hand] = true;
            }
        }

        private void SeekGrip(Hand hand, Rigidbody handBody, Vector3 aimPoint)
        {
            if (!_gripArmed[(int)hand] || HasJoint(hand))
            {
                return;
            }
            GripTarget nearest = null;
            var nearestDistance = settings.ContactDistance;
            foreach (var target in _courseTargets)
            {
                if (!target || !target.isActiveAndEnabled || !target.TryGetComponent<Collider>(out var surface) ||
                    Vector3.Distance(handBody.position, surface.ClosestPoint(handBody.position)) > settings.ContactDistance)
                {
                    continue;
                }

                var distance = Vector3.Distance(aimPoint, surface.ClosestPoint(aimPoint));
                if (distance < nearestDistance)
                {
                    nearestDistance = distance;
                    nearest = target;
                }
            }

            if (nearest != null)
            {
                TryGrip(hand, nearest);
            }
        }

        private void MoveBody()
        {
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

            var planarVelocity = Vector3.ProjectOnPlane(body.linearVelocity, Vector3.up);
            body.AddForce((move.normalized * settings.MoveForce) - (planarVelocity * 10f), ForceMode.Force);
            if (IsHoldingBox(Hand.Left) || IsHoldingBox(Hand.Right))
            {
                // 掴んだ手が箱の重さを支え、移動の力を箱にも伝える。
                _boxBody.AddForce((move.normalized * settings.MoveForce * 0.5f) -
                    (Physics.gravity * _boxBody.mass), ForceMode.Force);
            }
            body.AddTorque(Vector3.up * -body.angularVelocity.y * 2f, ForceMode.Force);
            if (_jumpQueued && IsStandingOn())
            {
                body.AddForce(Vector3.up * 6f, ForceMode.Impulse);
            }
            _jumpQueued = false;
        }

        private bool IsStandingOn(Collider required = null)
        {
            if (Mathf.Abs(body.linearVelocity.y) > 0.1f)
            {
                return false;
            }

            const float probeStart = 0.08f;
            const float footTolerance = 0.015f;
            var foot = new Vector3(body.position.x, _bodyCollider.bounds.min.y, body.position.z);
            var count = Physics.RaycastNonAlloc(foot + Vector3.up * probeStart, Vector3.down,
                _supports, probeStart + footTolerance, Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore);
            for (var i = 0; i < count; i++)
            {
                var hit = _supports[i];
                if (hit.rigidbody != body && hit.rigidbody != leftHand && hit.rigidbody != rightHand &&
                    hit.normal.y >= 0.7f && (required == null || hit.collider == required))
                {
                    return true;
                }
            }

            return false;
        }

        private void MoveHands()
        {
            var side = Quaternion.Euler(0, _yaw, 0) * Vector3.right;
            var aim = Quaternion.Euler(-_pitch, _yaw, 0) * Vector3.forward;
            DriveHand(Hand.Left, leftHand, -side, aim);
            DriveHand(Hand.Right, rightHand, side, aim);
        }

        private void DriveHand(Hand hand, Rigidbody handBody, Vector3 side, Vector3 aim)
        {
            var reach = body.position + (side * 0.3f) + Vector3.up * 0.4f + (aim * 1.45f);
            SeekGrip(hand, handBody, reach);
            var target = _targets[(int)hand];
            if (target != null && _joints[(int)hand].connectedBody == null)
            {
                var rise = Mathf.Clamp(target.transform.position.y + 0.35f - body.position.y, 0f, 1f);
                body.AddForce(Vector3.up * (rise * settings.ClimbForce
                    - body.linearVelocity.y * 12f), ForceMode.Force);
                return;
            }

            var extending = _gripArmed[(int)hand] && target == null;
            var rest = target != null
                ? body.position + (side * 0.45f) + Vector3.up * 0.4f + (aim * 1.3f)
                : body.position + (side * 0.7f) + Vector3.up * 0.4f + (aim * 0.8f);
            MoveHand(handBody, extending ? reach : rest);
        }

        private void MoveHand(Rigidbody hand, Vector3 target)
        {
            var offset = target - hand.position;
            hand.AddForce(
                (offset * settings.HandSpring) - (hand.linearVelocity * 8f),
                ForceMode.Force);
        }

        private void CheckGrips()
        {
            foreach (var hand in new[] { Hand.Left, Hand.Right })
            {
                var target = _targets[(int)hand];
                var handBody = hand == Hand.Left ? leftHand : rightHand;
                var observation = target == null
                    ? new GripObservation(false, 0f, 0f)
                    : new GripObservation(
                        true,
                        Vector3.Distance(handBody.position, target.transform.position),
                        Vector3.Distance(handBody.position, body.position));
                if (_flow.Session.CheckGrip(hand, observation))
                {
                    ReleaseJoint(hand);
                }
            }
        }

        private void ObserveCourse()
        {
            if (box != null && switchZone != null &&
                Vector3.Distance(_boxBody.position, switchZone.position) < 1.2f)
            {
                _flow.ObserveSwitch(true);
            }
            else if (box != null && _boxBody.position.y < settings.Rules.MinY)
            {
                ResetBox();
            }

            if (_flow.Session.Section == 0 && body.position.x >= checkpoints[1].position.x)
            {
                _flow.ObserveSection(0, InputState.currentTime);
            }

            var platform = goal.bounds;
            if (_flow.Session.Section == 1 && body.position.x > platform.min.x &&
                body.position.y >= platform.max.y + 0.9f)
            {
                _flow.ObserveSection(1, InputState.currentTime);
            }

            if (_flow.Session.Section == 2 && body.position.x >= platform.center.x &&
                IsStandingOn(goal))
            {
                try
                {
                    _flow.ObserveSection(2, InputState.currentTime);
                }
                finally
                {
                    // 保存の例外で抜けるときも、クリアは済んでいるので手を離す
                    ClearPhysicalInput();
                }
            }
        }

        private void TeleportToCheckpoint(int checkpoint)
        {
            ClearPhysicalInput();
            var point = checkpoints[Mathf.Clamp(checkpoint, 0, checkpoints.Length - 1)];
            body.position = point.position + Vector3.up;
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            leftHand.position = body.position + new Vector3(-0.7f, 0.4f, 0.8f);
            rightHand.position = body.position + new Vector3(0.7f, 0.4f, 0.8f);
            leftHand.linearVelocity = Vector3.zero;
            rightHand.linearVelocity = Vector3.zero;
        }

        private void ClearPhysicalInput()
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

            Array.Clear(_gripArmed, 0, _gripArmed.Length);
            _jumpQueued = false;
            ReleaseHand(Hand.Left);
            ReleaseHand(Hand.Right);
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

        private void ResetBox()
        {
            ReleaseBoxGrip(Hand.Left);
            ReleaseBoxGrip(Hand.Right);
            _boxBody.position = _boxSpawn;
            _boxBody.rotation = _boxRotation;
            _boxBody.linearVelocity = Vector3.zero;
            _boxBody.angularVelocity = Vector3.zero;
        }

        private void ReleaseBoxGrip(Hand hand)
        {
            if (IsHoldingBox(hand))
            {
                _gripArmed[(int)hand] = false;
                ReleaseHand(hand);
            }
        }

        private bool IsHoldingBox(Hand hand)
        {
            var joint = _joints[(int)hand];
            return joint != null && _boxBody != null && joint.connectedBody == _boxBody;
        }

        private void ReleaseJoint(Hand hand)
        {
            var joint = _joints[(int)hand];
            if (joint != null)
            {
                if (joint.connectedBody != null)
                {
                    // Destroy はフレーム末尾なので、移動する箱との接続を先に外す。
                    joint.connectedBody = null;
                    joint.connectedAnchor = (hand == Hand.Left ? leftHand : rightHand).position;
                }

                Destroy(joint);
                _joints[(int)hand] = null;
            }

            _targets[(int)hand] = null;
        }

        private void UpdateCamera()
        {
            if (view == null || body == null)
            {
                return;
            }

            var rotation = Quaternion.Euler(18f - _pitch, _yaw, 0);
            view.transform.position = body.position - (rotation * Vector3.forward * 9f) +
                Vector3.up * 2f;
            view.transform.LookAt(body.position + Vector3.up);
        }

        private void OnHudReload(PanelRenderer renderer, VisualElement root, int version)
        {
            if (_font != null)
            {
                root.style.unityFontDefinition = FontDefinition.FromSDFFont(_font);
            }

            _pressed = null;
            _hud = new GripHud(root, (version, index) =>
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
            }

            const int sampleRate = 44100;
            var samples = new float[sampleRate / 4];
            for (var i = 0; i < samples.Length; i++)
            {
                var t = i / (float)sampleRate;
                samples[i] = Mathf.Sin(2f * Mathf.PI * 660f * t) *
                    Mathf.Exp(-t * 8f) * 0.4f;
            }

            _tone = AudioClip.Create("tone", samples.Length, 1, sampleRate, false);
            _tone.SetData(samples, 0);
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
