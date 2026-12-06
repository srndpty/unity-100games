using System.Text;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>既定値を決めるための測定（[Explicit]）。介入なしと操縦役の方針の結果を、調整用のシード 1〜40 で比べる。</summary>
    public sealed class PlayabilityProbe
    {
        [Test]
        [Explicit("既定値の調整用の測定")]
        public void CompareCareAndNoCare()
        {
            var sb = new StringBuilder();
            int plainWon = 0, careWon = 0, careStars = 0, plainStars = 0;
            for (var seed = 1; seed <= 40; seed++)
            {
                var plain = Playability.Simulate(LifeRules.Default, seed, careful: false, out _);
                var care = Playability.Simulate(LifeRules.Default, seed, careful: true, out _);
                if (plain.Outcome == DayOutcome.Won) { plainWon++; }
                if (care.Outcome == DayOutcome.Won) { careWon++; }
                plainStars += plain.Stars;
                careStars += care.Stars;
                sb.AppendLine(plain.ToString());
                sb.AppendLine(care.ToString());
            }

            sb.AppendLine($"介入なし {plainWon}/40 勝（星の計 {plainStars}）・介入 {careWon}/40 勝（星の計 {careStars}）");
            int checkPlain = 0, checkCare = 0;
            foreach (var seed in Playability.CheckSeeds)
            {
                if (Playability.Simulate(LifeRules.Default, seed, careful: false, out _).Outcome == DayOutcome.Won) { checkPlain++; }
                if (Playability.Simulate(LifeRules.Default, seed, careful: true, out _).Outcome == DayOutcome.Won) { checkCare++; }
            }

            sb.AppendLine($"検証のシード：介入なし {checkPlain}/{Playability.CheckSeeds.Length} 勝・介入 {checkCare}/{Playability.CheckSeeds.Length} 勝");

            // 実際の操縦役（Flow を通して人と同じ入力）
            int flowWon = 0, flowClean = 0, flowStars = 0, checkFlow = 0;
            for (var seed = 1; seed <= 40; seed++)
            {
                var care = new Caretaker();
                var run = Playability.PlayWithCaretaker(new LifeConfig(), seed, care).Run!;
                if (run.Outcome == DayOutcome.Won) { flowWon++; }
                if (care.Clean) { flowClean++; }
                flowStars += run.Stars;
            }

            foreach (var seed in Playability.CheckSeeds)
            {
                if (Playability.PlayWithCaretaker(new LifeConfig(), seed, new Caretaker()).Run!.Outcome == DayOutcome.Won) { checkFlow++; }
            }

            sb.AppendLine($"操縦役（Flow）：調整のシード {flowWon}/40 勝（星の計 {flowStars}・照合が全て通った日 {flowClean}/40）・検証のシード {checkFlow}/{Playability.CheckSeeds.Length} 勝");
            TestContext.WriteLine(sb.ToString());
        }
        [Test]
        [Explicit("既定値の調整用の測定")]
        public void CareTimeline([Values(40)] int seed)
        {
            var run = new LifeRun(LifeRules.Default, seed);
            var sb = new StringBuilder();
            while (!run.Finished)
            {
                for (var r = 0; r < run.ResidentCount; r++)
                {
                    if (CarePlan.Next(run, r) is not { } c) { continue; }
                    var what = c.Kind == CommandKind.Queue ? run.Rules.Map.Furniture[c.Value].Kind.ToString() : $"取消 #{c.Value}";
                    sb.AppendLine($"{Clock(run.Minute)} {run.ResidentAt(r).Name} {what} → {run.Apply(c)}");
                }

                run.Step();
            }

            for (var r = 0; r < run.ResidentCount; r++)
            {
                var res = run.ResidentAt(r);
                sb.AppendLine($"{res.Name} 0[{res.ZeroTicks(NeedKind.Hunger)},{res.ZeroTicks(NeedKind.Energy)},{res.ZeroTicks(NeedKind.Hygiene)},{res.ZeroTicks(NeedKind.Fun)}]");
                foreach (var e in res.Log)
                {
                    if (e.Action == ActionKind.Idle) { continue; }
                    sb.AppendLine($"  {Clock(run.Rules.StartMinute + (int)e.Tick)} {(e.IsEnd ? "終" : "始")} {e.Action} {e.Reason} [{e.NeedAt(NeedKind.Hunger)},{e.NeedAt(NeedKind.Energy)},{e.NeedAt(NeedKind.Hygiene)},{e.NeedAt(NeedKind.Fun)}]");
                }
            }

            TestContext.WriteLine(sb.ToString());
        }

        private static string Clock(int minute) => $"{minute / 60:00}:{minute % 60:00}";
    }
}
