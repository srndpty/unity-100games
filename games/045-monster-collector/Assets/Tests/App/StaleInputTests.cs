using System;
using Game.Core;
using NUnit.Framework;
using SaveText.TestSupport;

namespace Game.App.Tests
{
    /// <summary>F24：画面・メニューが替わる前に受け取ったキーで、替わった後の項目を選ばない。同じ画面の会話送り・歩き・キーの解放は捨てない。</summary>
    public sealed class StaleInputTests
    {
        private static KeeperFlow At(string place, out ProbeStore save, out ProbeStore records)
        {
            (save, records) = (new ProbeStore(), new ProbeStore());
            var f = SaveSteps.NewFlow(save, records);
            f.StepTicks(KeeperFlow.GuardTicks);
            switch (place)
            {
                case "はじめから":
                    SaveSteps.MoveTo(f, SaveSteps.NewGame);
                    break;
                case "あそびかた":
                    SaveSteps.MoveTo(f, "あそびかた");
                    break;
                case "あそびかたの中":
                    SaveSteps.MoveTo(f, "あそびかた");
                    f.Tap(InputButton.Confirm);
                    f.FlushIntents();
                    break;
                default:
                    f.StartNewGame(5);
                    if (place != "相棒えらび")
                    {
                        f.Tap(InputButton.Confirm);
                        f.FlushIntents();
                        while (f.InDialogue && place != "会話") { f.Tap(InputButton.Confirm); f.FlushIntents(); }
                    }

                    if (place == "メニュー") { f.Tap(InputButton.Cancel); }
                    if (place == "一時停止") { f.Tap(InputButton.Pause); }
                    f.FlushIntents();
                    break;
            }

            f.StepTicks(KeeperFlow.GuardTicks);
            return f;
        }

        private static void Send(KeeperFlow f, string keys)
        {
            foreach (var key in keys)
            {
                switch (key)
                {
                    case '決': f.Press(InputButton.Confirm, 0); break;
                    case '定': f.Press(InputButton.Confirm, 1); break;
                    case '離': f.Release(InputButton.Confirm, 0); break;
                    case '下': f.Press(InputButton.Down, 0); break;
                    case '戻': f.Release(InputButton.Down, 0); break;
                    case '消': f.Press(InputButton.Cancel, 0); break;
                    case '止': f.Press(InputButton.Pause, 0); break;
                    default: throw new ArgumentException(key.ToString());
                }
            }
        }

        private static string State(KeeperFlow f) =>
            $"{f.Screen} {f.IsPaused} {f.Cursor} {f.Dialogue} {f.World?.Roster.Party.Count} {f.World?.Hash()}";

        [Test]
        public void InputReceivedBeforeTheChange_DoesNothingAfterIt(
            [Values("はじめから", "あそびかた", "あそびかたの中", "相棒えらび", "メニュー", "一時停止")] string place,
            [Values("決定", "決離決", "決下戻定", "決消", "決下戻下戻定", "決定定定")] string keys, [Values] bool frame)
        {
            string Play(string sent)
            {
                var f = At(place, out var save, out var records);
                var before = State(f);
                Send(f, sent);
                if (frame) { f.UpdateFrame(0); }
                else { f.FlushIntents(); }
                Assert.That(State(f), Is.Not.EqualTo(before), "1 つ目は当たる");
                return $"{State(f)} {save.WriteCalls} {records.WriteCalls}";
            }

            Assert.That(Play(keys), Is.EqualTo(Play("決")));
        }

        [Test]
        public void StarterIsChosenOnlyAfterSeeingTheList()
        {
            var f = At("はじめから", out _, out _);
            Send(f, "決定決");
            f.FlushIntents();
            Assert.That((f.Screen, f.World!.Roster.Party.Count), Is.EqualTo((FlowScreen.StarterPick, 0)));
            Send(f, "下戻決");
            f.FlushIntents();
            Assert.That((f.Screen, f.World.Roster.Party.Count, f.World.Roster.Party[0].Species.Index), Is.EqualTo((FlowScreen.Field, 1, f.Data.Rules.Starters[1].Index)), "見た後なら、待たずに選べる");
        }

        /// <summary>同じ会話の文送りは、これまでどおり同じフレームに続けて効く。閉じた後の残りでは、話しかけもメニューも開かない。</summary>
        [Test]
        public void DialogueStillAdvancesOnePerPress([Values("決", "決定", "決定決", "決定消", "決定決定")] string keys)
        {
            var f = At("会話", out _, out _);
            var first = f.Dialogue;
            Send(f, keys);
            f.FlushIntents();
            if (keys.Length == 1) { Assert.That((f.InDialogue, f.Dialogue != first), Is.EqualTo((true, true))); }
            else { Assert.That((f.Screen, f.InDialogue), Is.EqualTo((FlowScreen.Field, false))); }
        }

        /// <summary>「つづきから」に失敗して項目が作り直されたら、続く決定で「はじめから」を選ばない。</summary>
        [Test]
        public void FailedContinue_DoesNotStartANewAdventure([Values("決定", "決離決", "決定定")] string keys, [Values("壊れた", "消えた", "読めない", "例外")] string now)
        {
            var save = new ProbeStore(SaveSteps.Adventure(3));
            var f = SaveSteps.NewFlow(save, new ProbeStore());
            f.StepTicks(KeeperFlow.GuardTicks);
            SaveSteps.MoveTo(f, "つづきから");
            save.Content = now == "壊れた" ? SaveSteps.BrokenSave : now == "消えた" ? null : save.Content;
            save.ReadFailure = now == "読めない" ? "ロックされています" : null;
            save.ReadThrows = now == "例外";
            Send(f, keys);
            if (now == "例外") { Assert.That(Assert.Throws<NotSupportedException>(f.FlushIntents), Is.SameAs(save.LastInjected)); }
            else { f.FlushIntents(); }
            Assert.That((f.Screen, f.World == null), Is.EqualTo((FlowScreen.Title, true)));
        }

