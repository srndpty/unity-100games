using System;
using System.Collections.Generic;
using IntGeometry;

namespace Game.Core
{
    /// <summary>打球の結末の種類（守備の規則で決まる）。</summary>
    public enum PlayKind
    {
        Foul,

        /// <summary>空中の球を捕った（フライ・ライナー）。</summary>
        Caught,

        /// <summary>内野手が地面の球を捕って一塁へ投げ、打者より先に着いた。</summary>
        GroundOut,

        /// <summary>内野手が地面の球を捕ったが、打者が先に一塁に着いた。</summary>
        InfieldHit,

        /// <summary>落ちたフライ・ライナー、または外野手が拾ったゴロ（安打。塁打数は返球の時刻で決まる）。</summary>
        Hit,

        HomeRun,
    }

    /// <summary>走者 1 人の動き（表示用）：塁 <see cref="From"/> から <see cref="To"/> まで、<see cref="Start"/> Tick から 1 塁 <see cref="TicksPerBase"/> で走る。</summary>
    public readonly struct RunnerMove
    {
        public RunnerMove(Runner runner, int from, int to, int start, int ticksPerBase, int outTick)
        {
            Runner = runner;
            From = from;
            To = to;
            Start = start;
            TicksPerBase = ticksPerBase;
            OutTick = outTick;
        }

        public Runner Runner { get; }

        /// <summary>出発の塁（0 は打者）。</summary>
        public int From { get; }

        /// <summary>着く塁（4 は本塁）。</summary>
        public int To { get; }

        public int Start { get; }

        public int TicksPerBase { get; }

        /// <summary>アウトになった Tick（アウトでなければ -1）。</summary>
        public int OutTick { get; }

        /// <summary>着く Tick。</summary>
        public int Arrive => Start + ((To - From) * TicksPerBase);

        /// <summary>その Tick の位置（塁間を直線で、着いたら止まる）。</summary>
        public Vec2i At(int tick)
        {
            if (To <= From) { return FieldLayout.Base(From); }
            var run = Math.Max(0, Math.Min((long)(To - From) * TicksPerBase, tick - (long)Start));
            var leg = (int)(run / TicksPerBase);
            var rest = run - ((long)leg * TicksPerBase);
            if (From + leg >= To) { return FieldLayout.Base(To); }
            var a = FieldLayout.Base(From + leg);
            var b = FieldLayout.Base(From + leg + 1);
            return new Vec2i(a.X + (int)((b.X - (long)a.X) * rest / TicksPerBase), a.Y + (int)((b.Y - (long)a.Y) * rest / TicksPerBase));
        }
    }

    /// <summary>
    /// 1 つの打球の結末と、その間の動き（表示用）。打った瞬間に全てを決め、試合は <see cref="EndTick"/> まで Tick で見せてから結果を当てる。
    /// <para>
    /// 守備の規則（単純、複雑な守備 AI はしない）：野手は守備位置から反応 <see cref="BallConfig.FielderReactTicks"/> の後に一直線に走る。
    /// 打球の軌跡を Tick の順に見て、空中で捕れる高さ（<see cref="BallConfig.CatchHeight"/> 以下）の点、または地面の点に、
    /// その Tick までに着ける野手がいれば、最も早く着ける野手（同じなら番号の小さい方）が捕る。誰も着けなければ止まった点で最も早く着ける野手が拾う。
    /// 空中で捕れば <see cref="PlayKind.Caught"/>。ゴロ（<see cref="BattedKind.Grounder"/>）を内野手が捕れば一塁へ投げ、打者より先に着けば（同時は打者が勝ち）ゴロアウト。
    /// それ以外（落ちたフライ・ライナー、外野手が拾ったゴロ）は安打で、返球（拾った点から各塁へ）より <see cref="BallConfig.ExtraBaseMargin"/> 早く着ける最も先の塁まで進む。
    /// </para>
    /// </summary>
    public sealed class PlayOutcome
    {
        /// <summary>本塁打の走者が 1 塁を回る Tick（見せる長さを抑える）。</summary>
        public const int HomeRunPace = 45;

        private readonly RunnerMove[] _runners;

