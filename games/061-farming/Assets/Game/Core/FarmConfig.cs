using System;
using System.Collections.Generic;
using TileMotion;

namespace Game.Core
{
    /// <summary>作物 1 種の調整値。Unity の設定アセットから写す。</summary>
    [Serializable]
    public sealed class CropConfig
    {
        public string Name = "";
        public int SeedPrice;

        /// <summary>まいた日から数えて、水が入った夜がこの回数になると実る。</summary>
        public int GrowDays;

        /// <summary>収穫の後、水が入った夜がこの回数でまた実る（0 なら 1 回だけ収穫して消える）。</summary>
        public int RegrowDays;

        public int SellPrice;

        public CropConfig Copy() => (CropConfig)MemberwiseClone();
    }

    /// <summary>
    /// 農場の規則の調整値（全て整数）。範囲は <see cref="Validate"/> で検証し、
    /// 試合は検証を通った写し（<see cref="FarmRules"/>）だけを使う。
    /// </summary>
    public sealed class FarmConfig
    {
        public const int CropCount = 5;
        public const int MaxDays = 14;
        public const int MaxStack = 999;
        public const long MaxMoney = 999_999_999L;

        public CropConfig[] Crops =
        {
            new() { Name = "ハツカダイコン", SeedPrice = 10, GrowDays = 2, RegrowDays = 0, SellPrice = 22 },
            new() { Name = "カブ", SeedPrice = 20, GrowDays = 3, RegrowDays = 0, SellPrice = 50 },
            new() { Name = "ジャガイモ", SeedPrice = 40, GrowDays = 4, RegrowDays = 0, SellPrice = 110 },
            new() { Name = "トマト", SeedPrice = 60, GrowDays = 3, RegrowDays = 1, SellPrice = 35 },
            new() { Name = "メロン", SeedPrice = 100, GrowDays = 5, RegrowDays = 0, SellPrice = 330 },
        };

        /// <summary>遊ぶ日数。最後の日の夜の精算の後に結果を出す。</summary>
        public int Days = 7;

        public int StartMoney = 200;
        public int GoalMoney = 800;

        /// <summary>1 日の始めの体力。</summary>
        public int MaxEnergy = 100;

        public int TillCost = 2;
        public int WaterCost = 1;
        public int PlantCost = 1;

        /// <summary>2 日目以降の朝に雨になる確率（%）。雨の日は耕した全てのマスに水が入る。</summary>
        public int RainPercent = 25;

        /// <summary>1 マス歩く Tick 数。</summary>
        public int StepTicks = 8;

        /// <summary>
        /// 向いていない方向を押したとき、この Tick 数押し続けたら歩き始める（それより短ければ向くだけ）。
        /// 1 だと押した最初の Tick に歩き始め、短く押して向くだけの操作ができないので 2 以上。
        /// </summary>
        public int TurnTicks = 10;

        public FarmConfig Copy()
        {
            var c = (FarmConfig)MemberwiseClone();
            c.Crops = Crops == null ? Array.Empty<CropConfig>() : Array.ConvertAll(Crops, x => x?.Copy()!);
            return c;
        }

        /// <summary>範囲の外の値と、値の組み合わせの誤りを全て挙げる（空なら有効）。</summary>
        public IReadOnlyList<string> Validate()
        {
            var e = new List<string>();
            void Range(string name, long value, long min, long max)
            {
                if (value < min || value > max) { e.Add($"{name} は {min}〜{max}（{value}）"); }
            }

            Range(nameof(Days), Days, 1, MaxDays);
            Range(nameof(StartMoney), StartMoney, 0, MaxMoney);
            Range(nameof(GoalMoney), GoalMoney, 1, MaxMoney);
            if (GoalMoney <= StartMoney) { e.Add($"{nameof(GoalMoney)}（{GoalMoney}）は {nameof(StartMoney)}（{StartMoney}）より大きくする"); }
            Range(nameof(MaxEnergy), MaxEnergy, 1, 9999);
            Range(nameof(TillCost), TillCost, 0, 9999);
            Range(nameof(WaterCost), WaterCost, 0, 9999);
            Range(nameof(PlantCost), PlantCost, 0, 9999);
            Range(nameof(RainPercent), RainPercent, 0, 100);
            Range(nameof(StepTicks), StepTicks, 1, 120);
            Range(nameof(TurnTicks), TurnTicks, 2, 120);

            if (Crops == null || Crops.Length != CropCount)
            {
                e.Add($"作物は {CropCount} 種（{Crops?.Length ?? 0}）");
                return e;
            }

            var names = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < Crops.Length; i++)
            {
                var c = Crops[i];
                var p = $"作物 {i + 1}";
                if (c == null)
                {
                    e.Add($"{p} がありません");
                    continue;
                }

                if (string.IsNullOrWhiteSpace(c.Name)) { e.Add($"{p} の名前が空です"); }
                else if (!names.Add(c.Name)) { e.Add($"{p} の名前 {c.Name} が重複しています"); }

                Range($"{p} の種の値段", c.SeedPrice, 1, 99_999);
                Range($"{p} の売値", c.SellPrice, 1, 99_999);

                // 1 日目にまいて最後の日の夜までに実る（最後の日に収穫して出荷できる）
                Range($"{p} の実るまでの日数", c.GrowDays, 1, Math.Max(1, Days - 1));
                Range($"{p} の再収穫の日数", c.RegrowDays, 0, Math.Max(0, Days - 1));
            }

