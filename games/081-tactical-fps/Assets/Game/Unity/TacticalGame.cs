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
    /// 081 タクティカル FPS の Unity 統括コンポーネント。
    /// 入力を <see cref="TacticalFlow"/> へ渡し、一人称カメラ・武器ビューモデル・アリーナ・HUD・効果音を同期する。
    /// </summary>
    public sealed class TacticalGame : MonoBehaviour
    {
        [SerializeField]
        private TacticalSettings? _settings;

        [SerializeField]
        private ArenaStageView? _stage;

        [SerializeField]
        private Camera? _mainCamera;

        [SerializeField]
        private Transform? _weaponViewRoot;

        [SerializeField]
        private Renderer? _weaponBarrelRenderer;

        [SerializeField]
        private PanelRenderer? _panelRenderer;

        [SerializeField]
        private TacticalAudio? _audio;

        private TacticalFlow? _flow;
        private TacticalHud? _hud;
        private Font? _uiFont;
        private bool _externalDriverActive;
        private bool _suppressFireUntilRelease;
        private bool _suppressSpaceFireUntilRelease;
        private float _mouseYawFrac;
        private float _mousePitchFrac;
        private int _lastMatchId;

        public TacticalFlow? Flow => _flow;

        public TacticalHud? Hud => _hud;

        public ArenaStageView? Stage => _stage;

        public bool IsHudReady => _hud != null;

        public bool ExternalDriverActive
        {
            get => _externalDriverActive;
            set => _externalDriverActive = value;
        }

        public void ConfigureReferences(
            TacticalSettings settings,
            ArenaStageView stage,
            Camera mainCamera,
            Transform weaponViewRoot,
            Renderer weaponBarrelRenderer,
            PanelRenderer panelRenderer,
            TacticalAudio audio)
        {
            _settings = settings;
            _stage = stage;
            _mainCamera = mainCamera;
            _weaponViewRoot = weaponViewRoot;
            _weaponBarrelRenderer = weaponBarrelRenderer;
            _panelRenderer = panelRenderer;
            _audio = audio;
        }

        private void Awake()
        {
            if (_settings != null)
            {
                _settings.Validate();
            }

            var config = _settings != null ? _settings.Config : TacticalConfig.CreateDefault();
            var seed = EvidenceCapture.IsRunning ? EvidenceCapture.Seed : Environment.TickCount;
            _flow = new(config, seed);
            _flow.CaptureMode = EvidenceCapture.IsRunning;

            if (_audio != null)
            {
                _audio.Initialize(_settings != null ? _settings.MasterVolume : 0.35f);
            }

            if (_stage != null)
            {
                _stage.EnsureRuntimeVisuals();
            }

            _uiFont = Font.CreateDynamicFontFromOSFont(new[] { "Yu Gothic UI", "Meiryo", "MS Gothic" }, 24);
            if (_panelRenderer != null)
            {
                _panelRenderer.RegisterUIReloadCallback(OnUiReload);
            }
        }

        private void Start()
        {
            SyncVisuals(0f);
        }

        private void OnUiReload(PanelRenderer renderer, VisualElement root, int version)
        {
            _hud = new(
                root,
                _uiFont,
                OnPrimaryOverlayAction,
                OnSecondaryOverlayAction,
                OnBuyWeaponClick,
                OnFinishBuyClick);
            SyncVisuals(0f);
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            if (_flow == null) { return; }
            if (!hasFocus)
            {
                _flow.OnFocusLost();
                _mouseYawFrac = 0f;
                _mousePitchFrac = 0f;
                SetCursorLocked(false);
            }
            else
            {
                var mouse = Mouse.current;
                if (mouse != null && mouse.leftButton.isPressed)
                {
                    _suppressFireUntilRelease = true;
                }
            }
        }

        private void Update()
        {
            if (_flow == null) { return; }

            if (_externalDriverActive || EvidenceCapture.IsRunning)
            {
                SetCursorLocked(false);
                SyncVisuals(Time.unscaledDeltaTime);
                return;
            }

            HandleDiscreteInputs();
            var tickInput = ReadContinuousInput(Time.unscaledDeltaTime);
            _flow.Advance(Time.unscaledDeltaTime, tickInput);

            ProcessBufferedEvents();
            SyncVisuals(Time.unscaledDeltaTime);
            UpdateCursorLock();
        }

        /// <summary>撮影台本・PlayMode テストから 1 Tick だけ進めて即座に描画を反映する。</summary>
        public void StepControlled(TickInput input)
        {
            if (_flow == null) { return; }
            _flow.StepOneTick(input);
            ProcessBufferedEvents();
            SyncVisuals(1f / _flow.Rules.TicksPerSecond);
        }

        public void SyncVisualsNow() => SyncVisuals(0f);

        private void HandleDiscreteInputs()
        {
            var kb = Keyboard.current;
            if (kb == null || _flow == null) { return; }

            var screen = _flow.Screen;
            if (screen == ScreenState.Title)
            {
                if (kb.enterKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame)
                {
                    _flow.StartNewMatch();
                }
                else if (kb.hKey.wasPressedThisFrame)
                {
                    _flow.OpenHowToPlay();
                }

                return;
            }

            if (screen == ScreenState.HowToPlay)
            {
                if (kb.enterKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame)
                {
                    _flow.StartNewMatch();
                }
                else if (kb.escapeKey.wasPressedThisFrame)
                {
                    _flow.ReturnToTitle();
                }

                return;
            }

            if (screen == ScreenState.Paused)
            {
                if (kb.escapeKey.wasPressedThisFrame || kb.pKey.wasPressedThisFrame)
                {
                    _flow.TogglePause();
                    SuppressHeldFireInputs();
                }
                else if (kb.tKey.wasPressedThisFrame)
                {
                    _flow.ReturnToTitle();
                }

                return;
            }

            if (screen == ScreenState.MatchEnd)
            {
                if (kb.enterKey.wasPressedThisFrame)
                {
                    _flow.StartNewMatch();
                }
                else if (kb.tKey.wasPressedThisFrame || kb.escapeKey.wasPressedThisFrame)
                {
                    _flow.ReturnToTitle();
                }

                return;
            }

            // Playing 中
            if (kb.escapeKey.wasPressedThisFrame || kb.pKey.wasPressedThisFrame)
            {
                _flow.TogglePause();
                return;
            }

            var view = _flow.CurrentView;
            if (view == null) { return; }

            if (view.Phase == RoundPhase.BuyPhase)
            {
                if (kb.digit1Key.wasPressedThisFrame) { OnBuyWeaponClick(WeaponId.Pistol); }
                else if (kb.digit2Key.wasPressedThisFrame) { OnBuyWeaponClick(WeaponId.Smg); }
                else if (kb.digit3Key.wasPressedThisFrame) { OnBuyWeaponClick(WeaponId.Rifle); }
                else if (kb.enterKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame)
                {
                    _flow.FinishBuyPhase();
                    SuppressHeldFireInputs();
                }

                return;
            }

            if (view.Phase == RoundPhase.Combat)
            {
                if (kb.rKey.wasPressedThisFrame)
                {
                    var rec = _flow.StartReload();
                    if (rec.Result.Accepted && _audio != null) { _audio.PlayReload(); }
                }
                else if (kb.digit1Key.wasPressedThisFrame)
                {
                    _flow.SwitchSlot(primary: true);
                }
                else if (kb.digit2Key.wasPressedThisFrame)
                {
                    _flow.SwitchSlot(primary: false);
                }
            }
        }

        private TickInput ReadContinuousInput(float deltaSeconds)
        {
            if (_flow == null || _flow.Screen != ScreenState.Playing)
            {
                _mouseYawFrac = 0f;
                _mousePitchFrac = 0f;
                return TickInput.None;
            }

            var kb = Keyboard.current;
            var mouse = Mouse.current;

            var fwd = 0;
            var right = 0;
            var walk = false;
            var yawDelta = 0;
            var pitchDelta = 0;
            var fireHeld = false;
            var firePressed = false;

            if (kb != null)
            {
                if (kb.wKey.isPressed) { fwd += 1; }
                if (kb.sKey.isPressed) { fwd -= 1; }
                if (kb.dKey.isPressed) { right += 1; }
                if (kb.aKey.isPressed) { right -= 1; }
                walk = kb.leftShiftKey.isPressed;

                // キーボード補助視点回転（フレームレート非依存）
                var kbYawStep = Mathf.RoundToInt(39000f * deltaSeconds);
                var kbPitchStep = Mathf.RoundToInt(27000f * deltaSeconds);
                if (kb.leftArrowKey.isPressed) { yawDelta += kbYawStep; }
                if (kb.rightArrowKey.isPressed) { yawDelta -= kbYawStep; }
                if (kb.upArrowKey.isPressed) { pitchDelta += kbPitchStep; }
                if (kb.downArrowKey.isPressed) { pitchDelta -= kbPitchStep; }

                if (!kb.spaceKey.isPressed)
                {
                    _suppressSpaceFireUntilRelease = false;
                }

                if (!_suppressSpaceFireUntilRelease)
                {
                    if (kb.spaceKey.isPressed) { fireHeld = true; }
                    if (kb.spaceKey.wasPressedThisFrame) { firePressed = true; }
                }
            }

            if (mouse != null)
            {
                if (!mouse.leftButton.isPressed)
                {
                    _suppressFireUntilRelease = false;
                }

                var view = _flow.CurrentView;
                if (view != null && view.Phase == RoundPhase.Combat)
                {
                    var sens = _settings != null ? _settings.MouseSensitivity : 32f;
                    var delta = mouse.delta.ReadValue();
                    _mouseYawFrac -= delta.x * sens;
                    _mousePitchFrac += delta.y * sens;
                    var intYaw = (int)_mouseYawFrac;
                    var intPitch = (int)_mousePitchFrac;
                    _mouseYawFrac -= intYaw;
                    _mousePitchFrac -= intPitch;
                    yawDelta += intYaw;
                    pitchDelta += intPitch;

                    if (!_suppressFireUntilRelease)
                    {
                        if (mouse.leftButton.isPressed) { fireHeld = true; }
                        if (mouse.leftButton.wasPressedThisFrame) { firePressed = true; }
                    }
                }
                else
                {
                    _mouseYawFrac = 0f;
                    _mousePitchFrac = 0f;
                }
            }

            return new(fwd, right, walk, yawDelta, pitchDelta, fireHeld, firePressed);
        }

        private void ProcessBufferedEvents()
        {
            if (_flow == null) { return; }

            var shots = _flow.DrainShotEvents();
            for (var i = 0; i < shots.Length; i++)
            {
                var trace = shots[i];
                if (_stage != null) { _stage.SpawnShotEffect(trace); }
                if (_audio != null) { _audio.PlayShot(trace.WeaponId, trace.FromPlayer); }
                if (trace.FromPlayer && (trace.Zone == HitZone.Head || trace.Zone == HitZone.Body))
                {
                    var isHead = trace.Zone == HitZone.Head;
                    _hud?.TriggerHitMarker(isHead);
                    _audio?.PlayHit(isHead);
                }
            }

            var damages = _flow.DrainDamageEvents();
            if (damages.Length > 0)
            {
                _hud?.TriggerDamageFlash();
            }
        }

        private void SyncVisuals(float deltaSeconds)
        {
            if (_flow == null) { return; }

            if (_flow.MatchId != _lastMatchId)
            {
                _lastMatchId = _flow.MatchId;
                _stage?.ClearEffects();
            }

            _stage?.TickEffects(deltaSeconds);
            _stage?.SyncEnemies(_flow.CurrentMatch, _flow.Map);

            var view = _flow.CurrentView;
            if (_mainCamera != null)
            {
                if (view != null)
                {
                    _mainCamera.transform.position = ArenaStageView.CoreToUnity(view.EyePos);
                    var camYaw = ArenaStageView.CoreYawToUnityDegrees(view.Yaw);
                    var camPitch = ArenaStageView.CorePitchToUnityDegrees(view.Pitch + (view.RecoilPitchOffset / 2));
                    _mainCamera.transform.rotation = Quaternion.Euler(camPitch, camYaw, 0f);
                }
                else
                {
                    // タイトル画面：アリーナ全体を見渡す俯瞰視点
                    _mainCamera.transform.position = new Vector3(8f, 6.2f, 1.2f);
                    _mainCamera.transform.rotation = Quaternion.Euler(26f, 0f, 0f);
                }
            }

            if (_weaponViewRoot != null)
            {
                var showWeapon = view != null && _flow.Screen != ScreenState.Title && _flow.Screen != ScreenState.HowToPlay;
                _weaponViewRoot.gameObject.SetActive(showWeapon);
                if (showWeapon && view != null)
                {
                    var kickZ = -Mathf.Clamp(view.RecoilPitchOffset * 0.00008f, 0f, 0.14f);
                    var kickPitch = -Mathf.Clamp(view.RecoilPitchOffset * 0.008f, 0f, 14f);
                    var reloadTilt = view.IsReloading ? -35f : 0f;
                    _weaponViewRoot.localPosition = new Vector3(0.24f, -0.22f, 0.48f + kickZ);
                    _weaponViewRoot.localRotation = Quaternion.Euler(kickPitch + reloadTilt, 0f, view.IsReloading ? 22f : 0f);

                    var scaleZ = view.ActiveWeapon switch
                    {
                        WeaponId.Pistol => 0.24f,
                        WeaponId.Smg => 0.36f,
                        _ => 0.56f,
                    };
                    _weaponViewRoot.localScale = new Vector3(0.08f, 0.10f, scaleZ);
                    if (_weaponBarrelRenderer != null && _weaponBarrelRenderer.sharedMaterial != null)
                    {
                        var col = view.ActiveWeapon switch
                        {
                            WeaponId.Pistol => new Color(0.75f, 0.78f, 0.84f),
                            WeaponId.Smg => new Color(0.28f, 0.65f, 0.85f),
                            _ => new Color(0.86f, 0.52f, 0.22f),
                        };
                        _weaponBarrelRenderer.sharedMaterial.color = col;
                    }
                }
            }

            _hud?.Render(_flow, deltaSeconds);
        }

        private void UpdateCursorLock()
        {
            if (Application.isBatchMode || EvidenceCapture.IsRunning || _externalDriverActive)
            {
                SetCursorLocked(false);
                return;
            }

            var view = _flow?.CurrentView;
            var shouldLock = _flow != null
                && _flow.Screen == ScreenState.Playing
                && view != null
                && view.Phase == RoundPhase.Combat;
            SetCursorLocked(shouldLock);
        }

        private static void SetCursorLocked(bool locked)
        {
            UnityEngine.Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
            UnityEngine.Cursor.visible = !locked;
        }

        private void OnPrimaryOverlayAction()
        {
            if (_flow == null) { return; }
            if (_flow.Screen == ScreenState.Paused)
            {
                _flow.TogglePause();
                SuppressHeldFireInputs();
            }
            else
            {
                _flow.StartNewMatch();
            }
        }

        private void OnSecondaryOverlayAction()
        {
            if (_flow == null) { return; }
            if (_flow.Screen == ScreenState.Title)
            {
                _flow.OpenHowToPlay();
            }
            else
            {
                _flow.ReturnToTitle();
            }
        }

        private void OnBuyWeaponClick(WeaponId weaponId)
        {
            if (_flow == null) { return; }
            var rec = _flow.BuyWeapon(weaponId);
            if (rec.Result.Accepted && _audio != null)
            {
                _audio.PlayBuy();
            }
        }

        private void OnFinishBuyClick()
        {
            _flow?.FinishBuyPhase();
            SuppressHeldFireInputs();
        }

        private void SuppressHeldFireInputs()
        {
            var kb = Keyboard.current;
            if (kb != null && kb.spaceKey.isPressed)
            {
                _suppressSpaceFireUntilRelease = true;
            }

            var mouse = Mouse.current;
            if (mouse != null && mouse.leftButton.isPressed)
            {
                _suppressFireUntilRelease = true;
            }
        }

        private void OnDestroy()
        {
            SetCursorLocked(false);
            if (_uiFont != null)
            {
                Destroy(_uiFont);
                _uiFont = null;
            }
        }
    }
}
