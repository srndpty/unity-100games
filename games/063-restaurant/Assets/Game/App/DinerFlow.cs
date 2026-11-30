using System;
using System.Collections.Generic;
using Game.Core;
using IntGeometry;

namespace Game.App
{
    public enum FlowScreen
    {
        Title,
        HowTo,

        /// <summary>営業中（閉店後に残った客の対応も含む）。</summary>
        Service,
        Paused,

        /// <summary>「本日の営業終了」。売上が確定した後、結果へ移るまで。</summary>
        Closing,

        Result,
    }

    /// <summary>店の中のクリックが指した物。</summary>
    public enum ClickTargetKind
    {
        None,
        Queue,
        Table,
        Pass,
    }

    public readonly struct ClickTarget
    {
        public ClickTarget(ClickTargetKind kind, int index)
        {
            Kind = kind;
            Index = index;
        }

        public ClickTargetKind Kind { get; }

        /// <summary>行列の枠・席・料理口の枠の番号。</summary>
        public int Index { get; }
    }

    /// <summary>
    /// 画面の流れと、クリックを給仕の作業の予約に変える窓口。
    /// 入力は意図の列にため、起きた時刻を含む Tick に効かせる（022・056）。時刻まで進めて画面が変わったら、その意図と残りを捨てる（060・061）。
    /// 一時停止・フォーカス喪失の間は Tick が止まる（044）。メニューの項目のクリックは押したときの画面の版と照合する（033・044）。
    /// 予約は作業の番号で取り消す（059）。予約を送るたびに <see cref="Submitted"/> を増やし、結果を <see cref="LastResult"/> に残す（操縦役が確かめる、048）。
    /// </summary>
    public sealed class DinerFlow
    {
        public const int TitleStart = 0;
        public const int TitleHowTo = 1;
        public const int TitleQuit = 2;
        public const int TitleCount = 3;

        public const int PauseResume = 0;
        public const int PauseTitle = 1;
        public const int PauseCount = 2;

        public const int ResultAgain = 0;
        public const int ResultTitle = 1;
        public const int ResultCount = 2;

        private readonly DinerConfig _config;
        private readonly FlowSettings _settings;
        private readonly Queue<Intent> _intents = new();
        private int _nextSeed;
        private double _now = double.NaN;
        private double _origin;
        private long _ticksDone;
        private int _frameBudget;
        private int _phaseTicks;
        private int _noticeTicks;
        private double _focusRegainedAt = double.NaN;

        public DinerFlow(DinerConfig config, int firstSeed, FlowSettings? settings = null)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            settings ??= new FlowSettings();
            var errors = new List<string>();
            errors.AddRange(config.Validate(DinerLayout.Default()));
            errors.AddRange(settings.Validate());
            if (errors.Count > 0) { throw new ArgumentException("設定が範囲外です: " + string.Join(" / ", errors)); }
            _config = config.Copy();
            _settings = settings.Copy();
            _nextSeed = firstSeed;
        }

        public FlowScreen Screen { get; private set; } = FlowScreen.Title;

        /// <summary>画面の版。画面の切り替え・メニューの値・選択・案内の変化で進む。</summary>
        public int Version { get; private set; }

        public AudioCues Cues { get; } = new();

        public bool QuitRequested { get; private set; }

        public bool HasFocus { get; private set; } = true;

        public int MenuCursor { get; private set; }

        /// <summary>遊んでいる 1 日（タイトル・遊び方では null）。結果の画面でも最後の 1 日を持つ。</summary>
        public Day? Day { get; private set; }

        /// <summary>試合の通し番号（表示の更新で試合の切り替えを見分ける、052）。</summary>
        public int Serial { get; private set; }

        /// <summary>案内のために選んでいる行列の組（なければ -1）。</summary>
        public int SelectedParty { get; private set; } = -1;

        /// <summary>拒否の理由などの案内（空なら出さない）。</summary>
        public string Notice { get; private set; } = "";

