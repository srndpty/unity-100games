using System;
using System.Collections.Generic;
using IntGeometry;
using TileMotion;

namespace Game.Core
{
    /// <summary>
    /// 1 試合（先攻 0・後攻 1、3 イニング）のプレー状態 FSM。時間は Tick で進み（<see cref="Step"/>）、命令は Tick の間に当てる。
    /// 命令：守備側の <see cref="StartPitch"/>・<see cref="Release"/>、攻撃側の <see cref="Swing"/>・<see cref="Steer"/>・<see cref="Aim"/>。
    /// Core は誰が人かを知らない（どちらの命令も受け付け、役割の振り分けは App が行う）。
    /// 拒否（<see cref="Refusal"/>）は状態・乱数・出来事・ハッシュを変えない。
    /// 乱数は（シード, 投球の通し番号, 用途）から毎回派生するので、状態に乱数の内部状態を持たない。
    /// 出来事（<see cref="Events"/>）は <see cref="Step"/> の始めに消え、命令で起きた出来事はその後に足される（呼び出し側が命令の直後と Step の後に読む）。
    /// </summary>
    public sealed class BallGame
    {
        public const int Balls4 = 4;
        public const int Strikes3 = 3;
        public const int Outs3 = 3;

        internal const int PurposeScatter = 1;
        internal const int PurposeSpray = 2;

        private static readonly int _resultKinds = Enum.GetValues(typeof(PlateResult)).Length;

        private readonly BallConfig _config;
        private readonly TeamData[] _teams;
        private readonly int[,] _runs = new int[2, BallConfig.MaxInnings];
        private readonly int[] _order = new int[2];
        private readonly int[,] _tally = new int[2, _resultKinds];
        private readonly List<GameEvent> _events = new();
        private readonly IReadOnlyList<GameEvent> _eventsView;
        private int _serial;
        private GameWinner _ending;

        private BallGame(BallConfig config, TeamData visitors, TeamData home, int seed)
        {
            _config = config;
            _teams = new[] { visitors, home };
            Seed = seed;
            _eventsView = _events.AsReadOnly();
            StartPlate();
        }

        public int Seed { get; }

        /// <summary>設定の写し。</summary>
        public BallConfig Config => _config.Copy();

        public int Innings => _config.Innings;

        public BallPhase Phase { get; private set; }

        /// <summary>今のプレー状態に入ってからの Tick。</summary>
        public int PhaseTick { get; private set; }

        public bool IsFinished => Phase == BallPhase.GameOver;

        public GameWinner Winner { get; private set; }

        /// <summary>今のイニング（0 から）。</summary>
        public int Inning { get; private set; }

        public HalfInning Half { get; private set; }

        public int Outs { get; private set; }

        public int Balls { get; private set; }

        public int Strikes { get; private set; }

        public Bases Bases { get; private set; }

        /// <summary>投げた球の通し番号（ワインドアップを始めるたびに 1 増える）。</summary>
        public int PitchNumber { get; private set; }

        /// <summary>打席の通し番号（1 から）。</summary>
        public int PlateNumber { get; private set; }

        /// <summary>攻撃のチーム（表 0・裏 1）。</summary>
        public int BattingTeam => Half == HalfInning.Top ? 0 : 1;

        public int FieldingTeam => 1 - BattingTeam;

        /// <summary>攻撃のチームの今の打順（0〜2）。</summary>
        public int BatterOrder => _order[BattingTeam];

        public BatterData Batter => _teams[BattingTeam].Batter(BatterOrder);

        /// <summary>ワインドアップ・飛行中の球種とコース。</summary>
        public PitchKind PitchKind { get; private set; }

        public Course Course { get; private set; }

        /// <summary>飛んでいる・最後に投げた球（まだ投げていなければ null）。</summary>
        public PitchFlight? Flight { get; private set; }

        /// <summary>スイングした Tick（飛行中の <see cref="PhaseTick"/>。していなければ -1）。</summary>
        public int SwingTick { get; private set; } = -1;

        /// <summary>最後のスイングの判定（なければ null）。</summary>
        public SwingResult? LastSwing { get; private set; }

        public Vec2i Cursor { get; private set; } = FieldLayout.ZoneCenter;

