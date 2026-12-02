using System;
using System.Collections.Generic;
using TileMotion;

namespace Game.Core
{
    /// <summary>品目。鉱石 → 板 → 製品の 3 工程。</summary>
    public enum ItemKind
    {
        IronOre = 0,
        CopperOre = 1,
        IronPlate = 2,
        CopperPlate = 3,
        Product = 4,
    }

    /// <summary>建物の種類。納品口は地図のマスで、建物ではない。</summary>
    public enum BuildingKind
    {
        None = 0,
        Belt = 1,
        Splitter = 2,
        Miner = 3,
        Smelter = 4,
        Assembler = 5,
    }

    /// <summary>地図のマス。</summary>
    public enum Terrain
    {
        Floor = 0,
        Wall = 1,
        IronOre = 2,
        CopperOre = 3,
        Delivery = 4,
    }

    /// <summary>向き。y は上が正（マスの番号 ＝ y × 幅 ＋ x）。</summary>
    public enum Dir
    {
        Up = 0,
        Right = 1,
        Down = 2,
        Left = 3,
    }

    public static class Dirs
    {
        public const int Count = 4;

        public static int Dx(Dir d) => d switch { Dir.Right => 1, Dir.Left => -1, _ => 0 };

        public static int Dy(Dir d) => d switch { Dir.Up => 1, Dir.Down => -1, _ => 0 };

        public static Dir Opposite(Dir d) => (Dir)(((int)d + 2) % Count);

        /// <summary>右回り（時計回り）に 90 度。</summary>
        public static Dir Clockwise(Dir d) => (Dir)(((int)d + 1) % Count);

        /// <summary>左回り（反時計回り）に 90 度。</summary>
        public static Dir CounterClockwise(Dir d) => (Dir)(((int)d + 3) % Count);

        public static bool IsValid(Dir d) => d >= Dir.Up && d <= Dir.Left;
    }

    public static class Items
    {
        public const int Count = 5;

        public static bool IsOre(ItemKind k) => k == ItemKind.IronOre || k == ItemKind.CopperOre;

        /// <summary>鉱石を精錬した板。</summary>
        public static ItemKind PlateOf(ItemKind ore) => ore == ItemKind.IronOre ? ItemKind.IronPlate : ItemKind.CopperPlate;
    }

    /// <summary>
    /// 工場の規則の設定（Unity のシリアライズのため公開フィールド）。<see cref="Validate"/> を通った値だけを <see cref="FactoryRules.Create"/> が受け付ける。
    /// 時間は Tick（30 Tick/秒）。地図は文字の行で、先頭の行が一番上：<c>.</c> 床・<c>#</c> 壁・<c>i</c> 鉄鉱石・<c>c</c> 銅鉱石・<c>D</c> 納品口。
    /// </summary>
    [Serializable]
    public sealed class FactoryConfig
    {
        public const int TicksPerSecond = 30;

        /// <summary>コンベヤの 1 マスの長さ（単位）。</summary>
        public const int CellLength = 256;

        /// <summary>コンベヤの上の物の最小の間隔（単位）。1 マスに最大 4 個。</summary>
        public const int Spacing = 64;

        public const int MaxWidth = 40;
        public const int MaxHeight = 24;

        /// <summary>
        /// 既定の地図（24 × 14）。納品口は中央 (12,7)(12,6)、鉄鉱石は左上、銅鉱石は左下。コンベヤは交差できないので、
        /// 鉄は上から・銅は下から組立機へ入れ、製品は左右から納品口へ入れると流れが交わらない。
        /// </summary>
        public string[] MapRows =
        {
            "........................",
            ".iiii...................",
            ".iiii..............##...",
            "...................##...",
            "...................##...",
            "........................",
            "............D...........",
            "....##......D...........",
            "....##..................",
            "........................",
            ".ccc...............##...",
            ".ccc...............##...",
            "........................",
            "........................",
        };

        /// <summary>採掘機が鉱石を 1 つ掘る Tick。</summary>
        public int MineTicks = 90;

        /// <summary>精錬炉が鉱石 1 を板 1 にする Tick。</summary>
        public int SmeltTicks = 60;

        /// <summary>組立機が製品 1 を作る Tick。</summary>
        public int AssembleTicks = 120;

        /// <summary>製品 1 に要る鉄板。</summary>
        public int IronPerProduct = 2;

        /// <summary>製品 1 に要る銅板。</summary>
        public int CopperPerProduct = 1;

        /// <summary>コンベヤの速さ（単位/Tick）。</summary>
        public int BeltSpeed = 16;

        /// <summary>機械の入力の置き場の上限（材料ごと）。</summary>
        public int InputCap = 4;

        /// <summary>機械の出力の置き場の上限。</summary>
        public int OutputCap = 2;

        public int MaxMiners = 5;
        public int MaxSmelters = 3;
        public int MaxAssemblers = 2;

        /// <summary>勝利に要る納品の数。</summary>
        public int Target = 10;

        /// <summary>制限時間（Tick）。この Tick に達しても目標に届いていなければ敗北。</summary>
        public int TimeLimit = 3000;

