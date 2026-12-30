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
        private readonly TallyRecovery<ShrineRecord> _records;
        private readonly List<Input> _queue = new();
        private readonly List<FlowEvent> _events = new();
        private readonly HashSet<(FlowKey Key, int Source)> _held = new();
        private readonly HashSet<(FlowKey Key, int Source)> _stale = new();
        private double _startTime;
        private double _confirmSince = double.MinValue;
        private long _tick;
        private int _screenVersion;
        private long _inputSeq;
        private int _guardTicks;
        private double? _uncertainAt;
        private double _lastDirection = double.MinValue;
        private double _answerSince = double.MinValue;

        // 進行中の Advance の終わり。ここまでの操作は、途中で変わった選択をまだ見ていない。
        private double _frameEnd = double.MinValue;

        // 曖昧な決定を承認にしなかったとき、ここまでに押し始めた承認のクリックも古い答えとして捨てる。
        private double _unseenUntil = double.MinValue;
        private FlowScreen _remakeFrom;

        public ShrineFlow(SystemicConfig config, FlowSettings settings, ISaveStore store)
        {
            config.Validate();
            settings.Validate();
            _config = config.Copy();
            _settings = settings.Copy();
            _records = new TallyRecovery<ShrineRecord>(new TallySave<ShrineRecord>(
                store, default, record => SaveCodec.Encode(_config, record.Clears, record.SolutionMask),
                Decode, ShrineRecord.Merge));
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
        public bool IsProtected => _records.ReadFailure != null;

        public long Tick => _tick;

        public SystemicConfig Config => _config.Copy();

        /// <summary>未保存・失敗の案内。画面か保存の状態が変わったときだけ作り直す。</summary>
        public string? Notice { get; private set; }

        /// <summary>この画面で行った保存・読み直しに成功した知らせ。画面を移ると消える（成功すると、保存の項目はなくなる）。</summary>
        public string? Outcome { get; private set; }

        /// <summary>画面か項目が変わるたびに進む版。</summary>
        public int MenuVersion => _screenVersion;

        /// <summary>今の画面の項目。毎回作るので、描く側は <see cref="MenuVersion"/> が変わったときだけ取る。</summary>
        public string[] CurrentItems => Menu.Items;

        public void Start(double now)
        {
            // 原点が替わる。進行や確認内容は保ち、以前の時計の操作だけを切り離す。
            _uncertainAt = null;
            _lastDirection = double.MinValue;
            _queue.Clear();
            _held.Clear();
            _stale.Clear();
            _confirmSince = Screen == FlowScreen.RemakeConfirm ? now : double.MinValue;
            _answerSince = double.MinValue;
            _frameEnd = double.MinValue;
            _unseenUntil = double.MinValue;
            _startTime = now;
            _tick = 0;
        }

        public double TimeOf(long tick) => _startTime + (tick / (double)_settings.TickRate);

        /// <summary>確認中、短押しか保持の再通知か特定できない方向を記録する。</summary>
        public void UncertainDirection(double time)
        {
            if (double.IsFinite(time) && Screen == FlowScreen.RemakeConfirm && time >= _confirmSince)
            {
                _queue.Add(new Input
                {
                    Time = time,
                    IsUncertain = true,
                    Version = _screenVersion,
                    Seq = _inputSeq++,
                });
                SortQueue();
            }
        }

        // 決定を挟む複数の通知を登録時にまとめない。省略区間でも選択の不確かさは残す。
        private void MarkUncertain(Input input)
        {
            if (input.Version == _screenVersion && input.Time >= _lastDirection)
            {
                _uncertainAt = Math.Max(input.Time, _uncertainAt ?? input.Time);
            }
        }

        public void Key(double time, FlowKey key, bool down, int source = 0)
        {
            _queue.Add(new Input
            {
                Time = time,
                PressedAt = time,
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
        public void MenuClick(double time, int menuVersion, int index) =>
            MenuClick(time, menuVersion, index, time);

        /// <summary>同じ時計の押下秒で受付資格を、成立秒で処理順と適用 Tick を決める。</summary>
        public void MenuClick(double completedAt, int menuVersion, int index, double pressedAt)
        {
            if (!double.IsFinite(completedAt) || !double.IsFinite(pressedAt) || pressedAt > completedAt) { return; }
            _queue.Add(new Input
            {
                Time = completedAt,
                PressedAt = pressedAt,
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
                PressedAt = time,
                X = target,
                Cast = effect,
                Version = _screenVersion,
                Seq = _inputSeq++,
            });
            SortQueue();
        }

        public void FocusLost()
        {
            // 同じ確認に戻るため、未解決の選択だけを引き継ぐ。
            foreach (var input in _queue)
            {
                if (input.IsUncertain) { MarkUncertain(input); }
            }

            _queue.Clear();
            _held.Clear();
            _stale.Clear();
            if (Screen == FlowScreen.RemakeConfirm)
            {
                // 未適用の取消・方向が失われるので、選択を「やめる」へ戻し、承認には選び直しを求める。
                // 飛ばした方向の曖昧さと描画の期限（_uncertainAt・_unseenUntil）は残す。
                Cursor = 0;
            }

            if (Screen == FlowScreen.Play)
            {
                SetScreen(FlowScreen.Paused);
            }
        }

        public void DropPendingClicks() => _queue.RemoveAll(input => input.IsClick);

        public void Advance(double now)
        {
            _frameEnd = now;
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
                    if (input.IsUncertain) { MarkUncertain(input); continue; }
                    if (input.Cast.HasValue) { continue; }
                    if (Screen == FlowScreen.RemakeConfirm && (input.IsClick || input.Down))
                    {
                        SkipAnswer(input, boundary);
                        continue;
                    }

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
                    if (input.IsUncertain) { MarkUncertain(input); continue; }
                    Apply(input);
                }

                if (Screen == FlowScreen.Play)
                {
                    Session.World.Advance(ReportImpact);
                }
            }
            finally
            {
                // 開始 Tick と連打による延長を含め、実際に待ち終えた Tick 末を使う。
                if (_guardTicks == 1) { _answerSince = TimeOf(_tick + 1); }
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
                // 合算は例外を出さないので、例外で抜けても受理済み。やり直しは Retry だけを呼び、同じクリアを渡し直さない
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
        /// 1 回の操作の結末を、表示と出来事に 1 回だけ写す。例外でも写してから伝わる。
        /// 出来事は、書けたか、書けずに失うものが残るときだけ出す（元の記録が戻っただけ・守って何もしなかったときは出さない）。
        /// </summary>
        private void Save(Action operate)
        {
            try
            {
                operate();
            }
            finally
            {
                Outcome = _records.Result switch
                {
                    RecoveryResult.Saved => Texts.Saved,
                    RecoveryResult.Restored => Texts.ReadBack,
                    _ => null,
                };
                if (_records.Result is RecoveryResult.Saved or RecoveryResult.Failed)
                {
                    _events.Add(_records.Result == RecoveryResult.Saved ? FlowEvent.Saved : FlowEvent.SaveFailed);
                }
            }
        }

        private void Remake()
        {
            SetScreen(_remakeFrom);
            Save(_records.RemakeConfirmed);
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
                Cursor = Math.Max(0, Menu.FirstRecovery);
                RenewMenu();
            }
        }

        /// <summary>今の画面のメニュー。描く名前も、選んだ番号の意味も、ここから決める。</summary>
        private RecoveryMenu Menu => Screen switch
        {
            FlowScreen.Title => WithRecovery(Texts.TitleItems, Texts.TitleItems.Length),
            FlowScreen.HowTo => new("戻る"),
            FlowScreen.Paused => new("続ける", "最初からやり直す", "タイトルへ"),
            FlowScreen.Result => WithRecovery(Texts.ResultItems, 1),
            FlowScreen.RemakeConfirm => new(Texts.RemakeItems),
            _ => new(),
        };

        private RecoveryMenu WithRecovery(string[] items, int at) => new(items, at, _records.Available(), Texts.SaveItem);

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

        /// <summary>確認の答えとして古い：前の画面で押した、確認が始まる前か、決定なら解禁の前に押した。</summary>
        private bool IsOutdated(Input input) =>
            input.Version != _screenVersion || input.PressedAt < _confirmSince ||
            ((input.IsClick || input.Key == FlowKey.Confirm) && input.PressedAt < _answerSince) ||
            (input.IsClick && input.X != 0 && input.PressedAt <= _unseenUntil);

        /// <summary>曖昧な選択への決定は、取消だったかもしれない。結果が描かれる前に押し始めたクリックで承認しない。</summary>
        private void RefuseEarlierClicks(Input input) =>
            _unseenUntil = Math.Max(Math.Max(input.Time, _frameEnd), _unseenUntil);

        /// <summary>
        /// 飛ばした区間で受けた確認への押下。取消だけを成立させ、つくりなおす答えは捨てる。
        /// 方向は動かさずに捨てるので、画面を見て選び直すまで（<see cref="GuardTicks"/> の間に続けた方向も含めて）キーの承認を止める。
        /// </summary>
        private void SkipAnswer(Input input, double boundary)
        {
            if (IsOutdated(input) || (!input.IsClick && _held.Contains((input.Key, input.Source)))) { return; }
            if (!input.IsClick && input.Key is (FlowKey.Up or FlowKey.Down))
            {
                _uncertainAt = boundary + (GuardTicks / (double)_settings.TickRate);
                return;
            }

            var decision = input.IsClick || input.Key == FlowKey.Confirm;
            if (decision && _guardTicks > 0) { return; }
            if (!input.IsClick && input.Key == FlowKey.Confirm && _uncertainAt.HasValue)
            {
                // 捨てた方向の後の決定は取消だったかもしれない。押している途中のクリックも承認にしない。
                RefuseEarlierClicks(input);
                return;
            }

            var cancels = input.IsClick ? input.X == 0 : input.Key == FlowKey.Back || (decision && Cursor == 0);
            if (cancels) { Apply(input); }
        }

        private void Apply(Input input)
        {
            // 受信版が合っても発生時刻が古い押下は保持に入れない。解放は版・時刻を問わず通す。
            if (Screen == FlowScreen.RemakeConfirm && (input.IsClick || input.Down) && IsOutdated(input)) { return; }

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
                    input.X >= 0 && input.X < Menu.Count && !Suppressed())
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
                case FlowKey.Down:
                    if (Screen == FlowScreen.RemakeConfirm)
                    {
                        _lastDirection = Math.Max(input.Time, _lastDirection);
                        if (input.Time >= _uncertainAt && input.Time > _unseenUntil) { _uncertainAt = null; }
                    }

                    MoveCursor(input.Key == FlowKey.Up ? -1 : 1);
                    break;
                case FlowKey.Confirm:
                    if (Suppressed()) { break; }
                    if (Screen == FlowScreen.RemakeConfirm && Cursor == 1 && _uncertainAt.HasValue)
                    {
                        RefuseEarlierClicks(input);
                        // 戻した結果が描かれる前に押した方向では、選び直したことにしない。
                        _uncertainAt = _unseenUntil;
                        MoveCursor(-1);
                        break;
                    }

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
            var count = Menu.Count;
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
            var menu = Menu;
            var action = menu.ActionAt(Cursor);
            if (action != RecoveryAction.None)
            {
                Choose(action);
                return;
            }

            var index = menu.BaseIndexAt(Cursor);
            switch (Screen)
            {
                case FlowScreen.Title:
                    if (index == 1)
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
                    if (index == 1)
                    {
                        StartRun();
                    }
                    else
                    {
                        if (index == 0)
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
                    if (index == 0)
                    {
                        StartRun();
                    }
                    else
                    {
                        ResetSession(FlowScreen.Title);
                    }

                    break;
                case FlowScreen.RemakeConfirm:
                    RunSaveMenu(index == 1 ? Remake : () => SetScreen(_remakeFrom));
                    break;
            }
        }

        /// <summary>保存の項目を選んだ。つくりなおしは、確認の画面を開くだけにする。</summary>
        private void Choose(RecoveryAction action)
        {
            switch (action)
            {
                case RecoveryAction.Retry:
                    RunSaveMenu(() => Save(_records.Retry));
                    break;
                case RecoveryAction.Reload:
                    RunSaveMenu(() => Save(_records.Reload));
                    break;
                case RecoveryAction.Remake:
                    _remakeFrom = Screen;
                    RunSaveMenu(() => SetScreen(FlowScreen.RemakeConfirm));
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
                    Texts.SaveNotice(HasUnsaved, _records.WriteFailure, _records.ReadFailure),
                FlowScreen.RemakeConfirm => null,
                _ => Texts.ShortSaveNotice(HasUnsaved, IsProtected),
            };
            // 項目の意味が替わった Tick の末から次の操作を受け付ける。
            if (Screen == FlowScreen.RemakeConfirm) { _confirmSince = TimeOf(_tick + 1); }
            _uncertainAt = null;
            _lastDirection = double.MinValue;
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
            public double PressedAt;
            public FlowKey Key;
            public bool Down;
            public int Source;
            public int X;
            public int Version;
            public long Seq;
            public bool IsClick;
            public bool IsUncertain;
            public Effect? Cast;
        }
    }
}
