using System;
using Game.Core;
using IntGeometry;

namespace Game.App
{
    /// <summary>CPU の投手の 1 球の計画：球種・コース・リリースの Tick。</summary>
    public readonly struct PitchPlan
    {
        public PitchPlan(PitchKind kind, Course course, int releaseTick)
        {
            Kind = kind;
            Course = course;
            ReleaseTick = releaseTick;
        }

        public PitchKind Kind { get; }

        public Course Course { get; }

        /// <summary>ワインドアップの何 Tick 目に離すか（ゲージの頂点 ＋ ずれ）。</summary>
        public int ReleaseTick { get; }
    }

    /// <summary>CPU の打者の 1 球の計画：振るか・狙う点・カーソルを動かし始める Tick・スイングの Tick。</summary>
    public readonly struct SwingPlan
    {
        public SwingPlan(bool swing, Vec2i aim, int reactTick, int swingTick)
        {
            Swing = swing;
            Aim = aim;
            ReactTick = reactTick;
            SwingTick = swingTick;
        }

        public bool Swing { get; }

        public Vec2i Aim { get; }

        public int ReactTick { get; }

        public int SwingTick { get; }
    }

    /// <summary>
    /// CPU の判断（App に置き、Flow・操縦役・テストで共有する）。乱数は試合のシードから（シード, 球数, 用途）で派生し、
    /// 判断の回数が変わっても規則の乱数（ぶれ・打球）とは混ざらない（015）。
    /// 打者は球の通過点を読むが、狙いと時機に人に近いずれを持たせる（038）。
    /// </summary>
    public static class Cpu
    {
        public const int PurposePitch = 10;
        public const int PurposeBat = 11;

        /// <summary>球種・コース・リリースの Tick を決める（投球を選ぶ状態で呼ぶ。球数は次の 1 球の番号）。</summary>
        public static PitchPlan Pitch(BallGame game, FlowConfig flow)
        {
            if (game == null) { throw new ArgumentNullException(nameof(game)); }
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            var random = RandomSeries.Derive(game.Seed, game.PitchNumber + 1, PurposePitch);
            var kind = (PitchKind)random.Next(3);
            Course course;
            if (random.Chance(flow.CpuStrikePercent)) { course = new Course(random.Range(-1, 1), random.Range(-1, 1)); }
            else
            {
                // 外し：ゾーンのすぐ外の 1 列（角は除く）。
                var side = random.Next(4);
                var along = random.Range(-1, 1);
                course = side switch
                {
                    0 => new Course(-2, along),
                    1 => new Course(2, along),
                    2 => new Course(along, -2),
                    _ => new Course(along, 2),
                };
            }

            var control = game.Team(game.FieldingTeam).Control;
            var maxError = flow.CpuReleaseError * (BatterData.MaxAbility + 1 - control) / BatterData.MaxAbility;
            var rise = game.Config.GaugeRiseTicks;
            var tick = Math.Max(1, rise + random.Range(-maxError, maxError));
            return new PitchPlan(kind, course, tick);
        }

        /// <summary>飛んでいる球への計画（飛行中に呼ぶ）。</summary>
        public static SwingPlan Bat(BallGame game, FlowConfig flow)
        {
            if (game == null) { throw new ArgumentNullException(nameof(game)); }
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            var flight = game.Flight ?? throw new InvalidOperationException("飛んでいる球がありません。");
            var config = game.Config;
            var random = RandomSeries.Derive(game.Seed, game.PitchNumber, PurposeBat);
            var percent = flight.IsStrike ? flow.CpuSwingPercent : flow.CpuChasePercent;
            if (game.Strikes == BallGame.Strikes3 - 1) { percent = Math.Min(100, percent + 15); }
            var swing = random.Chance(percent);
            var arrival = flight.Arrival;
            var aim = new Vec2i(
                IntMath.Clamp(arrival.X + random.Range(-flow.CpuAimError, flow.CpuAimError), FieldLayout.CursorMinX, FieldLayout.CursorMaxX),
                IntMath.Clamp(arrival.Y + random.Range(-flow.CpuAimError, flow.CpuAimError), FieldLayout.CursorMinY, FieldLayout.CursorMaxY));
            var swingTick = flight.Ticks - config.SwingDelay + random.Range(-flow.CpuTimingError, flow.CpuTimingError);
            return new SwingPlan(swing, aim, flow.CpuReactTicks, Math.Max(1, swingTick));
        }
    }
}
