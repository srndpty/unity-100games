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
        private readonly List<Input> _queue = new();
        private readonly List<FlowEvent> _events = new();
        private readonly HashSet<(FlowKey Key, int Source)> _held = new();
        private readonly HashSet<(FlowKey Key, int Source)> _stale = new();
        private readonly Queue<byte[]> _outgoing = new();
        private double _startTime;
        private long _tick;
        private int _screenVersion;
        private long _inputSeq;
        private int _menuHeldDirection;
        private int _menuRepeatTick;
        private int _seed = 2026;
        private RollbackSession? _opponent;
        private SimulatedLink? _toOpponent;
        private SimulatedLink? _toMe;
        private int _lastLeftScore;
        private int _lastRightScore;
        private bool _recorded;

        public RallyFlow(PongConfig config, FlowSettings settings, ISaveStore store)
        {
            config.Validate();
            settings.Validate();
            _config = config.Copy();
            _settings = settings.Copy();
            _store = store ?? throw new ArgumentNullException(nameof(store));
            Link = new LinkSettings();
            if (store.TryRead(out var content, out _) == SaveReadStatus.Loaded &&
                SaveCodec.TryDecode(content, config, out var wins, out var losses, out var link, out _))
            {
                Wins = wins;
                Losses = losses;
                Link = link!;
            }

            Session = new RollbackSession(config, _seed, 0);
        }

        public FlowScreen Screen { get; private set; } = FlowScreen.Title;

        public int Cursor { get; private set; }

        public MatchMode Mode { get; private set; } = MatchMode.Virtual;

        public RollbackSession Session { get; private set; }

        public LinkSettings Link { get; private set; }

        public int Wins { get; private set; }

        public int Losses { get; private set; }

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
            FlowScreen.Result => Texts.ResultItems,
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
            if (Screen == FlowScreen.Play)
            {
                SetScreen(FlowScreen.Paused);
            }
        }

        public void DropPendingClicks() =>
            _queue.RemoveAll(input => input.Kind == InputKind.MenuClick);

        /// <summary>UDP で送るパケットを取り出す（ホスト／参加モード）。</summary>
        public List<byte[]> TakeOutgoing()
        {
            var taken = new List<byte[]>(_outgoing);
            _outgoing.Clear();
            return taken;
        }

        /// <summary>UDP で受けたパケットを当てる。</summary>
        public void ReceivePacket(byte[] data)
        {
            if (Screen != FlowScreen.Play || Mode == MatchMode.Virtual)
            {
                return;
            }

            if (PacketCodec.TryDecode(data, out var packet) && packet != null)
            {
                ApplyPacket(packet);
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
                var skip = target - _tick;
                _tick = target;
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
            }

            _tick++;
        }

        public List<FlowEvent> TakeEvents()
        {
            var taken = new List<FlowEvent>(_events);
            _events.Clear();
            return taken;
        }

        public bool SaveNow()
        {
            if (!_store.TryWrite(SaveCodec.Encode(_config, Wins, Losses, Link), out var failure))
            {
                Notice = $"保存できませんでした：{failure}";
                _events.Add(FlowEvent.SaveFailed);
                return false;
            }

            _events.Add(FlowEvent.Saved);
            return true;
        }

        private void PlayTick()
        {
            var localInput = (IsHeld(FlowKey.Up) ? 1 : 0) - (IsHeld(FlowKey.Down) ? 1 : 0);
            Session.Advance(localInput);
            var packet = MakePacket(Session);

            if (Mode == MatchMode.Virtual && _opponent != null && _toOpponent != null && _toMe != null)
            {
                _toOpponent.Send(_tick, packet);
                var opponentInput = VirtualOpponent.Decide(_opponent.State, 1, 200);
                _opponent.Advance(opponentInput);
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
            else
            {
                _outgoing.Enqueue(PacketCodec.Encode(packet));
            }

            var state = Session.State;
            if (state.LeftScore != _lastLeftScore || state.RightScore != _lastRightScore)
            {
                _lastLeftScore = state.LeftScore;
                _lastRightScore = state.RightScore;
                _events.Add(FlowEvent.Score);
            }

            if (state.Finished && !_recorded)
            {
                _recorded = true;
                if (Won)
                {
                    Wins++;
                }
                else
                {
                    Losses++;
                }

                _events.Add(FlowEvent.Goal);
                SaveNow();
                SetScreen(FlowScreen.Result);
            }
        }

        private InputPacket MakePacket(RollbackSession session)
        {
            var packet = new InputPacket { Seed = _seed };
            packet.Inputs.AddRange(session.RecentLocalInputs(16));
            if (session.CurrentTick % 30 == 0)
            {
                packet.HashTick = session.CurrentTick;
                packet.Hash = session.Hash();
            }

            return packet;
        }

        private void ApplyPacket(InputPacket packet)
        {
            ApplyTo(Session, packet);
            if (packet.HashTick >= 0 &&
                Session.ContiguousConfirmedRemoteTick >= packet.HashTick)
            {
                var local = Session.HashAt(packet.HashTick);
                if (local.HasValue && local.Value != packet.Hash)
                {
                    HashMismatch = true;
                }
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
            _seed++;
            var localPlayer = mode == MatchMode.Guest ? 1 : 0;
            Session = new RollbackSession(_config, _seed, localPlayer);
            _opponent = mode == MatchMode.Virtual
                ? new RollbackSession(_config, _seed, 1)
                : null;
            _toOpponent = new SimulatedLink(Link, _seed);
            _toMe = new SimulatedLink(Link, _seed + 1);
            _lastLeftScore = 0;
            _lastRightScore = 0;
            _recorded = false;
            HashMismatch = false;
            Notice = mode switch
            {
                MatchMode.Host => "UDP 待ち受け中。相手の参加を待っています。",
                MatchMode.Guest => "UDP 接続中…",
                _ => null,
            };
            SetScreen(FlowScreen.Play);
        }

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

            var id = (input.Key, input.Source);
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

            if (input.Version != _screenVersion)
            {
                _stale.Add(id);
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
                case FlowScreen.Result:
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
