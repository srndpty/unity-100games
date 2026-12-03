using System;
using System.Collections.Generic;

namespace Game.Core
{
    /// <summary>レシピ 1 つ（Unity のシリアライズのため公開フィールド）。材料は品目と数の対の配列。</summary>
    [Serializable]
    public sealed class RecipeSpec
    {
        public string Name = "";
        public RecipeOutput Output;

        /// <summary><see cref="RecipeOutput.Item"/> のときの品目と数。</summary>
        public ItemKind Item;
        public int Count = 1;

        /// <summary><see cref="RecipeOutput.Fire"/> のときの火の種類。</summary>
        public FireKind Fire;

        /// <summary>燃えている火の近く（<see cref="SurvivalConfig.FireReach"/>）でだけ作れる。</summary>
        public bool NeedsFire;

        public ItemKind[] Inputs = Array.Empty<ItemKind>();
        public int[] InputCounts = Array.Empty<int>();

        public RecipeSpec Copy()
        {
            var r = (RecipeSpec)MemberwiseClone();
            r.Inputs = (ItemKind[])Inputs.Clone();
            r.InputCounts = (int[])InputCounts.Clone();
            return r;
        }

        internal static RecipeSpec Make(string name, RecipeOutput output, ItemKind item, int count, FireKind fire, bool needsFire, params (ItemKind Item, int Count)[] inputs)
        {
            var r = new RecipeSpec { Name = name, Output = output, Item = item, Count = count, Fire = fire, NeedsFire = needsFire };
            r.Inputs = new ItemKind[inputs.Length];
            r.InputCounts = new int[inputs.Length];
            for (var i = 0; i < inputs.Length; i++)
            {
                r.Inputs[i] = inputs[i].Item;
                r.InputCounts[i] = inputs[i].Count;
            }

            return r;
        }
    }

    /// <summary>
    /// サバイバルの規則の設定（Unity のシリアライズのため公開フィールド）。<see cref="Validate"/> を通った値だけを <see cref="SurvivalRules.Create"/> が受け付ける。
    /// 時間は Tick（30 Tick/秒）。長さは 1 マス = 256 単位（tile-motion の <c>Units.Tile</c>）。
    /// 地図は文字の行で、先頭の行が一番上：<c>.</c> 地面・<c>~</c> 水・<c>b</c> 枝の茂み・<c>g</c> 草むら・<c>s</c> 小石・
    /// <c>T</c> 木・<c>R</c> 大岩・<c>e</c> 実の茂み・<c>@</c> 開始位置（地面）。
    /// </summary>
    [Serializable]
    public sealed class SurvivalConfig
    {
        public const int TicksPerSecond = 30;
        public const int MaxWidth = 48;
        public const int MaxHeight = 32;

        /// <summary>レシピの数。HUD の札と数字キー 1〜0 がこの数を前提にしている。</summary>
        public const int RecipeCount = 10;

        /// <summary>所持品の枠の上限（背負い袋を含む）。HUD の枠の数。</summary>
        public const int MaxSlots = 16;

        /// <summary>既定の地図（30 × 17）。開始地点は中央、枝・草・小石は近く、木と大岩は少し離れ、実の茂みは四隅に寄る。</summary>
        public string[] MapRows =
        {
            "~~~~..TT....e.....TTT....e~~~~",
            "~~~..TTT..b.....g..TT..R...~~~",
            "~~..TT...g...s....b......R..~~",
            "~...T..b.....T.......s..g....~",
            "..e.....s..g.....b.......TT...",
            ".R...g.......b.....g.......T..",
            "..TT....b..s....s.....b...e...",
            "...T..g.....g..b...s.......R..",
            "..........b...@...g...b.......",
            "..R...s.....s.....b..g....TT..",
            "...e....g..b...g......s....T..",
            ".TT...b.......s....b......e...",
            "..T.....R..g.....b.....g...R..",
            "~....b.....T........s..TT....~",
            "~~..e..s.....g..R.......T..e~~",
            "~~~...TT...b......g..b.....~~~",
            "~~~~..T.......e.......TT..~~~~",
        };

        /// <summary>1 日の長さ（Tick）。</summary>
        public int DayTicks = 5400;

        /// <summary>夕が始まる、1 日の中の Tick。</summary>
        public int DuskStart = 2700;

        /// <summary>夜が始まる、1 日の中の Tick。この Tick から 1 日の終わりまで夜。</summary>
        public int NightStart = 3600;

        /// <summary>生き延びる日数。3 日目の夜の終わりまで体力が残れば勝ち。</summary>
        public int Days = 3;

