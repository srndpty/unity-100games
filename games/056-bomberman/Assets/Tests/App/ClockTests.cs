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

        /// <summary>人間（0）と、離れた小部屋の CPU（1）。よーいなしで、時刻 0 に始める。</summary>
        private static BombFlow Begin(int maxTicksPerFrame = 8)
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
            flow.Press(InputButton.Confirm, time: 0);
            flow.Advance(0);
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
    }
}
