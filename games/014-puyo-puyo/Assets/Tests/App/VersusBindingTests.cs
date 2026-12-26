using Game.Core;
using NUnit.Framework;
using static Game.App.Tests.AppTestKit;

namespace Game.App.Tests
{
    public sealed class VersusBindingTests
    {
        private static VersusFlow Started()
        {
            var flow = NewFlow();
            flow.Submit();
            return flow;
        }

        private static ActivePair Active(VersusFlow flow) => flow.Match!.Player.Active!.Value;

        private static void Frames(VersusFlow flow, int count)
        {
            for (var i = 0; i < count; i++) { flow.Advance(TickSeconds); }
        }

        [Test]
        public void 同方向の追加と片側の解放でリピートをずらさない(
            [Values(4, RepeatDelay - 1, RepeatDelay)] int addAfter, [Values(0, 1)] int releaseFirst)
        {
            var flow = Started();
            // 最後に止まったことも壁の手前で観測する。
            flow.Press(PlayerAction.Left);
            flow.Release(PlayerAction.Left);
            flow.Press(PlayerAction.Right);
            Assert.That(Active(flow).X, Is.EqualTo(Board.SpawnX));
            flow.Advance(1);
            Assert.That(flow.Match!.Player.TickCount, Is.EqualTo(VersusFlow.MaxTicksPerFrame));

            for (var elapsed = 0; elapsed <= RepeatDelay + RepeatInterval; elapsed++)
            {
                var x = Board.SpawnX + (elapsed < RepeatDelay ? 0 : 1 + ((elapsed - RepeatDelay) / RepeatInterval));
                Assert.That(Active(flow).X, Is.EqualTo(x), $"押下フレームの後 {elapsed} Tick");
                if (elapsed == addAfter)
                {
                    flow.Press(PlayerAction.Right, 1);
                    flow.Release(PlayerAction.Right, releaseFirst);
                    Assert.That(Active(flow).X, Is.EqualTo(x), "同方向の追加で余分に進まない");
                }

                flow.Advance(TickSeconds);
            }

            flow.Release(PlayerAction.Right, 1 - releaseFirst);
            Frames(flow, RepeatInterval);
            Assert.That(Active(flow).X, Is.EqualTo(Board.SpawnX + 2));
        }

        [Test]
        public void 反対方向を離すと残ったキーで開始遅延から繰り返す()
        {
            var flow = Started();
            flow.Press(PlayerAction.Left);
            flow.Press(PlayerAction.Right);
            flow.Press(PlayerAction.Left, 1);
            flow.Release(PlayerAction.Left);
            Frames(flow, RepeatDelay + 1);
            Assert.That(Active(flow).X, Is.EqualTo(Board.SpawnX + 1), "追加の左は優先順位を変えない");

            flow.Release(PlayerAction.Right);
            Frames(flow, RepeatDelay);
            Assert.That(Active(flow).X, Is.EqualTo(Board.SpawnX + 1), "離したフレームは数えない");
            flow.Advance(TickSeconds);
            Assert.That(Active(flow).X, Is.EqualTo(Board.SpawnX));
        }

        [Test]
        public void 再開後は新しく押したキーだけで動く([Values(false, true)] bool pressDuringPause)
        {
            var flow = Started();
            flow.Press(PlayerAction.Right);
            flow.TogglePause();
            if (pressDuringPause) { flow.Press(PlayerAction.Right, 1); }
            flow.Submit();
            flow.Press(PlayerAction.Right);
            Assert.That(Active(flow).X, Is.EqualTo(Board.SpawnX + 1), "停止前の押下の再通知");
            flow.Press(PlayerAction.Right, 1);
            Assert.That(Active(flow).X, Is.EqualTo(Board.SpawnX + (pressDuringPause ? 1 : 2)));
            flow.Release(PlayerAction.Right);
            if (pressDuringPause) { flow.Press(PlayerAction.Right); }
            Frames(flow, RepeatDelay + 1);
            Assert.That(Active(flow).X, Is.EqualTo(Board.SpawnX + 3));
        }

        [Test]
        public void フォーカス喪失で両方を忘れ重複通知では保持を消さない()
        {
            var flow = Started();
            flow.Press(PlayerAction.Right);
            flow.Press(PlayerAction.Right, 1);
            flow.SetFocus(false);
            flow.Press(PlayerAction.Left);
            flow.SetFocus(true);
            flow.Submit();
            Frames(flow, RepeatDelay + 1);
            Assert.That(Active(flow).X, Is.EqualTo(Board.SpawnX + 1));
            flow.Press(PlayerAction.Right);
            flow.SetFocus(true);
            Frames(flow, RepeatDelay + 1);
            Assert.That(Active(flow).X, Is.EqualTo(Board.SpawnX + 3));
            flow.Press(PlayerAction.Left);
            Assert.That(Active(flow).X, Is.EqualTo(Board.SpawnX + 2), "喪失中に押したキーを改めて押せる");
        }