        public int CursorRadius => _config.CursorRadius(Batter.Meet);

        public int SteerX { get; private set; }

        public int SteerY { get; private set; }

        /// <summary>カーソルの狙い（CPU 用、なければ null）。</summary>
        public Vec2i? AimPoint { get; private set; }

        /// <summary>斜めに動かすときの各軸の端数（1/256 mm）。向きを変えると 0 に戻る。</summary>
        public int DiagonalCarry { get; private set; }

        /// <summary>見せている打球（なければ null）。</summary>
        public PlayOutcome? Play { get; private set; }

        public PitchCall LastCall { get; private set; }

        public PlateResult? LastResult { get; private set; }

        /// <summary>ワインドアップ中のゲージの値（0〜1000。ワインドアップでなければ 0）。</summary>
        public int GaugeValue => Phase == BallPhase.Windup ? Gauge.Value(PhaseTick, _config.GaugeRiseTicks) : 0;

        public IReadOnlyList<GameEvent> Events => _eventsView;

        public static BallGame Create(BallConfig config, TeamData visitors, TeamData home, int seed)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            if (visitors == null) { throw new ArgumentNullException(nameof(visitors)); }
            if (home == null) { throw new ArgumentNullException(nameof(home)); }
            var copy = config.Copy();
            copy.Validate();
            return new BallGame(copy, visitors, home, seed);
        }

        public static BallGame Standard(BallConfig config, int seed) => Create(config, StandardTeams.Visitors(), StandardTeams.Home(), seed);

        public TeamData Team(int team) => _teams[team];

        /// <summary>そのチームのそのイニングの得点。</summary>
        public int RunsIn(int team, int inning) => _runs[team, inning];

        public int Runs(int team)
        {
            var total = 0;
            for (var i = 0; i < BallConfig.MaxInnings; i++) { total += _runs[team, i]; }
            return total;
        }

        /// <summary>そのチームの打席の結果の数。</summary>
        public int Tally(int team, PlateResult result) => _tally[team, (int)result];

        /// <summary>そのチームの次の打順。</summary>
        public int OrderOf(int team) => _order[team];

        // ---- 命令 ----

        /// <summary>球種とコースを決めてワインドアップを始める（投球を選ぶ状態だけ）。</summary>
        public Refusal StartPitch(PitchKind kind, Course course)
        {
            if (IsFinished) { return Refusal.Finished; }
            if (Phase != BallPhase.PitchSelect) { return Refusal.WrongPhase; }
            if (!Gauge.IsDefined(kind) || !course.IsValid) { return Refusal.OutOfRange; }
            PitchKind = kind;
            Course = course;
            PitchNumber++;
            Enter(BallPhase.Windup);
            _events.Add(new GameEvent(GameEventKind.WindupStarted, (int)kind));
            return Refusal.Ok;
        }

        /// <summary>ゲージの今の値で球を離す（ワインドアップだけ）。</summary>
        public Refusal Release()
        {
            if (IsFinished) { return Refusal.Finished; }
            if (Phase != BallPhase.Windup) { return Refusal.WrongPhase; }
            Throw(GaugeValue);
            return Refusal.Ok;
        }

        /// <summary>スイングする（飛行中に 1 回だけ）。カーソルはここで止まる。</summary>
        /// <summary>
        /// 当たりうる最後のスイングの <see cref="PhaseTick"/>（通過 ＋ 窓 − スイングから当たりまで）。
        /// 飛行中はこの Tick の入力を受け付けてから判定へ移る（窓・遅れが 0 でも、ちょうどの時機に振れる）。
        /// </summary>
        public int LastHittingSwingTick => Flight is PitchFlight flight ? flight.Ticks + _config.TimingWindow - _config.SwingDelay : -1;

        public Refusal Swing()
        {
            if (IsFinished) { return Refusal.Finished; }
            if (Phase != BallPhase.InFlight) { return Refusal.WrongPhase; }
            if (SwingTick >= 0) { return Refusal.AlreadySwung; }
            SwingTick = PhaseTick;
            _events.Add(new GameEvent(GameEventKind.Swung, PhaseTick));
            return Refusal.Ok;
        }

