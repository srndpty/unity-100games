using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Game.Core;

namespace Game.App
{
    public enum FlowScreen
    {
        Title,
        HowTo,
        Playing,
        Paused,
        Result,
    }

    /// <summary>Flow が Core へ送った命令の記録（<see cref="Index"/> は 1 から数えた通し番号）。操縦役とテストが、命令・試合・結果まで照合する。</summary>
    public readonly struct CommandRecord
    {
        public CommandRecord(int index, int serial, long tick, LifeCommand command, Refusal refusal)
        {
            Index = index;
            Serial = serial;
            Tick = tick;
            Command = command;
            Refusal = refusal;
        }

        public int Index { get; }
        public int Serial { get; }

        /// <summary>送った時点の Tick。</summary>
        public long Tick { get; }
        public LifeCommand Command { get; }
        public Refusal Refusal { get; }
        public bool Accepted => Refusal == Refusal.None;

        public override string ToString() => $"#{Index}（試合 {Serial}・Tick {Tick}）{Command} {Refusal}";
    }

    /// <summary>
    /// 画面の流れと、プレイヤーの操作（住人を選んで家具をクリックし、行動キューに積む・取り消す）を Core へ渡す窓口。
    /// 入力は意図の列にため、起きた時刻を含む刻みに効かせる（022・056）。その時刻までの刻みで画面・試合・クリックの版が変わったら、その入力と残りを捨てる（060・061）。
    /// 時計は試合の画面でだけ <see cref="FlowSettings.StepRate"/> 刻み/秒で進み、Core の Tick は速さ × 刻み ÷ <see cref="FlowSettings.StepsPerTick"/> で進む
    /// （速さを替えても時計を初期化しない）。時間を止めても刻みは進み（案内が消える）、Core は進まない。指示は止めている間も出せる。
    /// 一時停止メニュー・フォーカス喪失の間は刻みも止まる（044）。試合は 1 試合 = 1 シードで、再プレイは起動時のシードから試合ごとに進めた新しいシード（010）。
    /// </summary>
    public sealed class LifeFlow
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

        /// <summary>住人を選んでいない。</summary>
        public const int NoResident = -1;

        /// <summary>ログ送り 1 回で動かす行数。</summary>
        public const int LogStep = 5;

        private const int LogSize = 64;

        private readonly FlowSettings _settings;
        private readonly Queue<Intent> _intents = new();
        private readonly List<CommandRecord> _log = new();
        private readonly ReadOnlyCollection<CommandRecord> _logView;
        private readonly int _baseSeed;
        private double _now = double.NaN;
        private double _origin;
        private long _stepsDone;
        private int _frameBudget;
        private int _subTicks;
        private double _focusRegainedAt = double.NaN;
        private GameSpeed _resumeSpeed = GameSpeed.Normal;

