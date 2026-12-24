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
        RemakeConfirm,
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
        /// <summary>保存の項目を選んだ後、決定とクリックを受け付けない Tick。</summary>
        public const int GuardTicks = 30;

        private readonly SystemicConfig _config;
        private readonly FlowSettings _settings;
        private readonly TallySave<ShrineRecord> _records;
        private readonly List<Input> _queue = new();
        private readonly List<FlowEvent> _events = new();
        private readonly HashSet<(FlowKey Key, int Source)> _held = new();
        private readonly HashSet<(FlowKey Key, int Source)> _stale = new();
        private double _startTime;
        private long _tick;
        private int _screenVersion;
        private long _inputSeq;
        private int _guardTicks;
        private FlowScreen _remakeFrom;

        /// <summary>直近の書き込みが失敗した理由（表示だけに使う）。</summary>
        private string? _writeFailure;

        public ShrineFlow(SystemicConfig config, FlowSettings settings, ISaveStore store)
        {
            config.Validate();
            settings.Validate();
            _config = config.Copy();
            _settings = settings.Copy();
            _records = new TallySave<ShrineRecord>(
                store, default, record => SaveCodec.Encode(_config, record.Clears, record.SolutionMask),
                Decode, ShrineRecord.Merge);
            Session = new Shrine(config);
            RenewMenu();
        }

        public FlowScreen Screen { get; private set; } = FlowScreen.Title;

        public int Cursor { get; private set; }

        public Shrine Session { get; private set; }

        public Effect Selected { get; private set; } = Effect.Fire;

        public int Clears => _records.Total.Clears;

        /// <summary>記録した解法の種類の数。今回の経路は <see cref="Route"/>。</summary>
        public int Solutions => SaveCodec.CountSolutions(_records.Total.SolutionMask);

        /// <summary>書けたと確かめていないクリアがある。</summary>
        public bool HasUnsaved => _records.HasUnsaved;

        /// <summary>元の記録を読めていない。<see cref="Clears"/> と <see cref="Solutions"/> は今回の起動ぶんだけになる。</summary>
        public bool IsProtected =>
            _records.Existing is ExistingSave.Unreadable or ExistingSave.Rejected or ExistingSave.Vanished;

        public long Tick => _tick;

        public SystemicConfig Config => _config.Copy();

        /// <summary>未保存・失敗の案内。画面か保存の状態が変わったときだけ作り直す。</summary>
        public string? Notice { get; private set; }

        /// <summary>この画面で行った保存・読み直しに成功した知らせ。画面を移ると消える（成功すると、保存の項目はなくなる）。</summary>
        public string? Outcome { get; private set; }

        /// <summary>画面か項目が変わるたびに進む版。</summary>
        public int MenuVersion => _screenVersion;

        public string[] CurrentItems => Screen switch
        {
            FlowScreen.Title => WithSaveItems(Texts.TitleItems),
            FlowScreen.HowTo => new[] { "戻る" },
            FlowScreen.Paused => new[] { "続ける", "最初からやり直す", "タイトルへ" },
            FlowScreen.Result => WithSaveItems(Texts.ResultItems),
            FlowScreen.RemakeConfirm => Texts.RemakeItems,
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

        /// <summary>メニューの項目のクリック。<paramref name="menuVersion"/> は、その項目を描いた時の <see cref="MenuVersion"/>。</summary>
        public void MenuClick(double time, int menuVersion, int index)
        {
            _queue.Add(new Input
            {
                Time = time,
                X = index,
                Version = menuVersion,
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

        /// <summary>1 Tick 進める。保存の例外が出ても時計は進み、残りの入力は次の Tick で当てる。</summary>
        public void StepOneTick()
        {
            var tickEnd = TimeOf(_tick + 1);
            try
            {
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
            }
            finally
            {
                _guardTicks = Math.Max(0, _guardTicks - 1);
                _tick++;
            }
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

        /// <summary>渡り直しにする（体が落ちて始めの位置へ戻ったとき）。クリアした後は、その経路を結果として残す。</summary>
        public void ResetCrossing()
        {
            if (Screen is not (FlowScreen.Result or FlowScreen.RemakeConfirm))
            {
                ClearCrossing();
            }
        }

        private void ClearCrossing()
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

        /// <summary>
        /// 祭壇に着いた。画面と出来事を先に決めてから保存するので、保存の成否も例外も進行を変えない。
        /// 結果の画面へ移った後の観測は受け付けないので、1 プレイで 1 回だけ数える。
        /// </summary>
        public void ReachAltar()
        {
            if (Screen != FlowScreen.Play || !Session.AltarReady || Route == CrossingRoute.None)
            {
                return;
            }

            var clear = ShrineRecord.OfClear(Route);
            _events.Add(FlowEvent.Goal);
            SetScreen(FlowScreen.Result);
            try
            {
                // 合算は例外を出さないので、例外で抜けても受理済み。やり直しは Save だけを呼び、同じクリアを渡し直さない
                Save(() => _records.Record(clear));
            }
            finally
            {
                // 保存できたことは、保存の操作をしたときだけ知らせる
                Outcome = null;
                RenewMenu();
            }
        }

        private bool Decode(string content, out ShrineRecord record, out string reason)
        {
            var ok = SaveCodec.TryDecode(content, _config, out var clears, out var solutions, out reason);
            record = new ShrineRecord(clears, solutions);
            return ok;
        }

        /// <summary>
        /// 1 回の保存の結果を、表示と出来事に 1 回だけ写す。例外は写してから伝える。
        /// 出来事は、書けたか、書けずに失うものが残るときだけ出す（元の記録が戻っただけ・守って何もしなかったときは出さない）。
        /// </summary>
        private void Save(Func<SaveWriteResult> write)
        {
            try
            {
                var result = write();
                _writeFailure = result.Status == SaveWriteStatus.Failed ? result.Reason : null;
                if (result.Saved)
                {
                    Outcome = Texts.Saved;
                    _events.Add(FlowEvent.Saved);
                }
                else if (result.Status == SaveWriteStatus.NotAttempted)
                {
                    Outcome = Texts.ReadBack;
                }
                else if (HasUnsaved || result.Status == SaveWriteStatus.Failed)
                {
                    _events.Add(FlowEvent.SaveFailed);
                }
            }
            catch (Exception error)
            {
                _writeFailure = error.Message;
                _events.Add(FlowEvent.SaveFailed);
                throw;
            }
        }

        /// <summary>元の記録を読み直す。書かないので、保存の成否は知らせない。</summary>
        private void Reread()
        {
            _writeFailure = null;
            if (_records.ReloadIfProtected() == ExistingSave.Valid)
            {
                Outcome = Texts.ReadBack;
            }
        }

        /// <summary>
        /// 確認の間に元の記録が読めるようになり、足すクリアもなければ、書き直さない。読み直しと書くかの判定は、共通側の 1 回の読み込みで済ませる。
        /// </summary>
        private void Remake()
        {
            SetScreen(_remakeFrom);
            Save(_records.RemakeUnlessRestored);
        }

        /// <summary>保存の操作を行い、例外でも項目を作り直す。続けて押した決定が次の項目に効かないよう、しばらく止める。</summary>
        private void RunSaveMenu(Action action)
        {
            try
            {
                action();
            }
            finally
            {
                _guardTicks = GuardTicks;
                Cursor = SaveItems().Length > 0 ? SaveItemIndex : 0;
                RenewMenu();
            }
        }

        private int SaveItemIndex => Screen == FlowScreen.Title ? Texts.TitleItems.Length : 1;

        private string[] SaveItems()
        {
            var items = new List<string>();
            if (Screen is FlowScreen.Title or FlowScreen.Result)
            {
                if (HasUnsaved)
                {
                    items.Add(Texts.RetryItem);
                }
                else if (_records.Existing == ExistingSave.Unreadable)
                {
                    items.Add(Texts.RereadItem);
                }

                if (_records.CanRemake)
                {
                    items.Add(Texts.RemakeItem);
                }
            }

            return items.ToArray();
        }

        private string[] WithSaveItems(string[] menu)
        {
            var items = new List<string>(menu);
            items.InsertRange(SaveItemIndex, SaveItems());
            return items.ToArray();
        }

        /// <summary>
        /// 保存の操作の直後の決定とクリックを、前の項目に向けた連打とみなして捨てるか。押す間が空くまで続ける。
        /// </summary>
        private bool Suppressed()
        {
            if (_guardTicks <= 0)
            {
                return false;
            }

            _guardTicks = GuardTicks;
            return true;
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
                    input.X >= 0 && input.X < CurrentItems.Length && !Suppressed())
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
                    if (!Suppressed())
                    {
                        Activate();
                    }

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
                    else if (Screen == FlowScreen.RemakeConfirm)
                    {
                        RunSaveMenu(() => SetScreen(_remakeFrom));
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
            switch (CurrentItems[Cursor])
            {
                case Texts.RetryItem:
                    RunSaveMenu(() => Save(_records.Save));
                    return;
                case Texts.RereadItem:
                    RunSaveMenu(Reread);
                    return;
                case Texts.RemakeItem:
                    _remakeFrom = Screen;
                    RunSaveMenu(() => SetScreen(FlowScreen.RemakeConfirm));
                    return;
            }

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
                    if (Cursor == 0)
                    {
                        StartRun();
                    }
                    else
                    {
                        ResetSession(FlowScreen.Title);
                    }

                    break;
                case FlowScreen.RemakeConfirm:
                    RunSaveMenu(Cursor == 1 ? Remake : () => SetScreen(_remakeFrom));
                    break;
            }
        }

        private void StartRun() => ResetSession(FlowScreen.Play);

        private void ResetSession(FlowScreen screen)
        {
            Session = new Shrine(_config);
            ClearCrossing();
            _impacts.Clear();
            _freeCasts.Clear();
            LastEffectFeedback = "";
            Selected = Effect.Fire;
            SetScreen(screen);
        }

        private void SetScreen(FlowScreen screen)
        {
            Screen = screen;
            Cursor = 0;
            Outcome = null;
            RenewMenu();
        }

        /// <summary>画面か項目の意味が変わった。前に押した入力は効かせず、押したままのキーは押し直しを求める。</summary>
        private void RenewMenu()
        {
            Notice = Screen switch
            {
                FlowScreen.Title or FlowScreen.Result =>
                    Texts.SaveNotice(HasUnsaved, _writeFailure, IsProtected ? _records.ExistingReason : null),
                FlowScreen.RemakeConfirm => null,
                _ => Texts.ShortSaveNotice(HasUnsaved, IsProtected),
            };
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
