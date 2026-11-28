using Game.App;
using Game.Core;
using NUnit.Framework;
using TileMotion;

namespace Game.App.Tests
{
    /// <summary>画面の流れ・入力の当てはめ・観戦・結果・再戦。</summary>
    public sealed class FlowTests
    {
        private static BombFlow NewFlow(System.Func<int, Match>? factory = null, FlowSettings? settings = null)
        {
            return new BombFlow(new MatchConfig(), new CpuConfig(), 1234, settings ?? new FlowSettings { ReadyTicks = 10, FinishTicks = 20 })
            {
                MatchFactory = factory,
            };
        }

        /// <summary>人間（0）と、離れた小部屋の CPU（1）だけの場面。</summary>
        private static Match Room(int seed)
        {
            _ = seed;
            return Match.FromMap(new MatchConfig(),
                "#########",
                "#1#######",
                "#########",
                "#.......#",
                "#.#.#.#.#",
                "#0......#",
                "#########");
        }

        private static BombFlow Started(System.Func<int, Match>? factory = null)
        {
            var flow = NewFlow(factory ?? Room);
            flow.Press(InputButton.Confirm);
            flow.StepTicks(10);
            Assert.That(flow.IsRunning, Is.True);
            return flow;
        }

        [Test]
        public void タイトルから始めるとよーいの間は操作を受け付けない()
        {
            var flow = NewFlow(Room);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            flow.Press(InputButton.Confirm);
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(flow.ReadyTicks, Is.EqualTo(10));
            flow.Press(InputButton.Bomb);
            flow.Press(InputButton.Right);
            flow.StepTicks(5);
            Assert.That(flow.BombPending, Is.False, "よーいの間の爆弾は捨てる");
            Assert.That(flow.Match!.Tick, Is.Zero, "よーいの間は試合が進まない");
            flow.StepTicks(5);
            Assert.That(flow.IsRunning, Is.True);
            flow.StepTicks(1);
            Assert.That(flow.Match.Fighters[0].Body.X, Is.EqualTo(Units.Tile + 15), "押したままの移動は効く");
            Assert.That(flow.Match.Bombs.Count, Is.Zero);
        }

        [Test]
        public void 同じフレームで画面が変わったら残りの入力を捨てる()
        {
            var flow = NewFlow(Room, new FlowSettings { ReadyTicks = 0 });
            flow.Press(InputButton.Confirm);
            flow.Press(InputButton.Bomb);
            flow.StepTicks(1);
            Assert.That(flow.Match!.Bombs.Count, Is.Zero, "タイトルの決定と同じフレームの押下は試合に効かない");
        }

        [Test]
        public void 最後に押した移動キーの向きに進み離すと止まる()
        {
            var flow = Started();
            flow.Press(InputButton.Right);
            flow.StepTicks(2);
            flow.Press(InputButton.Up);
            flow.FlushIntents();
            Assert.That(flow.HeldDir, Is.EqualTo(Dir.Up));
            flow.Release(InputButton.Up);
            flow.FlushIntents();
            Assert.That(flow.HeldDir, Is.EqualTo(Dir.Right), "右はまだ押している");
            flow.Release(InputButton.Right);
            flow.StepTicks(1);
            var x = flow.Match!.Fighters[0].Body.X;
            flow.StepTicks(5);
            Assert.That(flow.Match.Fighters[0].Body.X, Is.EqualTo(x));
        }

        [Test]
        public void 同じ向きの2つのキーは片方を離してももう片方で進む()
        {
            var flow = Started();
            flow.Press(InputButton.Right, key: 0);
            flow.Press(InputButton.Right, key: 1);
            flow.Release(InputButton.Right, key: 0);
            flow.StepTicks(1);
            Assert.That(flow.HeldDir, Is.EqualTo(Dir.Right));
            Assert.That(flow.Match!.Fighters[0].Body.X, Is.EqualTo(Units.Tile + 15));
        }

        [Test]
        public void 爆弾の押下は次のTickに1回だけ置く()
        {
            var flow = Started();
            flow.Press(InputButton.Bomb);
            flow.Press(InputButton.Bomb);
            flow.StepTicks(1);
            Assert.That(flow.Match!.Bombs.Count, Is.EqualTo(1));
            Assert.That(flow.BombPending, Is.False);
            Assert.That(flow.Cues.Place, Is.EqualTo(1));
            flow.StepTicks(1);
            Assert.That(flow.Cues.Reject, Is.Zero, "押していない Tick は置こうとしない");
            flow.Press(InputButton.Bomb);
            flow.StepTicks(1);
            Assert.That(flow.Cues.Reject, Is.EqualTo(1), "置ける数を超えた");
        }

