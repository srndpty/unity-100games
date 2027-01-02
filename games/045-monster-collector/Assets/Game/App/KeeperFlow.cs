using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using Game.Core;
using IntGeometry;
using SaveText;

namespace Game.App
{
    public enum FlowScreen
    {
        Title = 1,
        HowTo = 2,
        StarterPick = 3,
        Field = 4,
        FieldMenu = 5,
        Party = 6,
        Dex = 7,
        CenterMenu = 8,
        Storage = 9,
        Battle = 10,
        LearnMove = 11,
        Result = 12,

        /// <summary>読めないクリア記録を捨てて作り直すかの確認（結果画面かタイトルから開く）。</summary>
        RecordConfirm = 13,

        /// <summary>今の冒険のものと分からない冒険のセーブを、上書きするかの確認（回復所から開く）。</summary>
        SaveOverwriteConfirm = 14,
    }

    /// <summary>戦闘画面のメニューの段。<see cref="Playing"/> は出来事を見せている間（入力は文送りだけ）。</summary>
    public enum BattleMenu
    {
        Playing = 0,
        Root = 1,
        Moves = 2,
        Switch = 3,
        Items = 4,
        PotionTarget = 5,

        /// <summary>倒れた味方の交代先を選ぶ（取り消せない）。</summary>
        ForcedSwitch = 6,
    }

    public sealed class MenuItem
    {
        public MenuItem(string label, bool enabled, string detail = "")
        {
            Label = label;
            Enabled = enabled;
            Detail = detail;
        }

        public string Label { get; }

        public bool Enabled { get; }

        public string Detail { get; }
    }

    /// <summary>遊んで決める値（Unity では設定アセットから渡す）。</summary>
    public sealed class FlowSettings
    {
        public int TickRate { get; set; } = 60;
        public int MaxTicksPerFrame { get; set; } = 6;

        /// <summary>文のある出来事を見せる Tick（決定キーで送れる）。</summary>
        public int TextTicks { get; set; } = 54;

        /// <summary>HP だけが動く出来事の Tick。</summary>
        public int QuietTicks { get; set; } = 16;

        /// <summary>文が出てから送れるようになるまでの Tick（連打で読み飛ばしすぎない）。</summary>
        public int MinTicks { get; set; } = 6;
    }

    /// <summary>
    /// 画面の遷移とユースケース。入力（意図）を受けてメニューを動かし、Core の世界・戦闘へコマンドを渡す。
    /// 時間は Tick で進み、戦闘の出来事は <see cref="BattlePresenter"/> が Tick で見せる。
    /// </summary>
    public sealed class KeeperFlow
    {
        /// <summary>ぶつかる音の最短の間隔（Tick）。</summary>
        public const int BumpCooldownTicks = 20;

        /// <summary>
        /// 上書き・つくりなおしの確認を開いた・閉じた直後と、記録を操作した直後に、決定の連打を捨てる Tick。
        /// 捨てるのは決定だけで、方向キーを押せばすぐ選べる。連打しても延びない。
        /// </summary>
        public const int GuardTicks = 30;

        /// <summary>
        /// 冒険のセーブとして読むバイト数の上限。最大の正当なセーブ（手持ち 6・ボックス 30）は約 3,000 文字で、
        /// 1 文字 4 バイト（UTF-32）・CRLF・BOM に変換されていても収まる。超えたら「読めない」として守る。
        /// </summary>
        public const int MaxSaveFileBytes = 64 * 1024;

        /// <summary>クリア記録として読むバイト数の上限。最大の正当な記録は 100 文字程度。</summary>
        public const int MaxRecordFileBytes = 4 * 1024;

        private readonly SnapshotSave<World> _adventure;
        private readonly TallySave<ClearTally> _clears;
        private readonly TallyRecovery<ClearTally> _recovery;
        private readonly List<Exception> _storeErrors = new();
        private static readonly TitleOption[] _titleWithSave = { TitleOption.NewGame, TitleOption.Continue, TitleOption.HowTo };
        private static readonly TitleOption[] _titleWithoutSave = { TitleOption.NewGame, TitleOption.HowTo };
        private static readonly string[] _resultItems = { "タイトルへ" };
        private readonly FlowSettings _settings;
        private readonly RandomSeries _seedRng;
        private readonly List<(Intent Intent, (int Menu, int Screen) Epoch, double Time)> _intents = new();
        private readonly Queue<string> _dialogue = new();
        private readonly List<(Direction Dir, int KeySlot, long Device)> _heldKeys = new();
        private readonly List<Direction> _heldOrder = new();
        private List<MenuItem> _items = new();
        private Action? _afterDialogue;
        private double _accumulator;
        private int _swapFrom = -1;
        private Direction? _tapStep;
        private int _bumpCooldown;
        private double _playAccumulator;
        private string _resultMessage = string.Empty;
        private RecoveryMenu _menu = new();
        private FlowScreen _confirmFrom;
        private OverwriteTicket? _overwrite;
        private long _guardUntil;

        /// <summary>
        /// 入力の意味が変わった境目の版。受け取った時点の版を入力に持たせ、当てるときの版と比べる。
        /// Menu は画面・一時停止・会話の有無・作り直した項目が替わるたびに進み、決定と方向に使う（同じ会話の文送りでは進まない）。
        /// Screen はそのうち項目の作り直しと確認の開閉を除いたもので、キャンセルに使う（確認を開いた直後の「やめる」を効かせる）。
        /// </summary>
        private (int Menu, int Screen) _epoch;
        private FlowScreen _screen;
        private bool _isPaused;
        private string _dialogueText = string.Empty;
        private TitleOption[] _titleOptions = _titleWithoutSave;

        /// <summary>タイトルのふだんの項目（復旧の操作は <see cref="RecoveryMenu"/> が挟む）。</summary>
        private enum TitleOption
        {
            NewGame,
            Continue,
            HowTo,
        }

        public KeeperFlow(MonsterData data, ISaveStore save, ISaveStore records, int initialSeed, FlowSettings? settings = null)
        {
            Data = data ?? throw new ArgumentNullException(nameof(data));
            if (save == null) { throw new ArgumentNullException(nameof(save)); }
            if (records == null) { throw new ArgumentNullException(nameof(records)); }
            _settings = settings ?? new FlowSettings();
            _seedRng = new RandomSeries(initialSeed);
            _adventure = new SnapshotSave<World>(save, DecodeAdventure);
            _clears = new TallySave<ClearTally>(records, default, t => t.Records.Encode(), DecodeClears, ClearTally.Merge);
            _recovery = new TallyRecovery<ClearTally>(_clears);
            Screen = FlowScreen.Title;
            ShowTitle();
        }

        public MonsterData Data { get; }

        public World? World { get; private set; }

        public BattlePresenter? Presenter { get; private set; }