        /// <summary>プレイヤーの箱の 1 辺（単位）。</summary>
        public int PlayerSize = 176;

        /// <summary>1 Tick に歩く距離（単位）。斜めは 181/256 倍（最低 1）。</summary>
        public int PlayerSpeed = 28;

        /// <summary>手の届く距離：前のマスは、中心から（箱の半分 ＋ この値）先の点を含むマス。</summary>
        public int Reach = 64;

        /// <summary>火の近く（くべる・焼く）：火のマスの中心との距離がこの値以下（単位）。</summary>
        public int FireReach = 512;

        /// <summary>体力の上限。</summary>
        public int HealthMax = 100;

        /// <summary>空腹の上限（満腹）。</summary>
        public int HungerMax = 6000;

        /// <summary>空腹の減り（/Tick）。</summary>
        public int HungerDecay = 1;

        /// <summary>空腹 0 の間、この Tick ごとに体力が <see cref="StarveDamage"/> 減る。</summary>
        public int StarveInterval = 60;
        public int StarveDamage = 2;

        /// <summary>空腹がこの値以上なら、<see cref="RegenInterval"/> Tick ごとに体力が 1 戻る。</summary>
        public int RegenAbove = 3000;
        public int RegenInterval = 90;

        /// <summary>夜に明かりの外にいて、この Tick までは無事（猶予）。</summary>
        public int DarkGrace = 90;

        /// <summary>猶予を過ぎたら、この Tick ごとに体力が <see cref="DarkDamage"/> 減る。</summary>
        public int DarkInterval = 30;
        public int DarkDamage = 10;

        /// <summary>品目ごとの重ね上限（<see cref="ItemKind"/> の順、None を除く 11 個：枝・草・石・丸太・木の実・斧・つるはし・縄・たいまつ・焼き実・串焼き）。</summary>
        public int[] StackLimits = { 20, 20, 20, 20, 20, 1, 1, 10, 5, 10, 10 };

        /// <summary>品目ごとの空腹の回復（同じ順、食べられない物は 0）。</summary>
        public int[] FoodValues = { 0, 0, 0, 0, 900, 0, 0, 0, 0, 2400, 4200 };

        /// <summary>品目ごとの燃料（同じ順、くべられない物は 0）。</summary>
        public int[] FuelValues = { 300, 150, 0, 900, 0, 0, 0, 0, 0, 0, 0 };

        /// <summary>はじめの枠の数。</summary>
        public int Slots = 8;

        /// <summary>背負い袋で増える枠の数。</summary>
        public int BackpackSlots = 4;

        /// <summary>手に持ったたいまつが燃える Tick。</summary>
        public int TorchTicks = 900;

        /// <summary>たいまつの明かりの半径（単位）。</summary>
        public int TorchRadius = 640;

        /// <summary>火の種類ごとの燃料の上限（焚火・石のかまど・かがり台）。</summary>
        public int[] FireMaxFuel = { 2700, 5400, 3600 };

        /// <summary>置いた直後の燃料。</summary>
        public int[] FireStartFuel = { 1800, 3600, 2700 };

        /// <summary>明かりの半径（単位）。</summary>
        public int[] FireRadius = { 896, 1152, 640 };

        /// <summary>燃料が <see cref="LowFuel"/> 未満のときの半径（単位）。</summary>
        public int[] FireLowRadius = { 576, 768, 448 };

        /// <summary>この燃料未満で明かりが小さくなる。</summary>
        public int LowFuel = 600;

        /// <summary>採集物ごとの採集の Tick（枝の茂み・草むら・小石・木・大岩・実の茂み）。</summary>
        public int[] GatherTicks = { 30, 30, 20, 90, 120, 30 };

        /// <summary>採集物ごとの 1 回の量（実の茂みは使わず <see cref="BerryMin"/>〜<see cref="BerryMax"/>）。</summary>
        public int[] GatherYields = { 2, 2, 1, 2, 3, 0 };

        /// <summary>再生する採集物の再生の Tick（再生しない物は 0）。</summary>
        public int[] RegrowTicks = { 2400, 2400, 0, 0, 0, 3600 };

        /// <summary>実の茂みが実る数の範囲（試合のシードで決まる）。</summary>
        public int BerryMin = 1;
        public int BerryMax = 2;

        /// <summary>レシピ（ちょうど <see cref="RecipeCount"/> 個）。</summary>
        public RecipeSpec[] Recipes = DefaultRecipes();

        /// <summary>星 3 に要る、勝った時点の体力。</summary>
        public int ThreeStarHealth = 60;

