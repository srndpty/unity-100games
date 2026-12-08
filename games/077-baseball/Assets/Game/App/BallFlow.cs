using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    public enum FlowScreen
    {
        Title,

        /// <summary>遊び方。決定で試合を始める。</summary>
        HowTo,

        /// <summary>試合中（細かい段階は Core の <see cref="BallPhase"/>）。</summary>
        Playing,

        /// <summary>一時停止メニュー（Esc・フォーカス喪失）。Tick も止まる（044）。</summary>
        Paused,

        /// <summary>結果（得点表）。</summary>
        Result,
    }

    /// <summary>当てた意図が何をしたか。</summary>
    public enum InputEffect
    {
        /// <summary>今の画面・場面では意味がない（何も変えない）。</summary>
        Ignored,

        /// <summary>メニュー・画面の操作。</summary>
        Menu,

        /// <summary>投球の球種・コースを選んだ。</summary>
        Selected,

        /// <summary>押している矢印が変わり、カーソルの向きを Core へ渡した。</summary>
        Steered,

        /// <summary>Core の命令（<see cref="InputRecord.Command"/>）を出した。</summary>
        Command,
    }

    public enum CommandKind
    {
        None,
        StartPitch,
        Release,
        Swing,
    }

    /// <summary>
    /// 当てた意図の記録（操縦役の照合用、059・069・073）。受付番号（<see cref="BallFlow.Enqueue"/> の戻り値）で探す。
    /// 捨てた意図（版が違う・Tick の進行で場面が変わったフレームの残り）には記録がない。
    /// </summary>
    public readonly struct InputRecord
    {
        public InputRecord(int ticket, int match, int pitchNumber, InputKey key, InputEffect effect, CommandKind command, Refusal refusal, PitchKind kind, Course course, int steerX, int steerY)
        {
            Ticket = ticket;
            Match = match;
            PitchNumber = pitchNumber;
            Key = key;
            Effect = effect;
            Command = command;
            Refusal = refusal;
            Kind = kind;
            Course = course;
            SteerX = steerX;
            SteerY = steerY;
        }

        public int Ticket { get; }
        public int Match { get; }

        /// <summary>当てた後の球数（投球の開始なら新しい球の番号）。</summary>
        public int PitchNumber { get; }

        public InputKey Key { get; }
        public InputEffect Effect { get; }
        public CommandKind Command { get; }
        public Refusal Refusal { get; }

        /// <summary>当てた後の選んでいる球種・コース（投球の開始なら投げた球）。</summary>
        public PitchKind Kind { get; }

        public Course Course { get; }

        /// <summary>当てた後のカーソルの向き。</summary>
        public int SteerX { get; }

        public int SteerY { get; }

        public override string ToString() => $"受付 {Ticket} 試合 {Match} 球 {PitchNumber} {Key} {Effect} {Command} {Refusal} {Kind} {Course} 向き ({SteerX}, {SteerY})";
    }

    /// <summary>画面に反映する出来事（効果音など）。<see cref="BallFlow.TakeEvents"/> で取り出す。</summary>
    [Flags]
    public enum FlowEvents
    {
        None = 0,
        Started = 1,
        ScreenChanged = 1 << 1,
        Selected = 1 << 2,
        Windup = 1 << 3,
        Released = 1 << 4,
        Swung = 1 << 5,
        Strike = 1 << 6,
        Ball = 1 << 7,
        Foul = 1 << 8,
        Contact = 1 << 9,
        Caught = 1 << 10,
        Out = 1 << 11,
        Hit = 1 << 12,
        HomeRun = 1 << 13,
        Scored = 1 << 14,
        Change = 1 << 15,
        Won = 1 << 16,
        Lost = 1 << 17,
        Draw = 1 << 18,
    }

    /// <summary>
    /// 画面遷移と、キーの意図を Core の命令へ渡す窓口。CPU の投手・打者もここで Core に命令を出す。
    /// <para>
    /// 時計：始めた（再開した・速さが変わった）時刻を t0、Tick の速さを r とし、時刻 τ までに進める Tick は floor((τ − t0) × r)。
    /// r は等速（<see cref="BallConfig.TicksPerSecond"/>）か早送り（× <see cref="FlowConfig.FastMultiplier"/>）。早送りは人が操作する場面
    /// （<see cref="Interactive"/>）では効かず、場面が変わった Tick の時刻で時計を始め直す。時刻 τ の意図は τ までの Tick を進めてから当てる（022・056）。
    /// 一時停止・結果では Tick は進まない（044）。
    /// </para>
    /// <para>
    /// 意図は <see cref="Enqueue"/> でためて <see cref="Advance"/> が順に当てる。押したときの受付の版（<see cref="InputVersion"/>）と違えば捨てる。
    /// 版は画面と攻守が替わるたび、人の投球では Core の状態が変わるたびにも進める（Space の意味が投げ始め・リリースと変わる）。
    /// 人の打席では状態の変わり目で進めない：矢印とスイングは時刻の Tick の状態で当てるのが正しく、版で捨てると fps で結果が変わる。
    /// Tick を進めて版が変わったフレームは、その意図と残りの意図を捨てる（060・073）。
    /// 矢印の解放だけは捨てずに押している状態へ当てる（押したままの状態を残さない、035）。
    /// 押している矢印は、人の打席の間だけ覚えてカーソルの向きにする。攻守が替わったら忘れ、押し直しを求める（057）。
    /// フォーカスを失うと試合中は一時停止にして列と押している矢印を空にする（010）。
    /// </para>
    /// <para>シード：新しい試合は <c>firstSeed</c> から 1 ずつ進めた値。再戦も新しいシード。</para>
    /// </summary>
    public sealed class BallFlow
    {
        /// <summary>人のチーム（先攻）。</summary>
        public const int HumanTeam = 0;

        public const int TitleStart = 0;
        public const int TitleQuit = 1;
        public const int TitleItems = 2;

        public const int PauseResume = 0;
        public const int PauseTitle = 1;
        public const int PauseItems = 2;

        public const int ResultRematch = 0;
        public const int ResultTitle = 1;
        public const int ResultItems = 2;

        /// <summary>1 フレームにためられる意図の上限（超えた分は捨てる）。</summary>
        public const int MaxQueuedIntents = 256;

        private const int HeldLeft = 1;
        private const int HeldRight = 2;
        private const int HeldUp = 4;
        private const int HeldDown = 8;

        private readonly BallConfig _config;
        private readonly FlowConfig _flow;
        private readonly Queue<(Intent Intent, int Ticket)> _queue = new();
        private readonly Dictionary<int, InputRecord> _records = new();
        private int _tickets;
        private int _applying;
        private int _nextSeed;
        private double _origin = double.NaN;
        private long _ticksDone;
        private int _frameBudget;
        private bool _hasFocus = true;
        private int _held;
        private string _toast = string.Empty;
        private FlowEvents _events;
        private PitchPlan _pitchPlan;
        private int _pitchPlanFor = -1;
        private SwingPlan _swingPlan;
        private int _swingPlanFor = -1;
        private int _aimedFor = -1;
        private int _collectedCount;
        private BallPhase _lastPhase;
        private HalfInning _lastHalf;

        public BallFlow(BallConfig config, FlowConfig flow, int firstSeed)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            config.Validate();
            flow.Validate();
            _config = config.Copy();
            _flow = flow.Copy();
            _nextSeed = firstSeed;
            _frameBudget = _flow.MaxTicksPerFrame;
        }

        public FlowScreen Screen { get; private set; }

        /// <summary>今の試合（タイトルでは null）。</summary>
        public BallGame? Game { get; private set; }

        /// <summary>何試合目か。</summary>
        public int MatchNumber { get; private set; }

        public int Seed { get; private set; }

        /// <summary>キー入力の受付の版。</summary>
        public int InputVersion { get; private set; }

        /// <summary>人の投球で選んでいる球種（試合の始めにストレート）。</summary>
        public PitchKind SelectedKind { get; private set; }

        /// <summary>人の投球で選んでいるコース（試合の始めに真ん中）。</summary>
        public Course SelectedCourse { get; private set; }

        public bool Fast { get; private set; }

        public int MenuIndex { get; private set; }

        public bool QuitRequested { get; private set; }

        /// <summary>今の試合で、1 フレームの上限を超えて飛ばした Tick の数。</summary>
        public long DroppedTicks { get; private set; }

        /// <summary>今の試合で進めた Tick の数。</summary>
        public long Ticks { get; private set; }

        public int QueuedIntents => _queue.Count;

        public BallConfig Config => _config.Copy();

        public FlowConfig FlowSettings => _flow.Copy();

        public int MenuItems => Screen switch
        {
            FlowScreen.Title => TitleItems,
            FlowScreen.Paused => PauseItems,
            FlowScreen.Result => ResultItems,
            _ => 0,
        };

        public bool HumanBats => Game != null && Game.BattingTeam == HumanTeam;

        public bool HumanPitches => Game != null && Game.FieldingTeam == HumanTeam;

        /// <summary>人が投球を始められる（HUD の案内もこれで決める、016）。</summary>
        public bool CanStartPitch => Screen == FlowScreen.Playing && HumanPitches && Game!.Phase == BallPhase.PitchSelect;

        public bool CanRelease => Screen == FlowScreen.Playing && HumanPitches && Game!.Phase == BallPhase.Windup;

        public bool CanSwing => Screen == FlowScreen.Playing && HumanBats && Game!.Phase == BallPhase.InFlight && Game.SwingTick < 0;

        /// <summary>
        /// 人が操作する場面（早送りが効かない）。人が打つときは、CPU が投球を選ぶ間もミートカーソルを動かせるので含める
        /// （早送りでカーソルの速さが変わらない）。早送りが効くのは 1 球の判定・打球・打席の結果・攻守交代を見せる間。
        /// </summary>
        public bool Interactive
        {
            get
            {
                if (Game == null) { return false; }
                var phase = Game.Phase;
                return HumanPitches ? phase == BallPhase.PitchSelect || phase == BallPhase.Windup : phase is BallPhase.PitchSelect or BallPhase.Windup or BallPhase.InFlight;
            }
        }

        /// <summary>今の Tick の速さ（毎秒）。</summary>
        public int Rate => BallConfig.TicksPerSecond * (Fast && !Interactive ? _flow.FastMultiplier : 1);

        /// <summary>当てた意図の記録（今の試合の分。なければ null）。</summary>
        public InputRecord? Find(int ticket) => _records.TryGetValue(ticket, out var record) ? record : null;

        /// <summary>
        /// 意図をためる。受付番号（1 から数える）を返し、列があふれて捨てたら 0。
        /// 矢印の解放は列があふれていても受け付ける（捨てると、離したキーを押したままとみなし続ける）。解放は押下と対になるので際限なく溜まらない。
        /// </summary>
        public int Enqueue(Intent intent)
        {
            if (_queue.Count >= MaxQueuedIntents && !intent.IsRelease) { return 0; }
            _tickets++;
            _queue.Enqueue((intent, _tickets));
            return _tickets;
        }

        /// <summary>ためた意図を順に当て、時刻 <paramref name="now"/> までの Tick を進めてフレームを終える。1 フレームに 1 回呼ぶ。</summary>
        public void Advance(double now)
        {
            while (_queue.Count > 0)
            {
                var (intent, ticket) = _queue.Dequeue();
                if (!_hasFocus) { continue; }
                var before = InputVersion;
                AdvanceTo(intent.Time);
                if (InputVersion != before)
                {
                    // Tick を進めて場面が変わった：前の場面で押した入力なので、このフレームの残りも当てない（解放だけは当てる）。
                    ReleaseOnly(intent);
                    while (_queue.Count > 0) { ReleaseOnly(_queue.Dequeue().Intent); }
                    break;
                }

                if (intent.Version != InputVersion)
                {
                    ReleaseOnly(intent);
                    continue;
                }

                _applying = ticket;
                Apply(intent);
                if (!_records.ContainsKey(ticket)) { Record(intent.Key, InputEffect.Menu); }
                _applying = 0;
            }

            if (_hasFocus) { AdvanceTo(now); }
            _frameBudget = _flow.MaxTicksPerFrame;
        }

        /// <summary>時計と無関係に 1 Tick 進める（撮影・テスト用）。試合中でなければ何もしない。</summary>
        public void StepTick()
        {
            if (Screen != FlowScreen.Playing) { return; }
            Step();
        }

        /// <summary>フォーカスを失うと試合中は一時停止にし、ためた意図と押している矢印を捨てる。戻っても自動では再開しない。</summary>
        public void SetFocus(bool focus)
        {
            if (focus == _hasFocus) { return; }
            _hasFocus = focus;
            _queue.Clear();
            if (!focus && Screen == FlowScreen.Playing) { Pause(); }
        }

        public string TakeToast()
        {
            var toast = _toast;
            _toast = string.Empty;
            return toast;
        }

        public FlowEvents TakeEvents()
        {
            var events = _events;
            _events = FlowEvents.None;
            return events;
        }

        private void Apply(Intent intent)
        {
            switch (intent.Key)
            {
                case InputKey.Up:
                case InputKey.Down:
                case InputKey.Left:
                case InputKey.Right:
                    Arrow(intent);
                    break;
                case InputKey.Confirm:
                    Confirm(intent.Time);
                    break;
                case InputKey.Back:
                    if (Screen == FlowScreen.Playing) { Pause(); }
                    else if (Screen == FlowScreen.Paused) { Resume(intent.Time); }
                    else if (Screen == FlowScreen.HowTo) { SwitchTo(FlowScreen.Title); }
                    else { Record(intent.Key, InputEffect.Ignored); return; }
                    Record(intent.Key, InputEffect.Menu);
                    break;
                case InputKey.Kind:
                    if (Screen != FlowScreen.Playing || !HumanPitches || !Gauge.IsDefined((PitchKind)intent.Value))
                    {
                        Record(intent.Key, InputEffect.Ignored);
                        return;
                    }

                    SelectedKind = (PitchKind)intent.Value;
                    _events |= FlowEvents.Selected;
                    Record(intent.Key, InputEffect.Selected);
                    break;
                case InputKey.Fast:
                    if (Screen != FlowScreen.Playing)
                    {
                        Record(intent.Key, InputEffect.Ignored);
                        return;
                    }

                    Rebase(intent.Time);
                    Fast = !Fast;
                    Record(intent.Key, InputEffect.Menu);
                    break;
                case InputKey.Rematch:
                    if (Screen != FlowScreen.Result)
                    {
                        Record(intent.Key, InputEffect.Ignored);
                        return;
                    }

                    Begin(intent.Time);
                    break;
                case InputKey.Title:
                    if (Screen != FlowScreen.Paused && Screen != FlowScreen.Result)
                    {
                        Record(intent.Key, InputEffect.Ignored);
                        return;
                    }

                    ToTitle();
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(intent), intent.Key, "未定義のキーです。");
            }
        }

        private void Arrow(Intent intent)
        {
            if (intent.IsRelease)
            {
                ReleaseOnly(intent);
                Record(intent.Key, HumanBats && Screen == FlowScreen.Playing ? InputEffect.Steered : InputEffect.Ignored);
                return;
            }

            switch (Screen)
            {
                case FlowScreen.Title:
                case FlowScreen.Paused:
                case FlowScreen.Result:
                    if (intent.Key == InputKey.Up || intent.Key == InputKey.Down)
                    {
                        MenuIndex = (MenuIndex + (intent.Key == InputKey.Up ? MenuItems - 1 : 1)) % MenuItems;
                        Record(intent.Key, InputEffect.Menu);
                        return;
                    }

                    break;
                case FlowScreen.Playing:
                    if (HumanBats)
                    {
                        _held |= Bit(intent.Key);
                        ApplySteer();
                        Record(intent.Key, InputEffect.Steered);
                        return;
                    }

                    if (Game!.Phase == BallPhase.PitchSelect)
                    {
                        var (dx, dy) = Direction(intent.Key);
                        SelectedCourse = SelectedCourse.Move(dx, dy);
                        _events |= FlowEvents.Selected;
                        Record(intent.Key, InputEffect.Selected);
                        return;
                    }

                    break;
            }

            Record(intent.Key, InputEffect.Ignored);
        }

        /// <summary>矢印の解放だけを押している状態へ当てる（それ以外は何もしない）。</summary>
        private void ReleaseOnly(Intent intent)
        {
            if (!intent.IsRelease) { return; }
            var bit = Bit(intent.Key);
            if ((_held & bit) == 0) { return; }
            _held &= ~bit;
            ApplySteer();
        }

        private void ApplySteer()
        {
            if (Game == null || Game.IsFinished || !HumanBats) { return; }
            var x = ((_held & HeldRight) != 0 ? 1 : 0) - ((_held & HeldLeft) != 0 ? 1 : 0);
            var y = ((_held & HeldUp) != 0 ? 1 : 0) - ((_held & HeldDown) != 0 ? 1 : 0);
            if (x == Game.SteerX && y == Game.SteerY && Game.AimPoint == null) { return; }
            var refusal = Game.Steer(x, y);
            if (refusal != Refusal.Ok) { throw new InvalidOperationException($"カーソルの向きが拒否された：{refusal}"); }
        }

        private void ForgetHeld()
        {
            _held = 0;
            if (Game != null && !Game.IsFinished && HumanBats && (Game.SteerX != 0 || Game.SteerY != 0)) { Game.Steer(0, 0); }
        }

        private void Confirm(double time)
        {
            switch (Screen)
            {
                case FlowScreen.HowTo:
                    Begin(time);
                    return;
                case FlowScreen.Playing:
                    var game = Game!;
                    if (CanStartPitch) { Command(CommandKind.StartPitch, game.StartPitch(SelectedKind, SelectedCourse)); }
                    else if (CanRelease) { Command(CommandKind.Release, game.Release()); }
                    else if (HumanBats && game.Phase == BallPhase.InFlight) { Command(CommandKind.Swing, game.Swing()); }
                    else { Record(InputKey.Confirm, InputEffect.Ignored); }
                    return;
                default:
                    if (MenuItems > 0) { Choose(MenuIndex, time); }
                    return;
            }
        }

        private void Choose(int item, double time)
        {
            switch (Screen)
            {
                case FlowScreen.Title:
                    if (item == TitleStart) { SwitchTo(FlowScreen.HowTo); }
                    else if (item == TitleQuit) { QuitRequested = true; }
                    break;
                case FlowScreen.Paused:
                    if (item == PauseResume) { Resume(time); }
                    else if (item == PauseTitle) { ToTitle(); }
                    break;
                case FlowScreen.Result:
                    if (item == ResultRematch)
                    {
                        Begin(time);
                        return;
                    }

                    if (item == ResultTitle) { ToTitle(); }
                    break;
            }
        }

        /// <summary>人の命令の結果を記録し、出来事を集め、状態が変わったら版を進める。</summary>
        private void Command(CommandKind kind, Refusal refusal)
        {
            var game = Game!;
            Record(InputKey.Confirm, InputEffect.Command, kind, refusal);
            Collect(game);
            AfterChange();
        }

        private void Record(InputKey key, InputEffect effect, CommandKind command = CommandKind.None, Refusal refusal = Refusal.Ok)
        {
            if (_applying == 0) { return; }
            var game = Game;
            var kind = command == CommandKind.StartPitch && game != null ? game.PitchKind : SelectedKind;
            var course = command == CommandKind.StartPitch && game != null ? game.Course : SelectedCourse;
            _records[_applying] = new InputRecord(_applying, MatchNumber, game?.PitchNumber ?? 0, key, effect, command, refusal, kind, course, game?.SteerX ?? 0, game?.SteerY ?? 0);
        }

        private void Begin(double time)
        {
            Seed = _nextSeed;
            _nextSeed = unchecked(_nextSeed + 1);
            Game = BallGame.Standard(_config, Seed);
            MatchNumber++;
            _records.Clear();
            _held = 0;
            _pitchPlanFor = -1;
            _swingPlanFor = -1;
            _aimedFor = -1;
            _collectedCount = 0;
            SelectedKind = PitchKind.Straight;
            SelectedCourse = new Course(0, 0);
            DroppedTicks = 0;
            Ticks = 0;
            Fast = false;
            _toast = string.Empty;
            _events |= FlowEvents.Started;
            SwitchTo(FlowScreen.Playing);
            Rebase(time);
            _lastPhase = Game.Phase;
            _lastHalf = Game.Half;
            Collect(Game);
        }

        private void Pause()
        {
            ForgetHeld();
            SwitchTo(FlowScreen.Paused);
        }

        private void Resume(double time)
        {
            SwitchTo(FlowScreen.Playing);
            Rebase(time);
        }

        private void ToTitle()
        {
            Game = null;
            _held = 0;
            SwitchTo(FlowScreen.Title);
        }

        private void Rebase(double time)
        {
            _origin = time;
            _ticksDone = 0;
        }

        private void AdvanceTo(double time)
        {
            if (Screen != FlowScreen.Playing || double.IsNaN(time)) { return; }
            if (double.IsNaN(_origin))
            {
                _origin = time;
                return;
            }

            while (Screen == FlowScreen.Playing)
            {
                var rate = Rate;
                var elapsed = Math.Floor((time - _origin) * rate);
                if (!(elapsed > _ticksDone)) { return; }
                var target = elapsed > long.MaxValue / 2 ? long.MaxValue / 2 : (long)elapsed;
                if (_frameBudget <= 0)
                {
                    DroppedTicks += target - _ticksDone;
                    _ticksDone = target;
                    return;
                }

                _ticksDone++;
                _frameBudget--;
                Step();
                if (Rate != rate)
                {
                    // 速さが変わった：この Tick の時刻から時計を始め直す。
                    _origin += _ticksDone / (double)rate;
                    _ticksDone = 0;
                }
            }
        }

        /// <summary>1 Tick：Core を進め、CPU の判断を当てる。</summary>
        private void Step()
        {
            var game = Game!;
            if (game.IsFinished) { return; }
            _collectedCount = 0;
            game.Step();
            Ticks++;
            Collect(game);
            CpuAct(game);
            AfterChange();
        }

        private void CpuAct(BallGame game)
        {
            if (game.IsFinished) { return; }
            if (!HumanPitches)
            {
                if (game.Phase == BallPhase.PitchSelect && game.PhaseTick >= _flow.CpuThinkTicks)
                {
                    _pitchPlan = Cpu.Pitch(game, _flow);
                    CpuCommand(game, game.StartPitch(_pitchPlan.Kind, _pitchPlan.Course));
                    _pitchPlanFor = game.PitchNumber;
                }
                else if (game.Phase == BallPhase.Windup && _pitchPlanFor == game.PitchNumber && game.PhaseTick >= _pitchPlan.ReleaseTick)
                {
                    CpuCommand(game, game.Release());
                }

                return;
            }

            if (game.Phase != BallPhase.InFlight) { return; }
            if (_swingPlanFor != game.PitchNumber)
            {
                _swingPlan = Cpu.Bat(game, _flow);
                _swingPlanFor = game.PitchNumber;
            }

            if (_aimedFor != game.PitchNumber && game.PhaseTick >= _swingPlan.ReactTick)
            {
                _aimedFor = game.PitchNumber;
                CpuCommand(game, game.Aim(_swingPlan.Aim));
            }

            if (_swingPlan.Swing && game.SwingTick < 0 && game.PhaseTick >= _swingPlan.SwingTick) { CpuCommand(game, game.Swing()); }
        }

        private void CpuCommand(BallGame game, Refusal refusal)
        {
            if (refusal != Refusal.Ok) { throw new InvalidOperationException($"CPU の命令が拒否された：{refusal}（{game.Phase}）"); }
            Collect(game);
        }

        /// <summary>状態・表裏・終わりの変化を見て、版を進め・押している矢印を忘れ・結果へ移る。</summary>
        private void AfterChange()
        {
            var game = Game!;
            if (game.Half != _lastHalf)
            {
                _lastHalf = game.Half;
                _held = 0;
                InputVersion++;
            }

            if (game.Phase != _lastPhase)
            {
                _lastPhase = game.Phase;
                if (HumanPitches) { InputVersion++; }
            }

            if (game.IsFinished && Screen == FlowScreen.Playing)
            {
                _events |= game.Winner switch
                {
                    GameWinner.Visitors => FlowEvents.Won,
                    GameWinner.Home => FlowEvents.Lost,
                    _ => FlowEvents.Draw,
                };
                _toast = Texts.Outcome(game);
                SwitchTo(FlowScreen.Result);
            }
        }

        /// <summary>直前の Step・命令の出来事を知らせと効果音にする（命令の出来事は次の Step で消えるので命令の直後にも拾う、060）。</summary>
        private void Collect(BallGame game)
        {
            for (var i = _collectedCount; i < game.Events.Count; i++) { Notice(game, game.Events[i]); }
            _collectedCount = game.Events.Count;
        }

        private void Notice(BallGame game, GameEvent e)
        {
            var text = Texts.Describe(game, e);
            if (text.Length > 0) { _toast = text; }
            _events |= e.Kind switch
            {
                GameEventKind.WindupStarted => FlowEvents.Windup,
                GameEventKind.Released => FlowEvents.Released,
                GameEventKind.Swung => FlowEvents.Swung,
                GameEventKind.Called => (PitchCall)e.Value switch
                {
                    PitchCall.CalledStrike or PitchCall.SwingingStrike => FlowEvents.Strike,
                    PitchCall.Ball => FlowEvents.Ball,
                    PitchCall.Foul => FlowEvents.Foul,
                    _ => FlowEvents.None,
                },
                GameEventKind.Contact => FlowEvents.Contact,
                GameEventKind.Caught => FlowEvents.Caught,
                GameEventKind.Out => FlowEvents.Out,
                GameEventKind.PlateEnded => (PlateResult)e.Value switch
                {
                    PlateResult.HomeRun => FlowEvents.HomeRun,
                    PlateResult.InfieldHit or PlateResult.OneBaseHit or PlateResult.TwoBaseHit or PlateResult.ThreeBaseHit => FlowEvents.Hit,
                    _ => FlowEvents.None,
                },
                GameEventKind.Scored => FlowEvents.Scored,
                GameEventKind.HalfEnded => FlowEvents.Change,
                _ => FlowEvents.None,
            };
        }

        private void SwitchTo(FlowScreen screen)
        {
            if (Screen == screen) { return; }
            Screen = screen;
            MenuIndex = 0;
            InputVersion++;
            _events |= FlowEvents.ScreenChanged;
        }

        private static int Bit(InputKey key) => key switch
        {
            InputKey.Left => HeldLeft,
            InputKey.Right => HeldRight,
            InputKey.Up => HeldUp,
            InputKey.Down => HeldDown,
            _ => 0,
        };

        private static (int X, int Y) Direction(InputKey key) => key switch
        {
            InputKey.Left => (-1, 0),
            InputKey.Right => (1, 0),
            InputKey.Up => (0, 1),
            InputKey.Down => (0, -1),
            _ => (0, 0),
        };
    }
}