        public FlowScreen Screen
        {
            get => _screen;
            private set
            {
                if (_screen == value) { return; }
                ChangeInput(screen: !IsConfirm(_screen) && !IsConfirm(value));
                ForgetChoiceTimes();
                _screen = value;
            }
        }

        public BattleMenu BattleMenu { get; private set; }

        public IReadOnlyList<MenuItem> Items => _items;

        public int Cursor { get; private set; }

        /// <summary>今出している会話・案内の文（なければ空）。決定キーで送る。</summary>
        public string Dialogue
        {
            get => _dialogueText;
            private set
            {
                if (value.Length > 0 != InDialogue) { ChangeInput(screen: true); }
                _dialogueText = value;
            }
        }

        public bool InDialogue => Dialogue.Length > 0;

        /// <summary>メニューの見出し（覚えたい技の案内など）。</summary>
        public string Heading { get; private set; } = string.Empty;

        /// <summary>拒否した理由などの短い案内（次の操作で消える）。</summary>
        public string Notice { get; private set; } = string.Empty;

        public bool IsPaused
        {
            get => _isPaused;
            private set
            {
                if (_isPaused == value) { return; }
                ChangeInput(screen: true);
                _isPaused = value;
            }
        }

        public int ConfirmationVersion => _epoch.Screen;
        public bool DecisionWaiting => TotalTicks < _guardUntil;

        public bool HasFocus { get; private set; } = true;

        public bool HasSave { get; private set; }

        /// <summary>タイトルの案内（セーブが読めない理由など）。</summary>
        public string TitleNotice { get; private set; } = string.Empty;

        /// <summary>画面に出すクリア記録。ファイルにあると分かっている分と、まだ書けていない分を合わせたもの。</summary>
        public Records Records => _recovery.Total.Records;

        /// <summary>まだファイルに書けていないクリアがある。</summary>
        public bool HasUnsavedRecords => _recovery.HasUnsaved;

        /// <summary>クリア記録の案内（読めない理由・書けなかった理由・未保存の数を 1 行ずつ）。冒険のセーブの案内（<see cref="TitleNotice"/>）とは分ける。</summary>
        public string RecordNotice
        {
            get
            {
                var read = _recovery.ReadFailure == null ? string.Empty
                    : _clears.Existing == ExistingSave.Vanished ? VanishedRecords
                    : $"クリア記録を 読み込めません（{Shorten(_recovery.ReadFailure)}）。元の記録は そのまま 残しています";

                // 元の記録が読めて書くものもないなら、前の失敗（作り直しの失敗など）はもう知らせない。
                var write = _recovery.WriteFailure == null || (_recovery.ReadFailure == null && !HasUnsavedRecords) ? string.Empty
                    : $"クリアの記録の 保存に 失敗した（{Shorten(_recovery.WriteFailure)}）";
                var unsaved = HasUnsavedRecords ? $"まだ 保存できていない クリアが {_clears.Unsaved.Records.Clears} 回 あります" : string.Empty;
                return JoinLines(JoinLines(read, write), unsaved);
            }
        }

        /// <summary>結果画面に出したクリアの記録（この回）。</summary>
        public long ResultTicks { get; private set; }

        public int SwapFrom => _swapFrom;

        public AudioCues Cues { get; } = new();

        /// <summary>
        /// 眺める自動プレイが動いている。自動プレイが一度でも進めた冒険のクリアは、記録ファイルに残さない（人の成績に混ぜない）。
        /// </summary>
        public bool AutoplayActive { get; set; }

        /// <summary>今の冒険を自動プレイが進めたことがあるか（はじめから・つづきからで消える）。</summary>
        public bool WorldTouchedByAutoplay { get; private set; }

        /// <summary>結果画面に出す案内の全て（記録しなかった・保存した、の後に <see cref="RecordNotice"/>）。</summary>
        public string ResultNotice => JoinLines(_resultMessage, RecordNotice);

        public long TotalTicks { get; private set; }

        /// <summary>押されている方向（最後に押した方向が優先）。</summary>
        public Direction? HeldDirection => _heldOrder.Count == 0 ? null : _heldOrder[_heldOrder.Count - 1];

        // --- 入力 ---

        private double _unlockedAt = double.MinValue;

        /// <summary>確認で最後に当てた方向と、「はい」を選んでいる間に届いた古い決定の時刻。どちらより前の入力も、後から届くことがある。</summary>
        private double _lastDirection = double.MinValue;
        private double _lateDecision = double.MinValue;

        /// <summary>何を選んでいたか分からなくなり、「やめる」へ戻した。描き直すまでの決定は、その選択を見て押したものではない。</summary>
        private bool _doubted;
        private double _doubtDrawnAt = double.MinValue;

        public void Enqueue(Intent intent, double time = double.NaN)
        {
            // 起きた順に当てる。同じ時刻と、時刻のない入力は受け取った順。
            var at = _intents.Count;
            while (at > 0 && _intents[at - 1].Time > time) { at--; }
            _intents.Insert(at, (intent, _epoch, time));
        }

        public void Press(InputButton button, int keySlot = 0) => Enqueue(new Intent(button, keySlot, true));

        public void Release(InputButton button, int keySlot = 0) => Enqueue(new Intent(button, keySlot, false));

        /// <summary>押して離す（テスト・操縦役）。</summary>
        public void Tap(InputButton button)
        {
            Press(button, 7);
            Release(button, 7);
        }

        /// <summary>実時間で進める。たまった入力を順に当ててから、経過時間ぶんの Tick を進める（1 フレームの上限あり）。</summary>
        public void UpdateFrame(double deltaSeconds)
        {
            ApplyIntents();
            var dt = Math.Max(0, deltaSeconds);

            // 遊んだ時間は実時間で数え、ロジックの 1 フレームの Tick 上限から切り離す（017）。一時停止の間は数えない。
            CountPlayTime(dt);
            _accumulator += dt * _settings.TickRate;
            var ticks = (int)Math.Floor(_accumulator);
            _accumulator -= ticks;
            if (ticks > _settings.MaxTicksPerFrame)
            {
                ticks = _settings.MaxTicksPerFrame;
                _accumulator = 0;
            }

            for (int i = 0; i < ticks; i++) { TickOnce(countPlay: false); }
            ThrowStoreErrors();
        }

        /// <summary>1 フレームで遊んだ時間に足す実時間の上限（秒）。止まっていた後の巨大なフレームで飽和させる。</summary>
        public const double MaxPlaySecondsPerFrame = 60.0;

        private void CountPlayTime(double seconds)
        {
            _playAccumulator += Math.Min(seconds, MaxPlaySecondsPerFrame) * _settings.TickRate;
            var whole = (long)Math.Floor(_playAccumulator);
            _playAccumulator -= whole;
            if (World != null && InGame && !IsPaused) { World.AddPlayTicks(whole); }
        }

