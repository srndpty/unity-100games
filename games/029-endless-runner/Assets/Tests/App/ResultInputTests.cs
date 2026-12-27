using System;
using System.Globalization;
using System.Linq;
using Game.Core;
using NUnit.Framework;
using TileMotion;

namespace Game.App.Tests
{
    /// <summary>
    /// ぶつかった前後の操作。前の画面で受け取った操作を次の画面で使わないこと（I04）と、
    /// ジャンプの連打で結果を飛ばさないこと（I01）を分けて確かめる。I04 は待ち時間 0 で確かめる。
    /// </summary>
    public sealed class ResultInputTests
    {
        private const double Tick = 1.0 / Units.TickRate;
        private const int Guard = RunnerFlow.DefaultResultGuardTicks;

        /// <summary>何もしなければ、中央の壁に必ずぶつかる。</summary>
        private static readonly RunRules _rules = RunRules.Build(new RunConfig(), new[]
        {
            new ChunkSpec { Name = "wall", Tier = 1, Weight = 1, Rows = new[] { "...", "...", "...", ".W.", "...", "..." } },
        });

        private static readonly RunRules _deadlineRules = RunRules.Build(new RunConfig(), new[]
        {
            new ChunkSpec { Name = "wall", Tier = 1, Weight = 1, Rows = new[] { "...", "...", ".W.", "...", "...", "..." } },
        });

        private static readonly double _crash = CrashTime();

        private static RunnerFlow Started(int guard = Guard)
        {
            var flow = new RunnerFlow(_rules, 1, guard);
            flow.ApplyNow(Intent.Of(IntentKind.Submit, 0));
            return flow;
        }

        private static double CrashTime() => new InputDesk(Started()).RunUntilCrash();

        /// <summary>ぶつかった直後の試合と、その窓口。</summary>
        private static (RunnerFlow Flow, InputDesk Desk) Crashed(int guard = Guard)
        {
            var flow = Started(guard);
            var desk = new InputDesk(flow);
            desk.RunUntilCrash();
            return (flow, desk);
        }

        // ---- I04：受け取った時の画面にだけ効く

        [Test]
        public void ReceivedWhilePlaying_DoesNotActOnTheResult(
            [Values(IntentKind.Submit, IntentKind.SharedSubmit, IntentKind.Restart, IntentKind.BackToTitle, IntentKind.TogglePause)] IntentKind kind,
            [Values(0, 1, 6)] int millisecondsAfter)
        {
            // 衝突の Tick を進めるのと同じフレームに届く：受け取った時に見えていたのはプレイ中の画面。
            var flow = Started(guard: 0);
            var desk = new InputDesk(flow);
            var at = _crash + (millisecondsAfter / 1000.0);
            desk.Run(_crash - (Tick / 2), Tick);
            desk.At(at, kind);
            desk.Frame(at + .001);
            Assert.That(desk.ReceivedOn, Is.EqualTo(new[] { AppScreen.Playing }));
            Assert.That((flow.Screen, flow.Run?.Seed), Is.EqualTo((AppScreen.Result, (int?)1)));
            desk.Run(_crash + 1, Tick);
            Assert.That((flow.Screen, flow.Run?.Seed), Is.EqualTo((AppScreen.Result, (int?)1)), "次のフレームからも効かない");
        }

        [Test]
        public void PressedBeforeTheCrash_ButDeliveredAfterIt_DoesNotActOnTheResult(
            [Values(IntentKind.Submit, IntentKind.SharedSubmit, IntentKind.Restart, IntentKind.BackToTitle)] IntentKind kind)
        {
            // 入力を読み終えてから時計を進めるまでの間に押された操作は、次のフレームで、押した時刻のまま届く。
            var (flow, _) = Crashed(guard: 0);
            flow.ApplyNow(Intent.Of(kind, _crash - .001));
            Assert.That((flow.Screen, flow.Run?.Seed), Is.EqualTo((AppScreen.Result, (int?)1)));
        }

