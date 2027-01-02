using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using Game.Core;
using SaveText;

namespace Game.App
{
    public enum FlowScreen
    {
        Title,
        HowTo,
        Edit,
        Run,
        Paused,
        Result,

        /// <summary>失う物を示して確かめる。何を確かめているかは <see cref="ContraptionFlow.Confirming"/>。</summary>
        Confirm,
    }

    /// <summary>確認の画面で確かめていること。</summary>
    public enum ConfirmKind
    {
        None,

        /// <summary>タイトルから最初から始めると、後の保存で今のセーブを失う。</summary>
        NewRun,

        /// <summary>手動の保存で、今の機械のものではないセーブを置き換える。</summary>
        Overwrite,

        /// <summary>保存できていない機械と達成を捨ててタイトルへ戻る。</summary>
        Leave,

        /// <summary>保存できていない機械と達成を捨てて、結果の画面からもう一度始める。</summary>
        Restart,
    }

    public enum FlowKey
    {
        Up,
        Down,
        Left,
        Right,
        Confirm,
        Back,
        ToggleRun,
        NextChallenge,
        Digit1,
        Digit2,
        Digit3,
        Digit4,
        Digit5,
        Digit6,
        Digit7,
        Digit8,
    }

    public enum FlowEvent
    {
        MenuMove,
        MenuConfirm,
        MenuBack,
        Placed,
        Erased,
        RunStarted,
        Goal,
        TimeUp,
        Saved,
        SaveFailed,
        Loaded,
    }

    /// <summary>
    /// 編集・実行モードの切替と入力。入力には時刻と画面の版を持たせ、
    /// 同時刻は投入順に当てる。実行は構造のコピーで回すので、
    /// 編集に戻れば初期位置が必ず復元される。
    /// </summary>
    /// <remarks>
    /// 既存のセーブの保護は <see cref="SnapshotSave{T}"/> に任せ、保存領域を直接読み書きしない。
    /// 自分のセーブを読み直すのは、今の機械を手放したタイトルと、結果から「もう一度」を始める時だけ。
    /// 作品側で守るのは、前から残っていて、まだ置き換えていないセーブと、「もう一度」の読み直しで見つけた別のセーブ（<see cref="_foreign"/>）。
    /// 置き換えてよいのは、確かめて始めた相手か、この周回で書いた記録（<see cref="_written"/>）がそのまま残っている相手で、始めた後の最初の 1 回だけ（F26）。
    /// </remarks>
    public sealed class ContraptionFlow
    {
        /// <summary>確認の開閉・保存の成否が変わった・読み直しの直後に、決定とクリックを受け付けない Tick。</summary>
        public const int GuardTicks = 30;

        private readonly ContraptionConfig _config;
        private readonly FlowSettings _settings;
        private readonly SnapshotSave<Progress> _save;
        private readonly List<Input> _queue = new();
        private readonly List<FlowEvent> _events = new();
        private readonly HashSet<(FlowKey Key, int Source, long Device)> _held = new();
        private readonly HashSet<(FlowKey Key, int Source, long Device)> _stale = new();
        private Machine[] _machines;
        private bool[] _cleared;
        private double _startTime;
        private long _tick;
        private int _screenVersion;
        private long _inputSeq;
        private int _menuHeldDirection;
        private int _menuRepeatTick;
        private FlowScreen _pausedFrom = FlowScreen.Edit;
        private int _goalWait = -1;
        private int _guardTicks;
        private double _confirmationBoundary = double.MinValue;
        private double _answerSince = double.MinValue;

        /// <summary>方向を飛ばしたので、キーの承認を止めている。この時刻以後の方向で選び直したら解く。</summary>
        private double? _uncertainAt;

        /// <summary>この確認で当てた最後の方向の時刻。これより古い曖昧な方向は、選び直した後なので印を残さない。</summary>
        private double _lastDirection = double.MinValue;

        /// <summary>この確認で「はい」への決定とみなして捨てた、遅れて届いた決定の時刻。これより前の方向が後から届いたら、取消だったかもしれない。</summary>
        private double _lateConfirmAt = double.MinValue;

        /// <summary>今の <see cref="Advance"/> の終わり。ここまでの結果は、まだ描かれていない。</summary>
        private double _frameEnd = double.MinValue;

        /// <summary>この時刻までに押し始めた承認のクリックは、曖昧な決定の結果を見ずに押したものとして効かせない。</summary>
        private double _unseenUntil = double.MinValue;

        /// <summary>メニューのクリックで編集の画面へ移った後、盤と札のクリックだけを受け付けない残りの Tick。続けて押しても延ばさない。</summary>
        private int _boardGuardTicks;
        private double _boardSince = double.MinValue;

        /// <summary>この Tick に課題を達成した。Tick の終わりに 1 回だけ自動保存する。</summary>
        private bool _autoSaveDue;

        /// <summary>
        /// 失っても困らない所（始めた・続けた時点か、最後に保存できた時点）の写し。今の進行を持たないタイトルでは null。
        /// 未保存かは、離れる操作のときにこれと比べて決める（編集や Tick のたびには何もしない）。
        /// </summary>
        private Progress? _kept;

        private FlowScreen _confirmFrom;
        private int _confirmRow;
        private string _confirmYes = string.Empty;
        private bool _titleAfterSave;
        private OverwriteTicket? _ticket;

        /// <summary>新規開始の確認で見せた、失うセーブの中身。確認を開いている間だけ持つ。</summary>
        private string? _target;

        /// <summary>
        /// 読めているが、今の進行のものではない既存のセーブの中身（失うと確かめて始めた相手か、その後に入れ替わったもの）。置き換えたら null。
        /// 確かめて始めても <see cref="SnapshotSave{T}"/> には自分のセーブに見えるので、ここで覚えて、書く前に読み直して比べる。
        /// </summary>
        private string? _foreign;

        /// <summary>
        /// 確かめて始めた同意で、<see cref="_foreign"/> を次の 1 回だけ、確かめ直さずに置き換えてよい。
        /// 自動・手動のどちらの保存でも、成否や例外に関わらず、試したら消える。
        /// </summary>
        private bool _mayReplace;

        /// <summary>今の周回が最後に書けた中身。書けていなければ null（続きから読んだだけ・書けた後に例外になったものは含めない）。</summary>
        private string? _written;

        public ContraptionFlow(
            ContraptionConfig config, FlowSettings settings, ISaveStore store)
        {
            config.Validate();
            settings.Validate();
            _config = config.Copy();
            _settings = settings.Copy();
            _machines = NewMachines();
            _cleared = new bool[config.ChallengeCount];
            _save = new SnapshotSave<Progress>(store ?? throw new ArgumentNullException(nameof(store)), Decode);
            AnnounceSave();
        }

