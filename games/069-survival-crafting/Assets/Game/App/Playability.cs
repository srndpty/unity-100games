using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    /// <summary>1 試合の通しの記録。</summary>
    public sealed class PlayReport
    {
        public int Seed { get; internal set; }
        public WayfarerPolicy Policy { get; internal set; }
        public RunResult Result { get; internal set; }
        public LossCause Cause { get; internal set; }
        public long Ticks { get; internal set; }
        public int Health { get; internal set; }
        public int Stars { get; internal set; }
        public int DarkDamage { get; internal set; }
        public int Gathers { get; internal set; }
        public int Meals { get; internal set; }
        public int Feeds { get; internal set; }
        public int FiresPlaced { get; internal set; }
        public int CommandsSent { get; internal set; }
        public int CommandsAccepted { get; internal set; }
        public uint Hash { get; internal set; }
        public IReadOnlyList<string> Failures { get; internal set; } = Array.Empty<string>();

        /// <summary>日ごとの夜明け（と最後）の体力・空腹・丸太・木の実の数。</summary>
        public IReadOnlyList<string> Days { get; internal set; } = Array.Empty<string>();

        public override string ToString() =>
            $"seed {Seed} {Policy}: {Result}（{Cause}）Tick {Ticks} 体力 {Health} 星 {Stars} 闇 {DarkDamage} 採集 {Gathers} 食事 {Meals} くべ {Feeds} 火 {FiresPlaced} 命令 {CommandsAccepted}/{CommandsSent} 失敗 {Failures.Count}";
    }

    /// <summary>
    /// 遊べるかの検証（ビルド前の検証とテストで使う）：素直な操縦役が全てのシードで生き延び、焚火を作らない・何もしないと倒れる。
    /// 操縦役は Flow に人と同じ意図を送り、Flow の Tick（<see cref="SurvivalFlow.StepTicks"/>）で進める。
    /// </summary>
    public static class Playability
    {
        public const int Seeds = 20;

        public static PlayReport Play(SurvivalConfig config, int seed, WayfarerPolicy policy)
        {
            var flow = new SurvivalFlow(config, seed);
            flow.StartWithSeed(seed);
            var pilot = new Wayfarer(policy);
            var run = flow.Run!;
            var days = new List<string>();
            while (!run.Finished)
            {
                if (run.Tick % run.Rules.DayTicks == 0) { days.Add(Snapshot(run)); }
                pilot.Drive(flow);
                flow.StepTicks(1);
            }

            days.Add(Snapshot(run));
            return new PlayReport
            {
                Seed = seed,
                Policy = policy,
                Result = run.Result,
                Cause = run.Cause,
                Ticks = run.Tick,
                Health = run.Health,
                Stars = run.Stars,
                DarkDamage = run.Ledger.DarkDamage,
                Gathers = run.Ledger.Gathers,
                Meals = run.Ledger.Meals,
                Feeds = run.Ledger.Feeds,
                FiresPlaced = run.Ledger.FiresPlaced,
                CommandsSent = flow.CommandsSent,
                CommandsAccepted = flow.CommandsAccepted,
                Hash = run.StateHash(),
                Failures = new List<string>(pilot.Failures).AsReadOnly(),
                Days = days.AsReadOnly(),
            };
        }

        private static string Snapshot(SurvivalRun run) =>
            $"{run.Day}日目 Tick {run.Tick} 体力 {run.Health} 空腹 {run.Hunger} 丸太 {run.Inventory.Total(ItemKind.Log)} 枝 {run.Inventory.Total(ItemKind.Twig)} 実 {run.Inventory.Total(ItemKind.Berry)}";

        /// <summary>製品の設定で遊べるかを確かめ、満たさない条件を理由付きで返す（空なら遊べる）。</summary>
        public static IReadOnlyList<string> Check(SurvivalConfig config, int seeds = Seeds)
        {
            var errors = new List<string>();
            errors.AddRange(config.Validate());
            if (errors.Count > 0) { return errors; }
            for (var seed = 1; seed <= seeds; seed++)
            {
                var straight = Play(config, seed, WayfarerPolicy.Straight);
                if (straight.Result != RunResult.Won) { errors.Add($"素直な操縦役が負けた：{straight}"); }
                if (straight.Failures.Count > 0) { errors.Add($"素直な操縦役の操作が通らなかった：seed {seed} {straight.Failures[0]}"); }
                if (straight.FiresPlaced < 1 || straight.Meals < 1) { errors.Add($"焚火と食事が起きていない：{straight}"); }
            }

            // 負例：狙いどおりの理由で負ける
            var noFire = Play(config, 1, WayfarerPolicy.NoFire);
            if (noFire.Result != RunResult.Lost || noFire.Cause != LossCause.Darkness) { errors.Add($"焚火なしで闇に倒れない：{noFire}"); }
            if (noFire.Failures.Count > 0) { errors.Add($"焚火なしの操縦役の操作が通らなかった：{noFire.Failures[0]}"); }
            var idle = Play(config, 1, WayfarerPolicy.Idle);
            if (idle.Result != RunResult.Lost) { errors.Add($"何もしないで倒れない：{idle}"); }
            return errors;
        }
    }
}
