#nullable enable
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
using UnityEngine.UIElements;

namespace Game.Unity
{
    /// <summary>
    /// シーンの進行役。設定アセットから IncrementalFlow を構成し、入力・固定刻み更新・描画・効果音・保存を統括する。
    /// </summary>
    public sealed class WorkshopGame : MonoBehaviour
    {
        public const string SaveFileName = "incremental.sav";

        private static IncrementalSettings? _settingsOverride;
        private static ISaveStore? _storeOverride;
        private static IClock? _clockOverride;

        [SerializeField] private IncrementalSettings? _settings;
        [SerializeField] private PanelRenderer? _hudRenderer;
        [SerializeField] private Camera? _camera;
        [SerializeField] private WorkshopStage? _stage;

        private readonly List<InputAction> _actions = new();
        private WorkshopAudio? _audio;
        private WorkshopHud? _hud;
        private Font? _font;
        private int _hudVersion = -1;
        private bool _hasFocus = true;
        private double? _confirmDrawnAt;
        private double? _mouseDownAt;
        private int _mouseFrame = -1;
        private Button? _pressed;
        private double _pressedAt;
        private int _ignorePointerUntilFrame = -1;

        public IncrementalFlow Flow { get; private set; } = null!;
        public IncrementalSettings Settings => _settingsOverride ?? _settings!;
        public ISaveStore Store { get; private set; } = null!;

        /// <summary>Awake が最初に使った保存先（隔離の確認用。後の差し替えでは変わらない）。</summary>
        public ISaveStore FirstStore { get; private set; } = null!;

        public IClock Clock { get; private set; } = null!;
        public WorkshopHud? Hud => _hud;
        public WorkshopStage Stage => _stage!;
        public Camera ViewCamera => _camera!;

        public static void SetOverridesForTests(IncrementalSettings? settings, ISaveStore? store, IClock? clock)
        {
            _settingsOverride = settings;
            _storeOverride = store;
            _clockOverride = clock;
        }

        /// <summary>Domain Reload を切ったエディタでは静的な値が残る。中断したテストの差し替えを、次に遊ぶときへ持ち越さない。</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ClearOverrides() => SetOverridesForTests(null, null, null);

        /// <summary>撮影とバッチ実行はメモリに置き、本物のセーブに触れない。</summary>
        public static ISaveStore CreateStore(bool isolated) => isolated
            ? new MemorySaveStore()
            : new FileSaveStore(Path.Combine(Application.persistentDataPath, SaveFileName), IncrementalSaveCodec.MaxFileBytes);

        public void Reinitialize(ISaveStore store, IClock clock)
        {
            Store = store ?? throw new ArgumentNullException(nameof(store));
            Clock = clock ?? throw new ArgumentNullException(nameof(clock));
            Flow = new IncrementalFlow(Settings.ToConfig(), Store, Clock);
            RenderAll(0f, deterministic: true);
        }

        public bool Dispatch(Intent intent)
        {
            var accepted = Flow.Apply(intent);
            if (accepted && intent.Kind == IntentKind.ClickProduce)
            {
                _stage?.TriggerClickPulse();
            }

            PlayPendingAudio();
            RenderAll(0f, deterministic: EvidenceCapture.IsRunning);
            return accepted;
        }

        /// <summary>
        /// HUD ボタン・ステージ大歯車などポインタ由来の共通入力受付。
        /// フォーカス外およびフォーカス復帰直後のフレームでのクリックを両順序で抑止する。
        /// </summary>
        public bool DispatchFromPointer(Intent intent)
        {
            if (ShouldIgnorePointerInput()) { return false; }
            return Dispatch(intent);
        }

        public bool ShouldIgnorePointerInput() => !_hasFocus || Time.frameCount <= _ignorePointerUntilFrame;

        public void NotifyFocusForTest(bool hasFocus) => OnApplicationFocus(hasFocus);

        public void RenderAll(float deltaSeconds, bool deterministic)
        {
            _stage?.Render(Flow.Game, deltaSeconds, deterministic);
            RenderHud();
        }

        // UTC はオフライン精算専用。確認の最初の描画は入力と同じ時計で控える。
        private void RenderHud()
        {
            _hud?.Render(Flow);
            if (Flow.Screen != ScreenState.Confirm || _hud == null)
            {
                _pressed = null;
                _confirmDrawnAt = null;
            }
            else
            {
                _confirmDrawnAt ??= InputState.currentTime;
            }
        }

