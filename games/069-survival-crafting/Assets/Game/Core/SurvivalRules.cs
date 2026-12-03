using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using TileMotion;

namespace Game.Core
{
    /// <summary>地図（不変）。マスの番号は <c>y × Width + x</c> で、y は上が正（tile-motion と同じ）。地図の文字の先頭の行が一番上。</summary>
    public sealed class SurvivalMap
    {
        private readonly bool[] _water;
        private readonly NodeKind[] _nodes;

        private SurvivalMap(int width, int height, bool[] water, NodeKind[] nodes, int start)
        {
            Width = width;
            Height = height;
            _water = water;
            _nodes = nodes;
            Start = start;
        }

        public int Width { get; }
        public int Height { get; }
        public int CellCount => Width * Height;

        /// <summary>開始位置のマス。</summary>
        public int Start { get; }

        public bool Water(int cell) => _water[cell];

        /// <summary>試合の始めに置かれている採集物。</summary>
        public NodeKind InitialNode(int cell) => _nodes[cell];

        public bool InMap(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height;

        public int Cell(int x, int y) => (y * Width) + x;

        public int X(int cell) => cell % Width;

        public int Y(int cell) => cell / Width;

        public static bool IsKnown(char c) => c == '.' || c == '~' || c == '@' || NodeOf(c) != NodeKind.None;

        public static NodeKind NodeOf(char c) => c switch
        {
            'b' => NodeKind.TwigBush,
            'g' => NodeKind.GrassTuft,
            's' => NodeKind.Pebble,
            'T' => NodeKind.Tree,
            'R' => NodeKind.Boulder,
            'e' => NodeKind.BerryBush,
            _ => NodeKind.None,
        };

        internal static SurvivalMap Parse(string[] rows)
        {
            var h = rows.Length;
            var w = rows[0].Length;
            var water = new bool[w * h];
            var nodes = new NodeKind[w * h];
            var start = -1;
            for (var r = 0; r < h; r++)
            {
                var y = h - 1 - r;
                for (var x = 0; x < w; x++)
                {
                    var c = rows[r][x];
                    var cell = (y * w) + x;
                    water[cell] = c == '~';
                    nodes[cell] = NodeOf(c);
                    if (c == '@') { start = cell; }
                }
            }

            return new SurvivalMap(w, h, water, nodes, start);
        }
    }

    /// <summary>レシピ（検証済み・不変）。</summary>
    public sealed class Recipe
    {
        internal Recipe(int index, RecipeSpec spec)
        {
            Index = index;
            Name = spec.Name;
            Output = spec.Output;
            Item = spec.Item;
            Count = spec.Count;
            Fire = spec.Fire;
            NeedsFire = spec.NeedsFire;
            var inputs = new (ItemKind, int)[spec.Inputs.Length];
            for (var i = 0; i < inputs.Length; i++) { inputs[i] = (spec.Inputs[i], spec.InputCounts[i]); }
            Inputs = Array.AsReadOnly(inputs);
        }

        /// <summary>0 から始まる番号（数字キー 1〜0 の順）。</summary>
        public int Index { get; }
        public string Name { get; }
        public RecipeOutput Output { get; }
        public ItemKind Item { get; }
        public int Count { get; }
        public FireKind Fire { get; }
        public bool NeedsFire { get; }
        public ReadOnlyCollection<(ItemKind Item, int Count)> Inputs { get; }

        /// <summary>材料の品目ごとの必要数（無ければ 0）。</summary>
        public int Needs(ItemKind item)
        {
            foreach (var (i, c) in Inputs)
            {
                if (i == item) { return c; }
            }

            return 0;
        }
    }

    /// <summary>検証済みの規則。設定は作るときに複製して持ち、外へは複製しか出さない（043）。</summary>
    public sealed class SurvivalRules
    {
        private SurvivalRules(SurvivalConfig config)
        {
            C = config;
            Map = SurvivalMap.Parse(config.MapRows);
            var recipes = new Recipe[config.Recipes.Length];
            for (var i = 0; i < recipes.Length; i++) { recipes[i] = new Recipe(i, config.Recipes[i]); }
            Recipes = Array.AsReadOnly(recipes);
            Fingerprint = ComputeFingerprint(config);
        }

        /// <summary>内部で読む設定（検証済み）。外へは <see cref="CopyConfig"/> で複製を出す。</summary>
        internal SurvivalConfig C { get; }

        public SurvivalMap Map { get; }
        public ReadOnlyCollection<Recipe> Recipes { get; }

        /// <summary>規則の指紋（状態のハッシュに混ぜる、040）。</summary>
        public uint Fingerprint { get; }

