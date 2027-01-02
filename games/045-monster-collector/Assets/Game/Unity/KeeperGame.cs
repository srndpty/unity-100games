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
    /// <summary>冒険のセーブとクリア記録の保存先の組。隔離するかは、必ず両方まとめて決める。</summary>
    public sealed class KeeperStores
    {
        public KeeperStores(ISaveStore save, ISaveStore records)
        {
            Save = save ?? throw new ArgumentNullException(nameof(save));
            Records = records ?? throw new ArgumentNullException(nameof(records));
        }

        public ISaveStore Save { get; }

        public ISaveStore Records { get; }

        /// <summary>両方とも、遊ぶ人のファイルに触れない保存先か。</summary>
        public bool Isolated => Save is MemorySaveStore && Records is MemorySaveStore;

        /// <summary>隔離するならメモリ、しないなら遊ぶ人のファイル。</summary>
        public static KeeperStores Create(bool isolated) => isolated
            ? new KeeperStores(new MemorySaveStore(), new MemorySaveStore())
            : new KeeperStores(
                new FileSaveStore(Path.Combine(Application.persistentDataPath, KeeperGame.SaveFileName), KeeperFlow.MaxSaveFileBytes),
                new FileSaveStore(Path.Combine(Application.persistentDataPath, KeeperGame.RecordFileName), KeeperFlow.MaxRecordFileBytes));
    }

    /// <summary>
    /// シーンの進行役。物理キーごとの入力を <see cref="Intent"/> にして <see cref="KeeperFlow"/> に渡し、
    /// 地図の Stage・戦闘の Stage・HUD・効果音をその Tick の状態に合わせる。
    /// </summary>
    public sealed class KeeperGame : MonoBehaviour
    {
        public const string SaveFileName = "thornwild_save.txt";
        public const string RecordFileName = "thornwild_records.txt";

        private static int _bootSeed;
        private static bool _bootSeedReady;
        private static KeeperStores? _storeOverride;

        [SerializeField] private KeeperSettings? _settings;
        [SerializeField] private TextAsset? _types;
        [SerializeField] private TextAsset? _statuses;
        [SerializeField] private TextAsset? _moves;
        [SerializeField] private TextAsset? _species;
        [SerializeField] private TextAsset? _world;
        [SerializeField] private PanelRenderer? _hudRenderer;
        [SerializeField] private Camera? _camera;
        [SerializeField] private KeeperMapStage[] _mapStages = Array.Empty<KeeperMapStage>();
        [SerializeField] private KeeperBattleStage? _battleStage;

        private const int KeyboardBindings = 16;
        private KeyboardHolds<InputButton> _keyboards = null!;
        private KeeperAudio? _audio;
        private KeeperHud? _hud;
        private Font? _font;
        private int _hudVersion = -1;
        private Autopilot? _autoplay;
        private double _autoplayTicks;
        private InputAction? _autoplayToggle;

        /// <summary>1 フレームに進める自動プレイの Tick の上限（処理落ちで一度に進めすぎない）。</summary>
        public const int MaxAutoplayTicksPerFrame = 40;

        public KeeperFlow Flow { get; private set; } = null!;

        public MonsterData Data { get; private set; } = null!;

        public KeeperSettings Settings => _settings!;

        public KeeperHud? Hud => _hud;

        public Camera ViewCamera => _camera!;

        public IReadOnlyList<KeeperMapStage> MapStages => _mapStages;

        public KeeperBattleStage BattleStage => _battleStage!;

        public ISaveStore SaveStore { get; private set; } = null!;

        public ISaveStore RecordStore { get; private set; } = null!;

        /// <summary>Awake が最初に読んだ保存先（撮影の隔離の確認）。</summary>
        public KeeperStores FirstStores { get; private set; } = null!;

        /// <summary>眺める自動プレイの最中（操縦役が人の間合いで操作し、<see cref="KeeperSettings.AutoplaySpeed"/> 倍で進む）。</summary>
        public bool IsAutoplaying => _autoplay != null;

        /// <summary>眺める自動プレイを始める・止める（F9）。止めたらキー操作に戻る。</summary>
        public void SetAutoplay(bool on)
        {
            if (on == IsAutoplaying) { return; }
            _autoplay = on ? new Autopilot { HumanPace = true, SaveAtCenter = false } : null;
            _autoplayTicks = 0;

            // 自動プレイのクリアは人の記録に混ぜない（Flow が冒険ごとに覚える）。
            Flow.AutoplayActive = on;

            // フォーカスを失って止まっていたら、自動プレイを始めた時点で再開する。
            if (on) { Flow.Resume(); }

            // 自動プレイの間はフォーカスの通知を無視していたので、止めたら今のフォーカスに合わせる。
            if (!on && !EvidenceCapture.IsRunning && !Application.isBatchMode) { Flow.OnFocusChanged(Application.isFocused); }
            Render();
        }

        /// <summary>PlayMode テスト用：シーンを読み直しても同じ保存領域を使う。両方とも null で解除し、片方だけの差し替えは断る。</summary>
        public static void SetStoresForTests(ISaveStore? save, ISaveStore? records) =>
            _storeOverride = save == null && records == null ? null : new KeeperStores(save!, records!);

        /// <summary>Domain Reload を切ったエディタでは静的な値が残る。中断したテストの差し替えを、次に遊ぶときへ持ち越さない。</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ClearOverrides() => SetStoresForTests(null, null);

        /// <summary>保存領域とシードを差し替えて Flow を作り直す（撮影・テスト）。</summary>
        public void Reinitialize(ISaveStore save, ISaveStore records, int seed)
        {
            SaveStore = save ?? throw new ArgumentNullException(nameof(save));
            RecordStore = records ?? throw new ArgumentNullException(nameof(records));
            _keyboards.Clear();
            Flow = new KeeperFlow(Data, SaveStore, RecordStore, seed, _settings!.ToFlowSettings());
            _audio?.SyncBaseline(Flow.Cues);
            Render();
        }

        private void Awake()
        {
            if (_settings == null || _types == null || _statuses == null || _moves == null || _species == null || _world == null ||
                _hudRenderer == null || _camera == null || _battleStage == null)
            {
                throw new InvalidOperationException("KeeperGame の SerializeField が未設定です。");
            }

            _keyboards = new(KeyboardBindings, AcceptKey,
                (time, button, down, slot, id) => Flow.Enqueue(new Intent(button, slot, down, id), time));
            _settings.Validate();
            Data = MonsterData.Load(_types.text, _statuses.text, _moves.text, _species.text, _world.text);
            if (!_bootSeedReady)
            {
                _bootSeed = (Environment.TickCount & 0x7FFFFFFF) | 1;
                _bootSeedReady = true;
            }

            // 再戦のたびに時刻を読まず、起動時の値から進める（010）。
            var seed = EvidenceCapture.IsRunning ? EvidenceCapture.Seed : _bootSeed;
            _bootSeed = unchecked(_bootSeed * 1664525 + 1013904223) & 0x7FFFFFFF;
            FirstStores = SaveIsolation.Choose(_storeOverride, KeeperStores.Create);
            SaveStore = FirstStores.Save;
            RecordStore = FirstStores.Records;
            Flow = new KeeperFlow(Data, SaveStore, RecordStore, seed, _settings.ToFlowSettings());

            var source = GetComponent<AudioSource>();
            if (source == null) { source = gameObject.AddComponent<AudioSource>(); }
            _audio = new KeeperAudio(source);
            _audio.SyncBaseline(Flow.Cues);

            _autoplayToggle = new InputAction("Autoplay", InputActionType.Button, "<Keyboard>/f9");
            _autoplayToggle.performed += _ =>
            {
                if (!EvidenceCapture.IsRunning) { SetAutoplay(!IsAutoplaying); }
            };
            _autoplayToggle.Enable();
            if (!EvidenceCapture.IsRunning && Array.IndexOf(Environment.GetCommandLineArgs(), "-autoplay") >= 0) { SetAutoplay(true); }

            _font = Font.CreateDynamicFontFromOSFont(new[] { "Yu Gothic UI", "Yu Gothic", "Meiryo", "MS Gothic", "Arial" }, 28);
            _hudRenderer.RegisterUIReloadCallback(OnHudReloaded);
            Render();
        }

        private void OnDestroy()
        {
            _autoplayToggle?.Dispose();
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
            // 撮影中と眺める自動プレイの間は、フォーカスで止めない（038。自動プレイは人のキーで再開できないので止めない）。
            if (Flow == null || EvidenceCapture.IsRunning || IsAutoplaying) { return; }
            // 確認は、描き直すまで押下を受け付けない（失う前の選択を見たままの操作を当てない）。
            if (hasFocus && !Flow.HasFocus && Confirming) { _shownVersion = -1; }
            Flow.OnFocusChanged(hasFocus);
        }

        private void Update()
        {
            if (_autoplay != null && !EvidenceCapture.IsRunning)
            {
                StepAutoplay(Time.timeScale > 0f ? Time.unscaledDeltaTime : 0);
            }
            else if (!EvidenceCapture.IsRunning)
            {
                // 遊んだ時間の計測は maximumDeltaTime で切られない実時間で（017）。
                Flow.UpdateFrame(Time.timeScale > 0f ? Time.unscaledDeltaTime : 0);
            }

            Render();
        }

        /// <summary>
        /// 自動プレイを実時間 × 速さぶん進める。1 Tick ごとに操縦役が 1 回まで操作する。キー操作は捨てる（F9 だけ効く）。
        /// </summary>
        public void StepAutoplay(double deltaSeconds)
        {
            if (_autoplay == null) { return; }

            // 人の P で一時停止・P か決定で再開できる。止めている間は自動でも進めない。
            Flow.ApplyPauseInputOnly();
            if (Flow.IsPaused)
            {
                _autoplayTicks = 0;
                return;
            }

            _autoplayTicks += Math.Max(0, deltaSeconds) * 60.0 * _settings!.AutoplaySpeed;
            var ticks = Math.Min(MaxAutoplayTicksPerFrame, (int)Math.Floor(_autoplayTicks));
            _autoplayTicks = Math.Min(_autoplayTicks - ticks, 1.0);
            for (int i = 0; i < ticks; i++)
            {
                // クリアしたら結果画面で止めて、人の操作に戻す（2 周目に入らない）。
                if (Flow.Screen == FlowScreen.Result)
                {
                    SetAutoplay(false);
                    return;
                }

                _autoplay.Step(Flow);
                Flow.StepTicks(1);
            }
        }

        /// <summary>今の Flow の状態を Stage・HUD・音へ反映する。</summary>
        public void Render()
        {
            if (Flow == null || _camera == null || _battleStage == null) { return; }
            var screen = Flow.Screen;
            var world = Flow.World;
            var inBattle = screen == FlowScreen.Battle && Flow.Presenter != null;
            _battleStage.gameObject.SetActive(inBattle);
            if (inBattle)
            {
                foreach (var s in _mapStages) { s.gameObject.SetActive(false); }
                _battleStage.Show(Flow.Presenter!);
                _camera.orthographicSize = OrthoSize(5.2f, 9.4f);
                _camera.transform.position = new Vector3(0f, 0f, -10f);
            }
            else
            {
                var playing = world != null && screen != FlowScreen.Title && screen != FlowScreen.HowTo && screen != FlowScreen.Result && screen != FlowScreen.RecordConfirm && screen != FlowScreen.StarterPick;
                var mapId = playing ? world!.Explorer.MapId : Data.Rules.StartMapId;
                KeeperMapStage? active = null;
                foreach (var s in _mapStages)
                {
                    var match = string.Equals(s.MapId, mapId, StringComparison.Ordinal);
                    s.gameObject.SetActive(match);
                    if (match) { active = s; }

                    // タイトルでは見えていない Stage も初期の姿に戻す（前の試合の倒したトレーナーを残さない、021）。
                    if (!playing) { s.ShowPreview(Data); }
                }

                if (active != null)
                {
                    var map = Data.Map(mapId);
                    Vector3 focus;
                    if (playing)
                    {
                        active.Show(world!, out focus);
                    }
                    else
                    {
                        // タイトルでは初期の姿に戻す（021）。
                        active.ShowPreview(Data);
                        focus = active.transform.TransformPoint(new Vector3(map.Width * 0.5f, map.Height * 0.5f, 0f));
                    }

                    var half = OrthoSize(5.6f, 9.6f);
                    _camera.orthographicSize = half;
                    var halfW = half * _camera.aspect;
                    _camera.transform.position = new Vector3(Clamp(focus.x, map.Width, halfW), Clamp(focus.y, map.Height, half), -10f);
                }
            }

            _hud?.Render(Flow, Data, IsAutoplaying ? _settings!.AutoplaySpeed : 0f);
            if (_hud != null) { MarkConfirmation(); }
            _audio?.PlayNew(Flow.Cues, _settings!.Volume);
        }

        private void OnHudReloaded(PanelRenderer renderer, VisualElement root, int version)
        {
            if (_hud != null && _hudVersion == version) { return; }
            _hudVersion = version;
            _hud = new KeeperHud(root, _font);

            // 作った直後に一度描き、UXML の初期状態を見せない。
            _hud.Render(Flow, Data, IsAutoplaying ? _settings!.AutoplaySpeed : 0f);
            if (_hud != null) { MarkConfirmation(); }
        }

        private void ReadInputEvent(InputEventPtr inputEvent, InputDevice device)
        {
            if (Flow == null || EvidenceCapture.IsRunning || device is not Keyboard keyboard ||
                (!inputEvent.IsA<StateEvent>() && !inputEvent.IsA<DeltaStateEvent>())) { return; }

            _keyboards.Read(keyboard.upArrowKey, InputButton.Up, 0, inputEvent);
            _keyboards.Read(keyboard.wKey, InputButton.Up, 1, inputEvent);
            _keyboards.Read(keyboard.downArrowKey, InputButton.Down, 2, inputEvent);
            _keyboards.Read(keyboard.sKey, InputButton.Down, 3, inputEvent);
            _keyboards.Read(keyboard.leftArrowKey, InputButton.Left, 4, inputEvent);
            _keyboards.Read(keyboard.aKey, InputButton.Left, 5, inputEvent);
            _keyboards.Read(keyboard.rightArrowKey, InputButton.Right, 6, inputEvent);
            _keyboards.Read(keyboard.dKey, InputButton.Right, 7, inputEvent);
            _keyboards.Read(keyboard.zKey, InputButton.Confirm, 8, inputEvent);
            _keyboards.Read(keyboard.enterKey, InputButton.Confirm, 9, inputEvent);
            _keyboards.Read(keyboard.spaceKey, InputButton.Confirm, 10, inputEvent);
            _keyboards.Read(keyboard.numpadEnterKey, InputButton.Confirm, 11, inputEvent);
            _keyboards.Read(keyboard.xKey, InputButton.Cancel, 12, inputEvent);
            _keyboards.Read(keyboard.escapeKey, InputButton.Cancel, 13, inputEvent);
            _keyboards.Read(keyboard.backspaceKey, InputButton.Cancel, 14, inputEvent);
            _keyboards.Read(keyboard.pKey, InputButton.Pause, 15, inputEvent);
        }

        private void DeviceChanged(InputDevice device, InputDeviceChange change) =>
            _keyboards.DeviceChanged(device, change, InputState.currentTime);

        /// <summary>
        /// 端末の最終更新より古い押下は、押し直しか前の状態の再通知かを区別できない。確認では、取消を当て、方向と決定は
        /// 選択が確かかどうかの判断にだけ使う。ほかの画面では会話や歩きを何度も進めてしまうので、当てない。
        /// </summary>
        private bool AcceptKey(InputButton button, double time, PressTiming timing)
        {
            if (!AcceptPress(time, button == InputButton.Confirm)) { return false; }
            if (timing == PressTiming.Current) { return true; }
            if (!Confirming) { return false; }
            if (button == InputButton.Cancel) { return true; }
            Flow.Enqueue(new Intent(button, 0, true, late: true), time);
            return false;
        }

        private float OrthoSize(float minHalfHeight, float minHalfWidth)
        {
            var aspect = _camera != null && _camera.aspect > 0.1f ? _camera.aspect : 16f / 9f;
            return Mathf.Max(minHalfHeight, minHalfWidth / aspect);
        }

        private static float Clamp(float target, float span, float half) =>
            span <= half * 2f ? span * 0.5f : Mathf.Clamp(target, half, span - half);

        private int _shownVersion = -1;
        private double _shownAt;
        private bool _waiting;
        private double _readyAt;
        private bool Confirming => Flow.Screen is FlowScreen.RecordConfirm or FlowScreen.SaveOverwriteConfirm;
        private int _afterVersion = -1;
        private double _closedAt;

        private void MarkConfirmation()
        {
            if (!Confirming)
            {
                if (_shownVersion >= 0)
                {
                    _afterVersion = Flow.ConfirmationVersion;
                    _closedAt = _readyAt = InputState.currentTime;
                    _shownVersion = -1;
                }

                if (_afterVersion == Flow.ConfirmationVersion)
                {
                    if (_waiting && !Flow.DecisionWaiting) { _readyAt = InputState.currentTime; }
                    _waiting = Flow.DecisionWaiting;
                }

                return;
            }

            if (_shownVersion != Flow.ConfirmationVersion)
            {
                _shownVersion = Flow.ConfirmationVersion;
                _shownAt = InputState.currentTime;
                _readyAt = _shownAt;
            }

            Flow.MarkConfirmationDrawn(InputState.currentTime);
            if (_waiting && !Flow.DecisionWaiting) { _readyAt = InputState.currentTime; }
            _waiting = Flow.DecisionWaiting;
        }

        private bool AcceptPress(double time, bool decision) =>
            isActiveAndEnabled && (IsAutoplaying || Flow.HasFocus) &&
            (Confirming
                ? _shownVersion == Flow.ConfirmationVersion && time >= (decision ? System.Math.Max(_shownAt, _readyAt) : _shownAt)
                : _afterVersion != Flow.ConfirmationVersion || time >= (decision ? _readyAt : _closedAt));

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
            _shownVersion = -1;
        }
    }
}