        private void Awake()
        {
            if (_settings == null || _hudRenderer == null || _camera == null || _stage == null)
            {
                throw new InvalidOperationException("WorkshopGame の SerializeField が未設定です。");
            }

            Settings.Validate();
            var mismatch = _stage.Mismatch();
            if (mismatch != null) { throw new InvalidOperationException("WorkshopStage が合いません：" + mismatch); }

            Store = FirstStore = SaveIsolation.Choose(_storeOverride, CreateStore);

            // 時計を止めるのは撮影だけ。バッチ実行は、保存先は隔離しても時計は本物のまま
            Clock = _clockOverride ?? (EvidenceCapture.IsRunning
                ? new FakeClock(1_700_000_000)
                : new SystemClock());

            Flow = new IncrementalFlow(Settings.ToConfig(), Store, Clock);

            var source = GetComponent<AudioSource>();
            if (source == null) { source = gameObject.AddComponent<AudioSource>(); }
            _audio = new WorkshopAudio(source);

            BindInputs();
            foreach (var a in _actions) { a.Enable(); }

            _font = Font.CreateDynamicFontFromOSFont(new[] { "Yu Gothic UI", "Yu Gothic", "Meiryo", "MS Gothic", "Arial" }, 32);
            _hudRenderer.RegisterUIReloadCallback(OnHudReloaded);
            RenderAll(0f, deterministic: EvidenceCapture.IsRunning);
        }

        private void Update()
        {
            if (EvidenceCapture.IsRunning) { return; }

            var dt = Time.unscaledDeltaTime;
            var ticks = Flow.StepRealTime(dt);
            if (ticks > 0)
            {
                PlayPendingAudio();
            }

            RenderAll(dt, deterministic: false);
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            if (hasFocus && !_hasFocus && _confirmDrawnAt.HasValue)
            {
                _confirmDrawnAt = Math.Max(_confirmDrawnAt.Value, InputState.currentTime);
            }

            if (!hasFocus) { _pressed = null; }
            _hasFocus = hasFocus;
            if (hasFocus)
            {
                // フォーカス復帰フレームと次フレームのポインタクリック（HUD ボタン・大歯車とも）を抑止する
                _ignorePointerUntilFrame = Time.frameCount + 1;
            }
            else if (!EvidenceCapture.IsRunning && Flow != null && Flow.Screen == ScreenState.Playing)
            {
                Flow.Apply(Intent.AutoSave());
                Flow.ConsumeEvent();
            }
        }

        private void OnApplicationQuit()
        {
            if (!EvidenceCapture.IsRunning && Flow != null
                && (Flow.Screen == ScreenState.Playing || Flow.Screen == ScreenState.Paused || (Flow.Screen == ScreenState.Result && !Flow.IsResultSaved)))
            {
                Flow.Apply(Intent.AutoSave());
            }
        }

        private void OnDestroy()
        {
            foreach (var a in _actions) { a.Dispose(); }
            _actions.Clear();
            _audio?.Dispose();
            if (_font != null)
            {
                Destroy(_font);
                _font = null;
            }
        }

        private void OnHudReloaded(PanelRenderer renderer, VisualElement root, int version)
        {
            if (_hud != null && _hudVersion == version) { return; }
            _hudVersion = version;
            _hud = new WorkshopHud(root, _font, intent =>
            {
                if (EvidenceCapture.IsRunning) { return; }
                DispatchFromPointer(intent);
            }, ConnectAnswer);
            RenderHud();
        }

        private void PlayPendingAudio()
        {
            var ev = Flow.ConsumeEvent();
            if (ev != FlowEventKind.None)
            {
                _audio?.Play(ev, Settings.Volume);
            }
        }

