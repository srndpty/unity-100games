using System;
using System.Collections.Generic;

namespace Game.Core
{
    /// <summary>客のタイプ。表示名は Unity 側が持つ。</summary>
    public enum CustomerKind
    {
        Student,
        Worker,
        Couple,
        Family,
        Elder,
    }

    /// <summary>客のタイプ 1 つの調整値。時間は Tick。</summary>
    [Serializable]
    public sealed class CustomerTypeConfig
    {
        public int MinSize = 1;
        public int MaxSize = 2;

        /// <summary>来店のタイプを引く重み。</summary>
        public int Weight = 20;

        /// <summary>待ち状態に入ってから満足度が下がり始めるまでの猶予。</summary>
        public int GraceTicks = 10 * DinerConfig.TickRate;

        /// <summary>猶予を過ぎた後、満足度が 1 下がる間隔。</summary>
        public int DrainIntervalTicks = 8;

        /// <summary>着席してから注文を決めるまで。</summary>
        public int BrowseTicks = 4 * DinerConfig.TickRate;

        /// <summary>料理が届いてから食べ終わるまで。</summary>
        public int EatTicks = 8 * DinerConfig.TickRate;

        /// <summary>料理人が作るのにかかる Tick。</summary>
        public int CookTicks = 6 * DinerConfig.TickRate;

        /// <summary>1 人あたりの代金。</summary>
        public int Price = 10;

        /// <summary>満足度 100 のときのチップ（代金に対する %）。</summary>
        public int TipPercent = 10;

        public CustomerTypeConfig Copy() => (CustomerTypeConfig)MemberwiseClone();
    }

    /// <summary>
    /// 1 日の営業の調整値。全て整数で、時間は Tick（60 Tick = 1 秒）、距離は <see cref="DinerLayout.Cell"/> を 1 マスとする単位。
    /// 範囲は <see cref="Validate"/> で検証し、試合は作ったときの写しだけを使う。
    /// </summary>
    public sealed class DinerConfig
    {
        public const int TickRate = 60;
        public const int MaxSatisfaction = 100;
        public const int TypeCount = 5;
        public const long MaxSales = 99_999_999L;

        /// <summary>営業時間。この間だけ客が来る。</summary>
        public int OpenTicks = 240 * TickRate;

        /// <summary>閉店後に残った客を待つ上限。過ぎたら残りの客は払わずに帰り、1 日が終わる。</summary>
        public int OvertimeTicks = 120 * TickRate;

        /// <summary>給仕の歩く速さ（1 Tick の単位）。</summary>
        public int WaiterSpeed = 24;

        /// <summary>給仕が着いてから次へ動けるまでの手間。</summary>
        public int ActionTicks = 15;

        /// <summary>行列に並べる組の数。</summary>
        public int QueueCapacity = 5;

        /// <summary>給仕の予約の列の上限（実行中の作業を含む）。</summary>
        public int TaskCapacity = 6;

        /// <summary>料理口に置ける皿の数。</summary>
        public int PassCapacity = 4;

        /// <summary>営業の始めと終わりの来店の間隔。</summary>
        public int BaseIntervalTicks = 16 * TickRate;

        /// <summary>昼の山（営業の真ん中）の来店の間隔。始めと終わりの間は直線で変わる。</summary>
        public int PeakIntervalTicks = 7 * TickRate;

        /// <summary>間隔のぶれ（±）。</summary>
        public int JitterTicks = 2 * TickRate;

        /// <summary>タイプごとの値。<see cref="CustomerKind"/> の順。</summary>
        public CustomerTypeConfig[] Types = DefaultTypes();

        /// <summary>この売上以上で成功。</summary>
        public int TargetSales = 350;

        /// <summary>星 2・星 3 の売上（星 1 は <see cref="TargetSales"/>）。</summary>
        public int TwoStarSales = 450;
        public int ThreeStarSales = 520;