        public int TotalTicks => C.Days * C.DayTicks;
        public int DayTicks => C.DayTicks;
        public int Days => C.Days;
        public int HealthMax => C.HealthMax;
        public int HungerMax => C.HungerMax;
        public int Slots => C.Slots;
        public int BackpackSlots => C.BackpackSlots;
        public int PlayerSize => C.PlayerSize;
        public int PlayerSpeed => C.PlayerSpeed;
        public int FireReach => C.FireReach;
        public int TorchTicks => C.TorchTicks;
        public int TorchRadius => C.TorchRadius;
        public int DarkGrace => C.DarkGrace;
        public int ThreeStarHealth => C.ThreeStarHealth;

        public SurvivalConfig CopyConfig() => C.Copy();

        public static SurvivalRules Create(SurvivalConfig config)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            var errors = config.Validate();
            if (errors.Count > 0) { throw new ArgumentException("設定が不正：" + string.Join(" / ", errors), nameof(config)); }
            return new SurvivalRules(config.Copy());
        }

        public int StackLimit(ItemKind item) => Kinds.IsItem(item) ? C.StackLimits[(int)item - 1] : 0;

        public int FoodValue(ItemKind item) => Kinds.IsItem(item) ? C.FoodValues[(int)item - 1] : 0;

        public int FuelValue(ItemKind item) => Kinds.IsItem(item) ? C.FuelValues[(int)item - 1] : 0;

        public int GatherTicks(NodeKind node) => C.GatherTicks[(int)node - 1];

        public int GatherYield(NodeKind node) => C.GatherYields[(int)node - 1];

        public int RegrowTicks(NodeKind node) => C.RegrowTicks[(int)node - 1];

        public int FireMaxFuel(FireKind fire) => C.FireMaxFuel[(int)fire - 1];

        public int FireStartFuel(FireKind fire) => C.FireStartFuel[(int)fire - 1];

        /// <summary>燃料に応じた明かりの半径（単位）。燃料 0 なら 0。</summary>
        public int FireRadius(FireKind fire, int fuel) =>
            fuel <= 0 ? 0 : fuel < C.LowFuel ? C.FireLowRadius[(int)fire - 1] : C.FireRadius[(int)fire - 1];

        /// <summary>Tick の区間（昼・夕・夜）。</summary>
        public DayPhase PhaseAt(long tick)
        {
            var t = tick % C.DayTicks;
            return t >= C.NightStart ? DayPhase.Night : t >= C.DuskStart ? DayPhase.Dusk : DayPhase.Day;
        }

        /// <summary>Tick の日（1 から）。総 Tick 以降は最後の日。</summary>
        public int DayAt(long tick) => (int)Math.Min(C.Days, (tick / C.DayTicks) + 1);

        /// <summary>Tick の、その日の中の Tick。</summary>
        public int TimeOfDay(long tick) => (int)(tick % C.DayTicks);

        public int DuskStart => C.DuskStart;
        public int NightStart => C.NightStart;

        private static uint ComputeFingerprint(SurvivalConfig c)
        {
            var h = StateHash.Start();
            foreach (var row in c.MapRows)
            {
                foreach (var ch in row) { h.Mix(ch); }
            }

            foreach (var v in new long[]
            {
                c.DayTicks, c.DuskStart, c.NightStart, c.Days, c.PlayerSize, c.PlayerSpeed, c.Reach, c.FireReach,
                c.HealthMax, c.HungerMax, c.HungerDecay, c.StarveInterval, c.StarveDamage, c.RegenAbove, c.RegenInterval,
                c.DarkGrace, c.DarkInterval, c.DarkDamage, c.Slots, c.BackpackSlots, c.TorchTicks, c.TorchRadius, c.LowFuel,
                c.BerryMin, c.BerryMax, c.ThreeStarHealth,
            })
            {
                h.Mix(v);
            }

            foreach (var a in new[] { c.StackLimits, c.FoodValues, c.FuelValues, c.FireMaxFuel, c.FireStartFuel, c.FireRadius, c.FireLowRadius, c.GatherTicks, c.GatherYields, c.RegrowTicks })
            {
                foreach (var v in a) { h.Mix(v); }
            }

            foreach (var r in c.Recipes)
            {
                h.Mix((int)r.Output);
                h.Mix((int)r.Item);
                h.Mix(r.Count);
                h.Mix((int)r.Fire);
                h.Mix(r.NeedsFire);
                for (var i = 0; i < r.Inputs.Length; i++)
                {
                    h.Mix((int)r.Inputs[i]);
                    h.Mix(r.InputCounts[i]);
                }
            }

            return h.Value;
        }
    }
}
