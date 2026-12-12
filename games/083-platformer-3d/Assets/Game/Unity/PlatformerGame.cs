using System;
using System.Collections.Generic;
using Game.App;
using Game.Core;
using Game.Unity.Evidence;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UIElements;

namespace Game.Unity
{
    public sealed class PlatformerGame : MonoBehaviour
    {
        [SerializeField] private PlatformerSettings settings;
        [SerializeField] private PlatformerMotor motor;
        [SerializeField] private PlatformerCharacter character;
        [SerializeField] private Camera orbitCamera;
        [SerializeField] private PanelRenderer panel;
        [SerializeField] private Transform[] collectibles;
        [SerializeField] private Vector3 spawn;
        [SerializeField] private LayerMask terrain = 1 << 8;

        private readonly PlatformerFlow flow = new();
        private Label heading;
        private Label help;
        private Label stats;
        private float yaw;
        private float pitch;
        private float distance;
        private bool focus = true;
        private Vector3 moveVelocity;
        private bool acceptMouse;
        private Vector3 lastClearCamera;
        private Quaternion ViewRotation => Quaternion.Euler(pitch, yaw, 0f);

        public PlatformerFlow Flow => flow;
        public bool IsHudReady => heading != null;

        public void Aim(float headingDegrees, float elevationDegrees)
        {
            yaw = headingDegrees;
            pitch = elevationDegrees;
        }
        public PlatformerMotor Motor => motor;
        public Vector3 Spawn => spawn;
        public bool CameraIsClear => !CameraOverlaps(orbitCamera.transform.position);
        public Camera OrbitCamera => orbitCamera;

        public void Configure(
            PlatformerSettings tuning, PlatformerMotor player, PlatformerCharacter visual, Camera view,
            PanelRenderer hud, Transform[] items, Vector3 start)
        {
            settings = tuning;
            motor = player;
            character = visual;
            orbitCamera = view;
            panel = hud;
            collectibles = items;
            spawn = start;
        }

        public void ValidateScene()
        {
            if (!settings || !motor || !motor.GetComponent<CharacterController>() || !character
                || !character.GetComponentInChildren<Animator>() || !orbitCamera || !panel
                || !panel.panelSettings || !panel.visualTreeAsset)
            {
                throw new InvalidOperationException("プレイヤー・Animator・カメラ・HUD・設定の接続を確認してください。");
            }

            var animator = character.GetComponentInChildren<Animator>();
            if (!animator.runtimeAnimatorController || !animator.avatar || !animator.avatar.isValid)
            {
                throw new InvalidOperationException("ユニティちゃんの Animator の構成が不正です。");
            }

            var unique = new HashSet<Transform>();
            if (collectibles == null || collectibles.Length != PlatformerRound.CollectibleCount)
            {
                throw new InvalidOperationException("収集物の参照は10個必要です。");
            }

            foreach (var item in collectibles)
            {
                if (!item || item.gameObject.scene != gameObject.scene || !unique.Add(item))
                {
                    throw new InvalidOperationException("収集物の参照が欠落または重複しています。");
                }
            }

            var solids = 0;
            foreach (var root in gameObject.scene.GetRootGameObjects())
            {
                foreach (var collider in root.GetComponentsInChildren<Collider>())
                {
                    if (collider == motor.GetComponent<CharacterController>() || collider.isTrigger)
                    {
                        continue;
                    }

                    if ((terrain.value & (1 << collider.gameObject.layer)) == 0)
                    {
                        throw new InvalidOperationException($"カメラ用レイヤーに含まれていない地形: {collider.name}");
                    }

                    solids++;
                }
            }

            if (solids == 0)
            {
                throw new InvalidOperationException("地形の Collider がありません。");
            }

            settings.Validate();
        }

        private void Awake()
        {
            settings.Validate();
            Respawn();
            lastClearCamera = orbitCamera.transform.position;
        }

        private void OnEnable()
        {
            panel.RegisterUIReloadCallback(OnHud);
            InputSystem.onEvent += ReadInputEvents;
        }

        private void OnDisable()
        {
            InputSystem.onEvent -= ReadInputEvents;
            panel.UnregisterUIReloadCallback(OnHud);
            UnityEngine.Cursor.lockState = CursorLockMode.None;
        }

