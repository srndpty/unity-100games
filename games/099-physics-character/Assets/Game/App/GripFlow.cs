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
        Reset,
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

    /// <summary>画面遷移と進行。物理の観測は Unity 層から受ける。</summary>
    public sealed class GripFlow
    {
        private readonly GripConfig _config;
        private readonly FlowSettings _settings;
        private readonly ISaveStore _store;
        private readonly List<Input> _queue = new();
        private readonly List<FlowEvent> _events = new();
        private readonly HashSet<(FlowKey Key, int Source)> _held = new();
        private readonly HashSet<(FlowKey Key, int Source)> _stale = new();
        private double _startTime;
        private double _playStartedAt;
        private double _completedPlaySeconds;
        private long _tick;
        private int _screenVersion;
        private long _inputSeq;
        private bool _recorded;
        private bool _savePending;
        private string? _saveReadNotice;
        private string? _notice;

        public GripFlow(GripConfig config, FlowSettings settings, ISaveStore store)
        {
            config.Validate();
            settings.Validate();
            _config = config.Copy();
            _settings = settings.Copy();
            _store = store ?? throw new ArgumentNullException(nameof(store));
            ReadSaved(allowMissing: true);
            Session = new GripSession(config);
        }

        public FlowScreen Screen { get; private set; } = FlowScreen.Title;

        public int Cursor { get; private set; }

        public GripSession Session { get; private set; }

        public long BestTicks { get; private set; }

        public int Clears { get; private set; }

        public long Tick => _tick;

        public GripConfig Config => _config.Copy();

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

        public void FocusLost(double now)
        {
            _queue.Clear();
            _held.Clear();
            _stale.Clear();
            if (Screen == FlowScreen.Play)
            {
                SetScreen(FlowScreen.Paused, now);
            }
        }

        public void DropPendingClicks() => _queue.RemoveAll(input => input.IsClick);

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
                var boundary = TimeOf(_tick);
                while (_queue.Count > 0 && _queue[0].Time < boundary)
                {
                    var input = _queue[0];
                    _queue.RemoveAt(0);
                    if (input.IsClick)
                    {
                        continue;
                    }

                    var key = (input.Key, input.Source);
                    if (input.Down)
                    {
                        _held.Add(key);
                        _stale.Add(key);
                    }
                    else
                    {
                        _held.Remove(key);
                        _stale.Remove(key);
                    }
                }
            }

            UpdateElapsed(now);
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

            _tick++;
            UpdateElapsed(tickEnd);
        }

        private void UpdateElapsed(double now)
        {
            if (Screen == FlowScreen.Play)
            {
                var playSeconds = _completedPlaySeconds + Math.Max(0d, now - _playStartedAt);
                Session.SetElapsedTicks((long)Math.Min(int.MaxValue, playSeconds * _settings.TickRate));
            }
        }

        public List<FlowEvent> TakeEvents()
        {
            var taken = new List<FlowEvent>(_events);
            _events.Clear();
            return taken;
        }

        /// <summary>圧力スイッチの観測。</summary>
        public void ObserveSwitch(bool pressed)
        {
            if (Screen == FlowScreen.Play && Session.SetSwitch(pressed))
            {
                _events.Add(FlowEvent.Door);
            }
        }

        /// <summary>区間到達の観測。</summary>
        public void ObserveSection(int section, double? now = null)
        {
            if (Screen != FlowScreen.Play)
            {
                return;
            }

            var observedAt = now ?? TimeOf(_tick);
            UpdateElapsed(observedAt);
            if (!Session.CompleteSection(section))
            {
                return;
            }

            if (Session.Finished)
            {
                Finish(observedAt);
            }
        }

        /// <summary>物理暴走なら安全リセットし、戻るチェックポイントを返す。</summary>
        public int ObserveBody(BodyObservation body)
        {
            if (Screen == FlowScreen.Play && Session.IsRunaway(body))
            {
                return Session.SafeReset();
            }

            return -1;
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
                    SaveCodec.Encode(_config, (int)Math.Min(BestTicks, int.MaxValue), Clears),
                    out var failure))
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

        private void Finish(double now)
        {
            if (!_recorded)
            {
                _recorded = true;
                Clears = Math.Min(SaveCodec.MaxValue, Clears + 1);
                if (BestTicks == 0 || Session.ElapsedTicks < BestTicks)
                {
                    BestTicks = Math.Max(1, Session.ElapsedTicks);
                }

                SaveNow();
            }

            _events.Add(FlowEvent.Goal);
            SetScreen(FlowScreen.Result, now);
        }

        private bool ReadSaved(bool allowMissing)
        {
            var read = _store.TryRead(out var content, out var failure);
            if (read == SaveReadStatus.Missing && allowMissing)
            {
                return true;
            }

            if (read == SaveReadStatus.Loaded &&
                SaveCodec.TryDecode(content, _config, out var best, out var clears, out failure))
            {
                if (best > 0 && (BestTicks == 0 || best < BestTicks))
                {
                    BestTicks = best;
                }

                Clears = Math.Min(SaveCodec.MaxValue, Clears + clears);
                _saveReadNotice = null;
                return true;
            }

            if (read == SaveReadStatus.Missing)
            {
                failure = "既存のセーブが見つかりません。";
            }

            _saveReadNotice = $"記録を読み込めませんでした：{failure} 元の記録を保護しています。";
            return false;
        }

        private void Apply(Input input)
        {
            if (input.IsClick)
            {
                if (input.Version == _screenVersion && Screen != FlowScreen.Play &&
                    input.X >= 0 && input.X < CurrentItems.Length)
                {
                    Cursor = input.X;
                    Activate(input.Time);
                }

                return;
            }

            if (!input.Down)
            {
                _held.Remove((input.Key, input.Source));
                _stale.Remove((input.Key, input.Source));
                return;
            }

            if (!_held.Add((input.Key, input.Source)) ||
                _stale.Contains((input.Key, input.Source)) ||
                input.Version != _screenVersion)
            {
                return;
            }

            if (Screen == FlowScreen.Play)
            {
                if (input.Key == FlowKey.Back)
                {
                    SetScreen(FlowScreen.Paused, input.Time);
                }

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
                    Activate(input.Time);
                    break;
                case FlowKey.Back:
                    if (Screen == FlowScreen.HowTo)
                    {
                        SetScreen(FlowScreen.Title, input.Time);
                        _events.Add(FlowEvent.MenuBack);
                    }
                    else if (Screen == FlowScreen.Paused)
                    {
                        SetScreen(FlowScreen.Play, input.Time);
                        _events.Add(FlowEvent.MenuBack);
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

        private void Activate(double time)
        {
            _events.Add(FlowEvent.MenuConfirm);
            switch (Screen)
            {
                case FlowScreen.Title:
                    if (Cursor == 1)
                    {
                        SetScreen(FlowScreen.HowTo, time);
                    }
                    else
                    {
                        StartRun(time);
                    }

                    break;
                case FlowScreen.HowTo:
                    SetScreen(FlowScreen.Title, time);
                    break;
                case FlowScreen.Paused:
                    SetScreen(Cursor == 0 ? FlowScreen.Play : FlowScreen.Title, time);
                    break;
                case FlowScreen.Result:
                    if (_savePending && Cursor == 1)
                    {
                        SaveNow();
                    }
                    else if (Cursor == 0)
                    {
                        StartRun(time);
                    }
                    else
                    {
                        SetScreen(FlowScreen.Title, time);
                    }

                    break;
            }
        }

        private void StartRun(double time)
        {
            Session = new GripSession(_config);
            _recorded = false;
            _completedPlaySeconds = 0d;
            SetScreen(FlowScreen.Play, time);
        }

        private void SetScreen(FlowScreen screen, double time)
        {
            if (Screen == FlowScreen.Play)
            {
                UpdateElapsed(time);
                _completedPlaySeconds += Math.Max(0d, time - _playStartedAt);
            }
            else if (screen == FlowScreen.Play)
            {
                _playStartedAt = time;
            }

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
