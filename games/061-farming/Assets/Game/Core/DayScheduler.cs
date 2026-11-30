using System;
using System.Collections.Generic;

namespace Game.Core
{
    /// <summary>
    /// 夜の処理（日単位スケジューラ）。段の並びを順に当てる。
    /// 引数の日が今日と違えば何もしない（同じ夜を 2 度当てない）。各マスの成長は「最後に育った夜」の印でも守る。
    /// </summary>
    public static class DayScheduler
    {
        /// <summary>夜の段。名前は画面の報告とテストに使う。</summary>
        public sealed class Stage
        {
            internal Stage(string name, Action<FarmState, int> run)
            {
                Name = name;
                Run = run;
            }

            public string Name { get; }

            internal Action<FarmState, int> Run { get; }
        }

        private static readonly Stage[] _stages =
        {
            new("出荷の精算", Settle),
            new("成長", Grow),
            new("水が乾く", Dry),
            new("日を進める", Advance),
            new("朝", Morning),
        };

        public static IReadOnlyList<Stage> Stages { get; } = Array.AsReadOnly(_stages);

        /// <summary>
        /// その日の夜を処理する。今日でない日・終わった試合は拒否して状態を変えない。
        /// 出来事は <see cref="FarmState.Events"/> に足す（呼び出し側の Step・テストが消す）。
        /// </summary>
        public static Outcome EndDay(FarmState state, int day)
        {
            if (state == null) { throw new ArgumentNullException(nameof(state)); }
            if (state.Finished) { return Outcome.No(Reject.Finished); }
            if (day != state.Day) { return Outcome.No(Reject.WrongDay); }
            foreach (var s in _stages) { s.Run(state, day); }
            return Outcome.Ok(EventKind.Slept);
        }

        private static void Settle(FarmState s, int day)
        {
            long sales = 0;
            var bin = s.BinArray;
            for (int c = 0; c < bin.Length; c++)
            {
                sales += (long)bin[c] * s.Rules.Crop(c).SellPrice;
                bin[c] = 0;
            }

            s.Money = Math.Min(FarmConfig.MaxMoney, s.Money + sales);
            s.SalesArray[day - 1] += sales;
            s.AddEvent(new FarmEvent(EventKind.Sold, amount: sales));
        }

        private static void Grow(FarmState s, int day)
        {
            for (int i = 0; i < s.PlotCount; i++)
            {
                var p = s.GetPlot(i);
                if (!p.HasCrop || !p.Watered || p.LastGrownDay >= day) { continue; }
                var crop = s.Rules.Crop(p.Crop);
                Plot next;
                if (p.Growth < crop.GrowDays) { next = p.With(growth: p.Growth + 1, lastGrownDay: day); }
                else if (p.Regrow > 0) { next = p.With(regrow: p.Regrow - 1, lastGrownDay: day); }
                else { continue; } // 実ったまま（収穫を待つ）は育たない

                s.SetPlot(i, next);
                int x = i % FarmMap.Width, y = i / FarmMap.Width;
                s.AddEvent(new FarmEvent(EventKind.Grew, x, y, p.Crop));
                if (next.IsMature(s.Rules)) { s.AddEvent(new FarmEvent(EventKind.Matured, x, y, p.Crop)); }
            }
        }

        private static void Dry(FarmState s, int day)
        {
            for (int i = 0; i < s.PlotCount; i++)
            {
                var p = s.GetPlot(i);
                if (p.Watered) { s.SetPlot(i, p.With(watered: false)); }
            }
        }

        private static void Advance(FarmState s, int day)
        {
            if (day >= s.Rules.Days)
            {
                s.Finished = true;
                s.AddEvent(new FarmEvent(EventKind.Finished, amount: s.Money));
                return;
            }

            s.Day = day + 1;
        }

        private static void Morning(FarmState s, int day)
        {
            if (s.Finished) { return; }
            s.Energy = s.Rules.MaxEnergy;
            s.Farmer.PlaceAt(Wake.X, Wake.Y, Dir.Down);
            if (!Weather.IsRain(s.Seed, s.Day, s.Rules)) { return; }
            for (int i = 0; i < s.PlotCount; i++)
            {
                var p = s.GetPlot(i);
                if (p.Tilled) { s.SetPlot(i, p.With(watered: true)); }
            }

            s.AddEvent(new FarmEvent(EventKind.Rain, amount: s.Day));
        }

        /// <summary>朝に人物が立つマス（寝床の前）。</summary>
        public static class Wake
        {
            public static readonly int X = FindBed().x;
            public static readonly int Y = FindBed().y + 1;

            private static (int x, int y) FindBed()
            {
                for (int y = 0; y < FarmMap.Height; y++)
                {
                    for (int x = 0; x < FarmMap.Width; x++)
                    {
                        if (FarmMap.At(x, y) == Ground.Bed) { return (x, y); }
                    }
                }

                throw new InvalidOperationException("地図に寝床がありません");
            }
        }
    }
}