        public FlowScreen Screen { get; private set; } = FlowScreen.Title;

        public int Cursor { get; private set; }

        public int Challenge { get; private set; }

        public Part Selected { get; private set; } = Part.Wood;

        public Simulation? Simulation { get; private set; }

        /// <summary>画面か課題が変わるか、同じ画面の項目が変わるたびに増える。</summary>
        public int ScreenVersion => _screenVersion;

        /// <summary>復号まで通ったセーブがある（「つづきから」を出せる）。</summary>
        public bool HasSave => _save.Existing == ExistingSave.Valid;

        /// <summary>既存のセーブについて、最後に読んで分かったこと。</summary>
        public ExistingSave Existing => _save.Existing;

        /// <summary>無い・読めないと見ていたのに、後から読めたセーブがある。続けるか、置き換えを確かめて書けるまで守る。</summary>
        public bool FoundSave => _save.Found;

        /// <summary>最後の保存に失敗したか、既存のセーブを守るために保留していて、まだ保存し直していない。</summary>
        public bool SaveFailed { get; private set; }

        /// <summary>
        /// 保存・読み込みについての知らせ。保存できない理由はここだけに持ち、保存できるまで残る。
        /// 遊びの案内と「保存しました。」は <see cref="Notice"/>。
        /// </summary>
        public string SaveMessage { get; private set; } = string.Empty;

        /// <summary>
        /// 今の進行を捨てると失うものがあるか。保存する中身を作って、最後に残した中身と比べる。
        /// 部品の選択・実行中の物理は保存の対象ではないので入らない。毎 Tick・毎フレームは呼ばない。
        /// </summary>
        public bool HasUnsaved => _kept != null && !Snapshot().SameAs(_kept);

        /// <summary>保存できていない達成（例：課題 1・3）。なければ空。</summary>
        public string UnsavedClears => _kept == null ? string.Empty : Texts.NewClears(_kept, _cleared);

        public ConfirmKind Confirming { get; private set; }

        /// <summary>確認の画面の本文。</summary>
        public string ConfirmMessage { get; private set; } = string.Empty;

        public string? Notice { get; private set; }

        /// <summary>読めていて、<see cref="SnapshotSave{T}"/> が確かめずに上書きする状態。ほかの状態は、無いときを除いて向こうが守る。</summary>
        private bool ReadsAsOwn => _save.Existing == ExistingSave.Valid && !_save.Found;

        public long Tick => _tick;

        /// <summary>課題を実行した Tick の合計（達成後の演出の待ちは数えない）。保存して再開でも戻す。</summary>
        public long TotalRunTicks { get; private set; }

        public ContraptionConfig Config => _config.Copy();

        public Machine Machine => _machines[Challenge];

        /// <summary>課題の機械の全セル（照合用の写し）。</summary>
        public byte[] MachineBytes(int challenge) => _machines[challenge].ToBytes();

        /// <summary>ゴールして次の画面へ移るのを待っている（物理と実行時間は止まっている）。</summary>
        public bool GoalPending => _goalWait > 0;

        public bool IsCleared(int challenge) => _cleared[challenge];

        public bool AllCleared
        {
            get
            {
                foreach (var cleared in _cleared)
                {
                    if (!cleared)
                    {
                        return false;
                    }
                }

                return true;
            }
        }

        public string[] CurrentItems => Screen switch
        {
            FlowScreen.Title => Texts.TitleItems(_save.Existing),
            FlowScreen.HowTo => Texts.HowToItems,
            FlowScreen.Paused => Texts.PauseItems(SaveFailed),
            FlowScreen.Result => Texts.ResultItems(SaveFailed),
            FlowScreen.Confirm => Texts.ConfirmItems(_confirmYes),
            _ => Array.Empty<string>(),
        };

        public void Start(double now)
        {
            _startTime = now;
            _tick = 0;
            _queue.Clear();
            _menuHeldDirection = 0;
            _menuRepeatTick = 0;
            _held.Clear();
            _stale.Clear();
            _confirmationBoundary = Screen == FlowScreen.Confirm ? now : double.MinValue;
            _answerSince = double.MinValue;
            _boardSince = double.MinValue;
            _uncertainAt = null;
            _lastDirection = double.MinValue;
            _lateConfirmAt = double.MinValue;
            _frameEnd = double.MinValue;
            _unseenUntil = double.MinValue;
        }

        public double TimeOf(long tick) => _startTime + (tick / (double)_settings.TickRate);

        public void Key(double time, FlowKey key, bool down, int source = 0) =>
            Key(time, key, down, source, 0);

        /// <summary><paramref name="device"/> は端末の接続の番号。同じキーでも、端末が違えば別の押下として扱う。</summary>
        public void Key(double time, FlowKey key, bool down, int source, long device)
        {
            _queue.Add(new Input
            {
                Time = time,
                Kind = InputKind.Key,
                Key = key,
                Down = down,
                Source = source,
                Device = device,
                Version = _screenVersion,
                Seq = _inputSeq++,
            });
            SortQueue();
        }

        /// <summary>編集グリッドのセルをクリック（erase = 右クリック）。</summary>
        public void CellClick(double time, int cellX, int cellY, bool erase)
        {
            _queue.Add(new Input
            {
                Time = time,
                Kind = InputKind.CellClick,
                X = cellX,
                Y = cellY,
                Down = erase,
                Version = _screenVersion,
                Seq = _inputSeq++,
            });
            SortQueue();
        }

        /// <summary>画面下のパレットで部品をクリックした（編集画面でだけ効く）。</summary>
        public void PartClick(double time, Part part)
        {
            _queue.Add(new Input
            {
                Time = time,
                Kind = InputKind.PartClick,
                X = (int)part,
                Version = _screenVersion,
                Seq = _inputSeq++,
            });
            SortQueue();
        }

        public void Wheel(double time, int direction)
        {
            _queue.Add(new Input
            {
                Time = time,
                Kind = InputKind.Wheel,
                X = direction,
                Version = _screenVersion,
                Seq = _inputSeq++,
            });
            SortQueue();
        }

        public void MenuClick(double time, int index)
        {
            _queue.Add(new Input
            {
                Time = time,
                Kind = InputKind.MenuClick,
                X = index,
                Version = _screenVersion,
                Seq = _inputSeq++,
            });
            SortQueue();
        }

        /// <summary>画面と進行を保ち、まだ当てていない入力と、押しているキーを全て忘れる。</summary>
        public void ResetInput()
        {
            // 同じ確認が残る間は、捨てる入力に含まれる選択の曖昧さだけを引き継ぐ。
            foreach (var input in _queue)
            {
                if (input.Kind == InputKind.UncertainDirection) { MarkUncertain(input); }
            }

            _queue.Clear();
            _held.Clear();
            _stale.Clear();
            _menuHeldDirection = 0;
            _menuRepeatTick = 0;
        }

