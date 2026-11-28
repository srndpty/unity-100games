using System;
using System.Collections.Generic;
using Game.App;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>画面の流れ・人間の操作（歩く・狙う・溜めて撃つ）・CPU のターン中の拒否・時計・一時停止・結果と再戦。</summary>
    public sealed class FlowTests
    {
        /// <summary>平らな地面に、人間（0・2）と CPU（1・3）。人間から始める。</summary>
        private static Battle Field(int seed)
        {
            var rules = BattleRules.From(new BattleConfig());
            var sketch = new TerrainSketch().Fill(0, 0, Terrain.Width - 1, 100);
            var worms = new List<(int, int, int)>();
            foreach (var (team, x) in new[] { (0, 200), (1, 760), (0, 300), (1, 660) }) { worms.Add((team, x, World.PlaceAbove(rules, sketch, x))); }
            return Battle.FromWorld(World.FromSketch(rules, sketch, worms), seed);
        }

        private static BattleFlow Started(FlowSettings? settings = null, CpuSettings? cpu = null)
        {
            var flow = new BattleFlow(new BattleConfig(), cpu ?? new CpuSettings(), 99, settings) { BattleFactory = Field };
            flow.Press(InputButton.Confirm);
            flow.StepTicks(1);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(flow.IsHumanTurn, Is.True);
            return flow;
        }

        [Test]
        public void 押している間だけ歩き狙いは2Tickに1度動く()
        {
            var flow = Started();
            var me = flow.Battle!.World.Worms[0];
            var x = me.Px;
            flow.Press(InputButton.Right);
            flow.StepTicks(32);
            Assert.That(me.Px, Is.GreaterThan(x));
            flow.Release(InputButton.Right);
            flow.StepTicks(1);
            x = me.Px;
            flow.StepTicks(20);
            Assert.That(me.Px, Is.EqualTo(x), "離したら止まる");

            var aim = flow.Battle.Aim;
            flow.Press(InputButton.Up);
            flow.StepTicks(10);
            Assert.That(flow.Battle.Aim, Is.EqualTo(aim + 5));
            flow.Release(InputButton.Up);
            flow.Press(InputButton.Down);
            flow.StepTicks(4);
            Assert.That(flow.Battle.Aim, Is.EqualTo(aim + 3));
        }

        [Test]
        public void Spaceを押している長さで強さが決まり離すと撃つ()
        {
            var flow = Started();
            flow.Press(InputButton.Fire);
            flow.StepTicks(30);
            Assert.That(flow.ChargePower, Is.EqualTo(50));
            Assert.That(flow.Battle!.Phase, Is.EqualTo(TurnPhase.Aiming));
            flow.Release(InputButton.Fire);
            flow.StepTicks(1);
            Assert.That(flow.Battle.Phase, Is.EqualTo(TurnPhase.Retreat));
            Assert.That(flow.Cues.Fire, Is.EqualTo(1));
            Assert.That(flow.IsCharging, Is.False);
        }

        [Test]
        public void 溜め切ったら自動で撃つ()
        {
            var flow = Started();
            flow.Press(InputButton.Fire);
            flow.StepTicks(new BattleConfig().PowerTicks);
            Assert.That(flow.Battle!.Phase, Is.EqualTo(TurnPhase.Retreat));
            flow.Release(InputButton.Fire);
            flow.StepTicks(1);
            Assert.That(flow.Cues.Reject, Is.Zero, "離したときに 2 発目を撃とうとしない");
        }

        [Test]
        public void ショットガンは押した瞬間に撃ち2発まで()
        {
            var flow = Started();
            flow.Press(InputButton.Weapon, (int)Weapon.Shotgun);
            flow.StepTicks(1);
            Assert.That(flow.Battle!.Weapon, Is.EqualTo(Weapon.Shotgun));
            flow.Press(InputButton.Fire);
            flow.StepTicks(1);
            Assert.That(flow.Battle.ShotsLeft, Is.EqualTo(1));
            flow.Release(InputButton.Fire);
            flow.Press(InputButton.Fire);
            flow.StepTicks(1);
            Assert.That(flow.Battle.Phase, Is.EqualTo(TurnPhase.Retreat));
            flow.Release(InputButton.Fire);
            flow.Press(InputButton.Fire);
            flow.StepTicks(1);
            Assert.That(flow.Cues.Reject, Is.EqualTo(1), "3 発目は Battle が拒否する");
        }

        [Test]
        public void CPUのターン中の人間の命令はBattleが拒否する()
        {
            var flow = Started(cpu: new CpuSettings { ThinkTicks = 600, Candidates = 1 });
            flow.Press(InputButton.Skip);
            for (var i = 0; i < 2000 && flow.Battle!.ActiveTeam == 0; i++) { flow.StepTicks(1); }
            var battle = flow.Battle!;
            Assert.That(battle.ActiveTeam, Is.EqualTo(1));
            var weapon = battle.Weapon;
            var aim = battle.Aim;
            var rejects = flow.Cues.Reject;
            flow.Press(InputButton.Fire);
            flow.Press(InputButton.Weapon, 2);
            flow.Press(InputButton.Confirm);
            flow.Press(InputButton.Skip);
            flow.StepTicks(1);
            Assert.That(flow.Cues.Reject, Is.EqualTo(rejects + 4), "撃つ・武器・跳ぶ・パスの 4 つ");
            Assert.That(battle.Weapon, Is.EqualTo(weapon));
            Assert.That(battle.Aim, Is.EqualTo(aim));
            Assert.That(battle.Phase, Is.EqualTo(TurnPhase.Aiming));
            Assert.That(battle.World.Projectiles, Is.Empty);
            Assert.That(flow.IsCharging, Is.False, "CPU のターンに溜めない");
        }

        [Test]
        public void 一時停止とフォーカス喪失で時計が止まり押していたキーを忘れる()
        {
            var flow = Started();
            flow.Press(InputButton.Right);
            flow.Press(InputButton.Cancel);
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            var tick = flow.Battle!.Tick;
            flow.StepTicks(30);
            Assert.That(flow.Battle.Tick, Is.EqualTo(tick));
            flow.Press(InputButton.Cancel);
            flow.StepTicks(5);
            var x = flow.Battle.World.Worms[0].Px;
            flow.StepTicks(20);
            Assert.That(flow.Battle.World.Worms[0].Px, Is.EqualTo(x), "押し直すまで歩かない");

            flow.Press(InputButton.Fire);
            flow.StepTicks(5);
            flow.OnFocusChanged(false);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Assert.That(flow.IsCharging, Is.False);
            flow.Press(InputButton.Cancel);
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused), "喪失中は当てはめない");
        }

        [Test]
        public void 長いフレームの途中で押して離した移動も消えずフレームの長さに依らない()
        {
            uint Play(double fps)
            {
                var flow = new BattleFlow(new BattleConfig(), new CpuSettings(), 99) { BattleFactory = Field };
                flow.Press(InputButton.Confirm, time: 0);
                flow.Advance(0);
                var script = new List<(double, InputButton, bool)>
                {
                    (0.10, InputButton.Right, true),
                    (0.55, InputButton.Right, false),
                    (0.60, InputButton.Up, true),
                    (0.90, InputButton.Up, false),
                    (1.00, InputButton.Fire, true),
                    (1.40, InputButton.Fire, false),
                };
                var next = 0;
                for (var i = 1; i / fps < 2.0; i++)
                {
                    var end = i / fps;
                    while (next < script.Count && script[next].Item1 <= end)
                    {
                        var (time, button, pressed) = script[next++];
                        flow.Enqueue(pressed ? Intent.Press(button, time: time) : Intent.Release(button, time: time));
                    }

                    flow.Advance(end);
                }

                flow.Advance(2.0);
                return flow.Battle!.Hash();
            }

            var reference = Play(60);
            foreach (var fps in new[] { 20.0, 30, 144 })
            {
                Assert.That(Play(fps), Is.EqualTo(reference), $"{fps} fps");
            }
        }

        [Test]
        public void 操縦役は実際の入力の経路で1試合を最後まで遊び再戦は新しいシード()
        {
            var flow = new BattleFlow(new BattleConfig(), new CpuSettings { Candidates = 30, ThinkTicks = 5 }, 3, new FlowSettings { FinishTicks = 20 });
            var pilot = new Pilot(new CpuSettings { Candidates = 30 });
            flow.Press(InputButton.Confirm);
            var humanShots = 0;
            for (var t = 0; t < 200_000 && flow.Screen != FlowScreen.Result; t++)
            {
                pilot.Drive(flow, flow.Enqueue);
                var before = flow.Cues.Fire;
                var human = flow.IsHumanTurn;
                flow.StepTicks(1);
                if (human && flow.Cues.Fire > before) { humanShots++; }
            }

            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(humanShots, Is.GreaterThan(0), "人間のチームがキーで撃った");
            Assert.That(flow.Outcome, Is.Not.Null);
            var seed = flow.MatchSeed;
            flow.Press(InputButton.Confirm);
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(flow.MatchSeed, Is.Not.EqualTo(seed));
        }

        [Test]
        public void 決着から待って結果へ移り勝ち負けを人間から見て決める()
        {
            Battle Won(int seed)
            {
                var b = Field(seed);
                foreach (var id in new[] { 1, 3 })
                {
                    var w = b.World.Worms[id];
                    b.World.Explode(w.Px, w.Py, Weapon.Dynamite);
                    b.World.Explode(w.Px, w.Py, Weapon.Dynamite);
                }

                return b;
            }

            var flow = new BattleFlow(new BattleConfig(), new CpuSettings(), 1, new FlowSettings { FinishTicks = 10 }) { BattleFactory = Won };
            flow.Press(InputButton.Confirm);
            flow.StepTicks(1);
            flow.Press(InputButton.Skip);
            for (var i = 0; i < 3000 && flow.Screen == FlowScreen.Playing; i++) { flow.StepTicks(1); }
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(flow.Outcome, Is.EqualTo(Outcome.Win));
            Assert.That(flow.Cues.Eliminated, Is.EqualTo(2));
            flow.Press(InputButton.Down);
            flow.Press(InputButton.Confirm);
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(flow.Battle, Is.Null);
        }

        [Test]
        public void タイトルの遊び方と終了()
        {
            var flow = new BattleFlow(new BattleConfig(), new CpuSettings(), 1);
            flow.Press(InputButton.Down);
            flow.Press(InputButton.Confirm);
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.HowTo));
            flow.Press(InputButton.Fire);
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            flow.Press(InputButton.Up);
            flow.Press(InputButton.Confirm);
            flow.FlushIntents();
            Assert.That(flow.QuitRequested, Is.True);
            Assert.Throws<ArgumentException>(() => new BattleFlow(new BattleConfig { TeamSize = 0 }, new CpuSettings(), 1));
            Assert.Throws<ArgumentException>(() => new BattleFlow(new BattleConfig(), new CpuSettings { Candidates = 0 }, 1));
        }

        [Test]
        public void 実時間をTickに変え1フレームの上限を超えた区間は飛ばす()
        {
            var flow = new BattleFlow(new BattleConfig(), new CpuSettings(), 99) { BattleFactory = Field };
            flow.Press(InputButton.Confirm, time: 0);
            flow.Advance(0);
            var tick = flow.Battle!.Tick;
            flow.Advance(0.05);
            Assert.That(flow.Battle.Tick, Is.EqualTo(tick + 3));
            flow.Advance(10);
            Assert.That(flow.Battle.Tick, Is.EqualTo(tick + 11));
        }

        /// <summary>CPU のターンへ進める（人間がパスし、CPU は考える間を長くして撃たない）。</summary>
        private static BattleFlow AtCpuTurn()
        {
            var flow = Started(cpu: new CpuSettings { ThinkTicks = 600, Candidates = 1, ApproachTicks = 30 });
            flow.Press(InputButton.Skip);
            for (var i = 0; i < 2000 && flow.Battle!.ActiveTeam == 0; i++) { flow.StepTicks(1); }
            Assert.That(flow.Battle!.ActiveTeam, Is.EqualTo(1));
            return flow;
        }

        [Test]
        public void CPUのターンに押したキーは次の人間のターンへ持ち越さない()
        {
            var flow = AtCpuTurn();
            flow.Press(InputButton.Right);
            flow.Press(InputButton.Up);
            for (var i = 0; i < 3000 && flow.Battle!.ActiveTeam == 1; i++) { flow.StepTicks(1); }
            var battle = flow.Battle!;
            Assert.That(flow.IsHumanTurn, Is.True);
            var me = battle.World.Worms[battle.ActiveWorm];
            var x = me.X;
            var aim = battle.Aim;
            flow.StepTicks(20);
            Assert.That(me.X, Is.EqualTo(x), "押したままでも歩かない");
            Assert.That(battle.Aim, Is.EqualTo(aim), "狙いも動かない");

            flow.Release(InputButton.Right);
            flow.Press(InputButton.Right);
            flow.StepTicks(20);
            Assert.That(me.X, Is.GreaterThan(x), "押し直すと歩く");
        }

        [Test]
        public void 人間のターンが始まった直後の操作は新しい人物へ届く()
        {
            var flow = AtCpuTurn();
            for (var i = 0; i < 3000 && !flow.IsHumanTurn; i++) { flow.StepTicks(1); }
            var battle = flow.Battle!;
            Assert.That(battle.ActiveWorm, Is.EqualTo(2), "前の人間のターンは 0、今は 2");
            var rejects = flow.Cues.Reject;

            // ターンが始まった Tick の後、次の Tick より前に届いた入力
            flow.Press(InputButton.Weapon, (int)Weapon.Shotgun);
            flow.Press(InputButton.Confirm);
            flow.FlushIntents();
            Assert.That(flow.Cues.Reject, Is.EqualTo(rejects), "前の人物宛てにして拒否しない");
            Assert.That(battle.Weapon, Is.EqualTo(Weapon.Shotgun));
            Assert.That(flow.HumanWorm, Is.EqualTo(2));
        }

        [Test]
        public void 人間のターンの終わりに押していたキーも次の人間のターンへ持ち越さない()
        {
            var flow = Started(cpu: new CpuSettings { ThinkTicks = 600, Candidates = 1, ApproachTicks = 30 });
            flow.Press(InputButton.Left);
            flow.StepTicks(5);
            flow.Press(InputButton.Skip);
            for (var i = 0; i < 4000 && !(flow.IsHumanTurn && flow.Battle!.Turn == 3); i++) { flow.StepTicks(1); }
            var battle = flow.Battle!;
            Assert.That(battle.Turn, Is.EqualTo(3));
            var me = battle.World.Worms[battle.ActiveWorm];
            var x = me.X;
            flow.StepTicks(20);
            Assert.That(me.X, Is.EqualTo(x));
        }

        [TestCase(InputButton.Weapon, false)]
        [TestCase(InputButton.Weapon, true)]
        [TestCase(InputButton.NextWeapon, false)]
        public void 溜めている途中に武器を替えると溜めを取り消し離しても撃たない(InputButton change, bool same)
        {
            var flow = Started();
            var battle = flow.Battle!;
            Assert.That(battle.Weapon, Is.EqualTo(Weapon.Bazooka));
            flow.Press(InputButton.Fire);
            flow.StepTicks(10);
            Assert.That(flow.IsCharging, Is.True);
            var key = change == InputButton.Weapon ? (same ? (int)Weapon.Bazooka : (int)Weapon.Dynamite) : 0;
            flow.Press(change, key);
            flow.Release(change, key);
            flow.StepTicks(1);
            Assert.That(flow.IsCharging, Is.False, "武器を替えたら溜めを取り消す");
            flow.Release(InputButton.Fire);
            flow.StepTicks(2);
            Assert.That(battle.ShotsFired, Is.Zero, "離しても撃たない（溜め始めの武器と違う武器を使わない）");
            Assert.That(battle.World.Projectiles, Is.Empty);
            Assert.That(battle.Phase, Is.EqualTo(TurnPhase.Aiming));

            flow.Press(InputButton.Fire);
            flow.StepTicks(5);
            flow.Release(InputButton.Fire);
            flow.StepTicks(1);
            Assert.That(battle.ShotsFired, Is.EqualTo(1), "押し直すと今の武器で撃つ");
        }

        [Test]
        public void 溜めている途中のパスは撃たずに終わる()
        {
            var flow = Started();
            var battle = flow.Battle!;
            flow.Press(InputButton.Fire);
            flow.StepTicks(10);
            var rejects = flow.Cues.Reject;
            flow.Press(InputButton.Skip);
            flow.StepTicks(1);
            Assert.That(flow.IsCharging, Is.False);
            flow.Release(InputButton.Fire);
            flow.StepTicks(1);
            Assert.That(battle.ShotsFired, Is.Zero);
            Assert.That(flow.Cues.Reject, Is.EqualTo(rejects), "離しても拒否の音を鳴らさない");
        }

        [Test]
        public void 時刻まで進める途中で結果へ移ったら前の画面の入力は捨てる()
        {
            Battle Won(int seed)
            {
                var b = Field(seed);
                foreach (var id in new[] { 1, 3 })
                {
                    var w = b.World.Worms[id];
                    b.World.Explode(w.Px, w.Py, Weapon.Dynamite);
                    b.World.Explode(w.Px, w.Py, Weapon.Dynamite);
                }

                return b;
            }

            var flow = new BattleFlow(new BattleConfig(), new CpuSettings(), 1, new FlowSettings { FinishTicks = 10 }) { BattleFactory = Won };
            flow.Press(InputButton.Confirm, time: 0);
            flow.Advance(0);
            flow.Press(InputButton.Skip);
            for (var i = 0; i < 3000 && !flow.Battle!.IsOver; i++) { flow.StepTicks(1); }
            flow.StepTicks(flow.FinishTicks - 1);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            var serial = flow.MatchSerial;

            // 次の Tick で結果へ移る。その後の時刻の Enter は、対戦の画面で押されたもの
            flow.Press(InputButton.Confirm, time: 0.5);
            flow.Advance(0.5);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result), "結果の「もう一度」として扱わない");
            Assert.That(flow.MatchSerial, Is.EqualTo(serial));
        }

        [Test]
        public void 遊ぶときのCPUの評価は1フレームに1Tick分までで撮影とテストは1Tickごと()
        {
            var cpu = new CpuSettings();
            var flow = new BattleFlow(new BattleConfig(), cpu, 99) { BattleFactory = Field };
            flow.Press(InputButton.Confirm, time: 0);
            flow.Advance(0);
            flow.Press(InputButton.Skip, time: 0);
            var now = 0.0;
            for (var i = 0; i < 400 && flow.Cpu?.Planner == null; i++)
            {
                now += 1.0 / 60;
                flow.Advance(now);
            }

            var planner = flow.Cpu!.Planner!;
            for (var frame = 0; frame < 5 && !planner.Done; frame++)
            {
                var before = planner.Evaluated;
                now += 8.0 / 60; // 処理落ちして 8 Tick 進めるフレーム
                flow.Advance(now);
                Assert.That(planner.Evaluated - before, Is.LessThanOrEqualTo(cpu.EvalPerTick), $"フレーム {frame}");
            }

            var evaluated = planner.Evaluated;
            flow.StepTicks(2);
            Assert.That(planner.Evaluated, Is.EqualTo(System.Math.Min(planner.Total, evaluated + (2 * cpu.EvalPerTick))), "StepTicks は 1 Tick ごとに評価する");
        }
    }
}
