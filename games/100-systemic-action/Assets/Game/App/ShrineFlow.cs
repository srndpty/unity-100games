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
        Effect,
        Goal,
        Saved,
        SaveFailed,
    }

    /// <summary>画面遷移と進行。作用は Core の世界へ渡す。</summary>
    public enum CrossingRoute
    {
        None, Bridge, FloatingPlank,
    }

    public sealed class ShrineFlow
    {
        private readonly SystemicConfig _config;
        private readonly FlowSettings _settings;
        private readonly ISaveStore _store;
        private readonly List<Input> _queue = new();
        private readonly List<FlowEvent> _events = new();
        private readonly HashSet<(FlowKey Key, int Source)> _held = new();
        private readonly HashSet<(FlowKey Key, int Source)> _stale = new();
        private double _startTime;
        private long _tick;
        private int _screenVersion;
        private long _inputSeq;
        private bool _recorded;
        private bool _savePending;
        private string? _saveReadNotice;
        private string? _notice;

        public ShrineFlow(SystemicConfig config, FlowSettings settings, ISaveStore store)
        {
            config.Validate();
            settings.Validate();
            _config = config.Copy();
            _settings = settings.Copy();
            _store = store ?? throw new ArgumentNullException(nameof(store));
            ReadSaved(allowMissing: true);
            Session = new Shrine(config);
        }

        public FlowScreen Screen { get; private set; } = FlowScreen.Title;

        public int Cursor { get; private set; }

        public Shrine Session { get; private set; }

        public Effect Selected { get; private set; } = Effect.Fire;

        public int Clears { get; private set; }

        private int _solutionMask;
        public int Solutions => SaveCodec.CountSolutions(_solutionMask);

        public long Tick => _tick;

        public SystemicConfig Config => _config.Copy();

        public string? Notice
        {
            get => _saveReadNotice ?? _notice;
            private set => _notice = value;
        }

        public string[] CurrentItems => Screen switch
        {
            FlowScreen.Title => Texts.TitleItems,
            FlowScreen.HowTo => new[] { "戻る" },
            FlowScreen.Paused => new[] { "続ける", "最初からやり直す", "タイトルへ" },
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

        public void QueueCast(double time, int target, Effect effect)
        {
            _queue.Add(new Input
            {
                Time = time,
                X = target,
                Cast = effect,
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
                    if (input.IsClick || input.Cast.HasValue)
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
                Session.World.Advance(ReportImpact);
            }

            _tick++;
        }

        public List<FlowEvent> TakeEvents()
        {
            var taken = new List<FlowEvent>(_events);
            _events.Clear();
            return taken;
        }

        public void SelectEffect(Effect effect)
        {
            if (Screen == FlowScreen.Play && effect is >= Effect.Fire and <= Effect.Electric)
            {
                Selected = effect;
            }
        }

        /// <summary>対象へ選択中の作用を適用する。</summary>
        public void ApplyEffect(int entityId)
        {
            if (Screen != FlowScreen.Play)
            {
                return;
            }

            Session.ApplyEffect(entityId, Selected, ReportImpact);
        }

        private readonly List<Impact> _impacts = new();
        private readonly List<Effect> _freeCasts = new();

        public Effect[] TakeFreeCasts()
        {
            var result = _freeCasts.ToArray();
            _freeCasts.Clear();
            return result;
        }

        public string LastEffectFeedback { get; private set; } = "";
        public CrossingRoute Route { get; private set; }
        private CrossingRoute _pendingCrossing;

        public void ObserveCrossingSupport(CrossingRoute support)
        {
            if (Screen == FlowScreen.Play && Route == CrossingRoute.None &&
                support is CrossingRoute.Bridge or CrossingRoute.FloatingPlank)
            {
                _pendingCrossing = support;
            }
        }

        public void ObserveCrossingBank(bool east)
        {
            if (Screen != FlowScreen.Play)
            {
                return;
            }
            if (!east)
            {
                ResetCrossing();
            }
            else if (_pendingCrossing != CrossingRoute.None)
            {
                Route = _pendingCrossing;
                _pendingCrossing = CrossingRoute.None;
            }
        }

        public void ResetCrossing()
        {
            Route = CrossingRoute.None;
            _pendingCrossing = CrossingRoute.None;
        }

        public void ReportFreeCast() => ReportFreeCast(Selected);

        private void ReportFreeCast(Effect effect)
        {
            if (Screen == FlowScreen.Play)
            {
                LastEffectFeedback = $"{Texts.EffectName(effect)}を放った";
            }
        }

        private void ReportImpact(Impact impact)
        {
            _impacts.Add(impact);
            LastEffectFeedback = Texts.ImpactLine(Session.World.Get(impact.Target).Name, impact);
        }

        public IEnumerable<Impact> TakeImpacts()
        {
            var result = _impacts.ToArray();
            _impacts.Clear();
            return result;
        }

        public void ReachAltar()
        {
            if (Screen != FlowScreen.Play || !Session.AltarReady || Route == CrossingRoute.None || _recorded)
            {
                return;
            }

            _recorded = true;
            Clears = Math.Min(SaveCodec.MaxValue, Clears + 1);
            _solutionMask |= Route == CrossingRoute.FloatingPlank ? 2 : 1;
            SaveNow();
            _events.Add(FlowEvent.Goal);
            SetScreen(FlowScreen.Result);
        }

        public bool SaveNow()
        {
            if (_saveReadNotice != null && !ReadSaved(allowMissing: false))
            {
                _savePending = true;
                return false;
            }

            if (!_store.TryWrite(
                    SaveCodec.Encode(_config, Clears, _solutionMask), out var failure))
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

        private bool ReadSaved(bool allowMissing)
        {
            var read = _store.TryRead(out var content, out var failure);
            if (read == SaveReadStatus.Missing && allowMissing)
            {
                return true;
            }

            if (read == SaveReadStatus.Loaded &&
                SaveCodec.TryDecode(content, _config, out var clears, out var solutions, out failure))
            {
                Clears = Math.Min(SaveCodec.MaxValue, Clears + clears);
                _solutionMask |= solutions;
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
            if (input.Cast is Effect effect)
            {
                if (input.Version == _screenVersion && Screen == FlowScreen.Play)
                {
                    if (input.X >= 0)
                    {
                        Session.ApplyEffect(input.X, effect, ReportImpact);
                    }
                    else
                    {
                        ReportFreeCast(effect);
                        _freeCasts.Add(effect);
                    }
                }

                return;
            }

            if (input.IsClick)
            {
                if (input.Version == _screenVersion && Screen != FlowScreen.Play &&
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
                    SetScreen(FlowScreen.Paused);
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
                    Activate();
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
                    if (Cursor == 1)
                    {
                        SetScreen(FlowScreen.HowTo);
                    }
                    else
                    {
                        StartRun();
                    }

                    break;
                case FlowScreen.HowTo:
                    SetScreen(FlowScreen.Title);
                    break;
                case FlowScreen.Paused:
                    if (Cursor == 1)
                    {
                        StartRun();
                    }
                    else
                    {
                        if (Cursor == 0)
                        {
                            SetScreen(FlowScreen.Play);
                        }
                        else
                        {
                            ResetSession(FlowScreen.Title);
                        }
                    }
                    break;
                case FlowScreen.Result:
                    if (_savePending && Cursor == 1)
                    {
                        SaveNow();
                    }
                    else if (Cursor == 0)
                    {
                        StartRun();
                    }
                    else
                    {
                        ResetSession(FlowScreen.Title);
                    }

                    break;
            }
        }

        private void StartRun() => ResetSession(FlowScreen.Play);

        private void ResetSession(FlowScreen screen)
        {
            Session = new Shrine(_config);
            ResetCrossing();
            _impacts.Clear();
            _freeCasts.Clear();
            LastEffectFeedback = "";
            Selected = Effect.Fire;
            _recorded = false;
            SetScreen(screen);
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
            public Effect? Cast;
        }
    }
}