        public void FocusLost()
        {
            ResetInput();
            if (Screen == FlowScreen.Confirm)
            {
                // 未適用の取消・方向が失われるので、選択を「やめる」へ戻し、承認には選び直しを求める。
                // 飛ばした方向の曖昧さと描画の期限（_uncertainAt・_unseenUntil）は残す。
                Cursor = 0;
            }

            if (Screen is FlowScreen.Edit or FlowScreen.Run)
            {
                _pausedFrom = Screen;
                SetScreen(FlowScreen.Paused);
            }
        }

        public void DropPendingClicks() =>
            _queue.RemoveAll(input => input.Kind == InputKind.MenuClick);

        /// <summary>
        /// 時刻まで Tick を進める。1 フレームに進めるのは上限まで。超えた区間は時計の原点だけを
        /// ずらして飛ばし（Tick の番号は実際に進めた分だけ）、飛ばした区間のセル・部品・ホイール・
        /// メニューのクリックと押下は当てず、解放は当てて押している状態を保つ（093 の EchoFlow と同じ）。
        /// 確認の取消だけは飛ばした区間でも受け付ける（<see cref="CancelsInSkip"/>）。
        /// </summary>
        public void Advance(double now)
        {
            _frameEnd = now;
            var due = (long)Math.Floor((now - _startTime) * _settings.TickRate) - _tick;
            if (due > _settings.MaxTicksPerFrame)
            {
                _startTime += (due - _settings.MaxTicksPerFrame) / (double)_settings.TickRate;
                SkipInputsBefore(TimeOf(_tick));
                due = _settings.MaxTicksPerFrame;
            }

            StepTicks(due);
        }

        /// <summary>
        /// 自動保存の例外だけは、このフレームの残りの Tick を進めてから伝える。Tick は終わっているので続けられ、
        /// 残りを次のフレームへ回すと、処理落ちの上限を超えて、その区間の時計と入力を飛ばしうる。
        /// ほかの例外は Tick の途中で起きるので、続けずにその場で伝える。
        /// </summary>
        private void StepTicks(long count)
        {
            ExceptionDispatchInfo? autoSave = null;
            for (var i = 0L; i < count; i++)
            {
                try
                {
                    StepWithoutAutoSave();
                }
                catch (Exception later) when (autoSave != null)
                {
                    throw new AggregateException(autoSave.SourceException, later);
                }

                try
                {
                    AutoSave();
                }
                catch (Exception error)
                {
                    autoSave ??= ExceptionDispatchInfo.Capture(error);
                }
            }

            autoSave?.Throw();
        }

        public void StepOneTick()
        {
            StepWithoutAutoSave();
            AutoSave();
        }

        private void StepWithoutAutoSave()
        {
            var tickEnd = TimeOf(_tick + 1);
            while (_queue.Count > 0 && _queue[0].Time < tickEnd)
            {
                var input = _queue[0];
                _queue.RemoveAt(0);
                Apply(input);
            }

            if (Screen == FlowScreen.Run && Simulation != null)
            {
                if (_goalWait > 0)
                {
                    // 達成の演出の待ち：物理と実行時間は止め、待ちだけを数える。
                    _goalWait--;
                    if (_goalWait == 0)
                    {
                        _goalWait = -1;
                        FinishRun();
                    }
                }
                else
                {
                    StepRun(Simulation);
                }
            }
            else if (Screen is not (FlowScreen.Edit or FlowScreen.Run))
            {
                MenuRepeat();
            }

            // 連打による延長と省略 Tick を反映した実際の解禁時刻。
            if (_guardTicks == 1) { _answerSince = TimeOf(_tick + 1); }
            if (_guardTicks > 0)
            {
                _guardTicks--;
            }

            if (_boardGuardTicks == 1) { _boardSince = TimeOf(_tick + 1); }
            if (_boardGuardTicks > 0)
            {
                _boardGuardTicks--;
            }

            _tick++;
        }

        private void StepRun(Simulation simulation)
        {
            simulation.Step(new DriveIntent(
                (IsHeld(FlowKey.Right) ? 1 : 0) - (IsHeld(FlowKey.Left) ? 1 : 0),
                IsHeld(FlowKey.Up)));
            if (TotalRunTicks < SaveCodec.MaxRunTicks)
            {
                // 上限で止める：桁あふれで負になると、自分で書いたセーブを読めなくなる。
                TotalRunTicks++;
                DropSavedNotice();
            }

            if (simulation.ReachedGoal)
            {
                _cleared[Challenge] = true;
                _events.Add(FlowEvent.Goal);
                Notice = "課題達成！";
                // 保存は待ちに入った状態で行う：保存する課題は、待ちの後に移る課題（Snapshot）。
                _goalWait = Math.Max(1, _settings.GoalDelayTicks);
                _autoSaveDue = true;
            }
            else if (simulation.Tick >= _config.TimeLimitTicks)
            {
                _events.Add(FlowEvent.TimeUp);
                Notice = "時間切れ。編集に戻ります。";
                StopRun();
            }
        }

        public List<FlowEvent> TakeEvents()
        {
            var taken = new List<FlowEvent>(_events);
            _events.Clear();
            return taken;
        }

        /// <summary>
        /// 自動の保存。確かめずに書けるときだけ書き、書けなければ機械を持ったまま知らせる（確認の画面は開かない）。
        /// 確認の画面では、答えを待っている相手と中身を変えないように、読み書きも知らせもせず false を返す。
        /// </summary>
        public bool SaveNow()
        {
            if (_kept == null || Screen == FlowScreen.Confirm)
            {
                return false;
            }

            var failed = SaveFailed;
            var saved = Settle(TryWrite());
            if (Screen is FlowScreen.Paused or FlowScreen.Result && failed != SaveFailed)
            {
                RefreshMenu();
            }

            return saved;
        }

        /// <summary>
        /// 達成した Tick の自動保存。入力・物理・実行時間・時計を全て終えた Tick の終わりに 1 回だけ行う。
        /// 印は書く前に消すので、保存領域が例外を投げても、次の Tick で繰り返さず、次の課題への進み方も変わらない。
        /// </summary>
        private void AutoSave()
        {
            if (_autoSaveDue)
            {
                _autoSaveDue = false;
                SaveNow();
            }
        }

        /// <summary>
        /// 今の進行の、保存する中身。達成の演出の待ちの間は、待ちの後に移る課題から再開する（一時停止して手動で保存しても同じ）。
        /// </summary>
        private Progress Snapshot() =>
            new(_machines, _cleared, _goalWait > 0 ? NextChallenge() : Challenge, TotalRunTicks);