        /// <summary>
        /// 自動プレイの間の人の入力：一時停止（P）と、一時停止中の再開（P・決定）だけを当て、他のキーと押しているキーは捨てる。
        /// </summary>
        public void ApplyPauseInputOnly()
        {
            while (_intents.Count > 0)
            {
                var intent = _intents[0].Intent;
                _intents.RemoveAt(0);
                if (!intent.Pressed || !InGame) { continue; }
                if (intent.Button == InputButton.Pause) { IsPaused = !IsPaused; }
                else if (intent.Button == InputButton.Confirm && IsPaused) { IsPaused = false; }
                ClearHeld();
            }

            ClearHeld();
        }

        /// <summary>一時停止を解く（眺める自動プレイを始めたとき）。</summary>
        public void Resume()
        {
            IsPaused = false;
            ClearHeld();
        }

        public void FlushIntents()
        {
            ApplyIntents();
            ThrowStoreErrors();
        }

        private void ApplyIntents()
        {
            while (_intents.Count > 0)
            {
                var (intent, epoch, time) = _intents[0];
                _intents.RemoveAt(0);
                Apply(intent, epoch, time);
            }
        }

        /// <summary>Tick を進める（テスト・撮影・自動プレイ）。進めた Tick をそのまま遊んだ時間に数える。</summary>
        public void StepTicks(int ticks)
        {
            ApplyIntents();
            for (int i = 0; i < ticks; i++) { TickOnce(countPlay: true); }
            ThrowStoreErrors();
        }

        /// <summary>フォーカスを失ったら一時停止し、押されているキーと保留の入力を捨てる。復帰しても手で再開する。</summary>
        public void OnFocusChanged(bool hasFocus)
        {
            HasFocus = hasFocus;
            if (hasFocus) { return; }
            ResetInput();
            if (InGame) { IsPaused = true; }
        }

        /// <summary>入力を受け取れなくなった（フォーカス喪失・受け口の停止）。押しているキーと、まだ当てていない入力を捨てる。</summary>
        public void ResetInput()
        {
            _intents.Clear();
            ClearHeld();
            // 消えた入力が「やめる」のつもりだったかもしれないので、見ていない間に承認の選択を残さない（承認には選び直しを求める）。
            if (IsConfirm(Screen)) { Cursor = 0; }
        }

        /// <summary>確認を描いた。戻した選択が見えたので、この後の決定は受け付ける。</summary>
        public void MarkConfirmationDrawn(double time)
        {
            if (!_doubted) { return; }
            _doubted = false;
            _doubtDrawnAt = time;
        }

        private void ChangeInput(bool screen)
        {
            _epoch.Menu++;
            if (screen) { _epoch.Screen++; }
        }

        /// <summary>
        /// 確認への方向・決定が、今の選択に続けて押されたものか。違えば「やめる」へ戻して選び直しを求める。
        /// 複数の端末の入力は、押した順に届くとは限らない。
        /// </summary>
        private bool FollowsChoice(InputButton button, double time)
        {
            if (!double.IsFinite(time)) { return true; }
            var direction = button <= InputButton.Left;
            if (!direction && button != InputButton.Confirm) { return true; }
            var follows = direction ? time > _lateDecision : time >= _lastDirection;
            if (direction) { _lastDirection = Math.Max(_lastDirection, time); }

            // 戻した「やめる」を描く前の方向・決定は、戻る前の選択を見て押したもの。届くのが描いた後でも使わない。
            if (_doubted || time < _doubtDrawnAt) { return false; }
            if (follows) { return true; }
            DoubtChoice();
            return false;
        }

        /// <summary>
        /// 端末が採用しない古い押下。押し直しか前の状態の再通知かを区別できないので、方向は選択を戻し、
        /// 決定は「やめる」を選んでいたと分かるときだけ取消にする。どちらも承認にはしない。
        /// </summary>
        private void ApplyLate(InputButton button, double time)
        {
            if (button <= InputButton.Left)
            {
                if (time >= _lastDirection || time <= _lateDecision) { DoubtChoice(); }
                return;
            }

            if (button != InputButton.Confirm) { return; }
            if (_doubted || time <= _lastDirection) { DoubtChoice(); }
            else if (Cursor == 0) { OnConfirm(); }
            else { _lateDecision = Math.Max(_lateDecision, time); }
        }

        private void DoubtChoice()
        {
            Cursor = 0;
            _doubted = true;
        }

        private void ForgetChoiceTimes()
        {
            _lastDirection = _lateDecision = _doubtDrawnAt = double.MinValue;
            _doubted = false;
        }

        private static bool IsConfirm(FlowScreen screen) => screen is FlowScreen.RecordConfirm or FlowScreen.SaveOverwriteConfirm;

        private bool InGame => Screen != FlowScreen.Title && Screen != FlowScreen.HowTo && Screen != FlowScreen.Result && Screen != FlowScreen.RecordConfirm && Screen != FlowScreen.SaveOverwriteConfirm;

        private void ClearHeld()
        {
            _heldKeys.Clear();
            _heldOrder.Clear();
            _tapStep = null;
            World?.Explorer.ClearBufferedInput();
        }

        private void Apply(Intent intent, (int Menu, int Screen) epoch, double time)
        {
            // フォーカスを失っている間は、入力による遷移（再開を含む）をしない。押しているキーも登録しない。
            if (!HasFocus) { return; }

            // 画面やメニューが替わる前に受け取った押下は、同じ入力の列でも、替わった後の画面には当てない。
            // 解放は必ず当てる。方向は、フィールドへ戻った後なら歩く。一時停止の切り替えは、どの画面でも意味が変わらないので当てる。
            var stale = epoch.Menu != _epoch.Menu;
            if (intent.Late)
            {
                // 受付待ちの間に押した決定は、待ちを解いた方向の後に届いても効かない。
                var waited = intent.Button == InputButton.Confirm && time < _unlockedAt;
                if (IsConfirm(Screen) && !stale && !waited) { ApplyLate(intent.Button, time); }
                return;
            }

            if (intent.Button <= InputButton.Left)
            {
                var dir = (Direction)(int)intent.Button;
                var key = (dir, intent.KeySlot, intent.Device);
                if (intent.Pressed)
                {
                    // 一時停止中に押した方向は登録しない（再開後に歩き出さない。離して押し直せば歩く）。
                    if (IsPaused || (stale && Screen != FlowScreen.Field)) { return; }
                    if (_heldKeys.Contains(key)) { return; }

                    // 1 台のキーボードで同じ向きの別のキーを足しても、ふだんは押し直しにしない。確認では、取りこぼすと承認になるので選び直しとして当てる。
                    var again = _heldKeys.Exists(h => h.Dir == dir && h.Device == intent.Device);
                    _heldKeys.Add(key);
                    var confirming = IsConfirm(Screen);
                    if (again && !confirming) { return; }
                    _heldOrder.Remove(dir);
                    _heldOrder.Add(dir);
                    // 選び直しに使わない方向でも、押していることは覚える。
                    if (confirming && !FollowsChoice(intent.Button, time)) { return; }

                    // 同じ列の後ろに、待ちを解除した方向より前の決定が届くことがある。
                    if (DecisionWaiting && double.IsFinite(time)) { _unlockedAt = time; }
                    if (!IsPaused) { OnDirection(dir); }
                }
                else
                {
                    _heldKeys.Remove(key);
                    if (!_heldKeys.Exists(h => h.Dir == dir)) { _heldOrder.Remove(dir); }
                }

                return;
            }

            if (!intent.Pressed) { return; }
            if (intent.Button == InputButton.Pause)
            {
                if (InGame)
                {
                    IsPaused = !IsPaused;
                    ClearHeld();
                }

                return;
            }

            if (intent.Button == InputButton.Cancel ? epoch.Screen != _epoch.Screen : stale) { return; }
            if (IsPaused)
            {
                // 一時停止は決定キーでも戻せる（手で再開する）。
                if (intent.Button == InputButton.Confirm)
                {
                    IsPaused = false;
                    ClearHeld();
                }

                return;
            }

            if (intent.Button == InputButton.Confirm)
            {
                if (double.IsFinite(time) && time < _unlockedAt) { return; }
                if (IsConfirm(Screen) && !FollowsChoice(intent.Button, time)) { return; }
                OnConfirm();
            }
            else if (intent.Button == InputButton.Cancel) { OnCancel(); }
        }

