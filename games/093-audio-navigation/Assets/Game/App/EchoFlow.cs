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
        StageClear,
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
        Slow,
        Ping,
        Assist,
        Debug,
    }

    public enum FlowEvent
    {
        MenuMove,
        MenuConfirm,
        MenuBack,
        Collision,
        Ping,
        StageClear,
        Saved,
        SaveFailed,
        Loaded,
    }

    /// <summary>
    /// 画面遷移と入力。入力には起きた時刻と受け取った時点の画面の版を持たせ、
    /// その時刻を含む Tick に当てる。押下・解放は画面が変わっても渡し、
    /// 単発の操作だけを古い画面のものとして捨てる。同時刻の入力は投入順に当てる。
    /// </summary>
    public sealed class EchoFlow
    {
        private readonly EchoConfig _config;
        private readonly FlowSettings _settings;
        private readonly ISaveStore _store;
        private readonly List<Input> _queue = new();
        private readonly List<FlowEvent> _events = new();
        private readonly HashSet<(FlowKey Key, int Source)> _held = new();
        private readonly HashSet<(FlowKey Key, int Source)> _stale = new();
        private int _nextSeed;
        private double _startTime;
        private long _tick;
        private int _screenVersion;
        private long _inputSeq;
        private int _pendingYaw;
        private int _menuHeldDirection;
        private int _menuRepeatTick;
        private int _stageClearWait = -1;
        private int _lastCollisions;

        public EchoFlow(EchoConfig config, FlowSettings settings, ISaveStore store, int firstSeed)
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

        public EchoRun? Run { get; private set; }

        public bool HasSave { get; private set; }

        public string? Notice { get; private set; }

        /// <summary>補助表示（方向と距離）。既定はオフ。</summary>
        public bool Assist { get; private set; }

        /// <summary>音響モデルの数値表示。</summary>
        public bool DebugCues { get; private set; }

        public long Tick => _tick;

        public EchoConfig Config => _config.Copy();

        public string[] CurrentItems => Screen switch
        {
            FlowScreen.Title => Texts.TitleItems(HasSave),
            FlowScreen.HowTo => Texts.HowToItems,
            FlowScreen.Paused => Texts.PauseItems,
            FlowScreen.StageClear => Texts.StageClearItems,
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

        /// <summary>マウス視点の回転量（yaw 単位）。Tick の中で累積する。</summary>
        public void Look(double time, int yawDelta)
        {
            _queue.Add(new Input
            {
                Time = time,
                Kind = InputKind.Look,
                X = yawDelta,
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
            _pendingYaw = 0;
            if (Screen == FlowScreen.Play)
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
            var ping = false;
            while (_queue.Count > 0 && _queue[0].Time < tickEnd)
            {
                var input = _queue[0];
                _queue.RemoveAt(0);
                ping |= Apply(input);
            }

            if (Screen == FlowScreen.Play && Run != null)
            {
                // クリアした Tick に Core は次の問の開始位置へ移る。クリア画面までの待ちでは
                // 押しているキーと視点で次の問を歩かせない（開始位置・向き・衝突 0 のまま渡す）。
                var waiting = _stageClearWait > 0;
                var intent = waiting
                    ? new MoveIntent(0, 0, 0, false, false)
                    : new MoveIntent(
                        Axis(FlowKey.Up, FlowKey.Down),
                        Axis(FlowKey.Right, FlowKey.Left),
                        _pendingYaw,
                        IsHeld(FlowKey.Slow),
                        ping);
                _pendingYaw = 0;
                Run.Step(intent);
                if (Run.TotalCollisions > _lastCollisions)
                {
                    _lastCollisions = Run.TotalCollisions;
                    _events.Add(FlowEvent.Collision);
                }

                if (Run.JustPinged)
                {
                    _events.Add(FlowEvent.Ping);
                }

                if (Run.JustClearedStage)
                {
                    _events.Add(FlowEvent.StageClear);
                    SaveNow();
                    _stageClearWait = Math.Max(1, _settings.StageClearDelayTicks);
                }

                if (_stageClearWait > 0)
                {
                    _stageClearWait--;
                    if (_stageClearWait == 0)
                    {
                        _stageClearWait = -1;
                        SetScreen(Run.Finished ? FlowScreen.Result : FlowScreen.StageClear);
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

            if (!_store.TryWrite(SaveCodec.Encode(Run, _config), out var failure))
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

        private int Axis(FlowKey positive, FlowKey negative) =>
            (IsHeld(positive) ? 1 : 0) - (IsHeld(negative) ? 1 : 0);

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

        private bool Apply(Input input)
        {
            switch (input.Kind)
            {
                case InputKind.Look:
                    if (Screen == FlowScreen.Play && input.Version == _screenVersion)
                    {
                        _pendingYaw += input.X;
                    }

                    return false;
                case InputKind.MenuClick:
                    if (Screen != FlowScreen.Play && input.Version == _screenVersion &&
                        input.X >= 0 && input.X < CurrentItems.Length)
                    {
                        Cursor = input.X;
                        ConfirmMenu();
                    }

                    return false;
                default:
                    return ApplyKey(input);
            }
        }

        private bool ApplyKey(Input input)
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

            if (Screen == FlowScreen.Play)
            {
                switch (input.Key)
                {
                    case FlowKey.Back:
                        SetScreen(FlowScreen.Paused);
                        break;
                    case FlowKey.Ping:
                        return true;
                    case FlowKey.Assist:
                        Assist = !Assist;
                        Notice = Assist ? "補助表示を出しました。" : null;
                        break;
                    case FlowKey.Debug:
                        DebugCues = !DebugCues;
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

            return false;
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
                case FlowScreen.StageClear:
                    Notice = null;
                    SetScreen(FlowScreen.Play);
                    break;
                case FlowScreen.Result:
                    if (Cursor == 0)
                    {
                        NewWorld();
                    }
                    else
                    {
                        Run = null;
                        SetScreen(FlowScreen.Title);
                    }

                    break;
            }
        }

        private void NewWorld()
        {
            Run = new EchoRun(_config, _nextSeed);
            _nextSeed++;
            _lastCollisions = 0;
            _stageClearWait = -1;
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
                HasSave = false;
                return;
            }

            if (!SaveCodec.TryDecode(content, _config, out var run, out var reason))
            {
                Notice = $"セーブデータを読めません：{reason}";
                return;
            }

            Run = run;
            _lastCollisions = run!.TotalCollisions;
            _stageClearWait = -1;
            Notice = null;
            _events.Add(FlowEvent.Loaded);
            SetScreen(run.Finished ? FlowScreen.Result : FlowScreen.Play);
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
            Look,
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
