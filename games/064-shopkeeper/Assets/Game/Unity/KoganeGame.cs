#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using Game.App;
using Game.Core;
using Game.Unity.Evidence;
using Games100.Input;
using SaveText;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UIElements;

namespace Game.Unity
{
    /// <summary>
    /// シーンの進行役。設定から <see cref="ShopFlow"/> を作り、キーの押下とマウスの左クリックを、起きた時刻つきの <see cref="Intent"/> にして渡す（022）。
    /// クリックは HUD のボタン・メニューの行をパネルの座標で照合する（046）。毎フレーム、今の時刻で <see cref="ShopFlow.Advance"/> を呼ぶ。
    /// Stage・HUD・効果音はその Tick の状態を写すだけ。撮影中は実時間でも入力でも進めず、台本が Tick を進める。
    /// </summary>
    public sealed class KoganeGame : MonoBehaviour
    {
        public const string SaveFileName = "kogane_save.txt";

        private static int? _seedOverride;
        private static KoganeSettings? _settingsOverride;
        private static ISaveStore? _storeOverride;

        [SerializeField] private KoganeSettings? _settings;
        [SerializeField] private PanelRenderer? _hudRenderer;
        [SerializeField] private Camera? _camera;
        [SerializeField] private KoganeStage? _stage;

        private const int KeyboardBindings = 18;
        private KeyboardHolds<InputKey> _keyboards = null!;
        private readonly List<InputAction> _actions = new();
        private KoganeAudio? _audio;
        private KoganeHud? _hud;
        private Font? _font;
        private int _hudVersion = -1;
        private bool _quitCalled;

        /// <summary>入力の時刻と Flow の時計（<see cref="InputAction.CallbackContext.time"/> と同じ時計）。</summary>
        public static double Now => Time.realtimeSinceStartupAsDouble;

        /// <summary>終了の処理（PlayMode テストでは差し替えてエディタを閉じない）。</summary>
        public static Action QuitHandler { get; set; } = Application.Quit;

        public ShopFlow Flow { get; private set; } = null!;

        public KoganeSettings Settings => _settingsOverride ?? _settings!;

        public ISaveStore Store { get; private set; } = null!;

        /// <summary>Awake が最初に使った保存先（隔離の確認用。後の差し替えでは変わらない）。</summary>
        public ISaveStore FirstStore { get; private set; } = null!;

        public KoganeHud? Hud => _hud;

        public KoganeStage Stage => _stage!;

        public Camera ViewCamera => _camera!;

        /// <summary>PlayMode テスト用：シーンを読み直しても同じ最初のシード・設定・保存領域を使う。</summary>
        public static void SetOverridesForTests(int? firstSeed, KoganeSettings? settings, ISaveStore? store)
        {
            _seedOverride = firstSeed;
            _settingsOverride = settings;
            _storeOverride = store;
        }

        /// <summary>Domain Reload を切ったエディタでは静的な値が残る。中断したテストの差し替えを、次に遊ぶときへ持ち越さない。</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ClearOverrides() => SetOverridesForTests(null, null, null);

        /// <summary>
        /// 最初の保存先。ふだんは persistentDataPath。通常プレイのセーブを汚さないよう、撮影中はメモリ、バッチ実行は一時フォルダを使い、終了時に消す。
        /// </summary>
        public static ISaveStore CreateStore(bool isolated)
        {
            if (isolated && EvidenceCapture.IsRunning) { return new MemorySaveStore(); }
            var folder = isolated ? IsolatedSaveFolder.Current : Application.persistentDataPath;
            return new FileSaveStore(Path.Combine(folder, SaveFileName), ShopSaveCodec.MaxFileBytes);
        }

        /// <summary>最初のシードと保存領域を差し替えて Flow を作り直す（撮影・テスト）。</summary>
        public void Reinitialize(int firstSeed, ISaveStore? store = null)
        {
            if (store != null) { Store = store; }
            _keyboards.Clear();
            Flow = CreateFlow(firstSeed);
            _audio?.SyncBaseline(Flow.Cues);
            Render();
        }

        private ShopFlow CreateFlow(int seed) => new(Settings.ToConfig(), Store, seed, Settings.ToFlowSettings());