        /// <summary>送った予約・取り消しの数。</summary>
        public int Submitted { get; private set; }

        /// <summary>最後に送った予約の依頼。</summary>
        public TaskRequest LastRequest { get; private set; }

        /// <summary>最後に送った予約・取り消しの結果。</summary>
        public Refusal LastResult { get; private set; }

        /// <summary>「本日の営業終了」の残り Tick。</summary>
        public int ClosingTicksLeft => Screen == FlowScreen.Closing ? Math.Max(0, _settings.ClosingTicks - _phaseTicks) : 0;

        public static string RefusalText(Refusal r) => r switch
        {
            Refusal.Closed => "本日の営業は終わりました",
            Refusal.QueueFull => "予約がいっぱいです",
            Refusal.NoSuchParty => "そのお客さまはいません",
            Refusal.NoSuchTable => "席がありません",
            Refusal.NoSuchTask => "その作業はありません",
            Refusal.TooLarge => "人数に席が足りません",
            Refusal.TableNotClean => "その席は空いていません",
            Refusal.PartyNotQueued => "そのお客さまは案内済みです",
            Refusal.AlreadyReserved => "もう予約してあります",
            Refusal.NotWaitingOrder => "まだ注文が決まっていません",
            Refusal.NotReady => "料理がまだできていません",
            Refusal.NotWaitingFood => "料理を待っていません",
            Refusal.NotWaitingCheck => "まだお会計ではありません",
            Refusal.NotDirty => "その席に今やることはありません",
            Refusal.TaskLocked => "始めた作業は取り消せません",
            Refusal.NothingToDo => "ここに今やることはありません",
            _ => r.ToString(),
        };

        /// <summary>店の中の座標が指す物（席・行列の組・料理口の料理）。何もなければ None。</summary>
        public static ClickTarget Resolve(DinerLayout layout, Vec2i point)
        {
            for (var i = 0; i < layout.Tables.Count; i++)
            {
                if (layout.TableArea(i).Contains(point)) { return new ClickTarget(ClickTargetKind.Table, i); }
            }

            for (var i = 0; i < layout.QueueSlots.Count; i++)
            {
                if (layout.QueueArea(i).Contains(point)) { return new ClickTarget(ClickTargetKind.Queue, i); }
            }

            for (var i = 0; i < layout.PassSlots.Count; i++)
            {
                if (layout.PassArea(i).Contains(point)) { return new ClickTarget(ClickTargetKind.Pass, i); }
            }

            return new ClickTarget(ClickTargetKind.None, -1);
        }

        // ---- 入力 ----

        /// <summary>意図をためる。フォーカスを失っている間に届いた意図は捨てる。</summary>
        public void Enqueue(Intent intent)
        {
            if (!HasFocus) { return; }
            _intents.Enqueue(intent);
        }

        /// <summary>1 フレームの処理：たまった入力を起きた順に、その時刻までの Tick を進めてから当てはめ、最後に <paramref name="now"/>（秒）までの Tick を進める。</summary>
        public void Advance(double now)
        {
            if (!double.IsFinite(now)) { return; }
            if (double.IsNaN(_now)) { _now = now; }
            _frameBudget = _settings.MaxTicksPerFrame;
            while (_intents.Count > 0)
            {
                var intent = _intents.Dequeue();
                var time = double.IsFinite(intent.Time) ? Math.Min(intent.Time, now) : _now;
                var screen = Screen;
                var serial = Serial;
                AdvanceTo(time);
                if (time > _now) { _now = time; }

                // その時刻までの Tick で画面が変わった（閉店した）なら、この入力は前の画面で押したもの。残りも捨てる。
                if (Screen != screen || Serial != serial)
                {
                    _intents.Clear();
                    break;
                }

                ApplyOne(intent);
            }

            AdvanceTo(now);
            if (now > _now) { _now = now; }
        }

        /// <summary>時計を使わずに、たまった入力を当ててから Tick を進める（テスト・撮影・操縦役）。</summary>
        public void StepTicks(int ticks)
        {
            FlushIntents();
            for (var i = 0; i < ticks; i++) { TickOnce(); }
        }