        public static RecipeSpec[] DefaultRecipes() => new[]
        {
            RecipeSpec.Make("斧", RecipeOutput.Item, ItemKind.Axe, 1, FireKind.None, false, (ItemKind.Twig, 2), (ItemKind.Stone, 1)),
            RecipeSpec.Make("つるはし", RecipeOutput.Item, ItemKind.Pickaxe, 1, FireKind.None, false, (ItemKind.Twig, 2), (ItemKind.Stone, 2)),
            RecipeSpec.Make("縄", RecipeOutput.Item, ItemKind.Rope, 1, FireKind.None, false, (ItemKind.Grass, 3)),
            RecipeSpec.Make("たいまつ", RecipeOutput.Item, ItemKind.Torch, 1, FireKind.None, false, (ItemKind.Twig, 2), (ItemKind.Grass, 2)),
            RecipeSpec.Make("焚火", RecipeOutput.Fire, ItemKind.None, 0, FireKind.Campfire, false, (ItemKind.Log, 2), (ItemKind.Twig, 3)),
            RecipeSpec.Make("石のかまど", RecipeOutput.Fire, ItemKind.None, 0, FireKind.Hearth, false, (ItemKind.Stone, 4), (ItemKind.Log, 2), (ItemKind.Rope, 1)),
            RecipeSpec.Make("かがり台", RecipeOutput.Fire, ItemKind.None, 0, FireKind.Brazier, false, (ItemKind.Log, 1), (ItemKind.Stone, 1), (ItemKind.Rope, 1)),
            RecipeSpec.Make("焼き実", RecipeOutput.Item, ItemKind.RoastBerry, 1, FireKind.None, true, (ItemKind.Berry, 2)),
            RecipeSpec.Make("実の串焼き", RecipeOutput.Item, ItemKind.Skewer, 1, FireKind.None, true, (ItemKind.Berry, 3), (ItemKind.Twig, 1)),
            RecipeSpec.Make("背負い袋", RecipeOutput.Backpack, ItemKind.None, 0, FireKind.None, false, (ItemKind.Rope, 2), (ItemKind.Grass, 4)),
        };