        private void Awake()
        {
            if (_settings == null || _hudRenderer == null || _camera == null || _stage == null)
            {
                throw new InvalidOperationException("KoganeGame の SerializeField が未設定です。");
            }

            _keyboards = new(KeyboardBindings, AcceptKey, (time, key, down, _, _) =>
            {
                if (down) { Flow.Enqueue(Intent.Press(key, NotAfterNow(time))); }
            });

            Settings.Validate();
            var stageError = _stage.Mismatch();
            if (stageError != null) { throw new InvalidOperationException("Stage が合いません：" + stageError); }

            // 撮影中は固定のシードとメモリ上のセーブ（遊んでいるセーブに触れない）。ふだんは起動時の値から試合ごとに進める（010）。
            Store = FirstStore = SaveIsolation.Choose(_storeOverride, CreateStore);
            var seed = EvidenceCapture.IsRunning ? EvidenceCapture.Seed : _seedOverride ?? Environment.TickCount;
            Flow = CreateFlow(seed);

            var source = GetComponent<AudioSource>();
            if (source == null) { source = gameObject.AddComponent<AudioSource>(); }
            _audio = new KoganeAudio(source);
            _audio.SyncBaseline(Flow.Cues);

            BindMouse();
            foreach (var a in _actions) { a.Enable(); }

            _font = Font.CreateDynamicFontFromOSFont(new[] { "Yu Gothic UI", "Yu Gothic", "Meiryo", "MS Gothic", "Arial" }, 32);
            _hudRenderer.RegisterUIReloadCallback(OnHudReloaded);
            Render();
        }

        private void OnEnable()
        {
            InputSystem.onDeviceChange += DeviceChanged;
            InputSystem.onEvent += ReadInputEvent;
            SyncPressPosition();
        }

