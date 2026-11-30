using System;
using System.Linq;
using NUnit.Framework;
using SaveText;

namespace Game.Core.Tests
{
    /// <summary>操作の区切り（種屋を開く・寝る）で Tick の残りを打ち切ること。</summary>
    public sealed class SessionBoundaryTests
    {
        [Test]
        public void OpeningTheShop_EndsTheTick_NoWalkNoLaterCommands()
        {
            var s = Lab.New();
            var (x, y) = Lab.Find(Ground.Shop);
            Lab.GoFace(s, x - 1, y, Dir.Right);
            var tool = s.Tool;
            s.Step((int)Dir.Down, new[] { FarmCommand.Use, FarmCommand.Select(Tool.Can) });
            Assert.That(s.Events.Any(e => e.Kind == EventKind.OpenShop), Is.True);
            Assert.That((s.Farmer.X, s.Farmer.Y, s.Farmer.StepLeft, s.Farmer.Facing), Is.EqualTo((x - 1, y, 0, Dir.Right)), "店を開いた Tick には歩かない");
            Assert.That(s.Tool, Is.EqualTo(tool), "店を開いた後の命令は当てない");
            Assert.That(s.Events.Any(e => e.Kind == EventKind.ToolChanged), Is.False);
        }

        [Test]
        public void Sleeping_EndsTheTick_TheMorningStartsStill()
        {
            var s = Lab.New();
            Lab.GoFace(s, DayScheduler.Wake.X, DayScheduler.Wake.Y, Dir.Up);
            s.Step((int)Dir.Right, new[] { FarmCommand.Use, FarmCommand.Select(Tool.Can), FarmCommand.Use });
            Assert.That(s.Day, Is.EqualTo(2));
            Assert.That((s.Farmer.X, s.Farmer.Y, s.Farmer.StepLeft, s.Farmer.Facing), Is.EqualTo((DayScheduler.Wake.X, DayScheduler.Wake.Y, 0, Dir.Down)), "朝は寝床の前で止まっている");
            Assert.That(s.Tool, Is.EqualTo(Tool.Hoe));
            Assert.That(s.Events.Count(e => e.Kind == EventKind.Slept), Is.EqualTo(1));
            Assert.That(s.Events.Any(e => e.Kind == EventKind.Rejected), Is.False, "寝た後の命令は翌朝に当てない");
        }

        [Test]
        public void QueuedUseThatOpensTheShop_AlsoEndsTheTick()
        {
            var s = Lab.New();
            var (x, y) = Lab.Find(Ground.Shop);
            Lab.GoFace(s, x - 2, y, Dir.Right);
            s.Step((int)Dir.Right);
            s.Step((int)Dir.Right, new[] { FarmCommand.Use });
            for (int i = 0; i < s.Rules.StepTicks - 1; i++)
            {
                s.Step((int)Dir.Right);
                Assert.That(s.Events.Any(e => e.Kind == EventKind.OpenShop), Is.EqualTo(s.Farmer.StepLeft == 0 && i == s.Rules.StepTicks - 2));
            }

            Assert.That((s.Farmer.X, s.Farmer.StepLeft), Is.EqualTo((x - 1, 0)), "着いて店を開いたので、押し続けていても次の 1 歩へ進まない");
        }

        [Test]
        public void ToolAndUse_InTheSameTick_StillApplyInOrder()
        {
            var s = Lab.New();
            Lab.FacePlot(s, 9, 3);
            s.Step(Farmer.NoDir, new[] { FarmCommand.Select(Tool.Can), FarmCommand.Select(Tool.Hoe), FarmCommand.Use });
            Assert.That(s.PlotAt(9, 3).Tilled, Is.True);
        }
    }

    /// <summary>チェックサムを通る、意味の合わないセーブの拒否（帳簿と所持金・成長の履歴・Tick の上限）。</summary>
    public sealed class SaveConsistencyTests
    {
        private static string Body(string text) => text.Substring(0, text.IndexOf("checksum=", StringComparison.Ordinal));

