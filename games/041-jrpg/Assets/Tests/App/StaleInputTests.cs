using System;
using Game.Core;
using NUnit.Framework;
using SaveText.TestSupport;

namespace Game.App.Tests
{
    /// <summary>F24：画面・メニューが替わる前に受け取ったキーで、替わった後の項目を選ばない。同じメニューで続ける操作・歩き・キーの解放は捨てない。</summary>
    public sealed class StaleInputTests
    {
        private double _now;

        private QuestFlow At(string place, out ProbeStore store)
        {
            store = new ProbeStore();
            QuestFlow f;
            switch (place)
            {
                case "あそびかた":
                    f = SaveSteps.NewFlow(store);
                    SaveSteps.Start(f, TitleOptionKind.HowTo);
                    break;
                case "教会":
                case "蘇生":
                    f = SaveSteps.AtChurch(store);
                    f.World!.Party[1].TakeDamage(10_000);
                    f.World.AddGold(5000);
                    if (place == "蘇生") { f.TapButton(InputButton.Down); }
                    break;
                case "教会の外":
                    f = SaveSteps.AtChurch(store);
                    f.TapButton(InputButton.Cancel);
                    Assert.That(f.Screen, Is.EqualTo(QuestScreen.Field));
                    break;
                default:
                    f = SaveSteps.NewFlow(store);
                    f.StartNewGameWithSeed(7);
                    if (place != "フィールド") { f.TapButton(InputButton.Menu); }
                    if (place == "一時停止") { f.TapButton(InputButton.Pause); }
                    break;
            }

            f.StepTicks(QuestFlow.GuardTicks);
            _now = 1;
            f.UpdateFrame(_now, 0);
            return f;
        }

        private void Queue(QuestFlow f, string keys, double gap = 0)
        {
            var at = _now;
            foreach (var key in keys)
            {
                at += gap;
                var (button, slot, pressed) = key switch
                {
                    '決' => (InputButton.Confirm, 0, true),
                    '定' => (InputButton.Confirm, 1, true),
                    '離' => (InputButton.Confirm, 0, false),
                    '放' => (InputButton.Confirm, 1, false),
                    '下' => (InputButton.Down, 0, true),
                    '戻' => (InputButton.Down, 0, false),
                    '消' => (InputButton.Cancel, 0, true),
                    '去' => (InputButton.Cancel, 0, false),
                    '開' => (InputButton.Menu, 0, true),
                    '止' => (InputButton.Pause, 0, true),
                    '動' => (InputButton.Pause, 0, false),
                    _ => throw new ArgumentException(key.ToString()),
                };
                f.EnqueueIntent(new Intent(button, slot, pressed, at));
            }
        }

        private void Frame(QuestFlow f)
        {
            _now += 1.0 / 60;
            f.UpdateFrame(_now, 1.0 / 60);
        }

        private static string State(QuestFlow f) =>
            $"{f.Screen} {f.IsPaused} {f.PauseCursor} {f.TitleCursor} {f.CampMode} {f.CampRootCursor} {f.CampMemberCursor} {f.CampSubCursor} {f.ChurchMode} {f.ChurchRootCursor} {f.ChurchTargetCursor} {f.World?.Hash()} {f.World?.Gold}";

        /// <summary>1 つ目で画面・メニューが替わったら、同じフレームの残りは当たらない。1 つ目だけを送ったのと同じ所にいる。</summary>
        [Test]
        public void InputReceivedBeforeTheChange_DoesNothingAfterIt(
            [Values("あそびかた", "教会の外", "蘇生", "メニュー", "一時停止")] string place,
            [Values("決離決離", "決離定放", "決離下戻定放", "決離下戻下戻定放")] string keys, [Values(0, 0.0001)] double gap)
        {
            string Play(string sent)
            {
                var f = At(place, out var store);
                var before = State(f);
                Queue(f, sent, gap);
                Frame(f);
                Assert.That(State(f), Is.Not.EqualTo(before), "1 つ目は当たる");
                return $"{State(f)} {store.WriteCalls}";
            }

            Assert.That(Play(keys), Is.EqualTo(Play("決離")));
        }