        [Test]
        public void 敗北前の押下を再戦に持ち越さず別の割り当ては受け付ける()
        {
            var flow = FlowAboutToLose();
            flow.Press(PlayerAction.SoftDrop);
            PlayToResult(flow);
            Assert.That(flow.Screen, Is.EqualTo(AppScreen.Result));
            // 再戦は通常の空盤面にして、接地前の急降下を観測する。
            flow.MatchFactory = seed => new VersusMatch(new SporeConfig(), seed);
            flow.Submit();
            flow.Press(PlayerAction.SoftDrop);
            Frames(flow, 2);
            Assert.That(Active(flow).Y, Is.EqualTo(Board.SpawnY));
            flow.Press(PlayerAction.SoftDrop, 1);
            Frames(flow, 2);
            Assert.That(Active(flow).Y, Is.EqualTo(Board.SpawnY - 1));
        }

        [Test]
        public void ソフトドロップは最後の解放で止まる([Values(0, 1)] int releaseFirst)
        {
            var flow = Started();
            flow.Press(PlayerAction.SoftDrop);
            flow.StepTick();
            flow.Press(PlayerAction.SoftDrop, 1);
            flow.Release(PlayerAction.SoftDrop, releaseFirst);
            flow.StepTick();
            Assert.That(Active(flow).Y, Is.EqualTo(Board.SpawnY - 1));
            flow.Release(PlayerAction.SoftDrop, 1 - releaseFirst);
            Frames(flow, 4);
            Assert.That(Active(flow).Y, Is.EqualTo(Board.SpawnY - 1));
        }

        [Test]
        public void 接地で即固定した後は方向だけが元の時計で続く()
        {
            var flow = Started();
            var field = flow.Match!.Player;
            var next = field.Next(0);
            flow.Press(PlayerAction.SoftDrop);
            Frames(flow, (Board.SpawnY - 1) * 2);
            flow.Press(PlayerAction.Right);
            flow.Press(PlayerAction.Right, 1);
            flow.Release(PlayerAction.Right);
            flow.StepTick();
            flow.StepTick();
            Assert.That(Active(flow).Y, Is.Zero);
            flow.StepTick();
            Assert.That(field.Phase, Is.EqualTo(FieldPhase.Spawning));
            Assert.That(flow.TakePlayerEvents() & FieldEvents.Locked, Is.EqualTo(FieldEvents.Locked));

            // 右の開始から落下 2、固定 1、出現待ち 6 で 9 Tick。
            for (var i = 0; i < 6; i++) { flow.StepTick(); }
            Assert.That(Active(flow), Is.EqualTo(ActivePair.Spawn(next)));
            flow.StepTick();
            Assert.That(Active(flow).X, Is.EqualTo(Board.SpawnX + 1));
            flow.StepTick();
            Assert.That(Active(flow).Y, Is.EqualTo(Board.SpawnY), "固定した組の急降下は続かない");
        }

        [Test]
        public void 右回転の追加と左右それぞれの重複通知で回しすぎない()
        {
            var flow = Started();
            flow.Press(PlayerAction.RotateClockwise);
            flow.Press(PlayerAction.RotateClockwise, 1);
            flow.Release(PlayerAction.RotateClockwise);
            flow.Press(PlayerAction.RotateClockwise, 1);
            Assert.That(Active(flow).Orientation, Is.EqualTo(PairOrientation.Right));
            flow.Press(PlayerAction.RotateCounterClockwise);
            flow.Press(PlayerAction.RotateCounterClockwise);
            Assert.That(Active(flow).Orientation, Is.EqualTo(PairOrientation.Up));
            flow.Release(PlayerAction.RotateClockwise, 1);
            flow.Press(PlayerAction.RotateClockwise);
            Assert.That(Active(flow).Orientation, Is.EqualTo(PairOrientation.Right));
        }

        [Test]
        public void 連鎖中の回転と急降下の押下を次の組に予約しない()
        {
            var flow = NewFlow();
            flow.MatchFactory = seed => DemoMatches.TwoChain(new SporeConfig(), seed);
            flow.Submit();
            var field = flow.Match!.Player;
            flow.Press(PlayerAction.Left);
            flow.Release(PlayerAction.Left);
            flow.Press(PlayerAction.SoftDrop);
            for (var i = 0; i < 60 && field.Phase != FieldPhase.Popping; i++) { flow.StepTick(); }
            Assert.That(field.Phase, Is.EqualTo(FieldPhase.Popping));
            flow.Release(PlayerAction.SoftDrop);
            flow.Press(PlayerAction.SoftDrop, 1);
            flow.Press(PlayerAction.RotateClockwise);
            for (var i = 0; i < 120 && field.Phase != FieldPhase.Falling; i++) { flow.StepTick(); }
            Assert.That(field.MaxChain, Is.EqualTo(2));
            Assert.That(field.Score, Is.EqualTo(200));
            Assert.That(flow.Match.Cpu.PendingGarbage, Is.EqualTo(2));
            Frames(flow, 2);
            Assert.That(Active(flow).Orientation, Is.EqualTo(PairOrientation.Up));
            Assert.That(Active(flow).Y, Is.EqualTo(Board.SpawnY));
        }
    }
}