        private static string Resigned(string text, string key, string replacement)
        {
            var lines = Body(text).Split('\n').ToList();
            var i = lines.FindIndex(l => l.StartsWith(key + "=", StringComparison.Ordinal));
            Assert.That(i, Is.GreaterThanOrEqualTo(0), key);
            lines[i] = key + "=" + replacement;
            return SaveLines.Sign(string.Join("\n", lines));
        }

        private static string Value(string text, string key) =>
            Body(text).Split('\n').First(l => l.StartsWith(key + "=", StringComparison.Ordinal)).Substring(key.Length + 1);

        private static FarmState Day(int day, FarmConfig? config = null, int seed = 5)
        {
            var s = Lab.New(seed, config);
            Script.Play(s, 42, stopAtDay: day);
            Assert.That(s.Day, Is.EqualTo(day));
            return s;
        }

        private static void Rejected(FarmRules rules, string text, string because)
        {
            Assert.That(FarmSaveCodec.TryDecode(rules, text, out var r, out var error), Is.False);
            Assert.That(r, Is.Null);
            StringAssert.Contains(because, error!.Message);
        }

        [Test]
        public void MoneyThatDoesNotMatchTheLedger_IsRejected()
        {
            var s = Day(4);
            var text = FarmSaveCodec.Encode(s);
            Rejected(s.Rules, Resigned(text, "money", SaveLines.Num(s.Money + 1)), "帳簿");
            Rejected(s.Rules, Resigned(text, "money", SaveLines.Num(900)), "帳簿");

            // 1 日目に 100 の種代を払い、売上 0 のまま 2 日目に 900 は持てない
            var cost = Value(text, "seedCost").Split(',');
            cost[0] = SaveLines.Num(s.Rules.StartMoney + 1);
            Rejected(s.Rules, Resigned(text, "seedCost", string.Join(",", cost)), "種代");
        }

        [Test]
        public void MoneyCappedAtTheLimit_StillMatchesTheLedger()
        {
            var config = Lab.Dry();
            config.StartMoney = (int)FarmConfig.MaxMoney - 1;
            config.GoalMoney = (int)FarmConfig.MaxMoney;
            var s = Lab.New(1, config);
            Lab.Sow(s, 8, 2, 0);
            Lab.Must(Lab.Sleep(s));
            Lab.Must(Lab.Do(s, 8, 2, Tool.Can));
            Lab.Must(Lab.Sleep(s));
            Lab.Must(Lab.Do(s, 8, 2, Tool.Hoe));
            Lab.Must(Lab.Ship(s));
            Lab.Must(Lab.Sleep(s));
            Assert.That(s.Money, Is.EqualTo(FarmConfig.MaxMoney), "売上を足して上限で切り詰めた");
            Assert.That(s.TotalSales, Is.GreaterThan(0));
            Assert.That(FarmSaveCodec.TryDecode(s.Rules, FarmSaveCodec.Encode(s), out var loaded, out var error), Is.True, error?.ToString());
            Assert.That(loaded!.Hash(), Is.EqualTo(s.Hash()));
        }

        [Test]
        public void GrowthBeyondTheLastGrownDay_IsRejected()
        {
            var s = Day(6);
            var text = FarmSaveCodec.Encode(s);

            // 6 日目に「4 回育って最後に育ったのは 2 日目」（作物 4 = メロン、実るまで 5 夜）
            Rejected(s.Rules, Resigned(text, "plot.8.2", "1,0,4,4,0,2"), "最後に育った日");
        }

        [Test]
        public void TickAtTheUpperBound_IsRejected()
        {
            var s = Day(4);
            var text = FarmSaveCodec.Encode(s);
            Assert.That(FarmSaveCodec.TryDecode(s.Rules, Resigned(text, "tick", SaveLines.Num(FarmSaveCodec.MaxTick)), out _, out var ok), Is.True, ok?.ToString());
            Rejected(s.Rules, Resigned(text, "tick", SaveLines.Num(FarmSaveCodec.MaxTick + 1)), "Tick");
            Rejected(s.Rules, Resigned(text, "tick", SaveLines.Num(long.MaxValue)), "Tick");
        }
    }
}
