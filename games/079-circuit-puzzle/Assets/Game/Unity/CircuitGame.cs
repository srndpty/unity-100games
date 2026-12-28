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
    /// シーン常駐のゲーム本体。入力・PanelRenderer HUD・2D ステージ・音・FileSaveStore を CircuitFlow へ接続する。
    /// </summary>
    public sealed class CircuitGame : MonoBehaviour
    {
        [SerializeField] private CircuitSettings? _settings;
        [SerializeField] private PanelRenderer? _hudRenderer;
        [SerializeField] private Camera? _camera;
        [SerializeField] private CircuitStage? _stage;

        private CircuitFlow? _flow;
        private const string SaveFileName = "circuit-save.txt";

        private static ISaveStore? _storeForTests;

        private CircuitHud? _hud;
        private CircuitAudio? _audio;
        private Font? _uiFont;
        private Font? _monoFont;
        private bool _hasFocus = true;
        private int _focusRestoredFrame = -1;
        private bool _suppressFocusClick;
        private bool _uiCallbackRegistered;

        public CircuitFlow Flow => _flow ?? throw new InvalidOperationException("CircuitFlow が初期化されていません。");
        public CircuitHud? Hud => _hud;
        public CircuitStage? Stage => _stage;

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
            : new FileSaveStore(Path.Combine(Application.persistentDataPath, SaveFileName), ProgressCodec.MaxFileBytes);

        public void Reinitialize(ISaveStore store)
        {
            var config = _settings != null ? _settings.ToConfig() : new CircuitConfig();
            var rules = config.ToRules();
            var catalog = PuzzleCatalog.CreateDefault();
            _flow = new CircuitFlow(rules, catalog, store);
            RenderAll();
        }

        public bool Dispatch(CircuitIntent intent)
        {
            if (_flow == null)
            {
                return false;
            }

            try
            {
                return _flow.Apply(intent);
            }
            finally
            {
                // 保存領域が例外を投げても、画面は今の状態に合わせる
                ConsumeSounds();
                RenderAll();
            }
        }

        public void RenderAll()
        {
            if (_flow == null)
            {
                return;
            }

            _hud?.Render(_flow);
            _stage?.Render(_flow);
        }

        private void Awake()
        {
            if (_camera == null)
            {
                _camera = Camera.main;
            }

            FirstStore = SaveIsolation.Choose(_storeForTests, CreateStore);

            var config = _settings != null ? _settings.ToConfig() : new CircuitConfig();
            _flow = new CircuitFlow(config.ToRules(), PuzzleCatalog.CreateDefault(), FirstStore);
            _audio = new CircuitAudio(gameObject, _settings != null ? _settings.SoundVolume : 0.25f);

            _uiFont = Font.CreateDynamicFontFromOSFont(new[] { "Yu Gothic UI", "Meiryo", "MS Gothic" }, 18);
            _monoFont = Font.CreateDynamicFontFromOSFont(new[] { "Consolas", "Courier New", "MS Gothic" }, 18);

            if (_hudRenderer != null)
            {
                _hudRenderer.RegisterUIReloadCallback(OnUiReload);
                _uiCallbackRegistered = true;
            }
        }

        private void OnDestroy()
        {
            if (_hudRenderer != null && _uiCallbackRegistered)
            {
                _hudRenderer.UnregisterUIReloadCallback(OnUiReload);
                _uiCallbackRegistered = false;
            }

            _audio?.Dispose();
            _audio = null;

            if (_uiFont != null)
            {
                Destroy(_uiFont);
                _uiFont = null;
            }

            if (_monoFont != null)
            {
                Destroy(_monoFont);
                _monoFont = null;
            }
        }

        public bool CanAcceptClick() =>
            isActiveAndEnabled && _hasFocus && Time.frameCount != _focusRestoredFrame && !_suppressFocusClick;

        public void NotifyFocusForTest(bool hasFocus) => OnApplicationFocus(hasFocus);

        public void NotifyPointerDownForTest() => OnPointerDown();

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
            if (_flow == null)
            {
                return;
            }

            UpdateCameraFraming();

            if (EvidenceCapture.IsRunning)
            {
                return;
            }

            if (Time.frameCount != _focusRestoredFrame)
            {
                PollKeyboard();
            }

            _flow.Tick(Time.unscaledDeltaTime);
            ConsumeSounds();
            RenderAll();
        }

        private void OnUiReload(PanelRenderer renderer, VisualElement root, int version)
        {
            _ = renderer;
            _ = version;
            _hud = new CircuitHud(
                root,
                _uiFont,
                _monoFont,
                intent =>
                {
                    if (_flow != null)
                    {
                        _flow.Enqueue(intent);
                        try
                        {
                            _flow.FlushIntents();
                        }
                        finally
                        {
                            ConsumeSounds();
                            RenderAll();
                        }
                    }
                },
                QuitApplication,
                CanAcceptClick,
                OnPointerDown);
            RenderAll();
        }

        private void PollKeyboard()
        {
            var kb = Keyboard.current;
            if (kb == null || _flow == null)
            {
                return;
            }

            var traceVer = _flow.TraceVersion;

            if (kb.f1Key.wasPressedThisFrame)
            {
                if (_flow.Screen == ScreenId.HowTo)
                {
                    _flow.Enqueue(CircuitIntent.CloseHowTo());
                }
                else
                {
                    _flow.Enqueue(CircuitIntent.OpenHowTo());
                }
            }
            else if (kb.f2Key.wasPressedThisFrame)
            {
                if (_flow.Screen == ScreenId.Hint)
                {
                    _flow.Enqueue(CircuitIntent.CloseHint());
                }
                else
                {
                    _flow.Enqueue(CircuitIntent.OpenHint());
                }
            }
            else if (kb.f5Key.wasPressedThisFrame)
            {
                _flow.Enqueue(CircuitIntent.RunToggle(traceVer));
            }
            else if (kb.f10Key.wasPressedThisFrame)
            {
                _flow.Enqueue(CircuitIntent.StepForward(traceVer));
            }
            else if (kb.f9Key.wasPressedThisFrame)
            {
                _flow.Enqueue(CircuitIntent.StepBackward(traceVer));
            }
            else if (kb.f6Key.wasPressedThisFrame)
            {
                _flow.Enqueue(CircuitIntent.VerifyAll());
            }
            else if (kb.escapeKey.wasPressedThisFrame)
            {
                switch (_flow.Screen)
                {
                    case ScreenId.HowTo:
                        _flow.Enqueue(CircuitIntent.CloseHowTo());
                        break;
                    case ScreenId.Hint:
                        _flow.Enqueue(CircuitIntent.CloseHint());
                        break;
                    case ScreenId.SaveConfirm:
                        _flow.Enqueue(CircuitIntent.CancelSaveConfirm(_flow.SaveConfirmVersion));
                        break;
                    case ScreenId.Trace:
                        _flow.Enqueue(CircuitIntent.StopTrace(traceVer));
                        break;
                    case ScreenId.Bench:
                    case ScreenId.Result:
                        _flow.Enqueue(CircuitIntent.BackToSelect());
                        break;
                    case ScreenId.Select:
                        _flow.Enqueue(CircuitIntent.BackToTitle());
                        break;
                }
            }
            else if (_flow.Screen == ScreenId.Trace && (_hud == null || !_hud.IsEditorFocused))
            {
                if (kb.rightArrowKey.wasPressedThisFrame)
                {
                    _flow.Enqueue(CircuitIntent.StepForward(traceVer));
                }
                else if (kb.leftArrowKey.wasPressedThisFrame)
                {
                    _flow.Enqueue(CircuitIntent.StepBackward(traceVer));
                }
                else if (kb.homeKey.wasPressedThisFrame)
                {
                    _flow.Enqueue(CircuitIntent.SeekTo(0, traceVer));
                }
                else if (kb.endKey.wasPressedThisFrame)
                {
                    _flow.Enqueue(CircuitIntent.SeekTo(int.MaxValue, traceVer));
                }
            }
        }

        private void ConsumeSounds()
        {
            if (_flow == null || _audio == null)
            {
                return;
            }

            while (true)
            {
                var cue = _flow.DequeueSound();
                if (cue == SoundCue.None)
                {
                    break;
                }

                _audio.Play(cue);
            }
        }

        private void UpdateCameraFraming()
        {
            if (_camera == null || Screen.height <= 0)
            {
                return;
            }

            var aspect = Screen.width / (float)Screen.height;
            const float targetAspect = 16f / 9f;
            const float baseSize = 5f;
            _camera.orthographicSize = aspect < targetAspect
                ? baseSize * (targetAspect / Mathf.Max(0.5f, aspect))
                : baseSize;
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
