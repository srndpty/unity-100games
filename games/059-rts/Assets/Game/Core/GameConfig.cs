using System;
using System.Collections.Generic;
using TileMotion;

namespace Game.Core
{
    public enum UnitKind
    {
        Worker = 0,
        Infantry = 1,
        Archer = 2,
        Siege = 3,
    }

    public enum BuildingKind
    {
        Base = 0,
        Barracks = 1,
        Depot = 2,
    }

    public enum ResourceKind
    {
        Ore = 0,
        Wood = 1,
    }

    /// <summary>ユニットの種類ごとの数値（距離は 1 マス ＝ <see cref="Space.Cell"/> 単位、時間は Tick）。</summary>
    [Serializable]
    public sealed class UnitStats
    {
        public int Ore;
        public int Wood;

        /// <summary>生産にかかる Tick。</summary>
        public int TrainTicks;

        public int MaxHp;

        /// <summary>ユニットへの 1 回の攻撃と、建物への 1 回の攻撃。</summary>
        public int Damage;
        public int BuildingDamage;

        /// <summary>射程（自分の体の縁から相手の体・建物の縁までの距離）。</summary>
        public int Range;

        /// <summary>攻撃の間隔（Tick）。</summary>
        public int Cooldown;

        /// <summary>1 Tick に進む距離。</summary>
        public int Speed;

        /// <summary>体の円の半径。</summary>
        public int Radius;

        /// <summary>使う人口。</summary>
        public int Pop;

        public UnitStats Copy() => (UnitStats)MemberwiseClone();

        public Cost Cost => new(Ore, Wood);
    }

    /// <summary>建物の種類ごとの数値。</summary>
    [Serializable]
    public sealed class BuildingStats
    {
        public int Ore;
        public int Wood;

        /// <summary>建設にかかる Tick（作業員が 1 人以上いる Tick だけ進む）。</summary>
        public int BuildTicks;

        public int MaxHp;

        /// <summary>一辺のマス数（正方形）。</summary>
        public int Size;

        /// <summary>完成している間に増える人口の上限。</summary>
        public int Supply;

        public BuildingStats Copy() => (BuildingStats)MemberwiseClone();

        public Cost Cost => new(Ore, Wood);
    }

    /// <summary>
    /// 遊んで決める数値（Unity 側は設定アセットから作る）。公開フィールドは Unity のシリアライズのため。
    /// 検証して変更できない <see cref="GameRules"/> にしてから使う。
    /// </summary>
    [Serializable]
    public sealed class GameConfig
    {
        public int StartOre = 200;
        public int StartWood = 50;
        public int StartWorkers = 4;

        /// <summary>人口の上限の最大。</summary>
        public int MaxSupply = 50;

        /// <summary>陣営ごとの建物の数の上限（本拠地と基礎を含む）。</summary>
        public int MaxBuildings = 20;

        /// <summary>建物ごとの生産キューの長さ。</summary>
        public int QueueLimit = 5;

        /// <summary>作業員が 1 回に運ぶ量と、掘るのにかかる Tick。</summary>
        public int CarryAmount = 8;
        public int GatherTicks = 40;

        /// <summary>資源のマス 1 つの量。</summary>
        public int OrePerNode = 800;
        public int WoodPerNode = 200;

        /// <summary>採掘・納品・建設で、体の縁から対象の縁まで届く距離。</summary>
        public int Reach = 256;

        /// <summary>兵が自分から敵を狙う距離（中心から相手の縁まで）。</summary>
        public int AcquireRange = 7 * Space.Cell;

        /// <summary>資源が尽きたとき、次の資源を探す距離（尽きたマスの中心から）。</summary>
        public int GatherSearchRange = 8 * Space.Cell;

        /// <summary>この Tick 数のあいだ目標へ近づけなければ、詰まったとみなす。</summary>
        public int StuckTicks = 20;

        /// <summary>移動の指示で、詰まって経路を引き直す回数の上限（超えたらその場で着いたとみなす）。</summary>
        public int StuckRepaths = 3;

        /// <summary>基礎を置いた直後の体力（最大の %）。</summary>
        public int FoundationHpPercent = 10;

        public UnitStats Worker = new() { Ore = 50, TrainTicks = 240, MaxHp = 40, Damage = 4, BuildingDamage = 4, Range = 96, Cooldown = 20, Speed = 140, Radius = 192, Pop = 1 };
        public UnitStats Infantry = new() { Ore = 60, TrainTicks = 300, MaxHp = 100, Damage = 10, BuildingDamage = 10, Range = 96, Cooldown = 20, Speed = 128, Radius = 224, Pop = 1 };
        public UnitStats Archer = new() { Ore = 40, Wood = 40, TrainTicks = 300, MaxHp = 55, Damage = 8, BuildingDamage = 8, Range = 4608, Cooldown = 24, Speed = 128, Radius = 192, Pop = 1 };
        public UnitStats Siege = new() { Ore = 100, Wood = 100, TrainTicks = 500, MaxHp = 150, Damage = 10, BuildingDamage = 90, Range = 6144, Cooldown = 60, Speed = 76, Radius = 320, Pop = 2 };

