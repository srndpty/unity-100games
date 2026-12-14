using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using Game.App;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    public sealed class FlowTests
    {
        // Core の SolutionTests と同じ値：Flow を通して再生しても同じ進行になる。
        private static readonly uint[] _finalHashes = { 0x91DEE176u, 0xF4478AD2u, 0xB16CF249u, 0xDDB9FE8Du, 0xDB7182E7u };

        private static LevelBook Book => LevelBook.Parse(Data("Levels.txt")).Require();

        private static SolutionBook Solutions => SolutionBook.Parse(Data("Solutions.txt"), Book.Levels.Count).Require();

        private static string Data(string name, [CallerFilePath] string source = "")
        {
            var dir = Path.GetDirectoryName(source) ?? ".";
            return File.ReadAllText(Path.GetFullPath(Path.Combine(dir, "..", "..", "Game", "Data", name)));
        }

        private static RewindFlow NewFlow(LevelBook? book = null, FlowSettings? settings = null)
        {
            var flow = new RewindFlow(book ?? Book, new RewindConfig(), settings ?? new FlowSettings());
            flow.Start(0);
            return flow;
        }

        /// <summary>タイトルから問題 <paramref name="level"/>（0 から）を始める。</summary>
        private static RewindFlow Begin(int level, LevelBook? book = null, FlowSettings? settings = null)
        {
            var flow = NewFlow(book, settings);
            Playability.Press(flow, FlowKey.Confirm);
            for (var i = 0; i < level; i++) { Playability.Press(flow, FlowKey.Right); }
            Playability.Press(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            Assert.That(flow.LevelIndex, Is.EqualTo(level));
            return flow;
        }

        private static void Hold(RewindFlow flow, FlowKey key, bool down, int source = 0) =>
            flow.Key(flow.TimeOf(flow.Tick) + (0.5 / FlowSettings.TickRate), key, down, source);

        private static void Steps(RewindFlow flow, int ticks)
        {
            for (var i = 0; i < ticks; i++) { flow.StepOneTick(); }
        }

        [Test]
        public void 製品の設定で全ての問をタイトルから解ける()
        {
            var problems = Playability.Check(Book, Solutions, new RewindConfig(), new FlowSettings());
            Assert.That(problems, Is.Empty, string.Join("\n", problems));
        }

        [TestCase(0), TestCase(1), TestCase(2), TestCase(3), TestCase(4)]
        public void 操縦役の再生はCoreの再生と同じ進行になる(int level)
        {
            var flow = Begin(level);
            Assert.That(Playability.Solve(flow, Solutions.Routes[level], out var failures), Is.True, string.Join(" / ", failures));
            Assert.That(flow.Run!.Hash(), Is.EqualTo(_finalHashes[level]));
            Assert.That(flow.Audit()!.Ok, Is.True);
            Assert.That(flow.IsCleared(level), Is.True);
            Steps(flow, flow.Settings.WinDelayTicks);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
        }

        /// <summary>時刻付きのキーを、1 フレームに進める Tick の数を変えて当てても、同じ進行になる。</summary>
        [TestCase(1), TestCase(3), TestCase(7), TestCase(0)]
        public void フレームの分け方に依らず同じ進行になる(int framesTicks)
        {
            var flow = Begin(4);
            var baseTick = flow.Tick;
            var route = Solutions.Routes[4];
            var holding = new bool[4];
            var keys = new[] { FlowKey.Left, FlowKey.Right, FlowKey.Jump, FlowKey.Rewind };
            var i = 0;
            foreach (var step in route.Ticks())
            {
                // Tick の途中の時刻（Tick ごとに少しずらす）に、押している状態を合わせる。
                var time = flow.TimeOf(baseTick + i) + ((0.2 + (0.6 * (i % 5) / 5.0)) / FlowSettings.TickRate);
                var rewind = step.Action == RouteAction.Rewind;
                var want = new[] { !rewind && step.Input.Horizontal < 0, !rewind && step.Input.Horizontal > 0, !rewind && step.Input.Jump, rewind };
                for (var k = 0; k < keys.Length; k++)
                {
                    if (want[k] == holding[k]) { continue; }
                    holding[k] = want[k];
                    flow.Key(time, keys[k], want[k], k);
                }

                i++;
            }

            var end = baseTick + i + 2;
            var rng = new Random(7);
            var now = flow.TimeOf(baseTick);
            while (flow.Tick < end && flow.Screen == FlowScreen.Play)
            {
                var ticks = framesTicks > 0 ? framesTicks : rng.Next(1, RewindFlow.FrameTickLimit);
                now += (ticks + 0.37) / FlowSettings.TickRate;
                flow.Advance(Math.Min(now, flow.TimeOf(end)));
            }

            Assert.That(flow.Run!.Status, Is.EqualTo(RunStatus.Cleared));
            Assert.That(flow.Run.Hash(), Is.EqualTo(_finalHashes[4]));
        }

        [Test]
        public void 一時停止の間は世界と免疫の時計が止まる()
        {
            var flow = Begin(2);
            Hold(flow, FlowKey.Rewind, true);
            Steps(flow, 10);
            var run = flow.Run!;
            Assert.That(run.ImmuneTick, Is.EqualTo(10));
            Assert.That(flow.Rewinding, Is.True);

            Playability.Press(flow, FlowKey.Back);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            var hash = run.Hash();
            Steps(flow, 60);
            Assert.That(run.Hash(), Is.EqualTo(hash));
            Assert.That(flow.Rewinding, Is.False);

            // 続けると、押したままの Shift は押し直すまで効かない。
            Playability.Press(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            var immune = run.ImmuneTick;
            var world = run.WorldTick;
            Steps(flow, 5);
            Assert.That(run.WorldTick, Is.EqualTo(world + 5), "進んでいる（巻き戻していない）");
            Assert.That(run.ImmuneTick, Is.EqualTo(immune + 5));
            Hold(flow, FlowKey.Rewind, false);
            Hold(flow, FlowKey.Rewind, true);
            Steps(flow, 3);
            Assert.That(run.WorldTick, Is.EqualTo(world + 2));
        }

        [Test]
        public void フォーカスを失うと一時停止になり_押している状態を捨てる()
        {
            var flow = Begin(0);
            Hold(flow, FlowKey.Right, true);
            Steps(flow, 5);
            var x = flow.Run!.Player.Body.X;
            Assert.That(x, Is.GreaterThan(flow.Run.Level.StartBox.X));
            flow.FocusLost();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Playability.Press(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            Steps(flow, 20);
            Assert.That(flow.Run.Player.VelocityX, Is.EqualTo(0), "右を押したままになっていない");
        }

        [Test]
        public void 倒れたら時間が止まり_巻き戻すかやり直すと再開する()
        {
            var book = LevelBook.Parse("level トゲ\nmap\n......\n.S^..G\n######\nend\n").Require();
            var flow = Begin(0, book);
            var run = flow.Run!;
            Hold(flow, FlowKey.Right, true);
            for (var t = 0; t < 60 && run.Status == RunStatus.Playing; t++) { flow.StepOneTick(); }
            Assert.That(run.Status, Is.EqualTo(RunStatus.Fallen));
            Assert.That(flow.TakeEvents(), Does.Contain(FlowEvent.Fell));
            var world = run.WorldTick;
            Steps(flow, 20);
            Assert.That(run.WorldTick, Is.EqualTo(world), "倒れている間は進まない");
            Assert.That(flow.Records.Last().Kind, Is.EqualTo(TickKind.Wait));

            Hold(flow, FlowKey.Right, false);
            Hold(flow, FlowKey.Rewind, true);
            Steps(flow, 3);
            Hold(flow, FlowKey.Rewind, false);
            Steps(flow, 1);
            Assert.That(run.Status, Is.EqualTo(RunStatus.Playing));
            Assert.That(run.WorldTick, Is.EqualTo(world - 3 + 1));

            Playability.Press(flow, FlowKey.Restart);
            Assert.That(run.Restarts, Is.EqualTo(1));
            Assert.That(run.WorldTick, Is.EqualTo(1));
        }

        [Test]
        public void 同じTickの中で押して離したジャンプも効く()
        {
            var flow = Begin(0);
            Steps(flow, 3);
            var t = flow.TimeOf(flow.Tick) + (0.3 / FlowSettings.TickRate);
            flow.Key(t, FlowKey.Jump, true);
            flow.Key(t + (0.1 / FlowSettings.TickRate), FlowKey.Jump, false);
            flow.StepOneTick();
            Assert.That(flow.TakeEvents(), Does.Contain(FlowEvent.Jumped));
        }

        [Test]
        public void 押したまま着地して_同じTickの中で離して押し直したジャンプも効く()
        {
            var flow = Begin(0);
            Steps(flow, 3);
            Hold(flow, FlowKey.Jump, true);
            flow.StepOneTick();
            Assert.That(flow.TakeEvents(), Does.Contain(FlowEvent.Jumped));
            var run = flow.Run!;
            for (var t = 0; t < 120 && !(run.Player.Grounded && run.Player.VelocityY == 0 && t > 2); t++) { flow.StepOneTick(); }
            Assert.That(run.Player.Grounded, Is.True, "押したまま着地した");
            flow.TakeEvents();

            var at = flow.TimeOf(flow.Tick);
            flow.Key(at + (0.3 / FlowSettings.TickRate), FlowKey.Jump, false);
            flow.Key(at + (0.6 / FlowSettings.TickRate), FlowKey.Jump, true);
            flow.StepOneTick();
            Assert.That(flow.TakeEvents(), Does.Contain(FlowEvent.Jumped), "離して押し直した押下で跳ぶ");
        }

        [Test]
        public void 一覧で押したままの巻き戻しは_遊ぶ画面で押し直すまで効かない()
        {
            var flow = NewFlow();
            Playability.Press(flow, FlowKey.Confirm);
            Hold(flow, FlowKey.Rewind, true);
            Steps(flow, 2);
            Playability.Press(flow, FlowKey.Confirm);
            Steps(flow, 10);
            Assert.That(flow.Run!.RewindTicks, Is.EqualTo(0));
            Assert.That(flow.Run.WorldTick, Is.EqualTo(10), "遊ぶ画面に入った Tick は進めない");
        }

        [Test]
        public void 物理キーごとに押している状態を持つ()
        {
            var flow = Begin(0);
            Hold(flow, FlowKey.Right, true, 0);
            Hold(flow, FlowKey.Right, true, 1);
            Steps(flow, 5);
            Hold(flow, FlowKey.Right, false, 0);
            Steps(flow, 20);
            Assert.That(flow.Run!.Player.VelocityX, Is.EqualTo(flow.Config.MoveSpeed), "もう 1 つのキーで押したまま");
            Hold(flow, FlowKey.Right, false, 1);
            Steps(flow, 20);
            Assert.That(flow.Run.Player.VelocityX, Is.EqualTo(0));
        }

        [Test]
        public void 一時停止をまたいで押したままのキーは_同じ操作の別のキーを離しても復活しない()
        {
            var flow = Begin(0);
            Hold(flow, FlowKey.Right, true, 0);
            Steps(flow, 5);
            Playability.Press(flow, FlowKey.Back);
            Playability.Press(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            Steps(flow, 30);
            Assert.That(flow.Run!.Player.VelocityX, Is.EqualTo(0), "押したままの → は効かない");

            Hold(flow, FlowKey.Right, true, 1);
            Steps(flow, 20);
            Assert.That(flow.Run.Player.VelocityX, Is.EqualTo(flow.Config.MoveSpeed), "D を押している間は進む");
            Hold(flow, FlowKey.Right, false, 1);
            Steps(flow, 20);
            Assert.That(flow.Run.Player.VelocityX, Is.EqualTo(0), "D を離すと止まる（→ は押したままでも効かない）");

            // → を押し直すと効く。
            Hold(flow, FlowKey.Right, false, 0);
            Hold(flow, FlowKey.Right, true, 0);
            Steps(flow, 20);
            Assert.That(flow.Run.Player.VelocityX, Is.EqualTo(flow.Config.MoveSpeed));
        }

        [Test]
        public void 一時停止をまたいだ左Shiftは_右Shiftを離した後に巻き戻しを続けない()
        {
            var flow = Begin(0);
            Hold(flow, FlowKey.Right, true, 2);
            Steps(flow, 30);
            Hold(flow, FlowKey.Right, false, 2);
            Hold(flow, FlowKey.Rewind, true, 0);
            Steps(flow, 3);
            Assert.That(flow.Rewinding, Is.True);
            Playability.Press(flow, FlowKey.Back);
            Playability.Press(flow, FlowKey.Confirm);
            Steps(flow, 3);
            Assert.That(flow.Rewinding, Is.False, "押したままの左 Shift は効かない");

            Hold(flow, FlowKey.Rewind, true, 1);
            Steps(flow, 3);
            Assert.That(flow.Rewinding, Is.True, "右 Shift を押している間は巻き戻す");
            Hold(flow, FlowKey.Rewind, false, 1);
            var world = flow.Run!.WorldTick;
            Steps(flow, 5);
            Assert.That(flow.Rewinding, Is.False, "右 Shift を離すと止まる");
            Assert.That(flow.Run.WorldTick, Is.EqualTo(world + 5));
        }

        [Test]
        public void 無効なキーを押したまま別のキーで押すと_メニューは1回だけ動く()
        {
            var flow = NewFlow();
            Hold(flow, FlowKey.Down, true, 0);
            flow.StepOneTick();
            Assert.That(flow.Cursor, Is.EqualTo(1), "タイトルで ↓ を押す");
            Playability.Press(flow, FlowKey.Up);
            Playability.Press(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Select));
            Assert.That(flow.Cursor, Is.EqualTo(0));
            Steps(flow, 60);
            Assert.That(flow.Cursor, Is.EqualTo(0), "前の画面から押したままの ↓ は繰り返さない");

            Hold(flow, FlowKey.Down, true, 1);
            flow.StepOneTick();
            Assert.That(flow.Cursor, Is.EqualTo(1), "S の押下で 1 回だけ動く");
            Hold(flow, FlowKey.Down, false, 1);
            Steps(flow, 60);
            Assert.That(flow.Cursor, Is.EqualTo(1), "S を離した後、押したままの ↓ で繰り返さない");
        }

        [Test]
        public void 前の画面で押したクリックは捨てる()
        {
            var flow = NewFlow();
            var version = flow.ScreenVersion;
            Playability.Press(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Select));
            flow.Click(flow.TimeOf(flow.Tick) + 0.001, version, 1);
            flow.StepOneTick();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Select));
            flow.Click(flow.TimeOf(flow.Tick) + 0.001, flow.ScreenVersion, 1);
            flow.StepOneTick();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            Assert.That(flow.LevelIndex, Is.EqualTo(1));
        }

        [Test]
        public void 結果からもう一度を選ぶと新しい進行で始まる()
        {
            var flow = Begin(0);
            Playability.Solve(flow, Solutions.Routes[0], out _);
            Steps(flow, flow.Settings.WinDelayTicks);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            var round = flow.Round;
            Playability.Press(flow, FlowKey.Down);
            Playability.Press(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            Assert.That(flow.Round, Is.EqualTo(round + 1));
            Assert.That(flow.Run!.WorldTick, Is.LessThanOrEqualTo(1));
            Assert.That(flow.Run.Immune.Pressed.Any(p => p), Is.False);
            Assert.That(flow.BestTicks(0), Is.GreaterThan(0));
        }

        [Test]
        public void クリアの後は入力を受け付けない()
        {
            var flow = Begin(0);
            Playability.Solve(flow, Solutions.Routes[0], out _);
            var hash = flow.Run!.Hash();
            Hold(flow, FlowKey.Rewind, true);
            Playability.Press(flow, FlowKey.Restart);
            Steps(flow, 5);
            Assert.That(flow.Run.Hash(), Is.EqualTo(hash));
            Playability.Press(flow, FlowKey.Back);
            Assert.That(flow.Screen, Is.Not.EqualTo(FlowScreen.Paused));
        }

        [Test]
        public void 設定の範囲外を拒否する()
        {
            Assert.That(new FlowSettings { WinDelayTicks = -1 }.Validate(), Is.Not.Null);
            Assert.That(new FlowSettings { RepeatDelayTicks = 0 }.Validate(), Is.Not.Null);
            Assert.That(new FlowSettings().Validate(), Is.Null);
            Assert.That(Playability.Check(Book, Solutions, new RewindConfig(), new FlowSettings { RepeatIntervalTicks = 0 }), Is.Not.Empty);
        }

        [Test]
        public void 結果の文()
        {
            Assert.That(Texts.Seconds(90), Is.EqualTo("1.5 秒"));
            var flow = Begin(0);
            var lines = Texts.ResultLines(flow.Run!, 0);
            Assert.That(lines[0], Does.StartWith("かかった時間"));
            Assert.That(Texts.Switches(flow.Run!), Is.EqualTo("緑のスイッチ 0/1"));
            Assert.That(Texts.Heading(flow.Run!.Level), Is.EqualTo("1. 緑のスイッチ"));
            Assert.That(new List<string>(Texts.HowTo), Is.Not.Empty);
        }
    }
}