        public static CustomerTypeConfig[] DefaultTypes() => new[]
        {
            // 学生：少人数・安い・チップ少なめ
            new CustomerTypeConfig { MinSize = 1, MaxSize = 2, Weight = 25, GraceTicks = 12 * TickRate, DrainIntervalTicks = 16, BrowseTicks = 4 * TickRate, EatTicks = 8 * TickRate, CookTicks = 6 * TickRate, Price = 8, TipPercent = 5 },
            // 会社員：1 人・せっかち・チップ多め
            new CustomerTypeConfig { MinSize = 1, MaxSize = 1, Weight = 20, GraceTicks = 8 * TickRate, DrainIntervalTicks = 10, BrowseTicks = 3 * TickRate, EatTicks = 6 * TickRate, CookTicks = 5 * TickRate, Price = 12, TipPercent = 20 },
            // カップル：2 人
            new CustomerTypeConfig { MinSize = 2, MaxSize = 2, Weight = 25, GraceTicks = 12 * TickRate, DrainIntervalTicks = 16, BrowseTicks = 6 * TickRate, EatTicks = 10 * TickRate, CookTicks = 8 * TickRate, Price = 12, TipPercent = 10 },
            // 家族：大人数・気長・長居
            new CustomerTypeConfig { MinSize = 3, MaxSize = 4, Weight = 15, GraceTicks = 16 * TickRate, DrainIntervalTicks = 24, BrowseTicks = 8 * TickRate, EatTicks = 14 * TickRate, CookTicks = 10 * TickRate, Price = 12, TipPercent = 10 },
            // お年寄り：気長・ゆっくり
            new CustomerTypeConfig { MinSize = 1, MaxSize = 2, Weight = 15, GraceTicks = 16 * TickRate, DrainIntervalTicks = 24, BrowseTicks = 8 * TickRate, EatTicks = 14 * TickRate, CookTicks = 7 * TickRate, Price = 10, TipPercent = 15 },
        };

        public DinerConfig Copy()
        {
            var c = (DinerConfig)MemberwiseClone();
            c.Types = Types == null ? null! : Array.ConvertAll(Types, t => t?.Copy()!);
            return c;
        }

        public CustomerTypeConfig Type(CustomerKind kind) => Types[(int)kind];

        /// <summary>規則の全ての値の指紋（検証を通った設定に使う）。</summary>
        public uint Fingerprint()
        {
            var h = TileMotion.StateHash.Start();
            h.Mix(OpenTicks);
            h.Mix(OvertimeTicks);
            h.Mix(WaiterSpeed);
            h.Mix(ActionTicks);
            h.Mix(QueueCapacity);
            h.Mix(TaskCapacity);
            h.Mix(PassCapacity);
            h.Mix(BaseIntervalTicks);
            h.Mix(PeakIntervalTicks);
            h.Mix(JitterTicks);
            foreach (var t in Types)
            {
                h.Mix(t.MinSize);
                h.Mix(t.MaxSize);
                h.Mix(t.Weight);
                h.Mix(t.GraceTicks);
                h.Mix(t.DrainIntervalTicks);
                h.Mix(t.BrowseTicks);
                h.Mix(t.EatTicks);
                h.Mix(t.CookTicks);
                h.Mix(t.Price);
                h.Mix(t.TipPercent);
            }

            h.Mix(TargetSales);
            h.Mix(TwoStarSales);
            h.Mix(ThreeStarSales);
            return h.Value;
        }

