using System;
using Game.Core;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>予測用の複製（盤だけを本番と同じ処理で進める）と、盤だけのハッシュ。</summary>
    public sealed class ForecastTests
    {
        private static Match Open() => Lab.Map(Lab.Config(),
            "#########",
            "#0.....1#",
            "#.#.#.#.#",
            "#2.....3#",
            "#########");

        [Test]
        public void 予測用の複製は盤だけを進め人物とTickと決着を変えない()
        {
            var match = Open();
            match.AddBomb(0, 1, 3, 2, 1);
            match.Step(Lab.Idle());
            var forecast = match.Forecast();
            Assert.That(forecast.IsForecast, Is.True);
            forecast.AdvanceBoard();
            Assert.That(forecast.Tick, Is.EqualTo(1), "Tick は進めない");
            Assert.That(forecast.Arena.IsBurning(Lab.Cell(forecast, 1, 3)), Is.True, "導火線は本番どおり 2 Step 目に尽きる");
            Assert.That(forecast.Fighters[0].Alive, Is.True, "炎の上でも倒れない");
            Assert.That(forecast.IsOver, Is.False);
            Assert.That(match.Arena.IsBurning(Lab.Cell(match, 1, 3)), Is.False, "元の試合は変わらない");
        }

        [Test]
        public void 予測用の複製には始めた後でも爆弾を足せるがStepは使えない()
        {
            var match = Open();
            match.Step(Lab.Idle());
            Assert.Throws<InvalidOperationException>(() => match.AddBomb(0, 3, 3, 10, 1));
            Assert.Throws<InvalidOperationException>(() => match.AdvanceBoard(), "本番の試合は盤だけを進められない");
            var forecast = match.Forecast();
            Assert.DoesNotThrow(() => forecast.AddBomb(0, 3, 3, 10, 1));
            Assert.Throws<InvalidOperationException>(() => forecast.Step(Lab.Idle()));
            Assert.That(match.Bombs.Count, Is.Zero);
        }

        [Test]
        public void 予測の盤は人物が動かなければ本番の盤と同じ時刻に同じになる([Range(1, 30)] int seed)
        {
            // 人物は開始の隅で止まったまま。決着しない間、本番と予測の盤のハッシュが毎 Tick 一致する
            var match = Match.Create(Lab.Config(), seed);
            var random = new IntGeometry.SeededRandom(seed * 13);
            for (var i = 0; i < 10; i++)
            {
                var cell = random.Next(match.Arena.CellCount);
                if (match.Arena.TileAt(cell) != Tile.Floor || match.BombAt(cell) != null) { continue; }
                match.AddBomb(random.Next(Match.Seats), match.Arena.Column(cell), match.Arena.Row(cell), 1 + random.Next(120), 1 + random.Next(5));
            }

            var forecast = match.Forecast();
            for (var t = 0; t < 300 && !match.IsOver; t++)
            {
                match.Step(Lab.Idle());
                forecast.AdvanceBoard();
                if (match.IsOver) { break; }
                Assert.That(forecast.BoardHash(), Is.EqualTo(match.BoardHash()), $"Tick {match.Tick}");
            }
        }

        [Test]
        public void 盤のハッシュは人物を含めず指定した爆弾を数えない()
        {
            var a = Open();
            var b = Open();
            a.Step(Lab.Only(0, Dir.Right));
            Assert.That(a.BoardHash(), Is.EqualTo(b.BoardHash()), "人物の位置は含めない");
            var bomb = a.Forecast().AddBomb(0, 3, 3, 10, 1);
            var c = a.Forecast();
            var extra = c.AddBomb(0, 3, 3, 10, 1);
            Assert.That(c.BoardHash(), Is.Not.EqualTo(a.BoardHash()));
            Assert.That(c.BoardHash(extra.Id), Is.EqualTo(a.BoardHash()), "仮定の爆弾は数えない");
            Assert.That(bomb.Id, Is.EqualTo(extra.Id));
        }
    }
}
