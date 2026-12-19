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
        private readonly DeductionConfig _config;
        private readonly FlowSettings _settings;
        private readonly ISaveStore _store;
        private readonly List<Input> _queue = new();
        private readonly List<FlowEvent> _events = new();
        private readonly HashSet<(FlowKey Key, int Source)> _held = new();
        private readonly HashSet<(FlowKey Key, int Source)> _stale = new();
        private readonly Queue<byte[]> _outgoing = new();
        private double _startTime;
        private long _tick;
        private int _screenVersion;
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
        private (int Crew, int Impostor) _connectionWins;
        private bool _waitingForMatch;
        private Phase _lastPhase = Phase.Action;
        private bool _recorded;
        private bool _savePending;
        private string? _saveReadNotice;
        private string? _notice;
        private PlayerView _guestView = EmptyView(1);

        public DeductionFlow(
            DeductionConfig config, FlowSettings settings, ISaveStore store, int seed = 2026)
        {
            config.Validate();
            settings.Validate();
            _config = config.Copy();
            _settings = settings.Copy();
            _store = store ?? throw new ArgumentNullException(nameof(store));
            ReadSaved(allowMissing: true);
            _seed = seed;
            Session = new DeductionSession(config, _seed);
        }

        public FlowScreen Screen { get; private set; } = FlowScreen.Title;

        public int Cursor { get; private set; }

        public MatchMode Mode { get; private set; } = MatchMode.Virtual;

        public bool UsesUdp => Screen is FlowScreen.Play or FlowScreen.Paused or FlowScreen.Result &&
            Mode is MatchMode.Host or MatchMode.Guest;

        public int NetworkAttempt { get; private set; }

        public bool WaitingForGuest => Mode == MatchMode.Host && _connectionId == Guid.Empty;

        public bool WaitingForMatch => Mode == MatchMode.Guest && _waitingForMatch;

        public void FailTransport(string message) => Notice = message;

        public DeductionSession Session { get; private set; }

        public int CrewWins { get; private set; }

        public int ImpostorWins { get; private set; }

        public long Tick => _tick;

        public DeductionConfig Config => _config.Copy();

        public int MyPlayer => Mode == MatchMode.Guest ? 1 : 0;

        public PlayerView View => Mode == MatchMode.Guest
            ? _guestView
            : Session.ViewFor(MyPlayer);

        public string? Notice
        {
            get => _saveReadNotice ?? _notice;
            private set => _notice = value;
        }

        public string[] CurrentItems => Screen switch
        {
            FlowScreen.Title => Texts.TitleItems,
            FlowScreen.HowTo => new[] { "戻る" },
            FlowScreen.Paused => new[] { "続ける", "タイトルへ" },
            FlowScreen.Result => _savePending
                ? new[] { "もう一度", "保存を再試行", "タイトルへ" }
                : new[] { "もう一度", "タイトルへ" },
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
                Key = key,
                Down = down,
                Source = source,
                Version = _screenVersion,
                Seq = _inputSeq++,
                IsClick = false,
            });
            SortQueue();
        }

        public void MenuClick(double time, int index)
        {
            _queue.Add(new Input
            {
                Time = time,
                X = index,
                Version = _screenVersion,
                Seq = _inputSeq++,
                IsClick = true,
            });
            SortQueue();
        }

        public void FocusLost()
        {
            _queue.Clear();
            _held.Clear();
            _stale.Clear();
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

        public bool ReceivePacket(byte[] data)
        {
            if (!UsesUdp)
            {
                return false;
            }

            return Mode == MatchMode.Host ? ReceiveAction(data) : ReceiveView(data);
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
            }

            if (connectionId != _connectionId)
            {
                return false;
            }

            if (action.Kind != ActionKind.Heartbeat)
            {
                if (matchId != _matchId)
                {
                    return false;
                }

                Session.Apply(action);
                CheckFinished(View);
            }

            SendView();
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
            if (wins != _connectionWins)
            {
                RecordWins(wins.Crew - _connectionWins.Crew, wins.Impostor - _connectionWins.Impostor);
                _connectionWins = wins;
            }

            if (matchId != _matchId)
            {
                _matchId = matchId;
                _waitingForMatch = false;
                _recorded = false;
                _outgoing.Clear();
                SetScreen(FlowScreen.Play);
            }

            if (!_waitingForMatch)
            {
                _guestView = view;
                CheckFinished(view);
            }

            return true;
        }

        private void SendView()
        {
            if (_connectionId != Guid.Empty)
            {
                _outgoing.Enqueue(PacketCodec.EncodeView(Session.ViewFor(1), _matchId, ++_viewSequence, _connectionId, _connectionWins));
            }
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
                _startTime += (target - _tick) / (double)_settings.TickRate;
                DrainInputs(TimeOf(_tick), discardPress: true);
            }
        }

        public void StepOneTick()
        {
            DrainInputs(TimeOf(_tick + 1), discardPress: false);

            if (Screen == FlowScreen.Play || (Screen == FlowScreen.Paused && UsesUdp) ||
                (Screen == FlowScreen.Result && Mode == MatchMode.Guest))
            {
                PlayTick();
            }

            _tick++;
        }

        private void DrainInputs(double boundary, bool discardPress)
        {
            while (_queue.Count > 0 && _queue[0].Time < boundary)
            {
                var input = _queue[0];
                _queue.RemoveAt(0);
                Apply(input, discardPress);
            }
        }

        public List<FlowEvent> TakeEvents()
        {
            var taken = new List<FlowEvent>(_events);
            _events.Clear();
            return taken;
        }

        public bool SaveNow()
        {
            if (_saveReadNotice != null && !ReadSaved(allowMissing: false))
            {
                _savePending = true;
                _events.Add(FlowEvent.SaveFailed);
                return false;
            }

            if (!_store.TryWrite(
                    SaveCodec.Encode(_config, CrewWins, ImpostorWins), out var failure))
            {
                _savePending = true;
                Notice = $"保存できませんでした：{failure}";
                _events.Add(FlowEvent.SaveFailed);
                return false;
            }

            _savePending = false;
            Notice = null;
            _events.Add(FlowEvent.Saved);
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

        private bool ReadSaved(bool allowMissing)
        {
            var read = _store.TryRead(out var content, out var failure);
            if (read == SaveReadStatus.Missing && allowMissing)
            {
                return true;
            }

            if (read == SaveReadStatus.Loaded &&
                SaveCodec.TryDecode(content, _config, out var crew, out var impostor, out failure))
            {
                CrewWins = Math.Min(SaveCodec.MaxWins, CrewWins + crew);
                ImpostorWins = Math.Min(SaveCodec.MaxWins, ImpostorWins + impostor);
                _saveReadNotice = null;
                return true;
            }

            if (read == SaveReadStatus.Missing)
            {
                failure = "既存のセーブが見つかりません。";
            }

            _saveReadNotice = $"成績を読み込めませんでした：{failure} 元の記録を保護しています。";
            return false;
        }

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

            Session.Advance();
            if (--_aiCooldown <= 0)
            {
                _aiCooldown = AiDecisionIntervalTicks;
                AiAct();
            }

            var view = View;
            if (view.Phase != _lastPhase)
            {
                if (view.Phase == Phase.Meeting)
                {
                    _events.Add(FlowEvent.Meeting);
                }

                _lastPhase = view.Phase;
            }

            CheckFinished(view);
            if (Mode == MatchMode.Host && (view.Finished || _tick % 6 == 0))
            {
                SendView();
            }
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
                Session.Apply(action);
            }
        }

        private void CheckFinished(PlayerView view)
        {
            if (!view.Finished || Screen == FlowScreen.Result)
            {
                return;
            }

            if (Mode != MatchMode.Guest && !_recorded)
            {
                _recorded = true;
                var crew = view.CrewWon ? 1 : 0;
                var impostor = 1 - crew;
                if (Mode == MatchMode.Host)
                {
                    _connectionWins = (_connectionWins.Crew + crew, _connectionWins.Impostor + impostor);
                }

                RecordWins(crew, impostor);
            }

            _events.Add(FlowEvent.Goal);
            SetScreen(FlowScreen.Result);
        }

        private void RecordWins(int crew, int impostor)
        {
            CrewWins = (int)Math.Min(SaveCodec.MaxWins, (long)CrewWins + crew);
            ImpostorWins = (int)Math.Min(SaveCodec.MaxWins, (long)ImpostorWins + impostor);
            SaveNow();
        }

        private void Apply(Input input, bool discardPress)
        {
            if (input.IsClick)
            {
                if (!discardPress && input.Version == _screenVersion && Screen != FlowScreen.Play &&
                    input.X >= 0 && input.X < CurrentItems.Length)
                {
                    Cursor = input.X;
                    Activate();
                }

                return;
            }

            if (!input.Down)
            {
                _held.Remove((input.Key, input.Source));
                _stale.Remove((input.Key, input.Source));
                return;
            }

            if (!_held.Add((input.Key, input.Source)) || discardPress ||
                _stale.Contains((input.Key, input.Source)) ||
                input.Version != _screenVersion)
            {
                return;
            }

            if (Screen == FlowScreen.Play)
            {
                PlayKey(input.Key);
                return;
            }

            switch (input.Key)
            {
                case FlowKey.Up:
                    MoveCursor(-1);
                    break;
                case FlowKey.Down:
                    MoveCursor(1);
                    break;
                case FlowKey.Confirm:
                    Activate();
                    break;
                case FlowKey.Back:
                    if (Screen == FlowScreen.HowTo || Screen == FlowScreen.Paused)
                    {
                        SetScreen(Screen == FlowScreen.HowTo ? FlowScreen.Title : FlowScreen.Play);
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
            var count = CurrentItems.Length;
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
            switch (Screen)
            {
                case FlowScreen.Title:
                    if (Cursor == 3)
                    {
                        SetScreen(FlowScreen.HowTo);
                    }
                    else
                    {
                        Mode = Cursor switch
                        {
                            1 => MatchMode.Host,
                            2 => MatchMode.Guest,
                            _ => MatchMode.Virtual,
                        };
                        NetworkAttempt++;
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
                    SetScreen(Cursor == 0 ? FlowScreen.Play : FlowScreen.Title);
                    break;
                case FlowScreen.Result:
                    if (_savePending && Cursor == 1)
                    {
                        SaveNow();
                    }
                    else if (Cursor == 0)
                    {
                        StartMatch();
                    }
                    else
                    {
                        SetScreen(FlowScreen.Title);
                    }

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
            _recorded = false;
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
            Screen = screen;
            Cursor = 0;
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
            public FlowKey Key;
            public bool Down;
            public int Source;
            public int X;
            public int Version;
            public long Seq;
            public bool IsClick;
        }
    }
}
