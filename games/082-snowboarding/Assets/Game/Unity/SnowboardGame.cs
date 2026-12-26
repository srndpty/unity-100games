#nullable enable
using System;
using Game.App;
using Game.Core;
using Game.Unity.Evidence;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace Game.Unity
{
    /// <summary>
    /// 082 スノーボード（SLOPE LINE）の Unity 統括コンポーネント。
    /// Input System 入力を <see cref="SnowboardFlow"/> へ渡し、3D ステージ・追従カメラ・HUD・効果音を同期する。
    /// </summary>
    public sealed class SnowboardGame : MonoBehaviour
    {
        [SerializeField]
        private SnowboardSettings? _settings;

        [SerializeField]
        private SnowboardStageView? _stage;

        [SerializeField]
        private Camera? _mainCamera;

        [SerializeField]
        private PanelRenderer? _panelRenderer;

        [SerializeField]
        private SnowboardAudio? _audio;

        private SnowboardFlow? _flow;
        private SnowboardHud? _hud;
        private Font? _uiFont;
        private bool _externalDriverActive;
        private AppScreen _shownScreen;
        private double _screenSince;
        private bool _hasFocus = true;
        private readonly System.Collections.Generic.Dictionary<Key, double> _pressedAt = new();
        private double _jumpPressedAt = double.NegativeInfinity;
        private double _playingSince;
        private double _focusedSince;
        private readonly System.Collections.Generic.List<InputAction> _timedActions = new();

        public SnowboardFlow? Flow => _flow;

        public SnowboardHud? Hud => _hud;

        public SnowboardStageView? Stage => _stage;

        public bool IsHudReady => _hud != null;

        public bool ExternalDriverActive
        {
            get => _externalDriverActive;
            set => _externalDriverActive = value;
        }

        public void ConfigureReferences(
            SnowboardSettings settings,
            SnowboardStageView stage,
            Camera mainCamera,
            PanelRenderer panelRenderer,
            SnowboardAudio audio)
        {
            _settings = settings;
            _stage = stage;
            _mainCamera = mainCamera;
            _panelRenderer = panelRenderer;
            _audio = audio;
        }

        private void Awake()
        {
            if (_settings == null)
            {
                _settings = ScriptableObject.CreateInstance<SnowboardSettings>();
            }

            _settings.Validate();
            var seed = EvidenceCapture.IsRunning ? unchecked((uint)EvidenceCapture.Seed) : unchecked((uint)Environment.TickCount);
            if (seed == 0)
            {
                seed = 82001u;
            }

            _flow = new SnowboardFlow(_settings.Config, seed);
            _audio?.Initialize(_settings.MasterVolume);
            _uiFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            if (_panelRenderer != null)
            {
                _panelRenderer.RegisterUIReloadCallback(OnUiReload);
            }

            SetupTimedInputActions();
        }

        private void OnDestroy()
        {
            for (var i = 0; i < _timedActions.Count; i++)
            {
                _timedActions[i].Disable();
                _timedActions[i].Dispose();
            }

            _timedActions.Clear();
        }

        private void Start()
        {
            SyncVisualsNow();
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            if (!_externalDriverActive && !EvidenceCapture.IsRunning)
            {
                _hasFocus = hasFocus;
                if (hasFocus) { _focusedSince = Time.realtimeSinceStartupAsDouble; }
                _flow?.SetFocus(hasFocus);
                RecordScreen();
            }
        }

        private void Update()
        {
            if (_flow == null || _externalDriverActive || EvidenceCapture.IsRunning)
            {
                return;
            }

            var now = Time.realtimeSinceStartupAsDouble;
            HandleScreenTransitions(now);

            var ticks = 0;
            if (_flow.Screen == AppScreen.Playing)
            {
                ticks = _flow.AdvanceTo(now);
            }

            if (_flow.FrameEvents.Count > 0)
            {
                _audio?.PlayEvents(_flow.FrameEvents);
            }

            _hud?.ConsumeEvents(_flow.FrameEvents, ticks);
            SyncVisualsNow();
        }

        /// <summary>証跡撮影や PlayMode テスト用：1 Tick だけ決定論的に進めて表示を同期する。</summary>
        public void StepControlled(in RiderCommand command)
        {
            if (_flow == null)
            {
                return;
            }

            _flow.StepSingleTick(command);
            _hud?.ConsumeEvents(_flow.FrameEvents, 1);
            SyncVisualsNow();
        }

        /// <summary>現在の Core 状態を 3D ステージ・カメラ・HUD へ即座に反映する（補間なし）。</summary>
        public void SyncVisualsNow()
        {
            if (_flow == null)
            {
                return;
            }

            RecordScreen();
            var run = _flow.Run;
            _stage?.Sync(run);
            SyncCamera(run);
            _hud?.Sync(_flow);
        }

        private void OnUiReload(PanelRenderer renderer, VisualElement root, int version)
        {
            _hud = new SnowboardHud(root, _uiFont, OnPrimaryButton, OnSecondaryButton);
            SyncVisualsNow();
        }

        private void OnPrimaryButton()
        {
            if (_flow == null)
            {
                return;
            }

            var now = Time.realtimeSinceStartupAsDouble;
            switch (_flow.Screen)
            {
                case AppScreen.Title:
                case AppScreen.Finished:
                    _flow.StartRun(jumpCurrentlyHeld: Keyboard.current?.spaceKey.isPressed == true);
                    _flow.SyncClock(now);
                    SyncCurrentlyPressedKeys(now);
                    break;
                case AppScreen.Paused:
                    if (_flow.TryResume())
                    {
                        _flow.SyncClock(now);
                        SyncCurrentlyPressedKeys(now);
                    }

                    break;
                default:
                    break;
            }

            SyncVisualsNow();
        }

        private void OnSecondaryButton()
        {
            if (_flow == null)
            {
                return;
            }

            _flow.ReturnToTitle();
            SyncVisualsNow();
        }

        private void SyncCamera(SnowboardRun run)
        {
            if (_mainCamera == null)
            {
                return;
            }

            var riderPos = SnowboardStageView.ToWorld(run.Position);
            if (_flow != null && _flow.Screen == AppScreen.Title)
            {
                // タイトル画面は斜面の見晴らしが良い俯瞰アングル
                _mainCamera.transform.position = riderPos + new Vector3(-7.5f, 5.2f, -10.5f);
                _mainCamera.transform.LookAt(riderPos + new Vector3(0f, -1.0f, 18f));
                return;
            }

            var airExtraHeight = run.State == RiderState.Airborne ? 1.4f : 0f;
            var speedRatio = Mathf.Clamp01(run.SpeedKmh / 100f);
            var backDist = Mathf.Lerp(7.8f, 9.4f, speedRatio);
            var height = 3.8f + airExtraHeight;

            var camPos = new Vector3(
                riderPos.x * 0.82f,
                riderPos.y + height,
                riderPos.z - backDist);
            var lookTarget = new Vector3(
                riderPos.x * 0.92f,
                riderPos.y + 0.8f - (run.State == RiderState.Airborne ? 0.6f : 0f),
                riderPos.z + 10.0f);

            _mainCamera.transform.position = camPos;
            _mainCamera.transform.LookAt(lookTarget);
            _mainCamera.fieldOfView = Mathf.Lerp(60f, 70f, speedRatio);
        }

        private void SetupTimedInputActions()
        {
            RegisterScreenKey(Key.Enter, "<Keyboard>/enter");
            RegisterScreenKey(Key.Backspace, "<Keyboard>/backspace");
            RegisterScreenKey(Key.P, "<Keyboard>/p");
            RegisterScreenKey(Key.Escape, "<Keyboard>/escape");
            RegisterTimedKey("SteerLeftA", "<Keyboard>/a", TimedKeyKind.SteerLeftA);
            RegisterTimedKey("SteerLeftArrow", "<Keyboard>/leftArrow", TimedKeyKind.SteerLeftArrow);
            RegisterTimedKey("SteerRightD", "<Keyboard>/d", TimedKeyKind.SteerRightD);
            RegisterTimedKey("SteerRightArrow", "<Keyboard>/rightArrow", TimedKeyKind.SteerRightArrow);
            RegisterTimedKey("CrouchW", "<Keyboard>/w", TimedKeyKind.CrouchW);
            RegisterTimedKey("CrouchUp", "<Keyboard>/upArrow", TimedKeyKind.CrouchUp);
            RegisterTimedKey("BrakeS", "<Keyboard>/s", TimedKeyKind.BrakeS);
            RegisterTimedKey("BrakeDown", "<Keyboard>/downArrow", TimedKeyKind.BrakeDown);
            RegisterTimedKey("JumpSpace", "<Keyboard>/space", TimedKeyKind.JumpSpace);
            RegisterTimedKey("IndyGrabJ", "<Keyboard>/j", TimedKeyKind.IndyGrabJ);
            RegisterTimedKey("MethodGrabK", "<Keyboard>/k", TimedKeyKind.MethodGrabK);
            RegisterTimedKey("BackflipL", "<Keyboard>/l", TimedKeyKind.BackflipL);
        }

        private void RecordScreen()
        {
            if (_flow != null && _shownScreen != _flow.Screen)
            {
                _shownScreen = _flow.Screen;
                _screenSince = Time.realtimeSinceStartupAsDouble;
            }
        }

        private void RegisterScreenKey(Key key, string binding)
        {
            var action = new InputAction(key.ToString(), InputActionType.Button, binding);
            action.started += ctx => _pressedAt[key] = ctx.time;
            action.Enable();
            _timedActions.Add(action);
        }

        private void RegisterTimedKey(string name, string binding, TimedKeyKind keyKind)
        {
            var action = new InputAction(name, InputActionType.Button, binding);
            action.started += ctx => OnTimedKeyChanged(ctx.time, keyKind, pressed: true);
            action.canceled += ctx => OnTimedKeyChanged(ctx.time, keyKind, pressed: false);
            action.Enable();
            _timedActions.Add(action);
        }

        private void OnTimedKeyChanged(double timeSeconds, TimedKeyKind keyKind, bool pressed)
        {
            if (_flow == null || _externalDriverActive || EvidenceCapture.IsRunning)
            {
                return;
            }

            if (keyKind == TimedKeyKind.JumpSpace && pressed)
            {
                // 画面操作はフレーム単位だが、遅れて届いたジャンプの押下時刻も判定に使う。
                _jumpPressedAt = timeSeconds;
                if (timeSeconds < _playingSince || timeSeconds < _focusedSince) { return; }
            }

            _flow.EnqueueKeyEvent(new TimedKeyEvent(timeSeconds, keyKind, pressed));
        }

        private void HandleScreenTransitions(double nowSeconds)
        {
            if (_flow == null)
            {
                return;
            }

            var kb = Keyboard.current;
            if (kb == null || !_hasFocus)
            {
                return;
            }

            // フレーム内の押下と、同じキーの発生時刻の両方を確かめる。
            bool Pressed(Key key) => kb[key].wasPressedThisFrame && _pressedAt.TryGetValue(key, out var at) &&
                                     at >= _screenSince && at >= _focusedSince;

            var enter = Pressed(Key.Enter);
            var space = kb.spaceKey.wasPressedThisFrame && _jumpPressedAt >= _screenSince && _jumpPressedAt >= _focusedSince;
            var pauseToggle = Pressed(Key.Escape) || Pressed(Key.P);
            var returnToTitle = Pressed(Key.Backspace);
            var jumpHeld = kb.spaceKey.isPressed;

            switch (_flow.Screen)
            {
                case AppScreen.Title:
                    if (enter || space)
                    {
                        _flow.StartRun(jumpCurrentlyHeld: jumpHeld);
                        _flow.SyncClock(nowSeconds);
                        SyncCurrentlyPressedKeys(nowSeconds);
                    }

                    break;

                case AppScreen.Playing:
                    if (pauseToggle)
                    {
                        _flow.Pause();
                    }

                    break;

                case AppScreen.Paused:
                    if (returnToTitle)
                    {
                        _flow.ReturnToTitle();
                    }
                    else if (pauseToggle && _flow.TryResume(jumpCurrentlyHeld: jumpHeld))
                    {
                        _flow.SyncClock(nowSeconds);
                        SyncCurrentlyPressedKeys(nowSeconds);
                    }

                    break;

                case AppScreen.Finished:
                    if (returnToTitle)
                    {
                        _flow.ReturnToTitle();
                    }
                    else if (enter || (space && _settings!.CanRetryWithSpace(_screenSince, _jumpPressedAt)))
                    {
                        _flow.StartRun(jumpCurrentlyHeld: jumpHeld);
                        _flow.SyncClock(nowSeconds);
                        SyncCurrentlyPressedKeys(nowSeconds);
                    }

                    break;
            }
        }

        private void SyncCurrentlyPressedKeys(double nowSeconds)
        {
            _playingSince = nowSeconds;
            if (_flow == null)
            {
                return;
            }

            var kb = Keyboard.current;
            if (kb == null)
            {
                return;
            }

            if (kb.aKey.isPressed) { _flow.EnqueueKeyEvent(new TimedKeyEvent(nowSeconds, TimedKeyKind.SteerLeftA, true)); }
            if (kb.leftArrowKey.isPressed) { _flow.EnqueueKeyEvent(new TimedKeyEvent(nowSeconds, TimedKeyKind.SteerLeftArrow, true)); }
            if (kb.dKey.isPressed) { _flow.EnqueueKeyEvent(new TimedKeyEvent(nowSeconds, TimedKeyKind.SteerRightD, true)); }
            if (kb.rightArrowKey.isPressed) { _flow.EnqueueKeyEvent(new TimedKeyEvent(nowSeconds, TimedKeyKind.SteerRightArrow, true)); }
            if (kb.wKey.isPressed) { _flow.EnqueueKeyEvent(new TimedKeyEvent(nowSeconds, TimedKeyKind.CrouchW, true)); }
            if (kb.upArrowKey.isPressed) { _flow.EnqueueKeyEvent(new TimedKeyEvent(nowSeconds, TimedKeyKind.CrouchUp, true)); }
            if (kb.sKey.isPressed) { _flow.EnqueueKeyEvent(new TimedKeyEvent(nowSeconds, TimedKeyKind.BrakeS, true)); }
            if (kb.downArrowKey.isPressed) { _flow.EnqueueKeyEvent(new TimedKeyEvent(nowSeconds, TimedKeyKind.BrakeDown, true)); }
            if (kb.spaceKey.isPressed) { _flow.EnqueueKeyEvent(new TimedKeyEvent(nowSeconds, TimedKeyKind.JumpSpace, true)); }
            if (kb.jKey.isPressed) { _flow.EnqueueKeyEvent(new TimedKeyEvent(nowSeconds, TimedKeyKind.IndyGrabJ, true)); }
            if (kb.kKey.isPressed) { _flow.EnqueueKeyEvent(new TimedKeyEvent(nowSeconds, TimedKeyKind.MethodGrabK, true)); }
            if (kb.lKey.isPressed) { _flow.EnqueueKeyEvent(new TimedKeyEvent(nowSeconds, TimedKeyKind.BackflipL, true)); }
        }
    }
}
