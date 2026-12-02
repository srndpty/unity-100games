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
        Playing,
        Paused,
        Result,
    }

    /// <summary>
    /// Flow が Core へ送った編集の記録（<see cref="Index"/> は 1 から数えた通し番号）。操縦役とテストが、命令・試合・結果まで照合する。
    /// </summary>
    public readonly struct CommandRecord
    {
        public CommandRecord(int index, int serial, long ticks, MetroCommand command, Outcome outcome, int editVersion)
        {
            Index = index;
            Serial = serial;
            Ticks = ticks;
            Command = command;
            Outcome = outcome;
            EditVersion = editVersion;
        }

        public int Index { get; }
        public int Serial { get; }

        /// <summary>送った時点の Tick（はじめから）。</summary>
        public long Ticks { get; }
        public MetroCommand Command { get; }
        public Outcome Outcome { get; }

        /// <summary>送った後の路線の版。</summary>
        public int EditVersion { get; }

        public override string ToString() => $"#{Index}（試合 {Serial}・Tick {Ticks}）{Command} {Outcome}";
    }

    /// <summary>
    /// 画面の流れと、プレイヤーの操作を Core へ渡す窓口。
    /// 入力は意図の列にため、起きた時刻を含む刻みに効かせる（022・056）。その時刻までの刻みで画面・試合・クリックの版が変わったら、その入力と残りを捨てる（060・061）。
    /// 時計は試合の画面でだけ <see cref="FlowSettings.StepRate"/> 刻み/秒で進み、Core の Tick は 1 倍で 2 刻みに 1 回、2 倍で毎刻み進む
    /// （速さを替えても時計を初期化しない）。時間を止めても刻みは進み（案内が消える）、Core は進まない。一時停止メニュー・フォーカス喪失の間は刻みも止まる（044）。
    /// ドラッグは押した駅・押した時点の選択中の路線・路線の版を覚え、離したときに <see cref="Resolve"/> で 1 つの編集にする。押してから路線が変わっていたら取り消す（063）。
    /// </summary>
    public sealed class MetroFlow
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

        private const int LogSize = 32;

        private readonly FlowSettings _settings;
        private readonly Queue<Intent> _intents = new();
        private readonly List<CommandRecord> _log = new();
        private readonly System.Collections.ObjectModel.ReadOnlyCollection<CommandRecord> _logView;
        private int _nextSeed;
        private double _now = double.NaN;
        private double _origin;
        private long _stepsDone;
        private int _frameBudget;
        private int _subTicks;
        private double _focusRegainedAt = double.NaN;
        private GameSpeed _resumeSpeed = GameSpeed.Normal;
        private int _dragVersion;
        private int _dragEdit;
        private int _dragSelected;
        private int _seenDelivered;
        /// <summary>混雑の計時が動いている駅（ビット）。駅ごとに混雑し始めたら音を鳴らす。</summary>
        private int _crowded;

        public MetroFlow(MetroConfig config, int firstSeed, FlowSettings? settings = null)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            _logView = _log.AsReadOnly();
            settings ??= new FlowSettings();
            var errors = new List<string>();
            errors.AddRange(config.Validate());
            errors.AddRange(settings.Validate());
            if (errors.Count == 0 && settings.PickRadius * 2L >= config.MinSpacing) { errors.Add($"駅を指す距離 {settings.PickRadius} の 2 倍は駅の間隔 {config.MinSpacing} 未満"); }
            if (errors.Count > 0) { throw new ArgumentException("設定が範囲外です: " + string.Join(" / ", errors)); }
            Rules = MetroRules.Create(config);
            _settings = settings.Copy();
            _nextSeed = firstSeed;
        }

        public MetroRules Rules { get; }

        public FlowScreen Screen { get; private set; } = FlowScreen.Title;

        /// <summary>表示の版。画面・選択・速さ・案内の変化と、試合の Tick で進む（HUD の書き換えの要否）。</summary>
        public int Version { get; private set; }

        /// <summary>クリック・ドラッグの照合に使う版。画面が替わるたびに進む。</summary>
        public int PickVersion { get; private set; }

        public AudioCues Cues { get; } = new();

        public bool QuitRequested { get; private set; }

        public bool HasFocus { get; private set; } = true;

        public int MenuCursor { get; private set; }

        /// <summary>遊んでいる試合（タイトル・遊び方では null。結果の画面では終わった試合）。</summary>
        public MetroRun? Run { get; private set; }

        /// <summary>試合の通し番号（表示の更新で試合の切り替えを見分ける、052）。</summary>
        public int Serial { get; private set; }

        /// <summary>選んでいる路線（色）。空いている色を選ぶと、次のドラッグはその色で新設になる。</summary>
        public int SelectedLine { get; private set; }

        /// <summary>ドラッグを始めた駅（ドラッグ中でなければ −1）。</summary>
        public int DragStation { get; private set; } = -1;

        public GameSpeed Speed { get; private set; } = GameSpeed.Normal;

        /// <summary>画面に出す案内（拒否の理由・編集の結果）。空なら出さない。</summary>
        public string Notice { get; private set; } = "";

        public bool NoticeIsWarning { get; private set; }

        /// <summary>Core へ送った編集の数（操縦役とテストの照合）。</summary>
        public int Executed { get; private set; }

        public Outcome LastOutcome { get; private set; }

        /// <summary>最近送った編集（古い順に最大 32 件）。</summary>
        /// <summary>命令の記録（操縦役の照合に使うので、書き換えられない窓口で公開する）。</summary>
        public IReadOnlyList<CommandRecord> Log => _logView;

        public FlowSettings Settings => _settings.Copy();

        public CommandRecord? Find(int index)
        {
            foreach (var r in _log)
            {
                if (r.Index == index) { return r; }
            }

            return null;
        }

        public static string RejectText(Reject reason) => reason switch
        {
            Reject.Finished => "試合は終わっています",
            Reject.BadStation => "駅ではありません",
            Reject.SameStation => "同じ駅です",
            Reject.NoFreeLine => "空いている路線がありません（3 本まで）",
            Reject.BadLine => "その路線はありません",
            Reject.Retiring => "その路線は廃止中です",
            Reject.NotEnd => "路線の端の駅から引いてください",
            Reject.AlreadyOnLine => "その駅はもう路線にあります",
            Reject.TrainOnSegment => "列車が走っている区間は外せません",
            _ => reason.ToString(),
        };

        public static string ShapeName(StationShape shape) => shape switch
        {
            StationShape.Circle => "○",
            StationShape.Triangle => "△",
            StationShape.Square => "□",
            _ => shape.ToString(),
        };

        /// <summary>路線の色の名前（HUD の札・案内）。</summary>
        public static string LineName(int slot) => slot switch
        {
            0 => "赤線",
            1 => "青線",
            2 => "黄線",
            _ => $"路線 {slot + 1}",
        };

        /// <summary>
        /// 地図の位置にある駅（駅を指す距離の内で最も近い駅、なければ −1。同じ距離なら番号の小さい駅）。
        /// <paramref name="at"/> は地図の座標（画面の外を指しても地図の数倍の範囲）を渡す。int の端に近い座標は距離の 2 乗が桁あふれするので渡さない。
        /// </summary>
        public int StationAt(Vec2i at)
        {
            var best = -1;
            var bestD = (long)_settings.PickRadius * _settings.PickRadius;
            for (var s = 0; s < Rules.StationCount; s++)
            {
                var d = Vec2i.DistanceSquared(at, Rules.Position(s));
                if (d > bestD || (d == bestD && best >= 0)) { continue; }
                best = s;
                bestD = d;
            }

            return best;
        }

        /// <summary>
        /// ドラッグ（駅 <paramref name="from"/> → 駅 <paramref name="to"/>）を 1 つの編集にする（プレビューと受付で同じものを使う）。
        /// 編集するのは選んでいる路線だけ：空いている色ならその色で新設、使っている路線ならその端から隣の駅へは端を外し、それ以外は延長。
        /// 端でない駅・廃止中の路線からの編集は Core が理由付きで拒否する（他の路線を探して編集しない。選んでいる路線と編集の対象を一致させる）。
        /// </summary>
        public static MetroCommand Resolve(MetroRun run, int from, int to, int selected)
        {
            if (run == null) { throw new ArgumentNullException(nameof(run)); }
            if (selected < 0 || selected >= run.Lines.Count) { throw new ArgumentOutOfRangeException(nameof(selected)); }
            if (run.Lines[selected] is not { } line) { return MetroCommand.Open(from, to, selected); }
            var stops = line.Stops;
            var neighbor = from == line.First ? stops[1] : from == line.Last ? stops[stops.Count - 2] : -1;
            return to == neighbor ? MetroCommand.Trim(selected, from) : MetroCommand.Extend(selected, from, to);
        }

        /// <summary>編集が何をするかの短い説明（ドラッグ中の案内）。</summary>
        public static string Describe(MetroCommand command) => command.Kind switch
        {
            CommandKind.Open => $"{LineName(command.Line)}を開く",
            CommandKind.Extend => $"{LineName(command.Line)}を延ばす",
            CommandKind.Trim => $"{LineName(command.Line)}の端を外す",
            _ => $"{LineName(command.Line)}を廃止する",
        };

        /// <summary>ドラッグ中に、地図の位置で離したらどうなるか（プレビュー。状態を変えない）。駅の上でなければ null。</summary>
        public (MetroCommand Command, Outcome Outcome)? Preview(Vec2i at)
        {
            if (Screen != FlowScreen.Playing || Run == null || DragStation < 0) { return null; }
            var to = StationAt(at);
            if (to < 0 || to == DragStation) { return null; }
            var cmd = Resolve(Run, DragStation, to, _dragSelected);
            return (cmd, Run.EditVersion != _dragEdit ? Outcome.Fail(Reject.BadLine) : Run.Check(cmd));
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

                // その時刻までの刻みで画面が変わった（試合が終わった）なら、この入力は前の画面で押したもの。残りも捨てる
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
        /// フォーカスを失ったら保留の入力とドラッグを捨て、試合中なら一時停止にする（戻っても手で再開する）。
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

        /// <summary>撮影とテスト：新しい試合をはじめる（タイトルの「はじめる」と同じ）。</summary>
        public void StartNew()
        {
            var seed = _nextSeed;

            // 再プレイは新しいシード（時刻を読み直さず、起動時の値から試合ごとに進める、010）
            _nextSeed = unchecked((_nextSeed * 1103515245) + 12345);
            Run = new MetroRun(Rules, seed);
            Serial++;
            SelectedLine = 0;
            Speed = GameSpeed.Normal;
            _resumeSpeed = GameSpeed.Normal;
            _subTicks = 0;
            _seenDelivered = 0;
            _crowded = 0;
            Notice = "";
            NoticeSteps = 0;
            SetScreen(FlowScreen.Playing);
        }

        public int NoticeSteps { get; private set; }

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
            run.Tick();
            Version++;
            if (run.Delivered != _seenDelivered)
            {
                _seenDelivered = run.Delivered;
                Cues.Deliver++;
            }

            var crowded = 0;
            for (var s = 0; s < Rules.StationCount; s++)
            {
                if (run.Crowd(s) > 0) { crowded |= 1 << s; }
            }

            // 他の駅が混雑している間でも、新しく混雑し始めた駅があれば鳴らす
            if ((crowded & ~_crowded) != 0) { Cues.Crowd++; }
            _crowded = crowded;
            if (!run.Finished) { return; }
            Cues.Failure++;
            MenuCursor = ResultAgain;
            SetScreen(FlowScreen.Result);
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
            if (intent.IsPointer)
            {
                if ((intent.IsPress && !AcceptsPointerAt(intent.Time)) || intent.Version != PickVersion) { return; }
            }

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
                    Menu(intent, ResultCount, ConfirmResult);
                    break;
                default:
                    throw new InvalidOperationException($"未知の画面 {Screen}");
            }
        }

        private void ApplyPlaying(Intent intent)
        {
            switch (intent.Kind)
            {
                case IntentKind.DragBegin:
                    {
                        var station = StationAt(intent.At);
                        if (station < 0) { return; }
                        DragStation = station;
                        _dragVersion = intent.Version;
                        _dragEdit = Run!.EditVersion;
                        _dragSelected = SelectedLine;
                        Version++;
                        return;
                    }

                case IntentKind.DragEnd:
                    {
                        if (DragStation < 0 || _dragVersion != intent.Version) { return; }
                        var from = DragStation;
                        DragStation = -1;
                        Version++;
                        var to = StationAt(intent.At);
                        if (to < 0 || to == from) { return; }
                        if (Run!.EditVersion != _dragEdit)
                        {
                            Cues.Reject++;
                            SetNotice("引いている間に路線が変わったので取り消しました", true);
                            return;
                        }

                        Execute(Resolve(Run, from, to, _dragSelected));
                        return;
                    }

                case IntentKind.DragCancel:
                    if (DragStation < 0) { return; }
                    DragStation = -1;
                    Version++;
                    return;
                case IntentKind.Pick:
                    switch (intent.Target)
                    {
                        case PickTarget.Line when intent.Value >= 0 && intent.Value < MetroConfig.MaxLines:
                            Select(intent.Value);
                            break;
                        case PickTarget.Remove when intent.Value >= 0 && intent.Value < MetroConfig.MaxLines:
                            Execute(MetroCommand.Remove(intent.Value));
                            break;
                        case PickTarget.Speed when intent.Value is (int)GameSpeed.Stopped or (int)GameSpeed.Normal or (int)GameSpeed.Fast:
                            SetSpeed((GameSpeed)intent.Value);
                            break;
                        default:
                            break;
                    }

                    return;
                default:
                    break;
            }

            switch (intent.Key)
            {
                case InputKey.Cancel:
                    if (DragStation >= 0)
                    {
                        DragStation = -1;
                        Version++;
                    }
                    else
                    {
                        Pause();
                    }

                    break;
                case InputKey.Stop: SetSpeed(Speed == GameSpeed.Stopped ? _resumeSpeed : GameSpeed.Stopped); break;
                case InputKey.Normal: SetSpeed(GameSpeed.Normal); break;
                case InputKey.Fast: SetSpeed(GameSpeed.Fast); break;
                case InputKey.Line1: Select(0); break;
                case InputKey.Line2: Select(1); break;
                case InputKey.Line3: Select(2); break;
                case InputKey.Delete: Execute(MetroCommand.Remove(SelectedLine)); break;
                default: break;
            }
        }

        private void Select(int line)
        {
            if (SelectedLine == line) { return; }
            SelectedLine = line;
            Cues.Cursor++;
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

        /// <summary>編集を 1 つ送り、結果を記録して音と案内にする。</summary>
        private void Execute(MetroCommand command)
        {
            var run = Run!;
            var ticks = run.Ticks;
            var o = run.Apply(command);
            Executed++;
            LastOutcome = o;
            _log.Add(new CommandRecord(Executed, Serial, ticks, command, o, run.EditVersion));
            if (_log.Count > LogSize) { _log.RemoveAt(0); }
            Version++;
            if (!o.Accepted)
            {
                Cues.Reject++;
                SetNotice(o.Reason == Reject.NotEnd ? $"{LineName(command.Line)}の端の駅から引いてください（路線は 1〜3 で選びます）" : RejectText(o.Reason), true);
                return;
            }

            switch (command.Kind)
            {
                case CommandKind.Open:
                    {
                        Cues.Build++;
                        SelectedLine = command.Line;
                        SetNotice($"{LineName(command.Line)}を開きました", false);
                        break;
                    }

                case CommandKind.Extend:
                    Cues.Build++;
                    SelectedLine = command.Line;
                    SetNotice($"{LineName(command.Line)}を延ばしました", false);
                    break;
                case CommandKind.Trim:
                    Cues.Remove++;
                    SelectedLine = command.Line;
                    SetNotice(run.Lines[command.Line]!.Retiring ? $"{LineName(command.Line)}を廃止します（列車が次の駅で乗客を降ろします）" : $"{LineName(command.Line)}の端を外しました", false);
                    break;
                default:
                    Cues.Remove++;
                    SetNotice($"{LineName(command.Line)}を廃止します（列車が次の駅で乗客を降ろします）", false);
                    break;
            }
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
            MenuCursor = TitleStart;
            Notice = "";
            NoticeSteps = 0;
            SetScreen(FlowScreen.Title);
        }

        private void SetScreen(FlowScreen screen)
        {
            // 画面が替わるたびに時計を初期化する（一時停止の間の時間は数えず、再開した時刻から数え直す）。ドラッグは捨てる
            Screen = screen;
            DragStation = -1;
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
