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
        SyncFailed,
        RemakeConfirm,
    }

    public enum FlowKey
    {
        Up,
        Down,
        Confirm,
        Back,
    }

    public enum FlowEvent
    {
        MenuMove,
        MenuConfirm,
        MenuBack,
        Score,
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

    /// <summary>
    /// 画面遷移と対戦の進行。仮想相手モードは疑似回線越しに2つのセッションを進め、
    /// ホスト／参加モードは Unity 層の UDP とパケットをやり取りする。
    /// </summary>
    public sealed class RallyFlow
    {
        /// <summary>保存の項目を選んだ後、決定とクリックを受け付けない Tick。</summary>
        public const int GuardTicks = 30;

        private readonly PongConfig _config;
        private readonly FlowSettings _settings;
        private readonly TallyRecovery<RallyRecord> _records;
        private readonly List<Input> _queue = new();
        private readonly List<FlowEvent> _events = new();
        private readonly HashSet<(FlowKey Key, int Source, long Device)> _held = new();
        private readonly HashSet<(FlowKey Key, int Source, long Device)> _stale = new();
        private const int TimeoutTicks = 300;
        private byte[]? _outgoing;
        private long _lastSendTick = -1;
        private long _lastReceiveTick;
        private long _finishWaitTick;
        private long _joinId;
        private (long Tick, uint Hash)? _localFinish;
        private (long Tick, uint Hash)? _remoteFinish;
        private double _startTime;
        private long _tick;
        private int _screenVersion;
        private double? _uncertainAt;
        private double _lastDirection = double.MinValue;
        private double _confirmSince = double.MinValue;
        private double _answerSince = double.MinValue;

        /// <summary>今の <see cref="Advance(double)"/> の終わり。ここまでの結果は、まだ描かれていない。</summary>
        private double _frameEnd = double.MinValue;

        /// <summary>この時刻までに押し始めた承認のクリックは、曖昧な決定の結果を見ずに押したものとして効かせない。</summary>
        private double _unseenUntil = double.MinValue;
        private long _inputSeq;
        private int _menuHeldDirection;
        private int _menuRepeatTick;
        private int _seed;
        private bool _connected;
        private byte[]? _lastPacket;
        private (long Tick, uint Hash)? _pendingHash;
        private RollbackSession? _opponent;
        private SimulatedLink? _toOpponent;
        private SimulatedLink? _toMe;
        private int _lastLeftScore;
        private int _lastRightScore;
        private bool _transportClosed;
        private int _guardTicks;
        private FlowScreen _remakeFrom;
        private ExceptionDispatchInfo? _saveError;

        public RallyFlow(PongConfig config, FlowSettings settings, ISaveStore store, int initialSeed = 2026)
        {
            config.Validate();
            settings.Validate();
            _config = config.Copy();
            _settings = settings.Copy();
            _records = new TallyRecovery<RallyRecord>(new TallySave<RallyRecord>(
                store, default, Encode, Decode, RallyRecord.Merge));
            _seed = initialSeed;
            Session = new RollbackSession(config, _seed, 0);
            RenewMenu();
        }

        public FlowScreen Screen { get; private set; } = FlowScreen.Title;

        public int Cursor { get; private set; }

        public MatchMode Mode { get; private set; } = MatchMode.Virtual;

        public long NetworkAttempt { get; private set; }

        public long NetworkSessionId { get; private set; }

        /// <summary>試合から見た画面。つくりなおしの確認は、開いた画面の上に出ているだけとみなす。</summary>
        private FlowScreen MatchScreen => Screen == FlowScreen.RemakeConfirm ? _remakeFrom : Screen;

        public bool UsesUdp => !_transportClosed && Mode != MatchMode.Virtual &&
            MatchScreen is FlowScreen.Play or FlowScreen.Paused or FlowScreen.Result;

        public RollbackSession Session { get; private set; }

        /// <summary>
        /// 次に始める対戦に使う疑似回線の設定の写し。記録になければ既定値。
        /// 記録を後から読めたときは次の対戦から効き、進行中の対戦の回線は変わらない。
        /// </summary>
        public LinkSettings Link => LinkOf(_records.Total);

        public int Wins => _records.Total.Wins;

        public int Losses => _records.Total.Losses;

        /// <summary>書けたと確かめていない成績がある。</summary>
        public bool HasUnsaved => _records.HasUnsaved;

        /// <summary>元の記録を読めていない。<see cref="Wins"/> と <see cref="Losses"/> は今回の起動ぶんだけになる。</summary>
        public bool IsProtected => _records.ReadFailure != null;

        public int HashComparisons { get; private set; }

        public bool HashMismatch { get; private set; }

        /// <summary>未保存・保存の失敗の案内。画面か保存の状態が変わったときだけ作り直す。</summary>
        public string? Notice { get; private set; }

        /// <summary>接続の状況と、同期・通信に失敗した理由。保存の案内とは別に出す。タイトルへ戻ると消える。</summary>
        public string? MatchNotice { get; private set; }

        /// <summary>この画面で行った保存・読み直しに成功した知らせ。画面を移ると消える（成功すると、保存の項目はなくなる）。</summary>
        public string? Outcome { get; private set; }

        /// <summary>画面か項目が変わるたびに進む版。</summary>
        public int MenuVersion => _screenVersion;
        public bool InConfirm => Screen == FlowScreen.RemakeConfirm;

        public long Tick => _tick;

        public PongConfig Config => _config.Copy();

        public bool Won => Session.State.Finished && Session.State.Winner == Session.LocalPlayer;

        /// <summary>今の画面の項目。毎回作るので、描く側は <see cref="MenuVersion"/> が変わったときだけ取る。</summary>
        public string[] CurrentItems => Menu.Items;

        public void Start(double now)
        {
            // 旧時計の押下・予約・リピートを新しい時刻で再生しない。
            ResetInput();
            _uncertainAt = null;
            _lastDirection = double.MinValue;
            _startTime = now;
            _tick = 0;
            // 手動進行から実時計へ切り替えたとき、旧時計の秒を持ち越さない。
            _confirmSince = InConfirm ? now : double.MinValue;
            _answerSince = double.MinValue;
            _frameEnd = double.MinValue;
            _unseenUntil = double.MinValue;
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

        /// <summary>メニューの項目のクリック。<paramref name="menuVersion"/> は、その項目を描いた時の <see cref="MenuVersion"/>。</summary>
        public void MenuClick(double time, int menuVersion, int index) =>
            MenuClick(time, menuVersion, index, time);

        // 成立時刻で並べ、押下時刻は確認への回答資格だけに使う。
        public void MenuClick(double time, int menuVersion, int index, double pressedAt)
        {
            _queue.Add(new Input
            {
                Time = time,
                PressedAt = pressedAt,
                Kind = InputKind.MenuClick,
                X = index,
                Version = menuVersion,
                Seq = _inputSeq++,
            });
            SortQueue();
        }

        /// <summary>購読停止時に入力だけを破棄する。試合・通信・保存と確認の待ち時間は維持する。</summary>
        public void ResetInput()
        {
            // 同じ確認が残る間は、捨てる入力に含まれる選択の不確かさだけを引き継ぐ。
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

            if (Mode == MatchMode.Virtual && Screen == FlowScreen.Play)
            {
                SetScreen(FlowScreen.Paused);
            }
        }

        public void DropPendingClicks() =>
            _queue.RemoveAll(input => input.Kind == InputKind.MenuClick);

        /// <summary>最新の入力パケットだけを送る。最終パケットは相手の照合に使うため再送する。</summary>
        public List<byte[]> TakeOutgoing()
        {
            var packet = _outgoing;
            _outgoing = null;
            if (packet == null && MatchScreen == FlowScreen.Result && _lastSendTick != _tick)
            {
                packet = _lastPacket;
            }

            _lastSendTick = _tick;
            return packet == null ? new List<byte[]>() : new List<byte[]> { packet };
        }

        /// <summary>UDP で受けたパケットを当てる。接続要求への応答は送信元へ直接返す。</summary>
        public bool ReceivePacket(byte[] data, out byte[]? reply)
        {
            reply = null;
            if (!UsesUdp || !PacketCodec.TryDecode(data, out var packet) || packet == null ||
                packet.JoinId == 0)
            {
                return false;
            }

            if (Mode == MatchMode.Host && !_connected && packet.Kind == PacketKind.Join &&
                packet.SessionId == 0)
            {
                reply = PacketCodec.Encode(new InputPacket
                {
                    Kind = PacketKind.Offer,
                    Seed = _seed,
                    SessionId = NetworkSessionId,
                    JoinId = packet.JoinId,
                });
                return false;
            }

            if (Mode == MatchMode.Guest && !_connected && packet.Kind == PacketKind.Offer &&
                packet.JoinId == _joinId && packet.SessionId != 0)
            {
                NetworkSessionId = packet.SessionId;
                _seed = packet.Seed;
                Session = new RollbackSession(_config, _seed, 1);
                _connected = true;
                _lastReceiveTick = _tick;
                MatchNotice = null;
                return true;
            }

            if (packet.Kind != PacketKind.Input || packet.SessionId != NetworkSessionId ||
                NetworkSessionId == 0 || packet.Seed != _seed ||
                ((Mode == MatchMode.Guest || _connected) && packet.JoinId != _joinId))
            {
                return false;
            }

            _joinId = packet.JoinId;
            _connected = true;
            _lastReceiveTick = _tick;
            if (MatchScreen != FlowScreen.Result)
            {
                MatchNotice = null;
                ApplyPacket(packet);
                if (packet.FinishTick >= 0)
                {
                    _remoteFinish = (packet.FinishTick, packet.FinishHash);
                }

                CheckSyncFailure();
            }

            return true;
        }

        public void FailTransport(string reason)
        {
            if (UsesUdp && MatchScreen != FlowScreen.Result)
            {
                FailMatch(reason);
            }

            _transportClosed = true;
        }

        /// <summary>時刻まで進める。保存の例外は、全ての Tick を終えてから伝わる。</summary>
        public void Advance(double now)
        {
            Advance(now, out var saveError);
            saveError?.Throw();
        }

        /// <summary>
        /// 保存の例外だけを <paramref name="saveError"/> で返す。返ったときは、続けて送受信と描画をしてよい。
        /// ほかの例外（同期・進行など）は、状態が整っているとは限らないので、その場で伝わる。
        /// </summary>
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
                var skip = target - _tick;
                var cutoff = TimeOf(target);
                var dropped = 0;
                while (dropped < _queue.Count && _queue[dropped].Time < cutoff)
                {
                    var input = _queue[dropped++];
                    if (input.Kind == InputKind.UncertainDirection) { MarkUncertain(input); continue; }
                    if (InConfirm && CancelsInSkip(input, cutoff)) { Apply(input); continue; }
                    if (input.Kind == InputKind.Key)
                    {
                        // 省略区間で押した方向が別のキーのリピートを引き継がないようにする。
                        if (TrackKey(input) && InConfirm)
                        {
                            _stale.Add((input.Key, input.Source, input.Device));
                        }
                    }
                }

                _queue.RemoveRange(0, dropped);
                _menuHeldDirection = 0;
                _startTime += skip / (double)_settings.TickRate;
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
            var tickEnd = TimeOf(_tick + 1);
            while (_queue.Count > 0 && _queue[0].Time < tickEnd)
            {
                var input = _queue[0];
                _queue.RemoveAt(0);
                if (input.Kind == InputKind.UncertainDirection) { MarkUncertain(input); continue; }
                Apply(input);
            }

            if (Screen == FlowScreen.Play)
            {
                PlayTick();
            }
            else
            {
                MenuRepeat();
                if (Screen == FlowScreen.Paused && UsesUdp)
                {
                    PlayTick();
                }
            }

            // 開いた Tick も数え、省略した Tick は数えない。連打で延びた場合も実行末を使う。
            if (InConfirm && _guardTicks == 1) { _answerSince = tickEnd; }
            _guardTicks = Math.Max(0, _guardTicks - 1);
            _tick++;
        }

        public List<FlowEvent> TakeEvents()
        {
            var taken = new List<FlowEvent>(_events);
            _events.Clear();
            return taken;
        }

        private static LinkSettings LinkOf(RallyRecord record) => record.Link?.ToSettings() ?? new LinkSettings();

        private string Encode(RallyRecord record) =>
            SaveCodec.Encode(_config, record.Wins, record.Losses, LinkOf(record));

        private bool Decode(string content, out RallyRecord record, out string reason)
        {
            var ok = SaveCodec.TryDecode(content, _config, out var wins, out var losses, out var link, out reason);
            record = ok ? new RallyRecord(wins, losses, LinkValue.Of(link!)) : default;
            return ok;
        }

        /// <summary>
        /// 1 回の操作の結末を、表示と出来事に 1 回だけ写す。保存領域の例外は、残りの Tick・通信・描画を止めないように持ち越し、
        /// 呼ばれた入口（<see cref="StepOneTick()"/>・<see cref="Advance(double)"/>）の終わりに投げ直す。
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
                    _confirmSince = Math.Max(_confirmSince, TimeOf(_tick + 1));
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
            FlowScreen.HowTo => new(Texts.HowToItems),
            FlowScreen.Paused => new(Texts.PauseItems),
            FlowScreen.Result => WithRecovery(Texts.ResultItems, Texts.ResultItems.Length),
            FlowScreen.SyncFailed => new(Texts.ResultItems),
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

        private void PlayTick()
        {
            if ((Mode == MatchMode.Guest || (Mode == MatchMode.Host && _connected)) &&
                _tick - _lastReceiveTick >= TimeoutTicks)
            {
                FailMatch("通信がタイムアウトしました。");
                return;
            }

            if (!_connected)
            {
                if (Mode == MatchMode.Guest)
                {
                    _outgoing = PacketCodec.Encode(new InputPacket { Kind = PacketKind.Join, JoinId = _joinId });
                }

                return;
            }

            if (_localFinish == null || Mode == MatchMode.Virtual)
            {
                var localInput = Screen == FlowScreen.Play
                    ? (IsHeld(FlowKey.Up) ? 1 : 0) - (IsHeld(FlowKey.Down) ? 1 : 0)
                    : 0;
                Session.Advance(localInput);
                CheckPendingHash();
            }

            if (_opponent != null && _toOpponent != null && _toMe != null)
            {
                _toOpponent.Send(_tick, MakePacket(Session));
                _opponent.Advance(VirtualOpponent.Decide(_opponent.State, 1, 200));
                _toMe.Send(_tick, MakePacket(_opponent));
                foreach (var delivered in _toOpponent.Poll(_tick))
                {
                    ApplyTo(_opponent, delivered);
                }

                foreach (var delivered in _toMe.Poll(_tick))
                {
                    ApplyPacket(delivered);
                }
            }

            CheckSyncFailure();
            if (Screen == FlowScreen.SyncFailed)
            {
                return;
            }

            if (Session.TryGetState(Session.ConfirmedStateTick, out var confirmed) &&
                (confirmed.LeftScore != _lastLeftScore || confirmed.RightScore != _lastRightScore))
            {
                _lastLeftScore = confirmed.LeftScore;
                _lastRightScore = confirmed.RightScore;
                _events.Add(FlowEvent.Score);
            }

            if (Session.ConfirmedFinished && !_localFinish.HasValue)
            {
                var finishTick = Session.State.FinishTick;
                var hash = Session.HashAt(finishTick);
                if (!hash.HasValue)
                {
                    FailMatch("最終状態が履歴の範囲を越えました。");
                    return;
                }

                _localFinish = (finishTick, hash.Value);
                _finishWaitTick = _tick;
            }

            if (Mode != MatchMode.Virtual)
            {
                _lastPacket = PacketCodec.Encode(MakePacket(Session));
                _outgoing = _lastPacket;
            }

            CheckFinish();
        }

        private void CheckSyncFailure()
        {
            if (HashMismatch)
            {
                FailMatch("状態ハッシュが一致しません。");
                return;
            }

            var failed = Session.FailedInputTick ?? _opponent?.FailedInputTick;
            if (failed.HasValue)
            {
                FailMatch($"Tick {failed.Value} の入力を復元できません。");
                return;
            }

            if (InputGapExceeded(Session) || (_opponent != null && InputGapExceeded(_opponent)))
            {
                FailMatch("未着の入力が巻き戻し範囲を越えました。");
            }
        }

        private bool InputGapExceeded(RollbackSession session) =>
            session.CurrentTick - session.ConfirmedStateTick > _config.SnapshotCapacity;

        /// <summary>
        /// 双方の最終 Tick とハッシュが一致したときだけ、結果の画面へ移って 1 回だけ数える。
        /// 保存は、画面・出来事・送るパケットを全て決めた後の最後に行う。合算は例外を出さないので、
        /// 保存に失敗しても例外が出ても受理済みで、やり直しは <see cref="Choose"/> だけで行う。
        /// </summary>
        private void CheckFinish()
        {
            if (_localFinish is not { } local)
            {
                return;
            }

            var remote = _remoteFinish;
            if (_opponent is { ConfirmedFinished: true } opponent)
            {
                var tick = opponent.State.FinishTick;
                var hash = opponent.HashAt(tick);
                if (!hash.HasValue)
                {
                    FailMatch("相手の最終状態が履歴の範囲を越えました。");
                    return;
                }

                remote = (tick, hash.Value);
            }

            if (!remote.HasValue)
            {
                if (_tick - _finishWaitTick >= TimeoutTicks)
                {
                    FailMatch("相手の最終ハッシュを確認できません。");
                }

                return;
            }

            HashComparisons++;
            if (remote.Value != local)
            {
                HashMismatch = true;
                FailMatch("最終状態のハッシュまたは Tick が一致しません。");
                return;
            }

            _events.Add(FlowEvent.Goal);
            SetScreen(FlowScreen.Result);
            var won = Won;
            Save(() => _records.Record(RallyRecord.OfMatch(won)));

            // 保存できたことは、保存の操作をしたときだけ知らせる
            Outcome = null;
            RenewMenu();
        }

        private void FailMatch(string reason)
        {
            MatchNotice = Texts.MatchFailure(reason);
            _outgoing = null;
            _lastPacket = null;
            SetScreen(FlowScreen.SyncFailed);
        }

        private InputPacket MakePacket(RollbackSession session)
        {
            var packet = new InputPacket { Seed = _seed, SessionId = NetworkSessionId, JoinId = _joinId };
            packet.Inputs.AddRange(session.RecentLocalInputs(PacketCodec.InputLimit));
            if (Mode != MatchMode.Virtual && _localFinish is { } finish)
            {
                packet.FinishTick = finish.Tick;
                packet.FinishHash = finish.Hash;
            }
            if (session.CurrentTick % 30 == 0)
            {
                var tick = session.ConfirmedStateTick;
                var hash = session.HashAt(tick);
                if (hash.HasValue)
                {
                    packet.HashTick = tick;
                    packet.Hash = hash.Value;
                }
            }

            return packet;
        }

        private void ApplyPacket(InputPacket packet)
        {
            ApplyTo(Session, packet);
            if (packet.HashTick >= 0 && packet.HashTick <= Session.CurrentTick + _config.SnapshotCapacity &&
                (!_pendingHash.HasValue || packet.HashTick < _pendingHash.Value.Tick))
            {
                _pendingHash = (packet.HashTick, packet.Hash);
            }

            CheckPendingHash();
        }

        private void CheckPendingHash()
        {
            if (_pendingHash is { } pending && Session.ConfirmedStateTick >= pending.Tick)
            {
                CompareHash(pending.Tick, pending.Hash);
                _pendingHash = null;
            }
        }

        private void CompareHash(long tick, uint? remote)
        {
            var local = Session.HashAt(tick);
            if (local.HasValue && remote.HasValue)
            {
                HashComparisons++;
                HashMismatch |= local.Value != remote.Value;
            }
        }

        private static void ApplyTo(RollbackSession session, InputPacket packet)
        {
            foreach (var (tick, input) in packet.Inputs)
            {
                session.ReceiveRemote(tick, input);
            }
        }

        private void StartMatch(MatchMode mode)
        {
            Mode = mode;
            NetworkAttempt++;
            _transportClosed = false;
            if (mode != MatchMode.Guest)
            {
                _seed++;
                if (_seed == 0)
                {
                    _seed++;
                }
            }

            _connected = mode == MatchMode.Virtual;
            NetworkSessionId = mode == MatchMode.Host ? NewConnectionId() : 0;
            _joinId = mode == MatchMode.Guest ? NewConnectionId() : 0;
            _localFinish = null;
            _remoteFinish = null;
            _lastReceiveTick = _tick;
            _lastPacket = null;
            _pendingHash = null;
            _outgoing = null;
            var localPlayer = mode == MatchMode.Guest ? 1 : 0;
            Session = new RollbackSession(_config, _seed, localPlayer);
            _opponent = mode == MatchMode.Virtual
                ? new RollbackSession(_config, _seed, 1)
                : null;
            var link = Link;
            _toOpponent = new SimulatedLink(link, _seed);
            _toMe = new SimulatedLink(link, _seed + 1);
            _lastLeftScore = 0;
            _lastRightScore = 0;
            HashMismatch = false;
            HashComparisons = 0;
            MatchNotice = mode switch
            {
                MatchMode.Host => "UDP 待ち受け中。相手の参加を待っています。",
                MatchMode.Guest => "UDP 接続中…",
                _ => null,
            };
            SetScreen(FlowScreen.Play);
        }

        private static long NewConnectionId() => BitConverter.ToInt64(Guid.NewGuid().ToByteArray(), 0) | 1;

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

        // 確認を開いた Tick 末を含める。同時刻でも、登録済みの押下は版で区別する。
        private bool CurrentPress(Input input)
        {
            if (input.Version != _screenVersion) { return false; }
            if (!InConfirm) { return true; }
            var click = input.Kind == InputKind.MenuClick;
            var answer = click || input.Key == FlowKey.Confirm;
            return input.PressedAt >= _confirmSince && (!answer || input.PressedAt >= _answerSince) &&
                (!click || input.X == 0 || input.PressedAt > _unseenUntil);
        }

        /// <summary>確認中、短押しか保持の再通知か特定できない方向を記録する。</summary>
        public void UncertainDirection(double time)
        {
            if (double.IsFinite(time) && InConfirm && time >= _confirmSince)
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

        // 決定を挟む複数の通知を登録時にまとめない。省略区間でも選択の不確かさは残す。
        private void MarkUncertain(Input input)
        {
            if (input.Version == _screenVersion && input.Time >= _lastDirection)
            {
                _uncertainAt = Math.Max(input.Time, _uncertainAt ?? input.Time);
            }
        }

        /// <summary>曖昧な選択への決定は、取消だったかもしれない。結果が描かれる前に押し始めたクリックで承認しない。</summary>
        private void RefuseEarlierClicks(Input input) =>
            _unseenUntil = Math.Max(Math.Max(input.Time, _frameEnd), _unseenUntil);

        /// <summary>
        /// 飛ばした区間で受けた確認への入力が、取消として成り立つか。つくりなおす答えは成り立たせない。
        /// 方向は動かさずに捨てるので、画面を見て選び直すまで（<see cref="GuardTicks"/> の間に続けた方向も含めて）キーの承認を止める。
        /// </summary>
        private bool CancelsInSkip(Input input, double boundary)
        {
            if (!CurrentPress(input) || (input.Kind == InputKind.Key &&
                (!input.Down || _held.Contains((input.Key, input.Source, input.Device)))))
            {
                return false;
            }

            if (input.Kind == InputKind.Key && input.Key is (FlowKey.Up or FlowKey.Down))
            {
                _uncertainAt = boundary + (GuardTicks / (double)_settings.TickRate);
                return false;
            }

            if (input.Kind == InputKind.MenuClick) { return _guardTicks <= 0 && input.X == 0; }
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

        private void Apply(Input input)
        {
            if (input.Kind == InputKind.MenuClick)
            {
                if (Screen != FlowScreen.Play && CurrentPress(input) &&
                    input.X >= 0 && input.X < Menu.Count && !Suppressed())
                {
                    Cursor = input.X;
                    ConfirmMenu();
                }

                return;
            }

            if (!TrackKey(input))
            {
                return;
            }

            if (Screen == FlowScreen.Play)
            {
                if (input.Key == FlowKey.Back)
                {
                    SetScreen(FlowScreen.Paused);
                }
            }
            else
            {
                switch (input.Key)
                {
                    case FlowKey.Up:
                    case FlowKey.Down:
                        if (InConfirm)
                        {
                            _lastDirection = Math.Max(input.Time, _lastDirection);
                            if (input.Time >= _uncertainAt && input.Time > _unseenUntil) { _uncertainAt = null; }
                        }

                        _menuHeldDirection = input.Key == FlowKey.Up ? -1 : 1;
                        MoveCursor(_menuHeldDirection);
                        break;
                    case FlowKey.Confirm:
                        if (Suppressed()) { break; }
                        if (InConfirm && Cursor == 1 && _uncertainAt.HasValue)
                        {
                            // 取消と明示クリックには介入せず、曖昧なキー選択だけやり直す。
                            RefuseEarlierClicks(input);
                            // 戻した結果が描かれる前に押した方向では、選び直したことにしない。
                            _uncertainAt = _unseenUntil;
                            MoveCursor(-1);
                            break;
                        }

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
                        else if (Screen == FlowScreen.RemakeConfirm)
                        {
                            Answer(remake: false);
                            _events.Add(FlowEvent.MenuBack);
                        }

                        break;
                }
            }
        }

        private bool TrackKey(Input input)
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

            if (!CurrentPress(input))
            {
                _stale.Add(id);
                return false;
            }

            return true;
        }

        private void MoveCursor(int delta)
        {
            var count = Menu.Count;
            if (count == 0)
            {
                return;
            }

            Cursor = (Cursor + delta + count) % count;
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
                var count = Menu.Count;
                if (count > 0)
                {
                    Cursor = (Cursor + _menuHeldDirection + count) % count;
                    _events.Add(FlowEvent.MenuMove);
                }
            }
        }

        private void ConfirmMenu()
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
                        StartMatch((MatchMode)index);
                    }

                    break;
                case FlowScreen.HowTo:
                    SetScreen(FlowScreen.Title);
                    break;
                case FlowScreen.Paused:
                    if (index == 0)
                    {
                        SetScreen(FlowScreen.Play);
                    }
                    else
                    {
                        SetScreen(FlowScreen.Title);
                    }

                    break;
                case FlowScreen.Result:
                case FlowScreen.SyncFailed:
                    if (index == 0)
                    {
                        StartMatch(Mode);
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

        private void SetScreen(FlowScreen screen)
        {
            Screen = screen;
            if (screen == FlowScreen.Title)
            {
                MatchNotice = null;
            }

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
            _screenVersion++;
            _uncertainAt = null;
            _lastDirection = double.MinValue;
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
            Key,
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