        private string Encode(Progress progress) =>
            SaveCodec.Encode(_config, progress.CopyMachines(), progress.CopyCleared(), progress.Challenge, progress.RunTicks);

        private bool Decode(string content, out Progress value, out string reason)
        {
            var ok = SaveCodec.TryDecode(
                content, _config, out var machines, out var cleared, out var challenge, out var runTicks, out reason);
            value = ok ? new Progress(machines!, cleared!, challenge, runTicks) : null!;
            return ok;
        }

        private Machine[] NewMachines()
        {
            var machines = new Machine[_config.ChallengeCount];
            for (var i = 0; i < machines.Length; i++)
            {
                machines[i] = new Machine();
                machines[i].Place(4, 2, Part.Core);
            }

            return machines;
        }

        private void StartRun()
        {
            if (!Machine.HasCore)
            {
                Notice = "コアがありません。";
                return;
            }

            if (Machine.TotalCost() > Challenges.Budget(Challenge))
            {
                Notice = "予算を超えています。";
                return;
            }

            var unconnected = Machine.Unconnected();
            Notice = unconnected.Count > 0
                ? $"接続されていない部品が {unconnected.Count} 個あります。"
                : null;
            Simulation = new Simulation(_config, Machine.Clone(), Challenge);
            _goalWait = -1;
            _events.Add(FlowEvent.RunStarted);
            SetScreen(FlowScreen.Run);
        }

        private void StopRun()
        {
            Simulation = null;
            SetScreen(FlowScreen.Edit);
        }

        private void FinishRun()
        {
            Simulation = null;
            Notice = null;
            if (AllCleared)
            {
                SetScreen(FlowScreen.Result);
                return;
            }

            Challenge = NextChallenge();
            SetScreen(FlowScreen.Edit);
        }

        /// <summary>今の課題の次から数えて最初の未達成課題。全て達成なら今の課題。</summary>
        private int NextChallenge()
        {
            for (var i = 1; i <= _config.ChallengeCount; i++)
            {
                var next = (Challenge + i) % _config.ChallengeCount;
                if (!_cleared[next])
                {
                    return next;
                }
            }

            return Challenge;
        }

        /// <summary>曖昧な選択への決定は、取消だったかもしれない。結果が描かれる前に押し始めたクリックで承認しない。</summary>
        private void RefuseEarlierClicks(Input input) =>
            _unseenUntil = Math.Max(Math.Max(input.Time, _frameEnd), _unseenUntil);

        /// <summary>
        /// 確認への方向で選び直しを受け付け、曖昧な選択への決定は「やめる」へ戻すだけにして止める。
        /// 取消と明示的なクリックは止めない。
        /// </summary>
        private bool NeedsReselection(Input input)
        {
            if (Screen != FlowScreen.Confirm) { return false; }
            if (input.Key is FlowKey.Up or FlowKey.Down)
            {
                _lastDirection = Math.Max(input.Time, _lastDirection);
                if (input.Time <= _lateConfirmAt) { DoubtSelection(input); }
                if (input.Time >= _uncertainAt && input.Time > _unseenUntil) { _uncertainAt = null; }
                return false;
            }

            if (Cursor == 0 || input.Key != FlowKey.Confirm || !_uncertainAt.HasValue) { return false; }
            RefuseEarlierClicks(input);
            // 戻した結果が描かれる前に押した方向では、選び直したことにしない。
            _uncertainAt = _unseenUntil;
            MoveCursor(-1);
            return true;
        }

        /// <summary>
        /// 飛ばした区間で受けた確認への入力が、取消として成り立つか。承認は成り立たせない。
        /// 方向は動かさずに捨てるので、画面を見て選び直すまで（<see cref="GuardTicks"/> の間に続けた方向も含めて）キーの承認を止める。
        /// </summary>
        private bool CancelsInSkip(Input input, double until)
        {
            if (Screen != FlowScreen.Confirm || input.Kind is not (InputKind.Key or InputKind.MenuClick) ||
                input.Version != _screenVersion || input.Time < _confirmationBoundary)
            {
                return false;
            }

            var click = input.Kind == InputKind.MenuClick;
            if (!click && (!input.Down || _held.Contains((input.Key, input.Source, input.Device)))) { return false; }
            if (!click && input.Key is FlowKey.Up or FlowKey.Down)
            {
                _uncertainAt = until + (GuardTicks / (double)_settings.TickRate);
                return false;
            }

            // 受付待ちの間の決定は、飛ばした区間でも取消にせず、ふだんと同じく待ちを延ばす。
            if (!click && input.Key is not (FlowKey.Confirm or FlowKey.Back)) { return false; }
            if (input.Time < _answerSince || Suppressed()) { return false; }
            if (click) { return input.X == 0; }
            if (input.Key == FlowKey.Back) { return true; }
            if (_uncertainAt.HasValue)
            {
                // 何を選んだ決定か分からないので、確認を残す。押している途中のクリックも承認にしない。
                RefuseEarlierClicks(input);
                return false;
            }

            return Cursor == 0;
        }

        private void SkipInputsBefore(double until)
        {
            while (_queue.Count > 0 && _queue[0].Time < until)
            {
                var input = _queue[0];
                _queue.RemoveAt(0);
                if (input.Kind is InputKind.UncertainDirection or InputKind.LateConfirm || CancelsInSkip(input, until))
                {
                    Apply(input);
                    continue;
                }

                if (input.Kind != InputKind.Key)
                {
                    // セル・部品・ホイール・メニューのクリックは飛ばした区間の分を当てない。
                    continue;
                }

                var id = (input.Key, input.Source, input.Device);
                if (input.Down)
                {
                    // 押したことは覚えるが、離して押し直すまで効かせない。
                    if (Screen == FlowScreen.Confirm || input.Time < _confirmationBoundary) { continue; }
                    _held.Add(id);
                    _stale.Add(id);
                }
                else
                {
                    _held.Remove(id);
                    _stale.Remove(id);
                }
            }
        }

        private bool IsHeld(FlowKey key)
        {
            foreach (var id in _held)
            {
                if (id.Key == key && !_stale.Contains(id))
                {
                    return true;
                }
            }

            return false;
        }

        private void SortQueue() => _queue.Sort((a, b) =>
        {
            var byTime = a.Time.CompareTo(b.Time);
            return byTime != 0 ? byTime : a.Seq.CompareTo(b.Seq);
        });

        /// <summary>
        /// 端末が採用しない古い方向が確認に届いた。選択は動かさないが、何を選んだつもりか分からないので、選び直すまでキーの承認を止める。
        /// </summary>
        public void UncertainDirection(double time) => AddLate(time, InputKind.UncertainDirection);