        [Test]
        public void ReceivedOnTheResult_ActsAtOnce_EvenAtTheTimeOfTheCrash([Values(0, 1, 20)] int millisecondsAfter)
        {
            foreach (var kind in new[] { IntentKind.Submit, IntentKind.Restart })
            {
                var (flow, _) = Crashed();
                flow.ApplyNow(Intent.Of(kind, _crash + (millisecondsAfter / 1000.0)));
                Assert.That((flow.Screen, flow.Run!.Seed), Is.EqualTo((AppScreen.Playing, 2)), $"{kind} は待たせない");
            }

            var (toTitle, _) = Crashed();
            toTitle.ApplyNow(Intent.Of(IntentKind.BackToTitle, _crash + (millisecondsAfter / 1000.0)));
            Assert.That(toTitle.Screen, Is.EqualTo(AppScreen.Title));
        }

        [Test]
        public void OldInput_DoesNotComeBack_WhenTheSameKindOfScreenReturns()
        {
            var (flow, _) = Crashed(guard: 0);
            var firstResult = flow.ScreenVersion;
            flow.ApplyNow(Intent.Of(IntentKind.Restart, 10));
            var secondRun = flow.ScreenVersion;
            for (var t = 1; t < 10_000 && flow.Screen == AppScreen.Playing; t++) { flow.Advance(10 + (t * Tick)); }
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Result));
            flow.Apply(Intent.Of(IntentKind.Submit, 30), firstResult);
            Assert.That((flow.Screen, flow.Run!.Seed), Is.EqualTo((AppScreen.Result, 2)), "1 試合目の結果で受け取った決定");