        // --- Tick ---

        private void TickOnce(bool countPlay)
        {
            TotalTicks++;
            if (IsPaused) { return; }
            if (countPlay && World != null && InGame) { World.AddPlayTicks(1); }
            if (AutoplayActive && World != null) { WorldTouchedByAutoplay = true; }
            switch (Screen)
            {
                case FlowScreen.Field:
                    if (!InDialogue) { TickField(); }
                    break;
                case FlowScreen.Battle:
                    TickBattle();
                    break;
            }
        }

        private void TickField()
        {
            var w = World!;
            var step = w.FieldTick(HeldDirection ?? _tapStep);
            _tapStep = null;
            // 壁に向かって押し続けても、ぶつかる音は一定の Tick に 1 回だけ鳴らす。
            if (_bumpCooldown > 0) { _bumpCooldown--; }
            if (step == FieldStep.Blocked && !w.Explorer.IsMoving && _bumpCooldown == 0)
            {
                Cues.Bump++;
                _bumpCooldown = BumpCooldownTicks;
            }
            if (step == FieldStep.Encounter) { EnterBattle(); }
        }

        private void TickBattle()
        {
            var p = Presenter!;
            p.Tick();
            if (BattleMenu != BattleMenu.Playing || !p.IsIdle) { return; }
            var battle = World!.Battle!;
            if (battle.IsOver)
            {
                AfterBattle();
                return;
            }

            OpenBattleMenu(battle.Phase == BattlePhase.ForcedSwitch ? BattleMenu.ForcedSwitch : BattleMenu.Root);
        }

        // --- 入力の当てはめ ---

        private void OnDirection(Direction dir)
        {
            if (InDialogue) { return; }
            _guardUntil = 0;
            if (Screen == FlowScreen.Field)
            {
                // 歩いている間は 1 つだけ先行入力、止まっていれば次の Tick で歩き出す（同じフレームで離しても 1 歩は歩く）。
                if (World!.Explorer.IsMoving) { World.Explorer.Buffer(dir); }
                else { _tapStep = dir; }
                return;
            }

            if (_items.Count == 0) { return; }
            if (dir == Direction.Up || dir == Direction.Left) { MoveCursor(-1); }
            else { MoveCursor(1); }
        }

        private void MoveCursor(int delta)
        {
            Cursor = (Cursor + delta + _items.Count) % _items.Count;
            Cues.Cursor++;
        }

        private void OnConfirm()
        {
            if (TotalTicks < _guardUntil) { return; }
            Notice = string.Empty;
            if (InDialogue)
            {
                AdvanceDialogue();
                return;
            }

            switch (Screen)
            {
                case FlowScreen.Title: ConfirmTitle(); break;
                case FlowScreen.HowTo: GoTitle(); break;
                case FlowScreen.StarterPick: ConfirmStarter(); break;
                case FlowScreen.Field: Interact(); break;
                case FlowScreen.FieldMenu: ConfirmFieldMenu(); break;
                case FlowScreen.Party: ConfirmParty(); break;
                case FlowScreen.Dex: OpenFieldMenu(); break;
                case FlowScreen.CenterMenu: ConfirmCenter(); break;
                case FlowScreen.Storage: ConfirmStorage(); break;
                case FlowScreen.Battle: ConfirmBattle(); break;
                case FlowScreen.LearnMove: ConfirmLearn(); break;
                case FlowScreen.Result: ConfirmResult(); break;
                case FlowScreen.RecordConfirm: ConfirmRemake(); break;
                case FlowScreen.SaveOverwriteConfirm: ConfirmOverwrite(); break;
            }
        }

        private void OnCancel()
        {
            Notice = string.Empty;
            if (InDialogue) { return; }
            switch (Screen)
            {
                case FlowScreen.HowTo: GoTitle(); break;
                case FlowScreen.Field: OpenFieldMenu(); break;
                case FlowScreen.FieldMenu: CloseToField(); break;
                case FlowScreen.Party:
                    if (_swapFrom >= 0)
                    {
                        _swapFrom = -1;
                        OpenParty();
                    }
                    else
                    {
                        OpenFieldMenu();
                    }

                    break;
                case FlowScreen.Dex: OpenFieldMenu(); break;
                case FlowScreen.CenterMenu: CloseToField(); break;
                case FlowScreen.Storage: OpenCenterMenu(); break;
                case FlowScreen.Battle: CancelBattle(); break;
                case FlowScreen.RecordConfirm: CloseRemake(); break;
                case FlowScreen.SaveOverwriteConfirm: CancelOverwrite(); break;
                default: return;
            }

            Cues.Cancel++;
        }

        private void Reject(string notice)
        {
            Notice = notice;
            Cues.Reject++;
        }

        private bool CursorEnabled(out int index)
        {
            index = Cursor;
            if (index < 0 || index >= _items.Count) { return false; }
            if (!_items[index].Enabled)
            {
                Cues.Reject++;
                return false;
            }

            Cues.Confirm++;
            return true;
        }

        /// <summary>
        /// メニューが替わった境目：続く <see cref="GuardTicks"/> の決定の連打と、もう受け取ってある決定・方向を捨てる。
        /// 押している方向も忘れるので、この後の方向の押下はどのキーでも選び直しとして効く。
        /// </summary>
        private void Guard()
        {
            _unlockedAt = double.MinValue;
            _guardUntil = TotalTicks + GuardTicks;
            ChangeInput(screen: false);
            ClearHeld();
        }

        // --- 保存先 ---

