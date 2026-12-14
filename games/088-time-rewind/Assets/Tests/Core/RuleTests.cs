using System.Linq;
using Game.Core;
using NUnit.Framework;
using TileMotion;

namespace Game.Core.Tests
{
    /// <summary>進む Tick の規則：段の順・崩れる床・時限扉・倒れる・ゴール・緑の足場。</summary>
    public sealed class RuleTests
    {
        private static Level Field => Lab.Map(
            "G...............\n" +
            "................\n" +
            "S...............\n" +
            "################");

        [Test]
        public void 進む_Tick_の段の順は_免疫_時限_移動_接触_勝敗()
        {
            Assert.That(RewindRun.Stages, Is.EqualTo(new[]
            {
                TickStage.Immune, TickStage.Timed, TickStage.Move, TickStage.Contact, TickStage.Judge,
            }));
        }

        [Test]
        public void 進む_Tick_は世界と免疫の時刻を_1_ずつ進め_写しを積む()
        {
            var run = Lab.Run(Field);
            Lab.Forward(run, Lab.Right, 20);
            Assert.That(run.WorldTick, Is.EqualTo(20));
            Assert.That(run.ImmuneTick, Is.EqualTo(20));
            Assert.That(run.HistoryCount, Is.EqualTo(21));
            Assert.That(run.Player.Body.X, Is.GreaterThan(Field.StartBox.X));
            Assert.That(run.Status, Is.EqualTo(RunStatus.Playing));
        }

        [Test]
        public void 崩れる床は乗った_Tick_から数えて消え_巻き戻すと戻る()
        {
            var level = Lab.Map("G...\n....\n.S..\n#CC#");
            var run = Lab.Run(level);
            Lab.Forward(run, Lab.Idle, 1);
            Assert.That(run.State.CrumbleAt(0), Is.EqualTo(30));
            Assert.That(run.TakeEvents() & RunEvents.CrumbleArmed, Is.EqualTo(RunEvents.CrumbleArmed));
            Lab.Forward(run, Lab.Idle, 29);
            Assert.That(run.State.CrumbleAt(0), Is.EqualTo(1));
            Lab.Forward(run, Lab.Idle, 1);
            Assert.That(run.State.CrumbleAt(0), Is.EqualTo(TimedState.Gone));
            Assert.That(run.State.CrumbleAt(1), Is.EqualTo(TimedState.Intact), "乗っていない床は残る");

            for (var i = 0; i < 60 && run.Status == RunStatus.Playing; i++) { run.Tick(Lab.Idle, false); }
            Assert.That(run.Status, Is.EqualTo(RunStatus.Fallen));
            Assert.That(run.State.Cause, Is.EqualTo(DeathCause.Fall));

            while (run.WorldTick > 10) { run.Tick(PlayerInput.None, true); }
            Assert.That(run.Status, Is.EqualTo(RunStatus.Playing));
            Assert.That(run.State.CrumbleAt(0), Is.EqualTo(21));
            Assert.That(run.Player.Body, Is.EqualTo(level.StartBox));
        }

        [Test]
        public void 時限スイッチは扉を一定_Tick_開け_自機が扉に重なる間は閉じない()
        {
            var level = Lab.Map("G.......\n........\nS.T.D...\n########");
            var config = new RewindConfig { DoorOpenTicks = 40 };
            var run = Lab.Run(level, config);
            Assert.That(run.State.DoorOpen, Is.False);

            while (!run.State.DoorOpen) { run.Tick(Lab.Right, false); }
            Assert.That(run.TakeEvents() & RunEvents.DoorOpened, Is.EqualTo(RunEvents.DoorOpened));
            var pressedAt = run.WorldTick;

            while (run.Player.Body.Right <= 4 * Units.Tile) { run.Tick(Lab.Right, false); }
            Lab.Forward(run, Lab.Idle, 200);
            Assert.That(run.State.DoorOpen, Is.True, "扉のマスに重なっている間は閉じない");
            Assert.That(run.State.DoorTimer, Is.EqualTo(1));

            while (run.Player.Body.Left < 5 * Units.Tile) { run.Tick(Lab.Right, false); }
            Lab.Forward(run, Lab.Idle, 1);
            Assert.That(run.State.DoorOpen, Is.False, "離れたら閉じる");

            while (run.WorldTick >= pressedAt) { run.Tick(PlayerInput.None, true); }
            Assert.That(run.State.DoorOpen, Is.False, "押す前まで巻き戻すと閉じている");
            Lab.Forward(run, Lab.Right, 1);
            Assert.That(run.State.DoorOpen, Is.True, "同じ入力で進め直すとまた開く");
        }

