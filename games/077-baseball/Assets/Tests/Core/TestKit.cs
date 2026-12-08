using System;
using System.Collections.Generic;
using IntGeometry;

namespace Game.Core.Tests
{
    /// <summary>テストの道具：製品の設定とチーム、走者の駒、乱数で操作する通しの試合。</summary>
    internal static class TestKit
    {
        public static BallGame Game(int seed, BallConfig? config = null) => BallGame.Standard(config ?? new BallConfig(), seed);

        public static Runner R(int id, int speed = 5) => new(id, speed, 0);

        /// <summary>塁の占有のビット（一塁 1・二塁 2・三塁 4）から、走者 Id 11・12・13 を置いた塁。</summary>
        public static Bases Bases(int mask)
        {
            var bases = Core.Bases.Empty;
            for (var b = 1; b <= 3; b++)
            {
                if ((mask & (1 << (b - 1))) != 0 && !bases.TryPlace(b, R(10 + b), out bases)) { throw new InvalidOperationException("置けません"); }
            }

            return bases;
        }

        public static int Count(IReadOnlyList<GameEvent> events, GameEventKind kind)
        {
            var count = 0;
            foreach (var e in events)
            {
                if (e.Kind == kind) { count++; }
            }

            return count;
        }

        /// <summary>
        /// 乱数で両チームを操作して試合を進める。投手は乱数の球種・コースで、ゲージを乱数の Tick で止める。
        /// 打者は 6 割の球で、通過点の近く（±<paramref name="aimNoise"/> mm）にカーソルを向け、通過の前後（±<paramref name="timingSpread"/> Tick）の乱数の Tick でスイングする。
        /// 毎 Tick <paramref name="check"/> を呼ぶ（null なら呼ばない）。
        /// </summary>
        public static void PlayOut(BallGame game, int seed, Action<BallGame>? check = null, int maxTicks = 400_000, int aimNoise = 150, int timingSpread = 5)
        {
            var random = new RandomSeries(seed);
            var planned = -1;
            var planFor = -1;
            for (var tick = 0; tick < maxTicks && !game.IsFinished; tick++)
            {
                switch (game.Phase)
                {
                    case BallPhase.PitchSelect:
                        game.StartPitch((PitchKind)random.Next(3), new Course(random.Range(-2, 2), random.Range(-2, 2)));
                        break;
                    case BallPhase.Windup:
                        if (random.Chance(6)) { game.Release(); }
                        break;
                    case BallPhase.InFlight:
                        if (planFor != game.PitchNumber)
                        {
                            planFor = game.PitchNumber;
                            var flight = game.Flight!.Value;
                            planned = random.Chance(60) ? flight.Ticks - game.Config.SwingDelay + random.Range(-timingSpread, timingSpread) : -1;
                            var target = flight.Arrival + new Vec2i(random.Range(-aimNoise, aimNoise), random.Range(-aimNoise, aimNoise));
                            game.Aim(new Vec2i(IntMath.Clamp(target.X, FieldLayout.CursorMinX, FieldLayout.CursorMaxX), IntMath.Clamp(target.Y, FieldLayout.CursorMinY, FieldLayout.CursorMaxY)));
                        }

                        if (game.PhaseTick == planned) { game.Swing(); }
                        break;
                }

                game.Step();
                check?.Invoke(game);
            }

            if (!game.IsFinished) { throw new InvalidOperationException($"試合が {maxTicks} Tick で終わりません（シード {seed}）。"); }
        }
    }
}
