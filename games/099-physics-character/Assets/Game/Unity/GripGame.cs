using System;
using System.IO;
using Game.App;
using Game.Core;
using Game.Unity.Evidence;
using SaveText;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TextCore.Text;
using UnityEngine.UIElements;

namespace Game.Unity
{
    /// <summary>掴める対象の目印。</summary>
    public sealed class GripTarget : MonoBehaviour
    {
        [SerializeField] private int id;

        public int Id => id;

        public void Configure(int targetId) => id = targetId;
    }

    /// <summary>
    /// 胴体＋両手の Rigidbody 制御。掴みは FixedJoint で結び、
    /// 拘束の合法性・解放・暴走判定は Core に委ねる。
    /// </summary>
    [ExecuteAlways]
    public sealed class GripGame : MonoBehaviour
    {
        internal const string FontFamily = "BIZ UDPGothic";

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

        private GripFlow _flow;
        private GripHud _hud;
        private FontAsset _font;
        private AudioClip _tone;
        private bool _focused = true;
        private int _ignoreUntilFrame;
        private float _yaw;
        private float _pitch = 18f;
        private readonly FixedJoint[] _joints = new FixedJoint[2];
        private readonly GripTarget[] _targets = new GripTarget[2];

        internal GripFlow Flow => _flow;

        internal GripHud Hud => _hud;

        internal GripSettings Settings => settings;

        internal AudioClip Tone => _tone;

        internal bool Manual { get; set; }

        internal bool HasJoint(Hand hand) => _joints[(int)hand] != null;

        public void Configure(
            GripSettings tuning, Camera camera, PanelRenderer renderer,
            AudioSource sound, Rigidbody bodyRigidbody, Rigidbody left, Rigidbody right,
            Transform[] checkpointTransforms, GameObject doorObject,
            Transform boxTransform, Transform switchTransform)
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
        }

        public void ValidateConfiguration()
        {
            if (!settings || !view || !panel || !panel.panelSettings ||
                !panel.visualTreeAsset || !audioSource || !body || !leftHand ||
                !rightHand || checkpoints.Length != 3)
            {
                throw new InvalidOperationException("GRIP CLIMBER のシーン参照が不足しています。");
            }

            settings.Validate();
        }

        internal void ReinitializeForCaptureOrTests(ISaveStore store)
        {
            Manual = true;
            ReleaseJoint(Hand.Left);
            ReleaseJoint(Hand.Right);
            _flow = new GripFlow(settings.Rules, settings.Flow, store);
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
        }

        /// <summary>テスト・撮影用に掴みを試みる。</summary>
        internal bool TryGrip(Hand hand, GripTarget target)
        {
            var handBody = hand == Hand.Left ? leftHand : rightHand;
            var distance = Vector3.Distance(handBody.position, target.transform.position);
            if (!_flow.Session.PressGrip(
                    hand, target.Id, new GripObservation(true, distance, 0f)))
            {
                return false;
            }

            ReleaseJoint(hand);
            var joint = handBody.gameObject.AddComponent<FixedJoint>();
            var targetBody = target.GetComponent<Rigidbody>();
            if (targetBody != null)
            {
                joint.connectedBody = targetBody;
            }
            else
            {
                joint.connectedAnchor = target.transform.position;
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
                ReleaseHand(Hand.Left);
                ReleaseHand(Hand.Right);
            }
        }

        private void Awake()
        {
            if (!Application.isPlaying)
            {
                return;
            }

            ValidateConfiguration();
            _flow = new GripFlow(
                settings.Rules, settings.Flow,
                new FileSaveStore(Path.Combine(
                    Application.persistentDataPath, "grip-climber-save.txt")));
            _flow.Start(Time.timeAsDouble);
            SetupHud();
            SetupAudio();
        }

        private void OnEnable()
        {
            if (Application.isPlaying && panel != null)
            {
                SetupHud();
            }
        }

        private void Update()
        {
            if (!Application.isPlaying || _flow == null)
            {
                return;
            }

            if (!Manual && !EvidenceCapture.IsRunning)
            {
                ReadInput();
                _flow.Advance(Time.timeAsDouble);
            }

            UpdateCamera();
            Render();
        }

        private void FixedUpdate()
        {
            if (!Application.isPlaying || _flow == null ||
                _flow.Screen != FlowScreen.Play)
            {
                return;
            }

            if (!Manual && !EvidenceCapture.IsRunning)
            {
                MoveBody();
                MoveHands();
            }

            CheckGrips();
            ObserveCourse();
            var checkpoint = _flow.ObserveBody(new BodyObservation(
                body.position.x, body.position.y, body.position.z,
                body.linearVelocity.magnitude));
            if (checkpoint >= 0)
            {
                TeleportToCheckpoint(checkpoint);
            }
        }