        public void FlushIntents()
        {
            while (_intents.Count > 0) { ApplyOne(_intents.Dequeue()); }
        }

        /// <summary>
        /// フォーカスを失ったら保留の入力を捨て、営業中なら一時停止にする（戻っても手で再開する）。
        /// 戻ったときは時刻を覚え、その前後に起きたクリック（ウィンドウを選び直すクリック）を捨てる（010）。
        /// </summary>
        public void OnFocusChanged(bool hasFocus, double time = double.NaN)
        {
            HasFocus = hasFocus;
            if (hasFocus)
            {
                _focusRegainedAt = time;
                return;
            }

            _intents.Clear();
            if (Screen == FlowScreen.Service) { Pause(); }
        }

        // ---- 内部：時計 ----

        private bool IsTicking => Screen is FlowScreen.Service or FlowScreen.Closing;

        private void AdvanceTo(double time)
        {
            if (!IsTicking || !HasFocus) { return; }
            var elapsed = Math.Floor((time - _origin) * FlowSettings.TickRate);
            if (elapsed <= _ticksDone) { return; }
            var target = elapsed > long.MaxValue / 2 ? long.MaxValue / 2 : (long)elapsed;
            if (target - _ticksDone > _frameBudget) { _ticksDone = target - _frameBudget; }
            while (_ticksDone < target && IsTicking && _frameBudget > 0)
            {
                _ticksDone++;
                _frameBudget--;
                TickOnce();
            }
        }

        private void RestartClock()
        {
            _origin = double.IsNaN(_now) ? 0 : _now;
            _ticksDone = 0;
        }

        private void TickOnce()
        {
            if (!IsTicking || !HasFocus) { return; }
            if (_noticeTicks > 0 && --_noticeTicks == 0)
            {
                Notice = "";
                Version++;
            }

            if (Screen == FlowScreen.Closing)
            {
                if (++_phaseTicks >= _settings.ClosingTicks) { ToResult(); }
                return;
            }

            var day = Day!;
            day.Step();
            Collect(day);
            if (SelectedParty >= 0 && day.Parties[SelectedParty].State != PartyState.Queued) { SetSelection(-1); }
            if (day.IsClosed)
            {
                Cues.Close++;
                SetSelection(-1);
                _phaseTicks = 0;
                SetScreen(FlowScreen.Closing);
            }
        }

        /// <summary>出来事から音を決める（Step の後と、命令の直後の両方で呼ぶ。命令の出来事は次の Step の始めに消えるので、ここで数えた分だけ拾う、060）。</summary>
        private void Collect(Day day, int from = 0)
        {
            for (var i = from; i < day.Events.Count; i++)
            {
                switch (day.Events[i].Kind)
                {
                    case DayEventKind.Arrived: Cues.Arrive++; break;
                    case DayEventKind.Seated: Cues.Seat++; break;
                    case DayEventKind.Ordered: Cues.Order++; break;
                    case DayEventKind.Cooked: Cues.Cooked++; break;
                    case DayEventKind.Served: Cues.Serve++; break;
                    case DayEventKind.Paid: Cues.Pay++; break;
                    case DayEventKind.LeftAngry:
                        Cues.Angry++;
                        SetNotice("待ちきれずにお客さまが帰りました（お代はいただけません）");
                        break;
                    case DayEventKind.TurnedAway:
                        Cues.Angry++;
                        SetNotice("行列がいっぱいで、お客さまが入れずに帰りました");
                        break;
                    case DayEventKind.TaskExpired:
                        Cues.Reject++;
                        SetNotice("予約していた作業が取り消されました（" + RefusalText(day.Events[i].Refusal) + "）");
                        break;
                    default:
                        break;
                }
            }
        }

        // ---- 内部：入力 ----

        private void ApplyOne(Intent intent)
        {
            var screen = Screen;
            Apply(intent);
            if (Screen != screen) { _intents.Clear(); }
        }