        /// <summary>
        /// 保存先を使う。保存先が例外を投げても、失敗として画面と状態を決め、残りの入力と Tick を進めてから、
        /// 呼ばれた入口（<see cref="ThrowStoreErrors"/>）で投げ直す。遊びの進み方は、失敗を値で返したときと同じになる。
        /// </summary>
        /// <returns>例外の理由。投げなければ null。</returns>
        private string? UseStore(Action use)
        {
            try
            {
                use();
                return null;
            }
            catch (Exception error)
            {
                _storeErrors.Add(error);
                return error.Message;
            }
        }

        private void ThrowStoreErrors()
        {
            if (_storeErrors.Count == 0) { return; }
            var errors = _storeErrors.ToArray();
            _storeErrors.Clear();
            if (errors.Length == 1) { ExceptionDispatchInfo.Capture(errors[0]).Throw(); }
            throw new AggregateException(errors);
        }

        private bool DecodeAdventure(string content, out World value, out string reason)
        {
            var ok = SaveCodec.TryDecode(Data, content, out var world, out var error);
            value = world!;
            reason = error?.Message ?? string.Empty;
            return ok;
        }

        private bool DecodeClears(string content, out ClearTally value, out string reason)
        {
            var ok = Records.TryDecode(content, Data.Species.Count, out var records, out reason);
            value = new ClearTally(records);
            return ok;
        }

        // --- 会話 ---

        private void Say(IEnumerable<string> lines, Action? then)
        {
            foreach (var l in lines)
            {
                if (l.Length > 0) { _dialogue.Enqueue(l); }
            }

            _afterDialogue = then;
            if (Dialogue.Length == 0) { AdvanceDialogue(); }
        }

        private void Say(string line, Action? then) => Say(new List<string> { line }, then);

        private void AdvanceDialogue()
        {
            if (_dialogue.Count > 0)
            {
                Dialogue = _dialogue.Dequeue();
                return;
            }

            Dialogue = string.Empty;
            var then = _afterDialogue;
            _afterDialogue = null;
            then?.Invoke();
        }

        // --- タイトル ---

        /// <summary>2 つの保存先を読み直して、タイトルの項目を作る（書かない）。</summary>
        public void RefreshTitle()
        {
            ReadTitle();
            ThrowStoreErrors();
        }

        private void ReadTitle()
        {
            UseStore(() => _adventure.Reload());
            UseStore(() => _clears.ReloadIfProtected());
            ShowTitle();
        }

        /// <summary>最後に読んで分かったことから、案内と項目を作る（読まない）。</summary>
        private void ShowTitle()
        {
            HasSave = _adventure.Existing == ExistingSave.Valid;
            TitleNotice = _adventure.ExistingReason.Length == 0 ? string.Empty : $"セーブデータを読み込めません（{Shorten(_adventure.ExistingReason)}）";
            if (Screen != FlowScreen.Title) { return; }

            // 読み直しはタイトルへ来るたびに行うので、項目には出さない。
            _titleOptions = HasSave ? _titleWithSave : _titleWithoutSave;
            var items = Array.ConvertAll(_titleOptions, TitleLabel);
            var actions = Array.FindAll(_recovery.Available(), a => a != RecoveryAction.Reload);
            SetMenu(new RecoveryMenu(items, items.Length - 1, actions, RecoveryLabel));
            Cursor = HasSave ? 1 : 0;
        }

        private static string TitleLabel(TitleOption option) => option switch
        {
            TitleOption.NewGame => "はじめから",
            TitleOption.Continue => "つづきから",
            _ => "あそびかた",
        };

        private void SetMenu(RecoveryMenu menu)
        {
            _menu = menu;
            ChangeInput(screen: false);
            _items = new List<MenuItem>();
            foreach (var label in menu.Items) { _items.Add(new MenuItem(label, true)); }
        }

        private void GoTitle()
        {
            Screen = FlowScreen.Title;
            World = null;
            Presenter = null;
            IsPaused = false;
            Dialogue = string.Empty;
            _dialogue.Clear();
            _afterDialogue = null;
            ClearHeld();
            ReadTitle();
        }

        private void ConfirmTitle()
        {
            if (!CursorEnabled(out var i)) { return; }
            switch (_menu.ActionAt(i))
            {
                case RecoveryAction.Retry:
                    Recover(_recovery.Retry);
                    ShowTitle();
                    Guard();
                    return;
                case RecoveryAction.Remake:
                    OpenRemake();
                    return;
            }

            switch (_titleOptions[_menu.BaseIndexAt(i)])
            {
                case TitleOption.NewGame:
                    StartNewGame(unchecked((int)_seedRng.NextUInt()));
                    break;
                case TitleOption.Continue:
                    ContinueGame();
                    break;
                case TitleOption.HowTo:
                    Screen = FlowScreen.HowTo;
                    _items = new List<MenuItem>();
                    break;
            }
        }

        /// <summary>はじめから（シードを決めて）。再戦は毎回新しいシード。</summary>
        public void StartNewGame(int seed)
        {
            World = World.New(Data, seed);
            WorldTouchedByAutoplay = AutoplayActive;
            Presenter = null;
            Screen = FlowScreen.StarterPick;
            _items = new List<MenuItem>();
            foreach (var s in Data.Rules.Starters) { _items.Add(new MenuItem(s.Name, true, s.Type.Name)); }
            Cursor = 0;
            Heading = "相棒にする 1 匹を えらぶ";
        }

        private void ContinueGame()
        {
            // 案内した後に変わっているかもしれないので、選ぶたびにファイルを読み直す。
            World? world = null;
            UseStore(() =>
            {
                _adventure.Reload();
                if (_adventure.TryTake(out var taken)) { world = taken; }
            });
            if (world == null)
            {
                Reject("セーブデータを読み込めません");
                ShowTitle();
                return;
            }

            World = world;
            WorldTouchedByAutoplay = AutoplayActive;
            Presenter = null;
            CloseToField();
            Say("回復所の前から 冒険を つづける。", null);
        }

        private void ConfirmStarter()
        {
            if (!CursorEnabled(out var i)) { return; }
            var species = Data.Rules.Starters[i];
            World!.ChooseStarter(i);
            CloseToField();
            Say(new List<string> { $"{species.Name}を 相棒に した！", "茨野ノ道の 奥へ すすみ、道を ふさぐ トレーナー 3 人に 勝とう。" }, null);
        }

        // --- フィールド ---

        private void CloseToField()
        {
            Screen = FlowScreen.Field;
            _items = new List<MenuItem>();
            Heading = string.Empty;
            _swapFrom = -1;
        }

        private void Interact()
        {
            var kind = World!.Interact(out var trainer);
            switch (kind)
            {
                case InteractKind.Trainer:
                    Cues.Confirm++;
                    Say($"{trainer!.Name}「{trainer.Intro}」", EnterBattle);
                    break;
                case InteractKind.Center:
                    Cues.Heal++;
                    Say(new List<string> { "回復所「みんな 元気に なりましたよ。」", "捕獲玉と 傷薬を 補充した。" }, OpenCenterMenu);
                    break;
            }
        }

