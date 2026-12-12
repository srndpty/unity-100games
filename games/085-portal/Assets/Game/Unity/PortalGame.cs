using System.Collections.Generic;
using Game.App;
using Game.Core;
using Game.Unity.Evidence;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UIElements;
using Cursor = UnityEngine.Cursor;

namespace Game.Unity
{
    public sealed class PortalGame : MonoBehaviour
    {
        internal enum Action { Jump, Blue, Orange, Carry, Reset, Look }
        private const float Eye = 0.60f;
        private const float ShotRange = 40;
        private readonly Queue<(Action Kind, Ray Aim, Vector2 Look)> actions = new();
        private readonly PortalInputTimeline<(Action Kind, Ray Aim, Vector2 Look)> timeline = new();
        private System.Action<(Action Kind, Ray Aim, Vector2 Look)> queueTickInput;
        private System.Action<(Action Kind, Ray Aim, Vector2 Look)> previewInput;
        private System.Func<int, int, bool> playTick;
        private Quaternion previewRotation;
        private int inputEpoch;
        private int frameEpoch;
        private double droppedPlayTickTime;
        private readonly PlacedPortal?[] portals = new PlacedPortal?[2];
        private readonly PortalFlow flow = new();
        private readonly PortalMotion.Body player = new() { Upright = true };
        private readonly PortalMotion.Body crate = new();
        [SerializeField] private PortalSettings settings;
        [SerializeField] private PortalRoom[] rooms;
        [SerializeField] private Camera view;
        [SerializeField] private PanelRenderer panel;
        [SerializeField] private Shader portalShader;
        [SerializeField] private AudioSource audioSource;
        private Vector3[] crateStarts;
        private PortalMotion motion;
        private PortalViews views;
        private bool holding;
        private bool focused = true;
        private int ignoreUntilFrame;
        private AudioClip tone;
        private string feedback = "";
        private float feedbackTime;
        private PortalHud display;

        public PortalScreen Screen => flow.Screen;
        public int RoomIndex => flow.Room;
        public int TickCount { get; private set; }
        public int PlayerCrossings => player.Crossings;
        public int CrateCrossings => crate.Crossings;
        public int RenderRequests => views.Requests;
        public int RecursionDepth => views.Deepest;
        public bool HasPortal(int index) => portals[index].HasValue;
        public bool GateOpen => !Room.Gate || !Room.Gate.gameObject.activeSelf;
        public bool Holding => holding;
        public Vector3 PlayerPosition => player.Position;
        public Vector3 PlayerVelocity => player.Velocity;
        public Vector3 CratePosition => crate.Position;
        public Camera View => view;
        public PortalRoom Room => rooms[flow.Room];
        internal bool Manual { get; set; }
        internal PlacedPortal? Placement(int index) => portals[index];
        public int RejectedInputs { get; private set; }
        public double DroppedTickTime => flow.DroppedTickTime + droppedPlayTickTime;
        internal bool DistinctRootImages => views.DistinctRootImages;
        internal RenderTexture PortalImage(int index) => views.Image(index);
        internal bool CargoOverlapsPlayer => Room.Crate &&
            PortalMotion.ShapesOverlap(player, player.Position, crate, crate.Position, crate.Rotation);

        public void Configure(PortalSettings tuning, PortalRoom[] chambers, Camera camera, PanelRenderer renderer,
            Shader shader, AudioSource sound)
        {
            settings = tuning;
            rooms = chambers;
            view = camera;
            panel = renderer;
            portalShader = shader;
            audioSource = sound;
        }

