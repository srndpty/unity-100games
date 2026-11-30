using System;
using System.Collections.Generic;
using Game.Core;
using SaveText;

namespace Game.App
{
    /// <summary>
    /// 製品の設定が「遊べる」かの検証。Core の <see cref="FarmConfig.Validate"/> は状態遷移を安全に行えることだけを見る（負例のテストのために、達成できない設定も通す）。
    /// ここでは、最初の日に耕して植えて水をやれる・最後の日までに実る種を初めの所持金で買える・操縦役が目標に届く、を確かめる。
    /// 設定アセットの検証（ビルド前の検証フック）から呼ぶ。
    /// </summary>
    public static class Playability
    {
        /// <summary>計算だけで分かる成り立たない組み合わせを挙げる（空なら成り立つ）。</summary>
        public static IReadOnlyList<string> Check(FarmConfig config)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            var e = new List<string>();
            if (config.Days < 2) { e.Add($"Days（{config.Days}）は 2 以上にする（1 日目にまいて最後の日に収穫するには夜が 1 回いる）"); }
            long first = (long)config.TillCost + config.PlantCost + config.WaterCost;
            if (config.MaxEnergy < first) { e.Add($"MaxEnergy（{config.MaxEnergy}）が 1 マスを耕して植えて水をやる体力（{first}）に足りない"); }
            if (config.Crops == null) { return e; }

            bool affordable = false, profitable = false;
            foreach (var c in config.Crops)
            {
                if (c == null || c.GrowDays > config.Days - 1) { continue; }
                if (c.SeedPrice <= config.StartMoney) { affordable = true; }
                if (c.SeedPrice <= config.StartMoney && c.SellPrice > c.SeedPrice) { profitable = true; }
            }

            if (!affordable) { e.Add($"StartMoney（{config.StartMoney}）で、最後の日までに実る種を 1 つも買えない"); }
            else if (!profitable) { e.Add("初めに買える種で、売値が種代を上回るものがない"); }
            return e;
        }

        /// <summary>操縦役で <paramref name="seeds"/> 個のシードを遊び、全てで目標に届くか（届かなければ理由を挙げる）。</summary>
        public static IReadOnlyList<string> CheckByPilot(FarmConfig config, int seeds = 5, int maxTicks = 200_000)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            var e = new List<string>();
            for (int seed = 1; seed <= seeds; seed++)
            {
                var r = Play(config, seed, new Autopilot(), maxTicks);
                if (r.Failures.Count > 0) { e.Add($"シード {seed}：操縦役の操作が効かない（{r.Failures[0]}）"); }
                if (!r.Finished) { e.Add($"シード {seed}：{maxTicks} Tick で 7 日を終えない"); }
                else if (!r.Succeeded) { e.Add($"シード {seed}：操縦役が目標 {config.GoalMoney} に届かない（{r.Money}）"); }
            }

            return e;
        }

        /// <summary>1 試合を操縦役で遊んだ結果。</summary>
        public static PlayResult Play(FarmConfig config, int seed, Autopilot pilot, int maxTicks = 200_000)
        {
            if (pilot == null) { throw new ArgumentNullException(nameof(pilot)); }
            var flow = new FarmFlow(config, new MemorySaveStore(), seed);
            for (int t = 0; t < maxTicks && flow.Screen != FlowScreen.Result; t++)
            {
                pilot.Drive(flow);
                flow.StepTicks(1);
            }

            // 結果の画面に移った直後に抜けるので、終局の集計（畑に残った作物）をここで行う
            pilot.Observe(flow);
            var s = flow.State;
            return new PlayResult(s != null && s.Finished, s != null && s.Succeeded, s?.Money ?? 0, pilot);
        }
    }

    public sealed class PlayResult
    {
        public PlayResult(bool finished, bool succeeded, long money, Autopilot pilot)
        {
            Finished = finished;
            Succeeded = succeeded;
            Money = money;
            Failures = pilot.Failures;
            Harvests = pilot.Harvests;
            Planted = pilot.Planted;
            EnergyUsed = pilot.EnergyUsed;
            EnergyLeft = pilot.EnergyLeft;
            WalkTicks = pilot.WalkTicks;
            Wasted = pilot.Wasted;
        }

        public bool Finished { get; }
        public bool Succeeded { get; }
        public long Money { get; }
        public IReadOnlyList<string> Failures { get; }
        public int Harvests { get; }
        public int Planted { get; }
        public long EnergyUsed { get; }
        public long EnergyLeft { get; }
        public long WalkTicks { get; }

        /// <summary>実らないまま終わった作物の数。</summary>
        public int Wasted { get; }
    }
}
