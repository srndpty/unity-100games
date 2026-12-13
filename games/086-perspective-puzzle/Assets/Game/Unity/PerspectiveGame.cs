using System.Collections.Generic;
using Game.App;
using Game.Core;
using Game.Unity.Evidence;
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
    /// 位置は Tick の値、視点（と持っている箱のプレビュー）は描画フレームの値を使う。
    /// </summary>
    public sealed class PerspectiveGame : MonoBehaviour
    {
        /// <summary>HUD の字体。Windows に標準で入っている日本語の UD ゴシックを実行時に読む（ファイルは同梱しない）。</summary>
        internal const string FontFamily = "BIZ UDPGothic";

        /// <summary>知らせを出しておく Tick 数。</summary>
        internal const int FeedbackTicks = 120;

        [SerializeField] private PerspectiveSettings settings;
        [SerializeField] private RoomView[] rooms;
        [SerializeField] private Camera view;
        [SerializeField] private PanelRenderer panel;
        [SerializeField] private AudioSource audioSource;
        [SerializeField] private Material boxPaint;
        [SerializeField] private Material heldPaint;
        [SerializeField] private Material blockedPaint;
        private readonly List<ActionResult> results = new();
        private PerspectiveFlow flow;
        private PerspectiveConfig rules;
        private PerspectiveHud display;
        private Vector2 lookRemainder;
        private bool focused = true;
        private int ignoreUntilFrame;
        private string feedback = "";
        private long feedbackUntil;
        private int shownRoom = -1;
        private PerspectiveScreen lastScreen;
        private AudioClip tone;
        private FontAsset font;

        internal PerspectiveFlow Flow => flow;

        internal Camera View => view;

        internal PerspectiveHud Hud => display;

        internal RoomView ActiveRoom => rooms[flow.RoomIndex];

        internal PerspectiveSettings Settings => settings;

        /// <summary>撮影・テストが Tick を直接進めるとき、時計と人の入力を止める。</summary>
        internal bool Manual { get; set; }

        /// <summary>今描いている持っている箱の姿勢（持っていなければ null）。</summary>
        internal HoldPose? Preview { get; private set; }

        /// <summary>HUD に当てた字体（OS に無ければ null で、Unity の既定の字体のまま）。</summary>
        internal FontAsset Font => font;

        internal string Feedback => flow != null && flow.Ticks < feedbackUntil ? feedback : "";

        internal int Rejected { get; private set; }

        public void Configure(PerspectiveSettings tuning, RoomView[] views, Camera camera, PanelRenderer renderer,
            AudioSource sound, Material box, Material held, Material blocked)
        {
            settings = tuning;
            rooms = views;
            view = camera;
            panel = renderer;
            audioSource = sound;
            boxPaint = box;
            heldPaint = held;
            blockedPaint = blocked;
        }

        /// <summary>シーンの参照と Prefab の部品を Core の定義と照合する。</summary>
        public void ValidateConfiguration()
        {
            if (!settings || !view || !panel || !panel.panelSettings || !panel.visualTreeAsset || !audioSource ||
                !boxPaint || !heldPaint || !blockedPaint || rooms == null || rooms.Length != RoomCatalog.Count)
            {
                throw new System.InvalidOperationException("Scale Atelier のシーン参照が不足しています。");
            }

            settings.Validate();
            for (var i = 0; i < rooms.Length; i++)
            {
                if (!rooms[i])
                {
                    throw new System.InvalidOperationException($"区画 {i + 1} の Prefab がありません。");
                }

                var mismatch = rooms[i].Mismatch(RoomCatalog.Rooms[i]);
                if (mismatch != null)
                {
                    throw new System.InvalidOperationException($"区画 {i + 1}：{mismatch}");
                }

                if (rooms[i].transform.position != RoomLayout.Origin(i) || rooms[i].transform.rotation != Quaternion.identity)
                {
                    throw new System.InvalidOperationException($"区画 {i + 1} の置き場所が違います。");
                }
            }
        }

        private void Awake()
        {
            ValidateConfiguration();
            rules = settings.Rules;
            flow = new(rules);
            view.fieldOfView = settings.FieldOfView;
            if (!AudioPolicy.ShouldMute)
            {
                tone = AudioClip.Create("Atelier tone", 4800, 1, 48000, false);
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

            lastScreen = flow.Screen;
            Render();
            panel.RegisterUIReloadCallback(OnHudReload);
        }

        private void OnHudReload(PanelRenderer renderer, VisualElement root, int version)
        {
            if (font)
            {
                root.style.unityFontDefinition = FontDefinition.FromSDFFont(font);
            }

            display = new(root, Activate, ReturnToTitle, ToggleHint);
            Render();
        }

        private void OnEnable() => InputSystem.onEvent += ReadInputEvent;

        private void OnDisable() => InputSystem.onEvent -= ReadInputEvent;

        private bool AcceptInput => !Manual && !EvidenceCapture.IsRunning && focused && Time.frameCount > ignoreUntilFrame;

        private void ReadInputEvent(InputEventPtr inputEvent, InputDevice device)
        {
            if (!AcceptInput || !flow.IsRunning)
            {
                return;
            }

            if (device is Keyboard keyboard)
            {
                ReadMove(keyboard.dKey, MoveKey.Right, inputEvent);
                ReadMove(keyboard.aKey, MoveKey.Left, inputEvent);
                ReadMove(keyboard.wKey, MoveKey.Forward, inputEvent);
                ReadMove(keyboard.sKey, MoveKey.Back, inputEvent);
                ReadIntent(keyboard.spaceKey, IntentKind.Jump, inputEvent);
                ReadIntent(keyboard.eKey, IntentKind.Use, inputEvent);
                ReadIntent(keyboard.rKey, IntentKind.Reset, inputEvent);
            }
            else if (device is Mouse mouse)
            {
                ReadIntent(mouse.leftButton, IntentKind.Use, inputEvent);
                if (flow.IsPlaying && mouse.delta.ReadValueFromEvent(inputEvent, out var delta))
                {
                    Look(inputEvent.time, delta);
                }
            }
        }

        private void ReadMove(ButtonControl control, MoveKey key, InputEventPtr inputEvent)
        {
            if (control.ReadValueFromEvent(inputEvent, out var value) && (value >= 0.5f) != control.isPressed)
            {
                flow.Move(inputEvent.time, key, value >= 0.5f);
            }
        }

        private void ReadIntent(ButtonControl control, IntentKind kind, InputEventPtr inputEvent)
        {
            // 掴む・離すは、押した時点で画面に見えている視点を持つ。
            if (control.ReadValueFromEvent(inputEvent, out var value) && value >= 0.5f && !control.isPressed &&
                !flow.Intend(inputEvent.time, new(kind, flow.Yaw, flow.Pitch)))
            {
                Rejected++;
            }
        }

        private void Update()
        {
            if (AcceptInput)
            {
                ReadControls();
            }

            Render();
        }

        private void ReadControls()
        {
            var keyboard = Keyboard.current;
            var now = InputState.currentTime;
            if (keyboard != null && keyboard.escapeKey.wasPressedThisFrame)
            {
                if (flow.Paused)
                {
                    flow.Resume(now);
                }
                else
                {
                    flow.Pause();
                }

                lookRemainder = Vector2.zero;
                LockPointer();
                return;
            }

            if (keyboard != null && keyboard.hKey.wasPressedThisFrame)
            {
                flow.ToggleHint();
            }

            if (keyboard != null && (keyboard.enterKey.wasPressedThisFrame || keyboard.numpadEnterKey.wasPressedThisFrame) &&
                !flow.IsPlaying)
            {
                Activate();
                return;
            }

            if (!flow.IsPlaying)
            {
                lookRemainder = Vector2.zero;
            }

            flow.Advance(now);
        }

        /// <summary>
        /// マウスの動き（入力の出来事 1 つ分）を時刻付きで視点に足す。見えている視点はすぐ回り、歩く向きにはその時刻を含む Tick から効く。
        /// 角度の単位に満たない端数は持ち越す。
        /// </summary>
        private void Look(double time, Vector2 delta)
        {
            var degrees = (delta * settings.MouseSensitivity) + lookRemainder;
            var yaw = ViewAngle.Degrees(degrees.x);
            var pitch = ViewAngle.Degrees(degrees.y);
            lookRemainder = degrees - new Vector2(
                (float)ViewAngle.ToDegreesExact(yaw), (float)ViewAngle.ToDegreesExact(pitch));
            flow.Look(time, yaw, pitch);
        }

        internal void Activate()
        {
            if (!Manual && (!focused || Time.frameCount <= ignoreUntilFrame || EvidenceCapture.IsRunning))
            {
                return;
            }

            flow.Confirm(InputState.currentTime);
            lookRemainder = Vector2.zero;
            LockPointer();
            Render();
        }

        internal void ToggleHint()
        {
            if (!Manual && (!focused || Time.frameCount <= ignoreUntilFrame || EvidenceCapture.IsRunning))
            {
                return;
            }

            flow.ToggleHint();
            Render();
        }

        internal void ReturnToTitle()
        {
            if (!Manual && (!focused || Time.frameCount <= ignoreUntilFrame || EvidenceCapture.IsRunning))
            {
                return;
            }

            if (flow.ReturnToTitle())
            {
                feedback = "";
                LockPointer();
                Render();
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
            lookRemainder = Vector2.zero;
            if (!value)
            {
                flow?.LoseFocus();
            }

            LockPointer();
        }

        private void LockPointer()
        {
            var locked = flow.IsPlaying && focused && !Manual && !Application.isBatchMode && !EvidenceCapture.IsRunning;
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

            TakeEvents();
            if (shownRoom != flow.RoomIndex)
            {
                shownRoom = flow.RoomIndex;
                for (var i = 0; i < rooms.Length; i++)
                {
                    rooms[i].gameObject.SetActive(i == shownRoom);
                }
            }

            var room = ActiveRoom;
            var origin = RoomLayout.Origin(flow.RoomIndex);
            var state = flow.Room;
            Preview = null;
            var target = false;
            var holdHalf = 0;
            if (state == null)
            {
                // タイトルは区画の定義そのものを描く（前の試合の状態を残さない）。
                var definition = flow.CurrentDefinition;
                for (var i = 0; i < room.BoxCount; i++)
                {
                    room.Box(i).gameObject.SetActive(true);
                    Show(room.Box(i), definition.Boxes[i].Box, boxPaint);
                }

                for (var i = 0; i < definition.Doors.Count; i++)
                {
                    room.Door(i).gameObject.SetActive(true);
                }

                var eye = definition.Start + new Vec3i(0, rules.EyeHeight, 0);
                view.transform.SetPositionAndRotation(origin + RoomLayout.Point(eye), RoomLayout.View(definition.StartYaw, 0));
            }
            else
            {
                for (var i = 0; i < room.BoxCount; i++)
                {
                    if (i == state.Held)
                    {
                        var pose = state.SolveHold(flow.Yaw, flow.Pitch);
                        Preview = pose;
                        var shown = pose.IsOk ? pose.Box : state.BoxAt(i);
                        holdHalf = shown.Size.X / 2;
                        room.Box(i).gameObject.SetActive(true);
                        Show(room.Box(i), shown, pose.IsOk ? heldPaint : blockedPaint);
                    }
                    else
                    {
                        room.Box(i).gameObject.SetActive(!state.IsLost(i));
                        Show(room.Box(i), state.BoxAt(i), boxPaint);
                    }
                }

                for (var i = 0; i < state.Definition.Doors.Count; i++)
                {
                    room.Door(i).gameObject.SetActive(!state.IsDoorOpen(i));
                }

                view.transform.SetPositionAndRotation(origin + RoomLayout.Point(state.Eye), RoomLayout.View(flow.Yaw, flow.Pitch));
                target = state.Held < 0 && flow.IsPlaying && state.Pick(flow.Yaw, flow.Pitch) >= 0;
            }

            display?.Show(new HudState
            {
                Screen = flow.Screen,
                Paused = flow.Paused,
                Room = flow.RoomIndex,
                Match = flow.Match,
                Holding = Preview.HasValue,
                Hold = Preview?.Status ?? HoldStatus.Ok,
                HoldHalf = holdHalf,
                HoldDistance = Preview?.Distance ?? 0,
                Target = target,
                HintVisible = flow.HintVisible,
                Feedback = Feedback,
            }, RoomCatalog.Rooms, flow.Records);
        }

        private static void Show(Transform part, Box3i box, Material paint)
        {
            RoomLayout.Place(part, box);
            var renderer = part.GetComponent<MeshRenderer>();
            if (renderer.sharedMaterial != paint)
            {
                renderer.sharedMaterial = paint;
            }
        }

        /// <summary>Tick で起きた出来事（掴む・離すの結果、区画の通過・失敗）から知らせと音を出す。</summary>
        private void TakeEvents()
        {
            results.Clear();
            flow.TakeResults(results);
            foreach (var result in results)
            {
                if (result.Accepted)
                {
                    Play(result.Kind == ActionKind.Grab ? 1.25f : 0.9f);
                    feedback = "";
                }
                else
                {
                    var text = PerspectiveHud.Refusal(result.Refusal);
                    if (text.Length != 0)
                    {
                        feedback = text;
                        feedbackUntil = flow.Ticks + FeedbackTicks;
                        Play(0.55f);
                    }
                }
            }

            if (flow.Screen != lastScreen)
            {
                if (flow.Screen == PerspectiveScreen.RoomClear)
                {
                    Play(1.6f);
                }
                else if (flow.Screen == PerspectiveScreen.RoomFailed)
                {
                    Play(0.45f);
                }

                if (flow.Screen != PerspectiveScreen.Playing)
                {
                    feedback = "";
                }

                lastScreen = flow.Screen;
                LockPointer();
            }
        }

        private void Play(float pitch)
        {
            if (tone)
            {
                audioSource.pitch = pitch;
                audioSource.PlayOneShot(tone, settings.Volume);
            }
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
