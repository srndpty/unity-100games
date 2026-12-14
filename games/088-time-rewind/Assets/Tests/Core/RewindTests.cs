using System.Collections.Generic;
using Game.Core;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>題材固有のテスト：巻き戻し → 再進行・履歴の上限・時間免疫物。</summary>
    public sealed class RewindTests
    {
        /// <summary>時限物だけの問（敵・崩れる床・時限扉・トゲ）。免疫物と関わらない。</summary>
        internal static Level Timed => Lab.Map(
            "G...............\n" +
            "................\n" +
            "................\n" +
            ".......E........\n" +
            "S..CC.T..D...^..\n" +
            "################",
            "move E 12 3 180 0\n");

        /// <summary>時限物と免疫物の両方がある問。</summary>
        internal static Level Mixed => Lab.Map(
            "G...............\n" +
            "..........PP....\n" +
            "................\n" +
            ".......E........\n" +
            "S..CC.T.gD...^g.\n" +
            "################",
            "move E 12 3 180 0\nmove P 3 1 200 50\n");

        private static readonly uint[] _seeds = { 1u, 7u, 42u, 1234u, 99991u };

        [Test]
        public void 巻き戻すと記録した時点の時限の状態に戻り_同じ入力で進め直すと記録どおりになる(
            [ValueSource(nameof(_seeds))] uint seed, [Values(1, 37, 120)] int back)
        {
            var run = Lab.Run(Timed);
            var hashAt = new Dictionary<long, uint> { [0] = run.State.Hash() };
            var inputAt = new Dictionary<long, PlayerInput>();
            var rng = new Lab.Rng(seed);
            for (var i = 0; i < 240 && run.Status == RunStatus.Playing; i++)
            {
                var input = rng.Input();
                run.Tick(input, false);
                inputAt[run.WorldTick] = input;
                hashAt[run.WorldTick] = run.State.Hash();
            }

            var end = run.WorldTick;
            var target = System.Math.Max(0, end - back);
            while (run.WorldTick > target) { run.Tick(PlayerInput.None, true); }
            Assert.That(run.State.Hash(), Is.EqualTo(hashAt[target]));

            for (var w = target + 1; w <= end; w++)
            {
                run.Tick(inputAt[w], false);
                Assert.That(run.WorldTick, Is.EqualTo(w));
                Assert.That(run.State.Hash(), Is.EqualTo(hashAt[w]), $"世界の時刻 {w}");
            }
        }

        [Test]
        public void 免疫物がある問でも_巻き戻した時点の時限の状態は記録と一致する([ValueSource(nameof(_seeds))] uint seed)
        {
            var run = Lab.Run(Mixed);
            var hashAt = Lab.Play(run, new Lab.Rng(seed), 300);
            var rng = new Lab.Rng(seed + 1);
            for (var round = 0; round < 20; round++)
            {
                Lab.Rewind(run, 1 + rng.Next(40));
                Assert.That(run.State.Hash(), Is.EqualTo(hashAt[run.WorldTick]));
            }
        }

        [Test]
        public void 倒れた後の巻き戻しとやり直しの後でも_進め直すと同じ状態になる()
        {
            var level = Lab.Map("G.....\n......\nS..^..\n######");
            var run = Lab.Run(level);
            var hashes = new List<uint>();
            while (run.Status == RunStatus.Playing)
            {
                run.Tick(Lab.Right, false);
                hashes.Add(run.State.Hash());
            }

            Lab.Rewind(run, hashes.Count);
            Assert.That(run.WorldTick, Is.EqualTo(0));
            for (var i = 0; i < hashes.Count; i++)
            {
                run.Tick(Lab.Right, false);
                Assert.That(run.State.Hash(), Is.EqualTo(hashes[i]));
            }

            Assert.That(run.Status, Is.EqualTo(RunStatus.Fallen));
            run.Restart();
            for (var i = 0; i < hashes.Count; i++)
            {
                run.Tick(Lab.Right, false);
                Assert.That(run.State.Hash(), Is.EqualTo(hashes[i]));
            }
        }

        [Test]
        public void 履歴があふれたら古い写しから捨て_最古の時点で巻き戻しが止まる()
        {
            var run = Lab.Run(Timed, new RewindConfig { HistoryCapacity = 5 });
            var hashAt = Lab.Play(run, new Lab.Rng(3), 3);
            Assert.That(run.HistoryCount, Is.EqualTo(4));
            hashAt = Merge(hashAt, Lab.Play(run, new Lab.Rng(4), 1));
            Assert.That(run.HistoryCount, Is.EqualTo(5), "容量ちょうど");
            Assert.That(run.HistoryDropped, Is.EqualTo(0));
            hashAt = Merge(hashAt, Lab.Play(run, new Lab.Rng(5), 1));
            Assert.That(run.HistoryCount, Is.EqualTo(5), "容量 + 1");
            Assert.That(run.HistoryDropped, Is.EqualTo(1));
            run.TakeEvents();

            var end = run.WorldTick;
            var immune = run.ImmuneTick;
            Lab.Rewind(run, 10);
            Assert.That(run.WorldTick, Is.EqualTo(end - 4));
            Assert.That(run.OldestTick, Is.EqualTo(end - 4));
            Assert.That(run.AtOldest, Is.True);
            Assert.That(run.State.Hash(), Is.EqualTo(hashAt[end - 4]), "最古の時点の状態は記録どおり");
            Assert.That(run.ImmuneTick, Is.EqualTo(immune + 10), "止まっている間も免疫の時刻は進む");
            Assert.That(run.RewoundTicks, Is.EqualTo(4));
            Assert.That(run.TakeEvents() & RunEvents.HistoryEnd, Is.EqualTo(RunEvents.HistoryEnd));

            Lab.Forward(run, Lab.Idle, 1);
            Assert.That(run.WorldTick, Is.EqualTo(end - 3));
            Assert.That(run.HistoryCount, Is.EqualTo(2));
        }

        [Test]
        public void 容量の何倍も進めても_戻れるのは容量_1_Tick_前まで()
        {
            var run = Lab.Run(RuleTestsField(), new RewindConfig());
            Lab.Forward(run, Lab.Idle, 4000);
            Assert.That(run.HistoryCount, Is.EqualTo(3600));
            Assert.That(run.HistoryDropped, Is.EqualTo(401));
            Lab.Rewind(run, 5000);
            Assert.That(run.WorldTick, Is.EqualTo(401));
            Assert.That(run.AtOldest, Is.True);
        }

        [Test]
        public void 容量_1_では巻き戻せず_免疫の時刻だけが進む()
        {
            var run = Lab.Run(Mixed, new RewindConfig { HistoryCapacity = 1 });
            Lab.Forward(run, Lab.Idle, 10);
            var hash = run.State.Hash();
            Lab.Rewind(run, 5);
            Assert.That(run.WorldTick, Is.EqualTo(10));
            Assert.That(run.State.Hash(), Is.EqualTo(hash));
            Assert.That(run.ImmuneTick, Is.EqualTo(15));
            Assert.That(run.PlatformBox(0), Is.EqualTo(Mixed.Platforms[0].At(15)));
        }

        [Test]
        public void 巻き戻しの速さの分だけ戻り_最古の手前では残りだけ戻る()
        {
            var run = Lab.Run(Timed, new RewindConfig { HistoryCapacity = 10, RewindSpeed = 4 });
            Lab.Forward(run, Lab.Idle, 20);
            Lab.Rewind(run, 2);
            Assert.That(run.WorldTick, Is.EqualTo(12));
            run.TakeEvents();
            Lab.Rewind(run, 1);
            Assert.That(run.WorldTick, Is.EqualTo(11));
            Assert.That(run.TakeEvents() & RunEvents.HistoryEnd, Is.EqualTo(RunEvents.HistoryEnd));
        }

        [Test]
        public void 履歴の容量が範囲外なら作れない()
        {
            var state = new TimedState(Timed);
            Assert.That(() => new History(0, state), Throws.InstanceOf<System.ArgumentOutOfRangeException>());
            Assert.That(() => new History(RewindConfig.MaxHistoryCapacity + 1, state), Throws.InstanceOf<System.ArgumentOutOfRangeException>());
            Assert.That(() => Lab.Run(Timed, new RewindConfig { HistoryCapacity = 0 }), Throws.InstanceOf<System.ArgumentOutOfRangeException>());
            Assert.That(() => Lab.Run(Timed, new RewindConfig { RewindSpeed = 5 }), Throws.InstanceOf<System.ArgumentOutOfRangeException>());
        }

        [Test]
        public void 緑のスイッチは巻き戻しても押されたまま_足場は免疫の時刻の位置にある()
        {
            var level = Lab.Map("............\n.....PP.....\n............\nG..S.....g..\n############", "move P 1 1 200 0\n");
            var run = Lab.Run(level);
            while (!run.Immune.IsPressed(0)) { run.Tick(Lab.Right, false); }
            var pressedAt = run.WorldTick;

            while (run.WorldTick > 0) { run.Tick(PlayerInput.None, true); }
            Assert.That(run.Immune.IsPressed(0), Is.True, "押した時点より前へ戻っても押されたまま");
            Assert.That(run.GoalOpen, Is.True);
            Assert.That(run.ImmuneTick, Is.EqualTo(2 * pressedAt));
            Assert.That(run.PlatformBox(0), Is.EqualTo(level.Platforms[0].At(2 * pressedAt)));

            // 巻き戻しのない時間の流れと比べる：免疫物は免疫の時刻だけで決まる。
            var reference = Lab.Run(level);
            Lab.Forward(reference, Lab.Idle, (int)(2 * pressedAt));
            Assert.That(run.PlatformBox(0), Is.EqualTo(reference.PlatformBox(0)));

            // 今の時間の流れではスイッチに触れていないが、扉は開いている。
            while (run.Status == RunStatus.Playing) { run.Tick(Lab.Left, false); }
            Assert.That(run.Status, Is.EqualTo(RunStatus.Cleared));
        }

        [Test]
        public void 巻き戻しは免疫の状態を時刻のほかに変えない([ValueSource(nameof(_seeds))] uint seed)
        {
            var log = new TimeLog();
            var run = Lab.Run(Mixed, null, log);
            Lab.Play(run, new Lab.Rng(seed), 200);
            var pressed = new List<bool>(run.Immune.Pressed);
            Lab.Rewind(run, 150);
            Assert.That(run.Immune.Pressed, Is.EqualTo(pressed));
            for (var i = 0; i < log.Count; i++)
            {
                if (log[i].Kind == TickKind.Rewind) { Assert.That(log[i].PressedMask, Is.EqualTo(0)); }
            }
        }

        private static Dictionary<long, uint> Merge(Dictionary<long, uint> a, Dictionary<long, uint> b)
        {
            foreach (var pair in b) { a[pair.Key] = pair.Value; }
            return a;
        }

        private static Level RuleTestsField() => Lab.Map("G...............\n................\nS...............\n################");
    }
}
