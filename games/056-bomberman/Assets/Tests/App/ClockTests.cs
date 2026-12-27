using System;
using System.Collections.Generic;
using Game.App;
using Game.Core;
using IntGeometry;
using NUnit.Framework;
using TileMotion;

namespace Game.App.Tests
{
    /// <summary>
    /// 入力の時刻と Tick の対応（<see cref="BombFlow.Advance"/>）：入力は起きた時刻を含む区間の Tick から効き、
    /// フレームの長さ・届き方に依らず同じ入力の列なら同じ結果になる。
    /// </summary>
    public sealed class ClockTests
    {
        private const double Tick = 1.0 / FlowSettings.TickRate;

        /// <summary>人間（0）と、離れた小部屋の CPU（1）。よーいなしで、指定時刻に始める。</summary>
        private static BombFlow Begin(int maxTicksPerFrame = 8, double origin = 0)
        {
            var flow = new BombFlow(new MatchConfig(), new CpuConfig(), 7, new FlowSettings { ReadyTicks = 0, FinishTicks = 10, MaxTicksPerFrame = maxTicksPerFrame })
            {
                MatchFactory = _ => Match.FromMap(new MatchConfig(),
                    "#########",
                    "#1#######",
                    "#########",
                    "#.......#",
                    "#.#.#.#.#",
                    "#0......#",
                    "#########"),
            };
            flow.Press(InputButton.Confirm, time: origin);
            flow.Advance(origin);
            Assert.That(flow.IsRunning, Is.True);
            Assert.That(flow.Match!.Tick, Is.Zero);
            return flow;
        }

        [Test]
        public void 実時間をTickに変え1フレームの上限を超えた区間は飛ばす()
        {
            var flow = Begin();
            flow.Advance(0.05);
            Assert.That(flow.Match!.Tick, Is.EqualTo(3), "0.05 秒は 3 Tick");
            flow.Advance(10);
            Assert.That(flow.Match.Tick, Is.EqualTo(11), "処理落ちのフレームは 8 Tick まで");
            flow.Advance(10 + Tick);
            Assert.That(flow.Match.Tick, Is.EqualTo(12), "飛ばした時間は取り戻さない");
            flow.Advance(double.NaN);
            Assert.That(flow.Match.Tick, Is.EqualTo(12));
        }

        [Test]
        public void 長いフレームの途中で押して離した移動も消えない()
        {
            // 100 ms のフレームの中で、右を 0.02 秒に押して 0.04 秒に離す。押していたのは Tick 2（[1/60, 2/60)）の始めから Tick 3 の途中まで
            var flow = Begin();
            flow.Press(InputButton.Right, time: 0.02);
            flow.Release(InputButton.Right, time: 0.04);
            flow.Advance(0.1);
            Assert.That(flow.Match!.Tick, Is.EqualTo(6));
            Assert.That(flow.Match.Fighters[0].Body.X, Is.EqualTo(Units.Tile + 15), "Tick 2 だけ歩いた");

            var script = new List<(double, InputButton, bool)> { (0.02, InputButton.Right, true), (0.04, InputButton.Right, false) };
            Assert.That(Play(Frames(240, 0.1), script), Is.EqualTo(flow.Match.Hash()), "短いフレームに分けても同じ");
        }

        [Test]
        public void フレームの終わり近くの押下は前のTickに効かない()
        {
            // 0.09 秒の押下は Tick 6（[5/60, 6/60)）に効く。Tick 1〜5 は止まっている
            var flow = Begin();
            flow.Press(InputButton.Right, time: 0.09);
            flow.Advance(0.1);
            Assert.That(flow.Match!.Tick, Is.EqualTo(6));
            Assert.That(flow.Match.Fighters[0].Body.X, Is.EqualTo(Units.Tile + 15), "Tick 6 だけ歩いた");
        }

        [Test]
        public void 爆弾は押した時刻を含むTickに置く()
        {
            // 0.105 秒は Tick 7（[6/60, 7/60)）。0.2 秒（Tick 12）には導火線が 150 − 6 = 144
            var flow = Begin();
            flow.Advance(0.1);
            flow.Press(InputButton.Bomb, time: 0.105);
            flow.Advance(0.2); // 1 フレーム 6 Tick（上限 8 の中）
            var bomb = flow.Match!.BombAt(flow.Match.Arena.Index(1, 1));
            Assert.That(bomb, Is.Not.Null);
            Assert.That(bomb!.Fuse, Is.EqualTo(144));
        }