        /// <summary>星 2 の時間（Tick、この Tick 以内に勝つ）。</summary>
        public int TwoStarTicks = 1900;

        /// <summary>星 3 の時間（Tick）。</summary>
        public int ThreeStarTicks = 1300;

        /// <summary>
        /// 計測の窓（Tick）。稼働率・処理量はこの長さの直近で数える。既定値は採掘・精錬・組立の所要（90・60・120）の公倍数にして、
        /// 定常の処理量が窓の境目で揺れない（窓に入る完成の数が一定になる）ようにする。
        /// </summary>
        public int MeterWindow = 360;

        public FactoryConfig Copy()
        {
            var c = (FactoryConfig)MemberwiseClone();
            c.MapRows = (string[])MapRows.Clone();
            return c;
        }

        /// <summary>範囲の外の値を理由付きで返す（空なら正しい）。積と和は long で確かめる（041・043）。</summary>
        public IReadOnlyList<string> Validate()
        {
            var e = new List<string>();
            void Range(string name, long value, long min, long max)
            {
                if (value < min || value > max) { e.Add($"{name} は {min}〜{max}（{value}）"); }
            }

            Range(nameof(MineTicks), MineTicks, 1, 36_000);
            Range(nameof(SmeltTicks), SmeltTicks, 1, 36_000);
            Range(nameof(AssembleTicks), AssembleTicks, 1, 36_000);
            Range(nameof(IronPerProduct), IronPerProduct, 1, 10);
            Range(nameof(CopperPerProduct), CopperPerProduct, 1, 10);
            Range(nameof(BeltSpeed), BeltSpeed, 1, Spacing);
            Range(nameof(InputCap), InputCap, 1, 50);
            Range(nameof(OutputCap), OutputCap, 1, 50);
            Range(nameof(MaxMiners), MaxMiners, 1, 100);
            Range(nameof(MaxSmelters), MaxSmelters, 1, 100);
            Range(nameof(MaxAssemblers), MaxAssemblers, 1, 100);
            Range(nameof(Target), Target, 1, 10_000);
            Range(nameof(TimeLimit), TimeLimit, 1, 10_000_000);
            Range(nameof(ThreeStarTicks), ThreeStarTicks, 1, TwoStarTicks);
            Range(nameof(TwoStarTicks), TwoStarTicks, ThreeStarTicks, TimeLimit);
            Range(nameof(MeterWindow), MeterWindow, TicksPerSecond, 36_000);

            // 組立機は材料ごとの置き場に 1 回分が入らないと作り始められない
            if (IronPerProduct > InputCap || CopperPerProduct > InputCap)
            {
                e.Add($"{nameof(InputCap)} は製品 1 個の材料以上（{InputCap}・鉄 {IronPerProduct}・銅 {CopperPerProduct}）");
            }

            MapErrors(e);
            return e;
        }

        private void MapErrors(List<string> e)
        {
            if (MapRows == null || MapRows.Length == 0)
            {
                e.Add("地図がありません");
                return;
            }

            var h = MapRows.Length;
            var w = MapRows[0] == null ? 0 : MapRows[0].Length;
            if (h < 4 || h > MaxHeight) { e.Add($"地図の高さは 4〜{MaxHeight}（{h}）"); }
            if (w < 4 || w > MaxWidth) { e.Add($"地図の幅は 4〜{MaxWidth}（{w}）"); }
            var seen = new bool[5];
            for (var r = 0; r < h; r++)
            {
                var row = MapRows[r];
                if (row == null || row.Length != w)
                {
                    e.Add($"地図の {r} 行目の幅が {w} ではない");
                    continue;
                }

                for (var x = 0; x < w; x++)
                {
                    var t = FactoryMap.Parse(row[x]);
                    if (t == null)
                    {
                        e.Add($"地図の {r} 行目 {x} 列目の文字が不明（{row[x]}）");
                        continue;
                    }

                    seen[(int)t.Value] = true;
                }
            }

            if (!seen[(int)Terrain.IronOre]) { e.Add("鉄鉱石の鉱床がありません"); }
            if (!seen[(int)Terrain.CopperOre]) { e.Add("銅鉱石の鉱床がありません"); }
            if (!seen[(int)Terrain.Delivery]) { e.Add("納品口がありません"); }
        }
    }

    /// <summary>検証済みの規則（変更できない写し）。<see cref="Fingerprint"/> は状態のハッシュに混ぜる（040）。</summary>
    public sealed class FactoryRules
    {
        private FactoryRules(FactoryConfig c)
        {
            Map = new FactoryMap(c.MapRows);
            MineTicks = c.MineTicks;
            SmeltTicks = c.SmeltTicks;
            AssembleTicks = c.AssembleTicks;
            IronPerProduct = c.IronPerProduct;
            CopperPerProduct = c.CopperPerProduct;
            BeltSpeed = c.BeltSpeed;
            InputCap = c.InputCap;
            OutputCap = c.OutputCap;
            MaxMiners = c.MaxMiners;
            MaxSmelters = c.MaxSmelters;
            MaxAssemblers = c.MaxAssemblers;
            Target = c.Target;
            TimeLimit = c.TimeLimit;
            TwoStarTicks = c.TwoStarTicks;
            ThreeStarTicks = c.ThreeStarTicks;
            MeterWindow = c.MeterWindow;
            Fingerprint = ComputeFingerprint();
        }