        public void ValidateConfiguration()
        {
            if (!settings || !view || !panel || !panel.panelSettings || !panel.visualTreeAsset ||
                !portalShader || !audioSource || rooms == null || rooms.Length != PortalFlow.RoomCount)
            {
                throw new System.InvalidOperationException("Gate Relay のシーン参照が不足しています。");
            }

            settings.Validate();
            for (var i = 0; i < rooms.Length; i++)
            {
                var room = rooms[i];
                var needsCrate = i == 1 || i == 4;
                if (!room || !room.Spawn || !room.Goal || !room.Goal.isTrigger ||
                    (needsCrate && (!room.Crate || !room.Crate.GetComponent<BoxCollider>() ||
                        !room.Pad || !room.Pad.isTrigger || !room.Gate || !room.Gate.GetComponent<Collider>())) ||
                    (!needsCrate && (room.Crate || room.Pad || room.Gate)))
                {
                    throw new System.InvalidOperationException($"区画 {i + 1} の参照が不正です。");
                }

                var surfaces = room.GetComponentsInChildren<PortalSurface>(true);
                if (surfaces.Length < 2 || System.Array.Exists(surfaces, surface =>
                    !surface.Backing || surface.Backing.gameObject.layer != PortalMotion.SolidLayer ||
                    surface.Bounds.x < settings.Aperture.x || surface.Bounds.y < settings.Aperture.y))
                {
                    throw new System.InvalidOperationException($"区画 {i + 1} の設置面が不正です。");
                }

                for (var previous = 0; previous < i; previous++)
                {
                    if (rooms[previous] == room)
                    {
                        throw new System.InvalidOperationException($"区画 {i + 1} が重複しています。");
                    }
                }
            }
        }

        private void Awake()
        {
            ValidateConfiguration();
            queueTickInput = actions.Enqueue;
            previewInput = input => previewRotation = LookRotation(previewRotation, input.Look);
            playTick = PlayTick;
            var proxy = new GameObject("Player collision capsule") { layer = PortalMotion.PlayerLayer };
            proxy.transform.SetParent(transform);
            var capsule = proxy.AddComponent<CapsuleCollider>();
            capsule.radius = PortalMotion.BodyRadius;
            capsule.height = 2 * PortalMotion.BodyHalfHeight;
            player.Shape = capsule;
            motion = new(portals, settings);
            views = new(view, portalShader, settings);
            crateStarts = new Vector3[rooms.Length];
            for (var i = 0; i < rooms.Length; i++)
            {
                if (rooms[i].Crate)
                {
                    crateStarts[i] = rooms[i].Crate.position;
                }
            }

            if (!AudioPolicy.ShouldMute)
            {
                tone = AudioClip.Create("Portal signal", 5760, 1, 48000, false);
                var samples = new float[tone.samples];
                for (var i = 0; i < samples.Length; i++)
                {
                    samples[i] = 0.14f * Mathf.Sin(i * (2 * Mathf.PI * 620 / 48000)) * (1f - (float)i / samples.Length);
                }

                tone.SetData(samples, 0);
            }

            ResetRoom();
            panel.RegisterUIReloadCallback(OnHudReload);
        }

        private void OnHudReload(PanelRenderer renderer, VisualElement root, int version)
        {
            display = new(root, Activate, ReturnToTitle);
            DrawHud();
        }

        private void Activate()
        {
            if (!AcceptMenuInput())
            {
                return;
            }

            if (flow.Screen == PortalScreen.Paused)
            {
                flow.Resume();
                FlushInput();
                LockPointer();
            }
            else
            {
                StartRun();
            }
        }

        private bool AcceptMenuInput() =>
            focused && Time.frameCount > ignoreUntilFrame && !EvidenceCapture.IsRunning;

        private void ReturnToTitle()
        {
            if (AcceptMenuInput() && flow.ReturnToTitle())
            {
                TickCount = 0;
                RejectedInputs = 0;
                droppedPlayTickTime = 0;
                ResetRoom();
                LockPointer();
                DrawHud();
            }
        }

        public void StartRun()
        {
            if (flow.Start())
            {
                TickCount = 0;
                RejectedInputs = 0;
                droppedPlayTickTime = 0;
                ResetRoom();
                LockPointer();
            }
        }

