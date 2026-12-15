using NUnit.Framework;
using TileMotion;

namespace Game.Core.Tests
{
    /// <summary>部屋の進行：倒れる・戻る・ゴール・やり直し・状態のハッシュ。</summary>
    public sealed class RunTests
    {
        private static readonly string[] _spikes =
        {
            "##########",
            "#........#",
            "#........#",
            "#........#",
            "#........#",
            "#........#",
            "#........#",
            "#........#",
            "#S..^...G#",
            "##########",
        };

        private static readonly string[] _hole =
        {
            "##########",
            "#........#",
            "#........#",
            "#........#",
            "#........#",
            "#........#",
            "#........#",
            "#........#",
            "#S......G#",
            "###..#####",
        };

        [Test]
        public void SpikeFellsAndRespawnsAtTheStart()
        {
            var config = new GravityConfig();
            var run = Lab.Run(_spikes);
            Lab.Settle(run);
            run.TakeEvents();
            for (var i = 0; i < 200 && run.Status == RunStatus.Playing; i++) { run.Tick(new PlayerInput(1, false)); }
            Assert.That(run.Status, Is.EqualTo(RunStatus.Fallen));
            Assert.That(run.Falls, Is.EqualTo(1));
            Assert.That(run.TakeEvents() & RunEvents.Fell, Is.EqualTo(RunEvents.Fell));

            // 待つ間は入力を受けない（押しても動かない・切り替わらない）。
            var body = run.Player.Body;
            for (var i = 0; i < config.RespawnTicks - 1; i++)
            {
                run.Tick(new PlayerInput(1, true, true, Turn.Up));
                Assert.That(run.Status, Is.EqualTo(RunStatus.Fallen));
                Assert.That(run.Player.Body, Is.EqualTo(body));
            }

            run.Tick(PlayerInput.None);
            Assert.That(run.Status, Is.EqualTo(RunStatus.Playing));
            Assert.That(run.Player.Body, Is.EqualTo(run.Room.StartBox));
            Assert.That(run.Player.Gravity, Is.EqualTo(run.Room.StartGravity));
            Assert.That(run.TakeEvents() & RunEvents.Respawned, Is.EqualTo(RunEvents.Respawned));
        }

        [Test]
        public void RespawnWaitsForTheMoveKeyToBeReleased()
        {
            var config = new GravityConfig();
            var run = Lab.Run(_spikes);
            Lab.Settle(run);
            for (var i = 0; i < 200 && run.Status == RunStatus.Playing; i++) { run.Tick(new PlayerInput(1, false)); }
            Assert.That(run.Status, Is.EqualTo(RunStatus.Fallen));
            for (var i = 0; i < config.RespawnTicks; i++) { run.Tick(new PlayerInput(1, false)); }
            Assert.That(run.Status, Is.EqualTo(RunStatus.Playing));
            for (var i = 0; i < 10; i++) { run.Tick(new PlayerInput(1, false)); }
            Assert.That(run.Player.Grounded, Is.True);
            var settled = run.Player.Body;

            // → を押したまま戻っても、トゲへ歩き戻らない（数十 Tick 押し続けても倒れない）。
            for (var i = 0; i < 60; i++)
            {
                run.Tick(new PlayerInput(1, false));
                Assert.That(run.Player.Body, Is.EqualTo(settled), $"{i} Tick 目：押したままの → では動かない");
            }

            Assert.That(run.Falls, Is.EqualTo(1));

            // 印はハッシュにも出る（同じ状態で、離した後とは以後が分かれる）。
            var released = run.Clone();
            released.Tick(PlayerInput.None);
            var held = run.Clone();
            held.Tick(new PlayerInput(1, false));
            Assert.That(held.Player.Body, Is.EqualTo(released.Player.Body));
            Assert.That(held.Hash(), Is.Not.EqualTo(released.Hash()));

            // 離した Tick から解け、押し直すと歩く。
            run.Tick(PlayerInput.None);
            run.Tick(new PlayerInput(1, false));
            Assert.That(run.Player.Body.X, Is.GreaterThan(settled.X), "離して押し直すと歩く");
        }

        [Test]
        public void ClonedRespawnKeepsTheMoveBlock()
        {
            var config = new GravityConfig();
            var run = Lab.Run(_spikes);
            Lab.Settle(run);
            for (var i = 0; i < 200 && run.Status == RunStatus.Playing; i++) { run.Tick(new PlayerInput(1, false)); }
            for (var i = 0; i < config.RespawnTicks; i++) { run.Tick(new PlayerInput(1, false)); }
            var copy = run.Clone();
            run.Tick(new PlayerInput(1, false));
            copy.Tick(new PlayerInput(1, false));
            Assert.That(copy.Hash(), Is.EqualTo(run.Hash()));
            Assert.That(copy.Player.Body, Is.EqualTo(run.Room.StartBox));
        }

        [Test]
        public void LeavingTheRoomFells()
        {
            var run = Lab.Run(_hole);
            Lab.Settle(run);
            for (var i = 0; i < 200 && run.Status == RunStatus.Playing; i++) { run.Tick(new PlayerInput(1, false)); }
            Assert.That(run.Status, Is.EqualTo(RunStatus.Fallen));
        }

