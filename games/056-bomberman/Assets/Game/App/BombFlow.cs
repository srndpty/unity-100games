using System;
using System.Collections.Generic;
using Game.Core;
using Games100.Input;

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

    /// <summary>プレイヤーから見た試合の結果。</summary>
    public enum Outcome
    {
        Win,
        Loss,
        Draw,
    }

    /// <summary>
    /// 画面の流れと、プレイヤーの操作を Core へ渡す窓口。人間は座席 0、CPU は座席 1〜3。
    /// 入力は意図の列にため、順に当てはめる。押下は受け取った画面でだけ有効。画面が変わっても解放を通す。
    /// 押している移動キーはキーごとに持ち、最後に押したものの向きに進む。爆弾は押下を次の Tick の 1 回に変える。
    /// 時刻と Tick の対応（022 の PrecisionFlow と同じ）：試合を始めた・再開した時刻を t0 とし、Tick n は区間 [t0 + (n−1)/60, t0 + n/60) を表す。
    /// 時刻 τ の入力は、τ より前に終わる Tick を先に進めてから当てはめ、τ を含む区間の Tick から効く（<see cref="Advance"/>）。
    /// どのフレームで届いても同じ Tick に効くので、フレームの長さに依らず同じ入力の列なら同じ結果になる（フレームの途中で押して離した移動も消えない）。
    /// 1 フレームで進める Tick は入力の反映と時計の進行で合わせて <see cref="FlowSettings.MaxTicksPerFrame"/> まで。超えた区間は進めずに飛ばす（その間の時間はなかったことにする）が、入力は起きた順に全て当てはめる。
    /// 一時停止・フォーカス喪失・試合の外では Tick が止まる（044）。テストと撮影は時計を使わず <see cref="StepTicks"/> で Tick を直接進める。
    /// 人間が倒れても決着まで観戦を続け、決定キーで早送り（1 Tick に <see cref="FlowSettings.FastForward"/> Step）を切り替える。
    /// </summary>
    public sealed class BombFlow
    {
        public const int HumanSeat = 0;

        public const int TitleStart = 0;
        public const int TitleLevel = 1;
        public const int TitleHowTo = 2;
        public const int TitleQuit = 3;
        public const int TitleCount = 4;

        public const int PauseResume = 0;
        public const int PauseTitle = 1;
        public const int PauseCount = 2;

        public const int ResultAgain = 0;
        public const int ResultTitle = 1;
        public const int ResultCount = 2;

        private readonly MatchConfig _config;
        private readonly CpuConfig _cpu;
        private readonly FlowSettings _settings;
        private readonly Queue<(Intent Intent, int ReceivedOn)> _intents = new();
        private readonly List<(InputButton Button, int Key)> _held = new();
        private readonly CpuBrain?[] _brains = new CpuBrain?[Match.Seats];
        private readonly FighterInput[] _inputs = new FighterInput[Match.Seats];
        private int _nextSeed;
        private bool _bombPending;
        private double _now = double.NaN;
        private readonly InputBoundary _boundary = new();
        private double _origin;
        private long _ticksDone;
        private int _frameBudget;

        public BombFlow(MatchConfig config, CpuConfig cpu, int firstSeed, FlowSettings? settings = null)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            if (cpu == null) { throw new ArgumentNullException(nameof(cpu)); }
            settings ??= new FlowSettings();
            var errors = new List<string>();
            errors.AddRange(config.Validate());
            errors.AddRange(cpu.Validate());
            errors.AddRange(settings.Validate());
            if (errors.Count > 0) { throw new ArgumentException("設定が範囲外です: " + string.Join(" / ", errors)); }
            _config = config.Copy();
            _cpu = cpu.Copy();
            _settings = settings.Copy();
            _nextSeed = firstSeed;
        }

        public FlowScreen Screen { get; private set; } = FlowScreen.Title;

        /// <summary>画面の版。画面の切り替え・メニューの値の変化で進む（表示の更新に使う）。</summary>
        public int Version { get; private set; }

        /// <summary>入力の受信画面。表示用の Version と違い、カーソル移動や早送りでは変えない。</summary>
        public int ScreenVersion => _boundary.Version;

        public AudioCues Cues { get; } = new();

        public bool QuitRequested { get; private set; }

        public bool HasFocus { get; private set; } = true;

        public int MenuCursor { get; private set; }

        /// <summary>次の試合の CPU の強さ（タイトルで選ぶ）。</summary>
        public CpuLevel Level { get; private set; } = CpuLevel.Normal;

        public CpuLevel MatchLevel { get; private set; } = CpuLevel.Normal;

        public int MatchSeed { get; private set; }

        /// <summary>試合の通し番号（表示の更新で試合の切り替えを見分ける、052）。</summary>
        public int MatchSerial { get; private set; }

        public Match? Match { get; private set; }

        /// <summary>試合の始めの「よーい」の残り Tick。</summary>
        public int ReadyTicks { get; private set; }

        /// <summary>決着してから結果の画面へ移るまでの残り Tick。</summary>
        public int FinishTicks { get; private set; }

        /// <summary>観戦中の早送り。</summary>
        public bool FastForward { get; private set; }

        public Outcome? Outcome { get; private set; }

        /// <summary>今の移動の向き（押している移動キーのうち最後に押したもの）。</summary>
        public Dir HeldDir => _held.Count == 0 ? Dir.None : ToDir(_held[_held.Count - 1].Button);

        /// <summary>次の Tick に爆弾を置く。</summary>
        public bool BombPending => _bombPending;

        /// <summary>試合が動いている（よーいが終わり、決着していない）。</summary>
        public bool IsRunning => Screen == FlowScreen.Playing && Match != null && !Match.IsOver && ReadyTicks == 0;

        /// <summary>人間が倒れて、決着まで観戦している。</summary>
        public bool IsSpectating => IsRunning && !Match!.Fighters[HumanSeat].Alive;

        /// <summary>試合の作り方。テストと撮影が決まった場面から始めるときに差し替える（引数は試合シード）。</summary>
        public Func<int, Match>? MatchFactory { get; set; }

        public CpuBrain? BrainOf(int seat) => _brains[seat];

        public static string LevelLabel(CpuLevel level) => level switch
        {
            CpuLevel.Weak => "弱い",
            CpuLevel.Normal => "普通",
            CpuLevel.Strong => "強い",
            _ => level.ToString(),
        };

        // ---- 入力 ----

        public void Enqueue(Intent intent) => EnqueueReceived(intent, ScreenVersion);

        /// <summary>Unity からは最後に表示した画面の版を受け取る。</summary>
        public void EnqueueReceived(Intent intent, int receivedOn)
        {
            if (HasFocus) { _intents.Enqueue((intent, receivedOn)); }
        }

        public void Press(InputButton button, int key = 0, double time = double.NaN) => Enqueue(Intent.Press(button, key, time));

        public void Release(InputButton button, int key = 0, double time = double.NaN) => Enqueue(Intent.Release(button, key, time));

        /// <summary>
        /// 1 フレームの処理：たまった入力を起きた順に、その時刻までの Tick を進めてから当てはめ、最後に <paramref name="now"/>（秒）までの Tick を進める。
        /// 入力の時刻は今より後にしない。1 フレームで進める Tick の上限は入力の反映と時計の進行で分け合う。
        /// </summary>
        public void Advance(double now)
        {
            if (!double.IsFinite(now)) { return; }
            if (double.IsNaN(_now)) { _now = now; }
            _frameBudget = _settings.MaxTicksPerFrame;
            while (_intents.Count > 0)
            {
                var (intent, receivedOn) = _intents.Dequeue();
                // 時刻省略時は直近の時計を使うが、復帰より前には戻さない。
                var time = double.IsFinite(intent.Time) ? Math.Min(intent.Time, now) : _boundary.Untimed(_now);
                AdvanceTo(time);
                if (time > _now) { _now = time; }
                Apply(intent, _boundary.Accept(receivedOn, time));
            }

            AdvanceTo(now);
            if (now > _now) { _now = now; }
        }

        /// <summary>時刻 <paramref name="time"/> より前に終わる Tick を進める（このフレームの上限まで。超えた区間は飛ばす）。</summary>
        private void AdvanceTo(double time)
        {
            if (!IsTicking || !HasFocus) { return; }
            var elapsed = Math.Floor((time - _origin) * FlowSettings.TickRate);
            if (elapsed <= _ticksDone) { return; }
            var target = elapsed > long.MaxValue / 2 ? long.MaxValue / 2 : (long)elapsed;
            if (target - _ticksDone > _frameBudget) { _ticksDone = target - _frameBudget; }
            while (_ticksDone < target && IsTicking)
            {
                _ticksDone++;
                _frameBudget--;
                TickOnce(_origin + ((double)_ticksDone / FlowSettings.TickRate));
            }
        }

        /// <summary>時計を今の時刻から数え直す（試合を始めた・再開した）。</summary>
        private void RestartClock()
        {
            // FlushIntents は時計を進めない。復帰より古い時計から失焦中の Tick を数えない。
            _origin = _boundary.Untimed(double.IsNaN(_now) ? 0 : _now);
            _ticksDone = 0;
        }

        /// <summary>時計を使わずに、入力を当ててから Tick を進める（テスト・撮影）。入力の時刻は見ない。</summary>
        public void StepTicks(int ticks)
        {
            FlushIntents();
            for (var i = 0; i < ticks; i++) { TickOnce(); }
        }

        public void FlushIntents()
        {
            while (_intents.Count > 0)
            {
                var (intent, receivedOn) = _intents.Dequeue();
                Apply(intent, receivedOn == ScreenVersion);
            }
        }

        /// <summary>フォーカスを失ったら保留の入力と押しているキーを捨て、試合中なら一時停止にする（戻っても手で再開する）。</summary>
        public void OnFocusChanged(bool hasFocus, double time = double.NaN)
        {
            if (HasFocus == hasFocus) { return; }
            HasFocus = hasFocus;
            if (hasFocus)
            {
                if (double.IsFinite(time)) { _boundary.Restore(time); }
                return;
            }

            _intents.Clear();
            ReleaseAll();
            if (Screen == FlowScreen.Playing) { Pause(); }
        }

        // ---- 内部 ----

        private static Dir ToDir(InputButton button) => button switch
        {
            InputButton.Up => Dir.Up,
            InputButton.Down => Dir.Down,
            InputButton.Left => Dir.Left,
            InputButton.Right => Dir.Right,
            _ => Dir.None,
        };

        private void Apply(Intent intent, bool current)
        {
            if (intent.Pressed && !current) { return; }
            if (Screen == FlowScreen.Playing)
            {
                ApplyPlaying(intent);
                return;
            }

            if (!intent.Pressed) { return; }
            switch (Screen)
            {
                case FlowScreen.Title:
                    ApplyTitle(intent);
                    break;
                case FlowScreen.HowTo:
                    if (intent.Button is InputButton.Confirm or InputButton.Cancel or InputButton.Bomb) { ToTitle(); }
                    break;
                case FlowScreen.Paused:
                    if (intent.Button == InputButton.Cancel) { Resume(); }
                    else { Menu(intent, PauseCount, ConfirmPause); }
                    break;
                case FlowScreen.Result:
                    Menu(intent, ResultCount, ConfirmResult);
                    break;
                default:
                    throw new InvalidOperationException($"未知の画面 {Screen}");
            }
        }

        private void ApplyTitle(Intent intent)
        {
            if (intent.Button is InputButton.Left or InputButton.Right && MenuCursor == TitleLevel)
            {
                ShiftLevel(intent.Button == InputButton.Left ? -1 : 1);
                return;
            }

            Menu(intent, TitleCount, ConfirmTitle);
        }

        private void ApplyPlaying(Intent intent)
        {
            switch (intent.Button)
            {
                case InputButton.Up:
                case InputButton.Down:
                case InputButton.Left:
                case InputButton.Right:
                    _held.RemoveAll(h => h.Button == intent.Button && h.Key == intent.Key);
                    if (intent.Pressed) { _held.Add((intent.Button, intent.Key)); }
                    break;
                case InputButton.Bomb:
                    // よーいの間・倒れた後・決着の後の押下は捨てる（先行入力しない）
                    if (intent.Pressed && IsRunning && Match!.Fighters[HumanSeat].Alive) { _bombPending = true; }
                    break;
                case InputButton.Confirm:
                    if (intent.Pressed && IsSpectating)
                    {
                        FastForward = !FastForward;
                        Cues.Choose++;
                        Version++;
                    }

                    break;
                case InputButton.Cancel:
                    if (intent.Pressed) { Pause(); }
                    break;
                default:
                    break;
            }
        }

        private void Menu(Intent intent, int count, Action confirm)
        {
            switch (intent.Button)
            {
                case InputButton.Up:
                    MenuCursor = (MenuCursor + count - 1) % count;
                    Cues.Cursor++;
                    Version++;
                    break;
                case InputButton.Down:
                    MenuCursor = (MenuCursor + 1) % count;
                    Cues.Cursor++;
                    Version++;
                    break;
                case InputButton.Confirm:
                case InputButton.Bomb:
                    confirm();
                    break;
                default:
                    break;
            }
        }

        private void ConfirmTitle()
        {
            Cues.Choose++;
            switch (MenuCursor)
            {
                case TitleStart:
                    StartMatch();
                    break;
                case TitleLevel:
                    ShiftLevel(1, wrap: true);
                    break;
                case TitleHowTo:
                    SetScreen(FlowScreen.HowTo);
                    break;
                case TitleQuit:
                    QuitRequested = true;
                    break;
                default:
                    throw new InvalidOperationException($"未知の項目 {MenuCursor}");
            }
        }

        private void ShiftLevel(int step, bool wrap = false)
        {
            var next = (int)Level + step;
            if (wrap) { next = (next + 3) % 3; }
            if (next < (int)CpuLevel.Weak || next > (int)CpuLevel.Strong) { return; }
            Level = (CpuLevel)next;
            Cues.Cursor++;
            Version++;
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
            if (MenuCursor == ResultAgain) { StartMatch(); }
            else { ToTitle(); }
        }

        private void StartMatch()
        {
            MatchSeed = _nextSeed;

            // 再戦は新しいシード（時刻を読み直さず、起動時の値から試合ごとに進める、010）。
            _nextSeed = unchecked((_nextSeed * 1103515245) + 12345);
            MatchLevel = Level;
            Match = MatchFactory?.Invoke(MatchSeed) ?? Match.Create(_config, MatchSeed);
            var profile = _cpu.Of(MatchLevel);
            for (var seat = 0; seat < Match.Seats; seat++)
            {
                _brains[seat] = seat == HumanSeat || !Match.Fighters[seat].Present ? null : new CpuBrain(seat, profile, MatchSeed);
            }

            MatchSerial++;
            ReadyTicks = _settings.ReadyTicks;
            FinishTicks = _settings.FinishTicks;
            FastForward = false;
            Outcome = null;
            ReleaseAll();
            Cues.Start++;
            SetScreen(FlowScreen.Playing);
        }

        /// <summary>Tick を進める画面（試合中。決着の後の待ちも含む）。</summary>
        private bool IsTicking => Screen == FlowScreen.Playing && Match != null;

        private void TickOnce(double tickEnd = double.NaN)
        {
            // 一時停止・試合の外では時計を止める（044）。
            if (!IsTicking) { return; }
            var match = Match!;
            if (ReadyTicks > 0)
            {
                ReadyTicks--;
                return;
            }

            if (match.IsOver)
            {
                if (--FinishTicks <= 0) { ToResult(tickEnd); }
                return;
            }

            var steps = IsSpectating && FastForward ? _settings.FastForward : 1;
            for (var i = 0; i < steps && !match.IsOver; i++) { StepMatch(match); }
            if (match.IsOver) { Cues.End++; }
        }

        private void StepMatch(Match match)
        {
            for (var seat = 0; seat < Match.Seats; seat++)
            {
                var brain = _brains[seat];
                _inputs[seat] = brain != null ? brain.Decide(match) : FighterInput.Idle;
            }

            _inputs[HumanSeat] = new FighterInput(HeldDir, _bombPending);
            _bombPending = false;
            match.Step(_inputs);
            var exploded = false;
            foreach (var e in match.Events)
            {
                switch (e.Kind)
                {
                    case MatchEventKind.BombPlaced:
                        Cues.Place++;
                        break;
                    case MatchEventKind.PlaceRejected when e.Seat == HumanSeat:
                        Cues.Reject++;
                        break;
                    case MatchEventKind.Detonated:
                        exploded = true;
                        break;
                    case MatchEventKind.WallBroken:
                        Cues.Break++;
                        break;
                    case MatchEventKind.ItemTaken:
                        Cues.Pickup++;
                        break;
                    case MatchEventKind.Down:
                        Cues.Down++;
                        if (e.Seat == HumanSeat) { ReleaseAll(); }
                        break;
                    default:
                        break;
                }
            }

            if (exploded) { Cues.Explode++; }
        }

        private void ToResult(double tickEnd)
        {
            var match = Match!;
            Outcome = match.Winner == HumanSeat ? App.Outcome.Win
                : match.Winner < 0 && match.Rank(HumanSeat) == 1 ? App.Outcome.Draw
                : App.Outcome.Loss;
            MenuCursor = ResultAgain;
            ReleaseAll();
            SetScreen(FlowScreen.Result, tickEnd);
        }

        private void Pause()
        {
            ReleaseAll();
            MenuCursor = PauseResume;
            SetScreen(FlowScreen.Paused);
        }

        private void Resume()
        {
            SetScreen(FlowScreen.Playing);
        }

        private void ToTitle()
        {
            Match = null;
            Array.Clear(_brains, 0, _brains.Length);
            MenuCursor = TitleStart;
            FastForward = false;
            ReleaseAll();
            SetScreen(FlowScreen.Title);
        }

        private void ReleaseAll()
        {
            _held.Clear();
            _bombPending = false;
        }

        private void SetScreen(FlowScreen screen, double tickEnd = double.NaN)
        {
            // 決着は実行した Tick 末。時計未初期化の手動遷移では下限を進めない。
            var time = double.IsFinite(tickEnd) ? tickEnd : _now;
            _boundary.Change(double.IsFinite(time) ? time : double.MinValue);
            Screen = screen;
            RestartClock();
            Version++;
        }
    }
}