        /// <summary>
        /// 端末が採用しない古い決定が確認に届いた。押した時に「やめる」を選んでいたと分かるときだけ取消にし、承認にはしない。
        /// </summary>
        public void LateConfirm(double time) => AddLate(time, InputKind.LateConfirm);

        private void AddLate(double time, InputKind kind)
        {
            if (!double.IsFinite(time) || Screen != FlowScreen.Confirm || time < _confirmationBoundary) { return; }
            _queue.Add(new Input
            {
                Time = time,
                Kind = kind,
                Version = _screenVersion,
                Seq = _inputSeq++,
            });
            SortQueue();
        }

        private void MarkUncertain(Input input)
        {
            if (input.Version == _screenVersion && input.Time >= _lastDirection)
            {
                _uncertainAt = Math.Max(input.Time, _uncertainAt ?? input.Time);
                if (input.Time <= _lateConfirmAt)
                {
                    DoubtSelection(input);
                    Cursor = 0;
                }
            }
        }

        /// <summary>取消を取りこぼしたかもしれない。結果が描かれる前のクリックでも方向でも承認させず、選び直しを求める。</summary>
        private void DoubtSelection(Input input)
        {
            RefuseEarlierClicks(input);
            _uncertainAt = Math.Max(_unseenUntil, _uncertainAt ?? _unseenUntil);
        }

        private void ApplyLateConfirm(Input input)
        {
            if (input.Version != _screenVersion) { return; }
            if (input.Time < _answerSince || Suppressed()) { return; }
            if (_uncertainAt.HasValue || input.Time <= _lastDirection)
            {
                // 押した時に何を選んでいたか分からない。
                DoubtSelection(input);
                Cursor = 0;
            }
            else if (Cursor == 0)
            {
                ConfirmMenu();
            }
            else
            {
                _lateConfirmAt = Math.Max(input.Time, _lateConfirmAt);
            }
        }

        private void Apply(Input input)
        {
            if (input.Kind == InputKind.UncertainDirection)
            {
                MarkUncertain(input);
                return;
            }

            if (input.Kind == InputKind.LateConfirm)
            {
                ApplyLateConfirm(input);
                return;
            }

            if (input.Kind != InputKind.Key || input.Down)
            {
                if (input.Time < _confirmationBoundary) { return; }
                if (Screen == FlowScreen.Confirm && input.Version != _screenVersion) { return; }
                if (Screen == FlowScreen.Confirm && input.Kind == InputKind.MenuClick && input.X != 0 && input.Time <= _unseenUntil) { return; }
                if (input.Time < _answerSince &&
                    (input.Kind is InputKind.MenuClick ||
                     (input.Kind == InputKind.Key && input.Key is FlowKey.Confirm or FlowKey.Back)))
                {
                    return;
                }
            }

            switch (input.Kind)
            {
                case InputKind.CellClick:
                    if (Screen == FlowScreen.Edit && input.Version == _screenVersion && _boardGuardTicks <= 0 && input.Time >= _boardSince)
                    {
                        EditCell(input.X, input.Y, input.Down);
                    }

                    break;
                case InputKind.Wheel:
                    if (Screen == FlowScreen.Edit && input.Version == _screenVersion)
                    {
                        var selected = ((int)Selected - 1 + input.X + Parts.KindCount) %
                            Parts.KindCount;
                        Selected = (Part)(selected + 1);
                    }

                    break;
                case InputKind.PartClick:
                    if (Screen == FlowScreen.Edit && input.Version == _screenVersion &&
                        input.X >= 1 && input.X <= Parts.KindCount && _boardGuardTicks <= 0 && input.Time >= _boardSince)
                    {
                        Selected = (Part)input.X;
                    }

                    break;
                case InputKind.MenuClick:
                    if (Screen is not (FlowScreen.Edit or FlowScreen.Run) &&
                        input.Version == _screenVersion &&
                        input.X >= 0 && input.X < CurrentItems.Length && !Suppressed())
                    {
                        Cursor = input.X;
                        ConfirmMenu();
                        if (Screen == FlowScreen.Edit)
                        {
                            // 項目の下には盤のマスがある。ダブルクリックの 2 回目で、始まった機械を変えない。
                            _boardGuardTicks = GuardTicks;
                        }
                    }

                    break;
                default:
                    ApplyKey(input);
                    break;
            }
        }

        private void EditCell(int x, int y, bool erase)
        {
            if (erase)
            {
                if (Machine.Erase(x, y))
                {
                    _events.Add(FlowEvent.Erased);
                    DropSavedNotice();
                }

                return;
            }

            // 同じ部品を置き直しても、保存する中身は変わらない
            var before = Machine.At(x, y);
            if (Machine.Place(x, y, Selected))
            {
                _events.Add(FlowEvent.Placed);
                if (before != Selected)
                {
                    DropSavedNotice();
                }
            }
        }

        private void ApplyKey(Input input)
        {
            var id = (input.Key, input.Source, input.Device);
            if (!input.Down)
            {
                _held.Remove(id);
                _stale.Remove(id);
                return;
            }

            if (!_held.Add(id))
            {
                return;
            }

            if (input.Version != _screenVersion || (input.Key is FlowKey.Confirm or FlowKey.Back && Suppressed()))
            {
                _stale.Add(id);
                return;
            }

            if (NeedsReselection(input)) { return; }

            if (Screen == FlowScreen.Edit)
            {
                if (input.Key >= FlowKey.Digit1 && input.Key <= FlowKey.Digit8)
                {
                    Selected = (Part)(input.Key - FlowKey.Digit1 + 1);
                }
                else if (input.Key == FlowKey.ToggleRun)
                {
                    StartRun();
                }
                else if (input.Key == FlowKey.NextChallenge)
                {
                    // 課題が変わると編集する機械が変わるので、画面の遷移と同じく入力の境目にする：
                    // 切り替える前の課題を見て押したクリックを、新しい課題の機械に当てない。
                    Challenge = (Challenge + 1) % _config.ChallengeCount;
                    Notice = null;
                    BeginInputEpoch();
                }
                else if (input.Key == FlowKey.Back)
                {
                    _pausedFrom = Screen;
                    SetScreen(FlowScreen.Paused);
                }
            }
            else if (Screen == FlowScreen.Run)
            {
                if (input.Key == FlowKey.ToggleRun && _goalWait <= 0)
                {
                    // 達成の演出の待ちの間は R で取り消さない（達成したら必ず次の課題か結果へ移る）。
                    Notice = null;
                    StopRun();
                }
                else if (input.Key == FlowKey.Back)
                {
                    _pausedFrom = Screen;
                    SetScreen(FlowScreen.Paused);
                }
            }
            else
            {
                switch (input.Key)
                {
                    case FlowKey.Up:
                    case FlowKey.Down:
                        _menuHeldDirection = input.Key == FlowKey.Up ? -1 : 1;
                        MoveCursor(_menuHeldDirection);
                        break;
                    case FlowKey.Confirm:
                        ConfirmMenu();
                        break;
                    case FlowKey.Back:
                        if (Screen == FlowScreen.HowTo)
                        {
                            SetScreen(FlowScreen.Title);
                            _events.Add(FlowEvent.MenuBack);
                        }
                        else if (Screen == FlowScreen.Paused)
                        {
                            SetScreen(_pausedFrom);
                            _events.Add(FlowEvent.MenuBack);
                        }
                        else if (Screen == FlowScreen.Confirm)
                        {
                            CancelConfirm();
                            _events.Add(FlowEvent.MenuBack);
                        }

                        break;
                }
            }
        }