        private void OpenFieldMenu()
        {
            Screen = FlowScreen.FieldMenu;
            _items = new List<MenuItem> { new("てもち", true), new("ずかん", true), new("とじる", true) };
            Cursor = 0;
            Heading = string.Empty;
            _swapFrom = -1;
            ClearHeld();
        }

        private void ConfirmFieldMenu()
        {
            if (!CursorEnabled(out var i)) { return; }
            switch (i)
            {
                case 0: OpenParty(); break;
                case 1: OpenDex(); break;
                default: CloseToField(); break;
            }
        }

        private void OpenParty()
        {
            Screen = FlowScreen.Party;
            var keep = Cursor;
            _items = new List<MenuItem>();
            foreach (var m in World!.Roster.Party) { _items.Add(new MenuItem(MonLabel(m), true, MonDetail(m))); }
            Cursor = Math.Min(keep, _items.Count - 1);
            Heading = _swapFrom >= 0 ? "入れかえる 相手を えらぶ" : "先頭の 1 匹から 戦闘に 出る。決定で 並びを 入れかえる";
        }

        private void ConfirmParty()
        {
            if (!CursorEnabled(out var i)) { return; }
            if (_swapFrom < 0)
            {
                _swapFrom = i;
                OpenParty();
                return;
            }

            World!.SwapParty(_swapFrom, i);
            _swapFrom = -1;
            OpenParty();
        }

        private void OpenDex()
        {
            Screen = FlowScreen.Dex;
            _items = new List<MenuItem>();
            var w = World!;
            foreach (var s in Data.Species)
            {
                var caught = (w.Caught & (1 << s.Index)) != 0;
                var seen = (w.Seen & (1 << s.Index)) != 0;
                _items.Add(new MenuItem(seen ? s.Name : "？？？", true, caught ? $"{s.Type.Name}・つかまえた" : seen ? $"{s.Type.Name}・見た" : string.Empty));
            }

            Cursor = 0;
            Heading = $"つかまえた {w.CaughtCount} / {Data.Species.Count}";
        }

        // --- 回復所 ---

        private void OpenCenterMenu()
        {
            Screen = FlowScreen.CenterMenu;
            _items = new List<MenuItem> { new("記録する", true), new("ボックス", true), new("やめる", true) };
            Cursor = 0;
            Heading = "回復所";
        }

        private void ConfirmCenter()
        {
            if (!CursorEnabled(out var i)) { return; }
            switch (i)
            {
                case 0:
                    SaveHere();
                    break;
                case 1:
                    OpenStorage();
                    break;
                default:
                    CloseToField();
                    break;
            }
        }

        /// <summary>
        /// 冒険を記録する。先に読み直し、読めなければ書かない。壊れている・消えた・別のセーブが現れたときは、上書きの確認を開く。
        /// </summary>
        private void SaveHere()
        {
            if (!SaveCodec.TryEncode(World!, out var text, out var refused))
            {
                Say(refused!.Message, OpenCenterMenu);
                return;
            }

            SaveWriteResult result = default;
            var error = UseStore(() =>
            {
                _adventure.Reload();
                result = _adventure.Write(text);
            });
            _overwrite = result.Status == SaveWriteStatus.Blocked ? _adventure.AskOverwrite() : null;
            if (_overwrite == null) { FinishSave(result, error); }
            else { OpenOverwrite(); }
        }

        private void OpenOverwrite()
        {
            Screen = FlowScreen.SaveOverwriteConfirm;
            var yes = "上書きする";
            switch (_adventure.Existing)
            {
                case ExistingSave.Valid:
                    Heading = "今の 冒険とは 別の セーブが あります。上書きすると、元の セーブは もどせません。";
                    break;
                case ExistingSave.Rejected:
                    Heading = $"今ある セーブは 読み込めません（{Shorten(_adventure.ExistingReason)}）。上書きすると、元の セーブは もどせません。";
                    break;
                default:
                    Heading = "読めなかった セーブが 見つからなくなりました。今の 冒険を 新しく 記録しますか？";
                    yes = "新しく 記録する";
                    break;
            }

            _items = new List<MenuItem> { new("やめる", true), new(yes, true) };
            Cursor = 0;
            Guard();
        }

        /// <summary>確かめたこの 1 回だけ上書きする。確かめた相手と変わっていたら書かず、もう一度「記録する」を選ぶまで確認も開かない。</summary>
        private void ConfirmOverwrite()
        {
            if (!CursorEnabled(out var i)) { return; }
            if (i == 0)
            {
                CancelOverwrite();
                return;
            }

            var ticket = _overwrite!;
            CloseOverwrite();
            if (!SaveCodec.TryEncode(World!, out var text, out var refused))
            {
                Say(refused!.Message, OpenCenterMenu);
                return;
            }

            SaveWriteResult result = default;
            var error = UseStore(() => result = _adventure.WriteConfirmed(ticket, text));
            FinishSave(result, error);
        }

        private void CancelOverwrite()
        {
            _adventure.CancelOverwrite();
            CloseOverwrite();
        }

        /// <summary>回復所のメニューへ戻す。確認の間に押した方向キーは、離して押し直すまで効かせない（閉じた後に歩き出さない）。</summary>
        private void CloseOverwrite()
        {
            _overwrite = null;
            OpenCenterMenu();
            Guard();
        }

        private void FinishSave(SaveWriteResult result, string? error)
        {
            if (!result.Saved)
            {
                Cues.Reject++;
                Say($"記録できませんでした（{Shorten(error ?? result.Reason)}）", OpenCenterMenu);
                return;
            }

            Cues.Save++;
            Say("冒険を 記録した。", OpenCenterMenu);
        }

        private void OpenStorage()
        {
            Screen = FlowScreen.Storage;
            var keep = Cursor;
            var r = World!.Roster;
            _items = new List<MenuItem>();
            foreach (var m in r.Party) { _items.Add(new MenuItem("てもち " + MonLabel(m), true, "あずける")); }
            foreach (var m in r.Box) { _items.Add(new MenuItem("ボックス " + MonLabel(m), true, "ひきだす")); }
            _items.Add(new MenuItem("もどる", true));
            Cursor = Math.Min(Math.Max(0, keep), _items.Count - 1);
            Heading = $"てもち {r.Party.Count}/{r.PartyMax}　ボックス {r.Box.Count}/{r.BoxMax}";
        }

