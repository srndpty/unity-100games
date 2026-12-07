using Game.Core;
using IntGeometry;
using NUnit.Framework;
using TileMotion;

namespace Game.App.Tests
{
    /// <summary>画面遷移・時刻と Tick・キーの押下と解放・フォーカス。</summary>
    public sealed class FlowTests
    {
        /// <summary>試合の始め（時刻 0）の直後に押した時刻（始めと同じ押下は数えないので、少し後にする）。</summary>
        private const double Pressed = 1e-3;

        [Test]
        public void TitleBriefingPlayResultAndReplay()
        {
            var flow = new HorrorFlow(new HorrorConfig(), 10, AppKit.Corridor);
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Title));
            flow.Apply(Intent.Of(IntentKind.Submit, 0));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Briefing));
            Assert.That(flow.Match, Is.Null);
            flow.Apply(Intent.Of(IntentKind.BackToTitle, 0));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Title));

            flow.Apply(Intent.Of(IntentKind.Submit, 0));
            flow.Apply(Intent.Of(IntentKind.Submit, 0));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing));
            Assert.That(flow.Match!.Seed, Is.EqualTo(10));
            Assert.That(flow.MatchNumber, Is.EqualTo(1));

            // 右へ歩いて通用口に入ると結果。決定で新しいシードの試合。
            flow.Apply(Intent.Down(Control.Right, 0, Pressed));
            AppKit.Frames(flow, 0, 200);
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Result));
            Assert.That(flow.View!.Status, Is.EqualTo(MatchStatus.Escaped));
            flow.Apply(Intent.Of(IntentKind.Submit, 10));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing));
            Assert.That(flow.Match!.Seed, Is.EqualTo(11));
            Assert.That(flow.MatchNumber, Is.EqualTo(2));
            Assert.That(flow.View!.Ticks, Is.EqualTo(0));
        }

        [Test]
        public void InputAppliesToTickContainingItsTime()
        {
            var flow = AppKit.Playing(AppKit.Corridor);
            var start = flow.View!.Center;
            flow.Apply(Intent.Down(Control.Right, 0, 2.5 / Units.TickRate));
            flow.Apply(Intent.Up(Control.Right, 0, 5.5 / Units.TickRate));
            AppKit.Frames(flow, 0, 10);
            Assert.That(flow.View!.Ticks, Is.EqualTo(10));

            // 押した時刻は 3 Tick 目、離した時刻は 6 Tick 目の区間：3〜5 Tick 目の 3 Tick だけ歩く。
            Assert.That(flow.View!.Center.X - start.X, Is.EqualTo(3 * flow.Config.WalkSpeed));
        }

        [Test]
        public void FrameAdvancesAtMostMaxTicks()
        {
            var flow = AppKit.Playing(AppKit.Corridor);
            flow.Advance(10);
            Assert.That(flow.View!.Ticks, Is.EqualTo(HorrorFlow.MaxTicksPerFrame));
            Assert.That(flow.PlayedTicks, Is.EqualTo(600));
            Assert.That(flow.DroppedTicks, Is.EqualTo(600 - HorrorFlow.MaxTicksPerFrame));

            // 遊んだ時間 = 試合の中の時間 + 飛ばした時間。続けて 1 Tick ずつ進めても保つ。
            AppKit.Frames(flow, 0, 610);
            Assert.That(flow.PlayedTicks, Is.EqualTo(flow.Match!.Ticks + flow.DroppedTicks));
            Assert.That(flow.DroppedTicks, Is.EqualTo(600 - HorrorFlow.MaxTicksPerFrame));
        }

        [Test]
        public void InputsAfterTheMatchEndedInTheSameFrameAreDropped()
        {
            // 時刻まで進めた Tick で試合が終わったら、同じフレームの残りの入力（死ぬ前に押した R）を結果の画面に当てない。
            var flow = new HorrorFlow(new HorrorConfig { TimeLimitTicks = 30 }, 1, AppKit.Corridor);
            flow.Apply(Intent.Of(IntentKind.Submit, 0));
            flow.Apply(Intent.Of(IntentKind.Submit, 0));
            AppKit.Frames(flow, 0, 28);
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing));

            var time = 31.5 / Units.TickRate;
            flow.Apply(Intent.Down(Control.Reload, 0, time));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Result));
            flow.Apply(Intent.Of(IntentKind.Restart, time));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Result));
            Assert.That(flow.MatchNumber, Is.EqualTo(1));

            // 次のフレームで押した R は結果の画面の「やり直す」になる。
            flow.Advance(time);
            flow.Apply(Intent.Of(IntentKind.Restart, time + 1));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing));
            Assert.That(flow.MatchNumber, Is.EqualTo(2));
        }

        [Test]
        public void HeardSoundsOfEveryTickInTheFrameAreKept()
        {
            // 窓口の聞こえた音はその Tick の分だけ。1 フレームに 5 Tick 進めても、Flow が全ての Tick の音を聞こえた Tick 付きでためる。
            var config = new HorrorConfig();
            static Mansion Patrolled() => AppKit.TwoRooms(new EnemyPlan("徘徊者", EnemyKind.Wanderer, IntGeometry.Trig.Up,
                new Waypoint(new Cell(5, 1), 20, IntGeometry.Trig.Up), new Waypoint(new Cell(5, 5), 20, IntGeometry.Trig.Down)));
            var run = new MansionRun(config, Patrolled(), 1);
            var expected = new System.Collections.Generic.List<string>();
            for (var t = 0; t < 600; t++)
            {
                run.Tick(PlayerInput.None);
                foreach (var heard in run.View.Heard) { expected.Add(new HeardMark(run.Ticks, heard.Kind, heard.Angle).ToString()); }
            }

            var flow = new HorrorFlow(config, 1, Patrolled);
            flow.Apply(Intent.Of(IntentKind.Submit, 0));
            flow.Apply(Intent.Of(IntentKind.Submit, 0));
            var marks = new System.Collections.Generic.List<HeardMark>();
            for (var frame = 1; frame <= 120; frame++)
            {
                flow.Advance(((5 * frame) + 0.5) / Units.TickRate);
                flow.TakeHeard(marks);
            }

            Assert.That(flow.View!.Ticks, Is.EqualTo(600));
            Assert.That(expected, Is.Not.Empty);
            Assert.That(marks.ConvertAll(m => m.ToString()), Is.EqualTo(expected));

            // フレームの最後でない Tick の音も残っている（窓口だけを読むと消える音）。
            Assert.That(marks.Exists(m => m.Tick % 5 != 0), Is.True);
        }

        [Test]
        public void RefusalToastSurvivesLaterTicksInTheFrame()
        {
            // 2 Tick 目に回復を押し（品がない）、同じフレームで 5 Tick 目まで進める。最後の Tick の拒否だけを見ると理由が消える。
            var flow = AppKit.Playing(AppKit.Corridor);
            flow.Apply(Intent.Down(Control.Heal, 0, 1.5 / Units.TickRate));
            flow.Apply(Intent.Up(Control.Heal, 0, 2.5 / Units.TickRate));
            flow.Advance(5.5 / Units.TickRate);
            Assert.That(flow.View!.Ticks, Is.EqualTo(5));
            Assert.That(flow.View!.Actions.Count, Is.Zero);
            Assert.That(flow.TakeToast(), Is.EqualTo(Texts.Notice(Notice.NoHerb)));
            Assert.That(flow.TakeToast(), Is.Empty);
        }

        [Test]
        public void PauseStopsTimeAndClearsHeldKeys()
        {
            var flow = AppKit.Playing(AppKit.Corridor);
            flow.Apply(Intent.Down(Control.Right, 0, Pressed));
            AppKit.Frames(flow, 0, 3);
            flow.Apply(Intent.Of(IntentKind.TogglePause, 3.5 / Units.TickRate));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Paused));
            var ticks = flow.View!.Ticks;
            var center = flow.View!.Center;
            flow.Advance(100);
            Assert.That(flow.View!.Ticks, Is.EqualTo(ticks));

            // 再開した時刻から数え直す。止まる前に押していたキーは持ち越さない。
            flow.Apply(Intent.Of(IntentKind.Submit, 100));
            AppKit.Frames(flow, 100, 4);
            Assert.That(flow.View!.Ticks, Is.EqualTo(ticks + 4));
            Assert.That(flow.View!.Center, Is.EqualTo(center));
        }

        [Test]
        public void FocusLossPausesAndDropsKeys()
        {
            var flow = AppKit.Playing(AppKit.Corridor);
            flow.Apply(Intent.Down(Control.Right, 0, Pressed));
            flow.SetFocus(false);
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Paused));
            flow.Apply(Intent.Of(IntentKind.Submit, 1));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Paused), "フォーカスがない間の入力は捨てる");
            flow.SetFocus(true);
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Paused), "戻っても自動では再開しない");
            flow.Apply(Intent.Of(IntentKind.Submit, 2));
            var center = flow.View!.Center;
            AppKit.Frames(flow, 2, 5);
            Assert.That(flow.View!.Center, Is.EqualTo(center));
        }

        [Test]
        public void EachPhysicalKeyIsHeldSeparately()
        {
            var flow = AppKit.Playing(AppKit.Corridor);
            flow.Apply(Intent.Down(Control.Right, 1, Pressed));
            flow.Apply(Intent.Down(Control.Right, 2, Pressed));
            flow.Apply(Intent.Up(Control.Right, 1, 0));
            var start = flow.View!.Center;
            AppKit.Frames(flow, 0, 2);
            Assert.That(flow.View!.Center.X, Is.GreaterThan(start.X), "もう 1 つのキーを押しているので歩き続ける");

            // 後から押した向きが勝ち、離すと前の向きに戻る。
            flow.Apply(Intent.Down(Control.Left, 3, 2.5 / Units.TickRate));
            AppKit.Frames(flow, 0, 4);
            var x = flow.View!.Center.X;
            AppKit.Frames(flow, 0, 6);
            Assert.That(flow.View!.Center.X, Is.LessThan(x));
            flow.Apply(Intent.Up(Control.Left, 3, 6.5 / Units.TickRate));
            x = flow.View!.Center.X;
            AppKit.Frames(flow, 0, 8);
            Assert.That(flow.View!.Center.X, Is.GreaterThan(x));
        }

        [Test]
        public void FireIsOncePerPressEvenIfReleasedWithinTick()
        {
            var config = new HorrorConfig();
            var flow = AppKit.Playing(AppKit.Corridor);
            AppKit.Frames(flow, 0, 2);
            var t = 2.2 / Units.TickRate;
            flow.Apply(Intent.Down(Control.Fire, 1, t));
            flow.Apply(Intent.Up(Control.Fire, 1, t + (0.3 / Units.TickRate)));
            AppKit.Frames(flow, 0, 4);
            Assert.That(flow.View!.Ledger.ShotsFired, Is.EqualTo(1), "同じ Tick の中で押して離しても撃つ");

            // 押したままでは 1 発だけ（押下が重ねて届いても 2 発目にしない）。
            AppKit.Frames(flow, 0, 4 + config.FireIntervalTicks + 1);
            var t2 = (4 + config.FireIntervalTicks + 1.5) / Units.TickRate;
            flow.Apply(Intent.Down(Control.Fire, 1, t2));
            flow.Apply(Intent.Down(Control.Fire, 1, t2));
            AppKit.Frames(flow, 0, 4 + (3 * config.FireIntervalTicks));
            Assert.That(flow.View!.Ledger.ShotsFired, Is.EqualTo(2));
        }

        [Test]
        public void InputPressedBeforeMatchEndedIsDropped()
        {
            // 時刻まで進めた Tick で試合が終わったら、前の画面で押した決定は結果の画面に当てない。
            var flow = AppKit.Playing(AppKit.Corridor);
            flow.Apply(Intent.Down(Control.Right, 0, Pressed));
            AppKit.Frames(flow, 0, 54);
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing));
            flow.Apply(Intent.Of(IntentKind.Submit, 58.5 / Units.TickRate));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Result));
            Assert.That(flow.MatchNumber, Is.EqualTo(1));

            // 結果の画面で押し直した決定（次のフレーム）は新しい試合を始める。
            flow.EndFrame();
            flow.Apply(Intent.Of(IntentKind.Submit, 3));
            Assert.That(flow.MatchNumber, Is.EqualTo(2));
        }

        [Test]
        public void KeysPressedOutsidePlayAreIgnored()
        {
            var flow = AppKit.Playing(AppKit.Corridor);
            flow.Apply(Intent.Of(IntentKind.TogglePause, 0));
            flow.Apply(Intent.Down(Control.Right, 0, 0));
            flow.Apply(Intent.Of(IntentKind.TogglePause, 0));
            var center = flow.View!.Center;
            AppKit.Frames(flow, 0, 5);
            Assert.That(flow.View!.Center, Is.EqualTo(center));
        }

        [Test]
        public void PressThatRestartsDoesNotCarryIntoNewMatch()
        {
            // R は結果では「もう一度」、試合中は「装填」。同じ押下が 2 つの意図になっても、新しい試合の装填にはしない。
            var flow = AppKit.Playing(AppKit.Corridor);
            flow.Apply(Intent.Of(IntentKind.TogglePause, 0.5));
            flow.Apply(Intent.Of(IntentKind.Restart, 1.0));
            flow.Apply(Intent.Down(Control.Right, 0, 1.0));
            var center = flow.View!.Center;
            AppKit.Frames(flow, 1.0, 5);
            Assert.That(flow.View!.Center, Is.EqualTo(center), "やり直しと同じ時刻の押下は数えない");

            // 後から押し直せば効く。
            flow.Apply(Intent.Up(Control.Right, 0, 1.0 + (5.6 / Units.TickRate)));
            flow.Apply(Intent.Down(Control.Right, 0, 1.0 + (5.7 / Units.TickRate)));
            AppKit.Frames(flow, 1.0, 10);
            Assert.That(flow.View!.Center.X, Is.GreaterThan(center.X));
        }

        [Test]
        public void RestartAndBackToTitleFromPause()
        {
            var flow = AppKit.Playing(AppKit.Corridor);
            flow.Apply(Intent.Of(IntentKind.Restart, 0));
            Assert.That(flow.MatchNumber, Is.EqualTo(1), "プレイ中のやり直しは効かない");
            flow.Apply(Intent.Of(IntentKind.TogglePause, 0));
            flow.Apply(Intent.Of(IntentKind.Restart, 0));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Playing));
            Assert.That(flow.MatchNumber, Is.EqualTo(2));
            flow.Apply(Intent.Of(IntentKind.TogglePause, 0));
            flow.Apply(Intent.Of(IntentKind.BackToTitle, 0));
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Title));
            Assert.That(flow.Match, Is.Null);
        }

        [Test]
        public void EventsCarryMatchEvents()
        {
            var flow = AppKit.Playing(AppKit.Corridor);
            Assert.That(flow.TakeEvents() & FlowEvents.Started, Is.EqualTo(FlowEvents.Started));
            flow.Apply(Intent.Down(Control.Right, 0, Pressed));
            AppKit.Frames(flow, 0, 200);
            var events = flow.TakeEvents();
            Assert.That(events & FlowEvents.Escaped, Is.EqualTo(FlowEvents.Escaped));
            Assert.That(events & FlowEvents.Step, Is.EqualTo(FlowEvents.Step));
            Assert.That(events & FlowEvents.ScreenChanged, Is.EqualTo(FlowEvents.ScreenChanged));
        }

        [Test]
        public void IntentRejectsBadValues()
        {
            Assert.Catch<System.ArgumentException>(() => Intent.Of(IntentKind.ControlDown, 0));
            Assert.Catch<System.ArgumentException>(() => Intent.Down(Control.Left, HeldControls.MaxKeys, 0));
            Assert.Catch<System.ArgumentException>(() => Intent.Of(IntentKind.Submit, double.NaN));
            Assert.That(Trig.Normalize(0), Is.EqualTo(0));
        }
    }
}
