using System;
using System.Linq;
using System.Reflection;
using IntGeometry;
using NUnit.Framework;
using static Game.Core.Tests.Lab;

namespace Game.Core.Tests
{
    /// <summary>コードレビュー（2026-12-02）への対応の回帰テスト。</summary>
    public sealed class ReviewTests
    {
        private static int Index(int x) => CityRules.Index(x, EntranceY + 1);

        private static int[] D(params int[] demand) => demand;

        /// <summary>成長・衰退とも 100%、衰退は需要からだけ起きる規則の Starter（住宅 x 1〜4・商業 5〜6・工業 7〜8）。</summary>
        private static CityRun City(Action<CityConfig>? tweak = null) => Starter(Eager(c =>
        {
            c.DeclinePercent = 100;
            tweak?.Invoke(c);
        }));

        private static int Levels(CityRun run, int from, int to) => Enumerable.Range(from, to - from + 1).Sum(x => run.Tile(x, EntranceY + 1).Level);

        // ---- P2-1：成長と衰退の予算を分ける ----

        [TestCase(1, 1)]
        [TestCase(39, 1)]
        [TestCase(40, 1)]
        [TestCase(41, 2)]
        [TestCase(80, 2)]
        [TestCase(81, 3)]
        [TestCase(0, 0)]
        public void PositiveDemandGrowsCeilingTimesAndNeverDeclines(int demand, int growths)
        {
            var run = City();
            for (var x = 1; x <= 4; x++) { run.SetLevel(Index(x), 1); }
            run.Grow(D(demand, 0, 0), RandomSeries.Derive(1, 0, 2));
            Assert.That(Levels(run, 1, 4), Is.EqualTo(4 + growths), $"需要 {demand}：⌈{demand} ÷ 40⌉ 回育つ");
            Assert.That(run.Counters.Declines, Is.Zero, "正の需要では衰えない（育った分で衰退の予算が生まれない）");
        }

        [TestCase(-1, 1)]
        [TestCase(-39, 1)]
        [TestCase(-40, 1)]
        [TestCase(-41, 2)]
        [TestCase(0, 0)]
        public void NegativeDemandDeclinesCeilingTimesAndNeverGrows(int demand, int declines)
        {
            var run = City();
            for (var x = 1; x <= 4; x++) { run.SetLevel(Index(x), 2); }
            run.Grow(D(demand, 0, 0), RandomSeries.Derive(1, 0, 2));
            Assert.That(Levels(run, 1, 4), Is.EqualTo(8 - declines), $"需要 {demand}");
            Assert.That(run.Counters.Growths, Is.Zero, "負の需要では育たない（衰えた分で成長の予算が生まれない）");
        }

        [Test]
        public void FullyGrownZonesDoNotDeclineOnPositiveDemand()
        {
            var run = City();
            for (var x = 1; x <= 4; x++) { run.SetLevel(Index(x), CityConfig.Levels - 1); }
            run.Grow(D(20, 0, 0), RandomSeries.Derive(1, 0, 2));
            Assert.That(Levels(run, 1, 4), Is.EqualTo(4 * (CityConfig.Levels - 1)));
        }

        // ---- P2-2：条件を欠く区画の衰退と、需要による衰退は重ねない ----

        [Test]
        public void InfrastructureDecayIsExclusiveAndKeepsDeclineBudget()
        {
            // 容量 7：最も遠い工業（x 8）だけが停電
            foreach (var decay in new[] { 0, 100 })
            {
                var run = City(c =>
                {
                    c.PlantCapacity = 7;
                    c.DecayPercent = decay;
                });
                Assert.That(run.Connectivity.Powered(Index(8)), Is.False);
                Assert.That(run.Connectivity.Powered(Index(7)), Is.True);
                run.SetLevel(Index(7), 2);
                run.SetLevel(Index(8), 2);
                run.Grow(D(0, 0, -1), RandomSeries.Derive(1, 0, 2));
                Assert.That(run.Tile(8, EntranceY + 1).Level, Is.EqualTo(decay == 100 ? 1 : 2), $"衰退 {decay}%：停電の区画は需要に関係なく衰退の確率だけで衰える");
                Assert.That(run.Tile(7, EntranceY + 1).Level, Is.EqualTo(1), $"衰退 {decay}%：停電の衰えは需要の予算を使わないので、通電の区画が需要で衰える");
            }
        }