        [Test]
        public void 一時停止の間は時計が進まず再開した時刻から数え直す()
        {
            var flow = Begin();
            flow.Press(InputButton.Cancel, time: 0.05);
            flow.Advance(5);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Assert.That(flow.Match!.Tick, Is.EqualTo(3), "一時停止の前の 3 Tick だけ");
            flow.Press(InputButton.Cancel, time: 6);
            flow.Advance(6 + (2.5 * Tick));
            Assert.That(flow.Match.Tick, Is.EqualTo(5), "再開した時刻から 2 Tick");
        }

        /// <summary>一定の間隔のフレームの終わりの時刻（最後は <paramref name="end"/> ちょうど）。</summary>
        private static List<double> Frames(double fps, double end)
        {
            var list = new List<double>();
            for (var i = 1; i / fps < end; i++) { list.Add(i / fps); }
            list.Add(end);
            return list;
        }

        /// <summary>決まった入力の列を、決まったフレームの区切りで届けて最後のハッシュを返す。</summary>
        private static uint Play(List<double> frameEnds, List<(double Time, InputButton Button, bool Pressed)> script)
        {
            var flow = Begin();
            var next = 0;
            foreach (var end in frameEnds)
            {
                while (next < script.Count && script[next].Time <= end)
                {
                    var (time, button, pressed) = script[next++];
                    flow.Enqueue(pressed ? Intent.Press(button, time: time) : Intent.Release(button, time: time));
                }

                flow.Advance(end);
            }

            return flow.Match!.Hash();
        }

        [Test]
        public void 同じ入力の列ならフレームの長さに依らず同じ結果()
        {
            var script = new List<(double, InputButton, bool)>
            {
                (0.031, InputButton.Right, true),
                (0.212, InputButton.Bomb, true),
                (0.230, InputButton.Bomb, false),
                (0.417, InputButton.Right, false),
                (0.418, InputButton.Up, true),
                (0.644, InputButton.Right, true),
                (0.701, InputButton.Up, false),
                (1.003, InputButton.Right, false),
            };

            var reference = Play(Frames(60, 1.5), script);
            foreach (var fps in new[] { 24.0, 30, 144, 240 })
            {
                Assert.That(Play(Frames(fps, 1.5), script), Is.EqualTo(reference), $"{fps} fps");
            }

            // 不規則な間隔（ただし 1 フレームは上限の 8 Tick を超えない）
            var random = new SeededRandom(5);
            var irregular = new List<double>();
            for (var t = 0.0; t < 1.5;)
            {
                t = Math.Min(1.5, t + ((1 + random.Next(120)) / 1000.0));
                irregular.Add(t);
            }

            Assert.That(Play(irregular, script), Is.EqualTo(reference), "不規則な間隔");
        }

        // 最初の Tick で勝利し、標準の決着待ち 150 Tick の最後だけを残す。
        private const double ResultAt = 151.0 / FlowSettings.TickRate;

        private static BombFlow BeforeResult(int fps = 60)
        {
            var flow = new BombFlow(new MatchConfig(), new CpuConfig(), 7, new FlowSettings { ReadyTicks = 0 })
            {
                MatchFactory = _ =>
                {
                    var match = Match.FromMap(new MatchConfig(), "#########", "#1#######", "#########", "#0......#", "#########");
                    match.AddBomb(1, 1, 3, 1, 1);
                    return match;
                },
            };
            flow.Press(InputButton.Confirm, time: 0);
            flow.Advance(0);
            foreach (var end in Frames(fps, 2.5)) { flow.Advance(end); }
            Assert.That(flow.Match!.IsOver, Is.True);
            Assert.That(flow.FinishTicks, Is.EqualTo(1));
            return flow;
        }

        [Test]
        public void 決着待ち中に受けたSpaceは再戦しない([Range(0, 39)] int halfMilliseconds)
        {
            var flow = BeforeResult();
            var time = ResultAt + (halfMilliseconds * .0005);
            flow.Press(InputButton.Bomb, time: time);
            flow.Advance(time);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(flow.MatchSerial, Is.EqualTo(1));
            flow.Release(InputButton.Bomb, time: time);
            flow.Press(InputButton.Bomb, time: time);
            flow.Advance(time);
            Assert.That(flow.MatchSerial, Is.EqualTo(2));
        }

