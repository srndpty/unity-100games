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
        Result,
        RemakeConfirm,
    }

    public enum FlowKey
    {
        Up,
        Down,
        Confirm,
        Back,
        Button1,
        Button2,
        Button3,
        Button4,
        Button5,
        Button6,
        Task,
        Kill,
        Report,
        Emergency,
    }

    public enum FlowEvent
    {
        MenuMove,
        MenuConfirm,
        MenuBack,
        Meeting,
        Goal,
        Saved,
        SaveFailed,
    }

    public enum MatchMode
    {
        Virtual,
        Host,
        Guest,
    }

    /// <summary>画面遷移と対戦進行。Host／AI 対戦は権威セッションを持つ。</summary>
    public sealed class DeductionFlow
    {
        /// <summary>保存の項目を選んだ後、決定とクリックを受け付けない Tick。</summary>
        public const int GuardTicks = 30;

        private readonly DeductionConfig _config;
        private readonly FlowSettings _settings;
        private readonly TallyRecovery<DeductionRecord> _records;
        private readonly List<Input> _queue = new();
        private readonly List<FlowEvent> _events = new();
        private readonly HashSet<(FlowKey Key, int Source, long Device)> _held = new();
        private readonly HashSet<(FlowKey Key, int Source, long Device)> _stale = new();
        private readonly Queue<byte[]> _outgoing = new();
        private double _startTime;
        private double? _uncertainAt;
        private double _lastDirection = double.MinValue;
        private double _confirmSince = double.MinValue;
        private long _tick;
        private int _screenVersion;
        private long _playVersion;
        private long _inputSeq;
        private int _seed;
        private long _actionSequence;
        private readonly long[] _aiSequences = new long[4];
        private const int AiDecisionIntervalTicks = 30;
        private int _aiCooldown;
        private long _nextAiCrewTaskTick;
        private uint _aiVoteRandom;
        private Guid _matchId;
        private Guid _connectionId;
        private long _viewSequence;

        /// <summary>今の接続で決着した試合の累計。保存した通算（<see cref="_records"/>）とは別に持ち、送るのはこちらだけ。</summary>
        private (int Crew, int Impostor) _connectionWins;
        private bool _waitingForMatch;
        private Phase _lastPhase = Phase.Action;
        private int _guardTicks;
        private double _answerSince = double.MinValue;

        /// <summary>今の <see cref="Advance(double)"/> の終わり。ここまでの結果は、まだ描かれていない。</summary>
        private double _frameEnd = double.MinValue;

        /// <summary>この時刻までに押し始めた承認のクリックは、曖昧な決定の結果を見ずに押したものとして効かせない。</summary>
        private double _unseenUntil = double.MinValue;
        private FlowScreen _remakeFrom;
        private ExceptionDispatchInfo? _saveError;
        private PlayerView _guestView = EmptyView(1);

        public DeductionFlow(
            DeductionConfig config, FlowSettings settings, ISaveStore store, int seed = 2026)
        {
            config.Validate();
            settings.Validate();
            _config = config.Copy();
            _settings = settings.Copy();
            _records = new TallyRecovery<DeductionRecord>(new TallySave<DeductionRecord>(
                store, default, record => SaveCodec.Encode(_config, record.CrewWins, record.ImpostorWins),
                Decode, DeductionRecord.Merge));
            _seed = seed;
            Session = new DeductionSession(config, _seed);
            RenewMenu();
        }

        public FlowScreen Screen { get; private set; } = FlowScreen.Title;

        public int Cursor { get; private set; }

        public MatchMode Mode { get; private set; } = MatchMode.Virtual;

        /// <summary>試合から見た画面。つくりなおしの確認は、開いた画面の上に出ているだけとみなす。</summary>
        private FlowScreen MatchScreen => Screen == FlowScreen.RemakeConfirm ? _remakeFrom : Screen;

        public bool UsesUdp => MatchScreen is FlowScreen.Play or FlowScreen.Paused or FlowScreen.Result &&
            Mode is MatchMode.Host or MatchMode.Guest;

        public int NetworkAttempt { get; private set; }

        public bool WaitingForGuest => Mode == MatchMode.Host && _connectionId == Guid.Empty;

        public bool WaitingForMatch => Mode == MatchMode.Guest && _waitingForMatch;

        public void FailTransport(string message) => TransportNotice = Texts.TransportFailure(message);

        public DeductionSession Session { get; private set; }

        public int CrewWins => _records.Total.CrewWins;

        public int ImpostorWins => _records.Total.ImpostorWins;

        /// <summary>書けたと確かめていない勝敗がある。</summary>
        public bool HasUnsaved => _records.HasUnsaved;

        /// <summary>元の記録を読めていない。<see cref="CrewWins"/> と <see cref="ImpostorWins"/> は今回の起動ぶんだけになる。</summary>
        public bool IsProtected => _records.ReadFailure != null;

        public long Tick => _tick;

        public DeductionConfig Config => _config.Copy();

        public int MyPlayer => Mode == MatchMode.Guest ? 1 : 0;

        public PlayerView View => Mode == MatchMode.Guest
            ? _guestView
            : Session.ViewFor(MyPlayer);

        /// <summary>未保存・保存の失敗の案内。画面か保存の状態が変わったときだけ作り直す。</summary>
        public string? Notice { get; private set; }

        /// <summary>通信の失敗の案内。保存の案内とは別に出す。パケットを受け付けるか、次の対戦を選ぶまで残る。</summary>
        public string? TransportNotice { get; private set; }

        /// <summary>この画面で行った保存・読み直しに成功した知らせ。画面を移ると消える（成功すると、保存の項目はなくなる）。</summary>
        public string? Outcome { get; private set; }

        /// <summary>画面か項目が変わるたびに進む版。</summary>
        public int MenuVersion => _screenVersion;

        /// <summary>今の画面の項目。毎回作るので、描く側は <see cref="MenuVersion"/> が変わったときだけ取る。</summary>
        public string[] CurrentItems => Menu.Items;

        public void Start(double now)
        {
            // 原点が替わる。進行や確認内容は保ち、以前の時計の操作だけを切り離す。
            ResetInput();
            _uncertainAt = null;
            _lastDirection = double.MinValue;
            _confirmSince = Screen == FlowScreen.RemakeConfirm ? now : double.MinValue;
            _answerSince = double.MinValue;
            _frameEnd = double.MinValue;
            _unseenUntil = double.MinValue;
            _startTime = now;
            _tick = 0;
        }

        public double TimeOf(long tick) => _startTime + (tick / (double)_settings.TickRate);

        public void Key(double time, FlowKey key, bool down, int source = 0) =>
            Key(time, key, down, source, 0);

        /// <summary>割当番号は接続内で固定し、再接続では別の番号を device に使う。</summary>
        public void Key(double time, FlowKey key, bool down, int source, long device)
        {
            _queue.Add(new Input
            {
                Time = time,
                PressedAt = time,
                Key = key,
                Down = down,
                Source = source,
                Device = device,
                PlayVersion = _playVersion,
                Version = _screenVersion,
                Seq = _inputSeq++,
                IsClick = false,
            });
            SortQueue();
        }

        /// <summary>メニューの項目のクリック。<paramref name="menuVersion"/> は、その項目を描いた時の <see cref="MenuVersion"/>。</summary>
        public void MenuClick(double time, int menuVersion, int index) =>
            MenuClick(time, menuVersion, index, time);

        /// <summary>同じ時計の押下秒で受付資格を、成立秒で処理順と適用 Tick を決める。</summary>
        public void MenuClick(double completedAt, int menuVersion, int index, double pressedAt)
        {
            if (!double.IsFinite(completedAt) || !double.IsFinite(pressedAt) || pressedAt > completedAt) { return; }
            _queue.Add(new Input
            {
                Time = completedAt,
                PressedAt = pressedAt,
                X = index,
                Version = menuVersion,
                Seq = _inputSeq++,
                IsClick = true,
            });
            SortQueue();
        }

        /// <summary>確認中、短押しか保持の再通知か特定できない方向を記録する。</summary>
        public void UncertainDirection(double time)
        {
            if (double.IsFinite(time) && Screen == FlowScreen.RemakeConfirm && time >= _confirmSince)
            {
                _queue.Add(new Input
                {
                    Time = time,
                    IsUncertain = true,
                    Version = _screenVersion,
                    Seq = _inputSeq++,
                });
                SortQueue();
            }
        }

        // 決定を挟む複数の通知を登録時にまとめない。省略区間でも選択の不確かさは残す。
        private void MarkUncertain(Input input)
        {
            if (input.Version == _screenVersion && input.Time >= _lastDirection)
            {
                _uncertainAt = Math.Max(input.Time, _uncertainAt ?? input.Time);
            }
        }

        /// <summary>購読停止時は保留入力と保持を破棄する。同じ確認の選択に残る不確かさは保つ。</summary>
        public void ResetInput()
        {
            foreach (var input in _queue)
            {
                if (input.IsUncertain) { MarkUncertain(input); }
            }

            _queue.Clear();
            _held.Clear();
            _stale.Clear();
        }

        public void FocusLost()
        {
            ResetInput();
            if (Screen == FlowScreen.RemakeConfirm)
            {
                // 未適用の取消・方向が失われるので、選択を「やめる」へ戻し、承認には選び直しを求める。
                // 飛ばした方向の曖昧さと描画の期限（_uncertainAt・_unseenUntil）は残す。
                Cursor = 0;
            }

            if (Screen == FlowScreen.Play && Mode == MatchMode.Virtual)
            {
                SetScreen(FlowScreen.Paused);
            }
        }

        public void DropPendingClicks() => _queue.RemoveAll(input => input.IsClick);

        public List<byte[]> TakeOutgoing()
        {
            var taken = new List<byte[]>(_outgoing);
            _outgoing.Clear();
            return taken;
        }

        /// <summary>届いたパケットを当て、受け付けたかを返す。保存の例外は、パケットを当て終えてから伝わる。</summary>
        public bool ReceivePacket(byte[] data)
        {
            var accepted = ReceivePacket(data, out var saveError);
            saveError?.Throw();
            return accepted;
        }

        /// <summary>
        /// 保存の例外だけを <paramref name="saveError"/> で返す。返ったときは、パケットを当て終えていて、続けて次を当ててよい。
        /// ほかの例外（復号・進行など）は、状態が整っているとは限らないので、その場で伝わる。
        /// </summary>
        public bool ReceivePacket(byte[] data, out ExceptionDispatchInfo? saveError)
        {
            saveError = null;
            if (!UsesUdp)
            {
                return false;
            }

            var accepted = Mode == MatchMode.Host ? ReceiveAction(data) : ReceiveView(data);
            if (accepted)
            {
                TransportNotice = null;
            }

            saveError = TakeSaveError();
            return accepted;
        }

        private bool ReceiveAction(byte[] data)
        {
            if (!PacketCodec.TryDecodeAction(data, out var action, out var matchId, out var connectionId)
                || action.Player != 1)
            {
                return false;
            }

            if (_connectionId == Guid.Empty)
            {
                if (action.Kind != ActionKind.Heartbeat || matchId != Guid.Empty)
                {
                    return false;
                }

                _connectionId = connectionId;
                _playVersion++;
            }

            if (connectionId != _connectionId)
            {
                return false;
            }

            var won = default(DeductionRecord);
            if (action.Kind != ActionKind.Heartbeat)
            {
                if (matchId != _matchId)
                {
                    return false;
                }

                ApplyAction(action);
                won = CheckFinished(View);
            }

            SendView();
            RecordWins(won);
            return true;
        }

        private bool ReceiveView(byte[] data)
        {
            if (!PacketCodec.TryDecodeView(data, out var view, out var matchId, out var sequence,
                    out var connectionId, out var wins)
                || view.Me != 1 || connectionId != _connectionId || sequence <= _viewSequence
                || wins.Crew < _connectionWins.Crew || wins.Impostor < _connectionWins.Impostor)
            {
                return false;
            }

            _viewSequence = sequence;
            var won = new DeductionRecord(wins.Crew - _connectionWins.Crew, wins.Impostor - _connectionWins.Impostor);
            _connectionWins = wins;

            if (matchId != _matchId)
            {
                _matchId = matchId;
                _waitingForMatch = false;
                _outgoing.Clear();
                SetScreen(FlowScreen.Play);
            }

            if (!_waitingForMatch)
            {
                if (_guestView.Phase != view.Phase) { _playVersion++; }
                _guestView = view;
                CheckFinished(view);
            }

            RecordWins(won);
            return true;
        }

        private void SendView()
        {
            if (_connectionId != Guid.Empty)
            {
                _outgoing.Enqueue(PacketCodec.EncodeView(Session.ViewFor(1), _matchId, ++_viewSequence, _connectionId, _connectionWins));
            }
        }

        /// <summary>時刻まで進める。保存の例外は、全ての Tick を終えてから伝わる。</summary>
        public void Advance(double now)
        {
            Advance(now, out var saveError);
            saveError?.Throw();
        }

        /// <summary>保存の例外だけを <paramref name="saveError"/> で返す。ほかの例外はその場で伝わる。</summary>
        public void Advance(double now, out ExceptionDispatchInfo? saveError)
        {
            _frameEnd = now;
            var target = (long)Math.Floor((now - _startTime) * _settings.TickRate);
            var steps = 0;
            while (_tick < target && steps < _settings.MaxTicksPerFrame)
            {
                Step();
                steps++;
            }

            if (_tick < target)
            {
                _startTime += (target - _tick) / (double)_settings.TickRate;
                DrainInputs(TimeOf(_tick), discardPress: true);
            }

            saveError = TakeSaveError();
        }

        /// <summary>1 Tick 進める。保存の例外は、その Tick を終えてから伝わる。</summary>
        public void StepOneTick()
        {
            Step();
            TakeSaveError()?.Throw();
        }

        private void Step()
        {
            DrainInputs(TimeOf(_tick + 1), discardPress: false);

            if (Screen == FlowScreen.Play || (Screen == FlowScreen.Paused && UsesUdp) ||
                (MatchScreen == FlowScreen.Result && Mode == MatchMode.Guest))
            {
                PlayTick();
            }

            // 開始 Tick と連打による延長を含め、実際に待ち終えた Tick 末を使う。
            if (_guardTicks == 1) { _answerSince = TimeOf(_tick + 1); }
            _guardTicks = Math.Max(0, _guardTicks - 1);
            _tick++;
        }

        private void DrainInputs(double boundary, bool discardPress)
        {
            while (_queue.Count > 0 && _queue[0].Time < boundary)
            {
                var input = _queue[0];
                _queue.RemoveAt(0);
                if (input.IsUncertain) { MarkUncertain(input); continue; }
                Apply(input, discardPress &&
                    !(Screen == FlowScreen.RemakeConfirm && CancelsInSkip(input, boundary)));
            }
        }

        public List<FlowEvent> TakeEvents()
        {
            var taken = new List<FlowEvent>(_events);
            _events.Clear();
            return taken;
        }

        private bool Decode(string content, out DeductionRecord record, out string reason)
        {
            var ok = SaveCodec.TryDecode(content, _config, out var crew, out var impostor, out reason);
            record = new DeductionRecord(crew, impostor);
            return ok;
        }

        /// <summary>
        /// まだ足していない勝敗を通算に足して保存する。画面・試合・通信の状態と送るパケットを決めた後に、最後に 1 回だけ呼ぶ。
        /// 合算は例外を出さないので、保存に失敗しても例外が出ても受理済み。やり直しは <see cref="Choose"/> だけで行い、同じ勝敗を渡し直さない。
        /// </summary>
        private void RecordWins(DeductionRecord won)
        {
            if (won.IsEmpty)
            {
                return;
            }

            if (Screen == FlowScreen.RemakeConfirm)
            {
                // 確かめた時と通算が変わるので、古い確認では作り直さない
                SetScreen(_remakeFrom);
            }

            var items = Menu.Count;
            Save(() => _records.Record(won));
            if (Cursor != 0 && items != Menu.Count)
            {
                // 選んでいた位置の項目が別の物に変わった
                Cursor = 0;
                _guardTicks = GuardTicks;
            }

            // 保存できたことは、保存の操作をしたときだけ知らせる
            Outcome = null;
            RenewMenu();
        }

        /// <summary>
        /// 1 回の操作の結末を、表示と出来事に 1 回だけ写す。保存領域の例外は、進行・通信・残りの入力を止めないように持ち越し、
        /// 呼ばれた入口（<see cref="StepOneTick"/>・<see cref="Advance"/>・<see cref="ReceivePacket"/>）の終わりに投げ直す。
        /// </summary>
        private void Save(Action operate)
        {
            try
            {
                operate();
            }
            catch (Exception error)
            {
                _saveError ??= ExceptionDispatchInfo.Capture(error);
            }

            Outcome = _records.Result switch
            {
                RecoveryResult.Saved => Texts.Saved,
                RecoveryResult.Restored => Texts.ReadBack,
                _ => null,
            };
            if (_records.Result is RecoveryResult.Saved or RecoveryResult.Failed)
            {
                _events.Add(_records.Result == RecoveryResult.Saved ? FlowEvent.Saved : FlowEvent.SaveFailed);
            }
        }

        /// <summary>持ち越した保存の例外を取り出す。投げ直すと、元の型とスタックのまま伝わる。</summary>
        private ExceptionDispatchInfo? TakeSaveError()
        {
            var error = _saveError;
            _saveError = null;
            return error;
        }

        /// <summary>保存の項目を選んだ。つくりなおしは、確認の画面を開くだけにする。</summary>
        private void Choose(RecoveryAction action)
        {
            switch (action)
            {
                case RecoveryAction.Retry:
                    Save(_records.Retry);
                    break;
                case RecoveryAction.Reload:
                    Save(_records.Reload);
                    break;
                case RecoveryAction.Remake:
                    _remakeFrom = Screen;
                    SetScreen(FlowScreen.RemakeConfirm);
                    break;
            }

            FinishSaveMenu();
        }

        /// <summary>つくりなおしの確認に答えた。</summary>
        private void Answer(bool remake)
        {
            SetScreen(_remakeFrom);
            if (remake)
            {
                Save(_records.RemakeConfirmed);
            }

            FinishSaveMenu();
        }

        /// <summary>保存の項目を作り直す。続けて押した決定が次の項目に効かないよう、しばらく止める。</summary>
        private void FinishSaveMenu()
        {
            _guardTicks = GuardTicks;
            Cursor = Math.Max(0, Menu.FirstRecovery);
            RenewMenu();
        }

        /// <summary>今の画面のメニュー。描く名前も、選んだ番号の意味も、ここから決める。</summary>
        private RecoveryMenu Menu => Screen switch
        {
            FlowScreen.Title => WithRecovery(Texts.TitleItems, Texts.TitleItems.Length),
            FlowScreen.HowTo => new("戻る"),
            FlowScreen.Paused => new("続ける", "タイトルへ"),
            FlowScreen.Result => WithRecovery(Texts.ResultItems, 1),
            FlowScreen.RemakeConfirm => new(Texts.RemakeItems),
            _ => new(),
        };

        private RecoveryMenu WithRecovery(string[] items, int at) => new(items, at, _records.Available(), Texts.SaveItem);

        /// <summary>
        /// 保存の操作の直後の決定とクリックを、前の項目に向けた連打とみなして捨てるか。押す間が空くまで続ける。
        /// </summary>
        private bool Suppressed()
        {
            if (_guardTicks <= 0)
            {
                return false;
            }

            _guardTicks = GuardTicks;
            return true;
        }

        private static PlayerView EmptyView(int me) => new()
        {
            Me = me,
            Players = new[]
            {
                new PublicPlayer { Id = 0, Alive = true },
                new PublicPlayer { Id = 1, Alive = true },
                new PublicPlayer { Id = 2, Alive = true },
                new PublicPlayer { Id = 3, Alive = true },
            },
            TasksTotal = 9,
        };

        private void PlayTick()
        {
            if (Mode == MatchMode.Guest)
            {
                if (_tick % 30 == 0)
                {
                    SendAction(ActionKind.Heartbeat, 0);
                }

                return;
            }

            if (WaitingForGuest)
            {
                return;
            }

            var before = Session.Phase;
            Session.Advance();
            if (--_aiCooldown <= 0)
            {
                _aiCooldown = AiDecisionIntervalTicks;
                AiAct();
            }

            var view = View;
            if (before != view.Phase) { _playVersion++; }
            if (view.Phase != _lastPhase)
            {
                if (view.Phase == Phase.Meeting)
                {
                    _events.Add(FlowEvent.Meeting);
                }

                _lastPhase = view.Phase;
            }

            var won = CheckFinished(view);
            if (Mode == MatchMode.Host && (view.Finished || _tick % 6 == 0))
            {
                SendView();
            }

            RecordWins(won);
        }

        private void AiAct()
        {
            var crewTaskReady = Session.Phase == Phase.Action && Session.Tick >= _nextAiCrewTaskTick;
            if (crewTaskReady)
            {
                _nextAiCrewTaskTick = Session.Tick + _settings.AiCrewTaskIntervalTicks;
            }

            for (var player = 0; player < 4; player++)
            {
                if (player == MyPlayer || (Mode == MatchMode.Host && player == 1))
                {
                    continue;
                }

                var view = Session.ViewFor(player);
                if (!view.Players[player].Alive || view.Finished)
                {
                    continue;
                }

                var seq = ++_aiSequences[player];
                switch (view.Phase)
                {
                    case Phase.Action:
                        AiActionPhase(player, view, seq, crewTaskReady);
                        break;
                    case Phase.Meeting when _config.MeetingTicks - view.PhaseTicksLeft < AiDecisionIntervalTicks:
                        Session.Apply(new PlayerAction(player, seq, ActionKind.Say, -1));
                        break;
                    case Phase.Voting:
                        if (!view.IHaveVoted)
                        {
                            Session.Apply(new PlayerAction(
                                player, seq, ActionKind.Vote, Suspect(player, view)));
                        }

                        break;
                }
            }
        }

        private void AiActionPhase(int player, PlayerView view, long seq, bool crewTaskReady)
        {
            var myRoom = view.Players[player].Room;
            if (view.IAmImpostor)
            {
                if (view.KillCooldownLeft <= 0)
                {
                    for (var target = 0; target < 4; target++)
                    {
                        if (target != player && view.Players[target].Alive &&
                            view.Players[target].Room == myRoom)
                        {
                            Session.Apply(new PlayerAction(player, seq, ActionKind.Kill, target));
                            return;
                        }
                    }
                }

                Session.Apply(new PlayerAction(
                    player, seq, ActionKind.Move, (int)((_tick / 30 + player) % 6)));
                return;
            }

            foreach (var body in view.Players)
            {
                if (body.HasBody && body.Room == myRoom)
                {
                    Session.Apply(new PlayerAction(player, seq, ActionKind.Report, 0));
                    return;
                }
            }

            if (!crewTaskReady)
            {
                return;
            }

            foreach (var task in view.MyTasks)
            {
                if (!task.Done)
                {
                    Session.Apply(task.Room == myRoom
                        ? new PlayerAction(player, seq, ActionKind.DoTask, 0)
                        : new PlayerAction(player, seq, ActionKind.Move, task.Room));
                    return;
                }
            }
        }

        private int Suspect(int player, PlayerView view)
        {
            // 自分のビューにいる生存者から、試合シードで決まる乱数で選ぶ。
            Span<int> candidates = stackalloc int[4];
            var count = 0;
            foreach (var candidate in view.Players)
            {
                if (candidate.Id != player && candidate.Alive)
                {
                    candidates[count++] = candidate.Id;
                }
            }

            if (count == 0)
            {
                return -1;
            }

            _aiVoteRandom ^= _aiVoteRandom << 13;
            _aiVoteRandom ^= _aiVoteRandom >> 17;
            _aiVoteRandom ^= _aiVoteRandom << 5;
            return candidates[(int)(_aiVoteRandom % (uint)count)];
        }

        // 同一Tickでも先行操作や受信で数字の意味が変わる。メニューや保持の版は変えない。
        private void ApplyAction(PlayerAction action)
        {
            var phase = Session.Phase;
            Session.Apply(action);
            if (Session.Phase != phase) { _playVersion++; }
        }

        private void SendAction(ActionKind kind, int arg)
        {
            var action = new PlayerAction(MyPlayer, ++_actionSequence, kind, arg);
            if (Mode == MatchMode.Guest)
            {
                if (kind == ActionKind.Heartbeat || !_waitingForMatch)
                {
                    _outgoing.Enqueue(PacketCodec.EncodeAction(action, _matchId, _connectionId));
                }
            }
            else
            {
                ApplyAction(action);
            }
        }

        /// <summary>
        /// 決着していたら結果の画面へ移り、通算に足す勝敗を返す。保存は、呼んだ側が送るパケットを作った後に行う。
        /// 結果の画面（そこから開いた確認を含む）では何もしないので、1 試合を 1 回だけ数える。
        /// 参加側は決着では数えず、ホストから届いた累計の差（<see cref="ReceiveView"/>）だけを数える。
        /// </summary>
        private DeductionRecord CheckFinished(PlayerView view)
        {
            if (!view.Finished || MatchScreen == FlowScreen.Result)
            {
                return default;
            }

            var won = Mode == MatchMode.Guest ? default : DeductionRecord.OfMatch(view.CrewWon);
            if (Mode == MatchMode.Host)
            {
                _connectionWins = (_connectionWins.Crew + won.CrewWins, _connectionWins.Impostor + won.ImpostorWins);
            }

            _events.Add(FlowEvent.Goal);
            SetScreen(FlowScreen.Result);
            return won;
        }

        /// <summary>確認の答えとして古い：前の画面で押した、確認が始まる前か、決定なら解禁の前に押した。</summary>
        private bool IsOutdated(Input input) =>
            input.Version != _screenVersion || input.PressedAt < _confirmSince ||
            ((input.IsClick || input.Key == FlowKey.Confirm) && input.PressedAt < _answerSince) ||
            (input.IsClick && input.X != 0 && input.PressedAt <= _unseenUntil);

        /// <summary>曖昧な選択への決定は、取消だったかもしれない。結果が描かれる前に押し始めたクリックで承認しない。</summary>
        private void RefuseEarlierClicks(Input input) =>
            _unseenUntil = Math.Max(Math.Max(input.Time, _frameEnd), _unseenUntil);

        /// <summary>
        /// 飛ばした区間で受けた確認への入力が、取消として成り立つか。つくりなおす答えは成り立たせない。
        /// 方向は動かさずに捨てるので、画面を見て選び直すまで（<see cref="GuardTicks"/> の間に続けた方向も含めて）キーの承認を止める。
        /// </summary>
        private bool CancelsInSkip(Input input, double boundary)
        {
            if (IsOutdated(input) || (!input.IsClick &&
                (!input.Down || _held.Contains((input.Key, input.Source, input.Device)))))
            {
                return false;
            }

            if (!input.IsClick && input.Key is (FlowKey.Up or FlowKey.Down))
            {
                _uncertainAt = boundary + (GuardTicks / (double)_settings.TickRate);
                return false;
            }

            if (input.IsClick) { return _guardTicks <= 0 && input.X == 0; }
            if (input.Key != FlowKey.Confirm) { return input.Key == FlowKey.Back; }
            if (_guardTicks > 0) { return false; }
            if (_uncertainAt.HasValue)
            {
                // 捨てた方向の後の決定は取消だったかもしれない。押している途中のクリックも承認にしない。
                RefuseEarlierClicks(input);
                return false;
            }

            return Cursor == 0;
        }

        private void Apply(Input input, bool discardPress)
        {
            // 受信版が合っても発生時刻が古い押下は保持に入れない。解放は版・時刻を問わず通す。
            if (Screen == FlowScreen.RemakeConfirm && (input.IsClick || input.Down) && IsOutdated(input)) { return; }

            if (input.IsClick)
            {
                if (!discardPress && input.Version == _screenVersion && Screen != FlowScreen.Play &&
                    input.X >= 0 && input.X < Menu.Count && !Suppressed())
                {
                    Cursor = input.X;
                    Activate();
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

            if (discardPress && Screen == FlowScreen.RemakeConfirm) { return; }
            if (!_held.Add(id) || discardPress ||
                _stale.Contains(id) ||
                input.Version != _screenVersion)
            {
                return;
            }

            if (Screen == FlowScreen.Play)
            {
                if (input.Key == FlowKey.Back || input.PlayVersion == _playVersion)
                {
                    PlayKey(input.Key);
                }

                return;
            }

            switch (input.Key)
            {
                case FlowKey.Up:
                case FlowKey.Down:
                    if (Screen == FlowScreen.RemakeConfirm)
                    {
                        _lastDirection = Math.Max(input.Time, _lastDirection);
                        if (input.Time >= _uncertainAt && input.Time > _unseenUntil) { _uncertainAt = null; }
                    }

                    MoveCursor(input.Key == FlowKey.Up ? -1 : 1);
                    break;
                case FlowKey.Confirm:
                    if (Suppressed()) { break; }
                    if (Screen == FlowScreen.RemakeConfirm && Cursor == 1 && _uncertainAt.HasValue)
                    {
                        RefuseEarlierClicks(input);
                        // 戻した結果が描かれる前に押した方向では、選び直したことにしない。
                        _uncertainAt = _unseenUntil;
                        MoveCursor(-1);
                        break;
                    }

                    Activate();
                    break;
                case FlowKey.Back:
                    if (Screen == FlowScreen.HowTo || Screen == FlowScreen.Paused)
                    {
                        SetScreen(Screen == FlowScreen.HowTo ? FlowScreen.Title : FlowScreen.Play);
                        _events.Add(FlowEvent.MenuBack);
                    }
                    else if (Screen == FlowScreen.RemakeConfirm)
                    {
                        Answer(remake: false);
                        _events.Add(FlowEvent.MenuBack);
                    }

                    break;
            }
        }

        private void PlayKey(FlowKey key)
        {
            if ((WaitingForMatch || WaitingForGuest) && key != FlowKey.Back)
            {
                return;
            }

            var view = View;
            switch (key)
            {
                case FlowKey.Back:
                    SetScreen(FlowScreen.Paused);
                    break;
                case FlowKey.Task:
                    SendAction(ActionKind.DoTask, 0);
                    break;
                case FlowKey.Kill:
                    for (var target = 0; target < 4; target++)
                    {
                        if (target != MyPlayer && view.Players[target].Alive &&
                            view.Players[target].Room == view.Players[MyPlayer].Room)
                        {
                            SendAction(ActionKind.Kill, target);
                            break;
                        }
                    }

                    break;
                case FlowKey.Report:
                    SendAction(ActionKind.Report, 0);
                    break;
                case FlowKey.Emergency:
                    SendAction(ActionKind.Emergency, 0);
                    break;
                default:
                    var index = (int)key - (int)FlowKey.Button1;
                    if (index is >= 0 and < 6)
                    {
                        if (view.Phase == Phase.Action)
                        {
                            SendAction(ActionKind.Move, index);
                        }
                        else if (view.Phase == Phase.Meeting && index < 4)
                        {
                            SendAction(ActionKind.Say, index);
                        }
                        else if (view.Phase == Phase.Voting && index < 4)
                        {
                            SendAction(ActionKind.Vote, index);
                        }
                    }

                    break;
            }
        }

        private void MoveCursor(int delta)
        {
            var count = Menu.Count;
            if (count == 0)
            {
                return;
            }

            Cursor = (Cursor + delta + count) % count;
            _events.Add(FlowEvent.MenuMove);
        }

        private void Activate()
        {
            _events.Add(FlowEvent.MenuConfirm);
            var menu = Menu;
            var action = menu.ActionAt(Cursor);
            if (action != RecoveryAction.None)
            {
                Choose(action);
                return;
            }

            var index = menu.BaseIndexAt(Cursor);
            switch (Screen)
            {
                case FlowScreen.Title:
                    if (index == 3)
                    {
                        SetScreen(FlowScreen.HowTo);
                    }
                    else
                    {
                        Mode = index switch
                        {
                            1 => MatchMode.Host,
                            2 => MatchMode.Guest,
                            _ => MatchMode.Virtual,
                        };
                        NetworkAttempt++;
                        TransportNotice = null;
                        _connectionId = Mode == MatchMode.Guest ? Guid.NewGuid() : Guid.Empty;
                        _matchId = Guid.Empty;
                        _viewSequence = 0;
                        _connectionWins = default;
                        StartMatch();
                    }

                    break;
                case FlowScreen.HowTo:
                    SetScreen(FlowScreen.Title);
                    break;
                case FlowScreen.Paused:
                    SetScreen(index == 0 ? FlowScreen.Play : FlowScreen.Title);
                    break;
                case FlowScreen.Result:
                    if (index == 0)
                    {
                        StartMatch();
                    }
                    else
                    {
                        SetScreen(FlowScreen.Title);
                    }

                    break;
                case FlowScreen.RemakeConfirm:
                    Answer(remake: index == 1);
                    break;
            }
        }

        private void StartMatch()
        {
            _outgoing.Clear();
            SetScreen(FlowScreen.Play);
            if (Mode == MatchMode.Guest)
            {
                _guestView = EmptyView(1);
                _waitingForMatch = true;
                SendAction(ActionKind.Heartbeat, 0);
                return;
            }

            _seed++;
            Session = new DeductionSession(_config, _seed);
            _aiVoteRandom = unchecked(((uint)_seed * 2654435761u) + 0x9e3779b9u) | 1u;
            _lastPhase = Phase.Action;
            _aiCooldown = 0;
            _nextAiCrewTaskTick = 0;
            Array.Clear(_aiSequences, 0, _aiSequences.Length);
            if (Mode == MatchMode.Host)
            {
                _matchId = Guid.NewGuid();
                SendView();
            }
        }

        private void SetScreen(FlowScreen screen)
        {
            if (Screen == FlowScreen.RemakeConfirm)
            {
                // 受信で閉じたときも、確認に向けた決定を次の画面の項目に効かせない
                _guardTicks = GuardTicks;
            }

            Screen = screen;
            Cursor = 0;
            Outcome = null;
            RenewMenu();
        }

        /// <summary>画面か項目の意味が変わった。前に押した入力は効かせず、押したままのキーは押し直しを求める。</summary>
        private void RenewMenu()
        {
            Notice = Screen switch
            {
                FlowScreen.Title or FlowScreen.Result =>
                    Texts.SaveNotice(HasUnsaved, _records.WriteFailure, _records.ReadFailure),
                FlowScreen.RemakeConfirm => null,
                _ => Texts.ShortSaveNotice(HasUnsaved, IsProtected),
            };
            // 項目の意味が替わった Tick の末から次の操作を受け付ける。
            if (Screen == FlowScreen.RemakeConfirm) { _confirmSince = TimeOf(_tick + 1); }
            _uncertainAt = null;
            _lastDirection = double.MinValue;
            _screenVersion++;
            foreach (var held in _held)
            {
                _stale.Add(held);
            }
        }

        private void SortQueue() => _queue.Sort((a, b) =>
        {
            var byTime = a.Time.CompareTo(b.Time);
            return byTime != 0 ? byTime : a.Seq.CompareTo(b.Seq);
        });

        private struct Input
        {
            public double Time;
            public double PressedAt;
            public FlowKey Key;
            public bool Down;
            public int Source;
            public long Device;
            public bool IsUncertain;
            public int X;
            public int Version;
            public long PlayVersion;
            public long Seq;
            public bool IsClick;
        }
    }
}
