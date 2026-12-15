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
        Digit1,
        Digit2,
        Digit3,
        Digit4,
        Digit5,
        BrushSmaller,
        BrushLarger,
        PauseToggle,
        StepOnce,
        Reset,
    }

    public enum FlowEvent
    {
        MenuMove,
        MenuConfirm,
        MenuBack,
        Painted,
        GoalAchieved,
        Saved,
        SaveFailed,
        Loaded,
        Reset,
    }

    /// <summary>操縦役の照合用に、遊びの Tick ごとに残す記録。</summary>
    public readonly struct TickRecord
    {
        public TickRecord(long tick, int paintedCells, uint hash)
        {
            Tick = tick;
            PaintedCells = paintedCells;
            Hash = hash;
        }

        public long Tick { get; }

        public int PaintedCells { get; }

        public uint Hash { get; }
    }

    /// <summary>
    /// 画面遷移と入力。入力には起きた時刻と受け取った時点の画面の版を持たせ、
    /// その時刻を含む Tick に当てる。押下・解放は画面が変わっても渡し、
    /// 単発の操作（決定・戻る・クリック）だけを古い画面のものとして捨てる。
    /// </summary>
    public sealed class SandFlow
    {
        private static readonly int[] _brushRadii = { 0, 1, 3, 7, 15 };

        private readonly SandConfig _config;
        private readonly FlowSettings _settings;
        private readonly ISaveStore _store;
        private readonly List<Input> _queue = new();
        private readonly List<FlowEvent> _events = new();
        private readonly List<TickRecord> _records = new();
        private int _nextSeed;
        private double _startTime;
        private long _tick;
        private int _screenVersion;
        private uint _heldSources;
        private uint _staleSources;
        private int _menuRepeatTick;
        private int _menuHeldDirection;
        private uint _menuHeldBit;
        private int _goalWaitTicks = -1;
        private bool _timeFrozen;
        private bool _pointerDown;
        private bool _pointerErase;
        private int _pointerX;
        private int _pointerY;
        private int _paintedThisTick;
        private long _inputSeq;

        public SandFlow(SandConfig config, FlowSettings settings, ISaveStore store, int firstSeed)
        {
            config.Validate();
            settings.Validate();
            _config = config.Copy();
            _settings = settings.Copy();
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _nextSeed = firstSeed;
            HasSave = store.TryRead(out _, out _) == SaveReadStatus.Loaded;
        }

        public FlowScreen Screen { get; private set; } = FlowScreen.Title;

        public int Cursor { get; private set; }

        public SandRun? Run { get; private set; }

        public bool HasSave { get; private set; }

        public string? Notice { get; private set; }

        public Material Selected { get; private set; } = Material.Sand;

        public int BrushIndex { get; private set; } = 2;

        public int BrushRadius => _brushRadii[BrushIndex];

        public bool TimeFrozen => _timeFrozen;

        public long Tick => _tick;

        public IReadOnlyList<TickRecord> Records => _records;

        public SandConfig Config => _config.Copy();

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

        /// <summary>ポインタ。座標はセル単位。button 0=置く、1=消す。</summary>
        public void BrushPointer(double time, int x, int y, int button, bool down, bool isMove = false)
        {
            _queue.Add(new Input
            {
                Time = time,
                Kind = isMove ? InputKind.PointerMove : InputKind.PointerButton,
                X = x,
                Y = y,
                Button = button,
                Down = down,
                Version = _screenVersion,
                Seq = _inputSeq++,
            });
            SortQueue();
        }

        public void Wheel(double time, int delta)
        {
            _queue.Add(new Input
            {
                Time = time,
                Kind = InputKind.Wheel,
                X = delta,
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
            _heldSources = 0;
            _staleSources = 0;
            _pointerDown = false;
            if (Screen == FlowScreen.Play)
            {
                SetScreen(FlowScreen.Paused);
            }
        }

        /// <summary>フォーカス復帰のクリックを捨てる。</summary>
        public void DropPendingClicks()
        {
            _queue.RemoveAll(input => input.Kind == InputKind.PointerButton && input.Down);
            _pointerDown = false;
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
                // 処理落ちでは時刻を飛ばし、入力の時刻も同じだけずらす。
                var skip = target - _tick;
                _tick = target;
                _startTime += skip / (double)_settings.TickRate;
            }
        }

        public void StepOneTick()
        {
            _paintedThisTick = 0;
            var tickEnd = TimeOf(_tick + 1);
            while (_queue.Count > 0 && _queue[0].Time < tickEnd)
            {
                var input = _queue[0];
                _queue.RemoveAt(0);
                Apply(input);
            }

            if (Screen == FlowScreen.Play && Run != null)
            {
                if (_pointerDown)
                {
                    PaintAtPointer();
                }

                if (!_timeFrozen)
                {
                    var wasAll = Run.Goal.All;
                    Run.Step();
                    if (!wasAll && Run.Goal.All)
                    {
                        OnGoalAchieved();
                    }
                }

                _records.Add(new TickRecord(Run.World.Tick, _paintedThisTick, Run.Hash()));
                if (_goalWaitTicks > 0)
                {
                    _goalWaitTicks--;
                    if (_goalWaitTicks == 0)
                    {
                        _goalWaitTicks = -1;
                        SetScreen(FlowScreen.Result);
                    }
                }
            }
            else if (Screen != FlowScreen.Play)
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
            if (Run == null)
            {
                return false;
            }

            string text;
            try
            {
                text = SaveCodec.Encode(Run, _config);
            }
            catch (InvalidOperationException ex)
            {
                Notice = ex.Message;
                _events.Add(FlowEvent.SaveFailed);
                return false;
            }

            if (!_store.TryWrite(text, out var failure))
            {
                Notice = $"保存できませんでした：{failure}";
                _events.Add(FlowEvent.SaveFailed);
                return false;
            }

            HasSave = true;
            Notice = "保存しました。";
            _events.Add(FlowEvent.Saved);
            return true;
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
                case InputKind.Key:
                    ApplyKey(input);
                    break;
                case InputKind.PointerButton:
                    // 解放は画面によらず渡す（091 の教訓）。押下は今の画面のものだけ。
                    if (!input.Down)
                    {
                        _pointerDown = false;
                    }
                    else if (Screen == FlowScreen.Play && input.Version == _screenVersion)
                    {
                        _pointerDown = true;
                        _pointerErase = input.Button == 1;
                        _pointerX = input.X;
                        _pointerY = input.Y;
                        PaintAtPointer();
                    }

                    break;
                case InputKind.PointerMove:
                    _pointerX = input.X;
                    _pointerY = input.Y;
                    break;
                case InputKind.Wheel:
                    if (Screen == FlowScreen.Play && input.Version == _screenVersion)
                    {
                        var next = (int)Selected + Math.Sign(input.X);
                        Selected = (Material)Math.Clamp(next, 1, Materials.KindCount);
                    }

                    break;
                case InputKind.MenuClick:
                    if (Screen != FlowScreen.Play && input.Version == _screenVersion &&
                        input.X >= 0 && input.X < CurrentItems.Length)
                    {
                        Cursor = input.X;
                        ConfirmMenu();
                    }

                    break;
            }
        }

        private void ApplyKey(Input input)
        {
            var bit = 1u << (input.Source & 31);
            if (!input.Down)
            {
                _heldSources &= ~bit;
                _staleSources &= ~bit;
                if (_menuHeldBit == bit)
                {
                    _menuHeldDirection = 0;
                    _menuHeldBit = 0;
                }

                return;
            }

            if ((_heldSources & bit) != 0)
            {
                return;
            }

            _heldSources |= bit;
            if (input.Version != _screenVersion)
            {
                _staleSources |= bit;
                return;
            }

            if (Screen == FlowScreen.Play)
            {
                ApplyPlayKey(input.Key);
            }
            else
            {
                _menuHeldBit = bit;
                ApplyMenuKey(input.Key);
            }
        }

        private void ApplyPlayKey(FlowKey key)
        {
            switch (key)
            {
                case FlowKey.Back:
                    SetScreen(FlowScreen.Paused);
                    break;
                case FlowKey.Digit1:
                case FlowKey.Digit2:
                case FlowKey.Digit3:
                case FlowKey.Digit4:
                case FlowKey.Digit5:
                    Selected = (Material)((int)key - (int)FlowKey.Digit1 + 1);
                    break;
                case FlowKey.BrushSmaller:
                    BrushIndex = Math.Max(0, BrushIndex - 1);
                    break;
                case FlowKey.BrushLarger:
                    BrushIndex = Math.Min(_brushRadii.Length - 1, BrushIndex + 1);
                    break;
                case FlowKey.PauseToggle:
                    _timeFrozen = !_timeFrozen;
                    Notice = _timeFrozen ? "時間を止めました。" : null;
                    break;
                case FlowKey.StepOnce:
                    if (_timeFrozen && Run != null)
                    {
                        var wasAll = Run.Goal.All;
                        Run.Step();
                        if (!wasAll && Run.Goal.All)
                        {
                            OnGoalAchieved();
                        }
                    }

                    break;
                case FlowKey.Reset:
                    if (Run != null)
                    {
                        var seed = Run.World.Seed;
                        Run = new SandRun(_config, seed);
                        _records.Clear();
                        _goalWaitTicks = -1;
                        Notice = "初期の地形に戻しました。";
                        _events.Add(FlowEvent.Reset);
                    }

                    break;
            }
        }

        private void ApplyMenuKey(FlowKey key)
        {
            switch (key)
            {
                case FlowKey.Up:
                case FlowKey.Down:
                    _menuHeldDirection = key == FlowKey.Up ? -1 : 1;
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
            if (_menuHeldDirection == 0 || (_heldSources & _menuHeldBit) == 0 ||
                (_staleSources & _menuHeldBit) != 0)
            {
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
                    ConfirmTitle();
                    break;
                case FlowScreen.HowTo:
                    SetScreen(FlowScreen.Title);
                    break;
                case FlowScreen.Paused:
                    if (Cursor == 0)
                    {
                        SetScreen(FlowScreen.Play);
                    }
                    else if (Cursor == 1)
                    {
                        SaveNow();
                    }
                    else if (SaveNow())
                    {
                        Run = null;
                        SetScreen(FlowScreen.Title);
                    }

                    break;
                case FlowScreen.Result:
                    if (Cursor == 0)
                    {
                        SetScreen(FlowScreen.Play);
                    }
                    else if (Cursor == 1)
                    {
                        if (SaveNow())
                        {
                            NewWorld();
                        }
                    }
                    else if (SaveNow())
                    {
                        Run = null;
                        SetScreen(FlowScreen.Title);
                    }

                    break;
            }
        }

        private void ConfirmTitle()
        {
            var items = CurrentItems;
            var choice = items[Cursor];
            if (choice == "つづきから")
            {
                LoadWorld();
            }
            else if (choice == "新しい世界")
            {
                NewWorld();
            }
            else
            {
                SetScreen(FlowScreen.HowTo);
            }
        }

        private void NewWorld()
        {
            Run = new SandRun(_config, _nextSeed);
            _nextSeed++;
            _records.Clear();
            _goalWaitTicks = -1;
            _timeFrozen = false;
            Notice = null;
            SetScreen(FlowScreen.Play);
        }

        private void LoadWorld()
        {
            var status = _store.TryRead(out var content, out var failure);
            if (status != SaveReadStatus.Loaded)
            {
                Notice = status == SaveReadStatus.Missing
                    ? "セーブデータがありません。"
                    : $"セーブデータを読めません：{failure}";
                HasSave = status == SaveReadStatus.Loaded;
                return;
            }

            if (!SaveCodec.TryDecode(content, _config, out var run, out var reason))
            {
                Notice = $"セーブデータを読めません：{reason}";
                return;
            }

            Run = run;
            _records.Clear();
            _goalWaitTicks = -1;
            _timeFrozen = false;
            Notice = null;
            _events.Add(FlowEvent.Loaded);
            SetScreen(FlowScreen.Play);
        }

        private void OnGoalAchieved()
        {
            _events.Add(FlowEvent.GoalAchieved);
            var saved = SaveNow();
            Notice = saved ? "目標をすべて達成しました。" : Notice;
            _goalWaitTicks = Math.Max(1, _settings.GoalDelayTicks);
        }

        private void PaintAtPointer()
        {
            if (Run == null)
            {
                return;
            }

            var material = _pointerErase ? Material.Air : Selected;
            var wasAll = Run.Goal.All;
            var changed = Run.Paint(_pointerX, _pointerY, BrushRadius, material);
            if (!wasAll && Run.Goal.All)
            {
                OnGoalAchieved();
            }
            _paintedThisTick += changed;
            if (changed > 0)
            {
                _events.Add(FlowEvent.Painted);
            }
        }

        private void SetScreen(FlowScreen screen)
        {
            Screen = screen;
            Cursor = 0;
            _screenVersion++;
            _staleSources = _heldSources;
            _pointerDown = false;
            _menuRepeatTick = 0;
        }

        private enum InputKind
        {
            Key,
            PointerButton,
            PointerMove,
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
            public int Button;
            public int Version;
            public long Seq;
        }
    }
}