        public BuildingStats Base = new() { BuildTicks = 1, MaxHp = 1500, Size = 3, Supply = 10 };
        public BuildingStats Barracks = new() { Ore = 150, BuildTicks = 600, MaxHp = 800, Size = 3 };
        public BuildingStats Depot = new() { Ore = 75, Wood = 25, BuildTicks = 300, MaxHp = 400, Size = 2, Supply = 8 };

        public GameConfig Copy()
        {
            var c = (GameConfig)MemberwiseClone();
            c.Worker = Worker.Copy();
            c.Infantry = Infantry.Copy();
            c.Archer = Archer.Copy();
            c.Siege = Siege.Copy();
            c.Base = Base.Copy();
            c.Barracks = Barracks.Copy();
            c.Depot = Depot.Copy();
            return c;
        }

        public UnitStats Of(UnitKind kind) => kind switch
        {
            UnitKind.Worker => Worker,
            UnitKind.Infantry => Infantry,
            UnitKind.Archer => Archer,
            UnitKind.Siege => Siege,
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
        };

        public BuildingStats Of(BuildingKind kind) => kind switch
        {
            BuildingKind.Base => Base,
            BuildingKind.Barracks => Barracks,
            BuildingKind.Depot => Depot,
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
        };

        public IReadOnlyList<string> Validate()
        {
            var e = new List<string>();
            void Range(string name, long value, long min, long max)
            {
                if (value < min || value > max) { e.Add($"{name} は {min}〜{max}（{value}）"); }
            }

            Range(nameof(StartOre), StartOre, 0, 100000);
            Range(nameof(StartWood), StartWood, 0, 100000);
            Range(nameof(MaxSupply), MaxSupply, 1, 100);
            Range(nameof(StartWorkers), StartWorkers, 0, 8);
            Range(nameof(QueueLimit), QueueLimit, 1, 10);
            Range(nameof(MaxBuildings), MaxBuildings, 1, 100);
            Range(nameof(CarryAmount), CarryAmount, 1, 100);
            Range(nameof(GatherTicks), GatherTicks, 1, 600);
            Range(nameof(OrePerNode), OrePerNode, 1, 100000);
            Range(nameof(WoodPerNode), WoodPerNode, 1, 100000);
            Range(nameof(Reach), Reach, Space.Cell / 4, Space.Cell);
            Range(nameof(AcquireRange), AcquireRange, Space.Cell, 15 * Space.Cell);
            Range(nameof(GatherSearchRange), GatherSearchRange, 0, 40 * Space.Cell);
            Range(nameof(StuckTicks), StuckTicks, 2, 200);
            Range(nameof(StuckRepaths), StuckRepaths, 0, 20);
            Range(nameof(FoundationHpPercent), FoundationHpPercent, 1, 100);

            foreach (UnitKind kind in Enum.GetValues(typeof(UnitKind)))
            {
                var s = Of(kind);
                var n = kind.ToString();
                if (s == null) { e.Add($"{n} がない"); continue; }
                Range(n + ".Ore", s.Ore, 0, 10000);
                Range(n + ".Wood", s.Wood, 0, 10000);
                Range(n + ".TrainTicks", s.TrainTicks, 1, 6000);
                Range(n + ".MaxHp", s.MaxHp, 1, 10000);
                Range(n + ".Damage", s.Damage, 0, 10000);
                Range(n + ".BuildingDamage", s.BuildingDamage, 0, 10000);
                Range(n + ".Range", s.Range, 0, 12 * Space.Cell);
                Range(n + ".Cooldown", s.Cooldown, 1, 600);

                // 体の半径はマスの半分より小さく（1 マスの通路を通れる）、1 Tick の移動は半径以下（壁のマスへ中心が入らない、Steering の前提）。
                Range(n + ".Radius", s.Radius, 64, (Space.Cell / 2) - 32);
                Range(n + ".Speed", s.Speed, 1, s.Radius);
                Range(n + ".Pop", s.Pop, 1, 10);
                if (s.Pop > MaxSupply) { e.Add($"{n}.Pop（{s.Pop}）は MaxSupply（{MaxSupply}）以下"); }
            }

            foreach (BuildingKind kind in Enum.GetValues(typeof(BuildingKind)))
            {
                var s = Of(kind);
                var n = kind.ToString();
                if (s == null) { e.Add($"{n} がない"); continue; }
                Range(n + ".Ore", s.Ore, 0, 10000);
                Range(n + ".Wood", s.Wood, 0, 10000);
                Range(n + ".BuildTicks", s.BuildTicks, 1, 12000);
                Range(n + ".MaxHp", s.MaxHp, 1, 100000);
                Range(n + ".Size", s.Size, 1, 4);
                Range(n + ".Supply", s.Supply, 0, 100);
            }

            // 本拠地の大きさは地図の置き場所（3 × 3）に合わせる。
            if (Base != null && Base.Size != 3) { e.Add($"Base.Size は 3（{Base.Size}、地図の本拠地の置き場所）"); }
            return e;
        }
    }

