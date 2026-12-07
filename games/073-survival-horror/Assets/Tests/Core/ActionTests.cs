using System.Collections.Generic;
using Game.Core;
using IntGeometry;
using NUnit.Framework;
using static Game.Core.Tests.TestKit;

namespace Game.Core.Tests
{
    /// <summary>操作の結果の記録（073 のレビュー：拒否の理由を 1 つの値で持つと、同じ Tick の後の拒否が前の理由を上書きした）。</summary>
    public sealed class ActionTests
    {
        [Test]
        public void EveryRefusalInOneTickIsKeptInOrder()
        {
            // 扉なし・回復の品なし・弾倉は満杯のまま、扉・回復・装填を同じ Tick に押す。
            var run = Run(Hall);
            run.PlacePlayer(new Cell(1, 1), Trig.Up);
            run.Player.Herbs = 0;
            run.Tick(new PlayerInput(0, 0, interact: true, reload: true, heal: true));
            var actions = Results(run);
            Assert.That(actions.Count, Is.EqualTo(3));
            Assert.That(actions[0].Action, Is.EqualTo(ActionKind.Interact));
            Assert.That(actions[0].Reason, Is.EqualTo(Notice.NoDoor));
            Assert.That(actions[0].Target, Is.EqualTo(-1));
            Assert.That(actions[1].Action, Is.EqualTo(ActionKind.Heal));
            Assert.That(actions[1].Reason, Is.EqualTo(Notice.NoHerb));
            Assert.That(actions[2].Action, Is.EqualTo(ActionKind.Reload));
            Assert.That(actions[2].Reason, Is.EqualTo(Notice.MagazineFull));
            foreach (var action in actions)
            {
                Assert.That(action.Outcome, Is.EqualTo(ActionOutcome.Refused));
                Assert.That(action.Tick, Is.EqualTo(run.View.Ticks));
            }

            Assert.That(run.TakeEvents() & HorrorEvents.Refused, Is.EqualTo(HorrorEvents.Refused));

            // 次の Tick で消える（その Tick の操作だけを持つ）。
            run.Tick(PlayerInput.None);
            Assert.That(run.View.Actions.Count, Is.Zero);
        }

        [Test]
        public void DoneActionsCarryTheirTarget()
        {
            var run = Run(TwoRooms);
            var door = run.Mansion.Map.DoorIndexOf(new Cell(7, 4));
            run.PlacePlayer(new Cell(6, 4), Trig.Right);
            Interact(run, Trig.Right);
            var opened = Results(run);
            Assert.That(opened.Count, Is.EqualTo(1));
            Assert.That(opened[0].Outcome, Is.EqualTo(ActionOutcome.Done));
            Assert.That(opened[0].Target, Is.EqualTo(door));
            Assert.That(opened[0].Door, Is.EqualTo(DoorState.Open));

            Interact(run, Trig.Right);
            Assert.That(Results(run)[0].Door, Is.EqualTo(DoorState.Closed));

            run.Tick(new PlayerInput(0, 0, fire: true));
            var fired = Results(run);
            Assert.That(fired.Count, Is.EqualTo(1));
            Assert.That(fired[0].Action, Is.EqualTo(ActionKind.Fire));
            Assert.That(fired[0].Outcome, Is.EqualTo(ActionOutcome.Done));
        }

        [Test]
        public void WaitingIsRecordedWithoutReason()
        {
            // 撃つ間隔の間の発砲は、拒否ではなく待ち（案内を出さない）。
            var run = Run(Hall);
            run.Tick(new PlayerInput(0, 0, fire: true));
            run.Tick(new PlayerInput(0, 0, fire: true));
            var cooldown = Results(run);
            Assert.That(cooldown.Count, Is.EqualTo(1));
            Assert.That(cooldown[0].Outcome, Is.EqualTo(ActionOutcome.Waiting));
            Assert.That(cooldown[0].Reason, Is.EqualTo(Notice.None));
            Assert.That(run.TakeEvents() & HorrorEvents.Refused, Is.EqualTo(HorrorEvents.None));

            // ノックバックの間の発砲も待ち。弾は減らない。
            var pushed = Run(Hall);
            pushed.PlacePlayer(new Cell(6, 1), Trig.Right);
            pushed.Player.KnockLeft = 3;
            pushed.Player.Knock = new Vec2i(-28, 0);
            var magazine = pushed.View.Magazine;
            pushed.Tick(new PlayerInput(1, 0, fire: true));
            var knocked = Results(pushed);
            Assert.That(knocked.Count, Is.EqualTo(1));
            Assert.That(knocked[0].Action, Is.EqualTo(ActionKind.Fire));
            Assert.That(knocked[0].Outcome, Is.EqualTo(ActionOutcome.Waiting));
            Assert.That(pushed.View.Magazine, Is.EqualTo(magazine));

            // 装填中の装填も待ち。
            var reloading = Run(Hall);
            reloading.Player.Magazine = 0;
            reloading.Player.Reserve = 3;
            reloading.Tick(new PlayerInput(0, 0, reload: true));
            Assert.That(Results(reloading)[0].Outcome, Is.EqualTo(ActionOutcome.Done));
            reloading.Tick(new PlayerInput(0, 0, reload: true));
            Assert.That(Results(reloading)[0].Outcome, Is.EqualTo(ActionOutcome.Waiting));
        }

        [Test]
        public void ClonedMatchKeepsTheLastResults()
        {
            var run = Run(Hall);
            run.Player.Herbs = 0;
            run.Tick(new PlayerInput(0, 0, heal: true));
            var copy = run.Clone();
            Assert.That(Results(copy).Count, Is.EqualTo(1));
            Assert.That(copy.View.RefusalOf(ActionKind.Heal), Is.EqualTo(Notice.NoHerb));
            Assert.That(copy.View.Digest(), Is.EqualTo(run.View.Digest()));
        }

        private static List<ActionResult> Results(MansionRun run) => new(run.View.Actions);
    }
}
