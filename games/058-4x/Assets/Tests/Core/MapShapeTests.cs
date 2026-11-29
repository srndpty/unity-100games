using Game.Core;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>盤の大きさと都市の間の距離・遺跡の数の組み合わせ（レビュー対応）：検証を通る設定では、両方の文明が最初の都市を開始地点に建てられる。</summary>
    public sealed class MapShapeTests
    {
        [Test]
        public void 小さい盤と広い都市の間の距離の組み合わせを拒否する()
        {
            var errors = new GameConfig { Width = 8, Height = 6, CityMinDistance = 6 }.Validate();
            Assert.That(errors, Has.Some.Contains("開始地点どうしの距離"));
            Assert.That(new GameConfig().Validate(), Is.Empty);
        }

        [Test]
        public void 検証を通る全ての組み合わせで地図ができ両方が開始地点に都市を建てられる()
        {
            int accepted = 0, rejected = 0;
            foreach (var w in new[] { 8, 9, 11, 16, 32 })
            {
                foreach (var h in new[] { 6, 8, 10, 20 })
                {
                    for (var d = 2; d <= 6; d++)
                    {
                        foreach (var ruins in new[] { 0, 6, 12 })
                        {
                            var config = new GameConfig { Width = w, Height = h, CityMinDistance = d, Ruins = ruins };
                            if (config.Validate().Count > 0)
                            {
                                rejected++;
                                continue;
                            }

                            accepted++;
                            for (var seed = 1; seed <= 2; seed++)
                            {
                                var m = Match.Create(config, seed);
                                var name = $"{w} × {h}・距離 {d}・遺跡 {ruins}・シード {seed}";
                                var ruinCount = 0;
                                for (var t = 0; t < m.Board.Count; t++) { ruinCount += m.HasRuin(t) ? 1 : 0; }
                                Assert.That(ruinCount, Is.EqualTo(ruins), name);
                                for (var civ = 0; civ < Match.CivCount; civ++)
                                {
                                    Unit? settler = null;
                                    foreach (var u in m.Units) { settler ??= u.Owner == civ && u.Kind == Item.Settler ? u : null; }
                                    Assert.That(m.Found(civ, settler!.Id), Is.EqualTo(Rejection.None), $"{name}・文明 {civ}");
                                    Assert.That(m.EndTurn(civ), Is.EqualTo(Rejection.None));
                                }
                            }
                        }
                    }
                }
            }

            Assert.That(accepted, Is.GreaterThan(100));
            Assert.That(rejected, Is.GreaterThan(0));
        }
    }
}
