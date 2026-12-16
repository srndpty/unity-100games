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
        Edit,
        Run,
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
        ToggleRun,
        NextChallenge,
        Digit1,
        Digit2,
        Digit3,
        Digit4,
        Digit5,
        Digit6,
        Digit7,
        Digit8,
    }

    public enum FlowEvent
    {
        MenuMove,
        MenuConfirm,
        MenuBack,
        Placed,
        Erased,
        RunStarted,
        Goal,
        TimeUp,
        Saved,
        SaveFailed,
        Loaded,
    }

    /// <summary>
    /// 編集・実行モードの切替と入力。入力には時刻と画面の版を持たせ、
    /// 同時刻は投入順に当てる。実行は構造のコピーで回すので、
    /// 編集に戻れば初期位置が必ず復元される。
    /// </summary>
    public sealed class ContraptionFlow
    {
        private readonly ContraptionConfig _config;
        private readonly FlowSettings _settings;
        private readonly ISaveStore _store;
        private readonly List<Input> _queue = new();
        private readonly List<FlowEvent> _events = new();
        private readonly HashSet<(FlowKey Key, int Source)> _held = new();
        private readonly HashSet<(FlowKey Key, int Source)> _stale = new();
        private Machine[] _machines;
        private bool[] _cleared;
        private double _startTime;
        private long _tick;
        private int _screenVersion;
        private long _inputSeq;
        private int _menuHeldDirection;
        private int _menuRepeatTick;
        private FlowScreen _pausedFrom = FlowScreen.Edit;
        private int _goalWait = -1;

        public ContraptionFlow(
            ContraptionConfig config, FlowSettings settings, ISaveStore store)
        {
            config.Validate();
            settings.Validate();
            _config = config.Copy();
            _settings = settings.Copy();
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _machines = NewMachines();
            _cleared = new bool[config.ChallengeCount];
            HasSave = store.TryRead(out _, out _) == SaveReadStatus.Loaded;
        }

        public FlowScreen Screen { get; private set; } = FlowScreen.Title;

        public int Cursor { get; private set; }

        public int Challenge { get; private set; }

        public Part Selected { get; private set; } = Part.Wood;

        public Simulation? Simulation { get; private set; }

        public bool HasSave { get; private set; }

        public string? Notice { get; private set; }

        public long Tick => _tick;

        public int TotalRunTicks { get; private set; }

        public ContraptionConfig Config => _config.Copy();

        public Machine Machine => _machines[Challenge];

        public bool IsCleared(int challenge) => _cleared[challenge];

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

        /// <summary>編集グリッドのセルをクリック（erase = 右クリック）。</summary>
        public void CellClick(double time, int cellX, int cellY, bool erase)
        {
            _queue.Add(new Input
            {
                Time = time,
                Kind = InputKind.CellClick,
                X = cellX,
                Y = cellY,
                Down = erase,
                Version = _screenVersion,
                Seq = _inputSeq++,
            });
            SortQueue();
        }

        public void Wheel(double time, int direction)
        {
            _queue.Add(new Input
            {
                Time = time,
                Kind = InputKind.Wheel,
                X = direction,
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
            if (Screen is FlowScreen.Edit or FlowScreen.Run)
            {
                _pausedFrom = Screen;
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

            if (Screen == FlowScreen.Run && Simulation != null)
            {
                var intent = new DriveIntent(
                    (IsHeld(FlowKey.Right) ? 1 : 0) - (IsHeld(FlowKey.Left) ? 1 : 0),
                    IsHeld(FlowKey.Up));
                Simulation.Step(intent);
                TotalRunTicks++;
                if (_goalWait > 0)
                {
                    _goalWait--;
                    if (_goalWait == 0)
                    {
                        _goalWait = -1;
                        FinishRun();
                    }
                }
                else if (Simulation.ReachedGoal)
                {
                    _cleared[Challenge] = true;
                    _events.Add(FlowEvent.Goal);
                    Notice = "課題達成！";
                    SaveNow();
                    _goalWait = Math.Max(1, _settings.GoalDelayTicks);
                }
                else if (Simulation.Tick >= _config.TimeLimitTicks)
                {
                    _events.Add(FlowEvent.TimeUp);
                    Notice = "時間切れ。編集に戻ります。";
                    StopRun();
                }
            }
            else if (Screen is not (FlowScreen.Edit or FlowScreen.Run))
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
                    SaveCodec.Encode(_config, _machines, _cleared, Challenge), out var failure))
            {
                Notice = $"保存できませんでした：{failure}";
                _events.Add(FlowEvent.SaveFailed);
                return false;
            }

            HasSave = true;
            _events.Add(FlowEvent.Saved);
            return true;
        }

        private Machine[] NewMachines()
        {
            var machines = new Machine[_config.ChallengeCount];
            for (var i = 0; i < machines.Length; i++)
            {
                machines[i] = new Machine();
                machines[i].Place(4, 2, Part.Core);
            }

            return machines;
        }

        private void StartRun()
        {
            if (!Machine.HasCore)
            {
                Notice = "コアがありません。";
                return;
            }

            if (Machine.TotalCost() > Challenges.Budget(Challenge))
            {
                Notice = "予算を超えています。";
                return;
            }

            var unconnected = Machine.Unconnected();
            Notice = unconnected.Count > 0
                ? $"接続されていない部品が {unconnected.Count} 個あります。"
                : null;
            Simulation = new Simulation(_config, Machine.Clone(), Challenge);
            _goalWait = -1;
            _events.Add(FlowEvent.RunStarted);
            SetScreen(FlowScreen.Run);
        }

        private void StopRun()
        {
            Simulation = null;
            SetScreen(FlowScreen.Edit);
        }

        private void FinishRun()
        {
            Simulation = null;
            if (AllCleared)
            {
                SetScreen(FlowScreen.Result);
                return;
            }

            // 次の未達成課題へ。
            for (var i = 1; i <= _config.ChallengeCount; i++)
            {
                var next = (Challenge + i) % _config.ChallengeCount;
                if (!_cleared[next])
                {
                    Challenge = next;
                    break;
                }
            }

            Notice = null;
            SetScreen(FlowScreen.Edit);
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
            switch (input.Kind)
            {
                case InputKind.CellClick:
                    if (Screen == FlowScreen.Edit && input.Version == _screenVersion)
                    {
                        if (input.Down)
                        {
                            if (Machine.Erase(input.X, input.Y))
                            {
                                _events.Add(FlowEvent.Erased);
                            }
                        }
                        else if (Machine.Place(input.X, input.Y, Selected))
                        {
                            _events.Add(FlowEvent.Placed);
                        }
                    }

                    break;
                case InputKind.Wheel:
                    if (Screen == FlowScreen.Edit && input.Version == _screenVersion)
                    {
                        var selected = ((int)Selected - 1 + input.X + Parts.KindCount) %
                            Parts.KindCount;
                        Selected = (Part)(selected + 1);
                    }

                    break;
                case InputKind.MenuClick:
                    if (Screen is not (FlowScreen.Edit or FlowScreen.Run) &&
                        input.Version == _screenVersion &&
                        input.X >= 0 && input.X < CurrentItems.Length)
                    {
                        Cursor = input.X;
                        ConfirmMenu();
                    }

                    break;
                default:
                    ApplyKey(input);
                    break;
            }
        }

        private void ApplyKey(Input input)
        {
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

            if (Screen == FlowScreen.Edit)
            {
                if (input.Key >= FlowKey.Digit1 && input.Key <= FlowKey.Digit8)
                {
                    Selected = (Part)(input.Key - FlowKey.Digit1 + 1);
                }
                else if (input.Key == FlowKey.ToggleRun)
                {
                    StartRun();
                }
                else if (input.Key == FlowKey.NextChallenge)
                {
                    Challenge = (Challenge + 1) % _config.ChallengeCount;
                    Notice = null;
                }
                else if (input.Key == FlowKey.Back)
                {
                    _pausedFrom = Screen;
                    SetScreen(FlowScreen.Paused);
                }
            }
            else if (Screen == FlowScreen.Run)
            {
                if (input.Key == FlowKey.ToggleRun)
                {
                    Notice = null;
                    StopRun();
                }
                else if (input.Key == FlowKey.Back)
                {
                    _pausedFrom = Screen;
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
                            SetScreen(_pausedFrom);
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
                        SetScreen(_pausedFrom);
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
                        Simulation = null;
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
            _machines = NewMachines();
            _cleared = new bool[_config.ChallengeCount];
            Challenge = 0;
            Simulation = null;
            TotalRunTicks = 0;
            Notice = null;
            SetScreen(FlowScreen.Edit);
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
                    content, _config, out var machines, out var cleared, out var challenge,
                    out var reason))
            {
                Notice = $"セーブデータを読めません：{reason}";
                return;
            }

            _machines = machines!;
            _cleared = cleared!;
            Challenge = challenge;
            Simulation = null;
            Notice = null;
            _events.Add(FlowEvent.Loaded);
            SetScreen(AllCleared ? FlowScreen.Result : FlowScreen.Edit);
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
            CellClick,
            Wheel,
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
            public int Y;
            public int Version;
            public long Seq;
        }
    }
}
