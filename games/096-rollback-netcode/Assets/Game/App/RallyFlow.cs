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
        SyncFailed,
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
        private readonly PongConfig _config;
        private readonly FlowSettings _settings;
        private readonly ISaveStore _store;
        private readonly string? _saveReadNotice;
        private readonly List<Input> _queue = new();
        private readonly List<FlowEvent> _events = new();
        private readonly HashSet<(FlowKey Key, int Source)> _held = new();
        private readonly HashSet<(FlowKey Key, int Source)> _stale = new();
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
        private bool _savePending;
        private bool _transportClosed;

        public RallyFlow(PongConfig config, FlowSettings settings, ISaveStore store, int initialSeed = 2026)
        {
            config.Validate();
            settings.Validate();
            _config = config.Copy();
            _settings = settings.Copy();
            _store = store ?? throw new ArgumentNullException(nameof(store));
            Link = new LinkSettings();
            var read = store.TryRead(out var content, out var failure);
            if (read == SaveReadStatus.Loaded)
            {
                if (SaveCodec.TryDecode(content, config, out var wins, out var losses, out var link, out failure))
                {
                    Wins = wins;
                    Losses = losses;
                    Link = link!;
                }
                else
                {
                    read = SaveReadStatus.Failed;
                }
            }

            if (read == SaveReadStatus.Failed)
            {
                _saveReadNotice = $"成績を読み込めませんでした：{failure} この起動中は上書きしません。";
                Notice = _saveReadNotice;
            }

            _seed = initialSeed;
            Session = new RollbackSession(config, _seed, 0);
        }

        public FlowScreen Screen { get; private set; } = FlowScreen.Title;

        public int Cursor { get; private set; }

        public MatchMode Mode { get; private set; } = MatchMode.Virtual;

        public long NetworkAttempt { get; private set; }

        public long NetworkSessionId { get; private set; }

        public bool UsesUdp => !_transportClosed && Mode != MatchMode.Virtual &&
            Screen is FlowScreen.Play or FlowScreen.Paused or FlowScreen.Result;

        public RollbackSession Session { get; private set; }

        public LinkSettings Link { get; private set; }

        public int Wins { get; private set; }

        public int Losses { get; private set; }

        public int HashComparisons { get; private set; }

        public bool HashMismatch { get; private set; }

        public string? Notice { get; private set; }

        public long Tick => _tick;

        public PongConfig Config => _config.Copy();

        public bool Won => Session.State.Finished && Session.State.Winner == Session.LocalPlayer;

        public string[] CurrentItems => Screen switch
        {
            FlowScreen.Title => Texts.TitleItems,
            FlowScreen.HowTo => Texts.HowToItems,
            FlowScreen.Paused => Texts.PauseItems,
            FlowScreen.Result when _savePending => new[] { "再戦", "タイトルへ", "保存を再試行" },
            FlowScreen.Result or FlowScreen.SyncFailed => Texts.ResultItems,
            _ => Array.Empty<string>(),
        };

        public void Start(double now)
        {
            _startTime = now;
            _tick = 0;
        }

        public double TimeOf(long tick) => _startTime + (tick / (double)_settings.TickRate);

        public void Key(double time, FlowKey key, bool down, int source = 0)
        {
            _queue.Add(new Input
            {
                Time = time,
                Kind = InputKind.Key,
                Key = key,
                Down = down,
                Source = source,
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

        public void FocusLost()
        {
            _queue.Clear();
            _held.Clear();
            _stale.Clear();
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
            if (packet == null && Screen == FlowScreen.Result && _lastSendTick != _tick)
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
                Notice = null;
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
            if (Screen != FlowScreen.Result)
            {
                Notice = null;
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
            if (UsesUdp && Screen != FlowScreen.Result)
            {
                FailMatch(reason);
            }

            _transportClosed = true;
        }

        public void Advance(double now)
        {
            var target = (long)Math.Floor((now - _startTime) * _settings.TickRate);
            var steps = 0;
            while (_tick < target && steps < _settings.MaxTicksPerFrame)
            {
                StepOneTick();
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
                    if (input.Kind == InputKind.Key)
                    {
                        TrackKey(input);
                    }
                }

                _queue.RemoveRange(0, dropped);
                _menuHeldDirection = 0;
                _startTime += skip / (double)_settings.TickRate;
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

            _tick++;
        }

        public List<FlowEvent> TakeEvents()
        {
            var taken = new List<FlowEvent>(_events);
            _events.Clear();
            return taken;
        }

        private bool SaveNow()
        {
            if (_saveReadNotice != null)
            {
                Notice = _saveReadNotice;
                _events.Add(FlowEvent.SaveFailed);
                return false;
            }

            if (!_store.TryWrite(SaveCodec.Encode(_config, Wins, Losses, Link), out var failure))
            {
                _savePending = true;
                Notice = $"保存できませんでした：{failure}";
                _events.Add(FlowEvent.SaveFailed);
                return false;
            }

            if (_savePending)
            {
                _savePending = false;
                Notice = null;
            }

            _events.Add(FlowEvent.Saved);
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

            if (Won)
            {
                Wins = Math.Min(SaveCodec.MaxResults, Wins + 1);
            }
            else
            {
                Losses = Math.Min(SaveCodec.MaxResults, Losses + 1);
            }

            _events.Add(FlowEvent.Goal);
            SaveNow();
            SetScreen(FlowScreen.Result);
        }

        private void FailMatch(string reason)
        {
            Notice = reason;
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
            _toOpponent = new SimulatedLink(Link, _seed);
            _toMe = new SimulatedLink(Link, _seed + 1);
            _lastLeftScore = 0;
            _lastRightScore = 0;
            HashMismatch = false;
            HashComparisons = 0;
            Notice = mode switch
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
            foreach (var (heldKey, source) in _held)
            {
                if (heldKey == key && !_stale.Contains((heldKey, source)))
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

        private void Apply(Input input)
        {
            if (input.Kind == InputKind.MenuClick)
            {
                if (Screen != FlowScreen.Play && input.Version == _screenVersion &&
                    input.X >= 0 && input.X < CurrentItems.Length)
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
                            SetScreen(FlowScreen.Play);
                            _events.Add(FlowEvent.MenuBack);
                        }

                        break;
                }
            }
        }

        private bool TrackKey(Input input)
        {
            var id = (input.Key, input.Source);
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

            if (input.Version != _screenVersion)
            {
                _stale.Add(id);
                return false;
            }

            return true;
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
                    if (Cursor == 3)
                    {
                        SetScreen(FlowScreen.HowTo);
                    }
                    else
                    {
                        StartMatch((MatchMode)Cursor);
                    }

                    break;
                case FlowScreen.HowTo:
                    SetScreen(FlowScreen.Title);
                    break;
                case FlowScreen.Paused:
                    if (Cursor == 0)
                    {
                        SetScreen(FlowScreen.Play);
                    }
                    else
                    {
                        SetScreen(FlowScreen.Title);
                    }

                    break;
                case FlowScreen.Result when Cursor == 2 && _savePending:
                    if (SaveNow())
                    {
                        Cursor = 0;
                    }

                    break;
                case FlowScreen.Result:
                case FlowScreen.SyncFailed:
                    if (Cursor == 0)
                    {
                        StartMatch(Mode);
                    }
                    else
                    {
                        SetScreen(FlowScreen.Title);
                    }

                    break;
            }
        }

        private void SetScreen(FlowScreen screen)
        {
            Screen = screen;
            if (screen == FlowScreen.Title)
            {
                Notice = _saveReadNotice;
            }

            Cursor = 0;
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
            MenuClick,
        }

        private struct Input
        {
            public double Time;
            public InputKind Kind;
            public FlowKey Key;
            public bool Down;
            public int Source;
            public int X;
            public int Version;
            public long Seq;
        }
    }
}