        [Test]
        public void 扉が閉じた後は通れない()
        {
            var level = Lab.Map("G.......\n........\nS.T.D...\n########");
            var run = Lab.Run(level, new RewindConfig { DoorOpenTicks = 1 });
            Lab.Forward(run, Lab.Right, 200);
            Assert.That(run.Player.Body.Right, Is.EqualTo(4 * Units.Tile), "開いている 1 Tick では届かず、閉じた扉で止まる");
        }

        [Test]
        public void トゲに触れると倒れ_止まった時間は巻き戻しで再開する()
        {
            var run = Lab.Run(Lab.Map("G.....\n......\nS..^..\n######"));
            while (run.Status == RunStatus.Playing) { run.Tick(Lab.Right, false); }
            Assert.That(run.State.Cause, Is.EqualTo(DeathCause.Spike));
            Assert.That(run.TakeEvents() & RunEvents.Fell, Is.EqualTo(RunEvents.Fell));

            var fallenAt = run.WorldTick;
            var immune = run.ImmuneTick;
            Assert.That(run.Tick(Lab.Right, false), Is.EqualTo(TickKind.Wait));
            Assert.That(run.WorldTick, Is.EqualTo(fallenAt));
            Assert.That(run.ImmuneTick, Is.EqualTo(immune), "倒れて待つ間は免疫の時刻も止まる");

            Lab.Rewind(run, 10);
            Assert.That(run.Status, Is.EqualTo(RunStatus.Playing));
            Assert.That(run.WorldTick, Is.EqualTo(fallenAt - 10));
            Assert.That(run.State.Fallen, Is.False);
            Assert.That(run.RewoundTicks, Is.EqualTo(10));
            Assert.That(run.RewindTicks, Is.EqualTo(10));
        }

        [Test]
        public void 巡回する敵に触れると倒れ_敵の位置は世界の時刻で決まる()
        {
            var level = Lab.Map("G.......\n........\nS....E..\n########", "move E 0 2 120 0\n");
            var run = Lab.Run(level);
            while (run.Status == RunStatus.Playing && run.WorldTick < 120) { run.Tick(Lab.Idle, false); }
            Assert.That(run.Status, Is.EqualTo(RunStatus.Fallen));
            Assert.That(run.State.Cause, Is.EqualTo(DeathCause.Walker));
            Assert.That(run.WalkerBox(0), Is.EqualTo(level.Walkers[0].At(run.WorldTick)));

            Lab.Rewind(run, 5);
            Assert.That(run.WalkerBox(0), Is.EqualTo(level.Walkers[0].At(run.WorldTick)), "巻き戻すと敵も戻る");
        }

        [Test]
        public void 下へ落ちると倒れる()
        {
            var run = Lab.Run(Lab.Map("G...\n....\nS...\n#..#"));
            for (var i = 0; i < 120 && run.Status == RunStatus.Playing; i++) { run.Tick(Lab.Right, false); }
            Assert.That(run.State.Cause, Is.EqualTo(DeathCause.Fall));
        }

        [Test]
        public void やり直すと始めの状態に戻り_緑のスイッチも履歴も戻る()
        {
            var level = Lab.Map(".......\n.......\nS.g..G.\n#######");
            var run = Lab.Run(level);
            while (!run.Immune.IsPressed(0)) { run.Tick(Lab.Right, false); }
            Assert.That(run.Restart(), Is.True);
            Assert.That(run.WorldTick, Is.EqualTo(0));
            Assert.That(run.ImmuneTick, Is.EqualTo(0));
            Assert.That(run.Immune.IsPressed(0), Is.False);
            Assert.That(run.HistoryCount, Is.EqualTo(1));
            Assert.That(run.Restarts, Is.EqualTo(1));
            Assert.That(run.Player.Body, Is.EqualTo(level.StartBox));
            Assert.That(run.TakeEvents() & RunEvents.Restarted, Is.EqualTo(RunEvents.Restarted));
        }