        [TestCase(-1, false)]
        [TestCase(0, true)]
        [TestCase(1, true)]
        public void 結果で受けた決定の発生時刻を照合する(int offset, bool accepted)
        {
            var flow = BeforeResult();
            flow.Advance(ResultAt + .01);
            flow.Press(InputButton.Confirm, time: ResultAt + (offset * .000001));
            flow.Advance(ResultAt + .02);
            Assert.That(flow.MatchSerial, Is.EqualTo(accepted ? 2 : 1));
        }

        [TestCase(30)]
        [TestCase(60)]
        [TestCase(120)]
        [TestCase(1)]
        public void 同じ画面で受けた列をまとめても分けても結果に残る(int fps)
        {
            var flow = BeforeResult(fps == 1 ? 60 : fps);
            var time = ResultAt - .001;
            flow.Press(InputButton.Right, time: time);
            flow.Press(InputButton.Down, time: time);
            if (fps > 1) { flow.Advance(time); }
            flow.Release(InputButton.Down, time: ResultAt);
            flow.Press(InputButton.Down, time: ResultAt);
            flow.Press(InputButton.Confirm, time: ResultAt);
            flow.Advance(ResultAt + (1.0 / fps));
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(flow.MenuCursor, Is.EqualTo(BombFlow.ResultAgain));
            Assert.That(flow.HeldDir, Is.EqualTo(Dir.None));
            flow.Press(InputButton.Down);
            flow.Press(InputButton.Confirm);
            flow.Advance(ResultAt + 2);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
        }

        [Test]
        public void 再開前に発生した操作は同じPlayingに戻っても効かない()
        {
            var flow = Begin();
            flow.Press(InputButton.Cancel, time: .02);
            flow.Advance(.02);
            flow.Press(InputButton.Cancel, time: .04);
            flow.Advance(.04);
            flow.Press(InputButton.Right, time: .01);
            flow.Press(InputButton.Bomb, time: .01);
            flow.Press(InputButton.Cancel, time: .01);
            flow.Advance(.04);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(flow.HeldDir, Is.EqualTo(Dir.None));
            Assert.That(flow.BombPending, Is.False);
            flow.Press(InputButton.Right, time: .04);
            flow.Press(InputButton.Left, time: .04);
            flow.Release(InputButton.Left, time: .04);
            flow.Advance(.04);
            Assert.That(flow.HeldDir, Is.EqualTo(Dir.Right));
        }

        [Test]
        public void 非フォーカス中の予約は復帰後も捨てる()
        {
            var flow = Begin();
            flow.OnFocusChanged(false);
            flow.Press(InputButton.Cancel);
            flow.OnFocusChanged(true);
            flow.Advance(1);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
        }

        [Test]
        public void 旧画面から遅着した押下と解放を区別する()
        {
            var flow = Begin();
            var previous = flow.ScreenVersion;
            flow.Press(InputButton.Cancel);
            flow.Advance(.01);
            flow.Press(InputButton.Confirm, time: .02);
            flow.Advance(.02);
            flow.Press(InputButton.Left, time: .02);
            flow.Press(InputButton.Up, time: .02);
            flow.EnqueueReceived(Intent.Release(InputButton.Up, time: .02), previous);
            flow.EnqueueReceived(Intent.Press(InputButton.Right, time: .02), previous);
            flow.Advance(.02);
            Assert.That(flow.HeldDir, Is.EqualTo(Dir.Left));
            flow.Release(InputButton.Left);
            flow.FlushIntents();
            Assert.That(flow.HeldDir, Is.EqualTo(Dir.None));
        }

        [Test]
        public void 復帰より前の入力と復帰後の新しい入力を区別する()
        {
            var flow = Begin();
            flow.OnFocusChanged(false, .01);
            flow.OnFocusChanged(true, .05);
            flow.Press(InputButton.Confirm, time: .04);
            flow.Advance(.06);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            flow.Press(InputButton.Confirm, time: .061);
            flow.OnFocusChanged(true, .062);
            flow.Advance(.063);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
        }

        [TestCase(.05)]
        [TestCase(300.05)]
        public void 復帰直後の時刻なし決定は非フォーカス期間を進めず再開する(double restored)
        {
            var flow = Begin();
            flow.OnFocusChanged(false, .01);
            flow.OnFocusChanged(true, restored);
            flow.Press(InputButton.Confirm);
            flow.Advance(restored + .01);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(flow.Match!.Tick, Is.Zero);
            flow.Advance(restored + .02);
            Assert.That(flow.Match.Tick, Is.EqualTo(1));
        }

