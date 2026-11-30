using IntGeometry;
using NUnit.Framework;
using TileMotion;

namespace Game.Core.Tests
{
    /// <summary>移動・向き・再現性・複製・設定の検証。</summary>
    public sealed class ShiftTests
    {
        [Test]
        public void ChefsStopAtCountersAndNeverOverlap()
        {
            var s = Lab.Create();
            for (var i = 0; i < 300; i++) { s.Step(new ChefInput(0, 1, false, false), new ChefInput(0, 1, false, false)); }
            Assert.That(s.Chefs[0].Body.Top, Is.EqualTo(8 * Units.Tile), "上の台の手前で止まる");

            // 1P が右へ、2P が左へ歩いてぶつかる
            for (var i = 0; i < 300; i++)
            {
                s.Step(new ChefInput(1, 0, false, false), new ChefInput(-1, 0, false, false));
                Assert.That(s.Chefs[0].Body.Overlaps(s.Chefs[1].Body), Is.False);
            }

            Assert.That(s.Chefs[0].Body.Right, Is.EqualTo(s.Chefs[1].Body.Left), "触れたところで止まる");
        }

        [Test]
        public void DiagonalSpeedIsScaled()
        {
            var c = Lab.Config();
            var s = Lab.Create(1, c);
            var before = s.Chefs[0].Body;
            Lab.Step(s, 0, new ChefInput(1, -1, false, false));
            var after = s.Chefs[0].Body;
            var d = c.ChefSpeed * 181 / 256;
            Assert.That(after.X - before.X, Is.EqualTo(d));
            Assert.That(after.Y - before.Y, Is.EqualTo(-d));
            Assert.That(s.Chefs[0].FaceX, Is.EqualTo(1));
            Assert.That(s.Chefs[0].FaceY, Is.EqualTo(-1));
            Lab.Step(s, 0, ChefInput.None);
            Assert.That(s.Chefs[0].FaceX, Is.EqualTo(1), "止まっても向きは残る");
        }

        [Test]
        public void DiagonalFacingPicksTheCloserEdgeFirst()
        {
            var s = Lab.Create();
            // 左上の角（まな板と上の行の台の近く）へ
            for (var i = 0; i < 400; i++) { Lab.Step(s, 0, new ChefInput(-1, 1, false, false)); }
            Assert.That(s.CellOf(0), Is.EqualTo(new Vec(1, 7)));
            // 左も上も台に接していて、左上を向く。左（列 0・行 7 の作業台）と上（列 1・行 8 の箱）は等距離なので左が先
            Assert.That(s.TargetStation(0), Is.EqualTo(Lab.At(s, 0, 7)));
        }

        [Test]
        public void NoStationAheadIsRefusedWithoutChange()
        {
            var s = Lab.Create();
            var control = s.Clone();
            Lab.Step(control, 0, ChefInput.None);
            Assert.That(Lab.Press(s, 0), Is.EqualTo(Refusal.NoStation));
            Assert.That(s.StateHash(), Is.EqualTo(control.StateHash()));
        }

        [Test]
        public void SameSeedAndInputsGiveTheSameHash()
        {
            uint Run(int seed)
            {
                var s = Lab.Create(seed);
                var r = new RandomSeries(seed);
                while (!s.IsOver) { s.Step(Lab.RandomInput(r), Lab.RandomInput(r)); }
                return s.StateHash();
            }

            Assert.That(Run(11), Is.EqualTo(Run(11)));
            Assert.That(Run(11), Is.Not.EqualTo(Run(12)));
        }

        [Test]
        public void FinalHashOfARandomShiftIsFixed()
        {
            // 整数だけで書いているので .NET と Mono で一致する
            var s = Lab.Create(2026);
            var r = new RandomSeries(2026);
            while (!s.IsOver) { s.Step(Lab.RandomInput(r), Lab.RandomInput(r)); }
            Assert.That(s.StateHash(), Is.EqualTo(3092512458u));
        }