        private void Apply(Intent intent)
        {
            // フォーカスを失っている間は当てはめない（喪失の通知の後に届いた入力も遷移させない）
            if (!HasFocus) { return; }
            if (intent.IsPointer && double.IsFinite(_focusRegainedAt) && double.IsFinite(intent.Time) && Math.Abs(intent.Time - _focusRegainedAt) <= _settings.FocusGuardSeconds)
            {
                return;
            }

            if (intent.Kind == IntentKind.MenuPick && intent.Version != Version) { return; }
            switch (Screen)
            {
                case FlowScreen.Title:
                    Menu(intent, TitleCount, ConfirmTitle);
                    break;
                case FlowScreen.HowTo:
                    if (intent.Kind == IntentKind.Key || intent.Kind == IntentKind.MenuPick || intent.Kind == IntentKind.Back) { ToTitle(); }
                    break;
                case FlowScreen.Service:
                    ApplyService(intent);
                    break;
                case FlowScreen.Paused:
                    if (intent.Kind == IntentKind.Key && intent.Key == InputKey.Cancel) { Resume(); }
                    else { Menu(intent, PauseCount, ConfirmPause); }
                    break;
                case FlowScreen.Closing:
                    break;
                case FlowScreen.Result:
                    Menu(intent, ResultCount, ConfirmResult);
                    break;
                default:
                    throw new InvalidOperationException($"未知の画面 {Screen}");
            }
        }

        private void ApplyService(Intent intent)
        {
            var day = Day!;
            switch (intent.Kind)
            {
                case IntentKind.Key:
                    if (intent.Key == InputKey.Cancel) { Pause(); }
                    return;
                case IntentKind.Back:
                    if (SelectedParty >= 0)
                    {
                        SetSelection(-1);
                        Cues.Cancel++;
                        return;
                    }

                    var last = day.LastCancelableTask();
                    if (last < 0)
                    {
                        Cues.Reject++;
                        SetNotice("取り消せる予約はありません");
                        return;
                    }

                    CancelTask(day, last);
                    return;
                case IntentKind.CancelTask:
                    CancelTask(day, intent.Value);
                    return;
                case IntentKind.Select:
                    Select(day, Resolve(day.Layout, new Vec2i(intent.X, intent.Y)));
                    return;
                default:
                    return;
            }
        }

        private void Select(Day day, ClickTarget target)
        {
            switch (target.Kind)
            {
                case ClickTargetKind.Queue:
                    if (target.Index >= day.Queue.Count)
                    {
                        SetSelection(-1);
                        return;
                    }

                    var party = day.Queue[target.Index];
                    if (SelectedParty == party)
                    {
                        SetSelection(-1);
                        Cues.Cancel++;
                        return;
                    }

                    SetSelection(party);
                    Cues.Pick++;
                    return;
                case ClickTargetKind.Table:
                    if (SelectedParty >= 0)
                    {
                        if (Submit(day, Game.Core.Day.Seat(SelectedParty, target.Index))) { SetSelection(-1); }
                        return;
                    }

                    Submit(day, day.ForTable(target.Index));
                    return;
                case ClickTargetKind.Pass:
                    Submit(day, day.ForPass(target.Index));
                    return;
                default:
                    if (SelectedParty >= 0) { SetSelection(-1); }
                    return;
            }
        }

        private bool Submit(Day day, TaskRequest request)
        {
            var from = day.Events.Count;
            var result = day.Reserve(request);
            Submitted++;
            LastRequest = request;
            LastResult = result.Refusal;
            Collect(day, from);
            Version++;
            if (result.Accepted)
            {
                Cues.Reserve++;
                return true;
            }

            Cues.Reject++;
            SetNotice(RefusalText(result.Refusal));
            return false;
        }