        private void LockPointer()
        {
            var locked = flow.IsActive && focused && !Manual &&
                !Application.isBatchMode && !EvidenceCapture.IsRunning;
            Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible = !locked;
        }

        private void ResetRoom()
        {
            for (var i = 0; i < rooms.Length; i++)
            {
                rooms[i].gameObject.SetActive(i == flow.Room);
            }

            portals[0] = portals[1] = null;
            views.UpdatePortals(portals);
            holding = false;
            ResetBody(player, Room.Spawn.position, Room.Spawn.rotation);
            player.Shape.transform.position = player.Position;
            crate.Shape = Room.Crate ? Room.Crate.GetComponent<Collider>() : null;
            crate.LockedOpening = null;
            if (Room.Crate)
            {
                ResetBody(crate, crateStarts[flow.Room], Quaternion.identity);
                SyncCrate();
            }

            if (Room.Gate)
            {
                Room.Gate.gameObject.SetActive(true);
            }

            Physics.SyncTransforms();
            feedback = "";
            feedbackTime = 0;
            FlushInput();
            UpdateCamera();
        }

        private static void ResetBody(PortalMotion.Body body, Vector3 position, Quaternion rotation)
        {
            body.Position = position;
            body.Rotation = rotation;
            body.Velocity = body.Spin = Vector3.zero;
            body.LockedOpening = null;
            body.Crossings = 0;
            body.Grounded = false;
        }

        private void FlushInput()
        {
            actions.Clear();
            flow.ResetClock();
            var keyboard = Keyboard.current;
            timeline.Reset(InputState.currentTime, keyboard?.dKey.isPressed == true,
                keyboard?.aKey.isPressed == true, keyboard?.wKey.isPressed == true, keyboard?.sKey.isPressed == true);
            inputEpoch++;
        }

        private void OnEnable() => InputSystem.onEvent += ReadInputEvent;
        private void OnDisable() => InputSystem.onEvent -= ReadInputEvent;

        private void ReadInputEvent(InputEventPtr inputEvent, InputDevice device)
        {
            if (Manual || EvidenceCapture.IsRunning || !focused ||
                Time.frameCount <= ignoreUntilFrame || flow.Screen != PortalScreen.Playing)
            {
                return;
            }

            if (device is Keyboard keyboard)
            {
                ReadMovement(keyboard.dKey, MovementKey.Right, inputEvent);
                ReadMovement(keyboard.aKey, MovementKey.Left, inputEvent);
                ReadMovement(keyboard.wKey, MovementKey.Forward, inputEvent);
                ReadMovement(keyboard.sKey, MovementKey.Back, inputEvent);
                ReadAction(keyboard.spaceKey, Action.Jump, inputEvent);
                ReadAction(keyboard.eKey, Action.Carry, inputEvent);
                ReadAction(keyboard.rKey, Action.Reset, inputEvent);
            }
            else if (device is Mouse mouse)
            {
                ReadAction(mouse.leftButton, Action.Blue, inputEvent);
                ReadAction(mouse.rightButton, Action.Orange, inputEvent);
                if (mouse.delta.ReadValueFromEvent(inputEvent, out var delta) && delta != Vector2.zero)
                {
                    timeline.Command(inputEvent.time, (Action.Look, default, delta * settings.MouseSensitivity),
                        keepWhenSkipping: true);
                }
            }
        }

        private void ReadMovement(ButtonControl control, MovementKey key, InputEventPtr inputEvent)
        {
            if (control.ReadValueFromEvent(inputEvent, out var value) && (value >= 0.5f) != control.isPressed)
            {
                timeline.Move(inputEvent.time, key, value >= 0.5f);
            }
        }

        private void ReadAction(ButtonControl control, Action action, InputEventPtr inputEvent)
        {
            if (control.ReadValueFromEvent(inputEvent, out var value) && value >= 0.5f && !control.isPressed &&
                !timeline.Command(inputEvent.time, (action, VisibleAim(), default)))
            {
                RejectedInputs++;
            }
        }