        private void ReadInput()
        {
            var keyboard = Keyboard.current;
            var mouse = Mouse.current;
            if (keyboard == null)
            {
                return;
            }

            var now = Time.timeAsDouble;
            ReadKey(keyboard.upArrowKey, FlowKey.Up, 0, now);
            ReadKey(keyboard.wKey, FlowKey.Up, 1, now, menuOnly: true);
            ReadKey(keyboard.downArrowKey, FlowKey.Down, 2, now);
            ReadKey(keyboard.sKey, FlowKey.Down, 3, now, menuOnly: true);
            ReadKey(keyboard.enterKey, FlowKey.Confirm, 4, now);
            ReadKey(keyboard.escapeKey, FlowKey.Back, 5, now);

            if (_flow.Screen != FlowScreen.Play || !_focused ||
                Time.frameCount <= _ignoreUntilFrame)
            {
                return;
            }

            if (keyboard.rKey.wasPressedThisFrame)
            {
                TeleportToCheckpoint(_flow.Session.Checkpoint);
            }

            if (mouse != null)
            {
                var delta = mouse.delta.ReadValue();
                _yaw += delta.x * 0.12f;
                _pitch = Mathf.Clamp(_pitch - (delta.y * 0.12f), -20f, 60f);
                ReadGripButton(Hand.Left, mouse.leftButton.wasPressedThisFrame,
                    mouse.leftButton.wasReleasedThisFrame);
                ReadGripButton(Hand.Right, mouse.rightButton.wasPressedThisFrame,
                    mouse.rightButton.wasReleasedThisFrame);
            }
        }

        private void ReadKey(
            UnityEngine.InputSystem.Controls.KeyControl key, FlowKey flowKey,
            int source, double now, bool menuOnly = false)
        {
            if (menuOnly && _flow.Screen == FlowScreen.Play)
            {
                return;
            }

            if (key.wasPressedThisFrame)
            {
                _flow.Key(now, flowKey, true, source);
            }

            if (key.wasReleasedThisFrame)
            {
                _flow.Key(now, flowKey, false, source);
            }
        }

        private void ReadGripButton(Hand hand, bool pressed, bool released)
        {
            if (released)
            {
                ReleaseHand(hand);
            }

            if (!pressed)
            {
                return;
            }

            var handBody = hand == Hand.Left ? leftHand : rightHand;
            GripTarget nearest = null;
            var nearestDistance = float.MaxValue;
            foreach (var target in FindObjectsByType<GripTarget>(FindObjectsSortMode.None))
            {
                var distance = Vector3.Distance(
                    handBody.position, target.transform.position);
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
            if (keyboard.wKey.isPressed)
            {
                move += forward;
            }

            if (keyboard.sKey.isPressed)
            {
                move -= forward;
            }

            if (keyboard.dKey.isPressed)
            {
                move += right;
            }

            if (keyboard.aKey.isPressed)
            {
                move -= right;
            }

            body.AddForce(move.normalized * settings.MoveForce, ForceMode.Force);
            body.AddTorque(Vector3.up * -body.angularVelocity.y * 2f, ForceMode.Force);
            if (keyboard.spaceKey.wasPressedThisFrame &&
                Physics.Raycast(body.position, Vector3.down, 1.4f))
            {
                body.AddForce(Vector3.up * 6f, ForceMode.Impulse);
            }
        }

        private void MoveHands()
        {
            var rotation = Quaternion.Euler(0, _yaw, 0);
            MoveHand(leftHand, body.position + (rotation * new Vector3(-0.7f, 0.4f, 0.8f)));
            MoveHand(rightHand, body.position + (rotation * new Vector3(0.7f, 0.4f, 0.8f)));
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
                        Vector3.Distance(handBody.position, target.transform.position));
                if (_flow.Session.CheckGrip(hand, observation))
                {
                    ReleaseJoint(hand);
                }
            }
        }

        private void ObserveCourse()
        {
            if (box != null && switchZone != null &&
                Vector3.Distance(box.position, switchZone.position) < 1.2f)
            {
                _flow.ObserveSwitch(true);
            }

            for (var section = 0; section < checkpoints.Length; section++)
            {
                if (section > 0 &&
                    Vector3.Distance(body.position, checkpoints[section].position) < 2f)
                {
                    _flow.ObserveSection(section - 1);
                }
            }

            if (_flow.Session.Section == 2 && checkpoints.Length > 2 &&
                body.position.y > checkpoints[2].position.y + 3f)
            {
                _flow.ObserveSection(2);
            }
        }

        private void TeleportToCheckpoint(int checkpoint)
        {
            ReleaseHand(Hand.Left);
            ReleaseHand(Hand.Right);
            var point = checkpoints[Mathf.Clamp(checkpoint, 0, checkpoints.Length - 1)];
            body.position = point.position + Vector3.up;
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            leftHand.position = body.position + new Vector3(-0.7f, 0.4f, 0.8f);
            rightHand.position = body.position + new Vector3(0.7f, 0.4f, 0.8f);
            leftHand.linearVelocity = Vector3.zero;
            rightHand.linearVelocity = Vector3.zero;
        }

        private void ReleaseJoint(Hand hand)
        {
            var joint = _joints[(int)hand];
            if (joint != null)
            {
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

            var rotation = Quaternion.Euler(_pitch, _yaw, 0);
            view.transform.position = body.position - (rotation * Vector3.forward * 9f) +
                Vector3.up * 2f;
            view.transform.LookAt(body.position + Vector3.up);
        }

        private void SetupHud()
        {
            if (_hud != null || panel == null)
            {
                return;
            }

            var root = panel.GetComponent<UIDocument>()?.rootVisualElement;
            if (root == null)
            {
                return;
            }

            _font = FontAsset.CreateFontAsset(
                Font.CreateDynamicFontFromOSFont(FontFamily, 32));
            root.style.unityFontDefinition =
                new StyleFontDefinition(_font);
            _hud = new GripHud(root, index =>
            {
                if (!Manual && !EvidenceCapture.IsRunning)
                {
                    _flow.MenuClick(Time.timeAsDouble, index);
                }
            });
        }

        private void SetupAudio()
        {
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
