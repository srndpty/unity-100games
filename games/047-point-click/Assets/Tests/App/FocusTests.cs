using System.Linq;
using Game.Core.Rules;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>フォーカスを失っている間は遊ぶ画面の時計を止め、戻ったら続きから進める（I07）。</summary>
    public sealed class FocusTests
    {
        private static (FlowScreen, SpokenLine?, long, long, uint, int, int) State(AdventureFlow f) =>
            (f.Screen, f.CurrentLine, f.Ticks, f.WorldTick, f.WorldHash, f.PlayerX, f.Version);

        private static void Frames(AdventureFlow f, int count, double fps = 60)
        {
            for (int i = 0; i < count; i++) { f.UpdateFrame(1 / fps); }
        }

        /// <summary>扉を見て、台詞が出た瞬間のゲーム。</summary>
        private static AdventureFlow Speaking(double fps = 60)
        {
            var f = AppLab.Playing();
            AppLab.ClickVerb(f, Verb.Look);
            AppLab.ClickHotspot(f, "cottage.door");
            for (int i = 0; i < 6000 && f.CurrentLine == null; i++) { f.UpdateFrame(1 / fps); }
            Assert.That(f.CurrentLine, Is.Not.Null);
            return f;
        }

        /// <summary>台詞が消えるまでのフレーム数。</summary>
        private static int FramesLeft(AdventureFlow f, double fps = 60)
        {
            var line = f.CurrentLine;
            for (int i = 0; i < 6000; i++)
            {
                if (!ReferenceEquals(f.CurrentLine, line)) { return i; }
                f.UpdateFrame(1 / fps);
            }

            Assert.Fail("台詞が消えない");
            return -1;
        }

        [Test]
        public void WithoutFocusLoss_ALineLastsAsLongAsBefore()
        {
            var f = Speaking();
            var settings = new FlowSettings();
            Assert.That(FramesLeft(f), Is.EqualTo(settings.LineBaseTicks + ("船着き場へ出る戸だ。".Length * settings.LineTicksPerChar)));

            // 失っていないのに届く「戻った」の通知（起動の直後など）では、時間を捨てない。
            var g = Speaking();
            g.OnFocusChanged(true);
            var ticks = g.Ticks;
            Frames(g, 10);
            Assert.That(g.Ticks, Is.EqualTo(ticks + 10));
        }

        [Test]
        public void WhileUnfocused_NothingMoves_AndTheLineKeepsItsRemainingTime(
            [Values(0, 70, -1)] int before, [Values(1, 150, 700)] int away, [Values(60, 144)] int fps)
        {
            int life = FramesLeft(Speaking(fps), fps);
            var straight = Speaking(fps);
            Frames(straight, life, fps);

            var f = Speaking(fps);
            int at = before < 0 ? life - 1 : before;
            Frames(f, at, fps);
            var state = State(f);
            f.OnFocusChanged(false);
            Frames(f, away, fps);
            Assert.That(State(f), Is.EqualTo(state), "失っている間");

            f.OnFocusChanged(true);
            f.UpdateFrame(1 / (double)fps);
            Assert.That(State(f), Is.EqualTo(state), "戻った最初のフレームの経過時間は、見ていなかった間のもの");
            Assert.That(FramesLeft(f, fps), Is.EqualTo(life - at));
            Assert.That(f.CurrentLine, Is.Null);
            Assert.That(State(f), Is.EqualTo(State(straight)), "失わなかった場合と同じ所へ続く");
        }

        [Test]
        public void ReturningWithAHugeDelta_DoesNotCatchUp()
        {
            var f = Speaking();
            Frames(f, 20);
            var state = State(f);
            f.OnFocusChanged(false);
            f.UpdateFrame(30);
            f.OnFocusChanged(true);
            f.UpdateFrame(30);
            Assert.That(State(f), Is.EqualTo(state));
            f.UpdateFrame(1 / 60.0);
            Assert.That(f.Ticks, Is.EqualTo(state.Item3 + 1), "次のフレームからは通常の速さ");
        }

        [Test]
        public void Walking_StopsAndContinues()
        {
            var f = AppLab.Playing();
            AppLab.ClickHotspot(f, "cottage.stove");
            Frames(f, 3);
            Assert.That(f.IsWalking, Is.True);
            var state = State(f);
            f.OnFocusChanged(false);
            Frames(f, 600);
            f.StepTicks(60);
            Assert.That(State(f), Is.EqualTo(state));
            f.OnFocusChanged(true);
            Frames(f, 3);
            Assert.That((f.IsWalking, f.Ticks), Is.EqualTo((true, state.Item3 + 2)));
            Assert.That(f.PlayerX, Is.Not.EqualTo(state.Item6));
        }

        [Test]
        public void ManualPause_IsNotReleased([Values(true, false)] bool pressWhileAway)
        {
            var f = Speaking();
            Frames(f, 10);
            f.Press(IntentKind.Pause);
            Frames(f, 1);
            var state = State(f);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Paused));
            f.OnFocusChanged(false);
            if (pressWhileAway) { f.Press(IntentKind.Pause); }
            Frames(f, 300);
            f.OnFocusChanged(true);
            Frames(f, 300);
            Assert.That(State(f), Is.EqualTo(state), "戻っても一時停止のまま");
            f.Press(IntentKind.Pause);
            Frames(f, 5);
            Assert.That((f.Screen, f.Ticks), Is.EqualTo((FlowScreen.Playing, state.Item3 + 5)));
        }

        [Test]
        public void InputAroundTheLoss_IsNotCarriedOver([Values(0, 1, 2)] int when)
        {
            var f = Speaking();
            Frames(f, 10);
            void Mash()
            {
                f.Press(IntentKind.Confirm);
                f.Press(IntentKind.VerbKey, 1);
                f.Press(IntentKind.Pause);
                f.Click(ClickTarget.Background, -1);
            }

            var state = State(f);
            if (when == 0) { Mash(); }
            f.OnFocusChanged(false);
            if (when == 1) { Mash(); }
            Frames(f, 30);
            if (when == 2) { Mash(); }
            Frames(f, 1);
            f.OnFocusChanged(true);
            f.UpdateFrame(0);
            Assert.That(State(f), Is.EqualTo(state));
            Assert.That(f.SelectedVerb, Is.EqualTo(Verb.Walk));

            f.Press(IntentKind.Confirm);
            f.FlushIntents();
            Assert.That(f.CurrentLine, Is.Null, "戻った後の入力はすぐ効く");
        }

        [Test]
        public void InputLeftInTheQueueUntilTheReturn_IsDropped()
        {
            // 失っている間に届き、1 フレームも進まないうちに戻った場合。
            var f = Speaking();
            f.OnFocusChanged(false);
            f.Press(IntentKind.Confirm);
            f.OnFocusChanged(true);
            f.UpdateFrame(0);
            Assert.That(f.CurrentLine, Is.Not.Null);
        }

        [Test]
        public void RepeatedLossAndReturn_AddsUpToTheSameTime()
        {
            int life = FramesLeft(Speaking());
            var f = Speaking();
            for (int i = 0; i < life - 1; i++)
            {
                f.UpdateFrame(1 / 60.0);
                f.OnFocusChanged(false);
                if (i % 3 == 0) { f.OnFocusChanged(false); }
                Frames(f, i % 4);
                f.OnFocusChanged(true);
                if (i % 5 == 0) { f.OnFocusChanged(true); }
                f.UpdateFrame(1 / 60.0);
            }

            Assert.That(f.CurrentLine, Is.Not.Null);
            f.UpdateFrame(1 / 60.0);
            Assert.That(f.CurrentLine, Is.Null);
        }

        [Test]
        public void LastLine_DoesNotTurnIntoTheResultWhileAway_AndMenusStillWork()
        {
            var f = AppLab.After(AppLab.Walkthrough.Length - 1);
            new Autopilot(AppLab.Walkthrough.Skip(AppLab.Walkthrough.Length - 1).ToArray()).Drive(f);
            for (int i = 0; i < 3000 && f.CurrentLine == null; i++) { f.StepTicks(1); }
            var state = State(f);
            f.OnFocusChanged(false);
            Frames(f, 2000);
            Assert.That(State(f), Is.EqualTo(state));
            f.OnFocusChanged(true);
            Frames(f, 2000);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Result));

            foreach (var expected in new[] { FlowScreen.Title, FlowScreen.HowTo, FlowScreen.Title, FlowScreen.Playing })
            {
                f.OnFocusChanged(false);
                f.Press(IntentKind.Confirm);
                Frames(f, 30);
                f.OnFocusChanged(true);
                var before = f.Screen;
                Frames(f, 2);
                Assert.That(f.Screen, Is.EqualTo(before), "失っている間の決定は効かない");
                if (expected == FlowScreen.HowTo) { f.Press(IntentKind.Down); }
                f.Press(IntentKind.Confirm);
                Frames(f, 1);
                Assert.That(f.Screen, Is.EqualTo(expected));
            }
        }
    }
}
