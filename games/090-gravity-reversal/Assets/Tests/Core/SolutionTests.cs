using System;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>5 部屋の解答（Data/Solutions.txt）を再生してクリアし、切り替えやジャンプを除くと届かないことを探索で確かめる。</summary>
    public sealed class SolutionTests
    {
        // 解答を最後まで再生した進行のハッシュ（.NET と Mono の両方で一致することを確かめる）。
        private static readonly uint[] _finalHashes = { 0x20925AB7u, 0x89AF390Eu, 0xE7B8185Au, 0x3D948B6Fu, 0xA9B66DB8u };

        [Test]
        public void 部屋は5つで全て一辺16()
        {
            Assert.That(Lab.Book.Count, Is.EqualTo(5));
            Assert.That(Lab.Solutions.Routes.Count, Is.EqualTo(5));
            foreach (var room in Lab.Book.Rooms) { Assert.That(room.Size, Is.EqualTo(16)); }
        }

        [TestCase(1), TestCase(2), TestCase(3), TestCase(4), TestCase(5)]
        public void 解答でクリアできる(int number)
        {
            var room = Lab.Book.Rooms[number - 1];
            var run = new GravityRun(room, new GravityConfig());
            Assert.That(Lab.Solutions.Routes[number - 1].Play(run), Is.True, "クリアできない");
            Assert.That(run.Turns, Is.GreaterThan(0), "重力を切り替えていない");
            Assert.That(run.Falls, Is.Zero);
            TestContext.WriteLine($"部屋 {number}: {run.Ticks} Tick、切り替え {run.Turns} 回、ハッシュ 0x{run.Hash():X8}");
            if (_finalHashes[number - 1] != 0) { Assert.That(run.Hash(), Is.EqualTo(_finalHashes[number - 1]), "最後のハッシュ"); }
        }

        [Test]
        public void 最後のハッシュは固定値()
        {
            Assert.That(Array.IndexOf(_finalHashes, 0u), Is.EqualTo(-1), "固定値が埋まっていない");
        }

        /// <summary>重力を切り替えない行動だけでは、どの部屋もゴールに届かない（探索が上限に届かずに尽きる）。</summary>
        [TestCase(1), TestCase(2), TestCase(3), TestCase(4), TestCase(5)]
        public void 切り替えなしでは届かない(int number)
        {
            var explorer = new Explorer(turns: false, coarse: true);
            Assert.That(explorer.Solve(Lab.Book.Rooms[number - 1], new GravityConfig()), Is.Null);
            Assert.That(explorer.Exhausted, Is.True, $"探索が尽きなかった（節点 {explorer.Visited}）");
        }

        /// <summary>逆さのジャンプが要る部屋は、ジャンプしない行動では（切り替えを使っても）届かない。</summary>
        [TestCase(3), TestCase(5)]
        public void ジャンプなしでは届かない(int number)
        {
            var explorer = new Explorer(jumps: false, coarse: true);
            Assert.That(explorer.Solve(Lab.Book.Rooms[number - 1], new GravityConfig()), Is.Null);
            Assert.That(explorer.Exhausted, Is.True, $"探索が尽きなかった（節点 {explorer.Visited}）");
        }

        /// <summary>
        /// 探索器そのものの確認：同じ粗い刻みで、切り替えもジャンプも使えば全ての部屋の解答を見つけ、その列でクリアできる
        /// （「届かない」が刻みの粗さのせいではない）。
        /// </summary>
        [TestCase(1), TestCase(2), TestCase(3), TestCase(4), TestCase(5)]
        public void 同じ刻みで切り替えを使えば解答が見つかる(int number)
        {
            var room = Lab.Book.Rooms[number - 1];
            var route = new Explorer(coarse: true).Solve(room, new GravityConfig());
            Assert.That(route, Is.Not.Null);
            Assert.That(RouteScript.Parse(route!).Play(new GravityRun(room, new GravityConfig())), Is.True);
        }
    }
}
