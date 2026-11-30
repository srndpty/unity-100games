using System;
using System.Collections.Generic;

namespace Game.Core.Tests
{
    /// <summary>テストの補助。人物を実際に歩かせて操作する（状態を直接書き換えない）。</summary>
    internal static class Lab
    {
        public const int FieldLeft = 8;
        public const int FieldTop = 2;
        public const int FieldWidth = 8;
        public const int FieldHeight = 5;

        public static FarmState New(int seed = 1, FarmConfig? config = null) => new(FarmRules.Create(config ?? new FarmConfig()), seed);

        /// <summary>雨の降らない設定（成長の数え方を水やりだけで決めたいテスト用）。</summary>
        public static FarmConfig Dry()
        {
            var c = new FarmConfig { RainPercent = 0 };
            return c;
        }

        public static IEnumerable<(int x, int y)> FieldCells()
        {
            for (int y = FieldTop; y < FieldTop + FieldHeight; y++)
            {
                for (int x = FieldLeft; x < FieldLeft + FieldWidth; x++) { yield return (x, y); }
            }
        }

        public static void Idle(FarmState s, int ticks = 1)
        {
            for (int i = 0; i < ticks; i++) { s.Step(Farmer.NoDir); }
        }

        /// <summary>止まるまで待つ。</summary>
        public static void Settle(FarmState s)
        {
            int guard = 0;
            while (s.Farmer.StepLeft > 0)
            {
                s.Step(Farmer.NoDir);
                if (++guard > 1000) { throw new InvalidOperationException("止まらない"); }
            }
        }

        /// <summary>(x, y) まで歩いて、dir を向いて止まる。</summary>
        public static void GoFace(FarmState s, int x, int y, Dir dir)
        {
            int guard = 0;
            while (true)
            {
                if (++guard > 5000) { throw new InvalidOperationException($"({x}, {y}) に着かない"); }
                var f = s.Farmer;
                if (f.StepLeft > 1)
                {
                    s.Step(f.PrevHeld);
                    continue;
                }

                if (f.StepLeft == 1)
                {
                    // この Tick で 1 歩が終わる。着いたら離し、続けるなら次の向きを押したまま（止まらずに曲がる）
                    s.Step(f.X == x && f.Y == y ? Farmer.NoDir : (int)NextDir(f.X, f.Y, x, y));
                    continue;
                }

                if (f.X == x && f.Y == y)
                {
                    if (f.PrevHeld != Farmer.NoDir) { s.Step(Farmer.NoDir); continue; }
                    if (f.Facing != dir)
                    {
                        s.Step((int)dir); // 短く押して向くだけ
                        s.Step(Farmer.NoDir);
                    }

                    return;
                }

                var next = NextDir(f.X, f.Y, x, y);
                s.Step((int)next);
            }
        }

        /// <summary>畑のマスの下に立って上を向く。</summary>
        public static void FacePlot(FarmState s, int x, int y) => GoFace(s, x, y + 1, Dir.Up);

        public static Outcome Use(FarmState s)
        {
            var o = s.Check(FarmCommand.Use);
            s.Step(Farmer.NoDir, new[] { FarmCommand.Use });
            return o;
        }

        public static void Select(FarmState s, Tool tool)
        {
            if (s.Tool != tool) { s.Step(Farmer.NoDir, new[] { FarmCommand.Select(tool) }); }
        }

        public static void ChooseSeed(FarmState s, int crop)
        {
            int guard = 0;
            while (s.SeedChoice != crop)
            {
                s.Step(Farmer.NoDir, new[] { FarmCommand.Cycle(1) });
                if (++guard > 10) { throw new InvalidOperationException("種を選べない"); }
            }
        }

        public static Outcome Do(FarmState s, int x, int y, Tool tool)
        {
            FacePlot(s, x, y);
            Select(s, tool);
            return Use(s);
        }

        public static Outcome Plant(FarmState s, int x, int y, int crop)
        {
            ChooseSeed(s, crop);
            return Do(s, x, y, Tool.Seeds);
        }

        public static Outcome Sleep(FarmState s)
        {
            GoFace(s, DayScheduler.Wake.X, DayScheduler.Wake.Y, Dir.Up);
            return Use(s);
        }

        public static Outcome OpenShop(FarmState s)
        {
            var (x, y) = Find(Ground.Shop);
            GoFace(s, x - 1, y, Dir.Right);
            return Use(s);
        }

        public static Outcome Ship(FarmState s)
        {
            var (x, y) = Find(Ground.ShipBox);
            GoFace(s, x - 1, y, Dir.Right);
            return Use(s);
        }

        public static (int x, int y) Find(Ground g)
        {
            for (int y = 0; y < FarmMap.Height; y++)
            {
                for (int x = 0; x < FarmMap.Width; x++)
                {
                    if (FarmMap.At(x, y) == g) { return (x, y); }
                }
            }

            throw new InvalidOperationException($"{g} がない");
        }

        /// <summary>耕して種をまき、水をやる。</summary>
        public static void Sow(FarmState s, int x, int y, int crop)
        {
            if (s.SeedCount(crop) == 0) { Must(s.Buy(crop, 1)); }
            Must(Do(s, x, y, Tool.Hoe));
            Must(Plant(s, x, y, crop));
            Must(Do(s, x, y, Tool.Can));
        }

        public static void Must(Outcome o)
        {
            if (!o.Accepted) { throw new InvalidOperationException($"拒否された：{o.Reason}"); }
        }

        private static Dir NextDir(int fx, int fy, int tx, int ty)
        {
            // 行き先から BFS して、今の位置から距離が減る方向を選ぶ（上・右・下・左の順）
            var dist = new int[FarmMap.Width * FarmMap.Height];
            for (int i = 0; i < dist.Length; i++) { dist[i] = -1; }
            var q = new Queue<(int x, int y)>();
            dist[FarmMap.Index(tx, ty)] = 0;
            q.Enqueue((tx, ty));
            while (q.Count > 0)
            {
                var (x, y) = q.Dequeue();
                for (int d = 0; d < 4; d++)
                {
                    int nx = x + FarmMap.Dx((Dir)d), ny = y + FarmMap.Dy((Dir)d);
                    if (!FarmMap.Walkable(nx, ny) || dist[FarmMap.Index(nx, ny)] >= 0) { continue; }
                    dist[FarmMap.Index(nx, ny)] = dist[FarmMap.Index(x, y)] + 1;
                    q.Enqueue((nx, ny));
                }
            }

            int here = dist[FarmMap.Index(fx, fy)];
            if (here < 0) { throw new InvalidOperationException("届かない"); }
            for (int d = 0; d < 4; d++)
            {
                int nx = fx + FarmMap.Dx((Dir)d), ny = fy + FarmMap.Dy((Dir)d);
                if (FarmMap.Walkable(nx, ny) && dist[FarmMap.Index(nx, ny)] == here - 1) { return (Dir)d; }
            }

            throw new InvalidOperationException("道がない");
        }
    }
}
