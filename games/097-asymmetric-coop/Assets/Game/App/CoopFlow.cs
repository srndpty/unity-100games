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
        Left,
        Right,
        Confirm,
        Back,
        Button1,
        Button2,
        Button3,
        Button4,
    }

    public enum FlowEvent
    {
        MenuMove,
        MenuConfirm,
        MenuBack,
        Door,
        Goal,
        Saved,
        SaveFailed,
    }

    public enum MatchMode
    {
        VirtualLibrarian,
        VirtualOperator,
        Host,
        Guest,
    }

    /// <summary>
    /// 画面遷移と対戦の進行。Host／仮想相手モードは権威セッションを持ち、
    /// Guest モードは RPC を送ってビューを受け取る。
    /// </summary>
    public sealed class CoopFlow
    {
        private readonly CoopConfig _config;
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
        private long _rpcSequence;
        private int _aiCooldown;
        private int _lastPuzzle;
        private bool _recorded;
        private RoleView _guestView = new();

        public CoopFlow(CoopConfig config, FlowSettings settings, ISaveStore store)
        {
            config.Validate();
            settings.Validate();
            _config = config.Copy();
            _settings = settings.Copy();
            _store = store ?? throw new ArgumentNullException(nameof(store));
            if (store.TryRead(out var content, out _) == SaveReadStatus.Loaded &&
                SaveCodec.TryDecode(content, config, out var clears, out _))
            {
                Clears = clears;
            }

            Session = new CoopSession(config, _seed);
        }

        public FlowScreen Screen { get; private set; } = FlowScreen.Title;

        public int Cursor { get; private set; }

        public MatchMode Mode { get; private set; } = MatchMode.VirtualLibrarian;

        public CoopSession Session { get; private set; }

        public int Clears { get; private set; }

        public int SelectedDial { get; private set; }

        public string? Notice { get; private set; }

        public long Tick => _tick;

        public CoopConfig Config => _config.Copy();

        public Role MyRole => Mode is MatchMode.VirtualOperator or MatchMode.Guest
            ? Role.Operator
            : Role.Librarian;

        public RoleView View => Mode == MatchMode.Guest
            ? _guestView
            : Session.ViewFor(MyRole);

        /// <summary>仮想相手モードで相手が伝えてくる手がかり（実行係のときだけ）。</summary>
        public string PartnerHint =>
            Mode == MatchMode.VirtualOperator
                ? "相手：" + Texts.HintLine(Session.ViewFor(Role.Librarian))
                : string.Empty;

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

        /// <summary>操作盤ボタンのクリック（0〜3）。</summary>
        public void ButtonClick(double time, int index)
        {
            _queue.Add(new Input
            {
                Time = time,
                Kind = InputKind.ButtonClick,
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
            _queue.RemoveAll(input => input.Kind != InputKind.Key);

        public List<byte[]> TakeOutgoing()
        {
            var taken = new List<byte[]>(_outgoing);
            _outgoing.Clear();
            return taken;
        }

        /// <summary>UDP で受けたパケットを当てる。</summary>
        public void ReceivePacket(byte[] data)
        {
            if (Screen != FlowScreen.Play)
            {
                return;
            }

            if (Mode == MatchMode.Host && PacketCodec.TryDecodeRpc(data, out var rpc))
            {
                Session.Apply(rpc);
            }
            else if (Mode == MatchMode.Guest &&
                PacketCodec.TryDecodeView(data, out var view) && view != null)
            {
                _guestView = view;
                CheckFinished(view);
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
            if (!_store.TryWrite(SaveCodec.Encode(_config, Clears), out var failure))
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
            if (Mode == MatchMode.Guest)
            {
                if (_tick % 30 == 0)
                {
                    SendRpc(RpcKind.Heartbeat, 0, 0);
                }

                return;
            }

            if (Mode is MatchMode.VirtualLibrarian or MatchMode.VirtualOperator)
            {
                // 仮想相手は常時接続として扱う。
                Session.Apply(new Rpc(Role.Operator, ++_rpcSequence, RpcKind.Heartbeat, 0, 0));
                AiAct();
            }

            Session.Advance();
            if (Mode == MatchMode.Host && _tick % 6 == 0)
            {
                _outgoing.Enqueue(PacketCodec.EncodeView(Session.ViewFor(Role.Operator)));
            }

            if (Session.Puzzle != _lastPuzzle)
            {
                _lastPuzzle = Session.Puzzle;
                _events.Add(FlowEvent.Door);
            }

            CheckFinished(Session.ViewFor(MyRole));
        }

        private void CheckFinished(RoleView view)
        {
            if (!view.Finished || _recorded)
            {
                return;
            }

            _recorded = true;
            if (view.Won)
            {
                Clears++;
                SaveNow();
            }

            _events.Add(FlowEvent.Goal);
            SetScreen(FlowScreen.Result);
        }

        /// <summary>仮想相手が正しい操作を少し遅れて行う。</summary>
        private void AiAct()
        {
            if (--_aiCooldown > 0 || Session.Finished)
            {
                return;
            }

            _aiCooldown = 40;
            var partnerRole = MyRole == Role.Librarian ? Role.Operator : Role.Librarian;
            var partnerView = Session.ViewFor(partnerRole);
            var hostView = Session.ViewFor(Role.Librarian);
            Rpc? action = null;
            switch (Session.Puzzle)
            {
                case 0 when partnerRole == Role.Operator:
                    action = new Rpc(
                        partnerRole, ++_rpcSequence, RpcKind.PressSymbol,
                        hostView.SymbolOrder[Session.SymbolProgress], 0);
                    break;
                case 1:
                    if (partnerRole == Role.Operator)
                    {
                        for (var dial = 0; dial < 3; dial++)
                        {
                            if (Session.DialCurrent[dial] != hostView.DialTarget[dial])
                            {
                                action = new Rpc(
                                    partnerRole, ++_rpcSequence, RpcKind.TurnDial, dial, 1);
                                break;
                            }
                        }

                        action ??= new Rpc(partnerRole, ++_rpcSequence, RpcKind.Confirm, 0, 0);
                    }
                    else if (View.PartnerConfirm || DialsMatch(hostView))
                    {
                        action = new Rpc(partnerRole, ++_rpcSequence, RpcKind.Confirm, 0, 0);
                    }

                    break;
                case 2:
                    var progress = Session.SwitchProgress[(int)partnerRole];
                    if (progress < 4)
                    {
                        action = new Rpc(
                            partnerRole, ++_rpcSequence, RpcKind.PressSwitch,
                            partnerView.MySwitchOrder[progress], 0);
                    }

                    break;
            }

            if (action.HasValue)
            {
                Session.Apply(action.Value);
            }
        }

        private bool DialsMatch(RoleView hostView)
        {
            for (var i = 0; i < 3; i++)
            {
                if (Session.DialCurrent[i] != hostView.DialTarget[i])
                {
                    return false;
                }
            }

            return true;
        }

        private void SendRpc(RpcKind kind, int arg, int delta)
        {
            var rpc = new Rpc(MyRole, ++_rpcSequence, kind, arg, delta);
            if (Mode == MatchMode.Guest)
            {
                _outgoing.Enqueue(PacketCodec.EncodeRpc(rpc));
            }
            else
            {
                Session.Apply(rpc);
            }
        }

        private void PressButton(int index)
        {
            var view = View;
            if (view.Puzzle == 0)
            {
                SendRpc(RpcKind.PressSymbol, index, 0);
            }
            else if (view.Puzzle == 2)
            {
                SendRpc(RpcKind.PressSwitch, index, 0);
            }
        }

        private void StartMatch(MatchMode mode)
        {
            Mode = mode;
            _seed++;
            Session = new CoopSession(_config, _seed);
            _guestView = new RoleView { Role = Role.Operator };
            _lastPuzzle = 0;
            _recorded = false;
            _aiCooldown = 40;
            SelectedDial = 0;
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

            if (input.Kind == InputKind.ButtonClick)
            {
                if (Screen == FlowScreen.Play && input.Version == _screenVersion &&
                    input.X is >= 0 and <= 3)
                {
                    PressButton(input.X);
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
                switch (input.Key)
                {
                    case FlowKey.Button1:
                        PressButton(0);
                        break;
                    case FlowKey.Button2:
                        PressButton(1);
                        break;
                    case FlowKey.Button3:
                        PressButton(2);
                        break;
                    case FlowKey.Button4:
                        PressButton(3);
                        break;
                    case FlowKey.Left:
                        SelectedDial = (SelectedDial + 2) % 3;
                        break;
                    case FlowKey.Right:
                        SelectedDial = (SelectedDial + 1) % 3;
                        break;
                    case FlowKey.Up:
                        SendRpc(RpcKind.TurnDial, SelectedDial, 1);
                        break;
                    case FlowKey.Down:
                        SendRpc(RpcKind.TurnDial, SelectedDial, -1);
                        break;
                    case FlowKey.Confirm:
                        SendRpc(RpcKind.Confirm, 0, 0);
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
                    if (Cursor == 4)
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
            ButtonClick,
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
