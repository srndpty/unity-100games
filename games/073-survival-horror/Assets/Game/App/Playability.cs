using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    /// <summary>操縦役に 1 試合を遊ばせた結果。</summary>
    public readonly struct PlayResult
    {
        public PlayResult(int seed, SurvivorStyle style, MatchStatus status, long ticks, int health, ResourceLedger ledger, int ammoLeft, int refusals, int @checked, int @unchecked)
        {
            Checked = @checked;
            Unchecked = @unchecked;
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

        /// <summary>結果を照合した操作の数。</summary>
        public int Checked { get; }

        /// <summary>送ったが照合しなかった操作の数（0 であること）。</summary>
        public int Unchecked { get; }

        public override string ToString() =>
            $"シード {Seed} {Style}：{Status} {Ticks} Tick 体力 {Health} 撃った {Ledger.ShotsFired} 当てた {Ledger.Hits} 倒した {Ledger.Kills} 怯ませた {Ledger.StalkerStuns} 被ダメージ {Ledger.DamageTaken} 残りの弾 {AmmoLeft} 照合 {Checked} 拒否 {Refusals} 未照合 {Unchecked}";
    }

    /// <summary>
    /// 製品の設定が遊べるかの検証（ビルド前、061）。Core の検証は負例のテストのために遊べない設定も通すので、ここで確かめる。
    /// 操縦役は Flow を通して（人と同じ入力の経路で）遊ぶ（072）。
    /// <list type="bullet">
    /// <item>弾は全ての徘徊者を倒せる数より少ない（<see cref="Mansion.AmmoProblem"/>）。</item>
    /// <item>撃たない操縦役が全ての検証のシードで、一発も撃たずに脱出する（題材固有「弾切れでも進行可能な経路あり」の動的な確かめ）。</item>
    /// <item>
    /// 撃つ操縦役が検証のシードの半分以上で脱出し、合わせて弾を撃って当て、徘徊者を倒すか追跡者を怯ませる。
    /// 当てた試合のうち 1 つ以上で脱出する（戦っても逃げ切れる。戦う道が逃げる道と同じでないことも見る）。
    /// </item>
    /// <item>どちらも、扉にかかった体で閉まらなかったとき以外に操作を拒否されず、送った操作を全て照合する（試合が終わった Tick の操作も、073）。</item>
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

            // 試合が終わった Tick に送った操作は、次の入力がないので照合されずに残る。結果を数える前に照合する。
            pilot.Finish(view);
            var refusals = 0;
            foreach (var pair in pilot.Refusals)
            {
                if (pair.Key != nameof(Notice.Blocked)) { refusals += pair.Value; }
            }

            return new PlayResult(seed, style, view.Status, view.Ticks, view.Health, view.Ledger, view.Magazine + view.Reserve, refusals, pilot.Checked, pilot.Unchecked);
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
            var fighterHits = 0;
            var fighterEffects = 0;
            var foughtWins = 0;
            foreach (var seed in CheckSeeds)
            {
                var evade = Play(config, createMansion, SurvivorStyle.Evade, seed);
                if (evade.Status != MatchStatus.Escaped) { problems.Add($"撃たない操縦役が脱出できません：{evade}"); }
                if (evade.Ledger.ShotsFired != 0) { problems.Add($"撃たない操縦役が撃ちました：{evade}"); }
                if (evade.Refusals != 0) { problems.Add($"撃たない操縦役の操作が拒否されました：{evade}"); }
                if (evade.Unchecked != 0) { problems.Add($"撃たない操縦役の操作に照合していないものがあります：{evade}"); }

                var fight = Play(config, createMansion, SurvivorStyle.Fight, seed);
                if (fight.Status == MatchStatus.Escaped) { fighterWins++; }
                fighterShots += fight.Ledger.ShotsFired;
                fighterHits += fight.Ledger.Hits;
                fighterEffects += fight.Ledger.Kills + fight.Ledger.StalkerStuns;
                if (fight.Ledger.Hits > 0 && fight.Status == MatchStatus.Escaped) { foughtWins++; }
                if (fight.Refusals != 0) { problems.Add($"撃つ操縦役の操作が拒否されました：{fight}"); }
                if (fight.Unchecked != 0) { problems.Add($"撃つ操縦役の操作に照合していないものがあります：{fight}"); }
            }

            if (fighterWins * 2 < CheckSeeds.Length) { problems.Add($"撃つ操縦役が {CheckSeeds.Length} 試合中 {fighterWins} 試合しか脱出できません。"); }
            if (fighterShots == 0) { problems.Add("撃つ操縦役が一発も撃ちません（戦う場面がありません）。"); }
            if (fighterHits == 0) { problems.Add("撃つ操縦役の弾が一発も当たりません。"); }
            if (fighterEffects == 0) { problems.Add("撃つ操縦役が徘徊者を倒さず、追跡者も怯ませません（撃っても効き目がありません）。"); }
            if (foughtWins == 0) { problems.Add("弾を当てた試合で、撃つ操縦役が一度も脱出できません（戦うと逃げ切れません）。"); }
            return problems;
        }
    }
}