        private void OnHud(PanelRenderer renderer, VisualElement root, int version)
        {
            heading = root.Q<Label>("heading");
            stats = root.Q<Label>("stats");
            help = root.Q<Label>("help");
            RefreshHud();
        }

        private void OnApplicationFocus(bool value)
        {
            if (EvidenceCapture.IsRunning)
            {
                return;
            }

            focus = value;
            flow.SetFocus(value);
            if (!value)
            {
                UnityEngine.Cursor.lockState = CursorLockMode.None;
            }
        }

        private void ReadInputEvents(InputEventPtr inputEvent, InputDevice device)
        {
            if (EvidenceCapture.IsRunning
                || flow.Screen != PlatformerScreen.Playing)
            {
                return;
            }

            if (device is Mouse mouse && acceptMouse && mouse == Mouse.current
                && mouse.delta.ReadValueFromEvent(inputEvent, out var delta))
            {
                flow.EnqueueLook(inputEvent.time, delta.x, delta.y);
            }

            if (device is not Keyboard keyboard)
            {
                return;
            }

            ReadKey(keyboard.wKey, PlatformerKey.Forward, inputEvent);
            ReadKey(keyboard.sKey, PlatformerKey.Back, inputEvent);
            ReadKey(keyboard.aKey, PlatformerKey.Left, inputEvent);
            ReadKey(keyboard.dKey, PlatformerKey.Right, inputEvent);
            ReadKey(keyboard.spaceKey, PlatformerKey.Jump, inputEvent);
        }

        private void ReadKey(UnityEngine.InputSystem.Controls.KeyControl control, PlatformerKey key, InputEventPtr inputEvent)
        {
            if (control.ReadValueFromEvent(inputEvent, out var value))
            {
                var down = value >= 0.5f;
                if (down != control.isPressed)
                {
                    flow.Enqueue(inputEvent.time, key, down);
                }
            }
        }

        private void Update()
        {
            if (EvidenceCapture.IsRunning)
            {
                return;
            }

            var now = UnityEngine.InputSystem.LowLevel.InputState.currentTime;
            var keyboard = Keyboard.current;
            if (focus && keyboard != null)
            {
                var playing = flow.Screen == PlatformerScreen.Playing;
                if (playing ? keyboard.escapeKey.wasPressedThisFrame
                    : keyboard.enterKey.wasPressedThisFrame)
                {
                    Toggle(now);
                    if (flow.Screen == PlatformerScreen.Playing)
                    {
                        flow.SynchronizeKeys(keyboard.wKey.isPressed, keyboard.sKey.isPressed,
                            keyboard.aKey.isPressed, keyboard.dKey.isPressed, keyboard.spaceKey.isPressed);
                    }
                }
            }

            var active = focus && flow.Screen == PlatformerScreen.Playing;
            var wasLocked = UnityEngine.Cursor.lockState == CursorLockMode.Locked;
            if (active != wasLocked)
            {
                UnityEngine.Cursor.lockState = active ? CursorLockMode.Locked : CursorLockMode.None;
            }

            // ロック直後のワープイベントは旋回に使わない。
            acceptMouse = active && wasLocked;
            Advance(now, Time.unscaledDeltaTime);
        }

        public void Toggle(double now)
        {
            moveVelocity = Vector3.zero;
            if (flow.Toggle(now))
            {
                Respawn();
                foreach (var item in collectibles)
                {
                    item.gameObject.SetActive(true);
                }
            }

            RefreshHud();
        }

        public void Advance(double now, float seconds)
        {
            flow.Advance(now, Move);
            character.DrawPose();
            PlaceCamera(seconds);
            RefreshHud();
        }

