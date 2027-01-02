using System;
using System.Collections.Generic;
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
        Result,

        /// <summary>失う物を示して確かめる。何を確かめているかは <see cref="SandFlow.Confirming"/>。</summary>
        Confirm,
    }

    /// <summary>確認の画面で確かめていること。</summary>
    public enum ConfirmKind
    {
        None,

        /// <summary>新しい世界を始めると、後の保存で今のセーブを失う。</summary>
        NewWorld,

        /// <summary>手動の保存で、今の世界のものではないセーブを置き換える。</summary>
        Overwrite,

        /// <summary>保存できていない世界を捨ててタイトルへ戻る。</summary>
        Leave,
    }

    public enum FlowKey
    {
        Up,
        Down,
        Confirm,
        Back,
        Digit1,
        Digit2,
        Digit3,
        Digit4,
        Digit5,
        BrushSmaller,
        BrushLarger,
        PauseToggle,
        StepOnce,
        Reset,
    }

    public enum FlowEvent
    {
        MenuMove,
        MenuConfirm,
        MenuBack,
        Painted,
        GoalAchieved,
        Saved,
        SaveFailed,
        Loaded,
        Reset,
    }

    /// <summary>操縦役の照合用に、遊びの Tick ごとに残す記録。</summary>
    public readonly struct TickRecord
    {
        public TickRecord(long tick, int brushApplied, int paintedCells, uint hash)
        {
            Tick = tick;
            BrushApplied = brushApplied;
            PaintedCells = paintedCells;
            Hash = hash;
        }

        public long Tick { get; }

        /// <summary>その Tick にブラシを当てた回数（押下と押したままの塗り）。変わったセルの数とは別。</summary>
        public int BrushApplied { get; }

        /// <summary>その Tick のブラシで変わったセルの数。</summary>
        public int PaintedCells { get; }

        public uint Hash { get; }
    }

    /// <summary>
    /// 画面遷移と入力。入力には起きた時刻と受け取った時点の画面の版を持たせ、
    /// その時刻を含む Tick に当てる。押下・解放は画面が変わっても渡し、
    /// 単発の操作（決定・戻る・クリック）だけを古い画面のものとして捨てる。
    /// 既存のセーブの保護は <see cref="SnapshotSave{T}"/> に任せ、保存領域を直接読み書きしない。
    /// 符号化するのは保存するときだけで、毎 Tick は行わない。
    /// </summary>
    public sealed class SandFlow
    {
        /// <summary>確認の開閉・保存のやり直し・読み直しの直後に、決定を受け付けない Tick。</summary>
        public const int GuardTicks = 30;

        private static readonly int[] _brushRadii = { 0, 1, 3, 7, 15 };

        private readonly SandConfig _config;
        private readonly FlowSettings _settings;
        private readonly SnapshotSave<SandRun> _save;
        private readonly List<Input> _queue = new();
        private readonly List<FlowEvent> _events = new();
        private readonly List<TickRecord> _records = new();
        private int _nextSeed;
        private double _startTime;
        private long _tick;
        private int _screenVersion;
        // 同じ操作でも割当が異なれば新規押下。画面をまたいだ保持は解放だけを待つ。
        private readonly HashSet<(long Device, int Source)> _held = new();
        private int _menuRepeatTick;
        private int _menuHeldDirection;
        private (long Device, int Source)? _menuOwner;
        private int _goalWaitTicks = -1;
        private bool _timeFrozen;

        // 押しているマウスボタン（ビット 0 = 左、1 = 右）。最後に押したボタンが効き、離すと残りのボタンに戻る。
        private int _pointerHeld;
        private int _activeButton = -1;
        private int _pointerX;
        private int _pointerY;

        // 押している間に動いて、まだその位置を塗っていないか。離すときに最後の位置まで塗る。
        private bool _pointerMovedSincePaint;
        private int _paintedThisTick;
        private int _brushAppliedThisTick;
        private long _inputSeq;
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

        /// <summary>
        /// この Tick に目標を達成した世界。Tick の終わりに自動保存する。同じ Tick に初期化すると <see cref="Run"/> は別の世界に替わり、
        /// ここに残る世界はもう誰も進めないので、達成した盤面のまま書ける。
        /// </summary>
        private SandRun? _achieved;

        /// <summary>失っても困らない所（始めた・続けた・初期化した時点か、最後に保存できた時点）。</summary>
        private KeptPoint _kept;

        private FlowScreen _confirmFrom;
        private int _confirmRow;
        private string _confirmYes = string.Empty;
        private AfterSave _after;
        private OverwriteTicket? _ticket;

        /// <summary>新規開始の確認で見せた、失うセーブの中身。確認を開いている間だけ持つ。</summary>
        private string? _target;

        /// <summary>
        /// 読めているが、今の世界のものではない既存のセーブの中身。次のどちらか。
        /// 今の世界を保存したはずのファイルを読み直したら、入れ替わっていた別のセーブ（<see cref="RereadExpecting"/>）。
        /// 失うと確かめて始めた後、まだ置き換えていないセーブか、その後に入れ替わった物（<see cref="StartConfirmedWorld"/>）。
        /// <see cref="SnapshotSave{T}"/> にはどちらも自分のセーブに見えて守りに入らないので、作品側で守る。
        /// 消してよいのは、今の世界を書けた・世界を始めた（<see cref="KeepCurrent"/>）か、最後まで読み直して別の状態だと分かったときだけ。
        /// 例外・やめる・書き込みの失敗では消さない。
        /// </summary>
        private string? _foreign;

        /// <summary>
        /// 確かめて始めた同意で、<see cref="_foreign"/> を次の 1 回だけ、確かめ直さずに置き換えてよい。
        /// 自動・手動のどちらの保存でも、成否や例外に関わらず、試したら消える。
        /// </summary>
        private bool _mayReplace;

        public SandFlow(SandConfig config, FlowSettings settings, ISaveStore store, int firstSeed)
        {
            config.Validate();
            settings.Validate();
            _config = config.Copy();
            _settings = settings.Copy();
            _nextSeed = firstSeed;
            _save = new SnapshotSave<SandRun>(store ?? throw new ArgumentNullException(nameof(store)), Decode);
            AnnounceSave();
        }

        public FlowScreen Screen { get; private set; } = FlowScreen.Title;

        public int Cursor { get; private set; }

        public SandRun? Run { get; private set; }

        /// <summary>画面が変わるか、同じ画面の項目が変わるたびに増える。</summary>
        public int ScreenVersion => _screenVersion;

        /// <summary>復号まで通ったセーブがある（「つづきから」を出せる）。</summary>
        public bool HasSave => _save.Existing == ExistingSave.Valid;

        /// <summary>既存のセーブについて、最後に読んで分かったこと。</summary>
        public ExistingSave Existing => _save.Existing;

        /// <summary>無い・読めないと見ていたのに、後から読めたセーブがある。続けるか、置き換えを確かめて書けるまで守る。</summary>
        public bool FoundSave => _save.Found;

        /// <summary>今の世界を保存できていない（失敗したか、既存のセーブを守るために保留している）。保存できるまで残る。</summary>
        public bool SaveFailed { get; private set; }

        /// <summary>保存・読み込みについての知らせ。遊びの案内（<see cref="Notice"/>）では消えない。</summary>
        public string SaveMessage { get; private set; } = string.Empty;

        /// <summary>
        /// 今タイトルへ戻ると失う、保存の対象の変化があるか。盤面を変えるのは Tick を進める <see cref="SandRun.Step"/> と、変えたセルを数える
        /// <see cref="SandRun.Paint"/> だけなので、同じ世界で Tick・編集の数・目標が同じなら、保存する内容も同じ。
        /// </summary>
        public bool HasUnsaved => Run != null && !_kept.Matches(Run);

        public ConfirmKind Confirming { get; private set; }

        /// <summary>確認の画面の本文。</summary>
        public string ConfirmMessage { get; private set; } = string.Empty;

        public string? Notice { get; private set; }

        /// <summary>読めていて、<see cref="SnapshotSave{T}"/> が確かめずに上書きする状態。ほかの状態は、無いときを除いて向こうが守る。</summary>
        private bool ReadsAsOwn => _save.Existing == ExistingSave.Valid && !_save.Found;

        /// <summary>
        /// 作品側の守りが要る。読み直しが例外で終わると <see cref="SnapshotSave{T}"/> は「読めない」になって自分で守るので、
        /// そのときは <see cref="_foreign"/> が残っていても任せる（今のファイルを読み直して、その状態で確かめる）。
        /// </summary>
        private bool GuardsForeign => _foreign != null && ReadsAsOwn;

        public Material Selected { get; private set; } = Material.Sand;

        public int BrushIndex { get; private set; } = 2;

        public int BrushRadius => _brushRadii[BrushIndex];

        public bool TimeFrozen => _timeFrozen;

        public long Tick => _tick;

        public IReadOnlyList<TickRecord> Records => _records;

        public SandConfig Config => _config.Copy();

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
            StopRepeat();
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

        /// <summary>ポインタ。座標はセル単位。button 0=置く、1=消す。</summary>
        public void BrushPointer(double time, int x, int y, int button, bool down, bool isMove = false)
        {
            _queue.Add(new Input
            {
                Time = time,
                PressedAt = time,
                Kind = isMove ? InputKind.PointerMove : InputKind.PointerButton,
                X = x,
                Y = y,
                Button = button,
                Down = down,
                Version = _screenVersion,
                Seq = _inputSeq++,
            });
            SortQueue();
        }

        public void Wheel(double time, int delta)
        {
            _queue.Add(new Input
            {
                Time = time,
                PressedAt = time,
                Kind = InputKind.Wheel,
                X = delta,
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

        /// <summary>購読停止時に保留入力と保持を破棄。画面や時計は変えない。</summary>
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
            _held.Clear();
            StopRepeat();
            ReleaseAllButtons();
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

        /// <summary>フォーカス復帰のクリックを捨てる。</summary>
        public void DropPendingClicks()
        {
            _queue.RemoveAll(input => input.Kind == InputKind.MenuClick || (input.Kind == InputKind.PointerButton && input.Down));
            ReleaseAllButtons();
        }

        /// <summary>
        /// now までの Tick を進める。1 フレームに進めるのは MaxTicksPerFrame までで、超えた分（処理落ち・
        /// フォーカスを失っていた間）は時計の原点だけを後ろへずらして飛ばす。Tick の番号は実際に進めた数だけ増える。
        /// 飛ばした区間の入力は、解放と移動だけを当てて押下は捨てる（押したままの状態は押し直すまで効かない）。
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

            for (var i = 0; i < due; i++)
            {
                StepOneTick();
            }
        }

        public void StepOneTick()
        {
            SetRedraw(TimeOf(_tick));
            _paintedThisTick = 0;
            _brushAppliedThisTick = 0;
            var tickEnd = TimeOf(_tick + 1);
            while (_queue.Count > 0 && _queue[0].Time < tickEnd)
            {
                var input = _queue[0];
                _queue.RemoveAt(0);
                if (input.Kind == InputKind.UncertainDirection) { MarkUncertain(input); continue; }
                if (input.Kind == InputKind.LateConfirm) { ApplyLateConfirm(input); continue; }
                Apply(input);
            }

            if (Screen == FlowScreen.Play && Run != null)
            {
                if (_pointerHeld != 0)
                {
                    PaintAtPointer();
                }

                if (!_timeFrozen)
                {
                    var wasAll = Run.Goal.All;
                    Run.Step();
                    if (!wasAll && Run.Goal.All)
                    {
                        OnGoalAchieved();
                    }
                }

                _records.Add(new TickRecord(Run.World.Tick, _brushAppliedThisTick, _paintedThisTick, Run.Hash()));
                if (_goalWaitTicks > 0)
                {
                    _goalWaitTicks--;
                    if (_goalWaitTicks == 0)
                    {
                        _goalWaitTicks = -1;
                        SetScreen(FlowScreen.Result);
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
            SaveAchievement();
        }

        public List<FlowEvent> TakeEvents()
        {
            var taken = new List<FlowEvent>(_events);
            _events.Clear();
            return taken;
        }

        /// <summary>
        /// 自動の保存。確かめずに書けるときだけ書き、書けなければ世界を持ったまま知らせる（確認の画面は開かない）。
        /// 確認の画面では、答えを待っている相手と世界を変えないように、読み書きも知らせもせず false を返す。
        /// </summary>
        public bool SaveNow()
        {
            if (Run == null || Screen == FlowScreen.Confirm)
            {
                return false;
            }

            var failed = SaveFailed;
            var saved = WriteUnasked(Run);
            if (Screen != FlowScreen.Play && failed != SaveFailed)
            {
                RefreshMenu();
            }

            return saved;
        }

        /// <summary>
        /// 確かめずに書けるときだけ書く。<paramref name="run"/> は今の世界か、同じ Tick に初期化する前の達成した世界。
        /// 後者は書けなければ失われるので、理由にそのことを添える（後の保存で書けるのは今の世界だけ）。
        /// </summary>
        private bool WriteUnasked(SandRun run)
        {
            var lost = ReferenceEquals(run, Run) ? string.Empty : Texts.AchievementLost + "\n";
            var text = SaveCodec.Encode(run, _config);
            RejectQuietly(lost + Texts.SaveUnfinished);
            if (WriteUnlessGuarded(text) is not { Status: not SaveWriteStatus.Blocked } result)
            {
                return Reject(lost + HeldMessage());
            }

            return result.Saved ? Accept(run) : Reject(lost + Texts.SaveFailed(result.Reason));
        }

        private bool Decode(string content, out SandRun value, out string reason)
        {
            var ok = SaveCodec.TryDecode(content, _config, out var run, out reason);
            value = run!;
            return ok;
        }

        private void SortQueue() => _queue.Sort((a, b) =>
        {
            var byTime = a.Time.CompareTo(b.Time);
            return byTime != 0 ? byTime : a.Seq.CompareTo(b.Seq);
        });

        private void Apply(Input input)
        {
            if (input.Down || input.Kind is not (InputKind.Key or InputKind.PointerButton))
            {
                if (input.PressedAt < _confirmationBoundary) { return; }
                if (Screen == FlowScreen.Confirm && input.Version != _screenVersion) { return; }
                if (Screen == FlowScreen.Confirm && input.Kind == InputKind.MenuClick && input.X != 0 && input.PressedAt <= _unseenUntil) { return; }
                if (input.PressedAt < _answerSince &&
                    (input.Kind is InputKind.MenuClick or InputKind.PointerButton ||
                     (input.Kind == InputKind.Key && input.Key is FlowKey.Confirm or FlowKey.Back)))
                {
                    return;
                }
            }

            switch (input.Kind)
            {
                case InputKind.Key:
                    ApplyKey(input);
                    break;
                case InputKind.PointerButton:
                    // 解放は画面によらず渡す（091 の教訓）。押下は今の画面のものだけ。
                    if (!input.Down)
                    {
                        // 最後の移動と解放が同じ Tick に届いても、離した位置まで塗ってから離す。
                        if ((_pointerHeld & ButtonBit(input.Button)) != 0 && _activeButton == input.Button &&
                            _pointerMovedSincePaint && Screen == FlowScreen.Play)
                        {
                            PaintAtPointer();
                        }

                        ReleaseButton(input.Button);
                    }
                    else if (Screen == FlowScreen.Play && input.Version == _screenVersion && !Suppressed())
                    {
                        _pointerHeld |= ButtonBit(input.Button);
                        _activeButton = input.Button;
                        _pointerX = input.X;
                        _pointerY = input.Y;
                        PaintAtPointer();
                    }

                    break;
                case InputKind.PointerMove:
                    if (input.X != _pointerX || input.Y != _pointerY)
                    {
                        _pointerMovedSincePaint = true;
                    }

                    _pointerX = input.X;
                    _pointerY = input.Y;
                    break;
                case InputKind.Wheel:
                    if (Screen == FlowScreen.Play && input.Version == _screenVersion)
                    {
                        var next = (int)Selected + Math.Sign(input.X);
                        Selected = (Material)Math.Clamp(next, 1, Materials.KindCount);
                    }

                    break;
                case InputKind.MenuClick:
                    if (Screen != FlowScreen.Play && input.Version == _screenVersion &&
                        input.X >= 0 && input.X < CurrentItems.Length && !Suppressed())
                    {
                        Cursor = input.X;
                        ConfirmMenu();
                    }

                    break;
            }
        }

        /// <summary>処理落ちで飛ばした区間の入力。解放・移動だけを当て、押下は押したままの印だけ付けて効かせない。</summary>
        private void SkipInputsBefore(double until)
        {
            while (_queue.Count > 0 && _queue[0].Time < until)
            {
                var input = _queue[0];
                _queue.RemoveAt(0);
                if (input.Kind == InputKind.UncertainDirection) { MarkUncertain(input); continue; }
                if (input.Kind == InputKind.LateConfirm) { ApplyLateConfirm(input); continue; }
                switch (input.Kind)
                {
                    case InputKind.MenuClick:
                        if (Screen == FlowScreen.Confirm && input.PressedAt >= _confirmationBoundary) { SkipAnswer(input, until); }
                        break;
                    case InputKind.Key when input.Down:
                        if (input.PressedAt < _confirmationBoundary) { break; }
                        if (Screen == FlowScreen.Confirm) { SkipAnswer(input, until); break; }
                        var skipped = (input.Device, input.Source);
                        _held.Add(skipped);
                        if (_menuOwner == skipped) { StopRepeat(); }
                        break;
                    case InputKind.Key:
                    case InputKind.PointerMove:
                        Apply(input);
                        break;
                    case InputKind.PointerButton when !input.Down:
                        ReleaseButton(input.Button);
                        break;
                }
            }
        }

        /// <summary>
        /// 飛ばした区間で受けた確認への答え。取消だけをふだんと同じ経路で成立させ、承認は当てない。
        /// 方向は当てずに選択を曖昧とし、画面を見ずに続けた方向でも解けないよう、区間の後も <see cref="GuardTicks"/> の間は残す。
        /// </summary>
        private void SkipAnswer(Input input, double until)
        {
            var physical = (input.Device, input.Source);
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

        private static int ButtonBit(int button) => 1 << (button & 1);

        private void ReleaseButton(int button)
        {
            _pointerHeld &= ~ButtonBit(button);
            if (_activeButton == button)
            {
                _activeButton = (_pointerHeld & 1) != 0 ? 0 : (_pointerHeld & 2) != 0 ? 1 : -1;
            }
        }

        private void ReleaseAllButtons()
        {
            _pointerHeld = 0;
            _activeButton = -1;
        }

        private void ApplyKey(Input input)
        {
            var physical = (input.Device, input.Source);
            if (!input.Down)
            {
                _held.Remove(physical);
                if (_menuOwner == physical) { StopRepeat(); }
                return;
            }

            if (!_held.Add(physical)) { return; }
            if (input.Version != _screenVersion || (input.Key is FlowKey.Confirm or FlowKey.Back && Suppressed()))
            {
                return;
            }

            if (NeedsReselection(input)) { return; }

            if (Screen == FlowScreen.Play)
            {
                ApplyPlayKey(input.Key);
            }
            else
            {
                // 長押しのリピートを持つのは上下のキーだけ。他のキーの押下・解放でリピートの持ち主を替えない。
                if (input.Key is FlowKey.Up or FlowKey.Down)
                {
                    _menuOwner = physical;
                }

                ApplyMenuKey(input);
            }
        }

        private void ApplyPlayKey(FlowKey key)
        {
            switch (key)
            {
                case FlowKey.Back:
                    SetScreen(FlowScreen.Paused);
                    break;
                case FlowKey.Digit1:
                case FlowKey.Digit2:
                case FlowKey.Digit3:
                case FlowKey.Digit4:
                case FlowKey.Digit5:
                    Selected = (Material)((int)key - (int)FlowKey.Digit1 + 1);
                    break;
                case FlowKey.BrushSmaller:
                    BrushIndex = Math.Max(0, BrushIndex - 1);
                    break;
                case FlowKey.BrushLarger:
                    BrushIndex = Math.Min(_brushRadii.Length - 1, BrushIndex + 1);
                    break;
                case FlowKey.PauseToggle:
                    _timeFrozen = !_timeFrozen;
                    Notice = _timeFrozen ? "時間を止めました。" : null;
                    break;
                case FlowKey.StepOnce:
                    if (_timeFrozen && Run != null)
                    {
                        var wasAll = Run.Goal.All;
                        Run.Step();
                        if (!wasAll && Run.Goal.All)
                        {
                            OnGoalAchieved();
                        }
                    }

                    break;
                case FlowKey.Reset:
                    if (Run != null)
                    {
                        // やり直しは画面の遷移と同じ入力の境目にする：ブラシを離し、押しているキーは押し直すまで
                        // 効かせず、やり直す前に受け取った押下（同じ Tick の 2 回目の C も）を新しい世界に当てない。
                        // 同じ Tick に達成した世界は _achieved に残り、Tick の終わりに保存する。ここで書くと、
                        // 保存領域の例外で初期化だけが抜け、同じ入力でも遊びの進み方が変わる。
                        var seed = Run.World.Seed;
                        Run = new SandRun(_config, seed);
                        _kept = KeptPoint.Of(Run);
                        _records.Clear();
                        _goalWaitTicks = -1;
                        Notice = "初期の地形に戻しました。";
                        _events.Add(FlowEvent.Reset);
                        BeginInputEpoch();
                    }

                    break;
            }
        }

        private void ApplyMenuKey(Input input)
        {
            var key = input.Key;
            switch (key)
            {
                case FlowKey.Up:
                case FlowKey.Down:
                    _menuHeldDirection = key == FlowKey.Up ? -1 : 1;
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

        private void StopRepeat()
        {
            _menuOwner = null;
            _menuHeldDirection = 0;
            _menuRepeatTick = 0;
        }

        private void MenuRepeat()
        {
            if (_menuOwner == null)
            {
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
                    if (Cursor == 0)
                    {
                        SetScreen(FlowScreen.Play);
                    }
                    else if (Cursor == 1)
                    {
                        RequestSave(AfterSave.Stay);
                    }
                    else if (Cursor == 2)
                    {
                        RequestSave(AfterSave.Title);
                    }
                    else
                    {
                        RequestLeave();
                    }

                    break;
                case FlowScreen.Result:
                    switch (Cursor)
                    {
                        case 0:
                            SetScreen(FlowScreen.Play);
                            break;
                        case 1:
                            RequestSave(AfterSave.NewWorld);
                            break;
                        case 2:
                            RequestSave(AfterSave.Title);
                            break;
                        case 3:
                            RequestSave(AfterSave.Stay);
                            break;
                        default:
                            RequestLeave();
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
                    LoadWorld();
                    break;
                case Texts.Reread:
                    Reread();
                    break;
                case Texts.NewWorld:
                    RequestNewWorld();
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
            var (kind, ticket, target, after) = (Confirming, _ticket, _target, _after);
            CloseConfirm();
            switch (kind)
            {
                case ConfirmKind.NewWorld:
                    StartConfirmedWorld(target);
                    break;
                case ConfirmKind.Overwrite:
                    Overwrite(ticket, after);
                    break;
                default:
                    ToTitle();
                    Notice = Texts.LeftWithoutSaving;
                    break;
            }
        }

        // ---- 世界の始まりと終わり ----

        /// <summary>
        /// 新しい世界を始める。始めた後の保存で失うセーブ（読めて、確かめずに書けるもの）があるときだけ、始める前に確かめる。
        /// 読めない・壊れた・後から見つけたセーブは、始めた後も <see cref="SnapshotSave{T}"/> が守る。ここでは何も書かない。
        /// 結果の画面からは、今の世界を保存した直後に来る。読み直してそれが残っていなければ、始めると今の世界を失うので始めない。
        /// </summary>
        private void RequestNewWorld()
        {
            if (!RereadExpecting(_save.Content) && Run != null)
            {
                StopNewWorld();
                return;
            }

            if (ReadsAsOwn)
            {
                _target = _save.Content;
                OpenConfirm(ConfirmKind.NewWorld, Texts.NewWorldQuestion(_save.Stored!), "始める");
                return;
            }

            BeginNewWorld();
        }

        /// <summary>確かめたセーブがそのまま残っているときだけ始める。違えば始めず、答えは使い捨てる。同意は、そのセーブへの最初の 1 回の保存だけに使う。</summary>
        private void StartConfirmedWorld(string? target)
        {
            if (!RereadExpecting(target))
            {
                StopNewWorld();
                return;
            }

            BeginNewWorld();
            (_foreign, _mayReplace) = (target, true);
        }

        /// <summary>始めずに、元の画面に留まって理由を知らせる。</summary>
        private void StopNewWorld()
        {
            var stopped = Texts.NewWorldStopped(_save.Existing, _save.ExistingReason);
            if (Run != null)
            {
                RejectQuietly(stopped);
            }

            Guard();
            RefreshMenu();
            Notice = stopped;
        }

        /// <summary>
        /// 読み直して、<paramref name="expected"/> がそのまま残っているかを返す。今の世界があるとき、<paramref name="expected"/> はそれを保存した中身。
        /// 確かめられるまでは保存済みと見なさない（例外で抜けたら未保存のまま残る）。別の正常なセーブだったら守る。
        /// </summary>
        private bool RereadExpecting(string? expected)
        {
            if (Run != null)
            {
                _kept = default;
                RejectQuietly(Texts.ReadUnfinished);
            }

            ReadAgain();
            var same = ReadsAsOwn && string.Equals(_save.Content, expected, StringComparison.Ordinal);
            if (Run == null)
            {
                return same;
            }

            if (same)
            {
                KeepCurrent();
            }
            else
            {
                NoteForeign();
            }

            return same;
        }

        /// <summary>最後まで読み直した結果から、作品側で守る相手を決め直す。</summary>
        private void NoteForeign() => _foreign = ReadsAsOwn ? _save.Content : null;

        private void BeginNewWorld()
        {
            var run = new SandRun(_config, _nextSeed);
            _nextSeed++;
            Begin(run);
            if (_save.IsProtected)
            {
                RejectQuietly(HeldMessage());
            }
        }

        /// <summary>今あるセーブを読み直して続きから始める。読めなければ理由を出してタイトルに留まる。</summary>
        private void LoadWorld()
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
        }

        private void Begin(SandRun run)
        {
            Run = run;
            _records.Clear();
            _goalWaitTicks = -1;
            _achieved = null;
            _timeFrozen = false;
            Notice = null;
            KeepCurrent();
            SetScreen(FlowScreen.Play);
        }

        /// <summary>タイトルへ。今の世界は、保存したか、捨てると確かめたもの。画面を替えてから保存領域を読む。</summary>
        private void ToTitle()
        {
            Run = null;
            _goalWaitTicks = -1;
            _achieved = null;
            SaveFailed = false;
            SetScreen(FlowScreen.Title);
            ReadAgain();
        }

        /// <summary>既存のセーブを読み直す。タイトルでは、分かったことを知らせる（例外で抜けたら、確かめられなかったことが残る）。</summary>
        private ExistingSave ReadAgain()
        {
            if (Run == null)
            {
                SaveMessage = Texts.ReadUnfinished;
            }

            _save.Reload();
            if (Run == null)
            {
                AnnounceSave();
            }

            return _save.Existing;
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

        // ---- 今の世界の保存 ----

        /// <summary>
        /// 手動の保存。まず確かめずに書けるか試し、壊れた・消えた・別のセーブが相手なら、置き換えてよいか確かめる。
        /// 読めないだけのセーブには、確かめても書かない（後で読めるかもしれない）。
        /// </summary>
        private void RequestSave(AfterSave after)
        {
            var text = SaveCodec.Encode(Run!, _config);
            var failed = SaveFailed;
            RejectQuietly(Texts.SaveUnfinished);
            if (WriteUnlessGuarded(text) is { Status: not SaveWriteStatus.Blocked } result)
            {
                Finish(AcceptOrReject(result), after, failed);
                return;
            }

            var ticket = GuardsForeign ? null : _save.AskOverwrite();
            if (ticket == null && !GuardsForeign)
            {
                Finish(Reject(HeldMessage()), after, failed);
                return;
            }

            RejectQuietly(HeldMessage());
            OpenOverwrite(ticket, after);
        }

        private void OpenOverwrite(OverwriteTicket? ticket, AfterSave after)
        {
            _ticket = ticket;
            _after = after;
            OpenConfirm(
                ConfirmKind.Overwrite,
                Texts.OverwriteQuestion(_save.Existing, _save.ExistingReason, _save.Stored, Run!),
                "置き換える");
        }

        /// <summary>確かめた相手への 1 回の書き込み。相手が変わっていたら書かずに元の画面へ戻る。</summary>
        private void Overwrite(OverwriteTicket? ticket, AfterSave after)
        {
            var text = SaveCodec.Encode(Run!, _config);
            RejectQuietly(Texts.SaveUnfinished);
            var result = ticket != null ? _save.WriteConfirmed(ticket, text) : ReplaceForeign(text);
            Finish(
                result is { Status: not SaveWriteStatus.Blocked } written ? AcceptOrReject(written)
                    : Reject(_save.Existing == ExistingSave.Unreadable ? HeldMessage() : Texts.SaveChanged),
                after,
                failedBefore: true);
        }

        /// <summary>確かめた <see cref="_foreign"/> を置き換える。その間にまた変わっていたら書かずに null を返す。</summary>
        private SaveWriteResult? ReplaceForeign(string text) => ForeignIsUnchanged() ? _save.Write(text) : null;

        /// <summary>
        /// 確かめずに書いてみる。守る相手が残っていれば、書かずに null を返す。
        /// 始めたときの同意はここで使い切る。守る相手は書く前に必ず読み直し、もう無ければ・別の状態なら <see cref="SnapshotSave{T}"/> に任せる。
        /// </summary>
        private SaveWriteResult? WriteUnlessGuarded(string text)
        {
            var allowed = _mayReplace;
            _mayReplace = false;
            var held = GuardsForeign && !(ForeignIsUnchanged() && allowed) && GuardsForeign;
            return held ? null : _save.Write(text);
        }

        /// <summary>読み直して <see cref="_foreign"/> を今のファイルに合わせ、前と同じ中身が残っているかを返す。</summary>
        private bool ForeignIsUnchanged()
        {
            var before = _foreign;
            ReadAgain();
            NoteForeign();
            return _foreign != null && string.Equals(_foreign, before, StringComparison.Ordinal);
        }

        private string HeldMessage() => GuardsForeign ? Texts.HeldForExistingSave : Texts.Held(_save.Existing, _save.ExistingReason);

        /// <summary>手動の保存の後始末。項目の並びが変わりうるときは、続けて押した決定を次の項目に当てない。</summary>
        private void Finish(bool saved, AfterSave after, bool failedBefore)
        {
            if (!saved || failedBefore)
            {
                Guard();
            }

            if (saved && after == AfterSave.Title)
            {
                ToTitle();
                return;
            }

            RefreshMenu();
            if (saved && after == AfterSave.NewWorld)
            {
                RequestNewWorld();
            }
        }

        /// <summary>保存せずにタイトルへ。失う分があるときだけ確かめる。</summary>
        private void RequestLeave()
        {
            if (HasUnsaved)
            {
                var (ticks, edited, goals) = _kept.LostFrom(Run!);
                OpenConfirm(ConfirmKind.Leave, Texts.LeaveQuestion(ticks, edited, goals), "保存せずに戻る");
                return;
            }

            ToTitle();
        }

        /// <summary>今の世界の、1 回の書き込みの結果を 1 回だけ知らせる。</summary>
        private bool AcceptOrReject(SaveWriteResult result) =>
            result.Saved ? Accept(Run!) : Reject(Texts.SaveFailed(result.Reason));

        /// <summary>書けた。未保存でなくなるのは書いた世界だけで、初期化した後の世界は未保存のまま。</summary>
        private bool Accept(SandRun run)
        {
            KeepCurrent(run);
            Notice = Texts.Saved;
            _events.Add(FlowEvent.Saved);
            return true;
        }

        private bool Reject(string message)
        {
            RejectQuietly(message);
            Notice = message;
            _events.Add(FlowEvent.SaveFailed);
            return false;
        }

        /// <summary>保存できていない印だけを付ける。保存を試して失敗したわけではない（保留・結果待ち）ので、出来事にしない。</summary>
        private void RejectQuietly(string message)
        {
            SaveFailed = true;
            SaveMessage = message;
        }

        /// <summary>今の世界を、失っても困らない所として覚える（始めた・続けた時点か、最後に保存できた時点）。</summary>
        private void KeepCurrent() => KeepCurrent(Run!);

        /// <summary>保存できていない印を全て消す。覚えるのは、書いたのが今の世界のときだけ。</summary>
        private void KeepCurrent(SandRun written)
        {
            if (ReferenceEquals(written, Run))
            {
                _kept = KeptPoint.Of(written);
            }

            (_foreign, _mayReplace) = (null, false);
            SaveFailed = false;
            SaveMessage = string.Empty;
        }

        // ---- 確認 ----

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
        /// メニューでは連打が続く限り捨てる。遊ぶ画面では延ばさず、決まった間だけ、塗る・一時停止を捨てる。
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

        private void OnGoalAchieved()
        {
            _events.Add(FlowEvent.GoalAchieved);
            _achieved = Run;
            _goalWaitTicks = Math.Max(1, _settings.GoalDelayTicks);
        }

        /// <summary>
        /// 達成した世界の自動保存。入力・ブラシ・初期化・セルの更新・時計を全て終えた Tick の終わりに 1 回だけ行う。
        /// 更新の途中の盤面を書かず、保存領域の例外は呼び出し元へそのまま渡しても、その Tick の遊びは終わっている。
        /// 保存に失敗したら、理由を達成の案内で上書きしない。
        /// </summary>
        private void SaveAchievement()
        {
            if (_achieved is not { } achieved)
            {
                return;
            }

            _achieved = null;
            if (ReferenceEquals(achieved, Run))
            {
                if (SaveNow())
                {
                    Notice = Texts.GoalAchieved;
                }

                return;
            }

            // 同じ Tick に初期化した。案内は初期化のまま変えず、書けなかった理由は SaveMessage に残す。
            var notice = Notice;
            WriteUnasked(achieved);
            Notice = notice;
        }

        private void PaintAtPointer()
        {
            if (Run == null)
            {
                return;
            }

            _brushAppliedThisTick++;
            _pointerMovedSincePaint = false;
            var material = _activeButton == 1 ? Material.Air : Selected;
            var wasAll = Run.Goal.All;
            var changed = Run.Paint(_pointerX, _pointerY, BrushRadius, material);
            if (!wasAll && Run.Goal.All)
            {
                OnGoalAchieved();
            }
            _paintedThisTick += changed;
            if (changed > 0)
            {
                _events.Add(FlowEvent.Painted);
            }
        }

        private void SetScreen(FlowScreen screen, int cursor = 0)
        {
            Screen = screen;
            Cursor = cursor;
            BeginInputEpoch();
        }

        /// <summary>入力の境目。版を進めて古い押下を捨て、押しているキー・ボタンは押し直すまで効かせない。</summary>
        private void BeginInputEpoch()
        {
            _lateConfirmAt = double.MinValue;
            _choiceMovedAt = double.MinValue;
            _directionDropped = false;
            _uncertainAt = null;
            _lastDirection = double.MinValue;
            _screenVersion++;
            StopRepeat();
            ReleaseAllButtons();
        }

        /// <summary>手動の保存が済んだ後にすること。</summary>
        private enum AfterSave
        {
            Stay,
            Title,
            NewWorld,
        }

        /// <summary>保存する内容を、符号化せずに見分けるための印。既定値はどの世界とも一致しない。</summary>
        private readonly struct KeptPoint
        {
            private readonly SandRun? _run;
            private readonly long _tick;
            private readonly long _edited;
            private readonly GoalState _goal;

            private KeptPoint(SandRun run)
            {
                _run = run;
                _tick = run.World.Tick;
                _edited = run.World.EditedCells;
                _goal = run.Goal;
            }

            public static KeptPoint Of(SandRun run) => new(run);

            public bool Matches(SandRun run) =>
                ReferenceEquals(run, _run) && run.World.Tick == _tick && run.World.EditedCells == _edited &&
                run.Goal.WaterPooled == _goal.WaterPooled && run.Goal.WoodBurned == _goal.WoodBurned &&
                run.Goal.SandPiled == _goal.SandPiled;

            /// <summary>この印から後に増えた Tick・編集・達成した目標。別の世界（初期化の前・確かめられなかった保存）の印なら、始めから全て。</summary>
            public (long Ticks, long Edited, GoalState Goals) LostFrom(SandRun run)
            {
                var same = ReferenceEquals(run, _run);
                var kept = same ? _goal : default;
                var goal = run.Goal;
                return (
                    run.World.Tick - (same ? _tick : 0),
                    run.World.EditedCells - (same ? _edited : 0),
                    new GoalState(
                        goal.WaterPooled && !kept.WaterPooled,
                        goal.WoodBurned && !kept.WoodBurned,
                        goal.SandPiled && !kept.SandPiled));
            }
        }

        private enum InputKind
        {
            UncertainDirection,
            LateConfirm,
            Key,
            PointerButton,
            PointerMove,
            Wheel,
            MenuClick,
        }

        private struct Input
        {
            public double Time;
            public double PressedAt;
            public InputKind Kind;
            public FlowKey Key;
            public bool Down;
            public long Device;
            public int Source;
            public int X;
            public int Y;
            public int Button;
            public int Version;
            public long Seq;
        }
    }
}