            // 1 夜の精算の上限：全ての種類を上限まで出荷しても MaxMoney を超えない（long で計算）
            long night = 0;
            foreach (var c in Crops)
            {
                if (c != null) { night += (long)Math.Max(0, c.SellPrice) * MaxStack; }
            }

            if (night > MaxMoney) { e.Add($"1 夜の精算の上限（{night}）が所持金の上限（{MaxMoney}）を超えます"); }
            return e;
        }
    }

    /// <summary>検証済みの作物（変更できない）。</summary>
    public sealed class CropRule
    {
        internal CropRule(int id, CropConfig c)
        {
            Id = id;
            Name = c.Name;
            SeedPrice = c.SeedPrice;
            GrowDays = c.GrowDays;
            RegrowDays = c.RegrowDays;
            SellPrice = c.SellPrice;
        }

        public int Id { get; }
        public string Name { get; }
        public int SeedPrice { get; }
        public int GrowDays { get; }
        public int RegrowDays { get; }
        public int SellPrice { get; }
        public bool Regrows => RegrowDays > 0;
    }

    /// <summary>
    /// 検証済みの規則の写し（変更できない）。<see cref="FarmState"/> は作るときにこれを持ち、複製とも共有する。
    /// 作った後に設定を書き換えても試合には効かない。
    /// </summary>
    public sealed class FarmRules
    {
        private readonly CropRule[] _crops;

        private FarmRules(FarmConfig c)
        {
            _crops = new CropRule[c.Crops.Length];
            for (int i = 0; i < _crops.Length; i++) { _crops[i] = new CropRule(i, c.Crops[i]); }
            Crops = Array.AsReadOnly(_crops);
            Days = c.Days;
            StartMoney = c.StartMoney;
            GoalMoney = c.GoalMoney;
            MaxEnergy = c.MaxEnergy;
            TillCost = c.TillCost;
            WaterCost = c.WaterCost;
            PlantCost = c.PlantCost;
            RainPercent = c.RainPercent;
            StepTicks = c.StepTicks;
            TurnTicks = c.TurnTicks;
            Fingerprint = ComputeFingerprint();
        }

        public static FarmRules Default { get; } = Create(new FarmConfig());

        public IReadOnlyList<CropRule> Crops { get; }
        public int Days { get; }
        public int StartMoney { get; }
        public int GoalMoney { get; }
        public int MaxEnergy { get; }
        public int TillCost { get; }
        public int WaterCost { get; }
        public int PlantCost { get; }
        public int RainPercent { get; }
        public int StepTicks { get; }
        public int TurnTicks { get; }

        /// <summary>規則の全ての値と地図から決まる指紋。セーブとハッシュに混ぜる。</summary>
        public uint Fingerprint { get; }

        /// <summary>検証を通らなければ例外（理由を全て含める）。</summary>
        public static FarmRules Create(FarmConfig config)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            var c = config.Copy();
            var errors = c.Validate();
            if (errors.Count > 0) { throw new ArgumentException("農場の設定が不正です：" + string.Join("／", errors), nameof(config)); }
            return new FarmRules(c);
        }

        public CropRule Crop(int id) => _crops[id];

        public FarmConfig ToConfig()
        {
            var c = new FarmConfig
            {
                Crops = Array.ConvertAll(_crops, x => new CropConfig
                {
                    Name = x.Name,
                    SeedPrice = x.SeedPrice,
                    GrowDays = x.GrowDays,
                    RegrowDays = x.RegrowDays,
                    SellPrice = x.SellPrice,
                }),
                Days = Days,
                StartMoney = StartMoney,
                GoalMoney = GoalMoney,
                MaxEnergy = MaxEnergy,
                TillCost = TillCost,
                WaterCost = WaterCost,
                PlantCost = PlantCost,
                RainPercent = RainPercent,
                StepTicks = StepTicks,
                TurnTicks = TurnTicks,
            };
            return c;
        }

        private uint ComputeFingerprint()
        {
            var h = StateHash.Start();
            h.Mix(0x4641524D); // "FARM"
            foreach (var c in _crops)
            {
                h.Mix(c.Name.Length);
                foreach (var ch in c.Name) { h.Mix(ch); }
                h.Mix(c.SeedPrice);
                h.Mix(c.GrowDays);
                h.Mix(c.RegrowDays);
                h.Mix(c.SellPrice);
            }

            h.Mix(Days);
            h.Mix(StartMoney);
            h.Mix(GoalMoney);
            h.Mix(MaxEnergy);
            h.Mix(TillCost);
            h.Mix(WaterCost);
            h.Mix(PlantCost);
            h.Mix(RainPercent);
            h.Mix(StepTicks);
            h.Mix(TurnTicks);
            h.Mix(FarmMap.Fingerprint);
            return h.Value;
        }
    }
}