        private Ray VisibleAim() => new(view.transform.position, view.transform.forward);

        private bool PlayTick(int x, int y)
        {
            Step(new Vector2(x, y));
            return flow.Screen == PortalScreen.Playing && inputEpoch == frameEpoch;
        }

        private void Update()
        {
            if (!Manual && !EvidenceCapture.IsRunning && focused && Time.frameCount > ignoreUntilFrame)
            {
                ReadControls();
            }

            DrawHud();
        }

        private void LateUpdate()
        {
            views.Render(portals);
        }

        private void ReadControls()
        {
            var keyboard = Keyboard.current;
            if (keyboard == null)
            {
                return;
            }

            if (keyboard.escapeKey.wasPressedThisFrame)
            {
                if (flow.IsActive)
                {
                    flow.Pause();
                    FlushInput();
                    LockPointer();
                }
                else if (flow.Screen == PortalScreen.Paused)
                {
                    Activate();
                }

                return;
            }

            if (!flow.IsActive)
            {
                if (keyboard.enterKey.wasPressedThisFrame)
                {
                    Activate();
                }

                return;
            }

            var screen = flow.Screen;
            if (screen != PortalScreen.Playing)
            {
                var transitionTicks = flow.Advance(Time.unscaledDeltaTime);
                for (var i = 0; i < transitionTicks && flow.Screen == screen && flow.IsActive; i++)
                {
                    Step(Vector2.zero);
                }

                return;
            }

            frameEpoch = inputEpoch;
            var now = InputState.currentTime;
            droppedPlayTickTime += timeline.Advance(now, queueTickInput, playTick);
            if (flow.Screen == PortalScreen.Playing)
            {
                previewRotation = player.Rotation;
                timeline.Preview(now, previewInput);
                view.transform.SetPositionAndRotation(EyePosition, previewRotation);
            }
        }

        public void OnApplicationFocus(bool value)
        {
            if (EvidenceCapture.IsRunning || Manual)
            {
                return;
            }

            focused = value;
            ignoreUntilFrame = Time.frameCount + 1;
            FlushInput();
            if (!value)
            {
                flow.Pause();
            }

            LockPointer();
        }

        internal void AimAt(Vector3 target)
        {
            var direction = (target - EyePosition).normalized;
            var up = Mathf.Abs(direction.y) > 0.999f ? Vector3.forward : Vector3.up;
            player.Rotation = Quaternion.LookRotation(direction, up);
            UpdateCamera();
        }

        internal void Command(Action action) => actions.Enqueue((action, VisibleAim(), default));

        private Vector3 EyePosition => player.Position + Vector3.up * Eye;

        private static Vector3 Heading(Quaternion rotation)
        {
            var forward = rotation * Vector3.forward;
            var flat = Vector3.ProjectOnPlane(forward, Vector3.up);
            return flat.sqrMagnitude >= 1e-6f
                ? flat.normalized
                : -Mathf.Sign(forward.y) * Vector3.ProjectOnPlane(rotation * Vector3.up, Vector3.up).normalized;
        }

        private static Quaternion LookRotation(Quaternion rotation, Vector2 look)
        {
            var forward = rotation * Vector3.forward;
            var flat = Heading(rotation);
            var pitch = -Mathf.Asin(Mathf.Clamp(forward.y, -1, 1)) * Mathf.Rad2Deg;
            var yaw = Quaternion.AngleAxis(look.x, Vector3.up) * Quaternion.LookRotation(flat, Vector3.up);
            return yaw * Quaternion.Euler(Mathf.Clamp(pitch - look.y, -88, 88), 0, 0);
        }

