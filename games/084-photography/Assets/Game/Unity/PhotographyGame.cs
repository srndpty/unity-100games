using System;
using Game.App;
using Game.Core;
using Game.Unity.Evidence;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using Cursor = UnityEngine.Cursor;

namespace Game.Unity
{
    public sealed class PhotographyGame : MonoBehaviour
    {
        public const int OccluderLayer = 8;
        public const float CameraHeight = 2.6f;
        private const float Aspect = 16f / 9f;

        [SerializeField] private PhotographySettings settings;
        [SerializeField] private Camera view;
        [SerializeField] private PanelRenderer panel;
        [SerializeField] private PhotoSubject[] subjects;
        [SerializeField] private AudioSource sound;
        [SerializeField] private LayerMask blockers;

        private readonly PhotoImages images = new();
        private readonly PhotoScore?[] scores = new PhotoScore?[PhotoAlbum.SpeciesCount];
        private PhotoFlow flow;
        private PhotoHud hud;
        private AudioClip shutter;
        private Vector2 aim;
        private Vector2 pendingAim;
        private int zoom;
        private int pendingZoom;
        internal Func<Camera, Texture2D> RenderPhoto { get; set; } = PhotoImages.Take;
        internal int ImageCount => images.Count;
        private bool focused = true;
        private int ignoreUntilFrame;
        private string feedback = string.Empty;

        public PhotoFlow Flow => flow;
        public Camera View => view;
        public int CourseTicks => settings.courseSeconds * PhotoFlow.TickRate;
        public int SurveyTick(int id) => Mathf.RoundToInt(
            (subjects[id].transform.position.z - 8.8f) / settings.speed * PhotoFlow.TickRate);
        public bool HudReady => hud != null;
        public PhotoSubject Subject(int id) => subjects[id];

        public void Configure(PhotographySettings tuning, Camera camera, PanelRenderer renderer,
            PhotoSubject[] animals, AudioSource audio, LayerMask occluders)
        {
            settings = tuning;
            view = camera;
            panel = renderer;
            subjects = animals;
            sound = audio;
            blockers = occluders;
        }

        public void ValidateScene()
        {
            if (!settings || !view || !view.enabled || view.orthographic || !panel || !panel.panelSettings
                || !panel.visualTreeAsset || !sound || !GetComponent<PhotographyCapture>()
                || blockers.value != (1 << OccluderLayer) || (view.cullingMask & blockers.value) == 0
                || subjects == null || subjects.Length != PhotoAlbum.SpeciesCount)
            {
                throw new InvalidOperationException("設定、カメラ、HUD、撮影用レイヤーまたは被写体の接続が不正です。");
            }

            settings.Validate();
            var tree = panel.visualTreeAsset.CloneTree();
            if (tree.Q("course") == null || tree.Q("menu") == null || tree.Q<Label>("time") == null
                || tree.Q<Label>("exposure") == null || tree.Q<Label>("message") == null)
            {
                throw new InvalidOperationException("HUDの必須要素がありません。");
            }

            var assigned = new System.Collections.Generic.HashSet<PhotoSubject>();
            var lastTick = 0;
            for (var id = 0; id < subjects.Length; id++)
            {
                var subject = subjects[id];
                if (!subject || !assigned.Add(subject) || subject.gameObject.scene != gameObject.scene
                    || !subject.Head || !subject.Head.IsChildOf(subject.transform)
                    || subject.Samples == null || subject.Samples.Length != PhotoScoring.SampleCount)
                {
                    throw new InvalidOperationException($"被写体 {id} の参照または基準点が不正です。");
                }

                var points = new System.Collections.Generic.HashSet<Transform>();
                foreach (var point in subject.Samples)
                {
                    if (!point || !point.IsChildOf(subject.transform) || !points.Add(point))
                    {
                        throw new InvalidOperationException($"被写体 {id} の基準点に欠落または重複があります。");
                    }
                }

                var tick = SurveyTick(id);
                if (tick <= lastTick || tick + (id == 0 ? 50 : 0) > CourseTicks)
                {
                    throw new InvalidOperationException($"被写体 {id} の撮影地点が走行区間の外にあります。");
                }

                lastTick = tick;
            }
        }

