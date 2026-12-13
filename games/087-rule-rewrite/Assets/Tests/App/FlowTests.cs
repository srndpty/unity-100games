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
                foreach (var (time, key, down) in keys) { flow.Key(time, key, down); }
                for (double now = 0; now < 4; now += 1 / fps) { flow.Advance(now); }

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