        [Test]
        public void ゴールの扉は全ての緑のスイッチが押されるまで開かない()
        {
            var level = Lab.Map(".......\n.......\nS.G.g..\n#######");
            var run = Lab.Run(level);
            Assert.That(run.GoalOpen, Is.False);
            while (!run.Immune.IsPressed(0))
            {
                run.Tick(Lab.Right, false);
                Assert.That(run.Status, Is.EqualTo(RunStatus.Playing), "閉じた扉は通り過ぎるだけ");
            }

            Assert.That(run.GoalOpen, Is.True);
            Assert.That(run.TakeEvents() & RunEvents.GreenPressed, Is.EqualTo(RunEvents.GreenPressed));
            while (run.Status == RunStatus.Playing) { run.Tick(Lab.Left, false); }
            Assert.That(run.Status, Is.EqualTo(RunStatus.Cleared));
        }

        [Test]
        public void クリアの後の_Tick_とやり直しは受け付けない()
        {
            var run = Lab.Run(Lab.Map("......\n......\nS.G...\n######"));
            while (run.Status == RunStatus.Playing) { run.Tick(Lab.Right, false); }
            var hash = run.Hash();
            Assert.That(run.Tick(Lab.Right, false), Is.EqualTo(TickKind.Ignored));
            Assert.That(run.Tick(PlayerInput.None, true), Is.EqualTo(TickKind.Ignored));
            Assert.That(run.Restart(), Is.False);
            Assert.That(run.Hash(), Is.EqualTo(hash));
        }

        [Test]
        public void 緑の足場に乗っていれば運ばれ_壁に当たれば止まる()
        {
            const string rows = "G.........\n..........\n..........\n";
            const string under = "\n.PP.......\n##########";
            var free = Lab.Map(rows + ".S........" + under, "move P 5 4 240 0\n");
            var mover = free.Platforms[0];
            var run = Lab.Run(free);
            Lab.Forward(run, Lab.Idle, 60);
            Assert.That(run.Player.Body.X, Is.EqualTo(free.StartBox.X + mover.At(60).X - mover.At(0).X));
            Assert.That(run.Player.Grounded, Is.True);

            var walled = Lab.Map(rows + ".S..#....." + under, "move P 5 4 240 0\n");
            run = Lab.Run(walled);
            var maxRight = 0;
            Lab.Forward(run, Lab.Idle, 1);
            for (var i = 0; i < 120; i++)
            {
                run.Tick(Lab.Idle, false);
                maxRight = System.Math.Max(maxRight, run.Player.Body.Right);
            }

            Assert.That(maxRight, Is.EqualTo(4 * Units.Tile), "壁の手前で止まり、足場だけが進む");
        }

        [Test]
        public void 足場が自機を下から通り抜けても押し上げない()
        {
            var level = Lab.Map("G.....\n.P....\n......\n.S....\n######", "move P 1 3 120 0\n");
            var run = Lab.Run(level);
            for (var i = 0; i < 240; i++)
            {
                run.Tick(Lab.Idle, false);
                if (run.PlatformBox(0).Overlaps(run.Player.Body)) { Assert.That(run.Player.Body, Is.EqualTo(level.StartBox)); }
            }

            Assert.That(run.Player.Body, Is.EqualTo(level.StartBox));
        }

        [Test]
        public void 足場には上から着地し_下からは抜けて上に乗れる()
        {
            var level = Lab.Map("G....\n.....\n.....\n.....\n.....\nS....\n#####");
            var state = new TimedState(level);
            var terrain = new Terrain(level, state);
            var config = new RewindConfig();
            var ledge = new Box(0, (2 * Units.Tile) + Units.Tile - Mover.PlatformHeight, 2 * Units.Tile, Mover.PlatformHeight);
            var ledges = new[] { new Ledge(ledge, ledge) };

            var falling = new Player(level.StartBox.At(48, 5 * Units.Tile));
            for (var i = 0; i < 60; i++) { falling.Step(terrain, config, Lab.Idle, ledges); }
            Assert.That(falling.Body.Bottom, Is.EqualTo(ledge.Top), "上から落ちると乗る");
            Assert.That(falling.Grounded, Is.True);

            var jumper = new Player(level.StartBox);
            jumper.Step(terrain, config, Lab.Idle, ledges);
            var crossed = false;
            for (var i = 0; i < 60; i++)
            {
                jumper.Step(terrain, config, Lab.Jump, ledges);
                crossed |= jumper.Body.Top > ledge.Bottom && jumper.Body.Bottom < ledge.Top;
            }

            Assert.That(crossed, Is.True, "下から跳ぶと足場を抜ける");
            Assert.That(jumper.Body.Bottom, Is.EqualTo(ledge.Top), "頂点から落ちて上に乗る");

            var inside = new Player(level.StartBox.At(48, ledge.Top - 10));
            inside.Step(terrain, config, Lab.Idle, ledges);
            Assert.That(inside.Body.Bottom, Is.LessThan(ledge.Top - 10), "足元が足場の上面より下なら、そのまま落ちる");
        }

