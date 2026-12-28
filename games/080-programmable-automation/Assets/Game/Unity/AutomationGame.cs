#nullable enable
using System;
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
    /// シーン常駐のゲーム本体。入力・PanelRenderer HUD・2D ステージ・音・FileSaveStore を AutomationFlow へ接続する。
    /// </summary>
    public sealed class AutomationGame : MonoBehaviour
    {
        [SerializeField] private AutomationSettings? _settings;
        [SerializeField] private PanelRenderer? _hudRenderer;
        [SerializeField] private Camera? _camera;
        [SerializeField] private AutomationStage? _stage;

        private AutomationFlow? _flow;
        private const string SaveFileName = "synchro-kobo-save.txt";

        private static ISaveStore? _storeForTests;

        private AutomationHud? _hud;
        private AutomationAudio? _audio;
        private Font? _uiFont;
        private Font? _monoFont;
        private bool _uiCallbackRegistered;
        private bool _hasFocus = true;
        private int _focusRestoredFrame = -1;
        private bool _suppressFocusClick;
        private int _lastSoundFrame = -1;
        private int _saveConfirmClosedFrame = -1;

        public AutomationFlow Flow => _flow ?? throw new InvalidOperationException("AutomationFlow が初期化されていません。");
        public AutomationHud? Hud => _hud;
        public AutomationStage? Stage => _stage;

        /// <summary>Awake が最初に使った保存先（隔離の確認用。後の差し替えでは変わらない）。</summary>
        public ISaveStore FirstStore { get; private set; } = null!;

        /// <summary>シーンを読み込む前に、Awake が使う保存先を決める。null で元に戻す。</summary>
        public static void UseStoreForTests(ISaveStore? store) => _storeForTests = store;

        /// <summary>Domain Reload を切ったエディタでは静的な値が残る。中断したテストの差し替えを、次に遊ぶときへ持ち越さない。</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ClearStoreForTests() => _storeForTests = null;

        /// <summary>撮影とバッチ実行はメモリに置き、本物のセーブに触れない。</summary>
        public static ISaveStore CreateStore(bool isolated) => isolated
            ? new MemorySaveStore()
            : new FileSaveStore(Path.Combine(Application.persistentDataPath, SaveFileName), AutomationProgress.MaxFileBytes);

        public bool CanAcceptClick() =>
            isActiveAndEnabled && _hasFocus && Time.frameCount != _focusRestoredFrame && !_suppressFocusClick;

        public void NotifyFocusForTest(bool hasFocus) => OnApplicationFocus(hasFocus);

        public void NotifyPointerDownForTest() => OnPointerDown();

        public void Reinitialize(ISaveStore store)
        {
            var config = _settings != null ? _settings.ToConfig() : AutomationConfig.CreateDefault();
            _flow = new AutomationFlow(config, store);
            _lastSoundFrame = -1;
            RenderAll();
        }

        public bool Dispatch(AutomationIntent intent)
        {
            if (_flow == null) { return false; }
            var prevScreen = _flow.Screen;
            try
            {
                bool ok = _flow.Dispatch(intent);
                if (ok)
                {
                    PlayTransitionSfx(prevScreen);
                }

                return ok;
            }
            finally
            {
                if (prevScreen == ScreenId.SaveConfirm && _flow.Screen != ScreenId.SaveConfirm)
                {
                    _saveConfirmClosedFrame = Time.frameCount;
                }

                // 保存領域が例外を投げても、画面は今の状態に合わせる
                RenderAll();
            }
        }

        public void RenderAll()
        {
            if (_flow == null) { return; }
            _hud?.Render(_flow);
            _stage?.Render(_flow);
        }

        private void Awake()
        {
            if (_camera == null) { _camera = Camera.main; }

            FirstStore = SaveIsolation.Choose(_storeForTests, CreateStore);

            var config = _settings != null ? _settings.ToConfig() : AutomationConfig.CreateDefault();
            _flow = new AutomationFlow(config, FirstStore);
            _audio = new AutomationAudio(gameObject, _settings != null ? _settings.SoundVolume : 0.25f);

            _uiFont = Font.CreateDynamicFontFromOSFont(new[] { "Yu Gothic UI", "Meiryo", "MS Gothic" }, 18);
            _monoFont = Font.CreateDynamicFontFromOSFont(new[] { "Consolas", "Courier New", "MS Gothic" }, 18);

            if (_hudRenderer != null)
            {
                _hudRenderer.RegisterUIReloadCallback(OnUiReload);
                _uiCallbackRegistered = true;
            }

            RenderAll();
        }

        private void OnDestroy()
        {
            if (_uiCallbackRegistered && _hudRenderer != null)
            {
                _hudRenderer.UnregisterUIReloadCallback(OnUiReload);
                _uiCallbackRegistered = false;
            }

            _audio?.Dispose();
            if (_uiFont != null) { Destroy(_uiFont); }
            if (_monoFont != null) { Destroy(_monoFont); }
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            if (EvidenceCapture.IsRunning)
            {
                return;
            }

            _hasFocus = hasFocus;
            if (!hasFocus)
            {
                _suppressFocusClick = true;
                _flow?.OnFocusLost();
                RenderAll();
            }
            else
            {
                _focusRestoredFrame = Time.frameCount;
                _suppressFocusClick = true;
            }
        }

        private void OnPointerDown()
        {
            if (!_hasFocus || Time.frameCount == _focusRestoredFrame)
            {
                _suppressFocusClick = true;
            }
            else
            {
                _suppressFocusClick = false;
            }
        }

        private void Update()
        {
            if (_flow == null || EvidenceCapture.IsRunning)
            {
                return;
            }

            HandleKeyboard();

            float baseSps = _settings != null ? _settings.BaseStepsPerSecond : 3.5f;
            var prevScreen = _flow.Screen;
            var prevCursor = _flow.TraceCursor;
            var advanced = false;
            try
            {
                advanced = _flow.Update(Time.deltaTime, baseSps);
            }
            finally
            {
                // 最後のコマで保存領域が例外を投げても、結果の画面を描く
                if (advanced || _flow.Screen != prevScreen || _flow.TraceCursor != prevCursor)
                {
                    PlayTransitionSfx(prevScreen);
                    RenderAll();
                }
            }
        }

        private void HandleKeyboard()
        {
            var kb = Keyboard.current;
            if (kb == null || _flow == null) { return; }

            // 確認を閉じた決定キーを、続けてタイトルの「はじめる」に使わない
            if (Time.frameCount == _saveConfirmClosedFrame) { return; }

            if (kb.escapeKey.wasPressedThisFrame)
            {
                if (_flow.Screen == ScreenId.SaveConfirm)
                {
                    Dispatch(AutomationIntent.CancelSaveConfirm(_flow.SaveConfirmVersion));
                }
                else if (_flow.Screen == ScreenId.HowTo || _flow.Screen == ScreenId.Hint)
                {
                    Dispatch(AutomationIntent.CloseModal());
                }
                else if (_flow.Screen == ScreenId.Workbench && _flow.ActiveTrace != null)
                {
                    Dispatch(AutomationIntent.StopTrace());
                }
                else if (_flow.Screen == ScreenId.Workbench || _flow.Screen == ScreenId.Result)
                {
                    Dispatch(AutomationIntent.BackToSelect());
                }
                else if (_flow.Screen == ScreenId.Select)
                {
                    Dispatch(AutomationIntent.BackToTitle());
                }

                return;
            }

            if (_hud != null && _hud.IsTextInputFocused)
            {
                return;
            }

            if (_flow.Screen == ScreenId.Title && (kb.enterKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame))
            {
                Dispatch(AutomationIntent.OpenSelect());
            }
            else if (_flow.Screen == ScreenId.Workbench)
            {
                bool ctrl = kb.leftCtrlKey.isPressed || kb.rightCtrlKey.isPressed;
                if (kb.f5Key.wasPressedThisFrame)
                {
                    Dispatch(AutomationIntent.TogglePlay());
                }
                else if (ctrl && kb.homeKey.wasPressedThisFrame)
                {
                    Dispatch(AutomationIntent.SeekTo(0));
                }
                else if (ctrl && kb.endKey.wasPressedThisFrame)
                {
                    Dispatch(AutomationIntent.JumpToEnd());
                }
                else if (kb.rightArrowKey.wasPressedThisFrame)
                {
                    Dispatch(AutomationIntent.StepForward());
                }
                else if (kb.leftArrowKey.wasPressedThisFrame)
                {
                    Dispatch(AutomationIntent.StepBackward());
                }
            }
        }

        private void PlayTransitionSfx(ScreenId prevScreen)
        {
            if (_audio == null || _flow == null) { return; }

            if (prevScreen != ScreenId.Result && _flow.Screen == ScreenId.Result)
            {
                _audio.Play(SfxKind.Clear);
                _lastSoundFrame = -1;
                return;
            }

            if (_flow.CurrentFrame == null)
            {
                _lastSoundFrame = -1;
                return;
            }

            int cursor = _flow.TraceCursor;
            if (cursor == _lastSoundFrame) { return; }
            _lastSoundFrame = cursor;

            var events = _flow.CurrentFrame.Events;
            for (int i = 0; i < events.Count; i++)
            {
                switch (events[i].Kind)
                {
                    case CycleEventKind.Failed:
                        _audio.Play(SfxKind.Fail);
                        return;
                    case CycleEventKind.Delivered:
                        _audio.Play(SfxKind.Deliver);
                        return;
                    case CycleEventKind.Combined:
                    case CycleEventKind.Processed:
                        _audio.Play(SfxKind.Process);
                        return;
                    case CycleEventKind.Synced:
                        _audio.Play(SfxKind.Sync);
                        return;
                    case CycleEventKind.Grabbed:
                        _audio.Play(SfxKind.Grab);
                        return;
                    case CycleEventKind.Dropped:
                        _audio.Play(SfxKind.Drop);
                        return;
                }
            }

            if (events.Count > 0)
            {
                _audio.Play(SfxKind.Move);
            }
        }

        private void OnUiReload(PanelRenderer renderer, VisualElement root, int version)
        {
            _ = renderer;
            _ = version;
            _hud = new AutomationHud(
                root,
                _uiFont,
                _monoFont,
                intent => Dispatch(intent),
                QuitApplication,
                CanAcceptClick,
                OnPointerDown);
            RenderAll();
        }

        private static void QuitApplication()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        private void OnEnable() => InputSystem.onEvent += ObserveAnswer;

        private void OnDisable()
        {
            InputSystem.onEvent -= ObserveAnswer;
            _hud?.ClearAnswer();
        }

        private void ObserveAnswer(InputEventPtr e, InputDevice device)
        {
            if (_hud == null || !_hasFocus || _flow?.Screen != ScreenId.SaveConfirm) { return; }
            if (device is Mouse mouse && !mouse.leftButton.isPressed &&
                mouse.leftButton.ReadValueFromEvent(e, out var value) && value >= 0.5f)
            {
                _hud.ObservePress(e.time);
            }

            if (device is Keyboard keys &&
                (Pressed(keys.enterKey) || Pressed(keys.numpadEnterKey) || Pressed(keys.spaceKey)))
            {
                _hud.ObserveSubmit(e.time);
            }

            bool Pressed(UnityEngine.InputSystem.Controls.KeyControl key) =>
                !key.isPressed && key.ReadValueFromEvent(e, out var v) && v >= 0.5f;
        }
    }
}