        private PlayOutcome(BattedBall ball, PlayKind kind, PlateResult? result, Fielder? fielder, int fieldTick, Vec2i fieldPoint, int throwBase, int throwArrive, RunnerMove[] runners, int endTick, Advance? advance)
        {
            Ball = ball;
            Kind = kind;
            Result = result;
            Fielder = fielder;
            FieldTick = fieldTick;
            FieldPoint = fieldPoint;
            ThrowBase = throwBase;
            ThrowArrive = throwArrive;
            _runners = runners;
            EndTick = endTick;
            Advance = advance;
        }

        public BattedBall Ball { get; }

        public PlayKind Kind { get; }

        /// <summary>打席の結果（ファウルなら null）。</summary>
        public PlateResult? Result { get; }

        /// <summary>球を捕った・拾った野手（ファウル・本塁打なら null）。</summary>
        public Fielder? Fielder { get; }

        public int FieldTick { get; }

        public Vec2i FieldPoint { get; }

        /// <summary>送球・返球の先の塁（なければ -1）。</summary>
        public int ThrowBase { get; }

        public int ThrowArrive { get; }

        public IReadOnlyList<RunnerMove> Runners => Array.AsReadOnly(_runners);

        /// <summary>見せ終わる Tick。</summary>
        public int EndTick { get; }

        /// <summary>塁と得点の結果（ファウルなら null）。</summary>
        public Advance? Advance { get; }

        /// <summary>その Tick の球の位置（地面の点・高さ）。</summary>
        public (Vec2i Ground, int Height) BallAt(int tick)
        {
            if (Fielder == null || tick < FieldTick) { return (Ball.GroundAt(tick), Ball.HeightAt(tick)); }
            var release = FieldTick + ThrowReleaseTicks;
            if (ThrowBase < 0 || tick <= release) { return (FieldPoint, 1200); }
            var target = FieldLayout.Base(ThrowBase);
            var span = Math.Max(1, ThrowArrive - release);
            var done = Math.Min(span, tick - release);
            return (new Vec2i(FieldPoint.X + (int)((target.X - (long)FieldPoint.X) * done / span), FieldPoint.Y + (int)((target.Y - (long)FieldPoint.Y) * done / span)), 1500);
        }

        /// <summary>野手の位置（球を扱う野手は捕る点へ走り、ほかは守備位置）。</summary>
        public Vec2i FielderAt(Fielder fielder, int tick, int reactTicks, int speed)
        {
            var home = FieldLayout.FielderHome(fielder);
            if (Fielder != fielder) { return home; }
            var run = Math.Max(0, tick - (long)reactTicks) * speed;
            var length = FieldLayout.Distance(home, FieldPoint);
            if (run >= length || length == 0) { return FieldPoint; }
            return new Vec2i(home.X + (int)((FieldPoint.X - (long)home.X) * run / length), home.Y + (int)((FieldPoint.Y - (long)home.Y) * run / length));
        }

        internal int ThrowReleaseTicks { get; private set; }

        /// <summary>打球の結末を決める。<paramref name="batterSpeed"/> は打者の走力。</summary>
        public static PlayOutcome Resolve(BallConfig config, BattedBall ball, Bases bases, Runner batter)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            if (ball == null) { throw new ArgumentNullException(nameof(ball)); }
            if (!ball.Fair)
            {
                return new PlayOutcome(ball, PlayKind.Foul, null, null, -1, default, -1, -1, Array.Empty<RunnerMove>(), Math.Max(1, ball.Length), null) { ThrowReleaseTicks = config.ThrowReleaseTicks };
            }

            var batterPace = TicksPerBase(config, batter.Speed);
            var moves = new List<RunnerMove>();
            if (ball.HomeRun)
            {
                var advance = BaseRunning.Resolve(bases, batter, PlateResult.HomeRun);
                AddMoves(config, bases, batter, advance, -1, moves, HomeRunPace);
                var end = Math.Max(ball.Length, LastArrive(moves)) + 10;
                return new PlayOutcome(ball, PlayKind.HomeRun, PlateResult.HomeRun, null, -1, default, -1, -1, moves.ToArray(), end, advance) { ThrowReleaseTicks = config.ThrowReleaseTicks };
            }

            var (fielder, fieldTick, point, inAir) = FindFielder(config, ball);
            if (inAir)
            {
                var advance = BaseRunning.Resolve(bases, batter, PlateResult.FlyOut);
                AddMoves(config, bases, batter, advance, fieldTick, moves);
                return new PlayOutcome(ball, PlayKind.Caught, PlateResult.FlyOut, fielder, fieldTick, point, -1, -1, moves.ToArray(), fieldTick + 30, advance) { ThrowReleaseTicks = config.ThrowReleaseTicks };
            }

