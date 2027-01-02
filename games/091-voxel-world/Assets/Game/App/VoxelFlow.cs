using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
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

        /// <summary>失う物を示して確かめる。何を確かめているかは <see cref="VoxelFlow.Confirming"/>。</summary>
        Confirm,
    }

    /// <summary>確認の画面で確かめていること。</summary>
    public enum ConfirmKind
    {
        None,

        /// <summary>新しい世界を始めると、後の自動保存で今のセーブを失う。</summary>
        NewWorld,

        /// <summary>手動の保存で、今の世界のものではないセーブを置き換える。</summary>
        Overwrite,

        /// <summary>保存できていない世界を捨ててタイトルへ戻る。</summary>
        Leave,
    }

    /// <summary>
    /// 操作。入力層は物理キー・ボタンごとに番号（<c>source</c>）を付けて送る。
    /// 遊ぶ画面では Left・Right・Up・Down が移動（Up は前）、Jump がジャンプ、
    /// Mine・Place が採掘・設置、Digit1〜6 がブロック選択、Respawn がスポーンへ戻る。
    /// メニューでは Up・Down・Left・Right が選択、Confirm・Jump が決定、Back が戻る。
    /// </summary>
    public enum FlowKey
    {
        Left,
        Right,
        Up,
        Down,
        Jump,
        Mine,
        Place,
        Digit1,
        Digit2,
        Digit3,
        Digit4,
        Digit5,
        Digit6,
        Respawn,
        Confirm,
        Back,
    }

    /// <summary>効果音と演出のための出来事。描画側が <see cref="VoxelFlow.TakeEvents"/> で取り出す。</summary>
    public enum FlowEvent
    {
        MenuMove,
        MenuConfirm,
        MenuBack,
        Mined,
        Placed,
        Refused,
        GoalAchieved,
        Landed,
        Respawned,
        Saved,
        SaveFailed,
        Loaded,
    }

    /// <summary>Flow が進行に当てた 1 Tick の記録（操縦役が送った操作の照合に使う）。</summary>
    public readonly struct TickRecord
    {
        public TickRecord(long tick, int round, VoxelInput input)
        {
            Tick = tick;
            Round = round;
            Input = input;
        }

        /// <summary>Flow の時計の Tick。</summary>
        public long Tick { get; }

        /// <summary>世界を始めるたびに増える番号。</summary>
        public int Round { get; }

        public VoxelInput Input { get; }
    }

    /// <summary>
    /// 画面遷移とユースケース。キー・ボタン・マウスの動きに発生時刻を付けて受け取り、
    /// 60 Hz の Tick に割り当てて当てる。世界の進行は遊ぶ画面でだけ進み、
    /// 一時停止・結果への待ち・フォーカス喪失の間は止まる。
    /// 保存に失敗したら、今の世界を捨てる遷移（タイトルへ・あたらしい世界）はしない。
    /// 既存のセーブの保護は <see cref="SnapshotSave{T}"/> に任せ、保存領域を直接読み書きしない。
    /// </summary>
    public sealed class VoxelFlow
    {
        public const int FrameTickLimit = 8;
        public const int PendingLimit = 256;
        public const int MaxKeySources = 32;

        /// <summary>確認の開閉・保存のやり直し・読み直しの直後に、決定を受け付けない Tick。</summary>
        public const int GuardTicks = 30;

        public const int RecordLimit = 60 * 60 * 30;
        public const int NoticeTicks = 150;

        private const int KeyCount = 16;
        private const double BoundarySlack = 1e-6;
        private const int NoClick = -1;

        private readonly List<Input> _queue = new();
        // 画面をまたいだキーは物理保持だけ残す。操作の開始・終了は有効な保持の合計で決める。
        private readonly HashSet<(int Key, int Source, long Device)> _held = new();
        private readonly HashSet<(int Key, int Source, long Device)> _active = new();
        private readonly int[] _activeCount = new int[KeyCount];
        private readonly bool[] _tapped = new bool[KeyCount];
        private readonly List<FlowKey> _repeatOrder = new();
        private readonly List<FlowEvent> _events = new();
        private readonly List<TickRecord> _records = new();
        private readonly VoxelConfig _config;
        private readonly SnapshotSave<VoxelRun> _save;
        private double _origin;
        private int _repeatCountdown;
        private bool _repeatFresh;
        /// <summary>目標を達成してから結果へ移るまでの残り Tick（待っていなければ -1）。遊ぶ画面の間だけ減る。</summary>
        private int _goalTimer = -1;
        private int _tickVersion;
        private int _pendingYaw;
        private int _pendingPitch;
        private int _pendingSelect;
        private bool _pauseRequested;
        private int _nextSeed;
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

        /// <summary>この Tick に目標を達成したので、Tick の終わりに自動保存する。</summary>
        private bool _autosaveDue;

        /// <summary>
        /// 失っても困らない所の Tick。進行はすべて Step が変え、Step は必ず Tick を進めるので、同じ世界で Tick が同じなら保存する内容も同じ。
        /// </summary>
        private long _keptTick;
        private int _keptMined;
        private int _keptPlaced;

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

        /// <summary>読めていて、<see cref="SnapshotSave{T}"/> が確かめずに上書きする状態。ほかの状態は、無いときを除いて向こうが守る。</summary>
        private bool ReadsAsOwn => _save.Existing == ExistingSave.Valid && !_save.Found;

        /// <summary>
        /// 作品側の守りが要る。読み直しが例外で終わると <see cref="SnapshotSave{T}"/> は「読めない」になって自分で守るので、
        /// そのときは <see cref="_foreign"/> が残っていても任せる（今のファイルを読み直して、その状態で確かめる）。
        /// </summary>
        private bool GuardsForeign => _foreign != null && ReadsAsOwn;

        public VoxelFlow(VoxelConfig config, FlowSettings settings, ISaveStore saveStore, int firstSeed)
        {
            _config = (config ?? throw new ArgumentNullException(nameof(config))).Copy();
            _config.Validate();
            Settings = (settings ?? throw new ArgumentNullException(nameof(settings))).Copy().Validated();
            _nextSeed = firstSeed;
            Records = _records.AsReadOnly();
            _save = new SnapshotSave<VoxelRun>(saveStore ?? throw new ArgumentNullException(nameof(saveStore)), Decode);
            AnnounceSave();
        }

        public FlowSettings Settings { get; }

        public VoxelConfig Config => _config.Copy();

        public FlowScreen Screen { get; private set; }

        /// <summary>画面が変わるたびに増える。</summary>
        public int ScreenVersion { get; private set; }

        /// <summary>タイトル・一時停止・結果の画面のカーソル。</summary>
        public int Cursor { get; private set; }

        public VoxelRun? Run { get; private set; }

        /// <summary>世界を始めるたびに増える番号。</summary>
        public int Round { get; private set; }

        /// <summary>Flow の時計（メニューの繰り返し・結果への待ち・案内の期限）。</summary>
        public long Tick { get; private set; }

        /// <summary>この世界の Tick の記録（世界を始めるたびに空にする。上限を超えたら記録しない）。</summary>
        public ReadOnlyCollection<TickRecord> Records { get; }

        /// <summary>目標を達成して結果の画面へ移るのを待っているか。</summary>
        public bool ResultPending => _goalTimer > 0;

        /// <summary>復号まで通ったセーブがある（「つづきから」を出せる）。</summary>
        public bool HasSave => _save.Existing == ExistingSave.Valid;

        /// <summary>既存のセーブについて、最後に読んで分かったこと。</summary>
        public ExistingSave Existing => _save.Existing;

        /// <summary>無い・読めないと見ていたのに、後から読めたセーブがある。続けるか、置き換えを確かめて書けるまで守る。</summary>
        public bool FoundSave => _save.Found;

        /// <summary>今の世界を保存できていない（失敗したか、既存のセーブを守るために保留している）。保存できるまで残る。</summary>
        public bool SaveFailed { get; private set; }

        /// <summary>保存・読み込みについての知らせ。期限がなく、ゲームの案内（<see cref="Notice"/>）では消えない。</summary>
        public string SaveMessage { get; private set; } = string.Empty;

        /// <summary>今タイトルへ戻ると失う、保存の対象の変化があるか。</summary>
        public bool HasUnsaved => Run != null && Run.Tick != _keptTick;

        public ConfirmKind Confirming { get; private set; }

        /// <summary>確認の画面の本文。</summary>
        public string ConfirmMessage { get; private set; } = string.Empty;

        /// <summary>画面に出す案内（保存の結果・断った理由など）。期限を過ぎると消える。</summary>
        public string Notice { get; private set; } = string.Empty;

        private long _noticeUntil;

        public bool NoticeShown => Notice.Length > 0 && Tick < _noticeUntil;

        public int TitleItems => Texts.TitleItems(_save.Existing).Count;

        /// <summary>今の画面の項目（遊ぶ画面では空）。</summary>
        public IReadOnlyList<string> Items => Screen switch
        {
            FlowScreen.Title => Texts.TitleItems(_save.Existing),
            FlowScreen.HowTo => Texts.HowToItems,
            FlowScreen.Paused => Texts.PauseItems(SaveFailed),
            FlowScreen.Result => Texts.ResultItems(SaveFailed),
            FlowScreen.Confirm => Texts.ConfirmItems(_confirmYes),
            _ => Array.Empty<string>(),
        };

        /// <summary>時計を <paramref name="now"/> から始める。溜まった入力と押している状態は捨てる。</summary>
        public void Start(double now)
        {
            _origin = now;
            Tick = 0;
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

        /// <summary>
        /// 物理キー <paramref name="source"/> の押下・解放。時刻の順でなくてもよい（当てるときに並べる）。
        /// 押下は受け取った時点の画面の版を持ち、当てる時に画面が変わっていたら効かせない。
        /// </summary>
        public void Key(double time, FlowKey key, bool down, int source = 0) =>
            Key(time, key, down, source, 0);

        /// <summary>端末の接続ごとに異なる番号を使う。割当番号の範囲は端末ごとに共通。</summary>
        public void Key(double time, FlowKey key, bool down, int source, long device)
        {
            if (!double.IsFinite(time) || source < 0 || source >= MaxKeySources) { return; }
            if (key < FlowKey.Left || key > FlowKey.Back) { return; }
            if (down && _queue.Count >= PendingLimit) { return; }
            Insert(new Input(time, key, down, NoClick, 0, 0, ScreenVersion, source, device: device));
        }

        /// <summary>マウスの動き（ピクセル）。遊ぶ画面の Tick にまとめて当てる。</summary>
        public void Look(double time, int deltaX, int deltaY)
        {
            if (!double.IsFinite(time) || _queue.Count >= PendingLimit) { return; }
            Insert(new Input(time, FlowKey.Confirm, false, NoClick, deltaX, deltaY, ScreenVersion, 0));
        }

        /// <summary>ホイール（正で次のブロック、負で前のブロック）。</summary>
        public void Wheel(double time, int delta)
        {
            if (!double.IsFinite(time) || delta == 0 || _queue.Count >= PendingLimit) { return; }
            Insert(new Input(time, FlowKey.Confirm, false, NoClick, 0, delta > 0 ? 1 : -1, ScreenVersion, 1));
        }

        /// <summary>画面の項目のクリック。押した時に描かれていた画面の版を渡す。当てる時に画面が変わっていたら捨てる。</summary>
        public void Click(double time, int screenVersion, int item) =>
            Click(time, screenVersion, item, time);

        /// <summary>同じ時計の押下秒で受付資格を、成立秒で処理順と適用 Tick を決める。</summary>
        public void Click(double completedAt, int screenVersion, int item, double pressedAt)
        {
            if (!double.IsFinite(completedAt) || !double.IsFinite(pressedAt) || pressedAt > completedAt) { return; }
            if (item < 0 || _queue.Count >= PendingLimit) { return; }
            Insert(new Input(completedAt, FlowKey.Confirm, false, item, 0, 0, screenVersion, 0, pressedAt));
        }

        /// <summary>まだ当てていないクリックを捨てる（フォーカスを取り戻すためのクリック）。</summary>
        public void DropPendingClicks() => _queue.RemoveAll(input => input.IsClick);

        /// <summary>入力の購読終了。画面や時計を変えずに保留中の操作と保持を破棄する。</summary>
        public void ResetInput()
        {
            // 同じ確認が残る間は、捨てる入力に含まれる選択の不確かさだけを引き継ぐ。
            // 描き直すのは次に進める時なので、それまでの操作は全て「描く前」になる。
            _frameEnd = double.PositiveInfinity;
            foreach (var input in _queue)
            {
                if (input.IsUncertain) { MarkUncertain(input); }
            }

            _queue.Clear();
            ClearHeld();
        }

        /// <summary>フォーカスを失った：まだ当てていない入力と押している状態を捨て、遊んでいたら一時停止にする。</summary>
        public void FocusLost()
        {
            ResetInput();
            if (Screen == FlowScreen.Confirm)
            {
                // 未適用の取消・方向が失われるので、選択を「やめる」へ戻し、承認には選び直しを求める。
                // 飛ばした方向の曖昧さと描画の期限（_uncertainAt・_unseenUntil）は残す。
                Cursor = 0;
            }

            if (Screen == FlowScreen.Play && Run != null)
            {
                Enter(FlowScreen.Paused, 0);
            }
        }

        /// <summary><paramref name="now"/> までの Tick を進める。1 フレームの Tick は上限まで、超えた区間の押下は捨てて押している状態だけを追う。</summary>
        public void Advance(double now)
        {
            if (!double.IsFinite(now)) { return; }
            SetRedraw(now);
            _frameEnd = now;
            var due = Math.Floor(((now - _origin) * FlowSettings.TickRate) - Tick + BoundarySlack);
            if (due > FrameTickLimit)
            {
                _origin += (due - FrameTickLimit) / FlowSettings.TickRate;
                Consume(_origin + (Tick / (double)FlowSettings.TickRate), skipping: true);
                due = FrameTickLimit;
            }

            for (var i = 0; i < due; i++)
            {
                Consume(_origin + ((Tick + 1) / (double)FlowSettings.TickRate), skipping: false);
                StepTick();
            }
        }

        /// <summary>撮影・テスト用：入力を当てて 1 Tick だけ進める（実時間を使わない）。</summary>
        public void StepOneTick()
        {
            SetRedraw(TimeOf(Tick));
            Consume(_origin + ((Tick + 1) / (double)FlowSettings.TickRate), skipping: false);
            StepTick();
        }

        /// <summary>確認で実際の押下と区別できない方向通知を受けた。古い保持から選択を動かさない。</summary>
        public void UncertainDirection(double time)
        {
            if (double.IsFinite(time) && Screen == FlowScreen.Confirm && time >= _confirmationBoundary)
            {
                Insert(new Input(time, default, false, NoClick, 0, 0, ScreenVersion, 0, uncertain: true));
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
                Insert(new Input(time, FlowKey.Confirm, false, NoClick, 0, 0, ScreenVersion, 0, late: true));
            }
        }

        // 決定を挟む複数の通知を登録時にまとめない。省略区間でも選択の不確かさは残す。
        private void MarkUncertain(Input input)
        {
            if (input.ScreenVersion != ScreenVersion) { return; }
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
            _repeatOrder.Clear();
        }

        /// <summary>遅れて届いた決定。押した時に「やめる」だったと分かるときだけ取消にし、分からなければ確認を残す。</summary>
        private void ApplyLateConfirm(Input input)
        {
            if (input.ScreenVersion != ScreenVersion || input.Time < _answerSince || Suppressed(decision: true)) { return; }
            if (_uncertainAt.HasValue || input.Time <= _choiceMovedAt || input.Time <= _unseenUntil)
            {
                DoubtChoice(input);
            }
            else if (Cursor == 0)
            {
                Act(FlowKey.Confirm);
            }
            else
            {
                _lateConfirmAt = Math.Max(input.Time, _lateConfirmAt);
            }
        }

        private void ChoiceMoved(int before, double time)
        {
            if (Screen == FlowScreen.Confirm && Cursor != before) { _choiceMovedAt = Math.Max(time, _choiceMovedAt); }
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
            if (Repeats(input.Key))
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
            if (!IsConfirm(input.Key)) { return false; }
            if (input.Time <= _unseenUntil) { return true; }
            if (Cursor == 0 ? !_directionDropped : !_uncertainAt.HasValue && input.Time >= _choiceMovedAt) { return false; }
            _directionDropped = false;
            RefuseEarlierClicks(input);
            // 戻した結果が描かれる前に押した方向では、選び直したことにしない。
            _uncertainAt = _unseenUntil;
            if (Cursor != 0) { MoveCursor(-1); }
            return true;
        }

        /// <summary>Tick の時刻（入力を Tick に合わせて送るテスト・撮影用）。</summary>
        public double TimeOf(long tick) => _origin + (tick / (double)FlowSettings.TickRate);

        /// <summary>時刻 <paramref name="time"/> の入力が当たる Tick。もう過ぎた時刻の入力は、次に進める Tick に当たる。</summary>
        public long TickAt(double time)
        {
            var tick = (long)Math.Ceiling(((time - _origin) * FlowSettings.TickRate) - BoundarySlack) - 1;
            return Math.Max(tick, Tick);
        }

        public IReadOnlyList<FlowEvent> TakeEvents()
        {
            var copy = _events.ToArray();
            _events.Clear();
            return copy;
        }

        /// <summary>
        /// 自動の保存。確かめずに書けるときだけ書き、書けなければ世界を持ったまま知らせる（確認の画面は開かない）。
        /// 確認の画面では、答えを待っている相手と世界を変えないように、読み書きも知らせもせず false を返す。
        /// </summary>
        public bool SaveNow()
        {
            if (Run == null || Screen == FlowScreen.Confirm || !TryEncode(out var text)) { return false; }
            var failed = SaveFailed;
            RejectQuietly(Texts.SaveUnfinished);
            bool saved;
            if (WriteUnlessGuarded(text) is { Status: not SaveWriteStatus.Blocked } result)
            {
                saved = Accept(result);
            }
            else
            {
                saved = Reject(HeldMessage());
            }

            if (Screen != FlowScreen.Play && failed != SaveFailed) { RefreshMenu(); }
            return saved;
        }

        private bool Decode(string content, out VoxelRun value, out string reason)
        {
            var ok = SaveCodec.TryDecode(content, _config, out var run, out reason);
            value = run!;
            return ok;
        }

        private void ShowNotice(string text)
        {
            Notice = text;
            _noticeUntil = Tick + NoticeTicks;
        }

        private void Insert(Input input)
        {
            var index = _queue.Count;
            while (index > 0 && input.Time < _queue[index - 1].Time) { index--; }
            _queue.Insert(index, input);
        }

        private void Consume(double until, bool skipping)
        {
            _tickVersion = ScreenVersion;
            while (_queue.Count > 0 && _queue[0].Time <= until)
            {
                // 当てる前に取り除く。保存領域の例外で抜けても、同じ入力を次のフレームでもう一度当てない。
                var input = _queue[0];
                // 解禁時刻ちょうどの決定は解禁後に処理する。同時刻の後続も順序を保つ。
                if (!skipping && _guardTicks == 1 && input.Time == until &&
                    input.ScreenVersion == ScreenVersion && (input.IsClick || input.IsLate || (input.Down && IsDecision(input.Key))))
                {
                    break;
                }

                _queue.RemoveAt(0);
                if (input.IsUncertain) { MarkUncertain(input); continue; }
                if (input.IsLate) { ApplyLateConfirm(input); continue; }
                if (input.Down || input.IsClick || input.IsLook || input.IsWheel)
                {
                    if (input.PressedAt < _confirmationBoundary) { continue; }
                    if (Screen == FlowScreen.Confirm && input.ScreenVersion != ScreenVersion) { continue; }
                    if (Screen == FlowScreen.Confirm && skipping) { SkipAnswer(input, until); continue; }
                    if (Screen == FlowScreen.Confirm && input.ClickItem > 0 && input.PressedAt <= _unseenUntil) { continue; }
                    if (input.PressedAt < _answerSince && (input.IsClick || (input.Down && IsDecision(input.Key)))) { continue; }
                }

                if (input.IsClick)
                {
                    if (!skipping && input.ScreenVersion == ScreenVersion && !Suppressed(decision: true)) { Clicked(input.ClickItem); }
                    continue;
                }

                if (input.IsLook)
                {
                    if (!skipping && Screen == FlowScreen.Play && input.ScreenVersion == ScreenVersion)
                    {
                        _pendingYaw += input.DeltaX * Settings.MouseSensitivity;
                        // マウスを上へ動かす（DeltaY が正）と上を向く。InvertY で逆にする。
                        _pendingPitch += (Settings.InvertY ? -input.DeltaY : input.DeltaY) * Settings.MouseSensitivity;
                    }

                    continue;
                }

                if (input.IsWheel)
                {
                    if (!skipping && Screen == FlowScreen.Play && input.ScreenVersion == ScreenVersion && Run != null)
                    {
                        // 同じ Tick に何回回しても全て数える（保留した選択があればそれを基準にする）。
                        var current = _pendingSelect != 0 ? _pendingSelect : (int)Run.Selected;
                        _pendingSelect = ((current - 1 + input.DeltaY + BlockTiles.KindCount) % BlockTiles.KindCount) + 1;
                    }

                    continue;
                }

                var k = (int)input.Key;
                var physical = (k, input.Source, input.Device);
                if (!input.Down)
                {
                    _held.Remove(physical);
                    if (_active.Remove(physical) && --_activeCount[k] == 0) { Released(input.Key); }
                    continue;
                }

                if (!_held.Add(physical)) { continue; }
                if (skipping || input.ScreenVersion != ScreenVersion || Suppressed(IsDecision(input.Key))) { continue; }

                if (NeedsReselection(input)) { continue; }
                _active.Add(physical);
                if (++_activeCount[k] == 1)
                {
                    var cursor = Cursor;
                    Pressed(input.Key);
                    ChoiceMoved(cursor, input.Time);
                }
            }
        }

        /// <summary>
        /// 飛ばした区間で受けた確認への答え。取消だけをふだんと同じ経路で成立させ、承認は当てない。
        /// 方向は当てずに選択を曖昧とし、画面を見ずに続けた方向でも解けないよう、区間の後も <see cref="GuardTicks"/> の間は残す。
        /// </summary>
        private void SkipAnswer(Input input, double until)
        {
            var physical = ((int)input.Key, input.Source, input.Device);
            if (!input.IsClick && (!input.Down || _held.Contains(physical))) { return; }
            if (!input.IsClick && Repeats(input.Key))
            {
                if (input.Time <= _lateConfirmAt) { DoubtChoice(input); }
                _uncertainAt = until + (GuardTicks / (double)FlowSettings.TickRate);
                return;
            }

            // 受付待ちの間の決定は、飛ばした区間でも取消にせず、ふだんと同じく待ちを延ばす。
            if (!input.IsClick && !IsDecision(input.Key)) { return; }
            if (input.PressedAt < _answerSince || Suppressed(decision: true)) { return; }
            if (input.IsClick)
            {
                if (input.ClickItem == 0) { Clicked(input.ClickItem); }
                return;
            }

            if (IsConfirm(input.Key) && _uncertainAt.HasValue)
            {
                // 何を選んだ決定か分からないので、確認を残す。
                RefuseEarlierClicks(input);
                return;
            }

            if (IsConfirm(input.Key) && Cursor != 0 && input.Time < _choiceMovedAt)
            {
                DoubtChoice(input);
                return;
            }

            if (input.Key != FlowKey.Back && !(IsConfirm(input.Key) && Cursor == 0)) { return; }
            _held.Add(physical);
            Act(input.Key);
        }

        private bool Active(FlowKey key) => _activeCount[(int)key] != 0;

        private static bool Repeats(FlowKey key) =>
            key == FlowKey.Left || key == FlowKey.Right || key == FlowKey.Up || key == FlowKey.Down;

        private void Clicked(int item)
        {
            if (item >= Items.Count) { return; }
            if (Screen != FlowScreen.HowTo) { Cursor = item; }
            Act(FlowKey.Confirm);
        }

        private void Pressed(FlowKey key)
        {
            if (Screen == FlowScreen.Play)
            {
                _tapped[(int)key] = true;
                if (key == FlowKey.Back) { _pauseRequested = true; }
                return;
            }

            if (Repeats(key))
            {
                _repeatOrder.Remove(key);
                _repeatOrder.Add(key);
                _repeatCountdown = Settings.RepeatDelayTicks;
                _repeatFresh = true;
            }

            Act(key);
        }

        private void Released(FlowKey key)
        {
            var i = _repeatOrder.IndexOf(key);
            if (i < 0) { return; }
            var wasActive = i == _repeatOrder.Count - 1;
            _repeatOrder.RemoveAt(i);
            if (wasActive)
            {
                _repeatCountdown = Settings.RepeatDelayTicks;
                _repeatFresh = true;
            }
        }

        private void ClearHeld()
        {
            _held.Clear();
            InvalidateHeld();
        }

        private void InvalidateHeld()
        {
            _active.Clear();
            Array.Clear(_activeCount, 0, KeyCount);
            ClearTaps();
            _repeatOrder.Clear();
        }

        private void ClearTaps()
        {
            Array.Clear(_tapped, 0, _tapped.Length);
            _pendingYaw = 0;
            _pendingPitch = 0;
            _pendingSelect = 0;
            _pauseRequested = false;
        }

        private void StepTick()
        {
            if (Screen == FlowScreen.Play && ScreenVersion == _tickVersion)
            {
                if (_pauseRequested)
                {
                    _events.Add(FlowEvent.MenuBack);
                    Enter(FlowScreen.Paused, 0);
                }
                else
                {
                    StepRun();
                }
            }

            // 結果への待ちは遊ぶ画面の間だけ数える。一時停止・フォーカス喪失の間は止まり、戻ってから残りを数える
            // （画面が Play 以外のときに満了させると、達成の判定はもう起きないので結果へ移れなくなる）。
            if (Screen == FlowScreen.Play && _goalTimer > 0 && --_goalTimer == 0)
            {
                _goalTimer = -1;
                Enter(FlowScreen.Result, 0);
            }

            ClearTaps();
            StepRepeat();
            // 連打による延長と省略 Tick を反映した実際の解禁時刻。
            if (_guardTicks == 1) { _answerSince = TimeOf(Tick + 1); }
            if (_guardTicks > 0) { _guardTicks--; }
            Tick++;
            if (_autosaveDue)
            {
                // Tick の処理を全て終えてから保存する。保存領域の例外で抜けても、世界・時計・結果への待ちが半端にならない。
                // 保存に失敗したら、その理由の案内を残す（達成の案内で上書きしない）。
                _autosaveDue = false;
                if (SaveNow()) { ShowNotice(Texts.GoalAchieved); }
            }
        }

        private void StepRepeat()
        {
            if (_repeatOrder.Count == 0 || Screen == FlowScreen.Play) { return; }
            if (_repeatFresh)
            {
                _repeatFresh = false;
                return;
            }

            if (--_repeatCountdown > 0) { return; }
            _repeatCountdown = Settings.RepeatIntervalTicks;
            var key = _repeatOrder[_repeatOrder.Count - 1];
            if (!Active(key)) { return; }
            var cursor = Cursor;
            Act(key);
            ChoiceMoved(cursor, TimeOf(Tick + 1));
        }

        private void StepRun()
        {
            var run = Run!;
            var strafe = (Held(FlowKey.Right) ? 1 : 0) - (Held(FlowKey.Left) ? 1 : 0);
            var forward = (Held(FlowKey.Up) ? 1 : 0) - (Held(FlowKey.Down) ? 1 : 0);
            var select = _pendingSelect;
            for (var digit = 1; digit <= BlockTiles.KindCount; digit++)
            {
                if (_tapped[(int)FlowKey.Digit1 + digit - 1]) { select = digit; }
            }

            var input = new VoxelInput(
                strafe, forward,
                Held(FlowKey.Jump), _tapped[(int)FlowKey.Jump],
                Held(FlowKey.Mine), _tapped[(int)FlowKey.Mine],
                Held(FlowKey.Place), _tapped[(int)FlowKey.Place],
                select, _pendingYaw, _pendingPitch,
                _tapped[(int)FlowKey.Respawn]);
            if (_records.Count < RecordLimit)
            {
                _records.Add(new TickRecord(Tick, Round, input));
            }

            var goalBefore = run.GoalTick;
            run.Step(input);
            foreach (var runEvent in run.Events)
            {
                switch (runEvent.Kind)
                {
                    case RunEventKind.Mined:
                        _events.Add(FlowEvent.Mined);
                        break;
                    case RunEventKind.Placed:
                        _events.Add(FlowEvent.Placed);
                        break;
                    case RunEventKind.Refused:
                        _events.Add(FlowEvent.Refused);
                        ShowNotice(Texts.Refusal(runEvent.Refusal));
                        break;
                    case RunEventKind.GoalAchieved:
                        _events.Add(FlowEvent.GoalAchieved);
                        break;
                    case RunEventKind.Respawned:
                        _events.Add(FlowEvent.Respawned);
                        break;
                    case RunEventKind.Landed:
                        _events.Add(FlowEvent.Landed);
                        break;
                }
            }

            if (goalBefore < 0 && run.GoalTick >= 0)
            {
                // 達成した世界は自動で保存し（この Tick の終わり）、少し待って結果へ。
                _autosaveDue = true;
                if (Settings.GoalDelayTicks == 0)
                {
                    Enter(FlowScreen.Result, 0);
                }
                else
                {
                    _goalTimer = Settings.GoalDelayTicks;
                }
            }
        }

        private bool Held(FlowKey key) => Active(key) || _tapped[(int)key];

        private void Act(FlowKey key)
        {
            switch (Screen)
            {
                case FlowScreen.Title:
                    Menu(key, TitleChoice, null);
                    break;
                case FlowScreen.HowTo:
                    if (IsConfirm(key) || key == FlowKey.Back)
                    {
                        _events.Add(FlowEvent.MenuBack);
                        Enter(FlowScreen.Title, TitleItems - 1);
                    }

                    break;
                case FlowScreen.Paused:
                    Menu(key, PauseChoice, () => Enter(FlowScreen.Play, 0));
                    break;
                case FlowScreen.Result:
                    Menu(key, ResultChoice, null);
                    break;
                case FlowScreen.Confirm:
                    Menu(key, ConfirmChoice, CancelConfirm);
                    break;
            }
        }

        private static bool IsConfirm(FlowKey key) => key == FlowKey.Confirm || key == FlowKey.Jump;

        private void Menu(FlowKey key, Action<int> choose, Action? back)
        {
            if (key == FlowKey.Up || key == FlowKey.Left)
            {
                MoveCursor(-1);
            }
            else if (key == FlowKey.Down || key == FlowKey.Right)
            {
                MoveCursor(1);
            }
            else if (IsConfirm(key))
            {
                _events.Add(FlowEvent.MenuConfirm);
                choose(Cursor);
            }
            else if (key == FlowKey.Back && back != null)
            {
                _events.Add(FlowEvent.MenuBack);
                back();
            }
        }

        private void MoveCursor(int delta)
        {
            var next = Math.Max(0, Math.Min(Items.Count - 1, Cursor + delta));
            if (next == Cursor) { return; }
            Cursor = next;
            _events.Add(FlowEvent.MenuMove);
        }

        private void TitleChoice(int choice)
        {
            var item = Items[choice];
            if (item == Texts.Continue)
            {
                LoadSave();
            }
            else if (item == Texts.Reread)
            {
                Reread();
            }
            else if (item == Texts.NewWorld)
            {
                RequestNewWorld();
            }
            else
            {
                Enter(FlowScreen.HowTo, 0);
            }
        }

        private void PauseChoice(int choice)
        {
            switch (choice)
            {
                case 0:
                    Enter(FlowScreen.Play, 0);
                    break;
                case 1:
                    RequestSave(AfterSave.Stay);
                    break;
                case 2:
                    RequestSave(AfterSave.Title);
                    break;
                default:
                    RequestLeave();
                    break;
            }
        }

        private void ResultChoice(int choice)
        {
            switch (choice)
            {
                case 0:
                    Enter(FlowScreen.Play, 0);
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
        }

        private void ConfirmChoice(int choice)
        {
            if (choice == 0)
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
                    ShowNotice(Texts.LeftWithoutSaving);
                    break;
            }
        }

        // ---- 世界の始まりと終わり ----

        /// <summary>
        /// 新しい世界を始める。始めた後の自動保存で失うセーブ（読めて、確かめずに書けるもの）があるときだけ、始める前に確かめる。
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
            if (Run != null) { RejectQuietly(stopped); }
            Guard();
            RefreshMenu();
            ShowNotice(stopped);
        }

        /// <summary>
        /// 読み直して、<paramref name="expected"/> がそのまま残っているかを返す。今の世界があるとき、<paramref name="expected"/> はそれを保存した中身。
        /// 確かめられるまでは保存済みと見なさない（例外で抜けたら未保存のまま残る）。別の正常なセーブだったら守る。
        /// </summary>
        private bool RereadExpecting(string? expected)
        {
            if (Run != null)
            {
                (_keptTick, _keptMined, _keptPlaced) = (0, 0, 0);
                RejectQuietly(Texts.ReadUnfinished);
            }

            ReadAgain();
            var same = ReadsAsOwn && string.Equals(_save.Content, expected, StringComparison.Ordinal);
            if (Run == null) { return same; }
            if (same) { KeepCurrent(); }
            else { NoteForeign(); }
            return same;
        }

        /// <summary>最後まで読み直した結果から、作品側で守る相手を決め直す。</summary>
        private void NoteForeign() => _foreign = ReadsAsOwn ? _save.Content : null;

        private void BeginNewWorld()
        {
            var run = new VoxelRun(_config, _nextSeed);
            _nextSeed++;
            Begin(run);
            if (_save.IsProtected) { RejectQuietly(HeldMessage()); }
        }

        /// <summary>今あるセーブを読み直して続きから始める。読めなければ理由を出してタイトルに留まる。</summary>
        private void LoadSave()
        {
            // 見つけたセーブは TryTake が読み直す。読めないのに TryTake を呼ぶと、中でもう一度読んで、知らせずに始めうる。
            if ((!_save.Found && ReadAgain() != ExistingSave.Valid) || !_save.TryTake(out var run))
            {
                AnnounceSave();
                Guard();
                RefreshMenu();
                ShowNotice(_save.Existing == ExistingSave.Missing ? Texts.NoSave : Texts.StillUnreadable);
                return;
            }

            _events.Add(FlowEvent.Loaded);
            Begin(run);
        }

        private void Begin(VoxelRun run)
        {
            Run = run;
            Round++;
            _records.Clear();
            _goalTimer = -1;
            _autosaveDue = false;
            run.MarkAllChunksDirty();
            KeepCurrent();
            Enter(FlowScreen.Play, 0);
        }

        /// <summary>タイトルへ。今の世界は、保存したか、捨てると確かめたもの。画面を替えてから保存領域を読む。</summary>
        private void ToTitle()
        {
            Run = null;
            _goalTimer = -1;
            _autosaveDue = false;
            SaveFailed = false;
            Enter(FlowScreen.Title, 0);
            ReadAgain();
        }

        /// <summary>既存のセーブを読み直す。タイトルでは、分かったことを知らせる（例外で抜けたら、確かめられなかったことが残る）。</summary>
        private ExistingSave ReadAgain()
        {
            if (Run == null) { SaveMessage = Texts.ReadUnfinished; }
            _save.Reload();
            if (Run == null) { AnnounceSave(); }
            return _save.Existing;
        }

        /// <summary>タイトルで、読めない理由か、読めるようになったことを知らせる。</summary>
        private void AnnounceSave() =>
            SaveMessage = _save.Found ? Texts.FoundOnTitle(_save.Stored!)
                : _save.IsProtected ? Texts.CannotRead(_save.Existing, _save.ExistingReason)
                : string.Empty;

        private void Reread()
        {
            ReadAgain();
            Guard();
            RefreshMenu();
            if (!HasSave) { ShowNotice(Texts.StillUnreadable); }
        }

        // ---- 今の世界の保存 ----

        /// <summary>
        /// 手動の保存。まず確かめずに書けるか試し、壊れた・消えた・別のセーブが相手なら、置き換えてよいか確かめる。
        /// 読めないだけのセーブには、確かめても書かない（後で読めるかもしれない）。
        /// </summary>
        private void RequestSave(AfterSave after)
        {
            if (!TryEncode(out var text)) { return; }
            var failed = SaveFailed;
            RejectQuietly(Texts.SaveUnfinished);
            if (WriteUnlessGuarded(text) is { Status: not SaveWriteStatus.Blocked } result)
            {
                Finish(Accept(result), after, failed);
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
            if (!TryEncode(out var text))
            {
                _save.CancelOverwrite();
                return;
            }

            RejectQuietly(Texts.SaveUnfinished);
            var result = ticket != null ? _save.WriteConfirmed(ticket, text) : ReplaceForeign(text);
            Finish(
                result is { Status: not SaveWriteStatus.Blocked } written ? Accept(written)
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
            if (!saved || failedBefore) { Guard(); }
            if (saved && after == AfterSave.Title)
            {
                ToTitle();
                return;
            }

            RefreshMenu();
            if (saved && after == AfterSave.NewWorld) { RequestNewWorld(); }
        }

        /// <summary>保存せずにタイトルへ。失う分があるときだけ確かめる。</summary>
        private void RequestLeave()
        {
            if (HasUnsaved)
            {
                OpenConfirm(
                    ConfirmKind.Leave,
                    Texts.LeaveQuestion(Run!.Tick - _keptTick, Run.MinedCount - _keptMined, Run.PlacedCount - _keptPlaced),
                    "保存せずに戻る");
                return;
            }

            ToTitle();
        }

        private bool TryEncode(out string text)
        {
            try
            {
                text = SaveCodec.Encode(Run!, _config);
                return true;
            }
            catch (InvalidOperationException error)
            {
                // 編集が多すぎて書けない世界。遊びは続けられ、編集を減らせば保存できる。
                // 書けなかった保存なので、始めたときの同意も使い切る。
                text = string.Empty;
                _mayReplace = false;
                Reject(error.Message);
                if (Screen != FlowScreen.Play)
                {
                    Guard();
                    RefreshMenu();
                }

                return false;
            }
        }

        /// <summary>1 回の書き込みの結果を 1 回だけ知らせる。書けたときだけ、未保存でなくなる。</summary>
        private bool Accept(SaveWriteResult result)
        {
            if (!result.Saved) { return Reject(Texts.SaveFailed(result.Reason)); }
            KeepCurrent();
            ShowNotice(Texts.Saved);
            _events.Add(FlowEvent.Saved);
            return true;
        }

        private bool Reject(string message)
        {
            RejectQuietly(message);
            ShowNotice(message);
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
        private void KeepCurrent()
        {
            _keptTick = Run!.Tick;
            _keptMined = Run.MinedCount;
            _keptPlaced = Run.PlacedCount;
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
            _confirmationBoundary = TimeOf(Tick + 1);
            Confirming = kind;
            ConfirmMessage = message;
            Guard();
            Enter(FlowScreen.Confirm, 0);
        }

        /// <summary>確認を閉じ、開いた画面の選んでいた行へ戻す。</summary>
        private void CloseConfirm()
        {
            // 確認中の操作が遅れて元の画面やプレイに届く場合も除外する。
            _confirmationBoundary = TimeOf(Tick + 1);
            Confirming = ConfirmKind.None;
            ConfirmMessage = string.Empty;
            _ticket = null;
            _target = null;
            Guard();
            Enter(_confirmFrom, _confirmRow);
        }

        private void CancelConfirm()
        {
            _save.CancelOverwrite();
            CloseConfirm();
        }

        /// <summary>しばらく決定を受け付けない。押す間が空くまで続く（<see cref="Suppressed"/>）。</summary>
        private void Guard() => _guardTicks = GuardTicks;

        /// <summary>
        /// 確認の開閉・保存のやり直し・読み直しの直後の決定は、前の画面に向けた連打とみなして捨てる。
        /// メニューでは連打が続く限り捨てる。遊ぶ画面では延ばさず、掘る・置く・跳ぶ・一時停止だけを捨てる。
        /// </summary>
        private bool Suppressed(bool decision)
        {
            if (_guardTicks <= 0 || !decision) { return false; }
            if (Screen != FlowScreen.Play) { Guard(); }
            return true;
        }

        private static bool IsDecision(FlowKey key) =>
            key is FlowKey.Confirm or FlowKey.Jump or FlowKey.Back or FlowKey.Mine or FlowKey.Place;

        /// <summary>同じ画面の項目が変わった：前の並びを見て押した入力を捨て、選んでいる行を今の項目の中に収める。</summary>
        private void RefreshMenu() => Enter(Screen, Cursor < Items.Count ? Cursor : 0);

        private void Enter(FlowScreen screen, int cursor)
        {
            Screen = screen;
            Cursor = cursor;
            _lateConfirmAt = double.MinValue;
            _choiceMovedAt = double.MinValue;
            _directionDropped = false;
            _uncertainAt = null;
            _lastDirection = double.MinValue;
            ScreenVersion++;
            InvalidateHeld();
        }

        /// <summary>手動の保存が済んだ後にすること。</summary>
        private enum AfterSave
        {
            Stay,
            Title,
            NewWorld,
        }

        private readonly struct Input
        {
            public Input(double time, FlowKey key, bool down, int clickItem, int deltaX, int deltaY, int screenVersion, int source, double? pressedAt = null, long device = 0, bool uncertain = false, bool late = false)
            {
                Time = time;
                PressedAt = pressedAt ?? time;
                Key = key;
                Down = down;
                ClickItem = clickItem;
                DeltaX = deltaX;
                DeltaY = deltaY;
                ScreenVersion = screenVersion;
                Source = source;
                Device = device;
                IsUncertain = uncertain;
                IsLate = late;
            }

            public double Time { get; }

            public double PressedAt { get; }

            public FlowKey Key { get; }

            public bool Down { get; }

            public int ClickItem { get; }

            public int DeltaX { get; }

            public int DeltaY { get; }

            public int ScreenVersion { get; }

            public int Source { get; }

            public long Device { get; }

            public bool IsUncertain { get; }

            public bool IsLate { get; }

            public bool IsClick => ClickItem != NoClick;

            /// <summary>マウスの動き（source 0 で Delta を持つ）。</summary>
            public bool IsLook => ClickItem == NoClick && Source == 0 && (DeltaX != 0 || DeltaY != 0) && !Down;

            /// <summary>ホイール（source 1、DeltaY が符号）。</summary>
            public bool IsWheel => ClickItem == NoClick && Source == 1 && DeltaY != 0 && !Down;
        }
    }
}
