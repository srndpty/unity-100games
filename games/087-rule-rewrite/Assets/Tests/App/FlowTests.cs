using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    internal static class AppLab
    {
        private static WordBook? _words;
        private static LevelBook? _levels;
        private static SolutionBook? _solutions;

        public static WordBook Words => _words ??= WordBook.Parse(DataText("Words.txt")).Require();
        public static LevelBook Levels => _levels ??= LevelBook.Parse(DataText("Levels.txt"), Words).Require();
        public static SolutionBook Solutions => _solutions ??= SolutionBook.Parse(DataText("Solutions.txt"), Levels.Count).Require();

        public static string DataText(string name, [CallerFilePath] string source = "")
        {
            var dir = Path.GetDirectoryName(source) ?? ".";
            return File.ReadAllText(Path.GetFullPath(Path.Combine(dir, "..", "..", "Game", "Data", name)));
        }

        /// <summary>広い空き地に BOT だけの 1 問（繰り返しの数を数える用）。</summary>
        public static LevelBook OpenField => LevelBook.Parse(
            "legend\nB thing BOT\nb text BOT\n= text IS\nm text ME\nend\n" +
            "level 空き地\nmap\nb=m.................\n....................\n.........B..........\n....................\nend\n",
            Words).Require();

        public static RuleFlow Flow(LevelBook? levels = null, FlowSettings? settings = null)
        {
            var flow = new RuleFlow(levels ?? Levels, Words, settings ?? new FlowSettings());
            flow.Start(0);
            return flow;
        }

        /// <summary>タイトルから問題を始める。</summary>
        public static RuleFlow PlayLevel(int level, LevelBook? levels = null, FlowSettings? settings = null)
        {
            var flow = Flow(levels, settings);
            Playability.Press(flow, FlowKey.Confirm);
            for (int i = 0; i < level; i++) { Playability.Press(flow, FlowKey.Right); }
            Playability.Press(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            Assert.That(flow.LevelIndex, Is.EqualTo(level));
            return flow;
        }

        public static void Steps(RuleFlow flow, int ticks)
        {
            for (int i = 0; i < ticks; i++) { flow.StepOneTick(); }
        }

        public static int BotX(RuleFlow flow) => flow.Puzzle!.Board.Pieces.First(p => !p.Glyph.IsText).X;

        public static int BotY(RuleFlow flow) => flow.Puzzle!.Board.Pieces.First(p => !p.Glyph.IsText).Y;
    }

    public sealed class FlowTests
    {
        [Test]
        public void ProductionIsPlayableFromTitleToEveryResult()
        {
            var problems = Playability.Check(AppLab.Levels, AppLab.Words, AppLab.Solutions, new FlowSettings());
            Assert.That(problems, Is.Empty, string.Join("\n", problems));
        }

        [Test]
        public void TitleHowToSelectAndBack()
        {
            var flow = AppLab.Flow();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Playability.Press(flow, FlowKey.Down);
            Playability.Press(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.HowTo));
            Playability.Press(flow, FlowKey.Back);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Playability.Press(flow, FlowKey.Up);
            Playability.Press(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Select));
            Assert.That(flow.Cursor, Is.EqualTo(0));

            Playability.Press(flow, FlowKey.Up);
            Playability.Press(flow, FlowKey.Left);
            Assert.That(flow.Cursor, Is.EqualTo(0), "一覧の端より外へは動かない");
            Playability.Press(flow, FlowKey.Down);
            Assert.That(flow.Cursor, Is.EqualTo(RuleFlow.SelectColumns));
            Playability.Press(flow, FlowKey.Down);
            Assert.That(flow.Cursor, Is.EqualTo(RuleFlow.SelectColumns));
            Playability.Press(flow, FlowKey.Back);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
        }

        [Test]
        public void HoldingRepeatsAfterDelayAndStopsOnRelease()
        {
            var settings = new FlowSettings();
            var flow = AppLab.PlayLevel(0, AppLab.OpenField, settings);
            int x0 = AppLab.BotX(flow);
            flow.Key(flow.TimeOf(flow.Tick + 1), FlowKey.Right, true);
            int held = settings.RepeatDelayTicks + (3 * settings.RepeatIntervalTicks);
            AppLab.Steps(flow, held);
            Assert.That(AppLab.BotX(flow) - x0, Is.EqualTo(4), "押した 1 手と、待ちの後の繰り返し 3 手");

            flow.Key(flow.TimeOf(flow.Tick + 1), FlowKey.Right, false);
            AppLab.Steps(flow, 60);
            Assert.That(AppLab.BotX(flow) - x0, Is.EqualTo(4), "離したら止まる");
        }

        [Test]
        public void LastPressedDirectionWins_AndReleasingItRestartsDelay()
        {
            var settings = new FlowSettings();
            var flow = AppLab.PlayLevel(0, AppLab.OpenField, settings);
            int x0 = AppLab.BotX(flow);
            flow.Key(flow.TimeOf(flow.Tick + 1), FlowKey.Right, true);
            AppLab.Steps(flow, 2);
            flow.Key(flow.TimeOf(flow.Tick + 1), FlowKey.Left, true);
            AppLab.Steps(flow, 2);
            Assert.That(AppLab.BotX(flow), Is.EqualTo(x0), "右 1 手・左 1 手");
            flow.Key(flow.TimeOf(flow.Tick + 1), FlowKey.Left, false);
            AppLab.Steps(flow, settings.RepeatDelayTicks);
            Assert.That(AppLab.BotX(flow), Is.EqualTo(x0), "離した Tick から待ちを数え直す");
            AppLab.Steps(flow, 1);
            Assert.That(AppLab.BotX(flow), Is.EqualTo(x0 + 1), "左を離すと、押したままの右が待ちの後に繰り返す");
        }

        [Test]
        public void PressesAfterScreenChangeInSameFrameDoNotAct()
        {
            var flow = AppLab.Flow(AppLab.OpenField);
            Playability.Press(flow, FlowKey.Confirm);
            double t = flow.TimeOf(flow.Tick + 1);
            flow.Key(t, FlowKey.Confirm, true);
            flow.Key(t + 0.001, FlowKey.Right, true);
            flow.Advance(t + (2.0 / 60));
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            int x0 = AppLab.BotX(flow);
            AppLab.Steps(flow, 60);
            Assert.That(AppLab.BotX(flow), Is.EqualTo(x0), "一覧で押した右は、始まった問題で動かさず、繰り返しもしない");

            flow.Key(flow.TimeOf(flow.Tick + 1), FlowKey.Right, false);
            flow.Key(flow.TimeOf(flow.Tick + 1), FlowKey.Right, true);
            AppLab.Steps(flow, 1);
            Assert.That(AppLab.BotX(flow), Is.EqualTo(x0 + 1), "押し直すと動く");
        }

        [TestCase(true)]
        [TestCase(false)]
        public void PressRightAfterScreenChangeDoesNotActWhicheverFrameAppliesIt(bool splitFrames)
        {
            // 一覧で Enter を押した 1 ms 後に右を押す。右が次の Tick に属し、次のフレームまで列に残っても、残らなくても動かない。
            var flow = AppLab.Flow(AppLab.OpenField);
            Playability.Press(flow, FlowKey.Confirm);
            double t = flow.TimeOf(flow.Tick + 1);
            flow.Key(t, FlowKey.Confirm, true);
            flow.Key(t + 0.001, FlowKey.Right, true);
            if (splitFrames)
            {
                flow.Advance(t + 0.005);
                Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play), "最初のフレームで問題が始まる");
            }

            flow.Advance(t + 0.022);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            int x0 = AppLab.BotX(flow);
            Assert.That(flow.Puzzle!.Moves, Is.EqualTo(0), "一覧で押した右は動かさない");
            AppLab.Steps(flow, 60);
            Assert.That(AppLab.BotX(flow), Is.EqualTo(x0), "押し直すまで繰り返さない");

            flow.Key(flow.TimeOf(flow.Tick + 1), FlowKey.Right, false);
            AppLab.Steps(flow, 1);
            flow.Key(flow.TimeOf(flow.Tick + 1), FlowKey.Right, true);
            AppLab.Steps(flow, 1);
            Assert.That(AppLab.BotX(flow), Is.EqualTo(x0 + 1), "始まった問題で押し直した右は効く");
        }

        [Test]
        public void SplittingFramesAcrossAScreenChangeGivesTheSameState()
        {
            uint? expected = null;
            foreach (double[] frames in new[] { new[] { 0.022 }, new[] { 0.005, 0.022 }, new[] { 0.0005, 0.0015, 0.016, 0.022 } })
            {
                var flow = AppLab.Flow(AppLab.OpenField);
                Playability.Press(flow, FlowKey.Confirm);
                double t = flow.TimeOf(flow.Tick + 1);
                flow.Key(t, FlowKey.Confirm, true);
                flow.Key(t + 0.001, FlowKey.Right, true);
                flow.Key(t + 0.002, FlowKey.Confirm, false);
                foreach (double f in frames) { flow.Advance(t + f); }
                flow.Advance(t + 1);
                uint hash = flow.Puzzle!.Hash();
                expected ??= hash;
                Assert.That(hash, Is.EqualTo(expected), string.Join(",", frames));
                Assert.That(flow.Puzzle.Moves, Is.EqualTo(0));
            }
        }

        [Test]
        public void ReleaseOfAKeyPressedOnAnEarlierScreenIsAlwaysApplied()
        {
            var flow = AppLab.PlayLevel(0, AppLab.OpenField);
            int pausedVersion = flow.ScreenVersion + 1;
            double t = flow.TimeOf(flow.Tick + 1);
            flow.Key(t, FlowKey.Back, true);
            flow.Key(t, FlowKey.Back, false);
            flow.Key(t + 0.001, FlowKey.Up, true);
            AppLab.Steps(flow, 1);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Assert.That(flow.ScreenVersion, Is.EqualTo(pausedVersion));

            Playability.Press(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play), "上は一時停止の前に押したので、メニューを動かさず「続ける」のまま");
            flow.Key(flow.TimeOf(flow.Tick + 1), FlowKey.Up, false);
            AppLab.Steps(flow, 1);
            int y = AppLab.BotY(flow);
            flow.Key(flow.TimeOf(flow.Tick + 1), FlowKey.Up, true);
            AppLab.Steps(flow, 1);
            Assert.That(AppLab.BotY(flow), Is.EqualTo(y - 1), "前の画面の押下の解放を当てたので、次の押下は新しい押下として効く");
        }

        [Test]
        public void AnotherPhysicalKeyOfTheSameMoveWorksAfterTheHeldOneWentStale()
        {
            // → を押したまま一時停止して再開し、→ を押したまま D を押す。D は効き、→ を離しても D の繰り返しは続く。
            const int arrow = 0, d = 1;
            var flow = AppLab.PlayLevel(0, AppLab.OpenField);
            int x = AppLab.BotX(flow);
            flow.Key(flow.TimeOf(flow.Tick + 1), FlowKey.Right, true, arrow);
            AppLab.Steps(flow, 1);
            Assert.That(AppLab.BotX(flow), Is.EqualTo(x + 1));
            Playability.Press(flow, FlowKey.Back);
            Playability.Press(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            AppLab.Steps(flow, 40);
            Assert.That(AppLab.BotX(flow), Is.EqualTo(x + 1), "一時停止の前から押したままの → は繰り返さない");

            flow.Key(flow.TimeOf(flow.Tick + 1), FlowKey.Right, true, d);
            AppLab.Steps(flow, 1);
            Assert.That(AppLab.BotX(flow), Is.EqualTo(x + 2), "→ を押したままでも、新しく押した D は効く");
            flow.Key(flow.TimeOf(flow.Tick + 1), FlowKey.Right, false, arrow);
            AppLab.Steps(flow, flow.Settings.RepeatDelayTicks + 1);
            Assert.That(AppLab.BotX(flow), Is.EqualTo(x + 3), "→ を離しても D の長押しは続く");
            flow.Key(flow.TimeOf(flow.Tick + 1), FlowKey.Right, false, d);
            int stopped = AppLab.BotX(flow);
            AppLab.Steps(flow, 40);
            Assert.That(AppLab.BotX(flow), Is.EqualTo(stopped), "両方離すと止まる");
        }

        [Test]
        public void DuplicatePressOfTheSamePhysicalKeyDoesNotActTwice()
        {
            var flow = AppLab.PlayLevel(0, AppLab.OpenField);
            int x = AppLab.BotX(flow);
            double t = flow.TimeOf(flow.Tick + 1);
            flow.Key(t, FlowKey.Right, true, 3);
            flow.Key(t + 0.001, FlowKey.Right, true, 3);
            AppLab.Steps(flow, 1);
            Assert.That(AppLab.BotX(flow), Is.EqualTo(x + 1));
            flow.Key(flow.TimeOf(flow.Tick + 1), FlowKey.Right, false, 4);
            AppLab.Steps(flow, flow.Settings.RepeatDelayTicks + 1);
            Assert.That(AppLab.BotX(flow), Is.EqualTo(x + 2), "押していない別のキーの解放は、押しているキーの長押しを止めない");
        }

        [Test]
        public void PauseFreezesTheBoardAnimation_AndResumeContinuesFromThere()
        {
            var settings = new FlowSettings { SlideTicks = 6 };
            var flow = AppLab.PlayLevel(0, AppLab.OpenField, settings);
            Playability.Press(flow, FlowKey.Right);
            AppLab.Steps(flow, 2);
            float atPause = flow.SlideProgress(null);
            Assert.That(atPause, Is.GreaterThan(0f).And.LessThan(1f));

            flow.Key(flow.TimeOf(flow.Tick + 1), FlowKey.Back, true);
            flow.Key(flow.TimeOf(flow.Tick + 1), FlowKey.Back, false);
            AppLab.Steps(flow, 1);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            float paused = flow.SlideProgress(null);
            AppLab.Steps(flow, 120);
            Assert.That(flow.SlideProgress(null), Is.EqualTo(paused), "一時停止の間は滑る演出が進まない");
            Assert.That(flow.SlideProgress(flow.TimeOf(flow.Tick) + 0.5), Is.EqualTo(paused), "実時間を渡しても進まない");
            Assert.That(paused, Is.LessThan(1f));

            Playability.Press(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            Assert.That(flow.SlideProgress(null), Is.GreaterThan(paused).And.LessThan(1f), "再開すると残りから進む");
            AppLab.Steps(flow, settings.SlideTicks);
            Assert.That(flow.SlideProgress(null), Is.EqualTo(1f));
        }

        [Test]
        public void ReleaseInSameFrameAsScreenChangeIsKept()
        {
            var settings = new FlowSettings();
            var flow = AppLab.PlayLevel(0, AppLab.OpenField, settings);
            double t = flow.TimeOf(flow.Tick + 1);
            flow.Key(t, FlowKey.Right, true);
            flow.Key(t + 0.001, FlowKey.Back, true);
            flow.Key(t + 0.002, FlowKey.Right, false);
            flow.Advance(t + (1.5 / 60));
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Playability.Press(flow, FlowKey.Confirm);
            int x = AppLab.BotX(flow);
            AppLab.Steps(flow, 60);
            Assert.That(AppLab.BotX(flow), Is.EqualTo(x), "一時停止の間に離したキーが押したままにならない");
        }

        [Test]
        public void FocusLossForgetsHeldKeys()
        {
            var flow = AppLab.PlayLevel(0, AppLab.OpenField);
            flow.Key(flow.TimeOf(flow.Tick + 1), FlowKey.Right, true);
            flow.StepOneTick();
            int x = AppLab.BotX(flow);
            flow.FocusLost();
            AppLab.Steps(flow, 60);
            Assert.That(AppLab.BotX(flow), Is.EqualTo(x));
        }

        [Test]
        public void SameKeysAtDifferentFrameRatesGiveSameResult()
        {
            uint? expected = null;
            foreach (double fps in new[] { 24.0, 60.0, 144.0, 37.3 })
            {
                var flow = AppLab.Flow();
                double t0 = 0.1;
                var keys = new (double, FlowKey, bool)[]
                {
                    (t0, FlowKey.Confirm, true), (t0 + 0.05, FlowKey.Confirm, false),
                    (t0 + 0.3, FlowKey.Confirm, true), (t0 + 0.35, FlowKey.Confirm, false),
                    (t0 + 0.6, FlowKey.Up, true), (t0 + 1.4, FlowKey.Up, false),
                    (t0 + 1.5, FlowKey.Right, true), (t0 + 2.9, FlowKey.Right, false),
                    (t0 + 3.0, FlowKey.Undo, true), (t0 + 3.05, FlowKey.Undo, false),
                };
                // 実際の入力と同じく、そのフレームまでに起きたキーだけを Advance の前に渡す。
                int next = 0;
                for (double now = 0; now < 4; now += 1 / fps)
                {
                    while (next < keys.Length && keys[next].Item1 <= now)
                    {
                        var (time, key, down) = keys[next++];
                        flow.Key(time, key, down);
                    }

                    flow.Advance(now);
                }

                uint hash = flow.Puzzle!.Hash();
                expected ??= hash;
                Assert.That(hash, Is.EqualTo(expected), $"{fps} fps");
                Assert.That(flow.Puzzle.Moves, Is.GreaterThan(3));
            }
        }

        [Test]
        public void LongFrameIsCappedAndDropsOldPresses()
        {
            var flow = AppLab.PlayLevel(0, AppLab.OpenField);
            long tick = flow.Tick;
            int x = AppLab.BotX(flow);
            double start = flow.TimeOf(tick);
            flow.Key(start + 0.01, FlowKey.Right, true);
            flow.Key(start + 0.02, FlowKey.Right, false);
            flow.Advance(start + 5);
            Assert.That(flow.Tick - tick, Is.EqualTo(RuleFlow.FrameTickLimit));
            Assert.That(AppLab.BotX(flow), Is.EqualTo(x), "飛ばした区間の押下は捨てる");
        }

        [Test]
        public void PauseStopsMovesUntilResumed()
        {
            var flow = AppLab.PlayLevel(0, AppLab.OpenField);
            Playability.Press(flow, FlowKey.Back);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            int x = AppLab.BotX(flow);
            Playability.Press(flow, FlowKey.Right);
            Assert.That(AppLab.BotX(flow), Is.EqualTo(x));
            Assert.That(flow.Cursor, Is.EqualTo(1), "一時停止の中ではメニューを動かす");
            Playability.Press(flow, FlowKey.Up);
            Playability.Press(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            Playability.Press(flow, FlowKey.Right);
            Assert.That(AppLab.BotX(flow), Is.EqualTo(x + 1));
        }

        [Test]
        public void WinShowsResultAfterDelay_AndRefusesUndoMeanwhile()
        {
            var settings = new FlowSettings();
            var flow = AppLab.PlayLevel(4, null, settings);
            var pilot = new Pilot(flow, AppLab.Solutions.Moves[4]);
            while (pilot.SendNext(flow.TimeOf(flow.Tick + 1))) { flow.StepOneTick(); }
            Assert.That(flow.Puzzle!.Status, Is.EqualTo(PuzzleStatus.Won));
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            Assert.That(flow.TakeEvents(), Has.Member(FlowEvent.Won));

            Playability.Press(flow, FlowKey.Undo);
            Playability.Press(flow, FlowKey.Back);
            Assert.That(flow.Log[flow.Log.Count - 1].Accepted, Is.False);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play), "勝った後の Esc は一時停止にしない");

            AppLab.Steps(flow, settings.WinDelayTicks);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(pilot.Finish(), Is.True, string.Join(" / ", pilot.Failures));
            Assert.That(flow.IsCleared(4), Is.True);
            Assert.That(flow.BestMoves(4), Is.EqualTo(AppLab.Solutions.Moves[4].Length));

            Playability.Press(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            Assert.That(flow.LevelIndex, Is.EqualTo(5), "次の問題");
        }

        [Test]
        public void LastLevelResultCannotSelectNext()
        {
            var flow = AppLab.PlayLevel(9);
            var pilot = new Pilot(flow, AppLab.Solutions.Moves[9]);
            while (pilot.SendNext(flow.TimeOf(flow.Tick + 1))) { flow.StepOneTick(); }
            AppLab.Steps(flow, flow.Settings.WinDelayTicks + 1);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(flow.Cursor, Is.EqualTo(1));
            Playability.Press(flow, FlowKey.Up);
            Assert.That(flow.Cursor, Is.EqualTo(1));
            Playability.Press(flow, FlowKey.Confirm);
            Assert.That(flow.LevelIndex, Is.EqualTo(9), "もう一度");
            Assert.That(flow.Puzzle!.Moves, Is.EqualTo(0));
        }

        [Test]
        public void StuckAllowsUndoAndEmitsOnce()
        {
            var levels = LevelBook.Parse(
                "legend\nB thing BOT\nb text BOT\n= text IS\nm text ME\nend\nlevel 詰み\nmap\n.....\n.b=m.\n...B.\nend\n",
                AppLab.Words).Require();
            var flow = AppLab.PlayLevel(0, levels);
            flow.TakeEvents();
            Playability.Press(flow, FlowKey.Up);
            Assert.That(flow.Puzzle!.Status, Is.EqualTo(PuzzleStatus.Stuck));
            Assert.That(flow.TakeEvents().Count(e => e == FlowEvent.Stuck), Is.EqualTo(1));
            Playability.Press(flow, FlowKey.Down);
            Assert.That(flow.TakeEvents(), Has.No.Member(FlowEvent.Stuck), "行き詰まり中の移動は出来事を重ねない");
            Playability.Press(flow, FlowKey.Undo);
            Assert.That(flow.Puzzle.Status, Is.EqualTo(PuzzleStatus.Playing));
        }

        [Test]
        public void PilotReportsMovesThatDoNotApply()
        {
            var flow = AppLab.PlayLevel(0, AppLab.OpenField);
            var pilot = new Pilot(flow, "UUUU");
            while (pilot.SendNext(flow.TimeOf(flow.Tick + 1))) { flow.StepOneTick(); }
            Assert.That(pilot.Finish(), Is.False);
            Assert.That(pilot.Failures.Any(f => f.Contains("Blocked", StringComparison.Ordinal)), Is.True, string.Join(" / ", pilot.Failures));
        }

        [Test]
        public void PilotChecksTheLastMoveAfterTheMatchEnded()
        {
            var flow = AppLab.PlayLevel(4);
            var pilot = new Pilot(flow, AppLab.Solutions.Moves[4]);
            while (pilot.SendNext(flow.TimeOf(flow.Tick + 1))) { flow.StepOneTick(); }
            AppLab.Steps(flow, flow.Settings.WinDelayTicks + 1);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(pilot.Finish(), Is.True, "結果の画面に移った後でも最後の手を照合する");

            var cut = AppLab.PlayLevel(4);
            var partial = new Pilot(cut, AppLab.Solutions.Moves[4]);
            partial.SendNext(cut.TimeOf(cut.Tick + 1));
            Assert.That(partial.Finish(), Is.False, "送った手が当たる前に照合すると未照合として失敗");
        }

        [TestCase(0, 7, 6, 40, "RepeatDelayTicks")]
        [TestCase(14, 0, 0, 40, "RepeatIntervalTicks")]
        [TestCase(14, 7, 8, 40, "SlideTicks")]
        [TestCase(14, 7, -1, 40, "SlideTicks")]
        [TestCase(14, 7, 6, -1, "WinDelayTicks")]
        [TestCase(14, 7, 6, FlowSettings.MaxTicks + 1, "WinDelayTicks")]
        public void SettingsOutOfRangeAreRejected(int delay, int interval, int slide, int win, string name)
        {
            var s = new FlowSettings { RepeatDelayTicks = delay, RepeatIntervalTicks = interval, SlideTicks = slide, WinDelayTicks = win };
            Assert.That(s.Validate(), Does.StartWith(name));
            Assert.Throws<ArgumentException>(() => new RuleFlow(AppLab.Levels, AppLab.Words, s));
        }

        [Test]
        public void SettingsAtBoundsAreAccepted()
        {
            var s = new FlowSettings { RepeatDelayTicks = 1, RepeatIntervalTicks = 1, SlideTicks = 1, WinDelayTicks = 0 };
            Assert.That(s.Validate(), Is.Null);
            Assert.That(Playability.Check(AppLab.Levels, AppLab.Words, AppLab.Solutions, s), Is.Empty);
        }

        [Test]
        public void EventsReportRuleChangesAndDestruction()
        {
            var flow = AppLab.PlayLevel(2);
            flow.TakeEvents();
            Playability.Press(flow, FlowKey.Right);
            Playability.Press(flow, FlowKey.Up);
            Assert.That(flow.TakeEvents(), Is.EqualTo(new[] { FlowEvent.Moved, FlowEvent.Moved }));
            Playability.Press(flow, FlowKey.Up);
            Assert.That(flow.TakeEvents(), Is.EqualTo(new[] { FlowEvent.Moved, FlowEvent.RulesChanged }), "CRATE IS PUSH ができた");
        }
    }
}