        /// <summary>替わった画面でも解放は必ず反映し、離した方向へ歩き続けない。</summary>
        [Test]
        public void ReleasesAreAlwaysApplied()
        {
            var f = At("フィールド", out _, out _);
            Send(f, "下");
            f.FlushIntents();
            Assert.That(f.HeldDirection, Is.EqualTo(Direction.Down));
            f.StepTicks(40);
            Send(f, "消戻");
            f.FlushIntents();
            Assert.That((f.Screen, f.HeldDirection), Is.EqualTo((FlowScreen.FieldMenu, (Direction?)null)));
            Send(f, "下消");
            f.FlushIntents();
            Assert.That((f.Screen, f.HeldDirection), Is.EqualTo((FlowScreen.Field, (Direction?)Direction.Down)));
            Send(f, "消");
            Send(f, "戻");
            f.FlushIntents();
            Assert.That(f.HeldDirection, Is.Null);
        }

        /// <summary>フィールドへ戻る操作と同じフレームに押して離した方向も、離したものとして扱う（歩き続けない）。</summary>
        [Test]
        public void DirectionReleasedInTheSameFrameAsLeavingAMenu_DoesNotStick()
        {
            var f = At("メニュー", out _, out _);
            Send(f, "消下戻");
            f.FlushIntents();
            Assert.That((f.Screen, f.HeldDirection), Is.EqualTo((FlowScreen.Field, (Direction?)null)));
            f.StepTicks(120);
            var at = (f.World!.Explorer.X, f.World.Explorer.Y);
            f.StepTicks(120);
            Assert.That((f.World.Explorer.X, f.World.Explorer.Y), Is.EqualTo(at));
        }

        [Test]
        public void DirectionWalksAfterLeavingAMenu()
        {
            var f = At("メニュー", out _, out _);
            Send(f, "消下");
            f.FlushIntents();
            Assert.That((f.Screen, f.HeldDirection), Is.EqualTo((FlowScreen.Field, (Direction?)Direction.Down)));
        }

        /// <summary>次のフレームまで残した入力も、受け取った時の画面で決める。</summary>
        [Test]
        public void SplittingTheFrame_JudgesByWhenItWasReceived()
        {
            var one = At("はじめから", out _, out _);
            Send(one, "決定");
            one.UpdateFrame(1.0 / 60);
            one.UpdateFrame(1.0 / 60);
            Assert.That(one.Screen, Is.EqualTo(FlowScreen.StarterPick));

            var two = At("はじめから", out _, out _);
            Send(two, "決");
            two.UpdateFrame(1.0 / 60);
            Send(two, "定");
            two.UpdateFrame(1.0 / 60);
            Assert.That(two.Screen, Is.EqualTo(FlowScreen.Field), "替わった画面で受け取った決定は当てる");
        }

        [Test]
        public void PauseIsNotReleasedByOldInput()
        {
            var f = At("フィールド", out _, out _);
            Send(f, "止決消");
            f.FlushIntents();
            Assert.That((f.IsPaused, f.Screen), Is.EqualTo((true, FlowScreen.Field)));
            Send(f, "止止");
            f.FlushIntents();
            Assert.That(f.IsPaused, Is.True, "一時停止の切り替えは続けて効く");
            Send(f, "決定消");
            f.FlushIntents();
            Assert.That((f.IsPaused, f.Screen, f.InDialogue), Is.EqualTo((false, FlowScreen.Field, false)));
        }

        [Test]
        public void FocusLossDropsWhatWasReceived()
        {
            var f = At("はじめから", out _, out _);
            Send(f, "決定");
            f.OnFocusChanged(false);
            f.UpdateFrame(0);
            f.OnFocusChanged(true);
            f.UpdateFrame(0);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Title));
            Send(f, "決定");
            f.UpdateFrame(0);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.StarterPick));
        }

        /// <summary>保存の例外で終わったフレームの入力は、そのフレームで全て処理する。次のフレームへ残らず、失敗を値で返したときと同じ所にいる。</summary>
        [Test]
        public void ExceptionWhileSaving_LeavesNothingForTheNextFrame([Values("", "決", "定", "消", "下決", "離消", "止", "下戻決")] string left)
        {
            string Play(bool throws)
            {
                var save = new ProbeStore();
                var f = SaveSteps.AtCenter(save);
                SaveSteps.MoveTo(f, SaveSteps.SaveItem);
                f.StepTicks(KeeperFlow.GuardTicks);
                if (throws) { save.WriteThrows = true; }
                else { save.WriteFailure = SaveSteps.Full; }
                Send(f, "決離" + left);
                if (throws) { Assert.That(Assert.Throws<NotSupportedException>(() => f.UpdateFrame(0)), Is.SameAs(save.LastInjected)); }
                else { f.UpdateFrame(0); }
                Assert.That(save.WriteCalls, Is.EqualTo(1));
                var state = $"{f.Screen} {f.IsPaused} {f.Cursor} {f.InDialogue} {f.HeldDirection} {f.World!.Hash()}";
                (save.WriteThrows, save.WriteFailure) = (false, null);
                f.UpdateFrame(0);
                Assert.That(($"{f.Screen} {f.IsPaused} {f.Cursor} {f.InDialogue} {f.HeldDirection} {f.World.Hash()}", save.WriteCalls), Is.EqualTo((state, 1)), "次のフレームには何も残らない");
                return state;
            }

            Assert.That(Play(true), Is.EqualTo(Play(false)));
        }
    }
}