        private void ConfirmStorage()
        {
            if (!CursorEnabled(out var i)) { return; }
            var r = World!.Roster;
            if (i == _items.Count - 1)
            {
                OpenCenterMenu();
                return;
            }

            var error = i < r.Party.Count ? World.Deposit(i) : World.Withdraw(i - r.Party.Count);
            switch (error)
            {
                case RosterError.None:
                    break;
                case RosterError.PartyFull:
                    Reject("手持ちが いっぱいです");
                    break;
                case RosterError.BoxFull:
                    Reject("ボックスが いっぱいです");
                    break;
                case RosterError.LastHealthy:
                    Reject("戦える モンスターが いなくなります");
                    break;
                default:
                    Reject("えらべません");
                    break;
            }

            var notice = Notice;
            OpenStorage();
            Notice = notice;
        }

        // --- 戦闘 ---

        /// <summary>テスト用：世界で始めた戦闘を画面に出す。</summary>
        internal void EnterBattleForTest() => EnterBattle();

        private void EnterBattle()
        {
            var battle = World!.Battle!;
            Screen = FlowScreen.Battle;
            ClearHeld();
            Presenter = new BattlePresenter(battle.Kind, _settings.TextTicks, _settings.QuietTicks, _settings.MinTicks, Cues);
            Presenter.Enqueue(battle.Log);
            BattleMenu = BattleMenu.Playing;
            _items = new List<MenuItem>();
            Heading = string.Empty;
        }

        private void OpenBattleMenu(BattleMenu menu)
        {
            BattleMenu = menu;
            var b = World!.Battle!;
            var me = b.PlayerMonster;
            _items = new List<MenuItem>();
            switch (menu)
            {
                case BattleMenu.Root:
                    _items.Add(new MenuItem("たたかう", true));
                    _items.Add(new MenuItem("こうたい", b.HasHealthyBench()));
                    _items.Add(new MenuItem("どうぐ", true));
                    _items.Add(new MenuItem("にげる", b.Kind == BattleKind.Wild));
                    Heading = $"{me.Name}は どうする？";
                    break;
                case BattleMenu.Moves:
                    foreach (var s in me.Moves)
                    {
                        _items.Add(new MenuItem(s.Move.Name, s.Pp > 0, $"{MoveDetail(s.Move)}　PP {s.Pp}/{s.Move.Pp}"));
                    }

                    Heading = "わざを えらぶ";
                    break;
                case BattleMenu.Switch:
                case BattleMenu.ForcedSwitch:
                case BattleMenu.PotionTarget:
                    for (int i = 0; i < b.Party.Count; i++)
                    {
                        var m = b.Party[i];
                        var ok = menu == BattleMenu.PotionTarget ? !m.IsFainted && m.Hp < m.MaxHp : !m.IsFainted && i != b.Active;
                        _items.Add(new MenuItem(MonLabel(m), ok, MonDetail(m)));
                    }

                    Heading = menu == BattleMenu.PotionTarget ? "だれに 使う？" : menu == BattleMenu.ForcedSwitch ? "つぎに 出す モンスターを えらぶ" : "入れかえる モンスターを えらぶ";
                    break;
                case BattleMenu.Items:
                    _items.Add(new MenuItem("傷薬", b.Potions > 0, $"×{b.Potions}"));
                    _items.Add(new MenuItem("捕獲玉", b.Balls > 0 && b.Kind == BattleKind.Wild, $"×{b.Balls}"));
                    Heading = "どうぐを えらぶ";
                    break;
            }

            Cursor = 0;
            if (menu == BattleMenu.Switch || menu == BattleMenu.ForcedSwitch || menu == BattleMenu.PotionTarget)
            {
                var first = _items.FindIndex(x => x.Enabled);
                Cursor = Math.Max(0, first);
            }
        }

        private void ConfirmBattle()
        {
            if (BattleMenu == BattleMenu.Playing)
            {
                Presenter!.Skip();
                return;
            }

            var b = World!.Battle!;
            if (BattleMenu == BattleMenu.Root && Cursor == 3 && b.Kind == BattleKind.Trainer)
            {
                Reject("トレーナーとの 勝負から にげられない！");
                return;
            }

            if (BattleMenu == BattleMenu.Items && Cursor == 1 && b.Kind == BattleKind.Trainer)
            {
                Reject("トレーナーの モンスターは つかまえられない！");
                return;
            }

            if (!CursorEnabled(out var i)) { return; }
            switch (BattleMenu)
            {
                case BattleMenu.Root:
                    if (i == 0)
                    {
                        if (!b.PlayerMonster.HasUsableMove()) { Submit(BattleCommand.Fight(0)); }
                        else { OpenBattleMenu(BattleMenu.Moves); }
                    }
                    else if (i == 1) { OpenBattleMenu(BattleMenu.Switch); }
                    else if (i == 2) { OpenBattleMenu(BattleMenu.Items); }
                    else { Submit(BattleCommand.Run()); }
                    break;
                case BattleMenu.Moves:
                    Submit(BattleCommand.Fight(i));
                    break;
                case BattleMenu.Switch:
                case BattleMenu.ForcedSwitch:
                    Submit(BattleCommand.Switch(i));
                    break;
                case BattleMenu.Items:
                    if (i == 0) { OpenBattleMenu(BattleMenu.PotionTarget); }
                    else { Submit(BattleCommand.Ball()); }
                    break;
                case BattleMenu.PotionTarget:
                    Submit(BattleCommand.Potion(i));
                    break;
            }
        }

        private void CancelBattle()
        {
            switch (BattleMenu)
            {
                case BattleMenu.Moves:
                case BattleMenu.Switch:
                case BattleMenu.Items:
                    OpenBattleMenu(BattleMenu.Root);
                    break;
                case BattleMenu.PotionTarget:
                    OpenBattleMenu(BattleMenu.Items);
                    Cursor = 0;
                    break;
            }
        }

        /// <summary>戦闘のコマンドを Core へ渡す。拒否されたら理由を出してメニューに残る。</summary>
        private void Submit(BattleCommand command)
        {
            var result = World!.Battle!.Submit(command);
            if (!result.Accepted)
            {
                Reject(RejectText(result.Reason));
                return;
            }

            Presenter!.Enqueue(result.Events);
            BattleMenu = BattleMenu.Playing;
            _items = new List<MenuItem>();
            Heading = string.Empty;
        }

        public static string RejectText(RejectReason reason) => reason switch
        {
            RejectReason.NoPp => "PP が のこっていない！",
            RejectReason.NoRoom => "手持ちも ボックスも いっぱいで つかまえられない！",
            RejectReason.TrainerBattle => "トレーナーとの 勝負では できない！",
            RejectReason.FullHp => "HP は まんたんだ！",
            RejectReason.NoPotion => "傷薬が ない！",
            RejectReason.NoBall => "捕獲玉が ない！",
            RejectReason.MemberFainted => "たおれている！",
            RejectReason.AlreadyActive => "もう 出ている！",
            _ => "えらべない！",
        };

