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
        }

        private void Start()
        {
            SyncVisualsNow();
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            if (!_externalDriverActive && !EvidenceCapture.IsRunning)
            {
                _flow?.SetFocus(hasFocus);
            }
        }

        private void Update()
        {
            if (_flow == null || _externalDriverActive || EvidenceCapture.IsRunning)
            {
                return;
            }

            var intent = ReadKeyboardIntent();
            var ticks = _flow.Advance(Time.unscaledDeltaTime, intent);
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

            switch (_flow.Screen)
            {
                case AppScreen.Title:
                case AppScreen.Finished:
                    _flow.StartRun();
                    break;
                case AppScreen.Paused:
                    _flow.TryResume();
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

        private static SnowboardIntent ReadKeyboardIntent()
        {
            var kb = Keyboard.current;
            if (kb == null)
            {
                return SnowboardIntent.None;
            }

            var left = kb.aKey.isPressed || kb.leftArrowKey.isPressed;
            var right = kb.dKey.isPressed || kb.rightArrowKey.isPressed;
            var steer = (right ? 1 : 0) - (left ? 1 : 0);

            var crouch = kb.wKey.isPressed || kb.upArrowKey.isPressed;
            var brake = kb.sKey.isPressed || kb.downArrowKey.isPressed;
            var jumpHeld = kb.spaceKey.isPressed;
            var jumpPressed = kb.spaceKey.wasPressedThisFrame;
            var indyHeld = kb.jKey.isPressed;
            var methodHeld = kb.kKey.isPressed;
            var flipHeld = kb.lKey.isPressed;

            var startOrRetry = kb.enterKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame;
            var pauseToggle = kb.escapeKey.wasPressedThisFrame || kb.pKey.wasPressedThisFrame;
            var returnToTitle = kb.backspaceKey.wasPressedThisFrame;

            return new SnowboardIntent(
                steer: steer,
                crouch: crouch,
                brake: brake,
                jumpHeld: jumpHeld,
                jumpPressed: jumpPressed,
                indyGrabHeld: indyHeld,
                methodGrabHeld: methodHeld,
                flipHeld: flipHeld,
                startOrRetryPressed: startOrRetry,
                pauseTogglePressed: pauseToggle,
                returnToTitlePressed: returnToTitle);
        }
    }
}