        internal void Step(Vector2 input)
        {
            if (flow.Screen != PortalScreen.Playing)
            {
                var screen = flow.Screen;
                var room = flow.Room;
                flow.StepTransition();
                if (room != flow.Room)
                {
                    ResetRoom();
                }
                else if (screen != flow.Screen)
                {
                    FlushInput();
                    LockPointer();
                }

                return;
            }

            TickCount++;
            feedbackTime -= PortalFlow.TickSeconds;
            var jump = false;
            while (actions.Count != 0)
            {
                var command = actions.Dequeue();
                switch (command.Kind)
                {
                    case Action.Blue: Fire(0, command.Aim); break;
                    case Action.Orange: Fire(1, command.Aim); break;
                    case Action.Carry: ToggleCarry(command.Aim); break;
                    case Action.Jump: jump = true; break;
                    case Action.Reset: ResetRoom(); return;
                    case Action.Look: player.Rotation = LookRotation(player.Rotation, command.Look); break;
                }
            }

            var mask = holding ? PortalMotion.World : PortalMotion.WorldAndCrate;
            var grounded = player.Grounded || motion.Ground(player, mask);
            var flat = Heading(player.Rotation);
            var wish = Vector3.ClampMagnitude(flat * input.y + Vector3.Cross(Vector3.up, flat) * input.x, 1);
            var horizontal = Vector3.ProjectOnPlane(player.Velocity, Vector3.up);
            if (grounded)
            {
                var walking = wish * settings.WalkSpeed;
                horizontal = horizontal.sqrMagnitude > settings.WalkSpeed * settings.WalkSpeed + 0.0001f
                    ? Vector3.MoveTowards(horizontal, walking, 12 * PortalFlow.TickSeconds)
                    : walking;
            }
            else if (horizontal.magnitude <= settings.WalkSpeed + 0.0001f)
            {
                horizontal = Vector3.MoveTowards(horizontal, wish * settings.WalkSpeed, 5 * PortalFlow.TickSeconds);
            }

            var vertical = jump && grounded ? settings.JumpSpeed : player.Velocity.y;
            player.Velocity = horizontal + Vector3.up * Mathf.Max(-32, vertical - settings.Gravity * PortalFlow.TickSeconds);
            var crossings = player.Crossings;
            motion.Move(player, player.Velocity * PortalFlow.TickSeconds, mask, holding ? crate : null);
            if (player.Crossings != crossings)
            {
                Message(System.FormattableString.Invariant($"転送  {player.Velocity.magnitude:F1} m/s"));
            }
            player.Shape.transform.position = player.Position;
            Physics.SyncTransforms();
            if (Room.Crate)
            {
                StepCrate();
            }

            if (player.Position.y < Room.ResetHeight || (Room.Crate && crate.Position.y < Room.ResetHeight))
            {
                ResetRoom();
                Message("部屋を初期化しました");
                return;
            }

            if (GateOpen && Room.Goal.bounds.Contains(player.Position))
            {
                flow.ClearRoom();
                FlushInput();
                if (tone)
                {
                    audioSource.pitch = 1.38f;
                    audioSource.PlayOneShot(tone, settings.Volume);
                }
            }

            UpdateCamera();
        }

        private void Fire(int index, Ray aim)
        {
            if (!Physics.Raycast(aim, out var hit, ShotRange,
                    holding ? PortalMotion.World : PortalMotion.WorldAndCrate, QueryTriggerInteraction.Ignore) ||
                !hit.collider.TryGetComponent<PortalSurface>(out var surface) ||
                Vector3.Dot(hit.normal, surface.Normal) < 0.99f)
            {
                Message("白い設置面を狙ってください");
                return;
            }

            var face = new PlacedPortal(surface, surface.Center);
            Vector2 InFace(Vector3 point)
            {
                var value = face.Frame.Local(point.Numeric());
                return new Vector2(value.X, value.Y);
            }

            var other = portals[1 - index];
            var aperture = settings.Aperture;
            var center = InFace(hit.point);
            if (surface.AlignToFloor &&
                Mathf.Abs(center.y) <= surface.Bounds.y - aperture.y + 0.30f)
            {
                center.y = aperture.y - surface.Bounds.y;
            }
            var opposite = other.HasValue && other.Value.Surface == surface ? InFace(other.Value.Center) : (Vector2?)null;
            if (!PortalRules.CanPlace(center.Numeric(), aperture.Numeric(), surface.Bounds.Numeric(), opposite?.Numeric()))
            {
                Message("開口の余白が足りません");
                return;
            }

            var world = surface.Center + face.Rotation * new Vector3(center.x, center.y, 0);
            if (player.LockedOpening == index || crate.LockedOpening == index)
            {
                Message("開口から離れてください");
                return;
            }

            portals[index] = new PlacedPortal(surface, world);
            views.UpdatePortals(portals);
            Message(index == 0 ? "青を設置" : "橙を設置");
            if (tone)
            {
                audioSource.pitch = index == 0 ? 1f : 0.76f;
                audioSource.PlayOneShot(tone, settings.Volume);
            }
        }

