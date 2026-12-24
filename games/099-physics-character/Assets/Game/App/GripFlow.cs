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
        /// <summary>保存の項目を選んだ後、決定とクリックを受け付けない Tick。</summary>
        public const int GuardTicks = 30;

        private readonly GripConfig _config;
        private readonly FlowSettings _settings;
        private readonly TallySave<GripRecord> _records;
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
        private int _guardTicks;
        private FlowScreen _remakeFrom;

        /// <summary>合算の例外で <see cref="_records"/> がまだ受理していないクリア。受理されたら null にする。</summary>
        private GripRecord? _unaccepted;

        /// <summary>直近の書き込みが失敗した理由（表示だけに使う）。</summary>
        private string? _writeFailure;

        public GripFlow(GripConfig config, FlowSettings settings, ISaveStore store)
            : this(config, settings, store, GripRecord.Merge)
        {
        }

        /// <summary>合算の失敗を起こすテストのための口。</summary>
        internal GripFlow(
            GripConfig config, FlowSettings settings, ISaveStore store,
            Func<GripRecord, GripRecord, GripRecord> merge)
        {
            config.Validate();
            settings.Validate();
            _config = config.Copy();
            _settings = settings.Copy();
            _records = new TallySave<GripRecord>(
                store, default, record => SaveCodec.Encode(_config, record.BestTicks, record.Clears), Decode, merge);
            Session = new GripSession(config);
            RenewMenu();
        }

        public FlowScreen Screen { get; private set; } = FlowScreen.Title;

        public int Cursor { get; private set; }

        public GripSession Session { get; private set; }

        public long BestTicks => _records.Total.BestTicks;

        public int Clears => _records.Total.Clears;

        /// <summary>書けたと確かめていないクリアがある。</summary>
        public bool HasUnsaved => _records.HasUnsaved || _unaccepted != null;

        /// <summary>元の記録を読めていない。<see cref="Clears"/> と <see cref="BestTicks"/> は今回の起動ぶんだけになる。</summary>
        public bool IsProtected =>
            _records.Existing is ExistingSave.Unreadable or ExistingSave.Rejected or ExistingSave.Vanished;

        public long Tick => _tick;

        public GripConfig Config => _config.Copy();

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
            FlowScreen.Paused => new[] { "続ける", "タイトルへ" },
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
            }
            finally
            {
                _guardTicks = Math.Max(0, _guardTicks - 1);
                _tick++;
                UpdateElapsed(tickEnd);
            }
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

        /// <summary>
        /// ゴールした。画面と出来事を先に決めてから保存するので、保存の成否も例外も進行を変えない。
        /// 区間の達成は <see cref="GripSession.CompleteSection"/> が 1 回だけ受け付けるので、1 プレイで 1 回だけ来る。
        /// </summary>
        private void Finish(double now)
        {
            _events.Add(FlowEvent.Goal);
            SetScreen(FlowScreen.Result, now);
            var clear = GripRecord.OfClear(Session.ElapsedTicks);
            _unaccepted = _unaccepted is { } kept ? GripRecord.Merge(kept, clear) : clear;
            try
            {
                Save(Submit);
            }
            finally
            {
                // 保存できたことは、保存の操作をしたときだけ知らせる
                Outcome = null;
                RenewMenu();
            }
        }

        private bool Decode(string content, out GripRecord record, out string reason)
        {
            var ok = SaveCodec.TryDecode(content, _config, out var best, out var clears, out reason);
            record = new GripRecord(clears, best);
            return ok;
        }

        /// <summary>まだ受理されていないクリアは渡し直し、受理済みの分は書き直すだけにする（二重に数えない）。</summary>
        private SaveWriteResult Submit()
        {
            if (_unaccepted is not { } clear)
            {
                return _records.Save();
            }

            var accepted = false;
            try
            {
                return _records.Record(clear, out accepted);
            }
            finally
            {
                if (accepted)
                {
                    _unaccepted = null;
                }
            }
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
        private void Remake(double time)
        {
            SetScreen(_remakeFrom, time);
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

                // 未受理のクリアは、つくりなおしで書く中身に入らない。先に再試行で受理させる
                if (_records.CanRemake && _unaccepted == null)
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
            if (input.IsClick)
            {
                if (input.Version == _screenVersion && Screen != FlowScreen.Play &&
                    input.X >= 0 && input.X < CurrentItems.Length && !Suppressed())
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
                    if (!Suppressed())
                    {
                        Activate(input.Time);
                    }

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
                    else if (Screen == FlowScreen.RemakeConfirm)
                    {
                        RunSaveMenu(() => SetScreen(_remakeFrom, input.Time));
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
            switch (CurrentItems[Cursor])
            {
                case Texts.RetryItem:
                    RunSaveMenu(() => Save(Submit));
                    return;
                case Texts.RereadItem:
                    RunSaveMenu(Reread);
                    return;
                case Texts.RemakeItem:
                    _remakeFrom = Screen;
                    RunSaveMenu(() => SetScreen(FlowScreen.RemakeConfirm, time));
                    return;
            }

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
                    if (Cursor == 0)
                    {
                        StartRun(time);
                    }
                    else
                    {
                        SetScreen(FlowScreen.Title, time);
                    }

                    break;
                case FlowScreen.RemakeConfirm:
                    if (Cursor == 1)
                    {
                        RunSaveMenu(() => Remake(time));
                    }
                    else
                    {
                        RunSaveMenu(() => SetScreen(_remakeFrom, time));
                    }

                    break;
            }
        }

        private void StartRun(double time)
        {
            Session = new GripSession(_config);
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
        }
    }
}