        public void ValidateSurveyViews()
        {
            ValidateScene();
            var originalPosition = view.transform.position;
            var originalRotation = view.transform.rotation;
            var originalFov = view.fieldOfView;
            var originalAspect = view.aspect;
            try
            {
                view.aspect = Aspect;
                view.fieldOfView = settings.fieldsOfView[0];
                Physics.SyncTransforms();
                for (var id = 0; id < subjects.Length; id++)
                {
                    var position = new Vector3(0, CameraHeight, settings.speed * SurveyTick(id) / PhotoFlow.TickRate);
                    view.transform.SetPositionAndRotation(position, Quaternion.LookRotation(subjects[id].Center - position));
                    if (Observe(id).Visible == 0)
                    {
                        throw new InvalidOperationException($"被写体 {id} は標準画角で撮影できません。");
                    }
                }
            }
            finally
            {
                view.transform.SetPositionAndRotation(originalPosition, originalRotation);
                view.fieldOfView = originalFov;
                view.aspect = originalAspect;
            }
        }

        private void Awake()
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            // Unity can restore the size used by a previous launch, including a capture run.
            Screen.SetResolution(1280, 720, FullScreenMode.Windowed);
#endif
            settings.Validate();
            flow = new PhotoFlow(settings.courseSeconds * PhotoFlow.TickRate);
            view.aspect = Aspect;
            shutter = AudioClip.Create("Shutter", 1320, 1, 22000, false);
            var click = new float[1320];
            for (var i = 0; i < click.Length; i++)
            {
                var envelope = 1f - i / (float)click.Length;
                click[i] = 0.27f * envelope * envelope * Mathf.Sin(i * 0.42f + i * i * 0.00014f);
            }

            shutter.SetData(click, 0);
        }

        private void Start()
        {
            ApplyPose();
            FrameCamera();
            panel.RegisterUIReloadCallback(OnHud);
        }

        private void OnHud(PanelRenderer renderer, VisualElement root, int version)
        {
            hud = new PhotoHud(root, images, AcceptHudInput, StartOrResume, ReturnToTitle, Select, Submit);
            Draw();
        }

        private void Update()
        {
            FrameCamera();
            if (EvidenceCapture.IsRunning || !focused)
            {
                return;
            }

            var keyboard = Keyboard.current;
            var mouse = Mouse.current;
            if (keyboard != null && keyboard.escapeKey.wasPressedThisFrame)
            {
                Pause();
                return;
            }

            if (keyboard != null && keyboard.enterKey.wasPressedThisFrame)
            {
                if (flow.Screen == PhotoScreen.Selection)
                {
                    Submit();
                }
                else
                {
                    StartOrResume();
                }

                return;
            }

            if (flow.Screen != PhotoScreen.Course)
            {
                return;
            }

            if (Time.frameCount > ignoreUntilFrame)
            {
                if (mouse != null)
                {
                    pendingAim += mouse.delta.ReadValue() * settings.mouseSensitivity;
                    var scroll = mouse.scroll.ReadValue().y;
                    pendingZoom = Math.Clamp(pendingZoom + Math.Sign(scroll), -2, 2);
                }

                if ((keyboard != null && keyboard.spaceKey.wasPressedThisFrame)
                    || (mouse != null && mouse.leftButton.wasPressedThisFrame))
                {
                    // Photograph the pose that was presented before applying this frame's input or ticks.
                    Expose();
                }
            }

            var screen = flow.Screen;
            flow.Advance(Time.unscaledDeltaTime, PlayTick);
            if (flow.Screen != screen)
            {
                SetCursor();
            }

            Draw();
        }

        private void PlayTick()
        {
            aim = new Vector2(Mathf.Repeat(aim.x + pendingAim.x + 180f, 360f) - 180f,
                Mathf.Clamp(aim.y - pendingAim.y, -75, 75));
            zoom = Mathf.Clamp(zoom + pendingZoom, 0, settings.fieldsOfView.Length - 1);
            ClearInput();
            ApplyPose();
        }

        public void StartOrResume()
        {
            if (!focused)
            {
                return;
            }

            var replay = flow.Screen != PhotoScreen.Paused;
            if (!flow.StartOrResume())
            {
                return;
            }

            if (replay)
            {
                images.Dispose();
                aim = Vector2.zero;
                zoom = 0;
                feedback = string.Empty;
            }

            ClearInput();
            ignoreUntilFrame = Time.frameCount + 1;
            ApplyPose();
            SetCursor();
            Draw();
        }

        public void Pause()
        {
            flow.Pause();
            ClearInput();
            SetCursor();
            Draw();
        }

        public void OnApplicationFocus(bool hasFocus)
        {
            if (EvidenceCapture.IsRunning)
            {
                return;
            }

            focused = hasFocus;
            ignoreUntilFrame = Time.frameCount + 1;
            if (!hasFocus && flow != null)
            {
                Pause();
            }
        }

