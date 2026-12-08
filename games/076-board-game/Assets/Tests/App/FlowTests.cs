using System;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    public sealed class FlowTests
    {
        private static readonly int[] _oneSeed = { 7601 };

        private static PartyFlow NewFlow(int seed = 1, PlayConfig? play = null) => new(new PartyConfig(), play ?? new PlayConfig(), seed);

        private static void Press(PartyFlow flow, InputKey key, int value = 0, double time = double.NaN)
        {
            flow.Enqueue(Intent.Press(key, value, flow.InputVersion, time));
            flow.Advance(time);
        }

        /// <summary>タイトル → 遊び方 → 試合まで進めた Flow。</summary>
        private static PartyFlow Started(int seed = 1, PlayConfig? play = null)
        {
            var flow = NewFlow(seed, play);
            Press(flow, InputKey.Confirm);
            Press(flow, InputKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(flow.Phase, Is.EqualTo(PlayPhase.OrderReveal));
            return flow;
        }

        private static void StepUntil(PartyFlow flow, Func<PartyFlow, bool> until, int max = 100_000)
        {
            for (var i = 0; i < max && !until(flow); i++) { flow.StepTick(); }
            Assert.That(until(flow), Is.True, "条件に届かない");
        }

        /// <summary>人の番は Space で振り、それ以外は Tick を進めて結果まで。</summary>
        private static void PlayToResult(PartyFlow flow)
        {
            for (var i = 0; i < 200_000 && flow.Screen == FlowScreen.Playing; i++)
            {
                if (flow.CanRoll) { Press(flow, InputKey.Confirm); }
                else { flow.StepTick(); }
            }

            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
        }

        private static CommandRecord Last(PartyFlow flow) => flow.Find(flow.Executed)!.Value;

        [Test]
        public void ScreensFollowTitleHowToPlayingPauseResultAndRematch()
        {
            var flow = NewFlow(5);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Press(flow, InputKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.HowTo));
            Press(flow, InputKey.Back);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Press(flow, InputKey.Confirm);
            Press(flow, InputKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(flow.Seed, Is.EqualTo(5));
            Assert.That(flow.MatchNumber, Is.EqualTo(1));

            Press(flow, InputKey.Back);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Press(flow, InputKey.Back);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));

            PlayToResult(flow);
            Assert.That(flow.Match!.Status, Is.EqualTo(MatchStatus.Finished));
            Assert.That(flow.View.Matches(flow.Match), Is.True);

            Press(flow, InputKey.Rematch);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(flow.Seed, Is.EqualTo(6), "再戦は新しいシード");
            Assert.That(flow.MatchNumber, Is.EqualTo(2));
            Assert.That(flow.Executed, Is.GreaterThan(0));
            Assert.That(flow.Find(flow.Executed), Is.Null, "前の試合の記録は持たない");

            PlayToResult(flow);
            Press(flow, InputKey.Title);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(flow.Match, Is.Null);
        }

        [Test]
        public void ResultMenuStartsANewMatchOrGoesToTitle()
        {
            var flow = Started(8);
            PlayToResult(flow);
            Press(flow, InputKey.Down);
            Press(flow, InputKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Press(flow, InputKey.Confirm);
            Press(flow, InputKey.Confirm);
            Assert.That(flow.Seed, Is.EqualTo(9));
            PlayToResult(flow);
            Press(flow, InputKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(flow.Seed, Is.EqualTo(10));
        }

        [Test]
        public void HumanTurnWaitsForTheRollAndCpuTurnsRunByThemselves()
        {
            var flow = Started(3);
            StepUntil(flow, f => f.CanRoll);
            Assert.That(flow.TurnSeat, Is.EqualTo(PartyFlow.HumanSeat));
            var executed = flow.Executed;
            for (var i = 0; i < 1000; i++) { flow.StepTick(); }
            Assert.That(flow.CanRoll, Is.True, "人の番は待つ");
            Assert.That(flow.Executed, Is.EqualTo(executed));

            Press(flow, InputKey.Confirm);
            Assert.That(flow.Executed, Is.EqualTo(executed + 1));
            Assert.That(Last(flow).Seat, Is.EqualTo(PartyFlow.HumanSeat));
            Assert.That(Last(flow).Result, Is.EqualTo(TurnResult.Done));
            Assert.That(flow.Phase, Is.EqualTo(PlayPhase.Animating));
        }

        [Test]
        public void DieChoiceThenSpaceInTheSameFrameRollsTheChosenDie()
        {
            var flow = Started(4);
            StepUntil(flow, f => f.CanRoll);
            var version = flow.InputVersion;
            flow.Enqueue(Intent.Press(InputKey.Die, (int)DieKind.Small, version, double.NaN));
            flow.Enqueue(Intent.Press(InputKey.Confirm, version));
            flow.Advance(double.NaN);
            Assert.That(Last(flow).Die, Is.EqualTo(DieKind.Small));
            Assert.That(flow.SelectedDie, Is.EqualTo(DieKind.Small), "選んだ種類は次の番にも残る");
            Assert.That(flow.View.Face, Is.InRange(1, 3));
        }

        [Test]
        public void TwoSpacesInOneFrameRollOnce()
        {
            var flow = Started(6);
            StepUntil(flow, f => f.CanRoll);
            var executed = flow.Executed;
            var version = flow.InputVersion;
            flow.Enqueue(Intent.Press(InputKey.Confirm, version));
            flow.Enqueue(Intent.Press(InputKey.Confirm, version));
            flow.Advance(double.NaN);
            Assert.That(flow.Executed, Is.EqualTo(executed + 1));
        }

        [Test]
        public void SpacePressedDuringAnimationDoesNotRollTheNextHumanTurn()
        {
            var flow = Started(7);
            StepUntil(flow, f => f.Phase == PlayPhase.Animating || f.Phase == PlayPhase.CpuThinking);
            var executed = flow.Executed;

            // 演出中の版で押した Space：人の番に移ってから当てても捨てる。
            flow.Enqueue(Intent.Press(InputKey.Confirm, flow.InputVersion));
            StepUntil(flow, f => f.CanRoll);
            var cpuRolls = flow.Executed - executed;
            flow.Advance(double.NaN);
            Assert.That(flow.Executed, Is.EqualTo(executed + cpuRolls), "古い版の Space は当たらない");
            Assert.That(flow.CanRoll, Is.True);
        }

        [Test]
        public void TicksThatChangeThePhaseDropTheRestOfTheFrame()
        {
            var play = new PlayConfig { OrderRevealTicks = 30 };
            var flow = NewFlow(2, play);
            Press(flow, InputKey.Confirm, time: 0);
            Press(flow, InputKey.Confirm, time: 0);
            Assert.That(flow.Phase, Is.EqualTo(PlayPhase.OrderReveal));
            var version = flow.InputVersion;

            // 2 秒後に押した Escape：その時刻まで進めると並びの表示が終わって段階が変わるので、捨てる（一時停止にならない）。
            flow.Enqueue(Intent.Press(InputKey.Back, version, 2.0));
            flow.Advance(2.0);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(flow.Phase, Is.Not.EqualTo(PlayPhase.OrderReveal));
        }

        [Test]
        public void ConfirmSkipsTheOrderReveal()
        {
            var flow = Started(9);
            var version = flow.InputVersion;
            Press(flow, InputKey.Confirm);
            Assert.That(flow.InputVersion, Is.Not.EqualTo(version));
            Assert.That(flow.Phase, Is.Not.EqualTo(PlayPhase.OrderReveal));
        }

        [Test]
        public void PauseStopsTicksAndFocusLossPausesAndClearsInput()
        {
            var flow = NewFlow(10);
            Press(flow, InputKey.Confirm, time: 0);
            Press(flow, InputKey.Confirm, time: 0);
            flow.Advance(1.0);
            var executed = flow.Executed;
            var viewVersion = flow.View.Version;

            Press(flow, InputKey.Back, time: 1.0);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            flow.Advance(100.0);
            Assert.That(flow.Executed, Is.EqualTo(executed), "一時停止の間は CPU も振らない");
            Assert.That(flow.View.Version, Is.EqualTo(viewVersion));

            Press(flow, InputKey.Back, time: 100.0);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            flow.Enqueue(Intent.Press(InputKey.Fast, flow.InputVersion, 100.0));
            flow.SetFocus(false);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Assert.That(flow.QueuedIntents, Is.EqualTo(0));
            flow.Advance(200.0);
            Assert.That(flow.Fast, Is.False);
            flow.SetFocus(true);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused), "戻っても自動では再開しない");
        }

        [Test]
        public void FastForwardMultipliesTheTickRate()
        {
            var play = new PlayConfig { TicksPerSecond = 30, FastMultiplier = 4, OrderRevealTicks = 120, MaxTicksPerFrame = 1000 };
            var slow = NewFlow(11, play);
            var fast = NewFlow(11, play);
            foreach (var flow in new[] { slow, fast })
            {
                Press(flow, InputKey.Confirm, time: 0);
                Press(flow, InputKey.Confirm, time: 0);
            }

            Press(fast, InputKey.Fast, time: 0);
            Assert.That(fast.Fast, Is.True);
            slow.Advance(1.5);
            fast.Advance(1.5);
            Assert.That(slow.Phase, Is.EqualTo(PlayPhase.OrderReveal), "等速では 45 Tick");
            Assert.That(fast.Phase, Is.Not.EqualTo(PlayPhase.OrderReveal), "早送りでは 180 Tick");
        }

        [Test]
        public void DieKeysOutsideTheMatchAndUnknownValuesAreIgnored()
        {
            var flow = NewFlow(12);
            Press(flow, InputKey.Die, (int)DieKind.Small);
            Assert.That(flow.SelectedDie, Is.EqualTo(DieKind.Normal));
            Press(flow, InputKey.Confirm);
            Press(flow, InputKey.Confirm);
            Press(flow, InputKey.Die, 7);
            Assert.That(flow.SelectedDie, Is.EqualTo(DieKind.Normal));
            Press(flow, InputKey.Die, (int)DieKind.Small);
            Assert.That(flow.SelectedDie, Is.EqualTo(DieKind.Small));
        }

        [Test]
        public void FinishedMatchIgnoresRollsAndViewMatchesTheCore()
        {
            var flow = Started(13);
            PlayToResult(flow);
            var executed = flow.Executed;
            var hash = flow.Match!.Hash();
            Press(flow, InputKey.Die, (int)DieKind.Small);
            flow.StepTick();
            Assert.That(flow.Executed, Is.EqualTo(executed));
            Assert.That(flow.Match.Hash(), Is.EqualTo(hash));
            Assert.That(flow.View.Finished, Is.True);
            Assert.That(flow.TakeToast().StartsWith("あなた", StringComparison.Ordinal), Is.True);
        }

        [Test]
        public void SameSeedEndsTheSameRegardlessOfFrameRate()
        {
            // 時刻付きの入力と Tick の時計なので、フレームの刻みが違っても同じ試合になる（022）。
            uint? expected = null;
            foreach (var fps in new[] { 30, 60, 144, 17 })
            {
                var flow = NewFlow(21);
                Press(flow, InputKey.Confirm, time: 0);
                Press(flow, InputKey.Confirm, time: 0);
                var pilot = new Pilot(flow);
                var frame = 0;
                while (flow.Screen != FlowScreen.Result && frame < 1_000_000)
                {
                    frame++;
                    pilot.Step();
                    flow.Advance((double)frame / fps);
                }

                pilot.Finish();
                Assert.That(pilot.Clean, Is.True, string.Join(" / ", pilot.Failures));
                var hash = flow.Match!.Hash();
                expected ??= hash;
                Assert.That(hash, Is.EqualTo(expected.Value), $"{fps} fps");
            }
        }

        [Test]
        public void PilotVerifiesEveryKeyIncludingTheLastTurnOfTheMatch()
        {
            // 人が最後の手番の試合：最後の Space は試合が終わった後の Finish で照合する。
            var seed = 1;
            while (PartyMatch.Create(new PartyConfig(), StandardBoard.Create(), seed).OrderAt(PartyConfig.Players - 1) != PartyFlow.HumanSeat) { seed++; }
            var result = Playability.Play(new PartyConfig(), new PlayConfig(), seed);
            Assert.That(result.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(result.Clean, Is.True, result.ToString());
            Assert.That(result.Rolls, Is.InRange(1, 10));
            Assert.That(result.Sent, Is.GreaterThanOrEqualTo(result.Rolls));
        }

        [Test]
        public void PilotCountsADroppedKeyAsAFailure()
        {
            var flow = Started(14);
            var pilot = new Pilot(flow);
            StepUntil(flow, f => f.CanRoll);
            pilot.Step();
            Assert.That(pilot.Sent, Is.EqualTo(1));
            flow.SetFocus(false);
            flow.Advance(double.NaN);
            pilot.Step();
            Assert.That(pilot.Failures, Has.Count.EqualTo(1));
            Assert.That(pilot.Clean, Is.False);
        }

        [Test]
        public void ProductSettingsArePlayable()
        {
            Assert.That(Playability.Problems(new PartyConfig(), new PlayConfig()), Is.Empty);
        }

        [Test]
        public void BrokenSettingsAreReported()
        {
            Assert.That(Playability.Problems(new PartyConfig { Rounds = 0 }, new PlayConfig()), Is.Not.Empty);
            Assert.That(Playability.Problems(new PartyConfig(), new PlayConfig { CpuMistakePercent = 101 }), Is.Not.Empty);
            Assert.Throws<ArgumentException>(() => _ = new PartyFlow(new PartyConfig { MaxCoins = 0 }, new PlayConfig(), 1));
        }

        [Test]
        public void PlayabilityNoticesAnEventNobodyLandsOn()
        {
            // 1 ラウンドで 1 試合だけなら、止まらない種類が残る。
            var problems = Playability.Problems(new PartyConfig { Rounds = 1 }, new PlayConfig(), _oneSeed);
            Assert.That(problems, Is.Not.Empty);
            Assert.That(string.Join("\n", problems).Contains("誰も止まりません", StringComparison.Ordinal), Is.True);
        }

        [Test]
        public void ZeroDurationsStillReachTheResult()
        {
            var play = new PlayConfig { OrderRevealTicks = 0, CpuThinkTicks = 0, RollTicks = 0, StepTicks = 0, LandTicks = 0, EffectTicks = 0, RoundTicks = 0 };
            var result = Playability.Play(new PartyConfig(), play, 15);
            Assert.That(result.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(result.Clean, Is.True, result.ToString());
        }
    }
}