        private void AfterBattle()
        {
            var w = World!;
            var after = w.FinishBattle();
            Presenter = null;
            var lines = new List<string>();
            switch (after.Outcome)
            {
                case BattleOutcome.Captured:
                    lines.Add(after.Place == RosterPlace.Box
                        ? $"手持ちが いっぱいなので {after.Captured!.Name}を ボックスへ 送った。"
                        : $"{after.Captured!.Name}が 手持ちに くわわった！");
                    break;
                case BattleOutcome.Won:
                    if (after.Trainer != null) { lines.Add($"{after.Trainer.Name}「{after.Trainer.Defeat}」"); }
                    break;
                case BattleOutcome.Lost:
                    lines.Add("回復所へ もどり、モンスターたちを 休ませた……");
                    break;
            }

            CloseToField();
            if (after.Cleared)
            {
                lines.Add("茨野ノ道の トレーナー 3 人に 勝った！");
                lines.Add("あなたは 新しい 茨守りに なった。");
                Say(lines, ShowResult);
                return;
            }

            Say(lines, w.Mode == WorldMode.LearnMove ? OpenLearn : null);
        }

        // --- 技を覚える ---

        private void OpenLearn()
        {
            var w = World!;
            if (w.Mode != WorldMode.LearnMove || w.PendingLearns.Count == 0)
            {
                CloseToField();
                return;
            }

            var p = w.PendingLearns[0];
            var m = w.Roster.Party[p.Member];
            Screen = FlowScreen.LearnMove;
            _items = new List<MenuItem>();
            foreach (var s in m.Moves) { _items.Add(new MenuItem(s.Move.Name, true, MoveDetail(s.Move))); }
            _items.Add(new MenuItem($"{p.Move.Name}を おぼえない", true));
            Cursor = 0;
            Heading = $"{m.Name}は {p.Move.Name}（{MoveDetail(p.Move)}）を おぼえたい。わすれる 技を えらぶ";
        }

        private void ConfirmLearn()
        {
            if (!CursorEnabled(out var i)) { return; }
            var w = World!;
            var p = w.PendingLearns[0];
            var m = w.Roster.Party[p.Member];
            var skip = i >= m.Moves.Count;
            var old = skip ? string.Empty : m.Moves[i].Move.Name;
            w.ResolveLearn(skip ? -1 : i);
            CloseToField();
            Say(skip ? $"{m.Name}は {p.Move.Name}を おぼえなかった。" : $"{m.Name}は {old}を わすれて {p.Move.Name}を おぼえた！", OpenLearn);
        }

        // --- 結果 ---

        private void ShowResult()
        {
            var w = World!;
            ResultTicks = w.PlayTicks;
            _resultMessage = string.Empty;
            if (WorldTouchedByAutoplay)
            {
                _resultMessage = "自動プレイの クリアは 記録しない";
            }
            else
            {
                // 書けるまでは未保存の分として持ち続ける（失敗しても、保存先が例外を投げても、このクリアを失わない）。
                var clear = new ClearTally(Records.Empty.WithClear(w.PlayTicks, w.CaughtCount));
                Recover(() => _recovery.Record(clear));
            }

            OpenResult();
        }

        private void OpenResult()
        {
            Screen = FlowScreen.Result;
            var actions = HasUnsavedRecords ? _recovery.Available() : Array.Empty<RecoveryAction>();
            SetMenu(new RecoveryMenu(_resultItems, 0, actions, RecoveryLabel));
            Cursor = 0;
            Heading = string.Empty;
        }

        private void ConfirmResult()
        {
            if (!CursorEnabled(out var i)) { return; }
            switch (_menu.ActionAt(i))
            {
                case RecoveryAction.Retry:
                    Recover(_recovery.Retry);
                    if (_recovery.Result == RecoveryResult.Saved) { _resultMessage = "クリアの記録を 保存した"; }
                    OpenResult();
                    Guard();
                    break;
                case RecoveryAction.Remake:
                    OpenRemake();
                    break;
                default:
                    GoTitle();
                    break;
            }
        }

        // --- クリア記録 ---

        private const string VanishedRecords = "読めなかった クリア記録が 見つからなくなりました";
        private const int MaxReasonLength = 80;

        private static string RecoveryLabel(RecoveryAction action) =>
            action == RecoveryAction.Retry ? "クリアの記録を 保存しなおす" : "クリアの記録を つくりなおす";

        /// <summary>記録の操作を 1 回行い、書けなかった・まだ読めないなら 1 回だけ知らせる。画面の項目は呼び出し側が作り直す。</summary>
        private void Recover(Action operation)
        {
            _resultMessage = string.Empty;
            UseStore(operation);
            if (_recovery.Result is RecoveryResult.Failed or RecoveryResult.StillProtected) { Cues.Reject++; }
        }

        private static string JoinLines(string a, string b) => a.Length == 0 ? b : b.Length == 0 ? a : a + "\n" + b;

        /// <summary>I/O の理由にはファイルの場所が入って長くなる。画面の項目を押し出さない長さにする。</summary>
        private static string Shorten(string reason) => FailureReason.OneLine(reason, MaxReasonLength);

        private void OpenRemake()
        {
            _confirmFrom = Screen;
            Screen = FlowScreen.RecordConfirm;
            _items = new List<MenuItem> { new("やめる", true), new("つくりなおす", true) };
            Cursor = 0;
            Heading = _clears.Existing == ExistingSave.Vanished
                ? VanishedRecords + "。新しく つくりなおしますか？"
                : $"読み込めない クリア記録（{Shorten(_clears.ExistingReason)}）を すてて、新しく つくりなおしますか？　元の記録は もどせません。";
            Guard();
        }

        private void ConfirmRemake()
        {
            if (!CursorEnabled(out var i)) { return; }
            if (i == 1) { Recover(_recovery.RemakeConfirmed); }
            CloseRemake();
        }

        private void CloseRemake()
        {
            if (_confirmFrom == FlowScreen.Result) { OpenResult(); }
            else
            {
                Screen = FlowScreen.Title;
                Heading = string.Empty;
                ShowTitle();
            }

            Guard();
        }

        // --- 表示用 ---

        public static string MonLabel(Monster m) => $"{m.Name} Lv{m.Level}";

        /// <summary>技の属性（なしは「―」）と威力（威力のない技は「変化」）。</summary>
        public static string MoveDetail(MoveDef move) => $"{move.Type?.Name ?? "―"}・{(move.Power > 0 ? "威力 " + move.Power : "変化")}";

        public static string MonDetail(Monster m)
        {
            var status = m.IsFainted ? "ひんし" : m.Status?.Name ?? string.Empty;
            return $"{m.Species.Type.Name}　HP {m.Hp}/{m.MaxHp}{(status.Length > 0 ? "　" + status : string.Empty)}";
        }

        /// <summary>経過 Tick を「分:秒」に。</summary>
        public string FormatTime(long ticks)
        {
            var seconds = ticks / Math.Max(1, _settings.TickRate);
            return $"{seconds / 60}:{seconds % 60:00}";
        }
    }
}