    /// <summary>検証済みの規則の写し（変更できない。試合・CPU で共有してよい）。</summary>
    public sealed class GameRules
    {
        private readonly GameConfig _c;

        private GameRules(GameConfig c)
        {
            _c = c;
        }

        public static GameRules From(GameConfig config)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            var errors = config.Validate();
            if (errors.Count > 0) { throw new ArgumentException("設定が範囲の外です：" + string.Join("、", errors), nameof(config)); }
            return new GameRules(config.Copy());
        }

        public static GameRules Default { get; } = From(new GameConfig());

        /// <summary>中の設定の複製（書き換えても規則は変わらない）。</summary>
        public GameConfig ToConfig() => _c.Copy();

        public int StartOre => _c.StartOre;
        public int StartWood => _c.StartWood;
        public int StartWorkers => _c.StartWorkers;
        public int MaxSupply => _c.MaxSupply;
        public int QueueLimit => _c.QueueLimit;
        public int MaxBuildings => _c.MaxBuildings;
        public int CarryAmount => _c.CarryAmount;
        public int GatherTicks => _c.GatherTicks;
        public int OrePerNode => _c.OrePerNode;
        public int WoodPerNode => _c.WoodPerNode;
        public int Reach => _c.Reach;
        public int AcquireRange => _c.AcquireRange;
        public int GatherSearchRange => _c.GatherSearchRange;
        public int StuckTicks => _c.StuckTicks;
        public int StuckRepaths => _c.StuckRepaths;
        public int FoundationHpPercent => _c.FoundationHpPercent;

        public int NodeAmount(ResourceKind kind) => kind == ResourceKind.Ore ? _c.OrePerNode : _c.WoodPerNode;

        // 以下は種類ごとの値（中の設定を直接返さない）。
        public int Speed(UnitKind k) => _c.Of(k).Speed;
        public int Radius(UnitKind k) => _c.Of(k).Radius;
        public int MaxHp(UnitKind k) => _c.Of(k).MaxHp;
        public int Damage(UnitKind k) => _c.Of(k).Damage;
        public int BuildingDamage(UnitKind k) => _c.Of(k).BuildingDamage;
        public int Range(UnitKind k) => _c.Of(k).Range;
        public int Cooldown(UnitKind k) => _c.Of(k).Cooldown;
        public int Pop(UnitKind k) => _c.Of(k).Pop;
        public int TrainTicks(UnitKind k) => _c.Of(k).TrainTicks;
        public Cost CostOf(UnitKind k) => _c.Of(k).Cost;

        public int MaxHp(BuildingKind k) => _c.Of(k).MaxHp;
        public int Size(BuildingKind k) => _c.Of(k).Size;
        public int Supply(BuildingKind k) => _c.Of(k).Supply;
        public int BuildTicks(BuildingKind k) => _c.Of(k).BuildTicks;
        public Cost CostOf(BuildingKind k) => _c.Of(k).Cost;

        /// <summary>その建物が生産できるか。</summary>
        public static bool CanTrain(BuildingKind building, UnitKind unit) =>
            building == BuildingKind.Base ? unit == UnitKind.Worker : building == BuildingKind.Barracks && unit != UnitKind.Worker;

        /// <summary>作業員が建てられるか（本拠地は最初の 1 つだけ）。</summary>
        public static bool CanBuild(BuildingKind kind) => kind == BuildingKind.Barracks || kind == BuildingKind.Depot;

        public void MixInto(ref StateHash h)
        {
            foreach (var v in new[]
            {
                StartOre, StartWood, StartWorkers, MaxSupply, QueueLimit, MaxBuildings, CarryAmount, GatherTicks, OrePerNode, WoodPerNode, Reach, AcquireRange,
                GatherSearchRange, StuckTicks, StuckRepaths, FoundationHpPercent,
            })
            {
                h.Mix(v);
            }

            foreach (UnitKind k in Enum.GetValues(typeof(UnitKind)))
            {
                var s = _c.Of(k);
                foreach (var v in new[] { s.Ore, s.Wood, s.TrainTicks, s.MaxHp, s.Damage, s.BuildingDamage, s.Range, s.Cooldown, s.Speed, s.Radius, s.Pop }) { h.Mix(v); }
            }

            foreach (BuildingKind k in Enum.GetValues(typeof(BuildingKind)))
            {
                var s = _c.Of(k);
                foreach (var v in new[] { s.Ore, s.Wood, s.BuildTicks, s.MaxHp, s.Size, s.Supply }) { h.Mix(v); }
            }
        }
    }
}