        /// <summary>教会へ入る決定と一緒に届いた取り消し・メニューで、開いた教会を見ないまま閉じない。</summary>
        [Test]
        public void CancelReceivedWithTheEntrance_DoesNotCloseTheChurch([Values("決消", "決離消去", "決下消", "決開", "決消去消")] string keys)
        {
            var f = At("教会の外", out _);
            Queue(f, keys);
            Frame(f);
            Assert.That((f.Screen, f.ChurchMode), Is.EqualTo((QuestScreen.Church, ChurchSubMode.Root)));

            // 開いた後に押し直せば、待たずに閉じられる
            Queue(f, "去消");
            Frame(f);
            Assert.That(f.Screen, Is.EqualTo(QuestScreen.Field));
        }

        /// <summary>同じ画面の中の取り消しは、意味が変わらない（1 段ずつ戻る）ので続けて効く。</summary>
        [Test]
        public void CancelStepsBackThroughTheSameScreen()
        {
            var f = At("メニュー", out _);
            f.TapButton(InputButton.Confirm);
            Assert.That(f.CampMode, Is.Not.EqualTo(CampSubMode.Root));
            Queue(f, "消去消去消去");
            Frame(f);
            Assert.That(f.Screen, Is.EqualTo(QuestScreen.Field), "閉じたら、残りの取り消しでは開き直さない");
        }

        /// <summary>次のフレームまで残した入力も、受け取った時のメニューで決める。フレームの分け方で結果は変わらない。</summary>
        [Test]
        public void SplittingTheFrameAfterReceiving_ChangesNothing([Values("決離定放", "決離消去", "決離下戻定放")] string keys, [Values(1, 2, 5)] int frames)
        {
            var one = At("教会の外", out _);
            Queue(one, keys, gap: 0.004);
            _now += 0.05;
            one.UpdateFrame(_now, 0.05);

            var many = At("教会の外", out _);
            Queue(many, keys, gap: 0.004);
            for (var i = 0; i < frames; i++)
            {
                _now += 0.05 / frames;
                many.UpdateFrame(_now, 0.05 / frames);
            }

            Assert.That((many.Screen, many.ChurchMode, many.ChurchRootCursor), Is.EqualTo((one.Screen, one.ChurchMode, one.ChurchRootCursor)));
            Assert.That((one.Screen, one.ChurchMode), Is.EqualTo((QuestScreen.Church, ChurchSubMode.Root)));
        }

        /// <summary>替わった画面でも解放は必ず反映する：離したキーは押しっぱなしにならず、押し直しが効く。</summary>
        [Test]
        public void ReleasesAreAlwaysApplied([Values(true, false)] bool sameFrame)
        {
            var f = At("教会の外", out _);
            f.World!.Party[1].TakeDamage(10_000);
            Queue(f, "決定");
            if (!sameFrame) { Frame(f); }
            Queue(f, "離放");
            Frame(f);
            Assert.That(f.ChurchRootCursor, Is.Zero);
            f.StepTicks(QuestFlow.GuardTicks);
            Queue(f, "下戻");
            Frame(f);
            f.StepTicks(120);
            Assert.That(f.ChurchRootCursor, Is.EqualTo(1), "離した方向は繰り返さない");
            Queue(f, "決");
            Frame(f);
            Assert.That(f.ChurchMode, Is.EqualTo(ChurchSubMode.ReviveTarget), "押し直した決定は効く");
        }

        /// <summary>メニューを閉じた後に届いていた方向は歩き、閉じた決定の残りでは話しかけない。</summary>
        [Test]
        public void DirectionWalksAfterLeavingAMenu_ButConfirmDoesNotTalk()
        {
            var f = At("教会", out _);
            Queue(f, "消決");
            Frame(f);
            Assert.That(f.Screen, Is.EqualTo(QuestScreen.Field), "目の前の教会へ入り直さない");

            f = At("教会", out _);
            var steps = f.World!.Explorer.TotalSteps;
            Queue(f, "消下");
            Frame(f);
            f.StepTicks(40);
            Assert.That((f.Screen, f.World.Explorer.TotalSteps > steps), Is.EqualTo((QuestScreen.Field, true)));
        }