        /// <summary>
        /// カーソルを動かす向き（各 -1〜1、押しているキーから）。どの状態でも向きを持ち、動くのは投球を待つ・ワインドアップ・スイング前の飛行中だけ。狙いは消える。
        /// 斜めは各軸 181/256 倍で端数を持ち越すので、同じ向きで n Tick 動いた長さは n × <see cref="BallConfig.CursorSpeed"/> 以下で、CPU の狙い（<see cref="Aim"/>）と同じ上限。
        /// </summary>
        public Refusal Steer(int x, int y)
        {
            if (IsFinished) { return Refusal.Finished; }
            if (x < -1 || x > 1 || y < -1 || y > 1) { return Refusal.OutOfRange; }
            if (x != SteerX || y != SteerY) { DiagonalCarry = 0; }
            SteerX = x;
            SteerY = y;
            AimPoint = null;
            return Refusal.Ok;
        }

        /// <summary>カーソルを点へ向けて動かす（CPU 用。1 Tick に動く長さは <see cref="BallConfig.CursorSpeed"/> 以下で、人の斜めと同じ上限）。向きは 0 になる。</summary>
        public Refusal Aim(Vec2i point)
        {
            if (IsFinished) { return Refusal.Finished; }
            if (point.X < FieldLayout.CursorMinX || point.X > FieldLayout.CursorMaxX || point.Y < FieldLayout.CursorMinY || point.Y > FieldLayout.CursorMaxY) { return Refusal.OutOfRange; }
            AimPoint = point;
            SteerX = 0;
            SteerY = 0;
            DiagonalCarry = 0;
            return Refusal.Ok;
        }

        // ---- 時間 ----

        /// <summary>1 Tick 進める。待ちが 0 の状態は同じ Tick に続けて進める（人の操作を待つ状態か打球で止まる）。</summary>
        public void Step()
        {
            _events.Clear();
            if (IsFinished) { return; }
            PhaseTick++;
            MoveCursor();
            for (var guard = 0; guard < 16; guard++)
            {
                if (!Advance()) { return; }
            }

            throw new InvalidOperationException("1 Tick の状態の移り変わりが多すぎます。");
        }

        /// <summary>今の状態の待ちが終わっていれば次へ移る。移ったら true（続けて確かめる）。</summary>
        private bool Advance()
        {
            switch (Phase)
            {
                case BallPhase.PitchSelect:
                    return false;
                case BallPhase.Windup:
                    if (PhaseTick < _config.WindupLimitTicks) { return false; }
                    Throw(0);
                    return false;
                case BallPhase.InFlight:
                    if (PhaseTick < Flight!.Value.Ticks + _config.TimingWindow || PhaseTick <= LastHittingSwingTick) { return false; }
                    ResolvePitch();
                    return true;
                case BallPhase.PitchResult:
                    if (PhaseTick < _config.PitchResultTicks) { return false; }
                    SwingTick = -1;
                    Enter(BallPhase.PitchSelect);
                    return false;
                case BallPhase.InPlay:
                    var play = Play!;
                    if (play.Fielder is Fielder f && PhaseTick == play.FieldTick)
                    {
                        _events.Add(new GameEvent(play.Kind == PlayKind.Caught ? GameEventKind.Caught : GameEventKind.Fielded, (int)f));
                    }

                    if (PhaseTick < play.EndTick) { return false; }
                    if (play.Kind == PlayKind.Foul)
                    {
                        if (Strikes < Strikes3 - 1) { Strikes++; }
                        Enter(BallPhase.PitchResult);
                        return true;
                    }

                    ApplyPlate(play.Result!.Value, play.Advance!.Value);
                    return true;
                case BallPhase.PlateResult:
                    if (PhaseTick < _config.PlateResultTicks) { return false; }
                    AfterPlate();
                    return true;
                case BallPhase.Change:
                    if (PhaseTick < _config.ChangeTicks) { return false; }
                    if (Half == HalfInning.Bottom) { Inning++; }
                    Half = Half == HalfInning.Top ? HalfInning.Bottom : HalfInning.Top;
                    Outs = 0;
                    Bases = Bases.Empty;
                    StartPlate();
                    return false;
                default:
                    return false;
            }
        }

        // ---- ハッシュ ----