            flow.ApplyNow(Intent.Of(IntentKind.Submit, 31));
            Assert.That(flow.Run!.Seed, Is.EqualTo(3));
            flow.Apply(Intent.Press(RunMove.Jump, 31.01), secondRun);
            flow.Apply(Intent.Of(IntentKind.TogglePause, 31.01), secondRun);
            Assert.That((flow.Screen, flow.PendingCount), Is.EqualTo((AppScreen.Playing, 0)), "2 試合目で受け取った操作");
        }

        [Test]
        public void EveryScreenChange_DropsWhatWasReceivedBeforeIt()
        {
            // 同じフレームで受け取った 2 つ目の操作は、1 つ目で替わった画面には効かない。次のフレームで受け取れば効く。
            foreach (var (first, second, after, next) in new[]
            {
                (IntentKind.TogglePause, IntentKind.Submit, AppScreen.Paused, AppScreen.Playing),
                (IntentKind.TogglePause, IntentKind.BackToTitle, AppScreen.Paused, AppScreen.Title),
                (IntentKind.TogglePause, IntentKind.TogglePause, AppScreen.Paused, AppScreen.Playing),
            })
            {
                var flow = Started();
                var desk = new InputDesk(flow);
                desk.Run(.5, Tick);
                desk.At(.501, first).At(.502, second);
                desk.Frame(.51);
                Assert.That(flow.Screen, Is.EqualTo(after), $"{first} → {second}");
                desk.At(.511, second);
                desk.Frame(.52);
                Assert.That(flow.Screen, Is.EqualTo(next), $"{first} → 次のフレームで {second}");
            }

            // 一時停止からの再開・タイトルへ・始め直しと、タイトルからの開始。
            foreach (var (first, after) in new[] { (IntentKind.Submit, AppScreen.Playing), (IntentKind.Restart, AppScreen.Playing), (IntentKind.BackToTitle, AppScreen.Title) })
            {
                var flow = Started();
                var desk = new InputDesk(flow);
                desk.Run(.5, Tick);
                flow.ApplyNow(Intent.Of(IntentKind.TogglePause, .5));
                desk.At(.501, first).At(.502, IntentKind.TogglePause).At(.503, IntentKind.Submit);
                desk.Frame(.51);
                Assert.That(flow.Screen, Is.EqualTo(after), $"一時停止 → {first}");
            }

            var title = new RunnerFlow(_rules, 1);
            var start = new InputDesk(title).At(.001, IntentKind.SharedSubmit).At(.002, IntentKind.TogglePause);
            start.Frame(.01);
            Assert.That((title.Screen, title.PendingCount), Is.EqualTo((AppScreen.Playing, 0)));
        }

        // ---- I01：ぶつかった直後の Space では始め直さない

        [TestCase(-1, false)]
        [TestCase(0, false)]
        [TestCase(1, false)]
        [TestCase(Guard - 1, false)]
        [TestCase(Guard, true)]
        [TestCase(Guard + 1, true)]
        [TestCase(600, true)]
        public void Space_RestartsFromTheTickTheWaitEnds(int ticksAfter, bool restarts)
        {
            // 待ちは「ぶつかった Tick から数えて、ちょうど Guard Tick 経ったところ」で終わる。
            var flow = Started();
            var desk = new InputDesk(flow).At(_crash + (ticksAfter * Tick), IntentKind.SharedSubmit);
            desk.Run(_crash + (ticksAfter * Tick) + .1, Tick);
            Assert.That((flow.Screen, flow.Run!.Seed), Is.EqualTo(restarts ? (AppScreen.Playing, 2) : (AppScreen.Result, 1)));
        }

        [Test]
        public void TheWaitEndsExactlyAtTheBoundary([Values(1, 9, 15, 24, 60)] int guard)
        {
            var boundary = _crash + (guard * Tick);
            var (early, _) = Crashed(guard);
            early.ApplyNow(Intent.Of(IntentKind.SharedSubmit, boundary - 1e-6));
            Assert.That(early.Screen, Is.EqualTo(AppScreen.Result));
            early.ApplyNow(Intent.Of(IntentKind.SharedSubmit, boundary + 1e-9));
            Assert.That(early.Screen, Is.EqualTo(AppScreen.Playing));
        }

        [Test]
        public void Space_UsesTheResultDeadline(
            [Values(0d, .1, 60d, 300d, 1000d, 10000d)] double start,
            [Values(false, true)] bool pause,
            [Values(9, 15, 24)] int guard,
            [Values(-1, 0, 1)] int side)
        {
            var flow = new RunnerFlow(_deadlineRules, 1, guard);
            flow.ApplyNow(Intent.Of(IntentKind.Submit, start));
            var origin = start;
            if (pause)
            {
                flow.Advance(start + .055);
                flow.ApplyNow(Intent.Of(IntentKind.TogglePause, start + .06));
                origin = start + 1.125;
                flow.ApplyNow(Intent.Of(IntentKind.Submit, origin));
            }

            var previous = flow.Run!.Ticks;
            for (var i = 1; i <= 300 && flow.Screen == AppScreen.Playing; i++)
            {
                flow.Advance(origin + ((i + .5) * Tick));
            }

            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Result));
            Assert.That(flow.Run.Ticks, Is.EqualTo(234));
            var crash = origin + ((flow.Run.Ticks - previous) / (double)Units.TickRate);
            var deadline = crash + (guard / (double)Units.TickRate);
            var at = BitConverter.Int64BitsToDouble(BitConverter.DoubleToInt64Bits(deadline) + side);
            flow.ApplyNow(Intent.Of(IntentKind.SharedSubmit, at));
            Assert.That(flow.Screen, Is.EqualTo(side < 0 ? AppScreen.Result : AppScreen.Playing));
        }

        [Test]
        public void DelayedKey_CannotResumeAfterFocusReturns([Values(.105, .15)] double pressed)
        {
            var flow = Started();
            flow.Advance(.1);
            flow.SetFocus(false, .11);
            flow.SetFocus(true, .2);
            flow.ApplyNow(Intent.Of(IntentKind.TogglePause, pressed));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Paused));
            flow.ApplyNow(Intent.Of(IntentKind.TogglePause, .2));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing));
        }

        [Test]
        public void Mashing_DoesNotExtendTheWait_AndIsNotSavedForLater()
        {
            var (flow, desk) = Crashed();
            for (var i = 1; i * 3 < Guard; i++) { desk.At(_crash + (i * 3 * Tick), IntentKind.SharedSubmit); }
            desk.Run(_crash + 3, Tick);
            Assert.That((flow.Screen, flow.PendingCount), Is.EqualTo((AppScreen.Result, 0)), "待ちの間の押下を後から実行しない");

            var (mashed, mashDesk) = Crashed();
            for (var i = 1; i <= Guard; i++) { mashDesk.At(_crash + (i * Tick), IntentKind.SharedSubmit); }
            mashDesk.Run(_crash + ((Guard + 1) * Tick), Tick);
            Assert.That((mashed.Screen, mashed.Run!.Seed), Is.EqualTo((AppScreen.Playing, 2)), "連打しても、待ちが終わった最初の押下で始まる");
        }

        [Test]
        public void OneSpace_StartsOneRun_WithoutJumping_AndLeavesNoWaitBehind()
        {
            var (flow, desk) = Crashed();
            var at = _crash + .5;
            desk.At(at, IntentKind.SharedSubmit);
            desk.Run(at + (3.5 * Tick), Tick);
            Assert.That((desk.Seeds.Count, desk.Seeds[^1]), Is.EqualTo((2, 2)), "シードは 1 回だけ進む");
            Assert.That((flow.PendingCount, flow.Run!.Body.Vertical.Y), Is.EqualTo((0, 0)), "始めた Space では跳ばない");

            // 新しい試合の初めの状態は、起動して 2 のシードで始めた試合と同じ。
            var fresh = new RunnerFlow(_rules, 2);
            fresh.ApplyNow(Intent.Of(IntentKind.Submit, 0));
            while (fresh.Run!.Ticks < flow.Run.Ticks) { fresh.StepTick(); }
            Assert.That(flow.Run.Hash(), Is.EqualTo(fresh.Run.Hash()));

            // 始めてすぐの Space はジャンプ。前の結果の待ちは残らない。
            desk.At(at + (4 * Tick), IntentKind.SharedSubmit);
            desk.Run(at + (8 * Tick), Tick);
            Assert.That(flow.Run.Body.Vertical.Y, Is.GreaterThan(0));

            // 次の結果では、待ちを最初から数え直す。
            var again = desk.RunUntilCrash(at);
            desk.At(again + ((Guard - 2) * Tick), IntentKind.SharedSubmit).At(again + ((Guard + 2) * Tick), IntentKind.SharedSubmit);
            desk.Run(again + (Guard * Tick), Tick);
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Result));
            desk.Run(again + ((Guard + 3) * Tick), Tick);
            Assert.That((flow.Screen, flow.Run.Seed), Is.EqualTo((AppScreen.Playing, 3)));
        }

        [Test]
        public void TheWait_FollowsTheClock_ThroughFocusLossAndLongFrames()
        {
            var (flow, desk) = Crashed();
            flow.SetFocus(false, _crash + .01);
            desk.At(_crash + .3, IntentKind.SharedSubmit);
            desk.Run(_crash + .35, Tick);
            flow.SetFocus(true, _crash + .35);
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Result), "失っている間の押下は効かない");
            desk.Run(_crash + .4, Tick);
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Result), "戻っても後から効かない");
            desk.At(_crash + .45, IntentKind.SharedSubmit);
            desk.Run(_crash + .5, Tick);
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing), "離れている間も待ちは進む");

            // 時間が大きく飛んでも、押した時刻だけで決まる。
            var (jumped, jumpDesk) = Crashed();
            jumpDesk.At(_crash + .1, IntentKind.SharedSubmit).At(_crash + 5, IntentKind.SharedSubmit);
            jumpDesk.Frame(_crash + 4);
            Assert.That(jumped.Screen, Is.EqualTo(AppScreen.Result));
            jumpDesk.Frame(_crash + 6);
            Assert.That((jumped.Screen, jumped.Run!.Seed), Is.EqualTo((AppScreen.Playing, 2)));
        }

        [Test]
        public void Space_StillStartsAndResumesWithoutWaiting()
        {
            var flow = new RunnerFlow(_rules, 1);
            flow.ApplyNow(Intent.Of(IntentKind.SharedSubmit, 0));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing));
            flow.ApplyNow(Intent.Of(IntentKind.TogglePause, Tick));
            flow.ApplyNow(Intent.Of(IntentKind.SharedSubmit, Tick + .001));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing));
        }

        // ---- フレームの分け方

        private static readonly double[][] _pacings =
        {
            new[] { 1 / 30.0 }, new[] { 1 / 60.0 }, new[] { 1 / 120.0 }, new[] { 1 / 144.0 },
            new[] { 1 / 45.0 }, new[] { 1 / 90.0 }, // 30fps のフレームを 1〜4 回に分けたもの（30・60・120 と合わせて）
            new[] { .004, .021, .009, .033, .001 },
            new[] { .016, .016, .07, .016 }, // 一時的な処理落ち（1 フレーム 5 Tick の上限の中）
        };

        [Test]
        public void TheSameInput_GivesTheSameGame_ForEveryPacing()
        {
            // 走る間に 2 回跳び、ぶつかる前後に Space を連打し、待ちの後の Space で始め直して跳ぶ。
            // 衝突からの時刻は、どの刻みでも結果の画面で受け取られるように、最も長いフレーム（70 ms）より後に置く。
            (int Seed, uint Hash, AppScreen Screen, AppScreen[] Received) Play(double[] pacing)
            {
                var flow = Started();
                var desk = new InputDesk(flow)
                    .At(.5, IntentKind.SharedSubmit).At(1.503, IntentKind.SharedSubmit)
                    .At(_crash - .3, IntentKind.SharedSubmit).At(_crash - .1, IntentKind.SharedSubmit)
                    .At(_crash + .08, IntentKind.SharedSubmit).At(_crash + .17, IntentKind.SharedSubmit).At(_crash + .24, IntentKind.SharedSubmit)
                    .At(_crash + .33, IntentKind.SharedSubmit)
                    .At(_crash + .8, IntentKind.SharedSubmit);
                desk.Run(_crash + 1.5, pacing);
                desk.Frame(_crash + 1.5 + (Tick / 2));
                return (flow.Run!.Seed, flow.Run.Hash(), flow.Screen, desk.ReceivedOn.ToArray());
            }

            var expected = Play(_pacings[1]);
            Assert.That((expected.Seed, expected.Screen), Is.EqualTo((2, AppScreen.Playing)));
            foreach (var pacing in _pacings)
            {
                var actual = Play(pacing);
                var name = string.Join(",", pacing.Select(f => f.ToString("F4", CultureInfo.InvariantCulture)));
                Assert.That(actual.Received, Is.EqualTo(expected.Received), $"前提：受け取った画面が同じ（{name}）");
                Assert.That((actual.Seed, actual.Hash, actual.Screen), Is.EqualTo((expected.Seed, expected.Hash, expected.Screen)), name);
            }
        }

        [Test]
        public void SpaceInTheWait_NeverRestarts_ForAnyPacingOrPhase()
        {
            // 待ちの間の Space は、どの画面で受け取っても始め直さない。待ちが終わった後は必ず始め直す。
            foreach (var pacing in _pacings)
            {
                for (var ms = 0; ms <= 400; ms += 10)
                {
                    if (Math.Abs((ms / 1000.0) - (Guard * Tick)) < 1e-6) { continue; } // 境界は別のテスト
                    var flow = Started();
                    var desk = new InputDesk(flow).At(_crash + (ms / 1000.0), IntentKind.SharedSubmit);
                    desk.Run(_crash + .6, pacing);
                    Assert.That(flow.Run!.Seed, Is.EqualTo(ms / 1000.0 < Guard * Tick ? 1 : 2), $"{pacing[0]:F4} 秒、{ms} ms 後");
                }
            }
        }

        [Test]
        public void InvalidWait_IsRejected()
        {
            Assert.That(() => new RunnerFlow(_rules, 1, -1), Throws.TypeOf<ArgumentOutOfRangeException>());
            Assert.That(() => new RunnerFlow(_rules, 1, RunnerFlow.MaxResultGuardTicks + 1), Throws.TypeOf<ArgumentOutOfRangeException>());
            Assert.That(new RunnerFlow(_rules, 1).ResultGuardTicks * Tick, Is.EqualTo(.25).Within(1e-12));
        }

        [TestCase(.1)]
        [TestCase(.4)]
        public void FocusReturnDoesNotRestartTheSpaceWait(double delay)
        {
            var (flow, _) = Crashed();
            double restored = _crash + delay;
            double deadline = _crash + (Guard * Tick);
            flow.SetFocus(false, _crash + .01);
            flow.SetFocus(true, restored);
            flow.ApplyNow(Intent.Of(IntentKind.Submit, restored - .001));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Result));
            flow.ApplyNow(Intent.Of(IntentKind.SharedSubmit, Math.Max(restored, deadline)));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing));
        }

        [Test]
        public void GuardStartsOnTheFirstExecutedTickOfALongFrame()
        {
            var (reference, _) = Crashed();
            var flow = Started();
            for (long i = 1; i < reference.Run!.Ticks; i++) { flow.StepTick(); }
            flow.Advance(10);
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Result));
            double deadline = ((601.0 - RunnerFlow.MaxTicksPerFrame) / Units.TickRate) + (Guard * Tick);
            flow.ApplyNow(Intent.Of(IntentKind.SharedSubmit, deadline - .0001));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Result));
            flow.ApplyNow(Intent.Of(IntentKind.SharedSubmit, deadline));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing));
        }
    }
}