        private void MoveCursor(int delta)
        {
            var items = CurrentItems;
            if (items.Length == 0)
            {
                return;
            }

            Cursor = (Cursor + delta + items.Length) % items.Length;
            _menuRepeatTick = 0;
            _events.Add(FlowEvent.MenuMove);
        }

        private void MenuRepeat()
        {
            if (_menuHeldDirection == 0)
            {
                return;
            }

            var key = _menuHeldDirection < 0 ? FlowKey.Up : FlowKey.Down;
            if (!IsHeld(key))
            {
                _menuHeldDirection = 0;
                return;
            }

            _menuRepeatTick++;
            if (_menuRepeatTick >= _settings.RepeatDelayTicks &&
                (_menuRepeatTick - _settings.RepeatDelayTicks) % _settings.RepeatIntervalTicks == 0)
            {
                var items = CurrentItems;
                if (items.Length > 0)
                {
                    Cursor = (Cursor + _menuHeldDirection + items.Length) % items.Length;
                    _events.Add(FlowEvent.MenuMove);
                }
            }
        }

        private void ConfirmMenu()
        {
            _events.Add(FlowEvent.MenuConfirm);
            switch (Screen)
            {
                case FlowScreen.Title:
                    ConfirmTitle();
                    break;
                case FlowScreen.HowTo:
                    SetScreen(FlowScreen.Title);
                    break;
                case FlowScreen.Paused:
                    switch (CurrentItems[Cursor])
                    {
                        case Texts.Resume:
                            SetScreen(_pausedFrom);
                            break;
                        case Texts.Save:
                            RequestSave(titleAfter: false);
                            break;
                        case Texts.SaveAndTitle:
                            RequestSave(titleAfter: true);
                            break;
                        default:
                            RequestDiscard(ConfirmKind.Leave);
                            break;
                    }

                    break;
                case FlowScreen.Result:
                    switch (CurrentItems[Cursor])
                    {
                        case Texts.RetrySave:
                            RequestSave(titleAfter: false);
                            break;
                        case Texts.PlayAgain:
                            RequestDiscard(ConfirmKind.Restart);
                            break;
                        default:
                            RequestDiscard(ConfirmKind.Leave);
                            break;
                    }

                    break;
                case FlowScreen.Confirm:
                    AnswerConfirm();
                    break;
            }
        }

        private void ConfirmTitle()
        {
            switch (CurrentItems[Cursor])
            {
                case Texts.Continue:
                    LoadRun();
                    break;
                case Texts.Reread:
                    Reread();
                    break;
                case Texts.NewRun:
                    RequestNewRun();
                    break;
                default:
                    SetScreen(FlowScreen.HowTo);
                    break;
            }
        }

        private void AnswerConfirm()
        {
            if (Cursor == 0)
            {
                CancelConfirm();
                return;
            }

            // 先に元の画面へ戻す。保存領域が例外を投げても、相手を失った確認の画面を残さない。
            var (kind, ticket, target, titleAfter) = (Confirming, _ticket, _target, _titleAfterSave);
            CloseConfirm();
            switch (kind)
            {
                case ConfirmKind.NewRun:
                    StartConfirmedRun(target);
                    break;
                case ConfirmKind.Overwrite:
                    Overwrite(ticket, titleAfter);
                    break;
                case ConfirmKind.Restart:
                    ReadAgain();
                    BeginNewRun(_written);
                    break;
                default:
                    ToTitle();
                    Notice = Texts.LeftWithoutSaving;
                    break;
            }
        }

        // ---- 進行の始まりと終わり ----

        /// <summary>
        /// 新しい進行を始める（タイトルの「最初から」と、保存していない分のない結果からの「もう一度」）。
        /// 始めた後の保存で失うセーブ（読めて、確かめずに書けるもの）があるときだけ、始める前に確かめる。
        /// この周回で書いた記録がそのまま残っていれば、「もう一度」を選んだことを同意とみなして、画面では確かめない。
        /// 読めない・壊れた・後から見つけたセーブは、始めた後も <see cref="SnapshotSave{T}"/> が守る。ここでは何も書かない。
        /// どちらの同意も、そのセーブへの最初の 1 回の書き込みだけに使う（<see cref="_mayReplace"/>）。
        /// </summary>
        private void RequestNewRun()
        {
            ReadAgain();
            if (ReadsAsOwn && !Same(_save.Content, _written))
            {
                _target = _save.Content;
                OpenConfirm(ConfirmKind.NewRun, Texts.NewRunQuestion(_save.Stored!), "始める");
                return;
            }

            BeginNewRun(_written);
        }

        /// <summary>確かめたセーブがそのまま残っているときだけ始める。違えば始めず、答えは使い捨てる（確認を閉じた時に、続けて押した決定は止めてある）。</summary>
        private void StartConfirmedRun(string? target)
        {
            ReadAgain();
            if (ReadsAsOwn && Same(_save.Content, target))
            {
                BeginNewRun(target);
                return;
            }

            RefreshMenu();
            Notice = Texts.NewRunStopped(_save.Existing, _save.ExistingReason);
        }

        /// <summary>
        /// 読み直した直後に始める。今あるセーブが <paramref name="agreed"/>（確かめたか、この周回で書いた中身）のままなら、最初の 1 回の保存で置き換えてよい。
        /// 違うセーブ（書いた後に入れ替わった・続きから読んだだけ・前の周回が置き換えられなかった）は、始めた後も守る。
        /// </summary>
        private void BeginNewRun(string? agreed)
        {
            var existing = ReadsAsOwn ? _save.Content : null;
            Begin(new Progress(NewMachines(), new bool[_config.ChallengeCount], 0, 0));
            (_foreign, _mayReplace) = (existing, existing != null && Same(existing, agreed));
            if (_save.IsProtected || (_foreign != null && !_mayReplace))
            {
                RejectQuietly(HeldMessage());
            }
        }