        [Test]
        public void 一時停止の間は時計が止まり押しているキーを忘れる()
        {
            var flow = Started();
            flow.Press(InputButton.Right);
            flow.Press(InputButton.Cancel);
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            var tick = flow.Match!.Tick;
            flow.UpdateFrame(1.0);
            flow.StepTicks(30);
            Assert.That(flow.Match.Tick, Is.EqualTo(tick));
            flow.Press(InputButton.Cancel);
            flow.StepTicks(3);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(flow.HeldDir, Is.EqualTo(Dir.None), "押し直すまで動かない");
            Assert.That(flow.Match.Fighters[0].Body.X, Is.EqualTo(Units.Tile));
            Assert.That(flow.Match.Tick, Is.EqualTo(tick + 3));
        }

        [Test]
        public void 一時停止からタイトルへ戻る()
        {
            var flow = Started();
            flow.Press(InputButton.Cancel);
            flow.FlushIntents();
            flow.Press(InputButton.Down);
            flow.Press(InputButton.Confirm);
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(flow.Match, Is.Null);
        }

        [Test]
        public void フォーカスを失うと一時停止し後から届いた入力は当てはめない()
        {
            var flow = Started();
            flow.Press(InputButton.Right);
            flow.OnFocusChanged(false);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            flow.Press(InputButton.Cancel);
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused), "喪失中は当てはめない");
            flow.OnFocusChanged(true);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused), "戻っても手で再開する");
            flow.Press(InputButton.Confirm);
            flow.StepTicks(1);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(flow.Match!.Fighters[0].Body.X, Is.EqualTo(Units.Tile), "喪失の前に押したキーも忘れる");
        }

        [Test]
        public void 人間が倒れたら観戦し決定で早送りする()
        {
            var flow = NewFlow(_ => DoomedWithRivals());
            flow.Press(InputButton.Confirm);
            flow.StepTicks(10);
            flow.StepTicks(1);
            Assert.That(flow.Match!.Fighters[0].Alive, Is.False);
            Assert.That(flow.IsSpectating, Is.True);
            Assert.That(flow.Cues.Down, Is.EqualTo(1));
            flow.Press(InputButton.Bomb);
            flow.FlushIntents();
            Assert.That(flow.BombPending, Is.False, "倒れた後の爆弾は捨てる");
            var tick = flow.Match.Tick;
            flow.Press(InputButton.Confirm);
            flow.StepTicks(1);
            Assert.That(flow.FastForward, Is.True);
            Assert.That(flow.Match.Tick, Is.EqualTo(tick + 4));
        }

        /// <summary>人間は自分のマスの爆弾ですぐ倒れ、CPU 1・2 は残る。</summary>
        private static Match DoomedWithRivals()
        {
            var m = Match.FromMap(new MatchConfig(),
                "#########",
                "#1#####2#",
                "#########",
                "#.......#",
                "#.#.#.#.#",
                "#0......#",
                "#########");
            m.AddBomb(1, 1, 1, 1, 1);
            return m;
        }

        [Test]
        public void 決着から待って結果の画面へ移り再戦は新しいシード()
        {
            static Match Win(int seed)
            {
                _ = seed;
                var m = Match.FromMap(new MatchConfig(),
                    "#########",
                    "#1#######",
                    "#########",
                    "#0......#",
                    "#########");
                m.AddBomb(1, 1, 3, 1, 1);
                return m;
            }

            var flow = NewFlow(Win);
            flow.Press(InputButton.Confirm);
            flow.StepTicks(11);
            Assert.That(flow.Match!.IsOver, Is.True);
            Assert.That(flow.Match.Winner, Is.EqualTo(0));
            Assert.That(flow.Cues.End, Is.EqualTo(1));
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing), "決着の後もしばらく盤を見せる");
            flow.StepTicks(20);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(flow.Outcome, Is.EqualTo(Outcome.Win));
            var seed = flow.MatchSeed;
            var serial = flow.MatchSerial;
            flow.Press(InputButton.Confirm);
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(flow.MatchSeed, Is.Not.EqualTo(seed));
            Assert.That(flow.MatchSerial, Is.EqualTo(serial + 1));
        }

        [Test]
        public void 結果は勝ち負け引き分けを人間から見て決める()
        {
            static Match Both(int seed)
            {
                _ = seed;
                var m = Match.FromMap(new MatchConfig(), "#######", "#0.1..#", "#######");
                m.AddBomb(1, 2, 1, 1, 1);
                return m;
            }

            var draw = NewFlow(Both);
            draw.Press(InputButton.Confirm);
            draw.StepTicks(40);
            Assert.That(draw.Outcome, Is.EqualTo(Outcome.Draw), "同時に倒れた");

            static Match Lose(int seed)
            {
                _ = seed;
                var m = Match.FromMap(new MatchConfig(), "#######", "#0...1#", "#######");
                m.AddBomb(1, 1, 1, 1, 1);
                return m;
            }

            var lose = NewFlow(Lose);
            lose.Press(InputButton.Confirm);
            lose.StepTicks(40);
            Assert.That(lose.Outcome, Is.EqualTo(Outcome.Loss));
            lose.Press(InputButton.Down);
            lose.Press(InputButton.Confirm);
            lose.FlushIntents();
            Assert.That(lose.Screen, Is.EqualTo(FlowScreen.Title));
        }

        [Test]
        public void タイトルで強さを選び遊び方と終了を開く()
        {
            var flow = NewFlow();
            flow.Press(InputButton.Down);
            flow.Press(InputButton.Right);
            flow.FlushIntents();
            Assert.That(flow.Level, Is.EqualTo(CpuLevel.Strong));
            flow.Press(InputButton.Right);
            flow.FlushIntents();
            Assert.That(flow.Level, Is.EqualTo(CpuLevel.Strong), "端で止まる");
            flow.Press(InputButton.Confirm);
            flow.FlushIntents();
            Assert.That(flow.Level, Is.EqualTo(CpuLevel.Weak), "決定は一巡する");
            flow.Press(InputButton.Down);
            flow.Press(InputButton.Confirm);
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.HowTo));
            flow.Press(InputButton.Cancel);
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            flow.Press(InputButton.Up);
            flow.Press(InputButton.Confirm);
            flow.FlushIntents();
            Assert.That(flow.QuitRequested, Is.True);
        }

        [Test]
        public void 試合のCPUは選んだ強さで人間の席には付かない()
        {
            var flow = NewFlow();
            flow.Press(InputButton.Confirm);
            flow.FlushIntents();
            Assert.That(flow.BrainOf(0), Is.Null);
            for (var s = 1; s < Match.Seats; s++) { Assert.That(flow.BrainOf(s), Is.Not.Null); }
            Assert.That(flow.MatchLevel, Is.EqualTo(CpuLevel.Normal));
        }

        [Test]
        public void 実時間はTickに変え1フレームの上限で切る()
        {
            var flow = Started();
            var tick = flow.Match!.Tick;
            flow.UpdateFrame(0.05);
            Assert.That(flow.Match.Tick, Is.EqualTo(tick + 3));
            flow.UpdateFrame(10);
            Assert.That(flow.Match.Tick, Is.EqualTo(tick + 3 + 8), "処理落ちのフレームは 8 Tick まで");
            flow.UpdateFrame(double.NaN);
            Assert.That(flow.Match.Tick, Is.EqualTo(tick + 11));
        }

        [Test]
        public void 設定の誤りを拒否する()
        {
            Assert.Throws<System.ArgumentException>(() => new BombFlow(new MatchConfig { Speed = 0 }, new CpuConfig(), 1));
            Assert.Throws<System.ArgumentException>(() => new BombFlow(new MatchConfig(), new CpuConfig(), 1, new FlowSettings { FastForward = 0 }));
            Assert.Throws<System.ArgumentNullException>(() => new BombFlow(null!, new CpuConfig(), 1));
        }

        [Test]
        public void 操縦役は実際の入力の経路で1試合を最後まで遊ぶ()
        {
            var flow = NewFlow(settings: new FlowSettings { ReadyTicks = 30, FinishTicks = 30 });
            var pilot = new Pilot(new CpuConfig().Strong);
            var placed = 0;
            flow.Press(InputButton.Confirm);
            for (var t = 0; t < 12000 && flow.Screen != FlowScreen.Result; t++)
            {
                pilot.Drive(flow, flow.Enqueue);
                var before = flow.Cues.Place;
                flow.StepTicks(1);
                if (flow.Match != null && flow.Cues.Place > before)
                {
                    foreach (var e in flow.Match.Events)
                    {
                        if (e.Kind == MatchEventKind.BombPlaced && e.Seat == 0) { placed++; }
                    }
                }
            }

            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(placed, Is.GreaterThan(0), "人間の席が爆弾を置いた");
            Assert.That(flow.Outcome, Is.Not.Null);
        }
    }
}
