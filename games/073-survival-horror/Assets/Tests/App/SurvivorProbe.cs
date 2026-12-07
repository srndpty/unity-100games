using System;
using System.Text;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>数値を決めるための測定（[Explicit]、手で流す）。両方の操縦役の勝率・残り時間・弾の収支をシードごとに出す。</summary>
    [Explicit]
    public sealed class SurvivorProbe
    {
        [Test]
        public void Measure([Values(SurvivorStyle.Evade, SurvivorStyle.Fight)] SurvivorStyle style)
        {
            var config = new HorrorConfig();
            var text = new StringBuilder();
            var wins = 0;
            const int seeds = 20;
            for (var seed = 100; seed < 100 + seeds; seed++)
            {
                var (run, pilot) = AppKit.Play(config, style, seed);
                var ledger = run.View.Ledger;
                if (run.Status == MatchStatus.Escaped) { wins++; }
                text.AppendLine($"{seed} {run.Status} t={run.Ticks} hp={run.View.Health} herbs={ledger.HerbsUsed}/{ledger.HerbsPicked} ammo+{ledger.AmmoPicked} shot={ledger.ShotsFired} hit={ledger.Hits} kill={ledger.Kills} stun={ledger.StalkerStuns} dmg={ledger.DamageTaken} left={run.View.Magazine + run.View.Reserve} shut={pilot.DoorsShut} nudge={pilot.Nudges} refused={string.Join(",", pilot.Refusals)}");
            }

            TestContext.Out.WriteLine($"{style}: {wins}/{seeds}");
            TestContext.Out.WriteLine(text.ToString());
        }
    }
}