            var release = fieldTick + config.ThrowReleaseTicks;
            if (FieldLayout.IsInfielder(fielder) && ball.Kind == BattedKind.Grounder)
            {
                var arrive = (int)Math.Min(int.MaxValue / 2, release + FieldLayout.TicksFor(FieldLayout.Distance(point, FieldLayout.FirstBase), config.ThrowSpeed));
                var batterArrive = config.BatterStartTicks + batterPace;
                var kind = arrive < batterArrive ? PlayKind.GroundOut : PlayKind.InfieldHit;
                var result = kind == PlayKind.GroundOut ? PlateResult.GroundOut : PlateResult.InfieldHit;
                var advance = BaseRunning.Resolve(bases, batter, result);
                AddMoves(config, bases, batter, advance, kind == PlayKind.GroundOut ? arrive : -1, moves);
                var end = Math.Max(arrive, LastArrive(moves)) + 20;
                return new PlayOutcome(ball, kind, result, fielder, fieldTick, point, 1, arrive, moves.ToArray(), end, advance) { ThrowReleaseTicks = config.ThrowReleaseTicks };
            }

            // 安打：各塁への仮想の返球の時刻と比べて塁打数と各走者の行き先を決める（走者は前の走者を追い越さない速さで比べる）。
            int BallAtBase(int bag) => (int)Math.Min(int.MaxValue / 4, release + FieldLayout.TicksFor(FieldLayout.Distance(point, FieldLayout.Base(bag)), config.ThrowSpeed));
            var chains = Chains(config, bases);
            var hit = 1;
            for (var bag = 2; bag <= 3; bag++)
            {
                if ((long)config.BatterStartTicks + ((long)bag * PaceTo(config, bases, chains, 0, batter.Speed, bag)) + config.ExtraBaseMargin <= BallAtBase(bag)) { hit = bag; }
            }

            var desired = new int[4];
            for (var bag = 1; bag <= 3; bag++)
            {
                if (!bases.Occupied(bag)) { continue; }
                desired[bag] = bag;
                for (var to = bag + 1; to <= 4; to++)
                {
                    if (((long)(to - bag) * PaceTo(config, bases, chains, bag, bases[bag].Speed, to)) + config.ExtraBaseMargin <= BallAtBase(to)) { desired[bag] = to; }
                }
            }

            var hitResult = hit == 1 ? PlateResult.OneBaseHit : hit == 2 ? PlateResult.TwoBaseHit : PlateResult.ThreeBaseHit;
            var hitAdvance = BaseRunning.Resolve(bases, batter, hitResult, desired);
            AddMoves(config, bases, batter, hitAdvance, -1, moves);
            var throwBase = Math.Min(3, (hitAdvance.Finals[0] < 0 ? 1 : hitAdvance.Finals[0]) + 1);
            var throwArrive = BallAtBase(throwBase);
            var hitEnd = Math.Max(throwArrive, LastArrive(moves)) + 20;
            return new PlayOutcome(ball, PlayKind.Hit, hitResult, fielder, fieldTick, point, throwBase, throwArrive, moves.ToArray(), hitEnd, hitAdvance) { ThrowReleaseTicks = config.ThrowReleaseTicks };
        }