namespace Game.App.Tests
{
    public sealed class ClickTests
    {
        private static void Click(RuleFlow flow, int item, int? version = null)
        {
            flow.Click(flow.TimeOf(flow.Tick + 1), version ?? flow.ScreenVersion, item);
            flow.StepOneTick();
        }

        [Test]
        public void ClickingTitleButtonsOpensSelectAndHowTo()
        {
            var flow = AppLab.Flow();
            Click(flow, 1);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.HowTo));
            Click(flow, 0);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title), "遊び方の「タイトルへ戻る」");
            Click(flow, 0);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Select));
        }

        [Test]
        public void ClickingACardStartsThatLevel()
        {
            var flow = AppLab.Flow();
            Click(flow, 0);
            Click(flow, 6);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            Assert.That(flow.LevelIndex, Is.EqualTo(6));
        }

        [Test]
        public void ClickPressedOnAnEarlierScreenIsDropped()
        {
            var flow = AppLab.Flow();
            int titleVersion = flow.ScreenVersion;
            double t = flow.TimeOf(flow.Tick + 1);
            flow.Key(t, FlowKey.Confirm, true);
            flow.Key(t, FlowKey.Confirm, false);
            flow.Click(t + 0.001, titleVersion, 1);
            flow.StepOneTick();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Select), "タイトルで押したクリックは、Enter で移った一覧の 2 枚目の札にならない");
            Assert.That(flow.Cursor, Is.EqualTo(0));

            Click(flow, 3, titleVersion);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Select), "古い版のクリックは後の Tick でも捨てる");
        }

        [Test]
        public void ClicksDuringPlayAndOutOfRangeDoNothing()
        {
            var flow = AppLab.PlayLevel(0, AppLab.OpenField);
            var board = flow.Puzzle!.Board;
            Click(flow, 0);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            Assert.That(flow.Puzzle.Board, Is.SameAs(board));

            Playability.Press(flow, FlowKey.Back);
            Click(flow, RuleFlow.PauseItems);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Click(flow, 2);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Select), "一時停止の「問題の一覧へ」");
        }

        [Test]
        public void LastResultNextButtonIsNotClickable_OtherButtonsAre()
        {
            var flow = AppLab.PlayLevel(9);
            var pilot = new Pilot(flow, AppLab.Solutions.Moves[9]);
            while (pilot.SendNext(flow.TimeOf(flow.Tick + 1))) { flow.StepOneTick(); }
            AppLab.Steps(flow, flow.Settings.WinDelayTicks + 1);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Click(flow, 0);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result), "最後の問題の「次の問題へ」は押せない");
            Click(flow, 1);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            Assert.That(flow.LevelIndex, Is.EqualTo(9), "もう一度");
        }

        [Test]
        public void DroppingPendingClicksKeepsKeys()
        {
            var flow = AppLab.Flow();
            double t = flow.TimeOf(flow.Tick + 1);
            flow.Click(t, flow.ScreenVersion, 1);
            flow.Key(t, FlowKey.Down, true);
            flow.Key(t, FlowKey.Down, false);
            flow.DropPendingClicks();
            flow.StepOneTick();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(flow.Cursor, Is.EqualTo(1), "キーは残る");
        }
    }
}