        private void CancelTask(Day day, int taskId)
        {
            var from = day.Events.Count;
            var refusal = day.Cancel(taskId);
            Submitted++;
            LastRequest = default;
            LastResult = refusal;
            Collect(day, from);
            Version++;
            if (refusal == Refusal.None) { Cues.Cancel++; }
            else
            {
                Cues.Reject++;
                SetNotice(RefusalText(refusal));
            }
        }

        private void Menu(Intent intent, int count, Action confirm)
        {
            if (intent.Kind == IntentKind.MenuPick)
            {
                if (intent.Value < 0 || intent.Value >= count) { return; }
                MenuCursor = intent.Value;
                confirm();
                return;
            }

            if (intent.Kind != IntentKind.Key) { return; }
            switch (intent.Key)
            {
                case InputKey.Up:
                    MenuCursor = (MenuCursor + count - 1) % count;
                    Cues.Cursor++;
                    Version++;
                    break;
                case InputKey.Down:
                    MenuCursor = (MenuCursor + 1) % count;
                    Cues.Cursor++;
                    Version++;
                    break;
                case InputKey.Confirm:
                    confirm();
                    break;
                default:
                    break;
            }
        }

        private void ConfirmTitle()
        {
            switch (MenuCursor)
            {
                case TitleStart:
                    Cues.Choose++;
                    StartNew();
                    break;
                case TitleHowTo:
                    Cues.Choose++;
                    SetScreen(FlowScreen.HowTo);
                    break;
                case TitleQuit:
                    QuitRequested = true;
                    break;
                default:
                    throw new InvalidOperationException($"未知の項目 {MenuCursor}");
            }
        }

        private void ConfirmPause()
        {
            Cues.Choose++;
            if (MenuCursor == PauseResume) { Resume(); }
            else { ToTitle(); }
        }

        private void ConfirmResult()
        {
            Cues.Choose++;
            if (MenuCursor == ResultAgain) { StartNew(); }
            else { ToTitle(); }
        }

        /// <summary>新しい 1 日（1 試合 = 1 シード。時刻を読み直さず、起動時の値から試合ごとに進める、010）。</summary>
        public void StartNew()
        {
            var seed = _nextSeed;
            _nextSeed = unchecked((_nextSeed * 1103515245) + 12345);
            Day = Game.Core.Day.Create(_config, seed);
            Serial++;
            SelectedParty = -1;
            ClearNotice();
            SetScreen(FlowScreen.Service);
        }

        /// <summary>場面を指定した 1 日で始める（撮影・PlayMode のテスト用）。</summary>
        public void StartScripted(Day day)
        {
            Day = day ?? throw new ArgumentNullException(nameof(day));
            Serial++;
            SelectedParty = -1;
            ClearNotice();
            SetScreen(FlowScreen.Service);
        }

        private void ToResult()
        {
            if (Day!.Succeeded) { Cues.Success++; }
            else { Cues.Failure++; }
            MenuCursor = ResultAgain;
            SetScreen(FlowScreen.Result);
        }

        private void Pause()
        {
            MenuCursor = PauseResume;
            SetScreen(FlowScreen.Paused);
        }

        private void Resume() => SetScreen(FlowScreen.Service);

        private void ToTitle()
        {
            Day = null;
            MenuCursor = TitleStart;
            SelectedParty = -1;
            ClearNotice();
            SetScreen(FlowScreen.Title);
        }

        private void ClearNotice()
        {
            Notice = "";
            _noticeTicks = 0;
        }

        private void SetSelection(int party)
        {
            if (SelectedParty == party) { return; }
            SelectedParty = party;
            Version++;
        }

        /// <summary>画面を替える。営業 → 営業終了は 1 本の時計を共有する（062）。</summary>
        private void SetScreen(FlowScreen screen)
        {
            var continuous = IsTicking && screen is FlowScreen.Service or FlowScreen.Closing;
            Screen = screen;
            if (!continuous) { RestartClock(); }
            Version++;
        }

        private void SetNotice(string text)
        {
            Notice = text;
            _noticeTicks = _settings.NoticeTicks;
            Version++;
        }
    }
}