        private bool AcceptHudInput() => !EvidenceCapture.IsRunning && focused && Time.frameCount > ignoreUntilFrame;

        private void ReturnToTitle()
        {
            if (flow.Screen != PhotoScreen.Paused)
            {
                return;
            }

            flow.ReturnToTitle();
            images.Dispose();
            ClearInput();
            aim = Vector2.zero;
            zoom = 0;
            ApplyPose();
            SetCursor();
            Draw();
        }

        public void Submit()
        {
            flow.Submit();
            Draw();
        }

        public void Select(int species, int? id)
        {
            if (flow.Select(species, id))
            {
                hud?.RefreshSelection(flow.Album);
            }
        }

        public void AdvanceScript(int targetTick, int? aimAt = null, bool takePhoto = false)
        {
            if (targetTick <= flow.Tick || targetTick > settings.courseSeconds * PhotoFlow.TickRate)
            {
                throw new ArgumentOutOfRangeException(nameof(targetTick));
            }

            while (flow.Screen == PhotoScreen.Course && flow.Tick < targetTick)
            {
                flow.Step(() =>
                {
                    ApplyPose();
                    if (flow.Tick == targetTick && aimAt is int species)
                    {
                        var direction = subjects[species].Center - view.transform.position;
                        var rotation = Quaternion.LookRotation(direction).eulerAngles;
                        aim = new Vector2(rotation.y, Mathf.DeltaAngle(0, rotation.x) - 5f);
                        ApplyPose();
                    }

                    if (flow.Tick == targetTick && takePhoto)
                    {
                        Expose();
                    }
                });
            }

            SetCursor();
            Draw();
        }

        public PhotoObservation Observe(int species)
        {
            return PhotoProjection.Observe(view, subjects[species], species, blockers);
        }

        private void Expose()
        {
            if (flow.Album.Exposures == PhotoAlbum.Capacity)
            {
                feedback = "Roll full";
                return;
            }

            Physics.SyncTransforms();
            for (var species = 0; species < scores.Length; species++)
            {
                scores[species] = PhotoScoring.Evaluate(Observe(species),
                    settings.nearDistance, settings.idealDistances[species], settings.farDistance);
            }

            if (flow.PrepareExposure(scores) is not PhotoAlbum.Exposure exposure)
            {
                return;
            }

            var photo = exposure.Photo;
            if (photo != null)
            {
                Texture2D texture = null;
                try
                {
                    texture = RenderPhoto(view);
                    if (!texture)
                    {
                        throw new InvalidOperationException("撮影画像を取得できませんでした。");
                    }

                    images.Add(photo.Id, texture);
                    texture = null;
                }
                catch (Exception error)
                {
                    if (texture)
                    {
                        Destroy(texture);
                    }

                    Debug.LogWarning($"写真を保存できませんでした: {error.Message}");
                    feedback = "Camera error. Try again.";
                    return;
                }
            }

            if (!flow.CommitExposure(exposure))
            {
                if (photo != null)
                {
                    images.Remove(photo.Id);
                }

                return;
            }

            feedback = photo == null ? "No subject in frame" : $"{PhotoHud.NameOf(photo.Species)} recorded";
            if (!AudioPolicy.ShouldMute)
            {
                sound.PlayOneShot(shutter, settings.shutterVolume);
            }
        }

        private void ApplyPose()
        {
            var position = new Vector3(0, CameraHeight, settings.speed * flow.Tick / PhotoFlow.TickRate);
            view.transform.SetPositionAndRotation(position, Quaternion.Euler(aim.y + 5f, aim.x, 0));
            view.fieldOfView = settings.fieldsOfView[zoom];
            for (var species = 0; species < subjects.Length; species++)
            {
                subjects[species].ApplyTick(flow.Tick, settings.activityPeriodTicks, species);
            }
        }

        private void FrameCamera()
        {
            var ratio = (float)Screen.width / Mathf.Max(1, Screen.height);
            var width = Mathf.Min(1f, Aspect / ratio);
            var height = Mathf.Min(1f, ratio / Aspect);
            view.rect = new Rect((1f - width) * 0.5f, (1f - height) * 0.5f, width, height);
        }

        private void ClearInput()
        {
            pendingAim = Vector2.zero;
            pendingZoom = 0;
        }

        private void SetCursor()
        {
            var locked = flow.Screen == PhotoScreen.Course && focused && !EvidenceCapture.IsRunning;
            Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible = !locked;
        }

        private void Draw() => hud?.Draw(flow, settings.courseSeconds, zoom, feedback);

        private void OnDestroy()
        {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            images.Dispose();
            Destroy(shutter);
        }
    }
}