        /// <summary>一時停止を開く前・開いた直後に受け取った決定で、冒険をやめてタイトルへ戻らない。一時停止の切り替えは続けて効く。</summary>
        [Test]
        public void PauseMenuIsNeverPassedByOldInput([Values("止下戻決", "止下決", "止決", "止消")] string keys)
        {
            var f = At("フィールド", out _);
            Queue(f, keys);
            Frame(f);
            Assert.That((f.IsPaused, f.PauseCursor, f.Screen, f.World != null), Is.EqualTo((true, 0, QuestScreen.Field, true)));
            Queue(f, "動止動止動");
            Frame(f);
            Assert.That(f.IsPaused, Is.True, "解いて、もう一度止めた");
        }

        [Test]
        public void FocusLossDropsWhatWasReceived()
        {
            var f = At("教会の外", out _);
            Queue(f, "決定消");
            f.OnFocusChanged(false);
            Queue(f, "決");
            Frame(f);
            f.OnFocusChanged(true);
            Frame(f);
            Assert.That((f.Screen, f.IsPaused), Is.EqualTo((QuestScreen.Field, true)));
            Queue(f, "決離定");
            Frame(f);
            Assert.That((f.Screen, f.IsPaused), Is.EqualTo((QuestScreen.Field, false)), "再開の決定で、そのまま入らない");
        }

        /// <summary>戦闘の中の段は、これまでどおり同じフレームの決定・取り消しを受け付ける。</summary>
        [Test]
        public void BattleCommandsAreUnchanged()
        {
            string Play(bool together)
            {
                var f = At("フィールド", out _);
                while (f.Screen != QuestScreen.Battle) { Autopilot.Step(f); }
                f.StepTicks(600);
                foreach (var key in "決離決離決離下戻決離")
                {
                    Queue(f, key.ToString());
                    if (!together) { f.FlushPendingIntents(); }
                }

                f.FlushPendingIntents();
                f.StepTicks(5);
                return $"{f.Screen} {f.ActiveBattle!.Step} {f.World!.Hash()} {f.AudioCues.Confirm} {f.AudioCues.CursorMove}";
            }

            Assert.That(Play(together: true), Is.EqualTo(Play(together: false)));
        }

        /// <summary>保存の例外で終わったフレームの入力は、そのフレームで全て処理する。次のフレームへ残らず、失敗を値で返したときと同じ所にいる。</summary>
        [Test]
        public void ExceptionWhilePraying_LeavesNothingForTheNextFrame([Values("", "決", "定", "消", "下決", "離消", "止", "下戻決")] string left)
        {
            string Play(bool throws)
            {
                var f = At("教会", out var store);
                if (throws) { store.WriteThrows = true; }
                else { store.WriteFailure = SaveSteps.Full; }
                Queue(f, "決離" + left);
                _now += 1.0 / 60;
                if (throws)
                {
                    // 同じフレームに 2 回いのれば、2 つの例外をまとめて伝える（これまでどおり）
                    var error = Assert.Catch(() => f.UpdateFrame(_now, 1.0 / 60));
                    Assert.That(error is AggregateException all ? all.InnerExceptions[all.InnerExceptions.Count - 1] : error, Is.SameAs(store.LastInjected));
                }
                else { f.UpdateFrame(_now, 1.0 / 60); }
                var state = State(f);
                (store.WriteThrows, store.WriteFailure) = (false, null);
                var writes = store.WriteCalls;
                f.UpdateFrame(_now, 0);
                Assert.That((State(f), store.WriteCalls), Is.EqualTo((state, writes)), "次のフレームには何も残らない");
                return $"{state} {writes}";
            }

            Assert.That(Play(true), Is.EqualTo(Play(false)));
        }
    }
}