        [Test]
        public void TouchingTheSpikeEdgeWithinTheInsetIsSafe()
        {
            var room = Lab.Room(_spikes);
            var spike = Room.SpikeBox(4, 1);
            var beside = new Box(spike.Left - Player.Width, Units.Tile, Player.Width, Player.Height);
            Assert.That(room.Touches(beside, TileKind.Spike), Is.False, "縮めた箱にちょうど接するだけ");
            Assert.That(room.Touches(beside.Offset(1, 0), TileKind.Spike), Is.True);
        }

        [Test]
        public void GoalClearsAndLaterTicksAreIgnored()
        {
            var run = Lab.Run(Lab.Box10);
            for (var i = 0; i < 400 && run.Status != RunStatus.Cleared; i++) { run.Tick(new PlayerInput(1, false)); }
            Assert.That(run.Status, Is.EqualTo(RunStatus.Cleared));
            var hash = run.Hash();
            var ticks = run.Ticks;
            Assert.That(run.Tick(new PlayerInput(-1, true, true, Turn.Up)), Is.False);
            Assert.That(run.Restart(), Is.False);
            Assert.That(run.Hash(), Is.EqualTo(hash));
            Assert.That(run.Ticks, Is.EqualTo(ticks));
        }

        [Test]
        public void RestartReturnsToTheStartAndCounts()
        {
            var run = Lab.Run(Lab.Box10);
            Lab.Settle(run);
            run.Tick(Lab.Turn(Turn.Up));
            Lab.Hold(run, new PlayerInput(1, false), 20);
            Assert.That(run.Restart(), Is.True);
            Assert.That(run.Player.Body, Is.EqualTo(run.Room.StartBox));
            Assert.That(run.Player.Gravity, Is.EqualTo(Gravity.Down));
            Assert.That(run.Restarts, Is.EqualTo(1));
            Assert.That(run.Turns, Is.EqualTo(1), "数は残る");
        }

        [Test]
        public void CloneIsIndependentAndHashesMatch()
        {
            var run = Lab.Run(Lab.Box10);
            Lab.Hold(run, new PlayerInput(1, true), 10);
            var copy = run.Clone();
            Assert.That(copy.Hash(), Is.EqualTo(run.Hash()));
            copy.Tick(new PlayerInput(1, false));
            Assert.That(copy.Hash(), Is.Not.EqualTo(run.Hash()));
            run.Tick(new PlayerInput(1, false));
            Assert.That(copy.Hash(), Is.EqualTo(run.Hash()));
        }

        [Test]
        public void HashSeesHeldJumpAndTurnProgress()
        {
            // 同じ位置・速度でも、ジャンプを押したままかどうかで以後が分かれる（始めは押したままのキーで跳ばない）。
            var held = Lab.Run(Lab.Box10);
            var released = Lab.Run(Lab.Box10);
            held.Tick(new PlayerInput(0, true));
            released.Tick(PlayerInput.None);
            Assert.That(held.Player.Body, Is.EqualTo(released.Player.Body));
            Assert.That(held.Hash(), Is.Not.EqualTo(released.Hash()));

            // 設定の違い（カメラの回転の Tick 数）も混ぜる。
            var a = Lab.Run(Lab.Box10, Gravity.Down, new GravityConfig { TurnTicks = 15 });
            var b = Lab.Run(Lab.Box10, Gravity.Down, new GravityConfig { TurnTicks = 16 });
            Assert.That(a.Hash(), Is.Not.EqualTo(b.Hash()));
        }

        [Test]
        public void ConfigIsCopiedAndValidated()
        {
            var config = new GravityConfig();
            var run = new GravityRun(Lab.Room(Lab.Box10), config);
            config.MoveSpeed = 99;
            Assert.That(run.Config.MoveSpeed, Is.EqualTo(new GravityConfig().MoveSpeed));
            run.Config.MoveSpeed = 77;
            Assert.That(run.Config.MoveSpeed, Is.EqualTo(new GravityConfig().MoveSpeed));

            Assert.That(() => new GravityConfig { PostureNudge = GravityConfig.MaxPostureNudge + 1 }.Validate(), Throws.InstanceOf<System.ArgumentOutOfRangeException>());
            Assert.That(() => new GravityConfig { MaxFallSpeed = GravityConfig.MaxSpeed + 1 }.Validate(), Throws.InstanceOf<System.ArgumentOutOfRangeException>());
            Assert.That(() => new GravityConfig { JumpCutSpeed = 72 }.Validate(), Throws.InstanceOf<System.ArgumentOutOfRangeException>());
            Assert.That(() => new GravityConfig { TurnTicks = 0 }.Validate(), Throws.InstanceOf<System.ArgumentOutOfRangeException>());
            Assert.That(() => new GravityConfig { PostureNudge = GravityConfig.MaxPostureNudge, CoyoteTicks = 0 }.Validate(), Throws.Nothing);
        }

        [Test]
        public void InputRejectsOutOfRange()
        {
            Assert.That(() => new PlayerInput(2, false), Throws.InstanceOf<System.ArgumentOutOfRangeException>());
            Assert.That(() => new PlayerInput(0, false, false, (Turn)9), Throws.InstanceOf<System.ArgumentOutOfRangeException>());
        }
    }
}