        /// <summary>1 塁ぶん走る Tick（切り上げ）。</summary>
        public static int TicksPerBase(BallConfig config, int speed)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            return (int)FieldLayout.TicksFor(FieldLayout.BaseDistance, config.RunSpeed(speed));
        }

        /// <summary>野手が点に着く Tick（反応 ＋ 走る、切り上げ）。</summary>
        public static long Reach(BallConfig config, Fielder fielder, Vec2i point)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            return config.FielderReactTicks + FieldLayout.TicksFor(FieldLayout.Distance(FieldLayout.FielderHome(fielder), point), config.FielderSpeed);
        }

        private static (Fielder Fielder, int Tick, Vec2i Point, bool InAir) FindFielder(BallConfig config, BattedBall ball)
        {
            for (var tick = 1; tick < ball.Length; tick++)
            {
                var air = ball.Airborne(tick);
                if (air && ball.HeightAt(tick) > config.CatchHeight) { continue; }
                var point = ball.GroundAt(tick);
                var best = Nearest(config, point);
                if (best.Reach <= tick) { return (best.Fielder, tick, point, air); }
            }

            var stop = ball.GroundAt(ball.Length - 1);
            var last = Nearest(config, stop);
            return (last.Fielder, (int)Math.Max(ball.Length - 1, Math.Min(int.MaxValue / 4, last.Reach)), stop, false);
        }

        private static (Fielder Fielder, long Reach) Nearest(BallConfig config, Vec2i point)
        {
            var best = Game.Core.Fielder.First;
            var bestReach = long.MaxValue;
            for (var f = 0; f < FieldLayout.Fielders; f++)
            {
                var reach = Reach(config, (Fielder)f, point);
                if (reach < bestReach)
                {
                    bestReach = reach;
                    best = (Fielder)f;
                }
            }

            return (best, bestReach);
        }

        /// <summary>
        /// 塁 1〜3 の走者の「列の速さ」：自分とその前の全ての走者の 1 塁あたりの Tick の最大（遅い方）。
        /// 前の走者が出発した塁を越えて走る走者は、その前の走者の列の速さより速く走らない（<see cref="PaceTo"/>）。
        /// </summary>
        private static int[] Chains(BallConfig config, Bases bases)
        {
            var chains = new int[4];
            var slowest = 0;
            for (var bag = 3; bag >= 1; bag--)
            {
                if (!bases.Occupied(bag)) { continue; }
                slowest = Math.Max(slowest, TicksPerBase(config, bases[bag].Speed));
                chains[bag] = slowest;
            }

            return chains;
        }

        /// <summary>
        /// 塁 <paramref name="from"/>（0 は打者）から <paramref name="to"/> まで走る 1 塁あたりの Tick。自分の走力の速さを、
        /// 越えて走る塁（<paramref name="to"/> より手前）から出発した前の走者の列の速さで遅くする。
        /// <para>
        /// これで後ろの走者は途中でも前の走者を追い越さない：後ろの走者 j が前の走者 i の出発した塁を越えるなら、j の速さは i の列の速さ以下で、
        /// i の実際の速さもその列の速さ以下（列の速さは自分の前の全員の最大）。j は i より 1 塁以上手前から、i と同時か後に出発するので、
        /// i が止まるまで 1 塁以上後ろにいて、止まった後も i の塁の手前までしか行かない（<see cref="BaseRunning.Resolve"/> の上限）。両方が生還するなら j が後に着く。
        /// j が i の出発した塁を越えないなら、j は i の出発した塁より手前に止まる。
        /// </para>
        /// </summary>
        private static int PaceTo(BallConfig config, Bases bases, int[] chains, int from, int speed, int to)
        {
            var pace = TicksPerBase(config, speed);
            for (var bag = from + 1; bag <= 3 && bag < to; bag++)
            {
                if (bases.Occupied(bag)) { pace = Math.Max(pace, chains[bag]); }
            }

            return pace;
        }

        private static void AddMoves(BallConfig config, Bases bases, Runner batter, Advance advance, int batterOutTick, List<RunnerMove> moves, int pace = 0)
        {
            var chains = Chains(config, bases);
            int Pace(int from, int speed, int to) => pace > 0 ? pace : PaceTo(config, bases, chains, from, speed, to);
            for (var bag = 3; bag >= 1; bag--)
            {
                if (!bases.Occupied(bag)) { continue; }
                moves.Add(new RunnerMove(bases[bag], bag, advance.Finals[bag], 0, Pace(bag, bases[bag].Speed, advance.Finals[bag]), -1));
            }

            var to = advance.Finals[0] < 0 ? 1 : advance.Finals[0];
            var batterPace = Pace(0, batter.Speed, to);

            // アウトになる打者は、アウトの Tick より前に一塁へ着かない速さで描く（フライを捕る前に、一塁に止まっている走者と重ならない）。
            if (batterOutTick >= 0) { batterPace = Math.Max(batterPace, batterOutTick - config.BatterStartTicks + 1); }
            moves.Add(new RunnerMove(batter, 0, to, config.BatterStartTicks, batterPace, batterOutTick));
        }

        private static int LastArrive(List<RunnerMove> moves)
        {
            var last = 0;
            foreach (var m in moves)
            {
                var arrive = m.OutTick >= 0 ? m.OutTick : m.Arrive;
                if (arrive > last) { last = arrive; }
            }

            return last;
        }
    }
}
