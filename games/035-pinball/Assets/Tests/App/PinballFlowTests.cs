using System;
using System.Collections.Generic;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    public sealed class PinballFlowTests
    {
        private const double Tick = 1.0 / PinballFlow.TickRate;

        /// <summary>1/60 秒ごとのフレームで時刻 <paramref name="to"/> まで進める（1 フレームの Tick の上限に掛からないように）。</summary>
        private static void Frames(PinballFlow flow, double from, double to)
        {
            for (var now = from; now < to;)
            {
                now = Math.Min(now + Tick, to);
                flow.Advance(now);
            }
        }

        [Test]
        public void TitleStartsWithSpaceWithoutPullingThePlunger()
        {
            var flow = AppKit.Flow();
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Title));
            Assert.That(flow.Run, Is.Null);

            flow.Apply(new Intent(IntentKind.PlungerDown, 1.0));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing));
            Assert.That(flow.TakeEvents(), Is.EqualTo(FlowEvents.Started));

            // 開始に使った押下は引きにならない（離すまで押したままでも引かない）。
            Frames(flow, 1.0, 1.6);
            Assert.That(flow.Run!.Pull, Is.Zero);
            flow.Apply(new Intent(IntentKind.PlungerUp, 1.6));
            Frames(flow, 1.6, 1.7);
            flow.Apply(new Intent(IntentKind.PlungerDown, 1.7));
            Frames(flow, 1.7, 2.0);
            Assert.That(flow.Run.Pull, Is.EqualTo(18), "押し直した後は引く（1.7 秒の後の Tick から 2.0 秒まで）");
        }

        [Test]
        public void FlipperKeyTakesEffectInTheNextTick()
        {
            var flow = AppKit.Flow();
            flow.Apply(new Intent(IntentKind.Submit, 0));
            Frames(flow, 0, 10 * Tick);
            var rest = flow.Table.Left.RestAngle;
            Assert.That(flow.Run!.FlipperOf(FlipperSide.Left).Angle, Is.EqualTo(rest));

            flow.Apply(new Intent(IntentKind.LeftDown, 10.5 * Tick));
            flow.Advance(11 * Tick);
            Assert.That(flow.Run.Ticks, Is.EqualTo(11));
            Assert.That(flow.Run.FlipperOf(FlipperSide.Left).Angle, Is.GreaterThan(rest), "押した直後の Tick で動く");

            Frames(flow, 11 * Tick, 30.2 * Tick);
            flow.Apply(new Intent(IntentKind.LeftUp, 30.2 * Tick));
            Frames(flow, 30.2 * Tick, 80 * Tick);
            Assert.That(flow.Run.FlipperOf(FlipperSide.Left).Angle, Is.EqualTo(rest), "離すと戻る");
        }

        /// <summary>同じキー操作を 30〜240fps・不規則な間隔のフレームで届けても、同じ状態になる（022）。</summary>
        [Test]
        public void SameKeysGiveTheSameStateAtAnyFrameRate()
        {
            var keys = new List<Intent>
            {
                new(IntentKind.PlungerDown, 0.30), new(IntentKind.PlungerUp, 1.21),
                new(IntentKind.LeftDown, 2.003), new(IntentKind.RightDown, 2.004), new(IntentKind.LeftUp, 2.31),
                new(IntentKind.RightUp, 2.6), new(IntentKind.LeftDown, 3.14159), new(IntentKind.LeftUp, 3.3),
                new(IntentKind.RightDown, 4.0), new(IntentKind.RightUp, 4.25),
            };

            uint? expected = null;
            foreach (var frame in new[] { 1.0 / 30, 1.0 / 60, 1.0 / 144, 1.0 / 240, -1 })
            {
                var flow = AppKit.Flow(3);
                flow.Apply(new Intent(IntentKind.Submit, 0));
                var random = new Random(5);
                var next = 0;
                for (var now = 0.0; now < 6.0;)
                {
                    now = Math.Min(6.0, now + (frame > 0 ? frame : 0.002 + (random.NextDouble() * 0.06)));
                    while (next < keys.Count && keys[next].Time <= now) { flow.Apply(keys[next++]); }
                    flow.Advance(now);
                }

                Assert.That(flow.Run!.Ticks, Is.EqualTo(6 * PinballFlow.TickRate), $"frame {frame}");
                var hash = flow.Run.Hash();
                expected ??= hash;
                Assert.That(hash, Is.EqualTo(expected), $"frame {frame}");
            }
        }

        [Test]
        public void FrameTickBudgetSkipsLongStalls()
        {
            var flow = AppKit.Flow();
            flow.Apply(new Intent(IntentKind.Submit, 0));
            flow.Advance(10.0);
            Assert.That(flow.Run!.Ticks, Is.EqualTo(PinballFlow.MaxTicksPerFrame));
            flow.Advance(10.0 + Tick);
            Assert.That(flow.Run.Ticks, Is.EqualTo(PinballFlow.MaxTicksPerFrame + 1));
        }

        [Test]
        public void EscPausesAndTimeDoesNotAdvance()
        {
            var flow = AppKit.Flow();
            flow.Apply(new Intent(IntentKind.Submit, 0));
            flow.Apply(new Intent(IntentKind.LeftDown, 0.01));
            Frames(flow, 0.01, 0.5);
            var ticks = flow.Run!.Ticks;
            flow.Apply(new Intent(IntentKind.Cancel, 0.5));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Paused));
            Assert.That(flow.Held, Is.EqualTo(new PinballInput(false, false, false)), "一時停止でキーを離す");
            flow.Advance(5.0);
            Assert.That(flow.Run.Ticks, Is.EqualTo(ticks));

            flow.Apply(new Intent(IntentKind.Cancel, 5.0));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing));
            Frames(flow, 5.0, 5.0 + (10 * Tick));
            Assert.That(flow.Run.Ticks, Is.EqualTo(ticks + 10), "再開した時刻から数える");
        }

        [Test]
        public void FocusLossPausesAndReleasesKeys([Values(true, false)] bool keyUpFirst)
        {
            var flow = AppKit.Flow();
            flow.Apply(new Intent(IntentKind.Submit, 0));
            flow.Apply(new Intent(IntentKind.RightDown, 0.1));
            flow.Apply(new Intent(IntentKind.PlungerDown, 0.1));
            flow.Advance(0.2);

            if (keyUpFirst) { flow.Apply(new Intent(IntentKind.RightUp, 0.25)); }
            flow.SetFocus(false, 0);
            if (!keyUpFirst) { flow.Apply(new Intent(IntentKind.RightUp, 0.25)); }
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Paused));
            Assert.That(flow.Held, Is.EqualTo(new PinballInput(false, false, false)));

            // 戻っても自動では再開しない。キーを押しても一時停止のまま。
            flow.SetFocus(true, 0);
            flow.Apply(new Intent(IntentKind.RightDown, 1.0));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Paused));
            Assert.That(flow.Held.Right, Is.False);
            flow.Apply(new Intent(IntentKind.Submit, 1.1));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing));
            Assert.That(flow.Held, Is.EqualTo(new PinballInput(false, false, false)), "再開してもキーは押していないとみなす");
        }

        /// <summary>
        /// レビュー P2-1：1 つの操作に割り当てた別のキーは、一時停止・フォーカス喪失をまたいでも新しく押せば効く。
        /// 離したとみなしたキー（物理的には押したまま）は、新しいキーを離した後に操作を残さない。
        /// </summary>
        [Test]
        public void AnotherBoundKeyWorksAfterAPauseWhileTheOldKeyIsStillHeld([Values(true, false)] bool focusLoss)
        {
            var flow = AppKit.Flow();
            flow.Apply(new Intent(IntentKind.Submit, 0));
            flow.Apply(new Intent(IntentKind.LeftDown, 0.1, 0));
            Assert.That(flow.Held.Left, Is.True);

            if (focusLoss)
            {
                flow.SetFocus(false, 0);
                flow.SetFocus(true, 0);
            }
            else
            {
                flow.Apply(new Intent(IntentKind.Cancel, 0.2));
            }

            flow.Apply(new Intent(IntentKind.Submit, 0.3));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing));
            Assert.That(flow.Held.Left, Is.False, "再開しても前から押したままのキーは効かない");

            flow.Apply(new Intent(IntentKind.LeftDown, 0.4, 1));
            Assert.That(flow.Held.Left, Is.True, "別の割り当てのキーを新しく押せば上がる");
            flow.Apply(new Intent(IntentKind.LeftUp, 0.5, 1));
            Assert.That(flow.Held.Left, Is.False, "新しいキーを離すと下がる（古いキーは押したままでも残らない）");

            flow.Apply(new Intent(IntentKind.LeftUp, 0.6, 0));
            flow.Apply(new Intent(IntentKind.LeftDown, 0.7, 0));
            Assert.That(flow.Held.Left, Is.True, "古いキーも離して押し直せば効く");
        }

        [Test]
        public void BoundKeysRollOver()
        {
            var flow = AppKit.Flow();
            flow.Apply(new Intent(IntentKind.Submit, 0));
            flow.Apply(new Intent(IntentKind.RightDown, 0.1, 0));
            flow.Apply(new Intent(IntentKind.RightDown, 0.2, 2));
            flow.Apply(new Intent(IntentKind.RightUp, 0.3, 0));
            Assert.That(flow.Held.Right, Is.True, "片方を離してももう片方で上がったまま");
            flow.Apply(new Intent(IntentKind.RightUp, 0.4, 2));
            Assert.That(flow.Held.Right, Is.False);
            flow.Apply(new Intent(IntentKind.RightUp, 0.5, 1));
            Assert.That(flow.Held.Right, Is.False, "押していないキーの解放は何もしない");
        }

        [Test]
        public void InputsWhileUnfocusedAreIgnored()
        {
            var flow = AppKit.Flow();
            flow.SetFocus(false, 0);
            flow.Apply(new Intent(IntentKind.Submit, 0));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Title));
        }

        [Test]
        public void GameRunsToResultAndReplaysWithANewSeed()
        {
            var flow = AppKit.Flow(4);
            flow.Pilot = new Autopilot();
            flow.Apply(new Intent(IntentKind.Submit, 0));
            var first = flow.Run!;
            while (flow.Screen == AppScreen.Playing && first.Ticks < 60000) { flow.StepTick(0); }

            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Result));
            Assert.That(first.Status, Is.EqualTo(RunStatus.Over));
            Assert.That(flow.TakeEvents() & FlowEvents.Result, Is.EqualTo(FlowEvents.Result));
            Assert.That(flow.BestScore, Is.EqualTo(first.Score));
            Assert.That(flow.IsNewBest, Is.True);

            // 結果の画面ではフリッパーのキーで何も起きない。
            var hash = first.Hash();
            flow.Apply(new Intent(IntentKind.LeftDown, 1));
            flow.StepTick(0);
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Result));
            Assert.That(first.Hash(), Is.EqualTo(hash));

            flow.Apply(new Intent(IntentKind.Submit, 2));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing));
            Assert.That(flow.Run, Is.Not.SameAs(first));
            Assert.That(flow.Run!.Seed, Is.Not.EqualTo(first.Seed), "再戦は新しいシード");
            Assert.That(flow.Run.Score, Is.Zero);
            Assert.That(flow.Run.BallNumber, Is.EqualTo(1));
        }

        [Test]
        public void ResultCancelReturnsToTitleAndPauseCanRetryOrQuit()
        {
            var flow = AppKit.Flow();
            flow.Apply(new Intent(IntentKind.Submit, 0));
            flow.Apply(new Intent(IntentKind.Cancel, 0.1));
            var seed = flow.Run!.Seed;
            flow.Apply(new Intent(IntentKind.Retry, 0.2));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing));
            Assert.That(flow.Run!.Seed, Is.Not.EqualTo(seed));

            flow.Apply(new Intent(IntentKind.Cancel, 0.3));
            flow.Apply(new Intent(IntentKind.Back, 0.4));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Title));
            Assert.That(flow.Run, Is.Null);
        }

        [Test]
        public void ConfigIsCopied()
        {
            var config = new PinballConfig();
            var flow = new PinballFlow(config, AppKit.Production(), 1);
            config.BumperScore = 999;
            var copy = flow.Config;
            copy.BumperScore = 998;
            Assert.That(flow.Config.BumperScore, Is.EqualTo(new PinballConfig().BumperScore));
        }

        [Test]
        public void IntentRejectsInvalidValues()
        {
            Assert.That(() => new Intent(IntentKind.Submit, double.NaN), Throws.InstanceOf<ArgumentOutOfRangeException>());
            Assert.That(() => new Intent((IntentKind)99, 0), Throws.InstanceOf<ArgumentOutOfRangeException>());
            Assert.That(() => new Intent(IntentKind.LeftDown, 0, -1), Throws.InstanceOf<ArgumentOutOfRangeException>());
            Assert.That(() => new Intent(IntentKind.LeftDown, 0, Intent.MaxKeys), Throws.InstanceOf<ArgumentOutOfRangeException>());
        }

        private static readonly PinballRun _reference = AppKit.PlayOut(4, 100_000);
        private static readonly long _finish = _reference.Ticks;

        private static PinballFlow NearResult(double start, int guard = PinballFlow.DefaultGuardTicks, int fps = 60)
        {
            var flow = new PinballFlow(new PinballConfig(), AppKit.Production(), 4, guard) { Pilot = new Autopilot() };
            flow.Apply(new Intent(IntentKind.Submit, start));
            var last = (_finish - .5) / 60;
            for (var frame = 1; ; frame++)
            {
                var at = fps == 0 ? ((frame / 2) * .074) + ((frame % 2) * .004) : frame / (double)fps;
                flow.Advance(start + Math.Min(at, last));
                if (at >= last) { break; }
            }

            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing));
            return flow;
        }

        [Test]
        public void Boundary_OldSubmit([Values(false, true)] bool late)
        {
            var flow = NearResult(0, guard: 0);
            var end = _finish / 60.0;
            if (late) { flow.Advance(end + .001); }
            Assert.That(flow.Screen, Is.EqualTo(late ? AppScreen.Result : AppScreen.Playing));
            flow.Apply(new Intent(IntentKind.Submit, end + (late ? -.001 : .001)));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Result));
        }

        [Test]
        public void Boundary_ExtraSpace()
        {
            var flow = NearResult(0);
            var end = _finish / 60.0;
            flow.Advance(end + .001);
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Result));
            flow.Apply(new Intent(IntentKind.PlungerDown, end + .02));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Result));
        }

        [TestCase(0d, 9, 30)]
        [TestCase(60d, 15, 60)]
        [TestCase(300d, 24, 120)]
        [TestCase(1000d, 9, 144)]
        [TestCase(300d, 15, 0)]
        public void SpaceDeadline(double start, int guard, int fps)
        {
            var flow = NearResult(start, guard, fps);
            var end = start + (_finish / 60.0);
            var version = flow.ScreenVersion;
            flow.Advance(end + .001);
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Result));
            Assert.That(flow.Run!.Hash(), Is.EqualTo(_reference.Hash()));
            flow.ApplyReceived(new Intent(IntentKind.Submit, end + .001), version);
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Result));
            var at = end + (guard / 60.0);
            var before = BitConverter.Int64BitsToDouble(BitConverter.DoubleToInt64Bits(at) - 1);
            flow.Apply(new Intent(IntentKind.PlungerDown, before));
            flow.Apply(new Intent(IntentKind.PlungerUp, before));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Result));
            var result = flow.ScreenVersion;
            flow.Pilot = null;
            flow.Apply(new Intent(IntentKind.PlungerDown, at));
            flow.ApplyReceived(new Intent(IntentKind.PlungerDown, at), result);
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing));
            var fresh = new PinballRun(flow.Config, flow.Table, flow.Run!.Seed);
            Assert.That(flow.Run.Hash(), Is.EqualTo(fresh.Hash()));
            Assert.That(flow.Held.Plunger, Is.False);
            flow.Apply(new Intent(IntentKind.PlungerUp, at));
            flow.Apply(new Intent(IntentKind.PlungerDown, at + .001));
            Assert.That(flow.Held.Plunger, Is.True);
        }

        [Test]
        public void OldHoldCannotRepeatAfterPause([Values(1, 2, 3, 4)] int parts)
        {
            var flow = AppKit.Flow();
            flow.Apply(new Intent(IntentKind.Submit, 0));
            var version = flow.ScreenVersion;
            flow.Apply(new Intent(IntentKind.LeftDown, .01));
            flow.Apply(new Intent(IntentKind.Cancel, .02));
            flow.Apply(new Intent(IntentKind.Submit, .03));
            flow.ApplyReceived(new Intent(IntentKind.LeftDown, .03), version);
            Assert.That(flow.ApplyReceived(new Intent(IntentKind.LeftDown, .031), flow.ScreenVersion), Is.False);
            for (var i = 1; i <= parts; i++) { flow.Advance(.031 + (.04 * i / parts)); }
            Assert.That(flow.Run!.Ticks, Is.EqualTo(3));
            Assert.That(flow.Held.Left, Is.False);
            flow.ApplyReceived(new Intent(IntentKind.LeftUp, .072), version);
            flow.Apply(new Intent(IntentKind.LeftDown, .073));
            Assert.That(flow.Held.Left, Is.True);
            flow.SetFocus(false, .08);
            flow.SetFocus(true, .4);
            flow.Apply(new Intent(IntentKind.Submit, .3));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Paused));
            flow.Apply(new Intent(IntentKind.Submit, .4));
            Assert.That(flow.Held.Left, Is.False);
        }

        [Test]
        public void LastBallWithHeldKeysNeedsRelease()
        {
            var flow = NearResult(0);
            var end = _finish / 60.0;
            flow.Apply(new Intent(IntentKind.LeftDown, end - .001));
            flow.Apply(new Intent(IntentKind.RightDown, end - .001));
            flow.Apply(new Intent(IntentKind.PlungerDown, end - .001));
            flow.Advance(end + .001);
            flow.Apply(new Intent(IntentKind.PlungerDown, end + .5));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Result));
            flow.Apply(new Intent(IntentKind.Submit, end + .5));
            Assert.That(flow.Held, Is.EqualTo(default(PinballInput)));
            flow.Apply(new Intent(IntentKind.PlungerUp, end + .51));
            flow.Apply(new Intent(IntentKind.PlungerDown, end + .52));
            Assert.That(flow.Held.Plunger, Is.True);
        }

        [Test]
        public void DedicatedSubmitRestartsAtOnce()
        {
            var flow = NearResult(300);
            var end = 300 + (_finish / 60.0);
            flow.Advance(end + .001);
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Result));
            flow.Apply(new Intent(IntentKind.Submit, end));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing));
            Assert.That(flow.Run!.Ticks, Is.Zero);
        }

        [Test]
        public void MashingAndHoldingDoNotQueueAnotherGame()
        {
            var flow = NearResult(60);
            var end = 60 + (_finish / 60.0);
            flow.Advance(end + .001);
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Result));
            for (var i = 1; i <= 3; i++)
            {
                flow.Apply(new Intent(IntentKind.PlungerDown, end + (i * .04)));
                if (i < 3) { flow.Apply(new Intent(IntentKind.PlungerUp, end + (i * .04) + .01)); }
            }

            var after = end + (flow.GuardTicks / 60.0) + .001;
            flow.Advance(after);
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Result));
            flow.Pilot = null;
            flow.Apply(new Intent(IntentKind.PlungerUp, after));
            flow.Apply(new Intent(IntentKind.PlungerDown, after));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing));
            Assert.That(flow.Run!.Ticks, Is.Zero);
            var version = flow.ScreenVersion;
            flow.Apply(new Intent(IntentKind.Cancel, after));
            flow.Apply(new Intent(IntentKind.Retry, after));
            flow.ApplyReceived(new Intent(IntentKind.PlungerDown, after), version);
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing));
            Assert.That(flow.Held.Plunger, Is.False);
        }
    }
}