        /// <summary>無効の間の解放・取消・方向は届かないので、押しているキーを忘れ、確認は描き直すまで受け付けない。</summary>
        private void OnDisable()
        {
            InputSystem.onEvent -= ReadInputEvent;
            InputSystem.onDeviceChange -= DeviceChanged;
            _keyboards?.Clear();
            Flow?.ResetInput();
            SyncPressPosition();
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

        private void OnApplicationFocus(bool hasFocus)
        {
            if (!hasFocus) { _keyboards?.Clear(); }
            // 撮影中はフォーカスで止めない（038）。
            if (Flow == null || EvidenceCapture.IsRunning) { return; }
            Flow.OnFocusChanged(hasFocus, Now);
            SyncPressPosition();
        }

        private void Update()
        {
            // 撮影中とテストで実時間を止めた間（timeScale 0）は時計で進めない（台本とテストが Tick を進める）
            if (!EvidenceCapture.IsRunning && Time.timeScale > 0f) { Flow.Advance(Now); }
            SyncPressPosition();
            if (Flow.QuitRequested && !_quitCalled)
            {
                _quitCalled = true;
                QuitHandler();
            }

            Render();
        }

        /// <summary>今の Flow の状態を Stage・HUD・音・カメラへ反映する。</summary>
        public void Render()
        {
            if (Flow == null || _stage == null || _camera == null) { return; }
            var aspect = _camera.aspect > 0.1f ? _camera.aspect : 16f / 9f;
            _camera.orthographicSize = KoganeLayout.CameraSizeFor(aspect);
            _camera.transform.position = KoganeLayout.CameraPosition;
            _stage.Show(Flow);
            _hud?.Render(Flow);
            if (_hud != null) { Flow.MarkConfirmationDrawn(Now); }
            _audio?.PlayNew(Flow.Cues, Settings.Volume);
        }

        private void OnHudReloaded(PanelRenderer renderer, VisualElement root, int version)
        {
            if (_hud != null && _hudVersion == version) { return; }
            _hudVersion = version;
            _hud = new KoganeHud(root, _font);

            // 作った直後に一度描き、UXML の初期状態を見せない。
            _hud.Render(Flow);
            Flow.MarkConfirmationDrawn(Now);
        }

        /// <summary>画面の点をパネルの座標にする（y を反転、046）。</summary>
        public Vector2? PanelPoint(Vector2 screen)
        {
            var panel = _hud?.Root.panel;
            return panel == null ? (Vector2?)null : RuntimePanelUtils.ScreenToPanel(panel, new Vector2(screen.x, Screen.height - screen.y));
        }

        /// <summary>パネルの点の画面の点（テストと撮影でクリックする位置）。</summary>
        public Vector2? ScreenOfPanel(Vector2 panelPoint)
        {
            var panel = _hud?.Root.panel;
            if (panel == null) { return null; }

            // ScreenToPanel の逆：画面の 2 点から縮尺と原点を求める
            var a = RuntimePanelUtils.ScreenToPanel(panel, Vector2.zero);
            var b = RuntimePanelUtils.ScreenToPanel(panel, new Vector2(100f, 100f));
            var scale = (b - a) / 100f;
            var flipped = new Vector2((panelPoint.x - a.x) / scale.x, (panelPoint.y - a.y) / scale.y);
            return new Vector2(flipped.x, Screen.height - flipped.y);
        }

        /// <summary>左クリック：HUD のボタンとメニューの行を照合して意図にする。何もない所は何もしない。</summary>
        public void PressAt(Vector2 screen, double time)
        {
            if (Flow == null || _hud == null || PanelPoint(screen) is not { } p) { return; }
            if (_hud.HitTest(p, Flow) is { } intent) { Flow.Enqueue(intent.At(time)); }
        }

        /// <summary>入力イベントが起きた時刻。今より後にはしない。</summary>
        private static double NotAfterNow(double time) => Math.Min(time, Now);

        private void ReadInputEvent(InputEventPtr inputEvent, InputDevice device)
        {
            if (Flow == null || EvidenceCapture.IsRunning || device is not Keyboard keyboard ||
                (!inputEvent.IsA<StateEvent>() && !inputEvent.IsA<DeltaStateEvent>())) { return; }

            _keyboards.Read(keyboard.upArrowKey, InputKey.Up, 0, inputEvent);
            _keyboards.Read(keyboard.wKey, InputKey.Up, 1, inputEvent);
            _keyboards.Read(keyboard.downArrowKey, InputKey.Down, 2, inputEvent);
            _keyboards.Read(keyboard.sKey, InputKey.Down, 3, inputEvent);
            _keyboards.Read(keyboard.leftArrowKey, InputKey.Left, 4, inputEvent);
            _keyboards.Read(keyboard.aKey, InputKey.Left, 5, inputEvent);
            _keyboards.Read(keyboard.rightArrowKey, InputKey.Right, 6, inputEvent);
            _keyboards.Read(keyboard.dKey, InputKey.Right, 7, inputEvent);
            _keyboards.Read(keyboard.enterKey, InputKey.Confirm, 8, inputEvent);
            _keyboards.Read(keyboard.numpadEnterKey, InputKey.Confirm, 9, inputEvent);
            _keyboards.Read(keyboard.spaceKey, InputKey.Confirm, 10, inputEvent);
            _keyboards.Read(keyboard.escapeKey, InputKey.Cancel, 11, inputEvent);
            _keyboards.Read(keyboard.zKey, InputKey.Buy, 12, inputEvent);
            _keyboards.Read(keyboard.xKey, InputKey.Shelve, 13, inputEvent);
            _keyboards.Read(keyboard.cKey, InputKey.Unshelve, 14, inputEvent);
            _keyboards.Read(keyboard.yKey, InputKey.Accept, 15, inputEvent);
            _keyboards.Read(keyboard.nKey, InputKey.Decline, 16, inputEvent);
            _keyboards.Read(keyboard.backspaceKey, InputKey.Decline, 17, inputEvent);
        }

        private void DeviceChanged(InputDevice device, InputDeviceChange change) =>
            _keyboards.DeviceChanged(device, change, InputState.currentTime);

        /// <summary>
        /// 端末の最終更新より古い押下は、押し直しか前の状態の再通知かを区別できない。確認では、取消を当て、方向と決定は
        /// 選択が確かかどうかの判断にだけ使う。ほかの画面では仕入れや値段の提示を何度も送ってしまうので、当てない。
        /// </summary>
        private bool AcceptKey(InputKey key, double time, PressTiming timing)
        {
            if (!Flow.HasFocus) { return false; }
            if (timing == PressTiming.Current) { return true; }
            if (Flow.Screen != FlowScreen.Confirm) { return false; }
            if (key == InputKey.Cancel) { return true; }
            Flow.Enqueue(Intent.LatePress(key, NotAfterNow(time)));
            return false;
        }

        // 1 回の更新に届いた押下と移動が 1 つにまとめられると、押した位置が移動した先の項目になる。確認の間だけ、まとめない。
        // 設定は全ての端末と部品で共通なので、最後の確認が終わった時に、自分で変えた値だけを戻す。
        private static int _confirmations;
        private static InputSettings? _changedSettings;
        private bool _separatesPress;

        private void SyncPressPosition()
        {
            var needed = isActiveAndEnabled && !EvidenceCapture.IsRunning && Flow is { Screen: FlowScreen.Confirm, HasFocus: true };
            if (needed == _separatesPress) { return; }
            _separatesPress = needed;
            if (needed)
            {
                if (++_confirmations == 1 && !InputSystem.settings.disableRedundantEventsMerging)
                {
                    _changedSettings = InputSystem.settings;
                    _changedSettings.disableRedundantEventsMerging = true;
                }

                return;
            }

            if (--_confirmations != 0) { return; }
            if (_changedSettings != null && _changedSettings.disableRedundantEventsMerging) { _changedSettings.disableRedundantEventsMerging = false; }
            _changedSettings = null;
        }

        private void BindMouse()
        {
            var action = new InputAction("Mouse_left", InputActionType.Button, "<Mouse>/leftButton");
            action.performed += context =>
            {
                if (!isActiveAndEnabled || Flow == null || EvidenceCapture.IsRunning || context.control.device is not Mouse mouse) { return; }

                // ほかの部品が設定を戻していたら、確認で押した位置が確かではない。
                if (Flow.Screen == FlowScreen.Confirm && !InputSystem.settings.disableRedundantEventsMerging) { return; }
                PressAt(mouse.position.ReadValue(), NotAfterNow(context.time));
            };
            _actions.Add(action);
        }
    }
}