        /// <summary>今あるセーブを読み直して続きから始める。読めなければ理由を出してタイトルに留まる。</summary>
        private void LoadRun()
        {
            // 見つけたセーブは TryTake が読み直す。読めないのに TryTake を呼ぶと、中でもう一度読んで、知らせずに始めうる。
            if ((!_save.Found && ReadAgain() != ExistingSave.Valid) || !_save.TryTake(out var saved))
            {
                AnnounceSave();
                Guard();
                RefreshMenu();
                Notice = _save.Existing == ExistingSave.Missing ? Texts.NoSave : Texts.StillUnreadable;
                return;
            }

            _events.Add(FlowEvent.Loaded);
            Begin(saved);
            if (AllCleared)
            {
                // 結果の画面の先頭は「もう一度」。続けて押した決定で、確かめずに最初から始めない。
                Guard();
            }
        }

        private void Begin(Progress progress)
        {
            _machines = progress.CopyMachines();
            _cleared = progress.CopyCleared();
            Challenge = progress.Challenge;
            TotalRunTicks = progress.RunTicks;
            Simulation = null;
            _goalWait = -1;
            Notice = null;
            _written = null;
            KeepCurrent(progress);
            SetScreen(AllCleared ? FlowScreen.Result : FlowScreen.Edit);
        }

        /// <summary>
        /// タイトルへ。今の進行は、保存したか、捨てると確かめたもの。画面を替えてから保存領域を読む。
        /// 背景に描く機械は残るが、もう進行ではない（保存も続きもできない）。
        /// </summary>
        private void ToTitle()
        {
            _kept = null;
            (_foreign, _mayReplace, _written) = (null, false, null);
            Simulation = null;
            _goalWait = -1;
            SaveFailed = false;
            SetScreen(FlowScreen.Title);
            ReadAgain();
        }

        /// <summary>
        /// 既存のセーブを読み直す。タイトルと、結果から次の周回を始める時だけに使う。タイトルでは分かったことを知らせる（例外で抜けたら、確かめられなかったことが残る）。
        /// </summary>
        private ExistingSave ReadAgain()
        {
            var before = SaveFailed ? SaveMessage : string.Empty;
            var known = _foreign ?? _save.Content;
            SaveMessage = Texts.ReadUnfinished;
            _save.Reload();
            if (Screen == FlowScreen.Title)
            {
                AnnounceSave();
            }
            else
            {
                SaveMessage = before;
                GuardDiscovered(known);
            }

            return _save.Existing;
        }

        /// <summary>
        /// 結果の画面で、前に知っていた <paramref name="known"/> と違う正常なセーブを見つけたら、同意のない相手として守る。
        /// 「もう一度」をやめても、始めるのを断っても残るので、その後の保存も確かめずには置き換えない。
        /// この周回で書いた記録に戻っていれば守らない。壊れた・消えた・読めないなら <see cref="SnapshotSave{T}"/> に任せる。
        /// </summary>
        private void GuardDiscovered(string? known)
        {
            if (!ReadsAsOwn || Same(_save.Content, _written))
            {
                (_foreign, _mayReplace) = (null, false);
            }
            else if (!Same(_save.Content, known))
            {
                (_foreign, _mayReplace) = (_save.Content, false);
            }
        }

        /// <summary>タイトルで、読めない理由か、読めるようになったことを知らせる。</summary>
        private void AnnounceSave() =>
            SaveMessage = _save.Found ? Texts.FoundOnTitle(_save.Stored!)
                : _save.IsProtected ? Texts.CannotRead(_save.Existing, _save.ExistingReason)
                : string.Empty;

        private void Reread()
        {
            Notice = null;
            ReadAgain();
            Guard();
            RefreshMenu();
            if (!HasSave)
            {
                Notice = Texts.StillUnreadable;
            }
        }

        // ---- 今の進行の保存 ----

        /// <summary>
        /// 確かめずに書いてみる。書けたら、書いた中身を失っても困らない所として覚える。
        /// 置き換えてよいか確かめていないセーブが残っていれば、書かずに null を返す。
        /// </summary>
        private SaveWriteResult? TryWrite()
        {
            BeginWrite();
            if (HeldByForeign()) { return null; }
            var progress = Snapshot();
            return Written(_save.Write(Encode(progress)), progress);
        }

        /// <summary>
        /// <see cref="_foreign"/> を今のファイルに合わせ、前と同じ中身が残っているかを返す。壊れた・消えた・読めないなら null にして、
        /// <see cref="SnapshotSave{T}"/> に任せる（後で読めるようになっても、向こうが見つけたセーブとして守る）。
        /// </summary>
        private bool ForeignIsUnchanged()
        {
            var before = _foreign;
            _save.Reload();
            _foreign = ReadsAsOwn ? _save.Content : null;
            return _foreign != null && Same(_foreign, before);
        }

        private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.Ordinal);

        /// <summary>今の進行のものではないセーブを、確かめずに置き換えることになるか。始めたときの同意は、ここで使い切る。</summary>
        private bool HeldByForeign()
        {
            if (_foreign == null) { return false; }
            var allowed = _mayReplace;
            _mayReplace = false;
            return !(ForeignIsUnchanged() && allowed) && _foreign != null;
        }

        /// <summary>
        /// 書く前に未保存の印を付け、前の「保存しました。」を消す。印は書けたときだけ外すので、例外で抜けても保存できたと見せない。
        /// 保存と関わりのない案内（課題達成など）は残す。
        /// </summary>
        private void BeginWrite()
        {
            RejectQuietly(Texts.SaveUnfinished);
            DropSavedNotice();
        }

        /// <summary>保存した後に中身が変わる・保存し直すときに、前の「保存しました。」だけを消す。</summary>
        private void DropSavedNotice()
        {
            if (Notice == Texts.Saved)
            {
                Notice = null;
            }
        }

        private SaveWriteResult Written(SaveWriteResult result, Progress progress)
        {
            if (result.Saved)
            {
                _foreign = null;
                _written = _save.Content;
                KeepCurrent(progress);
            }

            return result;
        }

        /// <summary>
        /// 手動の保存。まず確かめずに書けるか試し、壊れた・消えた・別のセーブが相手なら、置き換えてよいか確かめる。
        /// 読めないだけのセーブには、確かめても書かない（後で読めるかもしれない）。
        /// </summary>
        private void RequestSave(bool titleAfter)
        {
            var failed = SaveFailed;
            var result = TryWrite();
            var ticket = _foreign == null && result is { Status: SaveWriteStatus.Blocked } ? _save.AskOverwrite() : null;
            if (result == null || ticket != null)
            {
                RejectQuietly(HeldMessage());
                _ticket = ticket;
                _titleAfterSave = titleAfter;
                OpenConfirm(
                    ConfirmKind.Overwrite,
                    Texts.OverwriteQuestion(_save.Existing, _save.ExistingReason, _save.Stored, Snapshot()),
                    "置き換える");
                return;
            }

            Finish(Settle(result), titleAfter, failed);
        }

