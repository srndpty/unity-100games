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
    /// シーンの進行役。設定から <see cref="FarmFlow"/> を作り、物理キーごとの押下と解放を、起きた時刻つきの <see cref="Intent"/> にして渡す（035・037・042）。
    /// 毎フレーム、今の時刻で <see cref="FarmFlow.Advance"/> を呼び、入力はその時刻を含む Tick に効く（022）。
    /// Stage・HUD・効果音はその Tick の状態を写すだけ。撮影中は実時間でも入力でも進めず、台本が Tick を進める。
    /// </summary>
    public sealed class HidamariGame : MonoBehaviour
    {
        public const string SaveFileName = "hidamari-save.txt";

        private static int? _seedOverride;
        private static HidamariSettings? _settingsOverride;
        private static ISaveStore? _storeOverride;

        [SerializeField] private HidamariSettings? _settings;
        [SerializeField] private PanelRenderer? _hudRenderer;
        [SerializeField] private Camera? _camera;
        [SerializeField] private HidamariStage? _stage;

        private const int KeyboardBindings = 21;
        private KeyboardHolds<InputButton> _keyboards = null!;
        private HidamariAudio? _audio;
        private HidamariHud? _hud;
        private Font? _font;
        private int _hudVersion = -1;
        private bool _quitCalled;

        /// <summary>入力の時刻と Flow の時計（<see cref="InputAction.CallbackContext.time"/> と同じ時計）。</summary>
        public static double Now => Time.realtimeSinceStartupAsDouble;

        /// <summary>終了の処理（PlayMode テストでは差し替えてエディタを閉じない）。</summary>
        public static Action QuitHandler { get; set; } = Application.Quit;

        public FarmFlow Flow { get; private set; } = null!;

        public HidamariSettings Settings => _settingsOverride ?? _settings!;

        public HidamariHud? Hud => _hud;

        public HidamariStage Stage => _stage!;

        public Camera ViewCamera => _camera!;

        public ISaveStore Store { get; private set; } = null!;

        /// <summary>Awake が最初に使った保存先（隔離の確認用。後の差し替えでは変わらない）。</summary>
        public ISaveStore FirstStore { get; private set; } = null!;

        /// <summary>PlayMode テスト用：シーンを読み直しても同じ最初のシード・設定・保存領域を使う。</summary>
        public static void SetOverridesForTests(int? firstSeed, HidamariSettings? settings, ISaveStore? store)
        {
            _seedOverride = firstSeed;
            _settingsOverride = settings;
            _storeOverride = store;
        }

        /// <summary>Domain Reload を切ったエディタでは静的な値が残る。中断したテストの差し替えを、次に遊ぶときへ持ち越さない。</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ClearOverrides() => SetOverridesForTests(null, null, null);

        /// <summary>
        /// 最初の保存先。ふだんは persistentDataPath、バッチ実行・撮影中は通常プレイのセーブを汚さないよう一時フォルダを使い、終了時に消す。
        /// </summary>
        public static ISaveStore CreateStore(bool isolated)
        {
            var folder = isolated ? IsolatedSaveFolder.Current : Application.persistentDataPath;
            return new FileSaveStore(Path.Combine(folder, SaveFileName), FarmSaveCodec.MaxFileBytes);
        }

        /// <summary>この実行の一時フォルダを使う保存先か。</summary>
        public static bool IsIsolated(ISaveStore store) =>
            store is FileSaveStore file && file.FilePath == Path.GetFullPath(Path.Combine(IsolatedSaveFolder.Current, SaveFileName));

        /// <summary>撮影中に隔離していない保存先を選んだら、読む・書く・消す前に止める。</summary>
        public static void RequireIsolatedCapture(ISaveStore store, bool capturing)
        {
            if (capturing && !IsIsolated(store)) { throw new InvalidOperationException("撮影中に、隔離していない保存先を選びました。"); }
        }

        /// <summary>最初のシードを差し替えて Flow を作り直す（撮影・テスト）。</summary>
        public void Reinitialize(int firstSeed)
        {
            _keyboards.Clear();
            Flow = CreateFlow(firstSeed);
            _audio?.SyncBaseline(Flow.Cues);
            Render();
        }

        private FarmFlow CreateFlow(int seed) => new(Settings.ToConfig(), Store, seed, Settings.ToFlowSettings());

        private void Awake()
        {
            if (_settings == null || _hudRenderer == null || _camera == null || _stage == null)
            {
                throw new InvalidOperationException("HidamariGame の SerializeField が未設定です。");
            }

            _keyboards = new(KeyboardBindings, AcceptKey, (time, button, down, slot, id) =>
            {
                if (down) { Flow.Press(button, slot, NotAfterNow(time), id); }
                else { Flow.Release(button, slot, NotAfterNow(time), id); }
            });

            Settings.Validate();
            var stageError = _stage.Mismatch();
            if (stageError != null) { throw new InvalidOperationException("Stage が合いません：" + stageError); }

            Store = FirstStore = SaveIsolation.Choose(_storeOverride, CreateStore);

            // Flow は作るときにセーブを読むので、撮影台本の確認より先にここで確かめる。
            RequireIsolatedCapture(Store, EvidenceCapture.IsRunning);

            // 撮影中は固定のシード。ふだんは起動時の値から試合ごとに進める（010）。
            var seed = EvidenceCapture.IsRunning ? EvidenceCapture.Seed : _seedOverride ?? Environment.TickCount;
            Flow = CreateFlow(seed);

            var source = GetComponent<AudioSource>();
            if (source == null) { source = gameObject.AddComponent<AudioSource>(); }
            _audio = new HidamariAudio(source);
            _audio.SyncBaseline(Flow.Cues);

            _font = Font.CreateDynamicFontFromOSFont(new[] { "Yu Gothic UI", "Yu Gothic", "Meiryo", "MS Gothic", "Arial" }, 32);
            _hudRenderer.RegisterUIReloadCallback(OnHudReloaded);
            Render();
        }

        private void OnEnable()
        {
            InputSystem.onDeviceChange += DeviceChanged;
            InputSystem.onEvent += ReadInputEvent;
        }

        /// <summary>無効の間の解放・取消・方向は届かないので、押しているキーを忘れ、確認は描き直すまで受け付けない。</summary>
        private void OnDisable()
        {
            InputSystem.onEvent -= ReadInputEvent;
            InputSystem.onDeviceChange -= DeviceChanged;
            _keyboards?.Clear();
            Flow?.ResetInput();
        }

        private void OnDestroy()
        {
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
        }

        private void Update()
        {
            // 撮影中とテストで実時間を止めた間（timeScale 0）は時計で進めない（台本とテストが Tick を進める）
            if (!EvidenceCapture.IsRunning && Time.timeScale > 0f) { Flow.Advance(Now); }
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
            _camera.orthographicSize = StageLayout.CameraSizeFor(aspect);
            _camera.transform.position = StageLayout.CameraPosition;
            _stage.Show(Flow);
            _hud?.Render(Flow);
            if (_hud != null) { Flow.MarkConfirmationDrawn(Now); }
            _audio?.PlayNew(Flow.Cues, Settings.Volume);
        }

        private void OnHudReloaded(PanelRenderer renderer, VisualElement root, int version)
        {
            if (_hud != null && _hudVersion == version) { return; }
            _hudVersion = version;
            _hud = new HidamariHud(root, _font);

            // 作った直後に一度描き、UXML の初期状態を見せない。
            _hud.Render(Flow);
            Flow.MarkConfirmationDrawn(Now);
        }

        /// <summary>入力イベントが起きた時刻。今より後にはしない。</summary>
        private static double NotAfterNow(double time) => Math.Min(time, Now);

        private void ReadInputEvent(InputEventPtr inputEvent, InputDevice device)
        {
            if (Flow == null || EvidenceCapture.IsRunning || device is not Keyboard keyboard ||
                (!inputEvent.IsA<StateEvent>() && !inputEvent.IsA<DeltaStateEvent>())) { return; }

            _keyboards.Read(keyboard.wKey, InputButton.Up, 0, inputEvent);
            _keyboards.Read(keyboard.upArrowKey, InputButton.Up, 1, inputEvent);
            _keyboards.Read(keyboard.sKey, InputButton.Down, 2, inputEvent);
            _keyboards.Read(keyboard.downArrowKey, InputButton.Down, 3, inputEvent);
            _keyboards.Read(keyboard.aKey, InputButton.Left, 4, inputEvent);
            _keyboards.Read(keyboard.leftArrowKey, InputButton.Left, 5, inputEvent);
            _keyboards.Read(keyboard.dKey, InputButton.Right, 6, inputEvent);
            _keyboards.Read(keyboard.rightArrowKey, InputButton.Right, 7, inputEvent);
            _keyboards.Read(keyboard.spaceKey, InputButton.Use, 8, inputEvent);
            _keyboards.Read(keyboard.jKey, InputButton.Use, 9, inputEvent);
            _keyboards.Read(keyboard.enterKey, InputButton.Confirm, 10, inputEvent);
            _keyboards.Read(keyboard.numpadEnterKey, InputButton.Confirm, 11, inputEvent);
            _keyboards.Read(keyboard.escapeKey, InputButton.Cancel, 12, inputEvent);
            _keyboards.Read(keyboard.digit1Key, InputButton.ToolHoe, 13, inputEvent);
            _keyboards.Read(keyboard.numpad1Key, InputButton.ToolHoe, 14, inputEvent);
            _keyboards.Read(keyboard.digit2Key, InputButton.ToolCan, 15, inputEvent);
            _keyboards.Read(keyboard.numpad2Key, InputButton.ToolCan, 16, inputEvent);
            _keyboards.Read(keyboard.digit3Key, InputButton.ToolSeeds, 17, inputEvent);
            _keyboards.Read(keyboard.numpad3Key, InputButton.ToolSeeds, 18, inputEvent);
            _keyboards.Read(keyboard.qKey, InputButton.PrevSeed, 19, inputEvent);
            _keyboards.Read(keyboard.eKey, InputButton.NextSeed, 20, inputEvent);
        }

        private void DeviceChanged(InputDevice device, InputDeviceChange change) =>
            _keyboards.DeviceChanged(device, change, InputState.currentTime);

        /// <summary>
        /// 端末の最終更新より古い押下は、押し直しか前の状態の再通知かを区別できない。確認では、取消を当て、方向と決定は
        /// 選択が確かかどうかの判断にだけ使う。ほかの画面では道具や歩きを何度も効かせてしまうので、当てない。
        /// </summary>
        private bool AcceptKey(InputButton button, double time, PressTiming timing)
        {
            if (!Flow.HasFocus) { return false; }
            if (timing == PressTiming.Current) { return true; }
            if (Flow.Screen != FlowScreen.Confirm) { return false; }
            if (button == InputButton.Cancel) { return true; }
            Flow.Enqueue(Intent.LatePress(button, NotAfterNow(time)));
            return false;
        }
    }
}
