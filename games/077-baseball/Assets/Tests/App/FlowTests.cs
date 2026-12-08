using System;
using System.Collections.Generic;
using System.Linq;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    public sealed class FlowTests
    {
        private static readonly int[] _oneSeed = { 7701 };

        private static BallFlow Start(int seed = 1, FlowConfig? flowConfig = null)
        {
            var flow = new BallFlow(new BallConfig(), flowConfig ?? new FlowConfig(), seed);
            Press(flow, InputKey.Confirm, 0);
            Press(flow, InputKey.Confirm, 0);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            return flow;
        }

        private static int Press(BallFlow flow, InputKey key, double time, int value = 1)
        {
            var ticket = flow.Enqueue(Intent.Press(key, value, flow.InputVersion, time));
            flow.Advance(time);
            return ticket;
        }

        /// <summary>60fps のフレームで時計を進める（1 フレームの Tick の上限に掛からないように）。</summary>
        private static void Run(BallFlow flow, double from, double to)
        {
            for (var t = from + (1.0 / 60); t < to; t += 1.0 / 60) { flow.Advance(t); }
            flow.Advance(to);
        }

        /// <summary>試合中の Tick を、条件が成り立つまで進める（上限つき）。</summary>
        private static void TickUntil(BallFlow flow, Func<BallGame, bool> done, int limit = 20000)
        {
            for (var i = 0; i < limit; i++)
            {
                if (done(flow.Game!)) { return; }
                flow.StepTick();
            }

            Assert.Fail("条件に届きません");
        }

        [Test]
        public void TitleHowToPlayResultRematchAndTitle()
        {
            var flow = new BallFlow(new BallConfig(), new FlowConfig(), 5);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Press(flow, InputKey.Confirm, 0);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.HowTo));
            Press(flow, InputKey.Back, 0);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Press(flow, InputKey.Confirm, 0);
            Press(flow, InputKey.Confirm, 0);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(flow.Seed, Is.EqualTo(5));
            Assert.That(flow.HumanBats, Is.True, "人のチームが先攻");

            var pilot = new Pilot(flow);
            for (var frame = 1; frame < Playability.MaxFrames && flow.Screen == FlowScreen.Playing; frame++)
            {
                pilot.Step();
                flow.Advance(frame / 60.0);
            }

            pilot.Finish();
            Assert.That(pilot.Clean, Is.True, string.Join(" / ", pilot.Failures));
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(flow.Game!.IsFinished, Is.True);
            Assert.That(flow.TakeToast(), Is.EqualTo(Texts.Outcome(flow.Game)));

            Press(flow, InputKey.Rematch, 1000);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(flow.Seed, Is.EqualTo(6), "再戦は新しいシード");
            Assert.That(flow.MatchNumber, Is.EqualTo(2));
            Assert.That(flow.Game.Phase, Is.EqualTo(BallPhase.PitchSelect));
            Press(flow, InputKey.Back, 1000);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Press(flow, InputKey.Title, 1000);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(flow.Game, Is.Null);
        }

        [Test]
        public void SameKeysAtAnyFrameRateGiveTheSameGame()
        {
            // 同じ時刻のキー操作を 30〜240fps と不規則な間隔で届けて、同じ状態になる（022）。
            var keys = new List<(double Time, InputKey Key, int Value)>
            {
                (0.50, InputKey.Right, 1), (0.81, InputKey.Up, 1), (0.93, InputKey.Right, 0), (1.02, InputKey.Up, 0),
                (1.74, InputKey.Confirm, 1),
                (3.10, InputKey.Left, 1), (3.37, InputKey.Left, 0),
            };
            var hashes = new List<uint>();
            foreach (var frames in new Func<int, double>[] { i => i / 30.0, i => i / 60.0, i => i / 144.0, i => i / 240.0, Irregular })
            {
                var flow = Start(3);
                var next = 0;
                for (var i = 1; ; i++)
                {
                    var now = frames(i);
                    if (now > 6) { break; }
                    while (next < keys.Count && keys[next].Time <= now)
                    {
                        var (time, key, value) = keys[next++];
                        flow.Enqueue(Intent.Press(key, value, flow.InputVersion, time));
                    }

                    flow.Advance(now);
                }

                flow.Advance(6.0);
                hashes.Add(flow.Game!.Hash());
                Assert.That(flow.Ticks, Is.EqualTo(360));
            }

            Assert.That(hashes, Is.All.EqualTo(hashes[0]));
        }

        private static double Irregular(int i) => (i * 0.011) + (i % 7 * 0.003);

        [Test]
        public void SwingIsAppliedAtTheTickOfItsTime()
        {
            var flow = Start(1);
            var frame = 0;
            while (flow.Game!.Phase != BallPhase.InFlight) { flow.Advance(++frame / 60.0); }
            var phaseTick = flow.Game.PhaseTick;
            // 3 Tick 後の時刻のスイングは、次のフレームにまとめて届いても、その Tick まで進めてから当たる。
            var time = (flow.Ticks + 3 + 0.5) / BallConfig.TicksPerSecond;
            var ticket = flow.Enqueue(Intent.Press(InputKey.Confirm, 1, flow.InputVersion, time));
            flow.Advance(time + 0.1);
            Assert.That(flow.Find(ticket)!.Value.Command, Is.EqualTo(CommandKind.Swing));
            Assert.That(flow.Game.SwingTick, Is.EqualTo(phaseTick + 3));
        }

        [Test]
        public void SecondConfirmInTheSameFrameDoesNotRelease()
        {
            var flow = Start(1);
            TickUntil(flow, g => g.FieldingTeam == BallFlow.HumanTeam && g.Phase == BallPhase.PitchSelect);
            var version = flow.InputVersion;
            var first = flow.Enqueue(Intent.Press(InputKey.Confirm, version));
            var second = flow.Enqueue(Intent.Press(InputKey.Confirm, version));
            flow.Advance(double.NaN);
            Assert.That(flow.Find(first)!.Value.Command, Is.EqualTo(CommandKind.StartPitch));
            Assert.That(flow.Find(second), Is.Null, "版が進んだので 2 回目は捨てる（046）");
            Assert.That(flow.Game!.Phase, Is.EqualTo(BallPhase.Windup));
        }

        [Test]
        public void HumanPitchUsesTheSelectedKindAndCourse()
        {
            var flow = Start(1);
            TickUntil(flow, g => g.FieldingTeam == BallFlow.HumanTeam && g.Phase == BallPhase.PitchSelect);
            Assert.That(flow.Find(Press(flow, InputKey.Kind, double.NaN, (int)PitchKind.Curve))!.Value.Effect, Is.EqualTo(InputEffect.Selected));
            Press(flow, InputKey.Left, double.NaN);
            Press(flow, InputKey.Left, double.NaN);
            Press(flow, InputKey.Left, double.NaN);
            Press(flow, InputKey.Down, double.NaN);
            Assert.That(flow.SelectedCourse, Is.EqualTo(new Course(-2, -1)), "端で止まる");
            Press(flow, InputKey.Confirm, double.NaN);
            Assert.That(flow.Game!.PitchKind, Is.EqualTo(PitchKind.Curve));
            Assert.That(flow.Game.Course, Is.EqualTo(new Course(-2, -1)));
            for (var i = 0; i < flow.Game.Config.GaugeRiseTicks; i++) { flow.StepTick(); }
            Press(flow, InputKey.Confirm, double.NaN);
            Assert.That(flow.Game.Phase, Is.EqualTo(BallPhase.InFlight));
            Assert.That(flow.Game.Flight!.Value.Scatter, Is.EqualTo(default(IntGeometry.Vec2i)), "ゲージの頂点で離せばぶれ 0");
        }

        [Test]
        public void HeldArrowsSteerTheCursorAndReleasesAreNeverLost()
        {
            var flow = Start(1);
            var start = flow.Game!.Cursor;
            Press(flow, InputKey.Right, double.NaN);
            flow.StepTick();
            flow.StepTick();
            Assert.That(flow.Game.Cursor.X, Is.EqualTo(start.X + (2 * flow.Game.Config.CursorSpeed)));

            // 版が古い解放でも押している状態から外す（押したままにならない、035）。
            flow.Enqueue(Intent.Release(InputKey.Right, flow.InputVersion - 1));
            flow.Advance(double.NaN);
            var stopped = flow.Game.Cursor;
            flow.StepTick();
            Assert.That(flow.Game.Cursor, Is.EqualTo(stopped));
            Assert.That(flow.Game.SteerX, Is.Zero);
        }

        [Test]
        public void ArrowReleasesAreKeptEvenWhenTheQueueIsFull()
        {
            var flow = Start(1);
            Press(flow, InputKey.Right, double.NaN);
            Assert.That(flow.Game!.SteerX, Is.EqualTo(1));

            // 列を上限まで埋める（打つ側の球種のキーは何もしない）。押下は捨てるが、解放は受け付ける（P2-5）
            for (var i = 0; i < BallFlow.MaxQueuedIntents; i++) { Assert.That(flow.Enqueue(Intent.Press(InputKey.Kind, 1, flow.InputVersion, double.NaN)), Is.Not.Zero); }
            Assert.That(flow.Enqueue(Intent.Press(InputKey.Left, flow.InputVersion)), Is.Zero, "あふれた押下は捨てる");
            Assert.That(flow.Enqueue(Intent.Release(InputKey.Right, flow.InputVersion)), Is.Not.Zero, "あふれていても解放は受け付ける");
            flow.Advance(double.NaN);
            Assert.That(flow.Game.SteerX, Is.Zero, "離した → は押したままにならない");
            var stopped = flow.Game.Cursor;
            flow.StepTick();
            Assert.That(flow.Game.Cursor, Is.EqualTo(stopped));
        }

        [Test]
        public void HeldArrowsAreForgottenWhenTheSidesChange()
        {
            var flow = Start(1);
            Press(flow, InputKey.Up, double.NaN);
            Assert.That(flow.Game!.SteerY, Is.EqualTo(1));
            TickUntil(flow, g => g.Half == HalfInning.Bottom);
            // 裏は操縦役に投げさせ、次の表まで進める。
            var pilot = new Pilot(flow);
            while (flow.Game.Half == HalfInning.Bottom)
            {
                pilot.Step();
                flow.Advance(double.NaN);
                flow.StepTick();
            }

            // 表で押していた ↑ は忘れている：↓ を押すと下へ動く（覚えていれば ↑ と打ち消して 0）。
            Press(flow, InputKey.Down, double.NaN);
            Assert.That(flow.Game.SteerY, Is.EqualTo(-1));
        }

        [Test]
        public void PauseStopsTheClockAndFocusLossPausesAndDropsInput()
        {
            var flow = Start(1);
            Run(flow, 0, 1.0);
            var ticks = flow.Ticks;
            Assert.That(ticks, Is.EqualTo(60));
            Press(flow, InputKey.Back, 1.0);
            flow.Advance(5.0);
            Assert.That(flow.Ticks, Is.EqualTo(ticks), "一時停止の間は Tick も止まる（044）");
            Press(flow, InputKey.Confirm, 5.0);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Run(flow, 5.0, 5.5);
            Assert.That(flow.Ticks, Is.EqualTo(ticks + 30), "再開した時刻から数える");

            Press(flow, InputKey.Right, 5.5);
            flow.Enqueue(Intent.Press(InputKey.Left, flow.InputVersion));
            flow.SetFocus(false);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Assert.That(flow.QueuedIntents, Is.Zero);
            Assert.That(flow.Game!.SteerX, Is.Zero, "押していた矢印も忘れる");
            flow.SetFocus(true);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused), "戻っても自動では再開しない");
        }

        [Test]
        public void FastForwardSkipsOnlyTheScenesWithoutHumanInput()
        {
            var flow = Start(1);
            Press(flow, InputKey.Fast, 0);
            Assert.That(flow.Fast, Is.True);
            Assert.That(flow.Game!.Phase, Is.EqualTo(BallPhase.PitchSelect));
            Assert.That(flow.Interactive, Is.True, "CPU が投球を選んでいる間も人はカーソルを動かせる（P2-6）");
            Assert.That(flow.Rate, Is.EqualTo(BallConfig.TicksPerSecond), "カーソルの速さは早送りで変わらない");
            var at = flow.Ticks;
            flow.Advance(10.0 / BallConfig.TicksPerSecond);
            Assert.That(flow.Ticks - at, Is.InRange(9, 11), "人が打つ場面は等速");

            // 1 球の判定を見せる間は早送り
            TickUntil(flow, g => g.Phase is BallPhase.PitchResult or BallPhase.InPlay);
            Assert.That(flow.Interactive, Is.False);
            Assert.That(flow.Rate, Is.EqualTo(BallConfig.TicksPerSecond * flow.FlowSettings.FastMultiplier));
        }

        [Test]
        public void MenusWrapAndQuitIsRequested()
        {
            var flow = new BallFlow(new BallConfig(), new FlowConfig(), 1);
            Press(flow, InputKey.Up, 0);
            Assert.That(flow.MenuIndex, Is.EqualTo(BallFlow.TitleQuit));
            Press(flow, InputKey.Confirm, 0);
            Assert.That(flow.QuitRequested, Is.True);
        }

        [Test]
        public void PilotFailsWhatItCouldNotVerify()
        {
            // 最後に送ったキーが当たる前に試合が終わった：照合できないものは失敗に数える（069・071・073）。
            var flow = Start(1);
            TickUntil(flow, g => g.FieldingTeam == BallFlow.HumanTeam && g.Phase == BallPhase.PitchSelect);
            var pilot = new Pilot(flow);
            pilot.Step();
            Assert.That(pilot.Sent, Is.EqualTo(1));
            pilot.Finish();
            Assert.That(pilot.Clean, Is.False);
            Assert.That(pilot.Failures, Has.Some.Contains("届かずに試合が終わった"));
        }

        [Test]
        public void ProductSettingsArePlayable()
        {
            Assert.That(Playability.Problems(new BallConfig(), new FlowConfig()), Is.Empty);
        }

        [Test]
        public void UnhittableSettingsAreReported()
        {
            var config = new BallConfig { CursorRadiusBase = 1, CursorRadiusPerMeet = 0 };
            var problems = Playability.Problems(config, new FlowConfig(), _oneSeed);
            Assert.That(problems, Has.Some.Contains("安打が一度も起きません").Or.Some.Contains("設定："));
        }

        [Test]
        public void AutoReleaseBeforeTheTopOfTheGaugeIsReported()
        {
            // Core の範囲の中だが、ゲージが頂点に着く前に上限で自動に投げるので、リリースの時機が遊べない（P2-3）
            var config = new BallConfig { GaugeRiseTicks = 24, WindupLimitTicks = 10 };
            Assert.DoesNotThrow(config.Validate);
            var problems = Playability.Problems(config, new FlowConfig(), _oneSeed);
            Assert.That(problems.Any(p => p.Contains("頂点に着く前に自動で投げます", System.StringComparison.Ordinal)), Is.True, string.Join(" / ", problems));
            Assert.That(problems.Any(p => p.Contains("人のリリースが一度も受け付けられません", System.StringComparison.Ordinal)), Is.True, string.Join(" / ", problems));
        }

        [Test]
        public void AHumanWhoNeverHitsIsReportedEvenIfTheCpuScores()
        {
            // 人の席は振らない（振る割合 0）。CPU は打って得点するので、両チームの合計だけの検証なら通ってしまう（P2-4）
            var neverSwings = new PilotSkill(90, 3, 0, 0, 70, 3);
            var problems = Playability.Problems(new BallConfig(), new FlowConfig(), Playability.Seeds, neverSwings);
            bool Reported(string text) => problems.Any(p => p.Contains(text, System.StringComparison.Ordinal));
            Assert.That(Reported("人の打席で打球が一度も飛びません"), Is.True, string.Join(" / ", problems));
            Assert.That(Reported("人の打席で安打が一度も出ません"), Is.True);
            Assert.That(problems, Has.No.Member("安打が一度も起きません"), "両チームの合計では安打がある（CPU の安打）");
            Assert.That(problems, Has.No.Member("得点が一度も入りません"), "両チームの合計では得点がある");
        }

        [Test]
        public void PromptFollowsWhatTheHumanCanDo()
        {
            var flow = Start(1);
            Assert.That(Texts.Prompt(flow), Does.StartWith("矢印：ミートカーソル　球が来たら"));
            TickUntil(flow, g => g.Phase == BallPhase.InFlight);
            Assert.That(Texts.Prompt(flow), Does.Contain("Space：振る"));
            TickUntil(flow, g => g.FieldingTeam == BallFlow.HumanTeam && g.Phase == BallPhase.PitchSelect);
            Assert.That(Texts.Prompt(flow), Does.Contain("Space：投げる"));
        }
    }
}