        /// <summary>
        /// 確かめた相手への 1 回の書き込み。相手が変わっていたら書かずに元の画面へ戻る。
        /// 券がないのは、<see cref="_foreign"/> を置き換えるとき（<see cref="SnapshotSave{T}"/> には自分のセーブに見えるので、券を出さない）。
        /// </summary>
        private void Overwrite(OverwriteTicket? ticket, bool titleAfter)
        {
            BeginWrite();
            var progress = Snapshot();
            SaveWriteResult? result = ticket != null ? Written(_save.WriteConfirmed(ticket, Encode(progress)), progress)
                : ForeignIsUnchanged() ? Written(_save.Write(Encode(progress)), progress) : null;
            var held = result == null || result.Value.Status == SaveWriteStatus.Blocked;
            var changed = held && _save.Existing != ExistingSave.Unreadable;
            Finish(changed ? Reject(Texts.SaveChanged) : Settle(result), titleAfter, failedBefore: true);
        }

        /// <summary>
        /// 手動の保存の後始末。保存できた・できないが変わると項目の並びも変わるので、続けて押した決定を次の項目に当てない。
        /// 同じ項目のまま失敗したときは、すぐにやり直せる。
        /// </summary>
        private void Finish(bool saved, bool titleAfter, bool failedBefore)
        {
            if (saved)
            {
                Notice = Texts.Saved;
            }

            if (SaveFailed != failedBefore)
            {
                Guard();
                RefreshMenu();
            }

            if (saved && titleAfter)
            {
                ToTitle();
            }
        }

        /// <summary>1 回の書き込みの結果を 1 回だけ知らせる。</summary>
        private bool Settle(SaveWriteResult? result)
        {
            if (result is not { Saved: true })
            {
                return Reject(result is { Status: SaveWriteStatus.Failed } failed ? Texts.SaveFailed(failed.Reason) : HeldMessage());
            }

            _events.Add(FlowEvent.Saved);
            return true;
        }

        private bool Reject(string message)
        {
            RejectQuietly(message);
            _events.Add(FlowEvent.SaveFailed);
            return false;
        }

        /// <summary>保存できていない印だけを付ける。保存を試して失敗したわけではない（保留・結果待ち）ので、出来事にしない。</summary>
        private void RejectQuietly(string message)
        {
            SaveFailed = true;
            SaveMessage = message;
        }

        private string HeldMessage() => _foreign != null ? Texts.HeldByTheOldSave : Texts.Held(_save.Existing, _save.ExistingReason);

        /// <summary>今の進行の写しを、失っても困らない所として覚え、保存できていない印を消す。</summary>
        private void KeepCurrent(Progress progress)
        {
            _kept = progress;
            SaveFailed = false;
            SaveMessage = string.Empty;
        }

        // ---- 確認 ----

        /// <summary>今の進行を捨てて、タイトルへ戻る・もう一度始める。保存していない分があるときだけ、失う物を示して確かめる。</summary>
        private void RequestDiscard(ConfirmKind kind)
        {
            if (HasUnsaved)
            {
                OpenConfirm(
                    kind,
                    Texts.DiscardQuestion(_kept!, Snapshot()),
                    kind == ConfirmKind.Restart ? "保存せずに始める" : "保存せずに戻る");
            }
            else if (kind == ConfirmKind.Restart)
            {
                RequestNewRun();
            }
            else
            {
                ToTitle();
            }
        }

        private void OpenConfirm(ConfirmKind kind, string message, string yes)
        {
            _confirmFrom = Screen;
            _confirmRow = Cursor;
            _confirmYes = yes;
            // 初回表示は Unity が別途照合する。ここでは質問を開いた Tick の末を使う。
            _confirmationBoundary = TimeOf(_tick + 1);
            Confirming = kind;
            ConfirmMessage = message;
            Notice = null;
            Guard();
            SetScreen(FlowScreen.Confirm);
        }

        /// <summary>確認を閉じ、開いた画面の選んでいた行へ戻す。</summary>
        private void CloseConfirm()
        {
            // 確認中の操作が遅れて元の画面やプレイに届く場合も除外する。
            _confirmationBoundary = TimeOf(_tick + 1);
            Confirming = ConfirmKind.None;
            ConfirmMessage = string.Empty;
            _ticket = null;
            _target = null;
            Guard();
            SetScreen(_confirmFrom, _confirmRow);
        }

        private void CancelConfirm()
        {
            _save.CancelOverwrite();
            CloseConfirm();
        }

        /// <summary>しばらく決定を受け付けない。押す間が空くまで続く（<see cref="Suppressed"/>）。</summary>
        private void Guard() => _guardTicks = GuardTicks;

        /// <summary>
        /// 確認の開閉・保存のやり直し・読み直しの直後の決定（Enter・Esc・クリック）を、前の画面に向けた連打とみなして捨てるか。
        /// メニューでは連打が続く限り捨てる。編集・実行の画面では延ばさず、決まった間だけ一時停止を捨てる（盤と札のクリックは <see cref="_boardGuardTicks"/>）。
        /// </summary>
        private bool Suppressed()
        {
            if (_guardTicks <= 0)
            {
                return false;
            }

            if (Screen is not (FlowScreen.Edit or FlowScreen.Run))
            {
                Guard();
            }

            return true;
        }

        /// <summary>同じ画面の項目が変わった：前の並びを見て押した入力を捨て、選んでいる行を今の項目の中に収める。</summary>
        private void RefreshMenu() => SetScreen(Screen, Cursor < CurrentItems.Length ? Cursor : 0);

        private void SetScreen(FlowScreen screen, int cursor = 0)
        {
            Screen = screen;
            Cursor = cursor;
            _uncertainAt = null;
            _lastDirection = double.MinValue;
            _lateConfirmAt = double.MinValue;
            BeginInputEpoch();
            _menuHeldDirection = 0;
            _menuRepeatTick = 0;
        }

        /// <summary>
        /// 入力の境目：これより前に届いた入力（前の画面・前の課題を見て押したもの）は当てず、
        /// 押しているキーは離して押し直すまで効かせない。
        /// </summary>
        private void BeginInputEpoch()
        {
            _screenVersion++;
            _stale.Clear();
            foreach (var id in _held)
            {
                _stale.Add(id);
            }
        }

        private enum InputKind
        {
            Key,
            UncertainDirection,
            LateConfirm,
            CellClick,
            Wheel,
            MenuClick,
            PartClick,
        }

        private struct Input
        {
            public double Time;
            public InputKind Kind;
            public FlowKey Key;
            public bool Down;
            public int Source;
            public long Device;
            public int X;
            public int Y;
            public int Version;
            public long Seq;
        }
    }
}