        [Test]
        public void CloneIsIndependentAndContinuesIdentically()
        {
            var s = Lab.Create(5);
            var r = new RandomSeries(5);
            for (var i = 0; i < 3000; i++) { s.Step(Lab.RandomInput(r), Lab.RandomInput(r)); }
            var copy = s.Clone();
            Assert.That(copy.StateHash(), Is.EqualTo(s.StateHash()));
            var hash = s.StateHash();
            var r2 = new RandomSeries(77);
            for (var i = 0; i < 500; i++) { copy.Step(Lab.RandomInput(r2), Lab.RandomInput(r2)); }
            Assert.That(s.StateHash(), Is.EqualTo(hash), "複製を進めても元は変わらない");

            var a = s.Clone();
            var b = s.Clone();
            var ra = new RandomSeries(9);
            var rb = new RandomSeries(9);
            for (var i = 0; i < 2000; i++)
            {
                a.Step(Lab.RandomInput(ra), Lab.RandomInput(ra));
                b.Step(Lab.RandomInput(rb), Lab.RandomInput(rb));
            }

            Assert.That(a.StateHash(), Is.EqualTo(b.StateHash()));
        }

        [Test]
        public void HashSeesHeldItemsProgressAndWorker()
        {
            var a = Lab.Create();
            Lab.Use(a, 0, Lab.Crate(a, DefaultMenu.Tomato));
            var b = Lab.Create();
            Lab.Use(b, 0, Lab.Crate(b, DefaultMenu.Greens));
            Lab.Wait(a, System.Math.Max(0, b.Tick - a.Tick));
            Lab.Wait(b, System.Math.Max(0, a.Tick - b.Tick));
            Assert.That(a.Tick, Is.EqualTo(b.Tick));
            Assert.That(a.StateHash(), Is.Not.EqualTo(b.StateHash()), "持っている物の違い");

            var c = Lab.Create(3);
            var d = Lab.Create(4);
            Assert.That(c.StateHash(), Is.Not.EqualTo(d.StateHash()), "シードの違い");
        }

        [Test]
        public void ConfigIsCopiedAndCannotBeChangedFromOutside()
        {
            var c = Lab.Config();
            var s = Lab.Create(1, c);
            var hash = s.StateHash();
            c.ChopTicks = 1;
            s.Config.ChopTicks = 2;
            Assert.That(s.StateHash(), Is.EqualTo(hash));
            Assert.That(s.Book.Next(s.Book.Node(DefaultMenu.Tomato))!.Value.Ticks, Is.EqualTo(new ShiftConfig().ChopTicks));
        }

        [Test]
        public void DefaultConfigIsValid()
        {
            Assert.That(new ShiftConfig().Validate(), Is.Empty);
        }

        [Test]
        public void ConfigRejectsOutOfRangeValuesWithReasons()
        {
            void Expect(System.Action<ShiftConfig> change, string text)
            {
                var c = new ShiftConfig();
                change(c);
                var errors = c.Validate();
                Assert.That(errors, Has.Some.Contains(text));
                Assert.That(() => Shift.Create(c, 1), Throws.ArgumentException);
            }

            Expect(c => c.DurationTicks = 0, nameof(ShiftConfig.DurationTicks));
            Expect(c => c.ChefSpeed = 0, nameof(ShiftConfig.ChefSpeed));
            Expect(c => c.ChefSize = 256, nameof(ShiftConfig.ChefSize));
            Expect(c => c.ChopTicks = 0, nameof(ShiftConfig.ChopTicks));
            Expect(c => c.BurnTicks = -1, nameof(ShiftConfig.BurnTicks));
            Expect(c => c.MaxOrders = 0, nameof(ShiftConfig.MaxOrders));
            Expect(c => c.MaxOrders = 7, nameof(ShiftConfig.MaxOrders));
            Expect(c => c.OrderLifetimeTicks = 0, nameof(ShiftConfig.OrderLifetimeTicks));
            Expect(c => c.TwoStarScore = c.TargetScore, "星の得点");
            Expect(c => c.ThreeStarScore = c.TwoStarScore, "星の得点");
            Expect(c => c.DonPoints = 10_000, nameof(ShiftConfig.DonPoints));
            Expect(c =>
            {
                c.ChefSize = 64;
                c.ChefSpeed = 64;
            }, "すり抜けない");
            Expect(c =>
            {
                c.OrderIntervalTicks = 1;
                c.DurationTicks = 30 * 60 * ShiftConfig.TickRate;
                c.FishPoints = 9999;
            }, "得点の上限");
        }

        [Test]
        public void ConfigBoundariesAreAccepted()
        {
            var c = new ShiftConfig
            {
                ChefSize = 64,
                ChefSpeed = 63,
                MaxOrders = 6,
                ChopTicks = 1,
                DurationTicks = ShiftConfig.TickRate,
            };
            Assert.That(c.Validate(), Is.Empty);
            var s = Shift.Create(c, 1);
            Lab.Wait(s, ShiftConfig.TickRate);
            Assert.That(s.IsOver, Is.True);
        }
    }
}