        private void Move(MoveIntent intent)
        {
            yaw = Mathf.Repeat(yaw + intent.LookX * settings.OrbitSensitivity, 360f);
            pitch = Mathf.Clamp(pitch - intent.LookY * settings.OrbitSensitivity, -10f, 70f);
            var view = ViewRotation;
            var forward = Vector3.ProjectOnPlane(view * Vector3.forward, Vector3.up).normalized;
            var right = Vector3.Cross(Vector3.up, forward);
            var direction = Vector3.ClampMagnitude(right * intent.Right + forward * intent.Forward, 1f);
            const float seconds = 1f / PlatformerFlow.TickRate;
            // キーを離したときだけ短く減速し、反対方向の入力にはすぐ反応する。
            const float brakingSeconds = 0.1f;
            moveVelocity = direction.sqrMagnitude > 0f
                ? direction
                : Vector3.MoveTowards(moveVelocity, Vector3.zero, seconds / brakingSeconds);
            var before = motor.transform.position;
            motor.Move(moveVelocity, intent.Jump, settings, seconds);
            character.RecordMotion(motor.transform.position - before, direction, motor.Grounded, seconds);

            var feet = motor.transform.position;
            if (feet.y < -6f)
            {
                flow.Round.Fall();
                Respawn();
                return;
            }

            var center = feet + Vector3.up * 0.7f;
            for (var id = 0; id < collectibles.Length; id++)
            {
                var item = collectibles[id];
                if (item.gameObject.activeSelf && (item.position - center).sqrMagnitude < 0.8f * 0.8f
                    && flow.Round.Collect(id))
                {
                    item.gameObject.SetActive(false);
                }
            }
        }

        private void Respawn()
        {
            motor.ResetAt(spawn);
            character.ResetPose();
            moveVelocity = Vector3.zero;
            yaw = 0f;
            pitch = 19f;
            distance = settings.OrbitDistance;
        }

        private void PlaceCamera(float seconds)
        {
            var pivot = motor.transform.position + Vector3.up * 1.15f;
            var rotation = ViewRotation;
            var outward = rotation * Vector3.back;
            if (CameraOverlaps(pivot))
            {
                // カプセル内の別の高さから掃引し、どこも空いていなければ直前の安全な位置を使う。
                pivot = motor.transform.position + Vector3.up * 0.8f;
                if (CameraOverlaps(pivot))
                {
                    distance = 0f;
                    orbitCamera.transform.SetPositionAndRotation(lastClearCamera, rotation);
                    return;
                }
            }

            var radius = CameraRadius;
            var allowed = settings.OrbitDistance;
            if (Physics.SphereCast(pivot, radius, outward, out var hit,
                allowed, terrain, QueryTriggerInteraction.Ignore))
            {
                allowed = Mathf.Max(0f, hit.distance - 0.05f);
            }
            distance = Mathf.Min(allowed, distance + 7f * seconds);
            var position = pivot + outward * distance;
            if (CameraOverlaps(position))
            {
                distance = 0f;
                position = pivot;
            }

            lastClearCamera = position;
            orbitCamera.transform.SetPositionAndRotation(position, rotation);
        }

        private float CameraRadius => Mathf.Max(0.23f, orbitCamera.nearClipPlane
            * Mathf.Tan(orbitCamera.fieldOfView * Mathf.Deg2Rad * 0.5f)
            * Mathf.Sqrt(1f + orbitCamera.aspect * orbitCamera.aspect));

        private bool CameraOverlaps(Vector3 position) =>
            Physics.CheckSphere(position, CameraRadius, terrain, QueryTriggerInteraction.Ignore);

        private void RefreshHud()
        {
            if (heading == null)
            {
                return;
            }

            heading.text = flow.Screen switch
            {
                PlatformerScreen.Title => "WIND TERRACE",
                PlatformerScreen.Paused => "PAUSED",
                PlatformerScreen.Cleared => "COURSE CLEAR",
                _ => "WIND TERRACE",
            };
            help.text = flow.Screen switch
            {
                PlatformerScreen.Title => "ENTER  Start     /     WASD  Run     /     SPACE  Jump     /     MOUSE  Look",
                PlatformerScreen.Paused => "ENTER  Resume",
                PlatformerScreen.Cleared => "ENTER  Play again",
                _ => "WASD  Run     /     SPACE  Jump     /     ESC  Pause",
            };
            stats.text = $"{flow.Round.Collected:00} / {PlatformerRound.CollectibleCount}     "
                + $"{flow.Round.Ticks / PlatformerFlow.TickRate:000}s     Falls {flow.Round.Falls}";
        }
    }
}