        // ---- P2-3：接続を外から作り直せない ----

        [Test]
        public void ConnectivityCannotBeRecomputedFromOutside()
        {
            Assert.That(typeof(Connectivity).GetMethod("Compute", BindingFlags.Public | BindingFlags.Instance), Is.Null);
            Assert.That(typeof(Connectivity).GetMethods(BindingFlags.Public | BindingFlags.Instance).Where(m => m.ReturnType == typeof(void) && m.DeclaringType == typeof(Connectivity)), Is.Empty, "公開の口は読むだけ");
        }

        // ---- P2-4：古い見積もりで受付を確かめられない ----

        [Test]
        public void CanBuildAlwaysUsesCurrentMap()
        {
            var run = new CityRun(Rules(), 1);
            var p = P(2, 2);
            Assert.That(typeof(CityRun).GetMethod("Check", BindingFlags.Public | BindingFlags.Instance), Is.Null, "見積もりを受け取る受付は公開しない");
            Assert.That(run.CanBuild(BuildTool.Residential, p, p), Is.EqualTo(Outcome.Ok));
            Ok(run.Build(BuildTool.Industrial, p, p));
            Assert.That(run.CanBuild(BuildTool.Residential, p, p), Is.EqualTo(Outcome.Fail(Reject.NothingToBuild)), "工業の上に住宅は建てられない");
        }

        [Test]
        public void LastBuiltRecordsPlacedTiles()
        {
            var run = new CityRun(Rules(), 1);
            Ok(run.Build(BuildTool.Road, P(3, 3), P(6, 3)));
            Ok(run.Build(BuildTool.Residential, P(3, 2), P(6, 4)));
            Assert.That(run.LastBuilt!.Tiles.Count, Is.EqualTo(8), "道路の 4 マスは飛ばす");
            Assert.That(run.LastBuilt.Cost, Is.EqualTo(8 * run.Rules.ZoneCost));
            var before = run.LastBuilt;
            Assert.That(run.Build(BuildTool.Residential, P(3, 2), P(6, 4)).Accepted, Is.False);
            Assert.That(run.LastBuilt, Is.SameAs(before), "拒否は記録を変えない");
        }

        // ---- P2-5：マスごとの税は今ある区画の分 ----

        [Test]
        public void TaxOfIsForExistingZonesOnly()
        {
            var run = City();
            Months(run, 3);
            var month = run.History[run.History.Count - 1];
            var sum = Enumerable.Range(0, CityConfig.Width * CityConfig.Height).Sum(run.TaxOf);
            Assert.That(sum, Is.EqualTo(month.Tax), "月の境目の直後は一致");
            Ok(run.Build(BuildTool.Bulldoze, P(1, EntranceY + 1), P(1, EntranceY + 1)));
            Assert.That(run.TaxOf(Index(1)), Is.Zero, "撤去した区画は 0");
            Assert.That(run.History[run.History.Count - 1].Tax, Is.EqualTo(month.Tax), "月報は変わらない");
        }

        // ---- P3 ----

        [Test]
        public void PathHelpersRejectOutsidePoints()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => CityRun.LinePath(P(-1, 0), P(3, 3)).ToArray());
            Assert.Throws<ArgumentOutOfRangeException>(() => CityRun.RectTiles(P(0, 0), P(CityConfig.Width, 0)).ToArray());
        }

        [Test]
        public void DefaultLayoutCannotBeChanged()
        {
            var layout = CityConfig.DefaultLayout;
            Assert.That(layout, Is.Not.InstanceOf<string[]>(), "配列のまま公開しない");
            var c = new CityConfig();
            c.Layout[0] = new string('~', CityConfig.Width);
            Assert.That(CityConfig.DefaultLayout[0], Is.Not.EqualTo(c.Layout[0]), "設定の写しを変えても既定のマップは変わらない");
        }
    }
}