        /// <summary>以後の進み方を決める全ての状態と設定・チームの指紋のハッシュ。</summary>
        public uint Hash()
        {
            var hash = StateHash.Start();
            hash.Mix(Seed);
            _config.MixInto(ref hash);
            foreach (var team in _teams)
            {
                hash.Mix(team.Control);
                for (var i = 0; i < TeamData.Batters; i++)
                {
                    var b = team.Batter(i);
                    hash.Mix(b.Meet);
                    hash.Mix(b.Power);
                    hash.Mix(b.Speed);
                }
            }

            hash.Mix((int)Phase);
            hash.Mix(PhaseTick);
            hash.Mix((int)Winner);
            hash.Mix((int)_ending);
            hash.Mix(Inning);
            hash.Mix((int)Half);
            hash.Mix(Outs);
            hash.Mix(Balls);
            hash.Mix(Strikes);
            Bases.MixInto(ref hash);
            hash.Mix(_serial);
            hash.Mix(PitchNumber);
            hash.Mix(PlateNumber);
            hash.Mix(_order[0]);
            hash.Mix(_order[1]);
            for (var t = 0; t < 2; t++)
            {
                for (var i = 0; i < BallConfig.MaxInnings; i++) { hash.Mix(_runs[t, i]); }
            }

            hash.Mix((int)PitchKind);
            hash.Mix(Course.Column);
            hash.Mix(Course.Row);
            hash.Mix(Flight.HasValue);
            if (Flight is PitchFlight flight)
            {
                hash.Mix((int)flight.Kind);
                hash.Mix(flight.Arrival.X);
                hash.Mix(flight.Arrival.Y);
                hash.Mix(flight.Ticks);
            }

            hash.Mix(SwingTick);
            hash.Mix(Cursor.X);
            hash.Mix(Cursor.Y);
            hash.Mix(SteerX);
            hash.Mix(SteerY);
            hash.Mix(DiagonalCarry);
            hash.Mix(AimPoint.HasValue);
            if (AimPoint is Vec2i aim)
            {
                hash.Mix(aim.X);
                hash.Mix(aim.Y);
            }

            hash.Mix(Play != null);
            if (Play != null)
            {
                hash.Mix((int)Play.Kind);
                hash.Mix(Play.Ball.ExitSpeed);
                hash.Mix(Play.Ball.Launch);
                hash.Mix(Play.Ball.Spray);
            }

            return hash.Value;
        }

        // ---- テスト用 ----

        /// <summary>テスト用：場面を置く（打席の始めの状態にする）。</summary>
        internal void Situate(int inning, HalfInning half, int outs, Bases bases, int visitorRuns = 0, int homeRuns = 0, int balls = 0, int strikes = 0)
        {
            if (inning < 0 || inning >= _config.Innings) { throw new ArgumentOutOfRangeException(nameof(inning)); }
            if (outs < 0 || outs >= Outs3) { throw new ArgumentOutOfRangeException(nameof(outs)); }
            Array.Clear(_runs, 0, _runs.Length);
            _runs[0, 0] = visitorRuns;
            _runs[1, 0] = homeRuns;
            Inning = inning;
            Half = half;
            Outs = outs;
            Bases = bases;
            for (var b = 1; b <= 3; b++) { _serial = Math.Max(_serial, bases[b].Id); }
            _ending = GameWinner.None;
            Winner = GameWinner.None;
            StartPlate();
            Balls = balls;
            Strikes = strikes;
        }

        /// <summary>テスト用：打球を使わずに打席の結果を当てる（外野への安打の狙いは <paramref name="desired"/>）。</summary>
        internal void ResolvePlate(PlateResult result, int[]? desired = null)
        {
            if (Phase != BallPhase.PitchSelect) { throw new InvalidOperationException("打席の始めでだけ使えます。"); }
            _events.Clear();
            ApplyPlate(result, BaseRunning.Resolve(Bases, NewBatterRunner(), result, desired));
        }

        /// <summary>テスト用：決めた通過点とスイングで 1 球を投げる（ぶれ 0、カーソルを置いて、<paramref name="swingTick"/> が負ならスイングしない）。</summary>
        internal void PitchAt(PitchKind kind, Course course, Vec2i cursor, int swingTick)
        {
            if (StartPitch(kind, course) != Refusal.Ok) { throw new InvalidOperationException("投げられません。"); }
            Throw(Gauge.Top);
            Cursor = cursor;
            while (Phase == BallPhase.InFlight)
            {
                if (PhaseTick == swingTick) { Swing(); }
                Step();
            }
        }