        public SurvivalConfig Copy()
        {
            var c = (SurvivalConfig)MemberwiseClone();
            c.MapRows = (string[])MapRows.Clone();
            c.StackLimits = (int[])StackLimits.Clone();
            c.FoodValues = (int[])FoodValues.Clone();
            c.FuelValues = (int[])FuelValues.Clone();
            c.FireMaxFuel = (int[])FireMaxFuel.Clone();
            c.FireStartFuel = (int[])FireStartFuel.Clone();
            c.FireRadius = (int[])FireRadius.Clone();
            c.FireLowRadius = (int[])FireLowRadius.Clone();
            c.GatherTicks = (int[])GatherTicks.Clone();
            c.GatherYields = (int[])GatherYields.Clone();
            c.RegrowTicks = (int[])RegrowTicks.Clone();
            c.Recipes = new RecipeSpec[Recipes.Length];
            for (var i = 0; i < Recipes.Length; i++) { c.Recipes[i] = Recipes[i]?.Copy()!; }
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

            Range(nameof(DayTicks), DayTicks, 300, 1_000_000);
            Range(nameof(DuskStart), DuskStart, 1, (long)NightStart - 1);
            Range(nameof(NightStart), NightStart, (long)DuskStart + 1, (long)DayTicks - 1);
            Range(nameof(Days), Days, 1, 30);
            Range("総 Tick（Days × DayTicks）", (long)Days * DayTicks, 1, 10_000_000);
            Range(nameof(PlayerSize), PlayerSize, 32, 240);
            Range(nameof(PlayerSpeed), PlayerSpeed, 2, 128);
            Range(nameof(Reach), Reach, 1, 512);
            Range(nameof(FireReach), FireReach, 128, 4096);
            Range(nameof(HealthMax), HealthMax, 1, 100_000);
            Range(nameof(HungerMax), HungerMax, 100, 10_000_000);
            Range(nameof(HungerDecay), HungerDecay, 1, HungerMax);
            Range(nameof(StarveInterval), StarveInterval, 1, 100_000);
            Range(nameof(StarveDamage), StarveDamage, 1, HealthMax);
            Range(nameof(RegenAbove), RegenAbove, 1, HungerMax);
            Range(nameof(RegenInterval), RegenInterval, 1, 100_000);
            Range(nameof(DarkGrace), DarkGrace, 0, 100_000);
            Range(nameof(DarkInterval), DarkInterval, 1, 100_000);
            Range(nameof(DarkDamage), DarkDamage, 1, HealthMax);
            Range(nameof(Slots), Slots, 4, MaxSlots);
            Range(nameof(BackpackSlots), BackpackSlots, 1, MaxSlots);
            Range("枠の合計（Slots ＋ BackpackSlots）", (long)Slots + BackpackSlots, 1, MaxSlots);
            Range(nameof(TorchTicks), TorchTicks, 1, 1_000_000);
            Range(nameof(TorchRadius), TorchRadius, 128, 8192);
            Range(nameof(LowFuel), LowFuel, 0, 1_000_000);
            Range(nameof(BerryMin), BerryMin, 1, 100);
            Range(nameof(BerryMax), BerryMax, BerryMin, 100);
            Range(nameof(ThreeStarHealth), ThreeStarHealth, 1, HealthMax);

            ArrayErrors(e, nameof(StackLimits), StackLimits, Kinds.ItemSlots - 1, 1, 999);
            ArrayErrors(e, nameof(FoodValues), FoodValues, Kinds.ItemSlots - 1, 0, HungerMax);
            ArrayErrors(e, nameof(FuelValues), FuelValues, Kinds.ItemSlots - 1, 0, 1_000_000);
            ArrayErrors(e, nameof(FireMaxFuel), FireMaxFuel, Kinds.FireCount, 1, 1_000_000);
            ArrayErrors(e, nameof(FireStartFuel), FireStartFuel, Kinds.FireCount, 1, 1_000_000);
            ArrayErrors(e, nameof(FireRadius), FireRadius, Kinds.FireCount, 128, 8192);
            ArrayErrors(e, nameof(FireLowRadius), FireLowRadius, Kinds.FireCount, 0, 8192);
            ArrayErrors(e, nameof(GatherTicks), GatherTicks, Kinds.NodeCount, 1, 100_000);
            ArrayErrors(e, nameof(GatherYields), GatherYields, Kinds.NodeCount, 0, 999);
            ArrayErrors(e, nameof(RegrowTicks), RegrowTicks, Kinds.NodeCount, 0, 1_000_000);
            if (Valid(FireMaxFuel, Kinds.FireCount) && Valid(FireStartFuel, Kinds.FireCount) && Valid(FireRadius, Kinds.FireCount) && Valid(FireLowRadius, Kinds.FireCount))
            {
                for (var i = 0; i < Kinds.FireCount; i++)
                {
                    if (FireStartFuel[i] > FireMaxFuel[i]) { e.Add($"{(FireKind)(i + 1)} のはじめの燃料は上限以下"); }
                    if (FireLowRadius[i] > FireRadius[i]) { e.Add($"{(FireKind)(i + 1)} の小さい明かりは通常の半径以下"); }
                }
            }

            if (Valid(GatherYields, Kinds.NodeCount) && Valid(RegrowTicks, Kinds.NodeCount) && Valid(StackLimits, Kinds.ItemSlots - 1))
            {
                for (var i = 0; i < Kinds.NodeCount; i++)
                {
                    var node = (NodeKind)(i + 1);
                    var item = Kinds.YieldOf(node);
                    var amount = node == NodeKind.BerryBush ? BerryMax : GatherYields[i];
                    if (node != NodeKind.BerryBush && GatherYields[i] < 1) { e.Add($"{node} の量は 1 以上"); }
                    if (amount > StackLimits[(int)item - 1]) { e.Add($"{node} の 1 回の量（{amount}）が {item} の重ね上限を超える"); }
                    var regrow = Kinds.Regrows(node);
                    if (regrow && RegrowTicks[i] < 1) { e.Add($"{node} の再生の Tick は 1 以上"); }
                    if (!regrow && RegrowTicks[i] != 0) { e.Add($"{node} は再生しないので再生の Tick は 0"); }
                }
            }

            if (Valid(FoodValues, Kinds.ItemSlots - 1) && FoodValues[(int)ItemKind.Berry - 1] < 1) { e.Add("木の実は食べられる（空腹の回復 1 以上）"); }
            if (Valid(FuelValues, Kinds.ItemSlots - 1) && FuelValues[(int)ItemKind.Torch - 1] != 0) { e.Add("たいまつはくべられない（灯す物）"); }

            RecipeErrors(e);
            MapErrors(e);
            return e;
        }

        private static bool Valid(int[]? values, int length) => values != null && values.Length == length;

        private static void ArrayErrors(List<string> e, string name, int[]? values, int length, long min, long max)
        {
            if (values == null || values.Length != length)
            {
                e.Add($"{name} は {length} 個");
                return;
            }

            for (var i = 0; i < values.Length; i++)
            {
                if (values[i] < min || values[i] > max) { e.Add($"{name}[{i}] は {min}〜{max}（{values[i]}）"); }
            }
        }

