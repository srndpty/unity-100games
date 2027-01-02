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
        Play,
        Paused,
        StageClear,
        Result,

        /// <summary>失う物を示して確かめる。何を確かめているかは <see cref="EchoFlow.Confirming"/>。</summary>
        Confirm,
    }

    /// <summary>確認の画面で確かめていること。</summary>
    public enum ConfirmKind
    {
        None,

        /// <summary>タイトルから新しい探索を始めると、後の保存で今のセーブを失う。</summary>
        NewRun,

        /// <summary>手動の保存で、今の探索のものではないセーブを置き換える。</summary>
        Overwrite,

        /// <summary>保存できていない探索を捨ててタイトルへ戻る。</summary>
        Leave,

        /// <summary>保存できていない探索を捨てて、結果の画面から新しい探索を始める。</summary>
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
        Slow,
        Ping,
        Assist,
        Debug,
    }

    public enum FlowEvent
    {
        MenuMove,
        MenuConfirm,
        MenuBack,
        Collision,
        Ping,
        StageClear,
        Saved,
        SaveFailed,
        Loaded,
    }

    /// <summary>
    /// 画面遷移と入力。入力には起きた時刻と受け取った時点の画面の版を持たせ、
    /// その時刻を含む Tick に当てる。押下・解放は画面が変わっても渡し、
    /// 単発の操作だけを古い画面のものとして捨てる。同時刻の入力は投入順に当てる。
    /// </summary>
    /// <summary>受け付けた反響ピン 1 回の記録：鳴らした Tick・問・向きと、返りの音（遅れと大きさ）。</summary>
    public readonly struct PingRecord
    {
        public PingRecord(long tick, int stage, int yaw, EchoReturn echo)
        {
            Tick = tick;
            Stage = stage;
            Yaw = yaw;
            Echo = echo;
        }

        public long Tick { get; }

        public int Stage { get; }

        public int Yaw { get; }

        public EchoReturn Echo { get; }
    }

    /// <remarks>
    /// 既存のセーブの保護は <see cref="SnapshotSave{T}"/> に任せ、保存領域を直接読み書きしない。
    /// 自分のセーブを読み直すのは、今の探索を持っていないタイトルと、結果から「もう一度」を始める時だけ。
    /// 作品側で守るのは、前から残っていて、まだ置き換えていないセーブと、「もう一度」の読み直しで見つけた別のセーブ（<see cref="_foreign"/>）。
    /// 置き換えてよいのは、確かめて始めた相手か、この周回で書いた記録（<see cref="_written"/>）がそのまま残っている相手で、始めた後の最初の 1 回だけ（F26）。
    /// </remarks>
    public sealed class EchoFlow
    {
        /// <summary>確認の開閉・保存のやり直し・読み直しの直後に、決定を受け付けない Tick。</summary>
        public const int GuardTicks = 30;

        private readonly EchoConfig _config;
        private readonly FlowSettings _settings;
        private readonly SnapshotSave<EchoRun> _save;
        private readonly List<Input> _queue = new();
        private readonly List<FlowEvent> _events = new();
        private readonly List<PingRecord> _pingsForSound = new();
        private readonly List<PingRecord> _pingLog = new();
        private readonly HashSet<(FlowKey Key, int Source, long Device)> _held = new();
        private readonly HashSet<(FlowKey Key, int Source, long Device)> _stale = new();
        private int _nextSeed;
        private double _startTime;
        private long _tick;
        private int _screenVersion;
        private long _inputSeq;
        private int _pendingYaw;
        private int _menuHeldDirection;
        private int _menuRepeatTick;
        private int _stageClearWait = -1;
        private int _lastCollisions;
        private int _guardTicks;
        private double? _uncertainAt;
        private double _lastDirection = double.MinValue;
        private double _confirmationBoundary = double.MinValue;
        private double _answerSince = double.MinValue;

        // 進行中の Advance の終わり。ここまでの操作は、途中で変わった選択をまだ見ていない。
        private double _frameEnd = double.MinValue;

        // 曖昧な決定を承認にしなかったとき、ここまでに押し始めた承認のクリックも古い答えとして捨てる。
        private double _unseenUntil = double.MinValue;

        // 「はい」を選んでいると見て何もしなかった、遅れて届いた決定の時刻。それより前の方向が後から届いたら、選択は分からなくなる。
        private double _lateConfirmAt = double.MinValue;

        // 確認の選択が最後に動いた時刻。リピートも含む。これより前に押した決定は、何を選んでいたか分からない。
        private double _choiceMovedAt = double.MinValue;

        // 選択が曖昧になってから描き直すまで。ここまでに押した方向では、選び直したことにしない。
        private double _redrawnAt = double.MinValue;

        // 描き直す前の方向を捨てた。続く決定は、それが効いたつもりかもしれないので、1 回だけ断る。
        private bool _directionDropped;

        /// <summary>この Tick に問をクリアした。Tick の終わりに 1 回だけ自動保存する。</summary>
        private bool _autoSaveDue;

        /// <summary>失っても困らない所（始めた・続けた時点か、最後に保存できた時点）。</summary>
        private long _keptTick;
        private int _keptStage;

        private FlowScreen _confirmFrom;
        private int _confirmRow;
        private string _confirmYes = string.Empty;
        private bool _titleAfterSave;
        private OverwriteTicket? _ticket;

        /// <summary>新規開始の確認で見せた、失うセーブの中身。確認を開いている間だけ持つ。</summary>
        private string? _target;

        /// <summary>
        /// 読めているが、今の探索のものではない既存のセーブの中身（失うと確かめて始めた相手か、その後に入れ替わったもの）。置き換えたら null。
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

        public EchoFlow(EchoConfig config, FlowSettings settings, ISaveStore store, int firstSeed)
        {
            config.Validate();
            settings.Validate();
            _config = config.Copy();
            _settings = settings.Copy();
            _nextSeed = firstSeed;
            _save = new SnapshotSave<EchoRun>(store ?? throw new ArgumentNullException(nameof(store)), Decode);
            AnnounceSave();
        }

        public FlowScreen Screen { get; private set; } = FlowScreen.Title;

        public int Cursor { get; private set; }

        public EchoRun? Run { get; private set; }

        /// <summary>画面が変わるか、同じ画面の項目が変わるたびに増える。</summary>
        public int ScreenVersion => _screenVersion;

        /// <summary>復号まで通ったセーブがある（「つづきから」を出せる）。</summary>
        public bool HasSave => _save.Existing == ExistingSave.Valid;

        /// <summary>既存のセーブについて、最後に読んで分かったこと。</summary>
        public ExistingSave Existing => _save.Existing;

        /// <summary>無い・読めないと見ていたのに、後から読めたセーブがある。続けるか、置き換えを確かめて書けるまで守る。</summary>
        public bool FoundSave => _save.Found;

        /// <summary>今の探索を保存できていない（失敗したか、既存のセーブを守るために保留している）。保存できるまで残る。</summary>
        public bool SaveFailed { get; private set; }

        /// <summary>保存・読み込みについての知らせ。遊びの案内（<see cref="Notice"/>）では消えない。</summary>
        public string SaveMessage { get; private set; } = string.Empty;

        /// <summary>
        /// 今の探索を捨てると失う、保存の対象の変化があるか。探索を変えるのは <see cref="EchoRun.Step"/> だけで、必ず Tick が進む。
        /// 音の再生・視点の入力待ち・補助表示は保存の対象ではないので、ここにも入らない。
        /// </summary>
        public bool HasUnsaved => Run != null && Run.Tick != _keptTick;

        /// <summary>保存できていない問のクリア（例：第 1〜2 問）。なければ空。</summary>
        public string UnsavedClears => Run == null ? string.Empty : Texts.Clears(_keptStage, Run.Stage);

        public ConfirmKind Confirming { get; private set; }

        /// <summary>確認の画面の本文。</summary>
        public string ConfirmMessage { get; private set; } = string.Empty;

        public string? Notice { get; private set; }

        /// <summary><see cref="Notice"/> のうち、保存の結果として最後に出したもの。</summary>
        private string? _saveNotice;

        /// <summary>読めていて、<see cref="SnapshotSave{T}"/> が確かめずに上書きする状態。ほかの状態は、無いときを除いて向こうが守る。</summary>
        private bool ReadsAsOwn => _save.Existing == ExistingSave.Valid && !_save.Found;

        /// <summary>補助表示（方向と距離）。既定はオフ。</summary>
        public bool Assist { get; private set; }

        /// <summary>音響モデルの数値表示。</summary>
        public bool DebugCues { get; private set; }

        public long Tick => _tick;

        public int TickRate => _settings.TickRate;

        /// <summary>ゆっくり歩くキーを押しているか（足音を小さくする）。</summary>
        public bool Slow => IsHeld(FlowKey.Slow);

        /// <summary>受け付けた反響ピンの記録（試合ごとに 0 から）。操縦役が返りの音を「聞く」ために読む。</summary>
        public IReadOnlyList<PingRecord> PingLog => _pingLog;

        /// <summary>
        /// 問をクリアしたときの自動保存の成功数・失敗数（試合ごとに 0 から）。1 回のクリアでどちらかが 1 だけ増える。
        /// 失敗には、既存のセーブを守るための保留と、保存領域の例外を含む。手動の保存とやり直しは数えない。
        /// </summary>
        public int AutoSaves { get; private set; }

        public int AutoSaveFailures { get; private set; }

        public EchoConfig Config => _config.Copy();

        public string[] CurrentItems => Screen switch
        {
            FlowScreen.Title => Texts.TitleItems(_save.Existing),
            FlowScreen.HowTo => Texts.HowToItems,
            FlowScreen.Paused => Texts.PauseItems(SaveFailed),
            FlowScreen.StageClear => Texts.StageClearItems(SaveFailed),
            FlowScreen.Result => Texts.ResultItems(SaveFailed),
            FlowScreen.Confirm => Texts.ConfirmItems(_confirmYes),
            _ => Array.Empty<string>(),
        };

        public void Start(double now)
        {
            _startTime = now;
            _tick = 0;
            ResetInput();
            _uncertainAt = null;
            _lastDirection = double.MinValue;
            _confirmationBoundary = Screen == FlowScreen.Confirm ? now : double.MinValue;
            _answerSince = double.MinValue;
            _frameEnd = double.MinValue;
            _unseenUntil = double.MinValue;
            _redrawnAt = double.MinValue;
            _lateConfirmAt = double.MinValue;
            _choiceMovedAt = double.MinValue;
            _directionDropped = false;
        }

        /// <summary>無効化では入力だけを捨て、探索や確認の進行は変えない。</summary>
        public void ResetInput()
        {
            // 同じ確認が残る間は、捨てる入力に含まれる選択の不確かさだけを引き継ぐ。
            // 描き直すのは次に進める時なので、それまでの操作は全て「描く前」になる。
            _frameEnd = double.PositiveInfinity;
            foreach (var input in _queue)
            {
                if (input.Kind == InputKind.UncertainDirection) { MarkUncertain(input); }
            }

            _queue.Clear();
            _menuHeldDirection = 0;
            _menuRepeatTick = 0;
            _held.Clear();
            _stale.Clear();
            _pendingYaw = 0;
        }

        /// <summary>確認で実際の押下と区別できない方向通知を受けた。古い保持から選択を動かさない。</summary>
        public void UncertainDirection(double time)
        {
            if (double.IsFinite(time) && Screen == FlowScreen.Confirm && time >= _confirmationBoundary)
            {
                _queue.Add(new Input
                {
                    Time = time,
                    Kind = InputKind.UncertainDirection,
                    Version = _screenVersion,
                    Seq = _inputSeq++,
                });
                SortQueue();
            }
        }

        /// <summary>
        /// 確認で、遅れて届いた決定（押した時に選んでいた項目が、今の選択と同じとは限らない）を受けた。
        /// 取消には使うが、承認には決して使わない。
        /// </summary>
        public void LateConfirm(double time)
        {
            if (double.IsFinite(time) && Screen == FlowScreen.Confirm && time >= _confirmationBoundary)
            {
                _queue.Add(new Input
                {
                    Time = time,
                    PressedAt = time,
                    Kind = InputKind.LateConfirm,
                    Version = _screenVersion,
                    Seq = _inputSeq++,
                });
                SortQueue();
            }
        }

        // 決定を挟む複数の通知を登録時にまとめない。省略区間でも選択の不確かさは残す。
        private void MarkUncertain(Input input)
        {
            if (input.Version != _screenVersion) { return; }
            if (input.Time >= _lastDirection)
            {
                _uncertainAt = Math.Max(input.Time, _uncertainAt ?? input.Time);
                _redrawnAt = Math.Max(_frameEnd, _redrawnAt);
            }

            if (input.Time <= _lateConfirmAt) { DoubtChoice(input); }
        }

        /// <summary>取消だったかもしれない決定が残った。「やめる」へ戻し、描き直した後の選び直しを求める。</summary>
        private void DoubtChoice(Input input)
        {
            RefuseEarlierClicks(input);
            _uncertainAt = Math.Max(_unseenUntil, _uncertainAt ?? _unseenUntil);
            if (Cursor != 0) { MoveCursor(-1); }
            _menuHeldDirection = 0;
        }

        /// <summary>遅れて届いた決定。押した時に「やめる」だったと分かるときだけ取消にし、分からなければ確認を残す。</summary>
        private void ApplyLateConfirm(Input input)
        {
            if (input.Version != _screenVersion || input.Time < _answerSince || Suppressed()) { return; }
            if (_uncertainAt.HasValue || input.Time <= _choiceMovedAt || input.Time <= _unseenUntil)
            {
                DoubtChoice(input);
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

        /// <summary>止まっている間に曖昧になった選択は、ここで進めた結果として初めて描かれる。</summary>
        private void SetRedraw(double time)
        {
            if (!double.IsPositiveInfinity(_frameEnd)) { return; }
            _frameEnd = time;
            if (double.IsPositiveInfinity(_redrawnAt)) { _redrawnAt = time; }
            if (double.IsPositiveInfinity(_unseenUntil)) { _unseenUntil = time; }
            if (_uncertainAt == double.PositiveInfinity) { _uncertainAt = time; }
        }

        /// <summary>曖昧な選択への決定は、取消だったかもしれない。結果が描かれる前に押し始めたクリックで承認しない。</summary>
        private void RefuseEarlierClicks(Input input) =>
            _unseenUntil = Math.Max(Math.Max(input.Time, _frameEnd), _unseenUntil);

        private bool NeedsReselection(Input input)
        {
            if (Screen != FlowScreen.Confirm) { return false; }
            if (input.Key is FlowKey.Up or FlowKey.Down)
            {
                _lastDirection = Math.Max(input.Time, _lastDirection);
                if (input.Time <= _lateConfirmAt)
                {
                    DoubtChoice(input);
                    return true;
                }

                if (_uncertainAt.HasValue && (input.Time <= _redrawnAt || input.Time <= _unseenUntil))
                {
                    _directionDropped = true;
                    return true;
                }

                _directionDropped = false;
                if (input.Time >= _uncertainAt) { _uncertainAt = null; }
                return false;
            }

            // 取消と明示的なクリックは通す。曖昧な選択へのキー決定だけを「やめる」に戻す。
            if (input.Key != FlowKey.Confirm) { return false; }
            if (input.Time <= _unseenUntil) { return true; }
            if (Cursor == 0 ? !_directionDropped : !_uncertainAt.HasValue && input.Time >= _choiceMovedAt) { return false; }
            _directionDropped = false;
            RefuseEarlierClicks(input);
            // 戻した結果が描かれる前に押した方向では、選び直したことにしない。
            _uncertainAt = _unseenUntil;
            if (Cursor != 0) { MoveCursor(-1); }
            return true;
        }

        public double TimeOf(long tick) => _startTime + (tick / (double)_settings.TickRate);

        public void Key(double time, FlowKey key, bool down, int source = 0) =>
            Key(time, key, down, source, 0);

        /// <summary>接続ごとに割当を区別する。切断前の解放は再接続後の保持に触れない。</summary>
        public void Key(double time, FlowKey key, bool down, int source, long device)
        {
            _queue.Add(new Input
            {
                Time = time,
                PressedAt = time,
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

        /// <summary>マウス視点の回転量（yaw 単位）。Tick の中で累積する。</summary>
        public void Look(double time, int yawDelta)
        {
            _queue.Add(new Input
            {
                Time = time,
                PressedAt = time,
                Kind = InputKind.Look,
                X = yawDelta,
                Version = _screenVersion,
                Seq = _inputSeq++,
            });
            SortQueue();
        }

        /// <summary>項目のクリック。押した時に描かれていた画面の版を渡す。当てる時に変わっていたら捨てる。</summary>
        public void MenuClick(double time, int screenVersion, int index) =>
            MenuClick(time, screenVersion, index, time);

        /// <summary>同じ時計の押下秒で受付資格を、成立秒で処理順と適用 Tick を決める。</summary>
        public void MenuClick(double completedAt, int screenVersion, int index, double pressedAt)
        {
            if (!double.IsFinite(completedAt) || !double.IsFinite(pressedAt) || pressedAt > completedAt) { return; }
            _queue.Add(new Input
            {
                Time = completedAt,
                PressedAt = pressedAt,
                Kind = InputKind.MenuClick,
                X = index,
                Version = screenVersion,
                Seq = _inputSeq++,
            });
            SortQueue();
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

            if (Screen == FlowScreen.Play)
            {
                SetScreen(FlowScreen.Paused);
            }
        }

        /// <summary>
        /// 音声の出力が作り直された。音を手掛かりに進むので、遊んでいる間なら一時停止にして知らせる
        /// （ためた入力・押している状態はフォーカス喪失と同じく捨てる）。
        /// </summary>
        public void AudioReset()
        {
            var playing = Screen == FlowScreen.Play;
            FocusLost();
            if (playing)
            {
                Notice = "音声の出力が変わったので一時停止しました。";
            }
        }

        public void DropPendingClicks() =>
            _queue.RemoveAll(input => input.Kind == InputKind.MenuClick);

        /// <summary>
        /// 時刻まで Tick を進める。1 フレームに進めるのは上限まで。超えた区間は時計の原点だけを
        /// ずらして飛ばし（Tick の番号は実際に進めた分だけ）、飛ばした区間の押下・視点・クリックは当てず、
        /// 解放は当てて押している状態を保つ（092 の SandFlow と同じ）。
        /// </summary>
        public void Advance(double now)
        {
            SetRedraw(now);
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
            SetRedraw(TimeOf(_tick));
            StepWithoutAutoSave();
            AutoSave();
        }

        private void StepWithoutAutoSave()
        {
            var tickEnd = TimeOf(_tick + 1);
            var ping = false;
            while (_queue.Count > 0 && _queue[0].Time < tickEnd)
            {
                var input = _queue[0];
                _queue.RemoveAt(0);
                if (input.Kind == InputKind.UncertainDirection) { MarkUncertain(input); continue; }
                if (input.Kind == InputKind.LateConfirm) { ApplyLateConfirm(input); continue; }
                ping |= Apply(input);
            }

            if (Screen == FlowScreen.Play && Run != null)
            {
                // クリアした Tick に Core は次の問の開始位置へ移る。クリア画面までの待ちでは Core を進めない
                // （押しているキーで歩かせず、次の問の時計も進めない。自動保存と同じ状態のまま渡す）。
                if (_stageClearWait <= 0)
                {
                    StepRun(ping);
                }

                _pendingYaw = 0;

                if (_stageClearWait > 0)
                {
                    _stageClearWait--;
                    if (_stageClearWait == 0)
                    {
                        _stageClearWait = -1;
                        SetScreen(Run.Finished ? FlowScreen.Result : FlowScreen.StageClear);
                    }
                }
            }
            else if (Screen != FlowScreen.Play)
            {
                MenuRepeat();
            }

            // 連打による延長と省略 Tick を反映した実際の解禁時刻。
            if (_guardTicks == 1) { _answerSince = TimeOf(_tick + 1); }
            if (_guardTicks > 0)
            {
                _guardTicks--;
            }

            _tick++;
        }

        public List<FlowEvent> TakeEvents()
        {
            var taken = new List<FlowEvent>(_events);
            _events.Clear();
            return taken;
        }

        /// <summary>
        /// 前に取り出してから受け付けた反響ピン（Ping の出来事と同じ順）。受け付けた時点の問・向き・返りを持つので、
        /// 1 フレームに数回鳴っても、同じ Tick に次の問へ移っても、それぞれの返りを正しく扱える。
        /// </summary>
        public List<PingRecord> TakePings()
        {
            var taken = new List<PingRecord>(_pingsForSound);
            _pingsForSound.Clear();
            return taken;
        }

        private void StepRun(bool ping)
        {
            var run = Run!;
            var intent = new MoveIntent(
                Axis(FlowKey.Up, FlowKey.Down),
                Axis(FlowKey.Right, FlowKey.Left),
                _pendingYaw,
                IsHeld(FlowKey.Slow),
                ping);
            run.Step(intent);
            if (run.TotalCollisions > _lastCollisions)
            {
                _lastCollisions = run.TotalCollisions;
                _events.Add(FlowEvent.Collision);
            }

            if (run.PingThisTick is { } accepted)
            {
                // Step の後の Run は、同じ Tick にゴールへ着くと次の問の初期状態になっている。受け付けた時点の値を使う。
                var record = new PingRecord(_tick, accepted.Stage, accepted.Yaw, accepted.Echo);
                _events.Add(FlowEvent.Ping);
                _pingsForSound.Add(record);
                _pingLog.Add(record);
            }

            if (run.JustClearedStage)
            {
                _events.Add(FlowEvent.StageClear);
                _autoSaveDue = true;
                _stageClearWait = Math.Max(1, _settings.StageClearDelayTicks);
            }
        }

        private void SkipInputsBefore(double until)
        {
            while (_queue.Count > 0 && _queue[0].Time < until)
            {
                var input = _queue[0];
                _queue.RemoveAt(0);
                if (input.Kind == InputKind.UncertainDirection) { MarkUncertain(input); continue; }
                if (input.Kind == InputKind.LateConfirm) { ApplyLateConfirm(input); continue; }
                var pressed = input.Kind == InputKind.MenuClick || (input.Kind == InputKind.Key && input.Down);
                if (pressed && input.PressedAt < _confirmationBoundary) { continue; }
                if (pressed && Screen == FlowScreen.Confirm) { SkipAnswer(input, until); continue; }
                if (input.Kind != InputKind.Key)
                {
                    // 視点とクリックは飛ばした区間の分を当てない。
                    continue;
                }

                var id = (input.Key, input.Source, input.Device);
                if (input.Down)
                {
                    // 押したことは覚えるが、離して押し直すまで効かせない。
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

        /// <summary>
        /// 飛ばした区間で受けた確認への答え。取消だけをふだんと同じ経路で成立させ、承認は当てない。
        /// 方向は当てずに選択を曖昧とし、画面を見ずに続けた方向でも解けないよう、区間の後も <see cref="GuardTicks"/> の間は残す。
        /// </summary>
        private void SkipAnswer(Input input, double until)
        {
            var physical = (input.Key, input.Source, input.Device);
            var click = input.Kind == InputKind.MenuClick;
            if (input.Version != _screenVersion || (!click && _held.Contains(physical))) { return; }
            if (!click && input.Key is FlowKey.Up or FlowKey.Down)
            {
                if (input.Time <= _lateConfirmAt) { DoubtChoice(input); }
                _uncertainAt = until + (GuardTicks / (double)_settings.TickRate);
                return;
            }

            // 受付待ちの間の決定は、飛ばした区間でも取消にせず、ふだんと同じく待ちを延ばす。
            if (!click && input.Key is not (FlowKey.Confirm or FlowKey.Back)) { return; }
            if (input.PressedAt < _answerSince || Suppressed()) { return; }
            if (!click && input.Key == FlowKey.Confirm && _uncertainAt.HasValue)
            {
                // 何を選んだ決定か分からないので、確認を残す。
                RefuseEarlierClicks(input);
                return;
            }

            if (!click && input.Key == FlowKey.Confirm && Cursor != 0 && input.Time < _choiceMovedAt)
            {
                DoubtChoice(input);
                return;
            }

            if (click ? input.X == 0 : input.Key == FlowKey.Back || Cursor == 0) { Apply(input); }
        }

        /// <summary>
        /// 自動の保存。確かめずに書けるときだけ書き、書けなければ探索を持ったまま知らせる（確認の画面は開かない）。
        /// 確認の画面では、答えを待っている相手と探索を変えないように、読み書きも知らせもせず false を返す。
        /// </summary>
        public bool SaveNow()
        {
            if (Run == null || Screen == FlowScreen.Confirm)
            {
                return false;
            }

            var failed = SaveFailed;
            var saved = Settle(TryWrite(), failed);
            if (Screen != FlowScreen.Play && failed != SaveFailed)
            {
                RefreshMenu();
            }

            return saved;
        }

        /// <summary>
        /// クリアした Tick の自動保存。入力・歩き・クリアの待ち・時計を全て終えた Tick の終わりに 1 回だけ行う。
        /// 印は書く前に消すので、保存領域が例外を投げても、次の Tick で繰り返さず、問の進み方も変わらない。
        /// </summary>
        private void AutoSave()
        {
            if (!_autoSaveDue)
            {
                return;
            }

            _autoSaveDue = false;
            var saved = false;
            try
            {
                saved = SaveNow();
            }
            finally
            {
                if (saved)
                {
                    AutoSaves++;
                }
                else
                {
                    AutoSaveFailures++;
                }
            }
        }

        private bool Decode(string content, out EchoRun value, out string reason)
        {
            var ok = SaveCodec.TryDecode(content, _config, out var run, out reason);
            value = run!;
            return ok;
        }

        private int Axis(FlowKey positive, FlowKey negative) =>
            (IsHeld(positive) ? 1 : 0) - (IsHeld(negative) ? 1 : 0);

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

        private bool Apply(Input input)
        {
            if (input.Kind != InputKind.Key || input.Down)
            {
                if (input.PressedAt < _confirmationBoundary) { return false; }
                if (Screen == FlowScreen.Confirm && input.Version != _screenVersion) { return false; }
                if (Screen == FlowScreen.Confirm && input.Kind == InputKind.MenuClick && input.X != 0 && input.PressedAt <= _unseenUntil) { return false; }
                if (input.PressedAt < _answerSince &&
                    (input.Kind is InputKind.MenuClick ||
                     (input.Kind == InputKind.Key && input.Key is FlowKey.Confirm or FlowKey.Back)))
                {
                    return false;
                }
            }

            switch (input.Kind)
            {
                case InputKind.Look:
                    if (Screen == FlowScreen.Play && input.Version == _screenVersion)
                    {
                        _pendingYaw += input.X;
                    }

                    return false;
                case InputKind.MenuClick:
                    if (Screen != FlowScreen.Play && input.Version == _screenVersion &&
                        input.X >= 0 && input.X < CurrentItems.Length && !Suppressed())
                    {
                        Cursor = input.X;
                        ConfirmMenu();
                    }

                    return false;
                default:
                    return ApplyKey(input);
            }
        }

        private bool ApplyKey(Input input)
        {
            var id = (input.Key, input.Source, input.Device);
            if (!input.Down)
            {
                _held.Remove(id);
                _stale.Remove(id);
                return false;
            }

            if (!_held.Add(id))
            {
                return false;
            }

            if (input.Version != _screenVersion || (input.Key is FlowKey.Confirm or FlowKey.Back && Suppressed()))
            {
                _stale.Add(id);
                return false;
            }

            if (NeedsReselection(input))
            {
                _stale.Add(id);
                return false;
            }

            if (Screen == FlowScreen.Play)
            {
                switch (input.Key)
                {
                    case FlowKey.Back:
                        SetScreen(FlowScreen.Paused);
                        break;
                    case FlowKey.Ping:
                        return true;
                    case FlowKey.Assist:
                        Assist = !Assist;
                        Notice = Assist ? "補助表示を出しました。" : null;
                        break;
                    case FlowKey.Debug:
                        DebugCues = !DebugCues;
                        break;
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
                        if (Screen == FlowScreen.Confirm) { _choiceMovedAt = Math.Max(input.Time, _choiceMovedAt); }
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
                            SetScreen(FlowScreen.Play);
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

            return false;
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
                    if (Screen == FlowScreen.Confirm) { _choiceMovedAt = Math.Max(TimeOf(_tick + 1), _choiceMovedAt); }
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
                    switch (Cursor)
                    {
                        case 0:
                            SetScreen(FlowScreen.Play);
                            break;
                        case 1:
                            RequestSave(titleAfter: false);
                            break;
                        case 2:
                            RequestSave(titleAfter: true);
                            break;
                        default:
                            RequestDiscard(ConfirmKind.Leave);
                            break;
                    }

                    break;
                case FlowScreen.StageClear:
                    if (Cursor == 0)
                    {
                        Notice = null;
                        SetScreen(FlowScreen.Play);
                    }
                    else
                    {
                        RequestSave(titleAfter: false);
                    }

                    break;
                case FlowScreen.Result:
                    switch (Cursor)
                    {
                        case 0:
                            RequestDiscard(ConfirmKind.Restart);
                            break;
                        case 1:
                            RequestDiscard(ConfirmKind.Leave);
                            break;
                        default:
                            RequestSave(titleAfter: false);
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

        private void ResetRecords()
        {
            _pingLog.Clear();
            _pingsForSound.Clear();
            AutoSaves = 0;
            AutoSaveFailures = 0;
        }

        // ---- 探索の始まりと終わり ----

        /// <summary>
        /// 新しい探索を始める（タイトルの「最初から」と、保存していない分のない結果からの「もう一度」）。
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
            var run = new EchoRun(_config, _nextSeed);
            _nextSeed++;
            Begin(run);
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
            if ((!_save.Found && ReadAgain() != ExistingSave.Valid) || !_save.TryTake(out var run))
            {
                AnnounceSave();
                Guard();
                RefreshMenu();
                Notice = _save.Existing == ExistingSave.Missing ? Texts.NoSave : Texts.StillUnreadable;
                return;
            }

            _events.Add(FlowEvent.Loaded);
            Begin(run);
            if (run.Finished)
            {
                // 結果の画面の先頭は「もう一度」。続けて押した決定で、確かめずに新しい探索を始めない。
                Guard();
            }
        }

        private void Begin(EchoRun run)
        {
            ResetRecords();
            Run = run;
            _lastCollisions = run.TotalCollisions;
            _stageClearWait = -1;
            Notice = null;
            _written = null;
            KeepCurrent();
            SetScreen(run.Finished ? FlowScreen.Result : FlowScreen.Play);
        }

        /// <summary>タイトルへ。今の探索は、保存したか、捨てると確かめたもの。画面を替えてから保存領域を読む。</summary>
        private void ToTitle()
        {
            Run = null;
            (_foreign, _mayReplace, _written) = (null, false, null);
            _stageClearWait = -1;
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

        // ---- 今の探索の保存 ----

        /// <summary>確かめずに書いてみる。置き換えてよいか確かめていないセーブが残っていれば、書かずに null を返す。</summary>
        private SaveWriteResult? TryWrite()
        {
            BeginWrite();
            return HeldByForeign() ? null : Written(_save.Write(SaveCodec.Encode(Run!, _config)));
        }

        private SaveWriteResult Written(SaveWriteResult result)
        {
            if (result.Saved)
            {
                _foreign = null;
                _written = _save.Content;
            }

            return result;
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

        /// <summary>今の探索のものではないセーブを、確かめずに置き換えることになるか。始めたときの同意は、ここで使い切る。</summary>
        private bool HeldByForeign()
        {
            if (_foreign == null) { return false; }
            var allowed = _mayReplace;
            _mayReplace = false;
            return !(ForeignIsUnchanged() && allowed) && _foreign != null;
        }

        /// <summary>
        /// 書く前に未保存の印を付け、前の保存の結果の案内を消す。印は書けたときだけ外すので、例外で抜けても保存できたと見せない。
        /// 保存と関わりのない案内（音声の再初期化・補助表示）は残す。
        /// </summary>
        private void BeginWrite()
        {
            RejectQuietly(Texts.SaveUnfinished);
            if (Notice == _saveNotice)
            {
                Notice = null;
            }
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
                    Texts.OverwriteQuestion(_save.Existing, _save.ExistingReason, _save.Stored, Run!),
                    "置き換える");
                return;
            }

            Finish(Settle(result, failed), titleAfter, failed);
        }

        /// <summary>
        /// 確かめた相手への 1 回の書き込み。相手が変わっていたら書かずに元の画面へ戻る。
        /// 券がないのは、<see cref="_foreign"/> を置き換えるとき（<see cref="SnapshotSave{T}"/> には自分のセーブに見えるので、券を出さない）。
        /// </summary>
        private void Overwrite(OverwriteTicket? ticket, bool titleAfter)
        {
            BeginWrite();
            var content = SaveCodec.Encode(Run!, _config);
            SaveWriteResult? result = ticket != null ? Written(_save.WriteConfirmed(ticket, content))
                : ForeignIsUnchanged() ? Written(_save.Write(content)) : null;
            var held = result == null || result.Value.Status == SaveWriteStatus.Blocked;
            var changed = held && _save.Existing != ExistingSave.Unreadable;
            Finish(changed ? Reject(Texts.SaveChanged) : Settle(result, failedBefore: true), titleAfter, failedBefore: true);
        }

        /// <summary>手動の保存の後始末。項目の並びが変わりうるときは、続けて押した決定を次の項目に当てない。</summary>
        private void Finish(bool saved, bool titleAfter, bool failedBefore)
        {
            if (!saved || failedBefore)
            {
                Guard();
            }

            if (saved && titleAfter)
            {
                ToTitle();
                return;
            }

            RefreshMenu();
        }

        /// <summary>1 回の書き込みの結果を 1 回だけ知らせる。</summary>
        private bool Settle(SaveWriteResult? result, bool failedBefore)
        {
            if (result is not { Saved: true })
            {
                return Reject(result is { Status: SaveWriteStatus.Failed } failed ? Texts.SaveFailed(failed.Reason) : HeldMessage());
            }

            KeepCurrent();
            Notice = _saveNotice = failedBefore ? Texts.Recovered : Texts.Saved;
            _events.Add(FlowEvent.Saved);
            return true;
        }

        private bool Reject(string message)
        {
            RejectQuietly(message);
            Notice = _saveNotice = message;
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

        /// <summary>今の探索を、失っても困らない所として覚え、保存できていない印を全て消す。</summary>
        private void KeepCurrent()
        {
            _keptTick = Run!.Tick;
            _keptStage = Run.Stage;
            SaveFailed = false;
            SaveMessage = string.Empty;
        }

        // ---- 確認 ----

        /// <summary>今の探索を捨てて、タイトルへ戻る・もう一度始める。保存していない分があるときだけ、失う物を示して確かめる。</summary>
        private void RequestDiscard(ConfirmKind kind)
        {
            if (HasUnsaved)
            {
                OpenConfirm(
                    kind,
                    Texts.DiscardQuestion(UnsavedClears, Run!.Tick - _keptTick),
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
        /// メニューでは連打が続く限り捨てる。遊ぶ画面では延ばさず、決まった間だけ一時停止を捨てる。
        /// </summary>
        private bool Suppressed()
        {
            if (_guardTicks <= 0)
            {
                return false;
            }

            if (Screen != FlowScreen.Play)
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
            _lateConfirmAt = double.MinValue;
            _choiceMovedAt = double.MinValue;
            _directionDropped = false;
            _uncertainAt = null;
            _lastDirection = double.MinValue;
            _screenVersion++;
            _stale.Clear();
            foreach (var id in _held)
            {
                _stale.Add(id);
            }

            _menuHeldDirection = 0;
            _menuRepeatTick = 0;
        }

        private enum InputKind
        {
            UncertainDirection,
            LateConfirm,
            Key,
            Look,
            MenuClick,
        }

        private struct Input
        {
            public double Time;
            public double PressedAt;
            public InputKind Kind;
            public FlowKey Key;
            public bool Down;
            public int Source;
            public long Device;
            public int X;
            public int Version;
            public long Seq;
        }
    }
}
