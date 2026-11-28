using Game.Core;
using NUnit.Framework;
using TileMotion;

namespace Game.Core.Tests
{
    /// <summary>連続移動・角の補助・爆弾の通過の印。</summary>
    public sealed class MotionTests
    {
        // 行 1 は通路、(2,2) が柱。(1,2) と (3,2) は上へ抜けられる。1・2 は決着させないために置く
        private static readonly string[] _corner =
        {
            "#####",
            "#2.1#",
            "#.#.#",
            "#0..#",
            "#####",
        };

        private static Match CornerMatch() => Lab.Map(Lab.Config(), _corner);

        private static Fighter Zero(Match match) => match.Fighters[0];

        [Test]
        public void 速さの分だけ進み壁の手前で止まる()
        {
            var match = CornerMatch();
            match.Step(Lab.Only(0, Dir.Right));
            Assert.That(Zero(match).Body.X, Is.EqualTo(Units.Tile + 15));
            Lab.Run(match, 100, Lab.Only(0, Dir.Right));
            Assert.That(Zero(match).Body.X, Is.EqualTo(3 * Units.Tile), "右の外周の手前");
            Assert.That(Zero(match).Column, Is.EqualTo(3));
        }

        [Test]
        public void ずれが閾値以下なら角の補助で通路の中心へ寄せてから曲がる()
        {
            var match = CornerMatch();
            Lab.Run(match, 2, Lab.Only(0, Dir.Right));
            Assert.That(Zero(match).Body.X, Is.EqualTo(Units.Tile + 30));

            match.Step(Lab.Only(0, Dir.Up));
            Assert.That(Zero(match).Body.X, Is.EqualTo(Units.Tile + 15), "寄せるのに速さを使い切る");
            Assert.That(Zero(match).Body.Y, Is.EqualTo(Units.Tile));
            match.Step(Lab.Only(0, Dir.Up));
            Assert.That(Zero(match).Body.X, Is.EqualTo(Units.Tile));
            Assert.That(Zero(match).Body.Y, Is.EqualTo(Units.Tile));
            match.Step(Lab.Only(0, Dir.Up));
            Assert.That(Zero(match).Body.Y, Is.EqualTo(Units.Tile + 15));
        }

        [Test]
        public void 寄せた残りの速さで進む()
        {
            var match = CornerMatch();
            match.Step(Lab.Only(0, Dir.Right));
            match.Step(Lab.Only(0, Dir.Left));
            match.Step(Lab.Only(0, Dir.Right));
            Assert.That(Zero(match).Body.X, Is.EqualTo(Units.Tile + 15));
            var config = Lab.Config();
            config.Speed = 20;
            var fast = Lab.Map(config, _corner);
            fast.Step(Lab.Only(0, Dir.Right));
            fast.Step(Lab.Only(0, Dir.Up));
            Assert.That(fast.Fighters[0].Body.X, Is.EqualTo(Units.Tile));
            Assert.That(fast.Fighters[0].Body.Y, Is.EqualTo(Units.Tile), "ちょうど寄せ切った");
            fast.Step(Lab.Only(0, Dir.Up));
            Assert.That(fast.Fighters[0].Body.Y, Is.EqualTo(Units.Tile + 20));
        }

        [Test]
        public void ずれが閾値を超えると曲がれず止まる()
        {
            var match = CornerMatch();
            Lab.Run(match, 7, Lab.Only(0, Dir.Right));
            Assert.That(Zero(match).Body.X, Is.EqualTo(Units.Tile + 105), "閾値 96 を超える");
            var before = Zero(match).Body;
            match.Step(Lab.Only(0, Dir.Up));
            Assert.That(Zero(match).Body, Is.EqualTo(before), "柱の列にかかっていて上へ進めない");
            Assert.That(Zero(match).Moved, Is.False);
        }

        [Test]
        public void 柱を過ぎた先の通路へ前に寄せる()
        {
            var match = CornerMatch();
            Lab.Run(match, 30, Lab.Only(0, Dir.Right));
            Assert.That(Zero(match).Body.X, Is.EqualTo(Units.Tile + 450), "3 列目の中心まで 62");
            match.Step(Lab.Only(0, Dir.Up));
            Assert.That(Zero(match).Body.X, Is.EqualTo(Units.Tile + 465));
            Assert.That(Zero(match).Body.Y, Is.EqualTo(Units.Tile));
        }

        [Test]
        public void 置いた爆弾から離れるまでは通れ離れた後は戻れない()
        {
            var match = CornerMatch();
            match.Step(Lab.Only(0, Dir.None, bomb: true));
            var bomb = match.Bombs[0];
            Assert.That(bomb.CanPass(0), Is.True);
            Lab.Run(match, 5, Lab.Only(0, Dir.Right));
            Lab.Run(match, 2, Lab.Only(0, Dir.Left));
            Assert.That(Zero(match).Body.X, Is.EqualTo(Units.Tile + 45), "重なっている間は戻れる");

            Lab.Run(match, 20, Lab.Only(0, Dir.Right));
            Assert.That(bomb.CanPass(0), Is.False, "離れた");
            Lab.Run(match, 20, Lab.Only(0, Dir.Left));
            Assert.That(Zero(match).Body.X, Is.EqualTo(2 * Units.Tile), "爆弾の手前で止まる");
        }

        [Test]
        public void 他人の爆弾は通れない()
        {
            var match = Lab.Map(Lab.Config(), "#######",
                "#0...1#",
                "#######");
            match.AddBomb(0, 3, 1, 100, 1);
            Lab.Run(match, 40, Lab.Only(1, Dir.Left));
            Assert.That(match.Fighters[1].Body.X, Is.EqualTo(4 * Units.Tile));
            Lab.Run(match, 40, Lab.Only(0, Dir.Right));
            Assert.That(match.Fighters[0].Body.X, Is.EqualTo(2 * Units.Tile), "自分の爆弾でも重なっていなければ通れない");
        }

        [Test]
        public void 設置のときに重なっていた他の人物も離れるまで通れる()
        {
            var match = Lab.Map(Lab.Config(), "#######",
                "#01...#",
                "#######");
            Lab.Run(match, 10, Lab.Only(1, Dir.Left));
            Assert.That(match.Fighters[1].Body.X, Is.EqualTo((2 * Units.Tile) - 150));
            match.Step(Lab.Only(0, Dir.None, bomb: true));
            Assert.That(match.Bombs[0].CanPass(1), Is.True);
            Lab.Run(match, 20, Lab.Only(1, Dir.Right));
            Assert.That(match.Bombs[0].CanPass(1), Is.False);
            Lab.Run(match, 20, Lab.Only(1, Dir.Left));
            Assert.That(match.Fighters[1].Body.X, Is.EqualTo(2 * Units.Tile));
        }

        [Test]
        public void 倒れた人物は動かない()
        {
            var match = CornerMatch();
            match.AddBomb(0, 1, 1, 1, 1);
            match.Step(Lab.Only(0, Dir.Right));
            Assert.That(Zero(match).Alive, Is.False);
            var body = Zero(match).Body;
            match.Step(Lab.Only(0, Dir.Right));
            Assert.That(Zero(match).Body, Is.EqualTo(body));
        }
    }
}
