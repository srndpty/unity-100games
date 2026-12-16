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

        private readonly OrbitConfig _config;
        private readonly FlowSettings _settings;
        private readonly ISaveStore _store;
        private readonly List<Input> _queue = new();
        private readonly List<FlowEvent> _events = new();
        private readonly HashSet<(FlowKey Key, int Source)> _held = new();
        private readonly HashSet<(FlowKey Key, int Source)> _stale = new();
        private bool[] _cleared;
        private double _startTime;
        private long _tick;
        private int _screenVersion;
        private long _inputSeq;
        private int _menuHeldDirection;
        private int _menuRepeatTick;
        private int _holdCount;

        public OrbitFlow(OrbitConfig config, FlowSettings settings, ISaveStore store)
        {
            config.Validate();
            settings.Validate();
            _config = config.Copy();
            _settings = settings.Copy();
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _cleared = new bool[config.MissionCount];
            Ship = new Spacecraft(config);
            HasSave = store.TryRead(out _, out _) == SaveReadStatus.Loaded;
        }

        public FlowScreen Screen { get; private set; } = FlowScreen.Title;

        public int Cursor { get; private set; }

        public int Mission { get; private set; }

        public Spacecraft Ship { get; private set; }

        public int ThrottlePermille { get; private set; } = 1000;

        public bool ThrustOn { get; private set; }

        public int Warp { get; private set; } = 1;

        public bool ShowPrediction { get; private set; } = true;

        public bool HasSave { get; private set; }

        public string? Notice { get; private set; }

        public long Tick => _tick;

        public int TotalFlightTicks { get; private set; }

        public int HoldCount => _holdCount;

        public OrbitConfig Config => _config.Copy();

        public bool IsCleared(int mission) => _cleared[mission];

        public bool AllCleared
        {
            get
            {
                foreach (var cleared in _cleared)
                {
                    if (!cleared)
                    {
                        return false;
                    }
                }

                return true;
            }
        }

        public string[] CurrentItems => Screen switch
        {
            FlowScreen.Title => Texts.TitleItems(HasSave),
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
            if (Screen == FlowScreen.Flight)
            {
                SetScreen(FlowScreen.Paused);
            }
        }

        public void DropPendingClicks() =>
            _queue.RemoveAll(input => input.Kind == InputKind.MenuClick);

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

                var turn = (IsHeld(FlowKey.Left) ? 1 : 0) - (IsHeld(FlowKey.Right) ? 1 : 0);
                for (var i = 0; i < Warp && Screen == FlowScreen.Flight; i++)
                {
                    Ship.Step(new FlightIntent(turn, ThrottlePermille, ThrustOn));
                    TotalFlightTicks++;
                    CheckMission();
                }
            }
            else if (Screen != FlowScreen.Flight)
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
            if (!_store.TryWrite(
                    SaveCodec.Encode(_config, _cleared, Mission, Ship), out var failure))
            {
                Notice = $"保存できませんでした：{failure}";
                _events.Add(FlowEvent.SaveFailed);
                return false;
            }

            HasSave = true;
            _events.Add(FlowEvent.Saved);
            return true;
        }

        private void CheckMission()
        {
            if (Ship.Crashed)
            {
                _events.Add(FlowEvent.Crash);
                Notice = "地表に衝突しました。R でリトライ。";
                ThrustOn = false;
                return;
            }

            if (Missions.Satisfied(Mission, Ship.Elements()))
            {
                _holdCount++;
                if (_holdCount >= HoldTicks)
                {
                    _cleared[Mission] = true;
                    _events.Add(FlowEvent.Goal);
                    SaveNow();
                    if (AllCleared)
                    {
                        SetScreen(FlowScreen.Result);
                        return;
                    }

                    for (var i = 1; i <= _config.MissionCount; i++)
                    {
                        var next = (Mission + i) % _config.MissionCount;
                        if (!_cleared[next])
                        {
                            Mission = next;
                            break;
                        }
                    }

                    ResetShip();
                    Notice = "ミッション達成！次のミッションへ。";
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
                if (Screen != FlowScreen.Flight && input.Version == _screenVersion &&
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

            if (Screen == FlowScreen.Flight)
            {
                switch (input.Key)
                {
                    case FlowKey.ThrustToggle:
                        ThrustOn = !ThrustOn;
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
                            SetScreen(FlowScreen.Flight);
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
                    var choice = CurrentItems[Cursor];
                    if (choice == "つづきから")
                    {
                        LoadWorld();
                    }
                    else if (choice == "最初から")
                    {
                        NewWorld();
                    }
                    else
                    {
                        SetScreen(FlowScreen.HowTo);
                    }

                    break;
                case FlowScreen.HowTo:
                    SetScreen(FlowScreen.Title);
                    break;
                case FlowScreen.Paused:
                    if (Cursor == 0)
                    {
                        SetScreen(FlowScreen.Flight);
                    }
                    else if (Cursor == 1)
                    {
                        if (SaveNow())
                        {
                            Notice = "保存しました。";
                        }
                    }
                    else if (SaveNow())
                    {
                        SetScreen(FlowScreen.Title);
                    }

                    break;
                case FlowScreen.Result:
                    if (Cursor == 0)
                    {
                        NewWorld();
                    }
                    else
                    {
                        SetScreen(FlowScreen.Title);
                    }

                    break;
            }
        }

        private void NewWorld()
        {
            _cleared = new bool[_config.MissionCount];
            Mission = 0;
            TotalFlightTicks = 0;
            Notice = null;
            ResetShip();
            SetScreen(FlowScreen.Flight);
        }

        private void LoadWorld()
        {
            var status = _store.TryRead(out var content, out var failure);
            if (status != SaveReadStatus.Loaded)
            {
                Notice = status == SaveReadStatus.Missing
                    ? "セーブデータがありません。"
                    : $"セーブデータを読めません：{failure}";
                HasSave = false;
                return;
            }

            if (!SaveCodec.TryDecode(
                    content, _config, out var cleared, out var mission, out var ship, out var reason))
            {
                Notice = $"セーブデータを読めません：{reason}";
                return;
            }

            _cleared = cleared!;
            Mission = mission;
            Ship = ship!;
            _holdCount = 0;
            Notice = null;
            _events.Add(FlowEvent.Loaded);
            SetScreen(AllCleared ? FlowScreen.Result : FlowScreen.Flight);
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