        private void RecipeErrors(List<string> e)
        {
            if (Recipes == null || Recipes.Length != RecipeCount)
            {
                e.Add($"レシピは {RecipeCount} 個");
                return;
            }

            var stacksKnown = Valid(StackLimits, Kinds.ItemSlots - 1);
            var backpacks = 0;
            for (var i = 0; i < Recipes.Length; i++)
            {
                var r = Recipes[i];
                var label = $"レシピ {i + 1}";
                if (r == null)
                {
                    e.Add($"{label} がない");
                    continue;
                }

                label = $"レシピ {i + 1}（{r.Name}）";
                if (string.IsNullOrEmpty(r.Name)) { e.Add($"{label} の名前が空"); }
                if (r.Inputs == null || r.InputCounts == null || r.Inputs.Length != r.InputCounts.Length || r.Inputs.Length == 0 || r.Inputs.Length > 4)
                {
                    e.Add($"{label} の材料は 1〜4 種で、品目と数が同じ長さ");
                    continue;
                }

                long total = 0;
                for (var k = 0; k < r.Inputs.Length; k++)
                {
                    var item = r.Inputs[k];
                    var count = r.InputCounts[k];
                    if (!Kinds.IsItem(item)) { e.Add($"{label} の材料 {k + 1} の品目が不明（{item}）"); continue; }
                    if (count < 1) { e.Add($"{label} の {item} の数は 1 以上（{count}）"); continue; }
                    total += count;
                    for (var j = 0; j < k; j++)
                    {
                        if (r.Inputs[j] == item) { e.Add($"{label} の材料 {item} が重複"); }
                    }

                    // 所持品に集めきれない数を求めない（枠ごとの重ね上限 × はじめの枠の数まで）
                    if (stacksKnown && (long)StackLimits[(int)item - 1] * Slots < count) { e.Add($"{label} の {item} ×{count} は所持品に入りきらない"); }
                    if (r.Output == RecipeOutput.Item && item == r.Item) { e.Add($"{label} は完成品を材料にしている"); }
                }

                if (total > 100) { e.Add($"{label} の材料の合計は 100 以下（{total}）"); }
                switch (r.Output)
                {
                    case RecipeOutput.Item:
                        if (!Kinds.IsItem(r.Item)) { e.Add($"{label} の完成品の品目が不明（{r.Item}）"); }
                        else if (r.Count < 1 || (stacksKnown && r.Count > StackLimits[(int)r.Item - 1])) { e.Add($"{label} の完成品の数は 1〜重ね上限（{r.Count}）"); }
                        if (r.Fire != FireKind.None) { e.Add($"{label} は品目を作るので火の種類は None"); }
                        break;
                    case RecipeOutput.Fire:
                        if (!Kinds.IsFire(r.Fire)) { e.Add($"{label} の火の種類が不明（{r.Fire}）"); }
                        if (r.Item != ItemKind.None) { e.Add($"{label} は火を置くので品目は None"); }
                        break;
                    case RecipeOutput.Backpack:
                        backpacks++;
                        if (r.Item != ItemKind.None || r.Fire != FireKind.None) { e.Add($"{label} は枠を増やすので品目と火は None"); }
                        break;
                    default:
                        e.Add($"{label} の完成品の種類が不明（{r.Output}）");
                        break;
                }
            }

            if (backpacks > 1) { e.Add("背負い袋のレシピは 1 つまで"); }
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
            var starts = 0;
            var counts = new int[Kinds.NodeCount + 1];
            for (var r = 0; r < h; r++)
            {
                var row = MapRows[r];
                if (row == null || row.Length != w)
                {
                    e.Add($"地図の {r} 行目の幅が {w} ではない");
                    return;
                }

                for (var x = 0; x < w; x++)
                {
                    var c = row[x];
                    if (!SurvivalMap.IsKnown(c))
                    {
                        e.Add($"地図の {r} 行目 {x} 列目の文字が不明（{c}）");
                        continue;
                    }

                    if (c == '@') { starts++; }
                    counts[(int)SurvivalMap.NodeOf(c)]++;
                }
            }

            if (starts != 1) { e.Add($"開始位置（@）はちょうど 1 つ（{starts}）"); }
            for (var k = 1; k <= Kinds.NodeCount; k++)
            {
                if (counts[k] == 0) { e.Add($"地図に {(NodeKind)k} がない"); }
            }
        }
    }
}