        [Test]
        public void 敵と足場の数と順は文字の順()
        {
            var level = Lab.Map("G.......\n.QQ.PP..\nS..F.E..\n########", "move P 6 1 4 0\nmove Q 0 1 4 0\nmove E 7 2 4 0\nmove F 0 2 4 0\n");
            Assert.That(string.Concat(level.Walkers.Select(m => m.Letter)), Is.EqualTo("EF"));
            Assert.That(string.Concat(level.Platforms.Select(m => m.Letter)), Is.EqualTo("PQ"));
        }

        [Test]
        public void 押したままのジャンプでも_押下の印があれば跳び_なければ跳ばない()
        {
            var run = Lab.Run(Lab.Map("......\nS....G\n######"));
            Lab.Forward(run, Lab.Idle, 3);
            Lab.Forward(run, Lab.Jump, 1);
            Assert.That(run.Player.VelocityY, Is.GreaterThan(0));
            for (var t = 0; t < 120 && !(run.Player.Grounded && t > 2); t++) { run.Tick(Lab.Jump, false); }
            Assert.That(run.Player.Grounded, Is.True);

            run.Tick(Lab.Jump, false);
            Assert.That(run.Player.VelocityY, Is.LessThanOrEqualTo(0), "押したままでは跳ばない");
            run.Tick(new PlayerInput(0, true, true), false);
            Assert.That(run.Player.VelocityY, Is.GreaterThan(0), "押下の印があれば跳ぶ");
        }

        /// <summary>
        /// 周期 2 の足場は 1 Tick で 5 マス運ぶ。運ばれる途中でだけ通る物（トゲ・敵・スイッチ）にも触れる
        /// （自分で動いた経路だけで掃引すると、運ばれた後の位置からしか見ないので通り抜ける）。
        /// </summary>
        private static Level Ferry(char thing, string moves = "") => Lab.Map(
            "..........\n" +
            ".S..." + thing + "...G\n" +
            ".PP.......\n" +
            "..........\n" +
            "##########",
            "move P 6 2 2 0\n" + moves);

        [Test]
        public void 足場に運ばれる途中で通ったトゲに倒れる()
        {
            var run = Lab.Run(Ferry('^'));
            Lab.Forward(run, Lab.Idle, 1);
            Assert.That(run.Status, Is.EqualTo(RunStatus.Fallen));
            Assert.That(run.State.Cause, Is.EqualTo(DeathCause.Spike));
        }

        [Test]
        public void 足場に運ばれる途中で_動く前の敵に触れると倒れる()
        {
            // 敵は同じ Tick に上へ 1 マス動く（動いた後の位置と、敵が通った範囲は運ばれた後の自機に重ならない）。
            var run = Lab.Run(Ferry('E', "move E 5 0 2 0\n"));
            Lab.Forward(run, Lab.Idle, 1);
            Assert.That(run.Status, Is.EqualTo(RunStatus.Fallen));
            Assert.That(run.State.Cause, Is.EqualTo(DeathCause.Walker));
        }

        [Test]
        public void 足場に運ばれる途中で通った緑のスイッチは1回だけ押される()
        {
            var run = Lab.Run(Ferry('g'));
            Lab.Forward(run, Lab.Idle, 1);
            Assert.That(run.Status, Is.EqualTo(RunStatus.Playing));
            Assert.That(run.Immune.IsPressed(0), Is.True);
            Assert.That(run.TakeEvents() & RunEvents.GreenPressed, Is.EqualTo(RunEvents.GreenPressed));
        }

        [Test]
        public void 足場に運ばれても何にも触れなければ_倒れずに往復する()
        {
            var run = Lab.Run(Ferry('.'));
            Lab.Forward(run, Lab.Idle, 10);
            Assert.That(run.Status, Is.EqualTo(RunStatus.Playing));
            Assert.That(run.Player.Body, Is.EqualTo(run.Level.StartBox), "偶数の Tick で元の位置に戻る");
        }
    }
}