        private void ToggleCarry(Ray aim)
        {
            if (!Room.Crate)
            {
                return;
            }

            if (holding)
            {
                var forward = aim.direction;
                var drop = crate.Position;
                if (!motion.IsFree(false, drop, crate.Rotation, PortalMotion.World) ||
                    PortalMotion.ShapesOverlap(player, player.Position, crate, drop, crate.Rotation))
                {
                    Message("箱を置く空間がありません");
                    return;
                }

                holding = false;
                crate.Velocity = player.Velocity + forward * 2;
                SyncCrate();
                return;
            }

            var delta = crate.Position - aim.origin;
            if (delta.sqrMagnitude <= 3.4f * 3.4f &&
                Vector3.Dot(delta.normalized, aim.direction) > 0.68f &&
                !Physics.Raycast(aim.origin, delta.normalized, delta.magnitude, PortalMotion.World, QueryTriggerInteraction.Ignore))
            {
                holding = true;
                crate.Velocity = crate.Spin = Vector3.zero;
                SyncCrate();
            }
        }

        private void StepCrate()
        {
            if (holding)
            {
                var target = EyePosition + player.Rotation * Vector3.forward * 1.05f - Vector3.up * 0.30f;
                var offset = target - crate.Position;
                motion.Move(crate, Vector3.ClampMagnitude(offset, 0.4f), PortalMotion.WorldAndPlayer, allowWarp: false);
            }
            else
            {
                crate.Velocity += Vector3.down * (settings.Gravity * PortalFlow.TickSeconds);
                crate.Velocity.y = Mathf.Max(crate.Velocity.y, -32);
                motion.Move(crate, crate.Velocity * PortalFlow.TickSeconds, PortalMotion.WorldAndPlayer);
                if (crate.Grounded)
                {
                    crate.Velocity = Vector3.MoveTowards(crate.Velocity, Vector3.zero, 5 * PortalFlow.TickSeconds);
                }
            }

            SyncCrate();
            if (Room.Gate)
            {
                var onPad = !holding && Room.Pad.bounds.Contains(crate.Position) &&
                    crate.Velocity.sqrMagnitude < 0.25f;
                Room.Gate.gameObject.SetActive(!onPad);
                Physics.SyncTransforms();
            }
        }

        private void SyncCrate()
        {
            Room.Crate.SetPositionAndRotation(crate.Position, crate.Rotation);
            Room.Crate.GetComponent<Collider>().enabled = !holding;
            Physics.SyncTransforms();
        }

        private void Message(string value)
        {
            feedback = value;
            feedbackTime = 1.45f;
        }

        private void UpdateCamera() => view.transform.SetPositionAndRotation(EyePosition, player.Rotation);

        private void DrawHud() =>
            display?.Show(flow.Screen, flow.Room, Room, HasPortal(0), HasPortal(1), GateOpen,
                feedbackTime > 0 ? feedback : "");

        private void OnDestroy()
        {
            views?.Dispose();
            if (tone)
            {
                Destroy(tone);
            }

            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }
    }
}
