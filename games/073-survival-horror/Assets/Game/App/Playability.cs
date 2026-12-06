using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    /// <summary>操縦役に 1 試合を遊ばせた結果。</summary>
    public readonly struct PlayResult
    {
        public PlayResult(int seed, SurvivorStyle style, MatchStatus status, long ticks, int health, ResourceLedger ledger, int ammoLeft, int refusals)
        {
            Seed = seed;
            Style = style;
            Status = status;
            Ticks = ticks;
            Health = health;
            Ledger = ledger;
            AmmoLeft = ammoLeft;
            Refusals = refusals;
        }

        public int Seed { get; }

        public SurvivorStyle Style { get; }

        public MatchStatus Status { get; }

        public long Ticks { get; }

        public int Health { get; }

        public ResourceLedger Ledger { get; }

        /// <summary>終わったときの弾倉と予備の合計。</summary>
        public int AmmoLeft { get; }

        /// <summary>効かなかった操作のうち、体が扉にかかっていて閉まらなかった（<see cref="Notice.Blocked"/>）もの以外の数。</summary>
        public int Refusals { get; }

        public override string ToString() =>
            $"シード {Seed} {Style}：{Status} {Ticks} Tick 体力 {Health} 撃った {Ledger.ShotsFired} 倒した {Ledger.Kills} 被ダメージ {Ledger.DamageTaken} 残りの弾 {AmmoLeft} 拒否 {Refusals}";
    }

    /// <summary>
    /// 製品の設定が遊べるかの検証（ビルド前、061）。Core の検証は負例のテストのために遊べない設定も通すので、ここで確かめる。
    /// 操縦役は Flow を通して（人と同じ入力の経路で）遊ぶ（072）。
    /// <list type="bullet">
    /// <item>弾は全ての徘徊者を倒せる数より少ない（<see cref="Mansion.AmmoProblem"/>）。</item>
    /// <item>撃たない操縦役が全ての検証のシードで、一発も撃たずに脱出する（題材固有「弾切れでも進行可能な経路あり」の動的な確かめ）。</item>
    /// <item>撃つ操縦役が検証のシードの半分以上で脱出し、弾を撃つ（戦う道も成り立つ）。</item>
    /// <item>どちらも、扉にかかった体で閉まらなかったとき以外に操作を拒否されない。</item>
    /// </list>
    /// </summary>
    public static class Playability
    {
        /// <summary>ビルド前の検証で回すシード（数値の測定に使った 100〜119 とは分ける。071）。</summary>
        public static readonly int[] CheckSeeds = { 201, 202, 203, 204, 205, 206 };

        /// <summary>1 試合の Tick の上限（制限時間の分と、決着した Tick の分）。</summary>
        private const int TickGuard = 60 * 60 * 60;

        /// <summary>Flow を通して、操縦役に 1 試合を遊ばせる（タイトル → 操作説明 → 試合 → 結果）。</summary>
        public static PlayResult Play(HorrorConfig config, Func<Mansion>? createMansion, SurvivorStyle style, int seed)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            var flow = new HorrorFlow(config, seed, createMansion);
            var pilot = new Survivor(style, config, seed);
            flow.Pilot = pilot;
            flow.Apply(Intent.Of(IntentKind.Submit, 0));
            flow.Apply(Intent.Of(IntentKind.Submit, 0));
            for (var i = 0; i < TickGuard && flow.Screen == AppScreen.Playing; i++)
            {
                flow.StepTick();
                flow.EndFrame();
            }

            var view = flow.View ?? throw new InvalidOperationException("試合が始まりませんでした。");
            if (flow.Screen != AppScreen.Result) { throw new InvalidOperationException($"シード {seed} の試合が {TickGuard} Tick で終わりませんでした。"); }
            var refusals = 0;
            foreach (var pair in pilot.Refusals)
            {
                if (pair.Key != nameof(Notice.Blocked)) { refusals += pair.Value; }
            }

            return new PlayResult(seed, style, view.Status, view.Ticks, view.Health, view.Ledger, view.Magazine + view.Reserve, refusals);
        }

        /// <summary>遊べない理由の一覧（遊べるなら空）。</summary>
        public static IReadOnlyList<string> Problems(HorrorConfig config, Func<Mansion>? createMansion = null)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            var problems = new List<string>();
            try
            {
                config.Validate();
            }
            catch (ArgumentException e)
            {
                problems.Add("設定：" + e.Message);
                return problems;
            }

            var mansion = (createMansion ?? Mansion.Manor)();
            var ammo = mansion.AmmoProblem(config);
            if (ammo != null) { problems.Add(ammo); }

            var fighterWins = 0;
            var fighterShots = 0;
            foreach (var seed in CheckSeeds)
            {
                var evade = Play(config, createMansion, SurvivorStyle.Evade, seed);
                if (evade.Status != MatchStatus.Escaped) { problems.Add($"撃たない操縦役が脱出できません：{evade}"); }
                if (evade.Ledger.ShotsFired != 0) { problems.Add($"撃たない操縦役が撃ちました：{evade}"); }
                if (evade.Refusals != 0) { problems.Add($"撃たない操縦役の操作が拒否されました：{evade}"); }

                var fight = Play(config, createMansion, SurvivorStyle.Fight, seed);
                if (fight.Status == MatchStatus.Escaped) { fighterWins++; }
                fighterShots += fight.Ledger.ShotsFired;
                if (fight.Refusals != 0) { problems.Add($"撃つ操縦役の操作が拒否されました：{fight}"); }
            }

            if (fighterWins * 2 < CheckSeeds.Length) { problems.Add($"撃つ操縦役が {CheckSeeds.Length} 試合中 {fighterWins} 試合しか脱出できません。"); }
            if (fighterShots == 0) { problems.Add("撃つ操縦役が一発も撃ちません（戦う場面がありません）。"); }
            return problems;
        }
    }
}
