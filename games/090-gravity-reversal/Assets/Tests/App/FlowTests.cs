using System;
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
        private static readonly uint[] _finalHashes = { 0x20925AB7u, 0x89AF390Eu, 0xE7B8185Au, 0x3D948B6Fu, 0xA9B66DB8u };

        private static RoomBook Book => RoomBook.Parse(Data("Rooms.txt")).Require();

        private static SolutionBook Solutions => SolutionBook.Parse(Data("Solutions.txt"), Book.Count).Require();

        private static string Data(string name, [CallerFilePath] string source = "")
        {
            var dir = Path.GetDirectoryName(source) ?? ".";
            return File.ReadAllText(Path.GetFullPath(Path.Combine(dir, "..", "..", "Game", "Data", name)));
        }

        private static GravityFlow NewFlow(FlowSettings? settings = null)
        {
            var flow = new GravityFlow(Book, new GravityConfig(), settings ?? new FlowSettings());
            flow.Start(0);
            return flow;
        }

        /// <summary>タイトルから部屋 <paramref name="room"/>（0 から）を始める。</summary>
        private static GravityFlow Begin(int room, FlowSettings? settings = null)
        {
            var flow = NewFlow(settings);
            Playability.Press(flow, FlowKey.Confirm);
            for (var i = 0; i < room; i++) { Playability.Press(flow, FlowKey.Right); }
            Playability.Press(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            Assert.That(flow.RoomIndex, Is.EqualTo(room));
            return flow;
        }

        /// <summary>今の Tick の途中の時刻にキーを送る（次の StepOneTick で当たる）。</summary>
        private static void Hold(GravityFlow flow, FlowKey key, bool down, int source = 0) =>
            flow.Key(flow.TimeOf(flow.Tick) + (0.5 / FlowSettings.TickRate), key, down, source);

        private static void Tap(GravityFlow flow, FlowKey key)
        {
            Hold(flow, key, true);
            Hold(flow, key, false);
        }

        private static void Steps(GravityFlow flow, int ticks)
        {
            for (var i = 0; i < ticks; i++) { flow.StepOneTick(); }
        }

        /// <summary>止まって接地するまで何も押さずに進める。</summary>
        private static void Settle(GravityFlow flow)
        {
            for (var i = 0; i < 200 && !(flow.Run!.Player.Grounded && flow.Run.Player.VelocityRight == 0); i++) { flow.StepOneTick(); }
            Assert.That(flow.Run!.Player.Grounded, Is.True);
        }

        private static TickRecord LastStep(GravityFlow flow) => flow.Records.Last(r => r.Kind == RecordKind.Step);

        [Test]
        public void 製品の設定で全ての部屋をタイトルから解ける()
        {
            var problems = Playability.Check(Book, Solutions, new GravityConfig(), new FlowSettings());
            Assert.That(problems, Is.Empty, string.Join("\n", problems));
        }

        [TestCase(0), TestCase(1), TestCase(2), TestCase(3), TestCase(4)]
        public void 操縦役の再生はCoreの再生と同じ進行になる(int room)
        {
            var flow = Begin(room);
            Assert.That(Playability.Solve(flow, Solutions.Routes[room], out var failures), Is.True, string.Join(" / ", failures));
            Assert.That(flow.Run!.Hash(), Is.EqualTo(_finalHashes[room]));
            Assert.That(flow.IsCleared(room), Is.True);
            Assert.That(flow.BestTicks(room), Is.EqualTo(flow.Run.Ticks));
            Steps(flow, flow.Settings.WinDelayTicks);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(flow.Cursor, Is.EqualTo(room + 1 < Book.Count ? 0 : 1), "最後の部屋では「次の部屋へ」を選ばない");
        }

        /// <summary>時刻付きのキーを、1 フレームに進める Tick の数を変えて当てても、同じ進行になる（切り替えのキーも含む）。</summary>
        [TestCase(1), TestCase(3), TestCase(7), TestCase(0)]
        public void フレームの分け方に依らず同じ進行になる(int framesTicks)
        {
            var flow = Begin(4);
            var baseTick = flow.Tick;
            var route = Solutions.Routes[4];
            var holding = new bool[3];
            var keys = new[] { FlowKey.Left, FlowKey.Right, FlowKey.Jump };
            var i = 0;
            foreach (var step in route.Ticks())
            {
                // Tick の途中の時刻（Tick ごとに少しずらす）に、押している状態を合わせる。
                var time = flow.TimeOf(baseTick + i) + ((0.2 + (0.6 * (i % 5) / 5.0)) / FlowSettings.TickRate);
                var want = new[] { step.Input.Horizontal < 0, step.Input.Horizontal > 0, step.Input.Jump };
                for (var k = 0; k < keys.Length; k++)
                {
                    if (want[k] == holding[k]) { continue; }
                    holding[k] = want[k];
                    flow.Key(time, keys[k], want[k], k);
                }

                if (step.Input.Turn != Turn.None)
                {
                    var key = step.Input.Turn switch { Turn.Up => FlowKey.Up, Turn.Left => FlowKey.TurnLeft, _ => FlowKey.TurnRight };
                    flow.Key(time, key, true);
                    flow.Key(time + (0.1 / FlowSettings.TickRate), key, false);
                }

                i++;
            }

            var end = baseTick + i + 2;
            var rng = new Random(7);
            var now = flow.TimeOf(baseTick);
            while (flow.Tick < end && flow.Screen == FlowScreen.Play)
            {
                var ticks = framesTicks > 0 ? framesTicks : rng.Next(1, GravityFlow.FrameTickLimit);
                now += (ticks + 0.37) / FlowSettings.TickRate;
                flow.Advance(Math.Min(now, flow.TimeOf(end)));
            }

            Assert.That(flow.Run!.Status, Is.EqualTo(RunStatus.Cleared));
            Assert.That(flow.Run.Hash(), Is.EqualTo(_finalHashes[4]));
        }

        /// <summary>入力の受付の表：遊ぶ画面で、切り替えのキーは画面から見た向きで Core に渡る。</summary>
        [TestCase(FlowKey.Up, Turn.Up)]
        [TestCase(FlowKey.TurnLeft, Turn.Left)]
        [TestCase(FlowKey.TurnRight, Turn.Right)]
        public void 切り替えのキーは画面から見た向きで渡る(FlowKey key, Turn turn)
        {
            var flow = Begin(1);
            Settle(flow);
            Tap(flow, key);
            flow.StepOneTick();
            Assert.That(LastStep(flow).Input, Is.EqualTo(new PlayerInput(0, false, false, turn)));
            Assert.That(flow.Run!.Player.Gravity, Is.EqualTo(GravityFrame.Apply(Gravity.Down, turn)));
            Assert.That(flow.TakeEvents(), Has.Member(FlowEvent.Turned));
        }

        [Test]
        public void 同じTickに2つの切り替えを押したら先の押下だけが効く()
        {
            var flow = Begin(1);
            Settle(flow);
            var t = flow.TimeOf(flow.Tick);
            flow.Key(t + (0.6 / FlowSettings.TickRate), FlowKey.TurnLeft, true);
            flow.Key(t + (0.3 / FlowSettings.TickRate), FlowKey.TurnRight, true);
            flow.StepOneTick();
            Assert.That(LastStep(flow).Input.Turn, Is.EqualTo(Turn.Right), "時刻の早い方");
            Assert.That(flow.Run!.Turns, Is.EqualTo(1));

            // 押したままの切り替えのキーは、次の Tick に効かない（押した Tick に 1 回だけ）。
            flow.StepOneTick();
            Assert.That(LastStep(flow).Input.Turn, Is.EqualTo(Turn.None));
        }

        [Test]
        public void 宙での切り替えは断られて理由が出る()
        {
            var flow = Begin(1);
            Settle(flow);
            Tap(flow, FlowKey.Jump);
            Steps(flow, 3);
            Assert.That(flow.Run!.Player.Grounded, Is.False);
            flow.TakeEvents();
            Tap(flow, FlowKey.TurnRight);
            flow.StepOneTick();
            Assert.That(flow.Run.Player.Gravity, Is.EqualTo(Gravity.Down));
            Assert.That(flow.Run.LastRefusal, Is.EqualTo(TurnOutcome.Airborne));
            Assert.That(flow.TakeEvents(), Has.Member(FlowEvent.TurnRefused));
            Assert.That(Texts.Refusal(flow.Run.LastRefusal), Is.Not.Empty);
            Assert.That(flow.Refusal, Is.EqualTo(TurnOutcome.Airborne));
            Assert.That(flow.RefusalShown, Is.True);
            Steps(flow, GravityFlow.RefusalNoticeTicks - 2);
            Assert.That(flow.RefusalShown, Is.True);
            flow.StepOneTick();
            Assert.That(flow.RefusalShown, Is.False, "知らせは決まった Tick だけ出す");
        }

        [Test]
        public void 同じTickの中で押して離したジャンプも効く()
        {
            var flow = Begin(1);
            Settle(flow);
            Tap(flow, FlowKey.Jump);
            flow.StepOneTick();
            Assert.That(LastStep(flow).Input.JumpPressed, Is.True);
            Assert.That(flow.Run!.Player.VelocityUp, Is.GreaterThan(0));
        }

        [Test]
        public void 一覧で押したままの上やジャンプは_遊ぶ画面で押し直すまで効かない()
        {
            var flow = NewFlow();
            Playability.Press(flow, FlowKey.Confirm);
            Hold(flow, FlowKey.Up, true);
            Hold(flow, FlowKey.Jump, true);
            flow.StepOneTick();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play), "ジャンプで決定した");
            Steps(flow, 30);
            Assert.That(flow.Run!.Turns, Is.Zero);
            Assert.That(flow.Records.All(r => !r.Input.Jump), Is.True);

            Hold(flow, FlowKey.Up, false);
            Hold(flow, FlowKey.Up, true);
            flow.StepOneTick();
            Assert.That(flow.Run.Turns, Is.EqualTo(1));
        }

        [Test]
        public void 物理キーごとに押している状態を持つ()
        {
            var flow = Begin(1);
            Settle(flow);
            Hold(flow, FlowKey.Right, true, 0);
            Hold(flow, FlowKey.Right, true, 1);
            flow.StepOneTick();
            Hold(flow, FlowKey.Right, false, 0);
            flow.StepOneTick();
            Assert.That(LastStep(flow).Input.Horizontal, Is.EqualTo(1), "D を押したまま");
            Hold(flow, FlowKey.Right, false, 1);
            flow.StepOneTick();
            Assert.That(LastStep(flow).Input.Horizontal, Is.Zero);
        }

        [Test]
        public void 一時停止の間は進行が止まり_押したままのキーは押し直すまで効かない()
        {
            var flow = Begin(1);
            Settle(flow);
            Hold(flow, FlowKey.Right, true);
            Steps(flow, 5);
            Playability.Press(flow, FlowKey.Back);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            var run = flow.Run!;
            var hash = run.Hash();
            var records = flow.Records.Count;
            Steps(flow, 60);
            Assert.That(run.Hash(), Is.EqualTo(hash));
            Assert.That(flow.Records.Count, Is.EqualTo(records));

            Playability.Press(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            Steps(flow, 5);
            Assert.That(LastStep(flow).Input.Horizontal, Is.Zero, "→ は前の画面から押したまま");
            Hold(flow, FlowKey.Right, false);
            Hold(flow, FlowKey.Right, true);
            flow.StepOneTick();
            Assert.That(LastStep(flow).Input.Horizontal, Is.EqualTo(1));
        }

        [Test]
        public void フォーカスを失うと一時停止になり_押している状態を捨てる()
        {
            var flow = Begin(1);
            Hold(flow, FlowKey.Right, true);
            Steps(flow, 3);
            Hold(flow, FlowKey.Jump, true);
            flow.FocusLost();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            flow.StepOneTick();
            Playability.Press(flow, FlowKey.Confirm);
            Steps(flow, 3);
            Assert.That(LastStep(flow).Input, Is.EqualTo(PlayerInput.None));
        }

        [Test]
        public void 倒れたら待って部屋のはじめに戻り_待つ間の入力は使わない()
        {
            var flow = Begin(0);
            Settle(flow);
            Hold(flow, FlowKey.Right, true);
            for (var i = 0; i < 300 && flow.Run!.Status != RunStatus.Fallen; i++) { flow.StepOneTick(); }
            Assert.That(flow.Run!.Status, Is.EqualTo(RunStatus.Fallen), "トゲの床へ歩くと倒れる");
            Assert.That(flow.TakeEvents(), Has.Member(FlowEvent.Fell));
            Steps(flow, 5);
            Assert.That(flow.Records[flow.Records.Count - 1].Kind, Is.EqualTo(RecordKind.Waiting));
            for (var i = 0; i < 100 && flow.Run.Status == RunStatus.Fallen; i++) { flow.StepOneTick(); }
            Assert.That(flow.Run.Status, Is.EqualTo(RunStatus.Playing));
            Assert.That(flow.Run.Falls, Is.EqualTo(1));
            Assert.That(flow.TakeEvents(), Has.Member(FlowEvent.Respawned));
        }

        [Test]
        public void Rでやり直すと同じTickを何も押さずに進める()
        {
            var flow = Begin(1);
            Settle(flow);
            Tap(flow, FlowKey.Up);
            Steps(flow, 10);
            Tap(flow, FlowKey.Restart);
            flow.StepOneTick();
            var last = flow.Records.Skip(flow.Records.Count - 2).ToArray();
            Assert.That(last[0].Kind, Is.EqualTo(RecordKind.Restart));
            Assert.That(last[1].Kind, Is.EqualTo(RecordKind.Step));
            Assert.That(last[1].Tick, Is.EqualTo(last[0].Tick));
            Assert.That(flow.Run!.Restarts, Is.EqualTo(1));
            Assert.That(flow.Run.Player.Gravity, Is.EqualTo(Book.Rooms[1].StartGravity));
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
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Select), "タイトルの「遊び方」のクリック");
            flow.Click(flow.TimeOf(flow.Tick) + 0.001, flow.ScreenVersion, 2);
            flow.StepOneTick();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            Assert.That(flow.RoomIndex, Is.EqualTo(2));
        }

        [Test]
        public void 結果からもう一度を選ぶと新しい進行で始まる()
        {
            var flow = Begin(1);
            Assert.That(Playability.Solve(flow, Solutions.Routes[1], out _), Is.True);
            var first = flow.Run;
            Steps(flow, flow.Settings.WinDelayTicks + 1);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Playability.Press(flow, FlowKey.Down);
            Playability.Press(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            Assert.That(flow.Run, Is.Not.SameAs(first));
            Assert.That(flow.Run!.Ticks, Is.Zero);
            Assert.That(flow.Records, Is.Empty);
        }

        [Test]
        public void クリアの後は入力を受け付けない()
        {
            var flow = Begin(1);
            Assert.That(Playability.Solve(flow, Solutions.Routes[1], out _), Is.True);
            var hash = flow.Run!.Hash();
            Hold(flow, FlowKey.Right, true);
            Tap(flow, FlowKey.Restart);
            Tap(flow, FlowKey.Back);
            Steps(flow, 5);
            Assert.That(flow.Run.Hash(), Is.EqualTo(hash));
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play), "結果への待ちの間は一時停止にしない");
        }

        [Test]
        public void 結果の待ちが0なら同じTickに結果へ移る()
        {
            var flow = Begin(1, new FlowSettings { WinDelayTicks = 0 });
            Assert.That(Playability.Solve(flow, Solutions.Routes[1], out _), Is.True);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
        }

        [Test]
        public void フレームのTickは上限まで()
        {
            var flow = Begin(1);
            var tick = flow.Tick;
            flow.Advance(flow.TimeOf(tick + 100));
            Assert.That(flow.Tick, Is.EqualTo(tick + GravityFlow.FrameTickLimit));
            flow.Advance(flow.TimeOf(flow.Tick + 1));
            Assert.That(flow.Tick, Is.EqualTo(tick + GravityFlow.FrameTickLimit + 1), "飛ばした区間は時計から捨てる");
        }

        [Test]
        public void 設定の範囲外を拒否する()
        {
            Assert.That(new FlowSettings { RepeatDelayTicks = 0 }.Validate(), Is.Not.Null);
            Assert.That(new FlowSettings { WinDelayTicks = -1 }.Validate(), Is.Not.Null);
            Assert.That(new FlowSettings { WinDelayTicks = FlowSettings.MaxTicks + 1 }.Validate(), Is.Not.Null);
            Assert.That(new FlowSettings().Validate(), Is.Null);
            Assert.Throws<ArgumentException>(() => new GravityFlow(Book, new GravityConfig(), new FlowSettings { RepeatIntervalTicks = 0 }));
        }

        [Test]
        public void ビルド前の検証は解答の数の食い違いと解けない解答を拒否する()
        {
            var two = SolutionBook.Parse("1 N1\n2 N1\n3 N1\n4 N1\n5 N1", Book.Count).Require();
            var problems = Playability.Check(Book, two, new GravityConfig(), new FlowSettings());
            Assert.That(problems, Is.Not.Empty);
            Assert.That(problems[0], Does.StartWith("部屋 1"));
        }

        [Test]
        public void 結果の文()
        {
            var flow = Begin(1);
            Assert.That(Playability.Solve(flow, Solutions.Routes[1], out _), Is.True);
            var lines = Texts.ResultLines(flow.Run!, flow.BestTicks(1));
            Assert.That(lines[0], Is.EqualTo("かかった時間　" + Texts.Seconds(flow.Run!.Ticks)));
            Assert.That(lines[1], Is.EqualTo("重力の切り替え　2 回"));
            Assert.That(lines[2], Is.EqualTo("倒れた回数　0 回"));
            Assert.That(Texts.Heading(Book.Rooms[0]), Is.EqualTo("1. 天井を歩く"));
        }
    }
}