        public LifeFlow(LifeConfig config, int baseSeed, FlowSettings? settings = null)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            _logView = _log.AsReadOnly();
            settings ??= new FlowSettings();
            var errors = new List<string>();
            errors.AddRange(config.Validate());
            errors.AddRange(settings.Validate());
            if (errors.Count > 0) { throw new ArgumentException("設定が範囲外です: " + string.Join(" / ", errors)); }
            Rules = LifeRules.Create(config);
            _settings = settings.Copy();
            _baseSeed = baseSeed;
        }

        public LifeRules Rules { get; }

        public FlowScreen Screen { get; private set; } = FlowScreen.Title;

        /// <summary>表示の版。画面・選んだ住人・速さ・案内の変化と、試合の Tick・命令で進む（HUD の書き換えの要否）。</summary>
        public int Version { get; private set; }

        /// <summary>クリックの照合に使う版。画面が替わるたびに進む。</summary>
        public int PickVersion { get; private set; }

        public AudioCues Cues { get; } = new();

        public bool QuitRequested { get; private set; }

        public bool HasFocus { get; private set; } = true;

        public int MenuCursor { get; private set; }

        /// <summary>遊んでいる試合（タイトル・遊び方では null。結果の画面では終わった試合）。</summary>
        public LifeRun? Run { get; private set; }

        /// <summary>試合の通し番号（表示の更新で試合の切り替えを見分ける、052）。</summary>
        public int Serial { get; private set; }

        /// <summary>今の試合のシード。</summary>
        public int Seed { get; private set; }

        /// <summary>選んでいる住人（<see cref="NoResident"/> なら選んでいない）。結果の画面では、行動根拠ログを出す住人。</summary>
        public int Selected { get; private set; } = NoResident;

        /// <summary>行動根拠ログの表示位置（新しい方から飛ばす件数）。選んだ住人・試合が変わると 0 に戻る。</summary>
        public int LogScroll { get; private set; }

        public GameSpeed Speed { get; private set; } = GameSpeed.Normal;

        /// <summary>画面に出す案内（拒否の理由・指示の結果・出来事）。空なら出さない。</summary>
        public string Notice { get; private set; } = "";

        public bool NoticeIsWarning { get; private set; }

        public int NoticeSteps { get; private set; }

        /// <summary>Core へ送った命令の数（操縦役とテストの照合）。</summary>
        public int Executed { get; private set; }

        /// <summary>命令の記録（古い順に最大 64 件。操縦役の照合に使うので、書き換えられない窓口で公開する）。</summary>
        public IReadOnlyList<CommandRecord> Log => _logView;

        public FlowSettings Settings => _settings.Copy();

        /// <summary>試合の通し番号から、その試合のシード（同じ起動では試合ごとに違う、010）。</summary>
        public static int SeedFor(int baseSeed, int serial) => unchecked(baseSeed + (serial * 7919));

        public CommandRecord? Find(int index)
        {
            foreach (var r in _log)
            {
                if (r.Index == index) { return r; }
            }

            return null;
        }

        /// <summary>
        /// 家具にマウスを置いたときに、クリックで何が起きるか（プレビュー。状態を変えない）。選んだ住人のキューに積む命令と受付の結果。
        /// 試合中でない・住人を選んでいない・家具の外なら null。
        /// </summary>
        public (LifeCommand Command, Refusal Refusal)? Preview(int furniture)
        {
            if (Screen != FlowScreen.Playing || Run == null || Selected == NoResident || furniture < 0 || furniture >= Rules.Map.FurnitureCount) { return null; }
            var cmd = LifeCommand.Queue(Selected, furniture);
            return (cmd, Run.Check(cmd));
        }

        /// <summary>家具の席が全て予約されているか（プレビューの「使用中」の案内）。</summary>
        public bool IsFurnitureTaken(int furniture)
        {
            if (Run == null || furniture < 0 || furniture >= Rules.Map.FurnitureCount) { return false; }
            foreach (var s in Rules.Map.Furniture[furniture].Seats)
            {
                if (Run.Reservations.IsFree(s)) { return false; }
            }

            return true;
        }

        // ---- 入力 ----

        /// <summary>この時刻に押したクリックを受け付けるか（フォーカスが戻った前後のクリックは捨てる、010）。</summary>
        public bool AcceptsPointerAt(double time) =>
            HasFocus && !(double.IsFinite(_focusRegainedAt) && double.IsFinite(time) && Math.Abs(time - _focusRegainedAt) <= _settings.FocusGuardSeconds);

        /// <summary>意図をためる。フォーカスを失っている間に届いた意図は捨てる。</summary>
        public void Enqueue(Intent intent)
        {
            if (!HasFocus) { return; }
            _intents.Enqueue(intent);
        }

        /// <summary>1 フレームの処理：たまった入力を起きた順に、その時刻までの刻みを進めてから当てはめ、最後に <paramref name="now"/>（秒）までの刻みを進める。</summary>
        public void Advance(double now)
        {
            if (!double.IsFinite(now)) { return; }
            if (double.IsNaN(_now)) { _now = now; }
            _frameBudget = _settings.MaxStepsPerFrame;
            while (_intents.Count > 0)
            {
                var intent = _intents.Dequeue();
                var time = double.IsFinite(intent.Time) ? Math.Min(intent.Time, now) : _now;
                var screen = Screen;
                var serial = Serial;
                var pick = PickVersion;
                AdvanceTo(time);
                if (time > _now) { _now = time; }

                // その時刻までの刻みで画面が変わった（1 日が終わった）なら、この入力は前の画面で押したもの。残りも捨てる（061）
                if (Screen != screen || Serial != serial || PickVersion != pick)
                {
                    _intents.Clear();
                    break;
                }

                ApplyOne(intent);
            }

            AdvanceTo(now);
            if (now > _now) { _now = now; }
        }

        /// <summary>時計を使わずに、たまった入力を当ててから刻みを進める（テスト・撮影）。</summary>
        public void Step(int steps)
        {
            FlushIntents();
            for (var i = 0; i < steps; i++) { StepOnce(); }
        }

        /// <summary>時計を使わずに、Core の Tick を <paramref name="ticks"/> 進める（速さに依らない。テスト・撮影・操縦役）。</summary>
        public void StepTicks(int ticks)
        {
            FlushIntents();
            for (var i = 0; i < ticks && IsTicking; i++) { TickCore(); }
        }

        public void FlushIntents()
        {
            while (_intents.Count > 0) { ApplyOne(_intents.Dequeue()); }
        }

        /// <summary>
        /// フォーカスを失ったら保留の入力を捨て、試合中なら一時停止にする（戻っても手で再開する）。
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
            if (Screen == FlowScreen.Playing) { Pause(); }
        }

        /// <summary>撮影とテスト：新しい試合をはじめる（タイトルの「はじめる」と同じ）。シードを渡せば、それで作る。</summary>
        public void StartNew(int? seed = null)
        {
            Serial++;
            Seed = seed ?? SeedFor(_baseSeed, Serial);
            Run = new LifeRun(Rules, Seed);
            Selected = 0;
            LogScroll = 0;

            // 1 日は時間を止めた状態で始まる（目標を見て指示を出してから Space で動かす）
            Speed = GameSpeed.Stopped;
            _resumeSpeed = GameSpeed.Normal;
            _subTicks = 0;
            Notice = "";
            NoticeSteps = 0;
            SetScreen(FlowScreen.Playing);
        }

        // ---- 内部：時計 ----

        private bool IsTicking => Run != null && Screen == FlowScreen.Playing && HasFocus;

        private void AdvanceTo(double time)
        {
            if (!IsTicking) { return; }
            var elapsed = Math.Floor((time - _origin) * FlowSettings.StepRate);
            if (elapsed <= _stepsDone) { return; }
            var target = elapsed > long.MaxValue / 2 ? long.MaxValue / 2 : (long)elapsed;
            if (target - _stepsDone > _frameBudget) { _stepsDone = target - _frameBudget; }
            while (_stepsDone < target && IsTicking && _frameBudget > 0)
            {
                _stepsDone++;
                _frameBudget--;
                StepOnce();
            }
        }

        private void RestartClock()
        {
            _origin = double.IsNaN(_now) ? 0 : _now;
            _stepsDone = 0;
        }

        private void StepOnce()
        {
            if (!IsTicking) { return; }
            if (NoticeSteps > 0 && --NoticeSteps == 0)
            {
                Notice = "";
                Version++;
            }

            _subTicks += (int)Speed;
            while (_subTicks >= FlowSettings.StepsPerTick && IsTicking)
            {
                _subTicks -= FlowSettings.StepsPerTick;
                TickCore();
            }
        }

        private void TickCore()
        {
            var run = Run!;
            run.Step();
            Version++;
            Collect(run, 0);
            if (!run.Finished) { return; }
            if (run.Outcome == DayOutcome.Won) { Cues.Win++; }
            else { Cues.Lose++; }
            MenuCursor = ResultAgain;
            if (Selected == NoResident) { Selected = 0; }
            SetScreen(FlowScreen.Result);
        }

        /// <summary>出来事（<paramref name="from"/> 番目から）を音と案内にする。命令の出来事は命令の直後に拾う（060）。</summary>
        private void Collect(LifeRun run, int from)
        {
            var events = run.Events;
            for (var i = from; i < events.Count; i++)
            {
                var e = events[i];
                switch (e.Kind)
                {
                    case LifeEventKind.StartedUsing: Cues.Use++; break;
                    case LifeEventKind.LeftForWork:
                    case LifeEventKind.Returned:
                        Cues.Door++;
                        break;
                    case LifeEventKind.GoalMet:
                        Cues.Goal++;
                        SetNotice($"{run.ResidentAt(e.Resident).Name}が目標を達成しました", false);
                        break;
                    case LifeEventKind.Ended when e.Reason is ReasonKind.StarvingInterrupt or ReasonKind.ExhaustedInterrupt:
                        Cues.Alarm++;
                        SetNotice($"{run.ResidentAt(e.Resident).Name}が{(e.Reason == ReasonKind.StarvingInterrupt ? "飢えて" : "眠気で")}{Texts.ActionName(e.Action)}のをやめました", true);
                        break;
                    case LifeEventKind.Ended when e.Reason == ReasonKind.TooLate:
                        Cues.Alarm++;
                        SetNotice($"{run.ResidentAt(e.Resident).Name}が出勤に間に合いませんでした", true);
                        break;
                    default: break;
                }
            }
        }

        // ---- 内部：入力 ----

        private void ApplyOne(Intent intent)
        {
            var screen = Screen;
            var pick = PickVersion;
            Apply(intent);
            if (Screen != screen || PickVersion != pick) { _intents.Clear(); }
        }

        private void Apply(Intent intent)
        {
            if (!HasFocus) { return; }
            if (intent.Kind == IntentKind.Pick && (!AcceptsPointerAt(intent.Time) || intent.Version != PickVersion)) { return; }
            switch (Screen)
            {
                case FlowScreen.Title:
                    Menu(intent, TitleCount, ConfirmTitle);
                    break;
                case FlowScreen.HowTo:
                    if ((intent.Kind == IntentKind.Pick && intent.Target == PickTarget.Next) || (intent.Kind == IntentKind.Key && intent.Key is InputKey.Confirm or InputKey.Cancel)) { ToTitle(); }
                    break;
                case FlowScreen.Playing:
                    ApplyPlaying(intent);
                    break;
                case FlowScreen.Paused:
                    if (intent.Kind == IntentKind.Key && intent.Key == InputKey.Cancel) { Resume(); }
                    else { Menu(intent, PauseCount, ConfirmPause); }
                    break;
                case FlowScreen.Result:
                    ApplyResult(intent);
                    break;
                default:
                    throw new InvalidOperationException($"未知の画面 {Screen}");
            }
        }

        private void ApplyPlaying(Intent intent)
        {
            if (intent.Kind == IntentKind.Pick)
            {
                PickPlaying(intent);
                return;
            }

            switch (intent.Key)
            {
                case InputKey.Cancel:
                    if (Selected != NoResident) { Select(NoResident); }
                    else { Pause(); }
                    break;
                case InputKey.Stop: SetSpeed(Speed == GameSpeed.Stopped ? _resumeSpeed : GameSpeed.Stopped); break;
                case InputKey.Normal: SetSpeed(GameSpeed.Normal); break;
                case InputKey.Fast: SetSpeed(GameSpeed.Fast); break;
                case InputKey.Faster: SetSpeed(GameSpeed.Faster); break;
                case InputKey.NextResident: Select((Selected + 1) % HouseMap.ResidentCount); break;
                case InputKey.LogOlder or InputKey.LogNewer: ScrollLog(intent.Key); break;
                case InputKey.DropLast:
                    {
                        if (Selected == NoResident) { break; }
                        var queue = Run!.ResidentAt(Selected).Queue;
                        if (queue.Count == 0)
                        {
                            Cues.Reject++;
                            SetNotice("取り消す指示がありません", true);
                            break;
                        }

                        Execute(LifeCommand.Cancel(Selected, queue[queue.Count - 1].Id));
                        break;
                    }

                default:
                    break;
            }
        }

        private void PickPlaying(Intent intent)
        {
            switch (intent.Target)
            {
                case PickTarget.Speed when intent.Value is (int)GameSpeed.Stopped or (int)GameSpeed.Normal or (int)GameSpeed.Fast or (int)GameSpeed.Faster:
                    SetSpeed((GameSpeed)intent.Value);
                    break;
                case PickTarget.Resident when intent.Value >= 0 && intent.Value < HouseMap.ResidentCount:
                    Select(intent.Value);
                    break;
                case PickTarget.Floor:
                    Select(NoResident);
                    break;
                case PickTarget.Furniture:
                    // 押したときに選んでいた住人から変わっていたら、押したときの意図と違う住人に積まない（063）
                    if (intent.Shown != Selected) { return; }
                    if (Selected == NoResident)
                    {
                        Cues.Reject++;
                        SetNotice(Texts.RejectText(Refusal.NoResident), true);
                        return;
                    }

                    Execute(LifeCommand.Queue(Selected, intent.Value));
                    break;
                case PickTarget.Dequeue:
                    // キューの行は番号で指す（押してから当てるまでに先頭が終わっても、別の指示を取り消さない、059）
                    Execute(LifeCommand.Cancel(intent.Shown, intent.Value));
                    break;
                default:
                    break;
            }
        }

        private void ApplyResult(Intent intent)
        {
            if (intent.Kind == IntentKind.Pick && intent.Target == PickTarget.Resident)
            {
                if (intent.Value >= 0 && intent.Value < HouseMap.ResidentCount) { Select(intent.Value); }
                return;
            }

            if (intent.Kind == IntentKind.Key && intent.Key is InputKey.LogOlder or InputKey.LogNewer)
            {
                ScrollLog(intent.Key);
                return;
            }

            if (intent.Kind == IntentKind.Key && intent.Key == InputKey.NextResident)
            {
                Select((Math.Max(0, Selected) + 1) % HouseMap.ResidentCount);
                return;
            }

            Menu(intent, ResultCount, ConfirmResult);
        }

        private void Select(int resident)
        {
            if (Selected == resident) { return; }
            Selected = resident;
            LogScroll = 0;
            Cues.Cursor++;
            Version++;
        }

        /// <summary>選んだ住人のログを <see cref="LogStep"/> 行ずつ送る。一番古い記録より先・一番新しい記録より後には行かない。</summary>
        private void ScrollLog(InputKey key)
        {
            if (Selected == NoResident || Run == null) { return; }
            var count = Run.ResidentAt(Selected).Log.Count;
            var next = key == InputKey.LogOlder ? Math.Min(LogScroll + LogStep, Math.Max(0, count - 1)) : Math.Max(0, LogScroll - LogStep);
            if (next == LogScroll) { return; }
            LogScroll = next;
            Version++;
        }

        private void SetSpeed(GameSpeed speed)
        {
            if (Speed == speed) { return; }
            Speed = speed;
            if (speed != GameSpeed.Stopped) { _resumeSpeed = speed; }
            Cues.Cursor++;
            Version++;
        }

        /// <summary>命令を 1 つ送り、結果を記録して音と案内にする。命令で起きた出来事（取り消しで終えた行動）もここで拾う。</summary>
        private void Execute(LifeCommand command)
        {
            var run = Run!;
            var tick = run.Tick;
            var before = run.Events.Count;
            var o = run.Apply(command);
            Executed++;
            _log.Add(new CommandRecord(Executed, Serial, tick, command, o));
            if (_log.Count > LogSize) { _log.RemoveAt(0); }
            Version++;
            if (o != Refusal.None)
            {
                Cues.Reject++;
                SetNotice(Texts.RejectText(o), true);
                return;
            }

            var name = run.ResidentAt(command.Resident).Name;
            if (command.Kind == CommandKind.Queue)
            {
                Cues.Queued++;
                var kind = Rules.Map.Furniture[command.Value].Kind;
                SetNotice($"{name}に「{Texts.ActionName(Actions.Of(kind))}」を指示しました{(IsFurnitureTaken(command.Value) ? "（いまは使用中）" : "")}", false);
            }
            else
            {
                Cues.Cancelled++;
                SetNotice($"{name}への指示を取り消しました", false);
            }

            Collect(run, before);
        }

        private void Menu(Intent intent, int count, Action confirm)
        {
            if (intent.Kind == IntentKind.Pick)
            {
                if (intent.Target != PickTarget.Menu || intent.Value < 0 || intent.Value >= count) { return; }
                MenuCursor = intent.Value;
                Version++;
                confirm();
                return;
            }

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

        private void Pause()
        {
            MenuCursor = PauseResume;
            SetScreen(FlowScreen.Paused);
        }

        private void Resume()
        {
            Cues.Choose++;
            SetScreen(FlowScreen.Playing);
        }

        private void ToTitle()
        {
            Run = null;
            Selected = NoResident;
            MenuCursor = TitleStart;
            Notice = "";
            NoticeSteps = 0;
            SetScreen(FlowScreen.Title);
        }

        private void SetScreen(FlowScreen screen)
        {
            // 画面が替わるたびに時計を初期化する（一時停止の間の時間は数えず、再開した時刻から数え直す）
            Screen = screen;
            RestartClock();
            PickVersion++;
            Version++;
        }

        private void SetNotice(string text, bool warning)
        {
            Notice = text;
            NoticeIsWarning = warning;
            NoticeSteps = _settings.NoticeSteps;
            Version++;
        }
    }
}