        public static FactoryRules Default { get; } = Create(new FactoryConfig());

        public FactoryMap Map { get; }
        public int MineTicks { get; }
        public int SmeltTicks { get; }
        public int AssembleTicks { get; }
        public int IronPerProduct { get; }
        public int CopperPerProduct { get; }
        public int BeltSpeed { get; }
        public int InputCap { get; }
        public int OutputCap { get; }
        public int MaxMiners { get; }
        public int MaxSmelters { get; }
        public int MaxAssemblers { get; }
        public int Target { get; }
        public int TimeLimit { get; }
        public int TwoStarTicks { get; }
        public int ThreeStarTicks { get; }
        public int MeterWindow { get; }

        public uint Fingerprint { get; }

        public static FactoryRules Create(FactoryConfig config)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            var errors = config.Validate();
            if (errors.Count > 0) { throw new ArgumentException("設定が範囲外です: " + string.Join(" / ", errors), nameof(config)); }
            return new FactoryRules(config);
        }

        /// <summary>機械の種類ごとの台数の上限。コンベヤと分岐は無制限（int.MaxValue）。</summary>
        public int LimitOf(BuildingKind kind) => kind switch
        {
            BuildingKind.Miner => MaxMiners,
            BuildingKind.Smelter => MaxSmelters,
            BuildingKind.Assembler => MaxAssemblers,
            _ => int.MaxValue,
        };

        /// <summary>機械が 1 回の生産にかかる Tick。</summary>
        public int DurationOf(BuildingKind kind) => kind switch
        {
            BuildingKind.Miner => MineTicks,
            BuildingKind.Smelter => SmeltTicks,
            BuildingKind.Assembler => AssembleTicks,
            _ => 0,
        };

        /// <summary>勝った Tick から星（1〜3）。</summary>
        public int StarsFor(long wonAt) => wonAt <= ThreeStarTicks ? 3 : wonAt <= TwoStarTicks ? 2 : 1;

        private uint ComputeFingerprint()
        {
            var h = StateHash.Start();
            h.Mix(0x4641_4354); // "FACT"
            h.Mix(MineTicks);
            h.Mix(SmeltTicks);
            h.Mix(AssembleTicks);
            h.Mix(IronPerProduct);
            h.Mix(CopperPerProduct);
            h.Mix(BeltSpeed);
            h.Mix(InputCap);
            h.Mix(OutputCap);
            h.Mix(MaxMiners);
            h.Mix(MaxSmelters);
            h.Mix(MaxAssemblers);
            h.Mix(Target);
            h.Mix(TimeLimit);
            h.Mix(TwoStarTicks);
            h.Mix(ThreeStarTicks);
            h.Mix(MeterWindow);
            h.Mix(Map.Width);
            h.Mix(Map.Height);
            for (var i = 0; i < Map.CellCount; i++) { h.Mix((int)Map.TerrainAt(i)); }
            return h.Value;
        }
    }

    /// <summary>地図（変更できない）。マスの番号 ＝ y × 幅 ＋ x、y は上が正。</summary>
    public sealed class FactoryMap
    {
        private readonly Terrain[] _terrain;

        internal FactoryMap(string[] rows)
        {
            Height = rows.Length;
            Width = rows[0].Length;
            _terrain = new Terrain[Width * Height];
            for (var r = 0; r < Height; r++)
            {
                var y = Height - 1 - r;
                for (var x = 0; x < Width; x++) { _terrain[(y * Width) + x] = Parse(rows[r][x]) ?? Terrain.Wall; }
            }
        }

        public int Width { get; }
        public int Height { get; }
        public int CellCount => _terrain.Length;

        public static Terrain? Parse(char c) => c switch
        {
            '.' => Terrain.Floor,
            '#' => Terrain.Wall,
            'i' => Terrain.IronOre,
            'c' => Terrain.CopperOre,
            'D' => Terrain.Delivery,
            _ => null,
        };

        public int CellOf(int x, int y) => (y * Width) + x;

        public int XOf(int cell) => cell % Width;

        public int YOf(int cell) => cell / Width;

        public bool Contains(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height;

        public bool IsCell(int cell) => cell >= 0 && cell < _terrain.Length;

        public Terrain TerrainAt(int cell) => _terrain[cell];

        /// <summary>隣のマス（地図の外なら −1）。</summary>
        public int Neighbor(int cell, Dir d)
        {
            var x = XOf(cell) + Dirs.Dx(d);
            var y = YOf(cell) + Dirs.Dy(d);
            return Contains(x, y) ? CellOf(x, y) : -1;
        }

        /// <summary>鉱床の鉱石（鉱床でなければ null）。</summary>
        public ItemKind? OreAt(int cell) => _terrain[cell] switch
        {
            Terrain.IronOre => ItemKind.IronOre,
            Terrain.CopperOre => ItemKind.CopperOre,
            _ => null,
        };
    }
}