        [Test]
        public void 再開後の長いフレームでは飛ばした区間を含むTick末で決着する()
        {
            var flow = BeforeResult();
            flow.Press(InputButton.Cancel, time: 2.5);
            flow.Advance(2.5);
            flow.Press(InputButton.Confirm, time: 10);
            flow.Advance(10);
            // 60 Tick 分のうち最後の 8 Tick だけを処理。最初の 53 Tick 目で結果へ。
            flow.Advance(11);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            var boundary = 10 + (53.0 / 60);
            flow.Press(InputButton.Bomb, time: boundary - .000001);
            flow.Advance(11);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            flow.Press(InputButton.Bomb, time: boundary);
            flow.Advance(11);
            Assert.That(flow.MatchSerial, Is.EqualTo(2));
        }

        [Test]
        public void 復帰後からの時間だけ進める(
            [Values(0, 300)] double origin, [Values(false, true)] bool flush, [Values(false, true)] bool delayedCancel)
        {
            var flow = Begin(origin: origin);
            flow.OnFocusChanged(false, origin + .01);
            var paused = flow.ScreenVersion;
            flow.OnFocusChanged(true, origin + .05);
            Assert.That(flow.ScreenVersion, Is.EqualTo(paused));
            flow.Press(InputButton.Confirm);
            if (flush) { flow.FlushIntents(); }
            if (delayedCancel) { flow.Press(InputButton.Cancel, time: origin + .04); }
            flow.Advance(origin + .06);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(flow.Match!.Tick, Is.Zero);
            flow.Advance(origin + .07);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(flow.Match.Tick, Is.EqualTo(1));
        }

        [Test]
        public void 手動再開は版だけを照合して進んだ時計を戻さない()
        {
            var flow = Begin();
            flow.OnFocusChanged(false, .01);
            flow.OnFocusChanged(true, .05);
            flow.Advance(1);
            flow.Press(InputButton.Confirm, time: .02);
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            flow.StepTicks(1);
            flow.Advance(1.01);
            Assert.That(flow.Match!.Tick, Is.EqualTo(1));
            flow.Advance(1.02);
            Assert.That(flow.Match.Tick, Is.EqualTo(2));
            flow.Press(InputButton.Cancel, time: 1.02);
            flow.Advance(1.02);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            flow.OnFocusChanged(false, 1.03);
            flow.OnFocusChanged(false, 5);
            flow.OnFocusChanged(true, 2);
            flow.OnFocusChanged(true, 5);
            flow.Press(InputButton.Confirm);
            flow.FlushIntents();
            flow.Advance(2.02);
            Assert.That(flow.Match.Tick, Is.EqualTo(3));
        }

        [Test]
        public void 非有限時刻は省略として直近の時計で再開する(
            [Values(double.NaN, double.NegativeInfinity, double.PositiveInfinity)] double time)
        {
            var flow = Begin();
            flow.OnFocusChanged(false, .01);
            flow.OnFocusChanged(true, .05);
            flow.Press(InputButton.Confirm, time: time);
            flow.Advance(.07);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(flow.Match!.Tick, Is.EqualTo(1));
        }

        [Test]
        public void 時計初期化前の手動開始と表示版()
        {
            var flow = new BombFlow(new MatchConfig(), new CpuConfig(), 1, new FlowSettings { ReadyTicks = 0 });
            flow.Press(InputButton.Down);
            flow.Press(InputButton.Up);
            flow.Press(InputButton.Confirm);
            flow.FlushIntents();
            Assert.That(flow.Version, Is.GreaterThan(flow.ScreenVersion));
            Assert.That(flow.ScreenVersion, Is.EqualTo(1));
            flow.OnFocusChanged(false, 300);
            flow.OnFocusChanged(true, 301);
            flow.Press(InputButton.Confirm);
            flow.FlushIntents();
            flow.Advance(301.01);
            Assert.That(flow.Match!.Tick, Is.Zero);
            flow.Advance(301.02);
            Assert.That(flow.Match.Tick, Is.EqualTo(1));
        }

        [Test]
        public void 未来の再開時刻はフレーム末までに制限する()
        {
            var flow = Begin();
            flow.OnFocusChanged(false, .01);
            flow.OnFocusChanged(true, .05);
            flow.Press(InputButton.Confirm, time: 300);
            flow.Advance(.06);
            Assert.That(flow.Match!.Tick, Is.Zero);
            flow.Advance(.08);
            Assert.That(flow.Match.Tick, Is.EqualTo(1));
        }
    }
}