        // ---- 中身 ----

        private void Enter(BallPhase phase)
        {
            Phase = phase;
            PhaseTick = 0;
        }

        private void StartPlate()
        {
            Balls = 0;
            Strikes = 0;
            Cursor = FieldLayout.ZoneCenter;
            AimPoint = null;
            DiagonalCarry = 0;
            SwingTick = -1;
            Play = null;
            PlateNumber++;
            Enter(BallPhase.PitchSelect);
            _events.Add(new GameEvent(GameEventKind.PlateStarted, BattingTeam, BatterOrder));
        }

        /// <summary>斜めの各軸の倍率 181/256（181² × 2 ＝ 65522 ≦ 256² なので、斜めの 1 Tick の長さは速さ以下）。</summary>
        public const int DiagonalNumerator = 181;

        public const int DiagonalDenominator = 256;

        private void MoveCursor()
        {
            if (Phase is not (BallPhase.PitchSelect or BallPhase.Windup or BallPhase.InFlight) || SwingTick >= 0) { return; }
            var speed = _config.CursorSpeed;
            int x, y;
            if (AimPoint is Vec2i aim)
            {
                var dx = (long)aim.X - Cursor.X;
                var dy = (long)aim.Y - Cursor.Y;
                var length = IntMath.SqrtCeiling((dx * dx) + (dy * dy));
                if (length <= speed)
                {
                    x = aim.X;
                    y = aim.Y;
                }
                else
                {
                    x = Cursor.X + (int)(dx * speed / length);
                    y = Cursor.Y + (int)(dy * speed / length);
                }
            }
            else if (SteerX != 0 && SteerY != 0)
            {
                // 斜め：各軸 speed × 181/256（√2 で割った値より僅かに小さい）。端数を持ち越すので、速さ 1 でも止まらない。
                var total = DiagonalCarry + ((long)speed * DiagonalNumerator);
                var step = (int)(total / DiagonalDenominator);
                DiagonalCarry = (int)(total % DiagonalDenominator);
                x = Cursor.X + (SteerX * step);
                y = Cursor.Y + (SteerY * step);
            }
            else
            {
                x = Cursor.X + (SteerX * speed);
                y = Cursor.Y + (SteerY * speed);
            }

            Cursor = new Vec2i(IntMath.Clamp(x, FieldLayout.CursorMinX, FieldLayout.CursorMaxX), IntMath.Clamp(y, FieldLayout.CursorMinY, FieldLayout.CursorMaxY));
        }

        private void Throw(int gauge)
        {
            var radius = Gauge.ScatterRadius(gauge, _config.MaxScatter);
            var random = RandomSeries.Derive(Seed, PitchNumber, PurposeScatter);
            var angle = random.Next(Trig.FullTurn);
            var scatter = new Vec2i((int)((long)Trig.Cos(angle) * radius / Trig.One), (int)((long)Trig.Sin(angle) * radius / Trig.One));
            Flight = PitchFlight.Create(_config, PitchKind, Course, scatter);
            SwingTick = -1;
            LastSwing = null;
            Play = null;
            Enter(BallPhase.InFlight);
            _events.Add(new GameEvent(GameEventKind.Released, gauge, radius));
        }

        private void ResolvePitch()
        {
            var flight = Flight!.Value;
            if (SwingTick < 0)
            {
                Count(flight.IsStrike ? PitchCall.CalledStrike : PitchCall.Ball);
                return;
            }

            var timing = SwingTick + _config.SwingDelay - flight.Ticks;
            var swing = SwingJudge.Judge(_config, Batter, flight.Arrival, Cursor, timing);
            LastSwing = swing;
            if (!swing.Hit)
            {
                Count(PitchCall.SwingingStrike);
                return;
            }

            var spread = RandomSeries.Derive(Seed, PitchNumber, PurposeSpray).Range(-_config.SpraySpread, _config.SpraySpread);
            var ball = BattedBall.Fly(_config, swing.ExitSpeed, swing.Launch, swing.Spray + spread);
            Play = PlayOutcome.Resolve(_config, ball, Bases, NewBatterRunner());
            _events.Add(new GameEvent(GameEventKind.Contact, (int)ball.Kind, swing.Quality));
            LastCall = Play.Kind == PlayKind.Foul ? PitchCall.Foul : PitchCall.InPlay;
            _events.Add(new GameEvent(GameEventKind.Called, (int)LastCall));
            Enter(BallPhase.InPlay);
        }

