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
        Flight,
        Victory,
        Paused,
        Result,

        /// <summary>既存のセーブを上書きしてよいかを確かめる。</summary>
        OverwriteConfirm,

        /// <summary>保存していない進行を捨ててよいかを確かめる。</summary>
        DiscardConfirm,

        /// <summary>読めている既存のセーブを失う「最初から」を始めてよいかを確かめる。</summary>
        NewGameConfirm,
    }

    public enum FlowKey
    {
        Up,
        Down,
        Left,
        Right,
        Confirm,
        Back,
        ThrottleUp,
        ThrottleDown,
        ThrustToggle,
        Warp1,
        Warp2,
        Warp3,
        Prediction,
        Retry,
    }

    public enum FlowEvent
    {
        MenuMove,
        MenuConfirm,
        MenuBack,
        Goal,
        Crash,
        Saved,
        SaveFailed,
        Loaded,
    }

    /// <summary>
    /// 画面遷移と入力。入力には時刻と画面の版を持たせ、同時刻は投入順に当てる。
    /// </summary>
    public sealed class OrbitFlow
    {
        /// <summary>条件を満たし続ける必要のある Tick 数（5 秒）。</summary>
        public const int HoldTicks = 300;

        /// <summary>方向を飛ばした後、続けて押した方向を選び直しとみなさない長さ。</summary>
        private const int UncertainTicks = 30;

        private readonly OrbitConfig _config;
        private readonly FlowSettings _settings;
        private readonly ISaveStore _store;
        private readonly SnapshotSave<SavedWorld> _save;
        private readonly List<Input> _queue = new();
        private readonly List<FlowEvent> _events = new();
        private readonly HashSet<(FlowKey Key, int Source, long Device)> _held = new();
        private readonly HashSet<(FlowKey Key, int Source, long Device)> _stale = new();
        private Spacecraft?[] _records;
        private double _startTime;
        private long _tick;
        private int _screenVersion;
        private double _confirmSince = double.MinValue;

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

        private long _inputSeq;
        private int _menuHeldDirection;
        private int _menuRepeatTick;
        private int _holdCount;

        /// <summary>失っても困らない進行（始めた・続けた時点か、最後に保存できた時点のセーブの文字列）。</summary>
        private string _keptContent = "";

        private FlowScreen _confirmFrom;
        private string _confirmItem = "";
        private string _confirmYes = "";
        private string? _confirmNotice;
        private bool _leaveAfterSave;

        /// <summary>上書きを確かめている相手（壊れた・消えた・後から見つけたセーブ）。null なら <see cref="_foreign"/> が相手。</summary>
        private OverwriteTicket? _overwrite;

        /// <summary>「最初から」の確認で説明しているセーブの中身。確認の画面の間だけ使う。</summary>
        private string? _newGameTarget;

        /// <summary>
        /// 失うと承知で始めた（確認の「はい」か、自分の記録からの「もう一度」）後、まだ置き換えていないセーブか、その後に入れ替わった物の中身。
        /// 結果画面の「もう一度」の読み直しで見つけた、別のセーブも入る（<see cref="GuardDiscovered"/>）。
        /// <see cref="SnapshotSave{T}"/> には自分のセーブに見えて守りに入らないので、作品側で守る。
        /// 今の進行を書けた・進行を替えた・読み直して別の状態（守りは向こうに移る）と分かったときに null になる。
        /// </summary>
        private string? _foreign;

        /// <summary>
        /// 始めたときの同意で、<see cref="_foreign"/> を次の 1 回だけ、確かめ直さずに置き換えてよい。
        /// 自動・手動のどちらの保存でも、成否や例外に関わらず、試す前に消える。
        /// </summary>
        private bool _mayReplace;

        /// <summary>今の進行が最後に書けた文字列。一度も書けていなければ null（続きから読んだだけのセーブは含めない）。</summary>
        private string? _written;

        /// <summary>最後に保存できなかった理由の案内（墜落など、ほかの案内と区別する）。</summary>
        private string? _saveFailure;

        private bool _resaved;
        private bool _reread;

        public OrbitFlow(OrbitConfig config, FlowSettings settings, ISaveStore store)
        {
            config.Validate();
            settings.Validate();
            _config = config.Copy();
            _settings = settings.Copy();
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _records = new Spacecraft?[config.MissionCount];
            Ship = new Spacecraft(config);
            _save = new SnapshotSave<SavedWorld>(store, Decode);
            KeepCurrent();
            AnnounceSave();
        }

        public FlowScreen Screen { get; private set; } = FlowScreen.Title;

        public int Cursor { get; private set; }

        public int Mission { get; private set; }

        public Spacecraft Ship { get; private set; }

        public int ThrottlePermille { get; private set; } = 1000;

        public bool ThrustOn { get; private set; }

        public int Warp { get; private set; } = 1;

        public bool ShowPrediction { get; private set; } = true;

        internal ISaveStore Store => _store;

        /// <summary>最後の保存（自動・手動）が、失敗したか既存のセーブを守るために書かなかった。保存できるまで残る。</summary>
        public bool SaveFailed { get; private set; }

        /// <summary>復号まで通ったセーブがある（「つづきから」を出せる）。</summary>
        public bool HasSave => _save.Existing == ExistingSave.Valid;

        public ExistingSave Existing => _save.Existing;

        /// <summary>
        /// 無い・読めないと見ていたのに、後から読めたセーブがある（今の進行とは関わりがない）。
        /// 続きから始めるか、上書きを確かめて書けるまで守る。
        /// </summary>
        public bool FoundSave => _save.Found;

        /// <summary>達成したが、まだファイルに入っていないミッションの数。</summary>
        public int UnsavedRecords { get; private set; }

        /// <summary>今タイトルへ戻ると失う進行があるか。符号化して比べるので、離れる操作のときだけ使う。</summary>
        public bool HasUnsaved => !string.Equals(Encode(), _keptContent, StringComparison.Ordinal);

        /// <summary>確認の画面の本文。</summary>
        public string ConfirmMessage { get; private set; } = "";

        public string? Notice { get; private set; }

        public long Tick => _tick;

        public int TotalFlightTicks { get; private set; }

        public VictoryLap? Lap { get; private set; }

        public int HoldCount => _holdCount;

        public OrbitConfig Config => _config.Copy();

        public int MissionCount => _records.Length;

        public Spacecraft? RecordAt(int mission) => _records[mission]?.Clone();

        private int NextMission => Array.IndexOf(_records, null);

        public bool AllCleared => NextMission < 0;

        public string[] CurrentItems => Screen switch
        {
            FlowScreen.Title => _reread ? Texts.RereadItems : Texts.TitleItems(_save.Existing),
            FlowScreen.HowTo => Texts.HowToItems,
            FlowScreen.Paused => Texts.PauseItems,
            FlowScreen.Result => SaveFailed ? Texts.UnsavedItems : _resaved ? Texts.ResavedItems : Texts.ResultItems,
            FlowScreen.OverwriteConfirm or FlowScreen.DiscardConfirm or FlowScreen.NewGameConfirm => Texts.ConfirmItems(_confirmYes),
            _ => Array.Empty<string>(),
        };

        /// <summary>先頭の行が、済んだ操作（保存の再試行・読み直し）の結果になっている。続けて押しても何も起きない。</summary>
        public bool ShowsDoneRow => _resaved || _reread;

        /// <summary>画面か項目が替わるたびに進む番号。</summary>
        public int MenuVersion => _screenVersion;

        public void Start(double now)
        {
            // 旧時計の押下・予約・リピートを新しい時刻で再生しない。
            _queue.Clear();
            _held.Clear();
            _stale.Clear();
            _menuHeldDirection = 0;
            _menuRepeatTick = 0;
            _startTime = now;
            _tick = 0;
            // 手動進行から実時計へ切り替えたとき、旧時計の秒を持ち越さない。
            _confirmSince = InConfirm ? now : double.MinValue;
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

        public void MenuClick(double time, int index) => MenuClick(time, index, time);

        /// <summary>同じ時計の押下秒で受付資格を、成立秒で処理順と適用 Tick を決める。</summary>
        public void MenuClick(double completedAt, int index, double pressedAt)
        {
            if (!double.IsFinite(completedAt) || !double.IsFinite(pressedAt) || pressedAt > completedAt) { return; }
            _queue.Add(new Input
            {
                Time = completedAt,
                PressedAt = pressedAt,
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
            if (InConfirm)
            {
                // 未適用の取消・方向が失われるので、選択を「やめる」へ戻し、承認には選び直しを求める。
                // 飛ばした方向の曖昧さと描画の期限（_uncertainAt・_unseenUntil）は残す。
                Cursor = 0;
            }

            if (Screen == FlowScreen.Flight)
            {
                SetScreen(FlowScreen.Paused);
            }
        }

        public void DropPendingClicks() =>
            _queue.RemoveAll(input => input.Kind == InputKind.MenuClick);

        public void Advance(double now)
        {
            _frameEnd = now;
            var due = (long)Math.Floor((now - _startTime) * _settings.TickRate) - _tick;
            if (due > _settings.MaxTicksPerFrame)
            {
                _startTime += (due - _settings.MaxTicksPerFrame) / (double)_settings.TickRate;
                var until = TimeOf(_tick);
                while (_queue.Count > 0 && _queue[0].Time < until)
                {
                    var input = _queue[0];
                    _queue.RemoveAt(0);
                    if (input.Kind is InputKind.UncertainDirection or InputKind.LateConfirm || CancelsInSkip(input, until))
                    {
                        Apply(input);
                    }
                    else if (input.Kind == InputKind.Key)
                    {
                        if (input.Down)
                        {
                            var id = (input.Key, input.Source, input.Device);
                            _held.Add(id);
                            _stale.Add(id);
                        }
                        else
                        {
                            Apply(input);
                        }
                    }
                }

                due = _settings.MaxTicksPerFrame;
            }

            for (var i = 0; i < due; i++)
            {
                StepOneTick();
            }
        }

        public void StepOneTick()
        {
            var tickEnd = TimeOf(_tick + 1);
            while (_queue.Count > 0 && _queue[0].Time < tickEnd)
            {
                var input = _queue[0];
                _queue.RemoveAt(0);
                Apply(input);
            }

            if (Screen == FlowScreen.Flight)
            {
                if (IsHeld(FlowKey.ThrottleUp))
                {
                    ThrottlePermille = Math.Min(1000, ThrottlePermille + 20);
                }

                if (IsHeld(FlowKey.ThrottleDown))
                {
                    ThrottlePermille = Math.Max(0, ThrottlePermille - 20);
                }

                if (Ship.Stopped || (Ship.Tick == 0 && (!ThrustOn || ThrottlePermille == 0)))
                {
                    _tick++;
                    return;
                }

                var turn = (IsHeld(FlowKey.Left) ? 1 : 0) - (IsHeld(FlowKey.Right) ? 1 : 0);
                for (var i = 0; i < Warp && TotalFlightTicks < int.MaxValue && !Ship.Stopped && Screen == FlowScreen.Flight; i++)
                {
                    Ship.Step(new FlightIntent(turn, ThrottlePermille, ThrustOn));
                    TotalFlightTicks++;
                    CheckMission();
                }

                if (TotalFlightTicks == int.MaxValue && Screen == FlowScreen.Flight)
                {
                    Notice = "飛行時間の上限です。保存してタイトルへ戻り、最初から開始してください。";
                }
            }
            else if (Screen == FlowScreen.Victory)
            {
                var lap = Lap!;
                var wasComplete = lap.Complete;
                lap.Advance();
                if (!wasComplete && lap.Complete)
                {
                    _events.Add(FlowEvent.Goal);
                }
            }
            else
            {
                MenuRepeat();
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
        /// 確かめずに書けるときだけ保存する（達成時の自動保存）。書けなければ進行を持ったまま知らせ、確認の画面は開かない。
        /// 次に試すのは、次の達成か、プレイヤーが保存を選んだとき。
        /// 確認の画面では、答えを待っている相手と進行を変えないように、読み書きも知らせもせず false を返す。
        /// タイトルと遊び方では、保存する進行がない（前の進行は、保存したか、捨てると確かめたもの）ので、同じく何もしない。
        /// </summary>
        public bool SaveNow()
        {
            if (InConfirm || Screen is FlowScreen.Title or FlowScreen.HowTo)
            {
                return false;
            }

            if (WriteCurrent() is not SaveWriteResult result)
            {
                return RejectSave(Texts.HeldByTheOldSave);
            }

            return result.Status == SaveWriteStatus.Blocked
                ? RejectSave(Texts.AutosaveHeld(_save.Existing, _save.ExistingReason))
                : Accept(result);
        }

        private void CheckMission()
        {
            if (Ship.Stopped)
            {
                _events.Add(FlowEvent.Crash);
                Notice = Ship.Crashed ? "地表に衝突しました。R でリトライ。" : "飛行範囲外です。R でリトライ。";
                ThrustOn = false;
                return;
            }

            if (Missions.Satisfied(Mission, Ship.Elements()))
            {
                _holdCount++;
                if (_holdCount >= HoldTicks)
                {
                    _records[Mission] = Ship.Clone();
                    UnsavedRecords++;
                    ThrustOn = false;
                    Notice = null;
                    Lap = new VictoryLap(Ship, _settings.LapTicks);
                    SetScreen(FlowScreen.Victory);
                    SaveNow();
                }
            }
            else
            {
                _holdCount = 0;
            }
        }

        private void ResetShip()
        {
            Ship = new Spacecraft(_config);
            ThrottlePermille = 1000;
            ThrustOn = false;
            Warp = 1;
            _holdCount = 0;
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
            if (!double.IsFinite(time) || !InConfirm || time < _confirmSince) { return; }
            _queue.Add(new Input
            {
                Time = time,
                PressedAt = time,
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

        // 確認を開いた Tick 末を含める。同時刻でも、登録済みの押下は版で区別する。
        private bool CurrentPress(Input input) =>
            input.Version == _screenVersion && (!InConfirm || input.PressedAt >= _confirmSince);

        /// <summary>曖昧な選択への決定は、取消だったかもしれない。結果が描かれる前に押し始めたクリックで承認しない。</summary>
        private void RefuseEarlierClicks(Input input) =>
            _unseenUntil = Math.Max(Math.Max(input.Time, _frameEnd), _unseenUntil);

        /// <summary>
        /// 確認への方向で選び直しを受け付け、曖昧な選択への決定は「やめる」へ戻すだけにして止める。
        /// 取消と明示的なクリックは止めない。
        /// </summary>
        private bool NeedsReselection(Input input)
        {
            if (!InConfirm) { return false; }
            if (input.Key is FlowKey.Up or FlowKey.Down or FlowKey.Left or FlowKey.Right)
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
        /// 方向は動かさずに捨てるので、画面を見て選び直すまで（30 Tick の間に続けた方向も含めて）キーの承認を止める。
        /// </summary>
        private bool CancelsInSkip(Input input, double until)
        {
            if (!InConfirm || !CurrentPress(input)) { return false; }
            if (input.Kind == InputKind.MenuClick) { return input.X == 0; }
            if (!input.Down || _held.Contains((input.Key, input.Source, input.Device))) { return false; }
            if (input.Key is FlowKey.Up or FlowKey.Down or FlowKey.Left or FlowKey.Right)
            {
                _uncertainAt = until + (UncertainTicks / (double)_settings.TickRate);
                return false;
            }

            if (input.Key != FlowKey.Confirm) { return input.Key == FlowKey.Back; }
            if (_uncertainAt.HasValue)
            {
                // 何を選んだ決定か分からないので、確認を残す。押している途中のクリックも承認にしない。
                RefuseEarlierClicks(input);
                return false;
            }

            return Cursor == 0;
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

            if (input.Kind == InputKind.MenuClick)
            {
                if (Screen != FlowScreen.Flight && CurrentPress(input) &&
                    input.X >= 0 && input.X < CurrentItems.Length &&
                    !(InConfirm && input.X != 0 && input.PressedAt <= _unseenUntil))
                {
                    Cursor = input.X;
                    ConfirmMenu();
                }

                return;
            }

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

            if (!CurrentPress(input))
            {
                _stale.Add(id);
                return;
            }

            if (NeedsReselection(input)) { return; }

            if (Screen == FlowScreen.Victory)
            {
                if (input.Key == FlowKey.Confirm && Lap!.Complete)
                {
                    Lap = null;
                    if (AllCleared)
                    {
                        SetScreen(FlowScreen.Result);
                    }
                    else
                    {
                        Mission = NextMission;
                        ResetShip();
                        SetScreen(FlowScreen.Flight);
                    }
                }

                return;
            }

            if (Screen == FlowScreen.Flight)
            {
                switch (input.Key)
                {
                    case FlowKey.ThrustToggle:
                        ThrustOn = !Ship.Stopped && !ThrustOn;
                        if (ThrustOn && Ship.Tick == 0)
                        {
                            Notice = null;
                        }

                        break;
                    case FlowKey.Warp1:
                        Warp = 1;
                        break;
                    case FlowKey.Warp2:
                        Warp = 5;
                        break;
                    case FlowKey.Warp3:
                        Warp = 20;
                        break;
                    case FlowKey.Prediction:
                        ShowPrediction = !ShowPrediction;
                        break;
                    case FlowKey.Retry:
                        BeginInputEpoch();
                        ResetShip();
                        Notice = null;
                        break;
                    case FlowKey.Back:
                        SetScreen(FlowScreen.Paused);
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
                        break;
                    case FlowKey.Left when InConfirm:
                    case FlowKey.Right when InConfirm:
                        // 確認の項目は横に並ぶ
                        MoveCursor(input.Key == FlowKey.Left ? -1 : 1);
                        break;
                    case FlowKey.Confirm:
                        ConfirmMenu();
                        break;
                    case FlowKey.Back:
                        if (Screen == FlowScreen.HowTo)
                        {
                            ToTitle();
                            _events.Add(FlowEvent.MenuBack);
                        }
                        else if (Screen == FlowScreen.Paused)
                        {
                            SetScreen(FlowScreen.Flight);
                            _events.Add(FlowEvent.MenuBack);
                        }
                        else if (InConfirm)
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
            if (ShowsDoneRow && Cursor == 0)
            {
                return;
            }

            _events.Add(FlowEvent.MenuConfirm);
            switch (Screen)
            {
                case FlowScreen.Title:
                    var choice = CurrentItems[Cursor];
                    if (choice == Texts.Continue)
                    {
                        LoadWorld();
                    }
                    else if (choice == Texts.Reread)
                    {
                        // 読めたら、押した行を結果に替えて残す。続けて押しても「つづきから」に当たらない
                        ToTitle();
                        _reread = HasSave;
                    }
                    else if (choice == Texts.NewGame)
                    {
                        RequestNewWorld(replay: false);
                    }
                    else
                    {
                        SetScreen(FlowScreen.HowTo);
                    }

                    break;
                case FlowScreen.HowTo:
                    ToTitle();
                    break;
                case FlowScreen.Paused:
                    if (Cursor == 0)
                    {
                        SetScreen(FlowScreen.Flight);
                    }
                    else if (Cursor == 3)
                    {
                        RequestTitle();
                    }
                    else
                    {
                        RequestSave(leave: Cursor == 2);
                    }

                    break;
                case FlowScreen.OverwriteConfirm:
                    if (Cursor == 0)
                    {
                        CancelConfirm();
                    }
                    else
                    {
                        ConfirmOverwrite();
                    }

                    break;
                case FlowScreen.DiscardConfirm:
                    if (Cursor == 0)
                    {
                        CancelConfirm();
                    }
                    else
                    {
                        Discard();
                    }

                    break;
                case FlowScreen.NewGameConfirm:
                    if (Cursor == 0)
                    {
                        CancelConfirm();
                    }
                    else
                    {
                        ConfirmNewWorld();
                    }

                    break;
                case FlowScreen.Result:
                    if (SaveFailed)
                    {
                        if (Cursor == 0)
                        {
                            RequestSave(leave: false);
                        }
                        else
                        {
                            RequestTitle();
                        }

                        break;
                    }

                    if (Cursor == CurrentItems.Length - 1)
                    {
                        ToTitle();
                    }
                    else
                    {
                        RequestNewWorld(replay: true);
                    }

                    break;
            }
        }

        /// <summary>
        /// 「最初から」「もう一度」。始めた後の保存で失う、読めているセーブがあれば、始める前に確かめる。
        /// 読めない・壊れた・後から見つけたセーブは、始めた後も <see cref="SnapshotSave{T}"/> が守る。ここでは何も書かない。
        /// </summary>
        /// <param name="replay">
        /// 結果画面からか。今の進行で書いた記録がそのまま残っていれば、「もう一度」を選んだことを同意とみなして、画面では確かめない。
        /// その同意も、確認の「はい」と同じく、最初の 1 回の保存にだけ効く。
        /// </param>
        private void RequestNewWorld(bool replay)
        {
            ReadAgain();
            if (!ReadsAsOwn)
            {
                NewWorld();
                return;
            }

            if (replay && _written != null && Same(_save.Content, _written))
            {
                NewWorldOver(_written);
                return;
            }

            _newGameTarget = _save.Content;
            OpenConfirm(FlowScreen.NewGameConfirm, Texts.NewGameQuestion(_save.Stored!), "最初から始める");
        }

        /// <summary>
        /// 確かめたセーブがそのまま残っているときだけ始める。ここでは書かず、同意を最初の 1 回の保存まで持つ。
        /// 違えば始めない。答えは使い捨てなので、もう一度選ぶと今あるセーブを改めて確かめる。
        /// </summary>
        private void ConfirmNewWorld()
        {
            ReturnFromConfirm();
            var target = _newGameTarget;
            ReadAgain();
            if (ReadsAsOwn && Same(_save.Content, target))
            {
                NewWorldOver(target!);
                return;
            }

            SetScreen(Screen);
            Notice = Texts.NewGameStopped(_save.Existing, _save.ExistingReason);
        }

        /// <summary>失うと承知した <paramref name="content"/> のセーブを、最初の 1 回の保存でだけ置き換えてよいことにして始める。</summary>
        private void NewWorldOver(string content)
        {
            NewWorld();
            (_foreign, _mayReplace) = (content, true);
        }

        private void NewWorld()
        {
            ForgetSaves();
            _records = new Spacecraft?[_config.MissionCount];
            Mission = 0;
            TotalFlightTicks = 0;
            Notice = _save.IsProtected ? Texts.HoldingFromStart : null;
            ResetShip();
            KeepCurrent();
            SetScreen(FlowScreen.Flight);
        }

        private void LoadWorld()
        {
            // 続ける前に 1 回だけ読み直す。見つけたセーブは TryTake が読み直す。
            // 読めなければ TryTake を呼ばない（中でもう一度読み、失敗を知らせずに始めてしまう）
            if ((!_save.Found && _save.Reload() != ExistingSave.Valid) || !_save.TryTake(out var saved))
            {
                AnnounceSave();
                Notice ??= "セーブデータがありません。";
                SetScreen(FlowScreen.Title);
                return;
            }

            ForgetSaves();
            _records = saved.Records;
            Mission = saved.Mission;
            Ship = saved.Ship;
            TotalFlightTicks = saved.FlightTicks;
            Warp = 1;
            ThrustOn = false;
            ThrottlePermille = 1000;
            _holdCount = 0;
            Notice = null;
            KeepCurrent();
            _events.Add(FlowEvent.Loaded);
            SetScreen(AllCleared ? FlowScreen.Result : FlowScreen.Flight);
        }

        // ---- 既存のセーブ ----

        /// <summary>読めていて、<see cref="SnapshotSave{T}"/> が確かめずに書くセーブか。</summary>
        private bool ReadsAsOwn => _save.Existing == ExistingSave.Valid && !_save.Found;

        private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.Ordinal);

        /// <summary>進行を替えるときに、前の進行のセーブについての記録と同意を捨てる。</summary>
        private void ForgetSaves() => (_foreign, _mayReplace, _written) = (null, false, null);

        /// <summary>読み直す。タイトルでは、例外で抜けても、項目と案内を今分かっている状態に合わせておく。</summary>
        private void ReadAgain()
        {
            var known = _foreign ?? _save.Content;
            try
            {
                _save.Reload();
            }
            catch
            {
                if (Screen == FlowScreen.Title)
                {
                    AnnounceSave();
                    SetScreen(FlowScreen.Title);
                }

                throw;
            }

            if (Screen == FlowScreen.Result)
            {
                GuardDiscovered(known);
            }
        }

        /// <summary>
        /// 結果画面で、前に知っていた <paramref name="known"/> と違う正常なセーブを見つけたら、同意のない相手として守る。
        /// 「もう一度」をやめても、始めるのを断っても残るので、その後の保存も確かめずには置き換えない。
        /// 今の進行で書いた記録に戻っていれば守らない。壊れた・消えた・読めないなら <see cref="SnapshotSave{T}"/> に任せる。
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

        private bool Decode(string content, out SavedWorld value, out string reason)
        {
            var ok = SaveCodec.TryDecode(
                content, _config, out var records, out var mission, out var ship, out var flightTicks, out reason);
            value = ok ? new SavedWorld(records!, mission, ship!, flightTicks) : null!;
            return ok;
        }

        /// <summary>タイトルで、読めない理由か、読めるようになったことを知らせる。</summary>
        private void AnnounceSave() =>
            Notice = _save.Found ? Texts.FoundOnTitle(_save.Stored!)
                : _save.IsProtected ? Texts.CannotRead(_save.Existing, _save.ExistingReason)
                : null;

        /// <summary>タイトルへ。今の進行は、保存したか、捨てると確かめたもの。画面を替えてから読む（例外で、進行のない画面を残さない）。</summary>
        private void ToTitle()
        {
            KeepCurrent();
            ForgetSaves();
            SetScreen(FlowScreen.Title);
            ReadAgain();
            AnnounceSave();
        }

        // ---- 今の進行の保存 ----

        /// <summary>今の進行のうち、保存の対象（達成・次の再開点・合計時間）。達成の演出中は次の発射台、墜落後はその発射台から再開する。</summary>
        private SavedWorld Checkpoint()
        {
            var next = Screen == FlowScreen.Victory && !AllCleared;
            return new SavedWorld(
                _records, next ? NextMission : Mission, Ship.Stopped || next ? new Spacecraft(_config) : Ship, TotalFlightTicks);
        }

        private string Encode()
        {
            var world = Checkpoint();
            return SaveCodec.Encode(_config, world.Records, world.Mission, world.Ship, world.FlightTicks);
        }

        /// <summary>今の進行を、失っても困らないものとして覚える。</summary>
        private void KeepCurrent()
        {
            _keptContent = Encode();
            UnsavedRecords = 0;
            SaveFailed = false;
        }

        /// <summary>
        /// 今の進行を、確かめずに書いてみる。失うと承知で始めたセーブがまだ残っていれば、始めたときの同意をここで使い切り、
        /// 同じ中身のままなら置き換える。同意が済んでいるか、別のセーブに替わっていたら、書かずに null を返す。
        /// </summary>
        private SaveWriteResult? WriteCurrent()
        {
            try
            {
                if (_foreign != null)
                {
                    var allowed = _mayReplace;
                    _mayReplace = false;
                    var unchanged = ForeignIsUnchanged();

                    // null に変わったら、消えたか、読めない・壊れたので、判断を SnapshotSave に任せる
                    if (_foreign != null && !(allowed && unchanged))
                    {
                        return null;
                    }
                }

                return Write(Encode());
            }
            catch
            {
                RejectSave(Texts.SaveUnfinished);
                throw;
            }
        }

        /// <summary>確認で「はい」を選んだ後の 1 回の書き込み。相手が確かめたときと違えば書かない（Blocked か null）。</summary>
        private SaveWriteResult? WriteOver()
        {
            try
            {
                if (_overwrite != null)
                {
                    return Settled(_save.WriteConfirmed(_overwrite, Encode()));
                }

                return ForeignIsUnchanged() ? Write(Encode()) : null;
            }
            catch
            {
                RejectSave(Texts.SaveUnfinished);
                throw;
            }
        }

        /// <summary>読み直して <see cref="_foreign"/> を今のファイルに合わせ、前と同じ中身が残っているかを返す。</summary>
        private bool ForeignIsUnchanged()
        {
            var before = _foreign;
            _save.Reload();
            _foreign = ReadsAsOwn ? _save.Content : null;
            return _foreign != null && Same(_foreign, before);
        }

        private SaveWriteResult Write(string text) => Settled(_save.Write(text));

        private SaveWriteResult Settled(SaveWriteResult result)
        {
            if (result.Saved)
            {
                _foreign = null;
                _written = _save.Content;
            }

            return result;
        }

        /// <summary>
        /// 手動の保存（「保存する」「保存してタイトルへ」「保存を再試行」）。読めなければ書かず、
        /// 壊れている・消えた・別のセーブが現れたときは上書きの確認を開く。
        /// </summary>
        private void RequestSave(bool leave)
        {
            var before = (_save.Existing, _save.Content);
            var result = WriteCurrent();
            if (result is SaveWriteResult done && done.Status != SaveWriteStatus.Blocked)
            {
                FinishManualSave(Accept(done), leave);
                return;
            }

            if ((_save.Existing, _save.Content) != before && Notice == _saveFailure)
            {
                // 前に保存できなかったときと相手が変わったので、その理由はもう当てはまらない
                Notice = null;
            }

            // 前のセーブが残っているとき（_foreign）は、共通部品は守りに入らず券を出さない
            _overwrite = _foreign == null ? _save.AskOverwrite() : null;
            if (_overwrite == null && _foreign == null)
            {
                RejectSave(Texts.SaveBlocked(_save.ExistingReason));
                return;
            }

            _leaveAfterSave = leave;
            OpenConfirm(
                FlowScreen.OverwriteConfirm,
                Texts.OverwriteQuestion(_save.Existing, _save.ExistingReason, _save.Stored, Checkpoint()),
                leave ? "上書きしてタイトルへ" : "上書きして保存");
        }

        /// <summary>
        /// 確かめたこの 1 回だけ上書きする。確認を開いたときの相手と変わっていたら書かずに元の画面へ戻す。
        /// 確認を開き直さないので、続けて押しても、新しい相手を確かめずに上書きしない。
        /// </summary>
        private void ConfirmOverwrite()
        {
            ReturnFromConfirm();
            if (WriteOver() is not SaveWriteResult result || result.Status == SaveWriteStatus.Blocked)
            {
                RejectSave(_save.Existing == ExistingSave.Unreadable ? Texts.SaveBlocked(_save.ExistingReason) : Texts.SaveChanged);
                return;
            }

            FinishManualSave(Accept(result), _leaveAfterSave);
        }

        /// <summary>1 回の書き込みの結果を 1 回だけ知らせる。書けたときだけ、未保存でなくなる。</summary>
        private bool Accept(SaveWriteResult result)
        {
            if (!result.Saved)
            {
                return RejectSave(Texts.SaveFailed(result.Reason));
            }

            KeepCurrent();
            _events.Add(FlowEvent.Saved);
            return true;
        }

        private bool RejectSave(string notice)
        {
            SaveFailed = true;
            Notice = _saveFailure = notice;
            _events.Add(FlowEvent.SaveFailed);
            return false;
        }

        private void FinishManualSave(bool saved, bool leave)
        {
            if (!saved)
            {
                return;
            }

            if (leave)
            {
                ToTitle();
            }
            else if (Screen == FlowScreen.Result)
            {
                Notice = "全ミッションの記録を保存しました。";
                Cursor = 0;
                _resaved = true;
                BeginInputEpoch();
            }
            else
            {
                Notice = "保存しました。";
            }
        }

        /// <summary>保存せずにタイトルへ。失う進行があるときだけ確かめる。</summary>
        private void RequestTitle()
        {
            if (HasUnsaved)
            {
                OpenConfirm(FlowScreen.DiscardConfirm, Texts.DiscardQuestion(UnsavedRecords, Checkpoint()), "捨ててタイトルへ");
            }
            else
            {
                ToTitle();
            }
        }

        private void Discard()
        {
            ToTitle();
            Notice ??= "今回の進行は保存していません。";
        }

        public bool InConfirm => Screen is FlowScreen.OverwriteConfirm or FlowScreen.DiscardConfirm or FlowScreen.NewGameConfirm;

        private void OpenConfirm(FlowScreen confirm, string message, string yes)
        {
            _confirmFrom = Screen;
            _confirmItem = CurrentItems[Cursor];
            _confirmYes = yes;
            ConfirmMessage = message;
            _confirmNotice = Notice;
            Notice = null;
            SetScreen(confirm);
            _confirmSince = Math.Max(_confirmSince, TimeOf(_tick + 1));
        }

        /// <summary>確認を開いた画面の、選んでいた項目へ戻す（済んだ操作の行が消えて、位置がずれることがある）。</summary>
        private void ReturnFromConfirm()
        {
            SetScreen(_confirmFrom);
            Cursor = Math.Max(0, Array.IndexOf(CurrentItems, _confirmItem));
        }

        /// <summary>確認をやめる。確認を開く前の案内（まだ有効な、保存できない理由など）も戻す。</summary>
        private void CancelConfirm()
        {
            _save.CancelOverwrite();
            ReturnFromConfirm();
            Notice = _confirmNotice;
        }

        private void SetScreen(FlowScreen screen)
        {
            Screen = screen;
            _resaved = false;
            _reread = false;
            Cursor = 0;
            _uncertainAt = null;
            _lastDirection = double.MinValue;
            _lateConfirmAt = double.MinValue;
            BeginInputEpoch();
        }

        private void BeginInputEpoch()
        {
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
            Key,
            UncertainDirection,
            LateConfirm,
            MenuClick,
        }

        private struct Input
        {
            public double Time;

            /// <summary>クリックを押し始めた時刻。キーは <see cref="Time"/> と同じ。</summary>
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