        /// <summary>範囲の外の値と、値の組み合わせの誤りを全て挙げる（空なら有効）。店の配置と合わせて検証する。</summary>
        public IReadOnlyList<string> Validate(DinerLayout layout)
        {
            var e = new List<string>();
            void Range(string name, long value, long min, long max)
            {
                if (value < min || value > max) { e.Add($"{name} は {min}〜{max}（{value}）"); }
            }

            Range(nameof(OpenTicks), OpenTicks, TickRate, 30 * 60 * TickRate);
            Range(nameof(OvertimeTicks), OvertimeTicks, 0, 30 * 60 * TickRate);
            Range(nameof(WaiterSpeed), WaiterSpeed, 1, DinerLayout.Cell);
            Range(nameof(ActionTicks), ActionTicks, 0, 10 * TickRate);
            Range(nameof(QueueCapacity), QueueCapacity, 1, layout.QueueSlots.Count);
            Range(nameof(TaskCapacity), TaskCapacity, 1, 12);
            Range(nameof(PassCapacity), PassCapacity, 1, layout.PassSlots.Count);
            Range(nameof(BaseIntervalTicks), BaseIntervalTicks, 1, 10 * 60 * TickRate);
            Range(nameof(PeakIntervalTicks), PeakIntervalTicks, 1, 10 * 60 * TickRate);
            if (PeakIntervalTicks > BaseIntervalTicks) { e.Add($"{nameof(PeakIntervalTicks)}（{PeakIntervalTicks}）は {nameof(BaseIntervalTicks)}（{BaseIntervalTicks}）以下にする"); }
            Range(nameof(JitterTicks), JitterTicks, 0, 10 * 60 * TickRate);
            if (JitterTicks >= PeakIntervalTicks) { e.Add($"{nameof(JitterTicks)}（{JitterTicks}）は {nameof(PeakIntervalTicks)}（{PeakIntervalTicks}）より小さくする（間隔が 1 Tick 以上になる）"); }

            if (Types == null || Types.Length != TypeCount)
            {
                e.Add($"{nameof(Types)} は {TypeCount} 種");
            }
            else
            {
                var weights = 0L;
                for (var i = 0; i < Types.Length; i++)
                {
                    var t = Types[i];
                    var name = $"{nameof(Types)}[{(CustomerKind)i}]";
                    if (t == null) { e.Add($"{name} がありません"); continue; }
                    Range($"{name}.{nameof(t.MinSize)}", t.MinSize, 1, layout.MaxSeats);
                    Range($"{name}.{nameof(t.MaxSize)}", t.MaxSize, 1, layout.MaxSeats);
                    if (t.MinSize > t.MaxSize) { e.Add($"{name} の人数の下限（{t.MinSize}）が上限（{t.MaxSize}）を超えています"); }
                    Range($"{name}.{nameof(t.Weight)}", t.Weight, 0, 1000);
                    Range($"{name}.{nameof(t.GraceTicks)}", t.GraceTicks, 0, 10 * 60 * TickRate);
                    Range($"{name}.{nameof(t.DrainIntervalTicks)}", t.DrainIntervalTicks, 1, 10 * TickRate);
                    Range($"{name}.{nameof(t.BrowseTicks)}", t.BrowseTicks, 1, 10 * 60 * TickRate);
                    Range($"{name}.{nameof(t.EatTicks)}", t.EatTicks, 1, 10 * 60 * TickRate);
                    Range($"{name}.{nameof(t.CookTicks)}", t.CookTicks, 1, 10 * 60 * TickRate);
                    Range($"{name}.{nameof(t.Price)}", t.Price, 0, 9999);
                    Range($"{name}.{nameof(t.TipPercent)}", t.TipPercent, 0, 1000);
                    weights += t.Weight;
                }

                if (weights <= 0) { e.Add("客のタイプの重みの合計が 0 です"); }
            }

            Range(nameof(TargetSales), TargetSales, 1, MaxSales);
            Range(nameof(TwoStarSales), TwoStarSales, 1, MaxSales);
            Range(nameof(ThreeStarSales), ThreeStarSales, 1, MaxSales);
            if (TargetSales > TwoStarSales || TwoStarSales > ThreeStarSales)
            {
                e.Add($"売上の閾値は {nameof(TargetSales)} ≤ {nameof(TwoStarSales)} ≤ {nameof(ThreeStarSales)}（{TargetSales}・{TwoStarSales}・{ThreeStarSales}）");
            }

            return e;
        }
    }
}