        private Runner NewBatterRunner() => new(_serial + 1, Batter.Speed, BatterOrder);

        private void Count(PitchCall call)
        {
            LastCall = call;
            _events.Add(new GameEvent(GameEventKind.Called, (int)call));
            if (call == PitchCall.Ball)
            {
                Balls++;
                if (Balls >= Balls4)
                {
                    ApplyPlate(PlateResult.Walk, BaseRunning.Resolve(Bases, NewBatterRunner(), PlateResult.Walk));
                    return;
                }
            }
            else
            {
                Strikes++;
                if (Strikes >= Strikes3)
                {
                    ApplyPlate(PlateResult.Strikeout, BaseRunning.Resolve(Bases, NewBatterRunner(), PlateResult.Strikeout));
                    return;
                }
            }

            Enter(BallPhase.PitchResult);
        }

        /// <summary>打席の結果を当てる：アウト・塁・得点（3 アウト目のゴロアウトの得点とサヨナラの後の得点は数えない）。</summary>
        private void ApplyPlate(PlateResult result, Advance advance)
        {
            var team = BattingTeam;
            if (!advance.BatterOut && advance.Finals[0] >= 0) { _serial++; }
            LastResult = result;
            _tally[team, (int)result]++;
            _events.Add(new GameEvent(GameEventKind.PlateEnded, (int)result));
            _order[team] = (_order[team] + 1) % TeamData.Batters;
            if (advance.BatterOut)
            {
                Outs++;
                _events.Add(new GameEvent(GameEventKind.Out, Outs));
            }

            if (Outs >= Outs3)
            {
                if (advance.Scorers.Count > 0) { _events.Add(new GameEvent(GameEventKind.RunsCancelled, advance.Scorers.Count, 1)); }
            }
            else
            {
                Bases = advance.After;
                var walkOff = Half == HalfInning.Bottom && Inning == _config.Innings - 1;
                for (var i = 0; i < advance.Scorers.Count; i++)
                {
                    _runs[team, Inning]++;
                    _events.Add(new GameEvent(GameEventKind.Scored, team, advance.Scorers[i].Id));
                    if (walkOff && Runs(1) > Runs(0))
                    {
                        _ending = GameWinner.Home;
                        var rest = advance.Scorers.Count - i - 1;
                        if (rest > 0 && result != PlateResult.HomeRun)
                        {
                            _events.Add(new GameEvent(GameEventKind.RunsCancelled, rest));
                            break;
                        }
                    }
                }
            }

            Enter(BallPhase.PlateResult);
        }

        private void AfterPlate()
        {
            var last = Inning == _config.Innings - 1;
            if (_ending == GameWinner.None && Outs >= Outs3)
            {
                if (last && Half == HalfInning.Top && Runs(1) > Runs(0)) { _ending = GameWinner.Home; }
                else if (last && Half == HalfInning.Bottom)
                {
                    var v = Runs(0);
                    var h = Runs(1);
                    _ending = v > h ? GameWinner.Visitors : h > v ? GameWinner.Home : GameWinner.Draw;
                }
            }

            if (_ending != GameWinner.None)
            {
                Winner = _ending;
                Enter(BallPhase.GameOver);
                _events.Add(new GameEvent(GameEventKind.GameEnded, (int)Winner));
                return;
            }

            if (Outs >= Outs3)
            {
                Enter(BallPhase.Change);
                var nextInning = Half == HalfInning.Bottom ? Inning + 1 : Inning;
                var nextHalf = Half == HalfInning.Top ? HalfInning.Bottom : HalfInning.Top;
                _events.Add(new GameEvent(GameEventKind.HalfEnded, nextInning, (int)nextHalf));
                return;
            }

            StartPlate();
        }
    }
}