        private void BindInputs()
        {
            BindKey("<Keyboard>/space", HandleSpaceAction);
            BindKey("<Keyboard>/enter", HandleConfirmAction);
            BindKey("<Keyboard>/numpadEnter", HandleConfirmAction);
            BindKey("<Keyboard>/escape", HandleEscape);
            BindKey("<Keyboard>/y", () => Dispatch(Intent.ConfirmYes()));
            BindKey("<Keyboard>/k", () => Dispatch(Intent.ManualSave()));

            for (var i = 0; i < IncrementalConfig.FacilityCount; i++)
            {
                var idx = i;
                BindKey($"<Keyboard>/{i + 1}", () => Dispatch(Intent.BuyFacility(idx)));
                BindKey($"<Keyboard>/numpad{i + 1}", () => Dispatch(Intent.BuyFacility(idx)));
            }

            string[] upgKeys = { "q", "w", "e", "r", "t", "a", "s", "d", "f", "g" };
            for (var i = 0; i < upgKeys.Length; i++)
            {
                var idx = i;
                BindKey($"<Keyboard>/{upgKeys[i]}", () => Dispatch(Intent.BuyUpgrade(idx)));
            }

            var click = new InputAction("StageClick", InputActionType.Button, "<Mouse>/leftButton");
            click.performed += context =>
            {
                ObservePress(context.time);
                if (EvidenceCapture.IsRunning) { return; }
                if (Flow.Screen != ScreenState.Playing || Mouse.current == null || _camera == null || _stage == null) { return; }
                var pos = Mouse.current.position.ReadValue();
                if (_stage.IsPointOnMainGear(_camera, pos))
                {
                    DispatchFromPointer(Intent.ClickProduce());
                }
            };
            _actions.Add(click);
        }

        private void ObservePress(double time)
        {
            // 同一フレームの古い押下を、後続の新しい押下で有効にしない。
            _mouseDownAt = _mouseFrame == Time.frameCount && _mouseDownAt.HasValue
                ? Math.Min(_mouseDownAt.Value, time) : time;
            _mouseFrame = Time.frameCount;
        }

        private void ConnectAnswer(Button button, Action answer)
        {
            button.RegisterCallback<PointerDownEvent>(e =>
            {
                _pressed = null;
                if (e.button != 0 || !button.worldBound.Contains(e.position) || ShouldIgnorePointerInput() || Flow.Screen != ScreenState.Confirm) { return; }
                // Input System を通らない UI 直接操作でも、押した時点で記録する。
                _pressedAt = _mouseDownAt ?? InputState.currentTime;
                if (CanPress(_pressedAt)) { _pressed = button; }
            }, TrickleDown.TrickleDown);
            button.RegisterCallback<PointerCancelEvent>(_ => _pressed = null, TrickleDown.TrickleDown);
            button.RegisterCallback<PointerCaptureOutEvent>(_ => _pressed = null);
            button.clickable.clickedWithEventInfo += e =>
            {
                var valid = _pressed == button && e is PointerUpEvent && CanPress(_pressedAt);
                _pressed = null;
                if (valid) { answer(); }
            };
        }

        private bool CanPress(double time) =>
            Flow.Screen != ScreenState.Confirm || (_hasFocus && time >= _confirmDrawnAt);

        private void BindKey(string binding, Action handler)
        {
            var action = new InputAction(binding, InputActionType.Button, binding);
            action.performed += context =>
            {
                if (EvidenceCapture.IsRunning || !CanPress(context.time)) { return; }
                handler();
            };
            _actions.Add(action);
        }

        private void HandleSpaceAction()
        {
            // Space はプレイ中に連打するため、結果画面では再プレイを発火しない
            switch (Flow.Screen)
            {
                case ScreenState.Title:
                    Dispatch(Flow.DefaultTitleIntent);
                    break;
                case ScreenState.Confirm:
                    Dispatch(Intent.ConfirmNo());
                    break;
                case ScreenState.Playing:
                    Dispatch(Intent.ClickProduce());
                    break;
            }
        }

        private void HandleConfirmAction()
        {
            switch (Flow.Screen)
            {
                case ScreenState.Title:
                    Dispatch(Flow.DefaultTitleIntent);
                    break;
                case ScreenState.Confirm:
                    Dispatch(Intent.ConfirmNo());
                    break;
                case ScreenState.Playing:
                    Dispatch(Intent.ClickProduce());
                    break;
                case ScreenState.Result:
                    Dispatch(Intent.StartNew());
                    break;
            }
        }

        private void HandleEscape()
        {
            switch (Flow.Screen)
            {
                case ScreenState.HowToPlay:
                    Dispatch(Intent.CloseHowToPlay());
                    break;
                case ScreenState.Confirm:
                    Dispatch(Intent.ConfirmNo());
                    break;
                case ScreenState.Playing:
                    Dispatch(Intent.Pause());
                    break;
                case ScreenState.Paused:
                    Dispatch(Intent.Resume());
                    break;
            }
        }
    }
}
