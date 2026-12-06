using System;
using System.Text;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>既定値を決めるための測定（[Explicit]）。介入なしの 1 日の結果と、欲求が 0 になった時間の内訳を出す。</summary>
    public sealed class TuningProbe
    {
        [Test]
        [Explicit("既定値の調整用の測定")]
        public void NoInterventionDays()
        {
            var sb = new StringBuilder();
            var won = 0;
            for (var seed = 1; seed <= 40; seed++)
            {
                var run = new LifeRun(LifeRules.Default, seed);
                while (run.Step()) { }
                if (run.Outcome == DayOutcome.Won) { won++; }
                sb.Append($"シード {seed}: {run.Outcome} 星 {run.Stars} 0 合計 {run.ZeroTicksTotal} 平均 {run.NeedAverage}");
                for (var r = 0; r < run.ResidentCount; r++)
                {
                    var res = run.ResidentAt(r);
                    sb.Append($" | {res.Name} 0[{res.ZeroTicks(NeedKind.Hunger)},{res.ZeroTicks(NeedKind.Energy)},{res.ZeroTicks(NeedKind.Hygiene)},{res.ZeroTicks(NeedKind.Fun)}] 料理 {res.CooksDone} 読 {res.ReadTicks} 目標 {Goals(res)} 終 {res.Action}");
                }

                sb.AppendLine();
            }

            sb.AppendLine($"勝ち {won}/40");
            TestContext.WriteLine(sb.ToString());
        }

        private static string Goals(Resident res)
        {
            var sb = new StringBuilder();
            foreach (var g in res.Goals) { sb.Append(res.IsGoalMet(g) ? 'o' : 'x'); }
            return sb.ToString();
        }

        [Test]
        [Explicit("既定値の調整用の測定")]
        public void Timeline([Values(2, 9)] int seed)
        {
            var run = new LifeRun(LifeRules.Default, seed);
            while (run.Step()) { }
            var sb = new StringBuilder();
            for (var r = 0; r < run.ResidentCount; r++)
            {
                var res = run.ResidentAt(r);
                sb.AppendLine(res.Name);
                foreach (var e in res.Log)
                {
                    var m = run.Rules.StartMinute + (int)e.Tick;
                    sb.AppendLine($"  {m / 60:00}:{m % 60:00} {(e.IsEnd ? "終" : "始")} {e.Action} {e.Reason} [{e.NeedAt(NeedKind.Hunger)},{e.NeedAt(NeedKind.Energy)},{e.NeedAt(NeedKind.Hygiene)},{e.NeedAt(NeedKind.Fun)}]");
                }
            }

            TestContext.WriteLine(sb.ToString());
        }
    }
}
