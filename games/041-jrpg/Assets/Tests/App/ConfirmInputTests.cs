using System;
using Game.Core;
using NUnit.Framework;
using SaveText.TestSupport;

namespace Game.App.Tests
{
    /// <summary>上書きの確認の前後の入力：確認が開く・閉じる前に受け取った決定と方向で、替わった後の項目を選ばない。</summary>
    public sealed class ConfirmInputTests
    {
        private double _now;

        /// <summary>壊れたセーブがあり、教会のメニューで「いのる」にカーソルがある所。</summary>
        private QuestFlow BeforeAsking(out ProbeStore store)
        {
            store = new ProbeStore(SaveSteps.Broken);
            var f = SaveSteps.AtChurch(store);
            _now = 1;
            f.UpdateFrame(_now, 0);
            f.StepTicks(QuestFlow.GuardTicks);
            return f;
        }

        /// <summary>時刻付きの入力として積む。同じ時刻（同じ Tick）か、少しずつずらす。</summary>
        private void Queue(QuestFlow f, string keys, double gap = 0)
        {
            var at = _now;
            foreach (var key in keys)
            {
                at += gap;
                f.EnqueueIntent(key switch
                {
                    '決' => new Intent(InputButton.Confirm, 0, pressed: true, at),
                    '定' => new Intent(InputButton.Confirm, 1, pressed: true, at),
                    '離' => new Intent(InputButton.Confirm, 0, pressed: false, at),
                    '放' => new Intent(InputButton.Confirm, 1, pressed: false, at),
                    '下' => new Intent(InputButton.Down, 0, pressed: true, at),
                    'Ｓ' => new Intent(InputButton.Down, 1, pressed: true, at),
                    '戻' => new Intent(InputButton.Down, 0, pressed: false, at),
                    '上' => new Intent(InputButton.Up, 0, pressed: true, at),
                    '右' => new Intent(InputButton.Right, 0, pressed: true, at),
                    '消' => new Intent(InputButton.Cancel, 0, pressed: true, at),
                    _ => throw new ArgumentException(key.ToString()),
                });
            }
        }

        private void Frame(QuestFlow f)
        {
            _now += 1.0 / 60;
            f.UpdateFrame(_now, 1.0 / 60);
        }

        private static void AssertAsking(QuestFlow f, ProbeStore store)
        {
            SaveSteps.AssertStillAsking(f, store, SaveSteps.Broken);
            Assert.That(f.OverwriteCursor, Is.Zero, "確認を読むまで、既定の「やめる」のまま残る");
        }

        [Test]
        public void InputReceivedBeforeTheQuestion_NeverOverwrites(
            [Values("決離決", "決定", "決下定", "決離下戻決離", "決上定", "決右定", "決下Ｓ定", "決下戻下戻下決離決")] string keys, [Values(0, 0.001)] double gap)
        {
            var f = BeforeAsking(out var store);
            Queue(f, keys, gap);
            Frame(f);
            Frame(f);
            AssertAsking(f, store);

            // 前の入力の方向は、その後の決定も通さない
            Queue(f, "離放");
            Queue(f, "決離");
            Frame(f);
            AssertAsking(f, store);

            // 開いた後の方向なら、すぐ選び直して決められる
            Queue(f, "戻下");
            Queue(f, "決");
            Frame(f);
            Assert.That((store.WriteCalls, f.ChurchMode, f.AudioCues.Save), Is.EqualTo((1, ChurchSubMode.Root, 1)));
        }

        [Test]
        public void CancelReceivedWithTheOpening_StillWorks([Values("決消", "決下消", "決離決消")] string keys)
        {
            var f = BeforeAsking(out var store);
            Queue(f, keys);
            Frame(f);
            Assert.That((f.Screen, f.ChurchMode, f.ChurchRootCursor), Is.EqualTo((QuestScreen.Church, ChurchSubMode.Root, 0)));
            Assert.That((store.WriteCalls, f.AudioCues.Cancel), Is.EqualTo((0, 1)));
        }

        /// <summary>方向キー・決定キーを押したまま確認を開き、押したままでも、離して別のキーを連打しても、選ばれない。</summary>
        [Test]
        public void KeysHeldWhileOpening_DoNotChoose()
        {
            var f = BeforeAsking(out var store);
            Queue(f, "右下上");
            Frame(f);
            while (f.ChurchRootCursor != 0) { f.TapButton(InputButton.Left); }
            Queue(f, "決");
            Frame(f);
            AssertAsking(f, store);
            f.StepTicks(QuestFlow.GuardTicks - 2);
            for (var i = 0; i < 10; i++) { f.TapButton(InputButton.Confirm, keySlot: 1); }
            f.StepTicks(300);
            AssertAsking(f, store);
        }

        [Test]
        public void GuardEndsExactlyOnTime_AndMashingDoesNotExtendIt()
        {
            var f = BeforeAsking(out var store);
            f.TapButton(InputButton.Confirm);
            for (var i = 0; i < QuestFlow.GuardTicks - 1; i++)
            {
                f.StepTicks(1);
                f.TapButton(InputButton.Confirm);
            }

            AssertAsking(f, store);
            f.StepTicks(1);
            f.TapButton(InputButton.Confirm);
            Assert.That((f.ChurchMode, store.WriteCalls), Is.EqualTo((ChurchSubMode.Root, 0)), "既定のやめる");

            // 閉じた直後の連打で、また開かない
            for (var i = 0; i < QuestFlow.GuardTicks - 1; i++)
            {
                f.StepTicks(1);
                f.TapButton(InputButton.Confirm);
            }

            Assert.That(f.ChurchMode, Is.EqualTo(ChurchSubMode.Root));
            f.StepTicks(1);
            f.TapButton(InputButton.Confirm);
            AssertAsking(f, store);
        }

        /// <summary>確認の決定・取り消しと同じフレームに届いた連打で、もう一度祈らず、蘇生も退出もしない。</summary>
        [Test]
        public void InputReceivedBeforeTheQuestionCloses_DoesNothingAfterIt([Values("決離決離決", "決下定", "決上離定", "消決", "消下決")] string keys, [Values] bool agree)
        {
            var f = BeforeAsking(out var store);
            f.World!.Party[1].TakeDamage(10_000);
            f.World.AddGold(500);
            SaveSteps.Ask(f);
            f.StepTicks(QuestFlow.GuardTicks);
            if (agree)
            {
                f.SendButton(InputButton.Down, pressed: true, keySlot: 5);
                f.SendButton(InputButton.Down, pressed: false, keySlot: 5);
            }

            var gold = f.World.Gold;
            Queue(f, keys);
            Frame(f);
            Assert.That((f.Screen, f.ChurchMode, f.ChurchRootCursor), Is.EqualTo((QuestScreen.Church, ChurchSubMode.Root, 0)));
            Assert.That((store.WriteCalls, f.World.Gold, f.World.Party[1].IsAlive), Is.EqualTo((agree && keys[0] == '決' ? 1 : 0, gold, false)));
        }

        /// <summary>捨てるのは教会のメニューの操作だけ。同じ列でフィールドまで戻った後の方向は、歩く。</summary>
        [Test]
        public void DirectionReceivedAfterLeavingToTheField_Walks()
        {
            var f = BeforeAsking(out _);
            SaveSteps.Ask(f);
            f.EnqueueIntent(new Intent(InputButton.Cancel, 0, pressed: true, _now));
            f.EnqueueIntent(new Intent(InputButton.Cancel, 0, pressed: false, _now));
            f.EnqueueIntent(new Intent(InputButton.Cancel, 0, pressed: true, _now));
            Queue(f, "下");
            Frame(f);
            f.StepTicks(30);
            Assert.That((f.Screen, f.World!.Explorer.TotalSteps > 0), Is.EqualTo((QuestScreen.Field, true)));
        }

        [Test]
        public void FocusLossDropsQueuedInput_AndKeepsTheQuestion()
        {
            var f = BeforeAsking(out var store);
            SaveSteps.Ask(f);
            f.StepTicks(QuestFlow.GuardTicks);
            f.SendButton(InputButton.Down, pressed: true);
            Queue(f, "決");
            f.OnFocusChanged(false);
            f.TapButton(InputButton.Confirm);
            Queue(f, "決");
            Frame(f);
            f.OnFocusChanged(true);
            Frame(f);
            SaveSteps.AssertStillAsking(f, store, SaveSteps.Broken);
            Assert.That(f.OverwriteCursor, Is.EqualTo(1), "選んだ項目は残る");
            f.StepTicks(100);
            Assert.That(f.OverwriteCursor, Is.EqualTo(1), "押したままだった方向は効かない");
        }

        /// <summary>読めないセーブのまま「あそびかた」を決定で閉じると、読み直してカーソルが先頭へ戻る。閉じた連打では、復旧していても、まだ読めなくても、何も始めない。</summary>
        [Test]
        public void MashingConfirmOutOfHowTo_StartsNothing([Values("復旧", "まだ読めない", "例外", "壊れた")] string now, [Values] bool direction)
        {
            var store = new ProbeStore(SaveSteps.Adventure(7)) { ReadFailure = SaveSteps.Locked };
            var f = SaveSteps.NewFlow(store);
            SaveSteps.Start(f, TitleOptionKind.HowTo);
            store.ReadFailure = now == "まだ読めない" ? SaveSteps.Locked : null;
            store.ReadThrows = now == "例外";
            if (now == "壊れた") { store.Content = SaveSteps.Broken; }
            f.UpdateFrame(_now, 0);
            Queue(f, "決離決離");
            if (now == "例外") { Assert.That(Assert.Throws<NotSupportedException>(() => Frame(f)), Is.SameAs(store.LastInjected)); }
            else { Frame(f); }

            var first = now == "復旧" ? TitleOptionKind.Continue : TitleOptionKind.NewGame;
            void AssertTitle() => Assert.That((f.Screen, f.World == null, f.TitleOptions[f.TitleCursor]), Is.EqualTo((QuestScreen.Title, true, first)));
            AssertTitle();
            var reads = store.ReadCalls;
            for (var i = 0; i < 10; i++)
            {
                Queue(f, "決離定放");
                Frame(f);
                AssertTitle();
            }

            Assert.That(store.ReadCalls, Is.EqualTo(reads));
            if (direction)
            {
                // 方向キーで選び直せば、すぐ決められる
                f.TapButton(InputButton.Down);
                f.TapButton(InputButton.Up);
            }
            else
            {
                f.StepTicks(QuestFlow.GuardTicks);
            }

            store.ReadThrows = false;
            f.TapButton(InputButton.Confirm);
            Assert.That((f.Screen, f.World != null, store.WriteCalls), Is.EqualTo((QuestScreen.Field, true, 0)));
        }

        /// <summary>同じ時刻の入力が何件あっても、受け取った順に当てる（件数が多いと、安定でない並べ替えは順を入れ替える）。</summary>
        [Test]
        public void ManyInputsAtTheSameTime_KeepTheirOrder_AndNeverOverwrite([Values(3, 9, 30)] int laps, [Values] bool frame)
        {
            var f = BeforeAsking(out var store);
            for (var i = 0; i < laps; i++) { Queue(f, "下戻"); }
            Queue(f, "決離下戻定放");
            if (frame) { Frame(f); }
            else { f.FlushPendingIntents(); }

            AssertAsking(f, store);
            f.StepTicks(300);
            Assert.That(f.OverwriteCursor, Is.Zero, "全て離しているので、押し続けの移動もない");
        }

        /// <summary>同じ時刻に届いた長い列は、同じ順で少しずつ後に届いた列（並べ替えの順が 1 通りに決まる）と同じ結果になる。</summary>
        [Test]
        public void SameTimeSequencesMatchStrictlyOrderedOnes([Range(1, 20)] int seed)
        {
            const string keys = "決定離放下Ｓ戻上右消";
            var state = (uint)seed * 2654435769u;
            var list = new char[17 + (seed * 3)];
            for (var i = 0; i < list.Length; i++)
            {
                state = (state * 1664525u) + 1013904223u;
                list[i] = keys[(int)((state >> 16) % (uint)keys.Length)];
            }

            string Play(double gap)
            {
                var f = BeforeAsking(out var store);
                f.UpdateFrame(_now += 0.5 / 60, 0);
                Queue(f, new string(list), gap);
                f.FlushPendingIntents();
                f.StepTicks(60); // 押したままのキーの違いも、繰り返しの移動に出る
                return $"{f.Screen} {f.ChurchMode} {f.ChurchRootCursor} {f.OverwriteCursor} {f.World!.Hash()} {store.WriteCalls} {f.AudioCues.Confirm} {f.AudioCues.Cancel} {f.AudioCues.CursorMove}";
            }

            Assert.That(Play(0), Is.EqualTo(Play(1e-7)), new string(list));
        }

        /// <summary>時刻が前後して届いた入力は時刻の順に、同じ時刻のものは受け取った順に当てる。</summary>
        [Test]
        public void LateArrivalsAreAppliedByTime()
        {
            var f = BeforeAsking(out var store);
            Queue(f, "決離", gap: 0.002);
            Queue(f, "下戻", gap: 0.0001);
            Frame(f);
            Assert.That((f.ChurchMode, f.ChurchRootCursor, store.WriteCalls), Is.EqualTo((ChurchSubMode.Root, 1, 0)), "先に下へ動いてから決めるので、「いのる」ではない");
        }

        [Test]
        public void EachOperationSoundsOnce()
        {
            var f = BeforeAsking(out _);
            var c = f.AudioCues;
            var before = (c.Confirm, c.Cancel, c.Reject, c.Save);
            f.TapButton(InputButton.Confirm);
            Assert.That((c.Confirm, c.Cancel, c.Reject, c.Save), Is.EqualTo((before.Confirm + 1, before.Cancel, before.Reject, before.Save)), "開く");
            SaveSteps.Key(f, InputButton.Cancel);
            Assert.That((c.Confirm, c.Cancel, c.Reject, c.Save), Is.EqualTo((before.Confirm + 1, before.Cancel + 1, before.Reject, before.Save)), "やめる");
            SaveSteps.Ask(f);
            SaveSteps.Agree(f);
            f.StepTicks(100);
            Assert.That((c.Confirm, c.Cancel, c.Reject, c.Save), Is.EqualTo((before.Confirm + 2, before.Cancel + 1, before.Reject, before.Save + 1)), "上書きする");
        }

        [Test]
        public void AutopilotNeverAgreesToOverwrite()
        {
            var f = BeforeAsking(out var store);
            SaveSteps.Ask(f);
            f.TapButton(InputButton.Down);
            Autopilot.Step(f);
            SaveSteps.AssertNotSaved(f, store, SaveSteps.Broken);
        }

        [Test]
        public void LateChurchInput([Values(0, 28, 29, 30, 31, 40)] int wait,
            [Values("old", "new", "none")] string direction, [Values(true, false)] bool oldDecision,
            [Values(true, false)] bool split)
        {
            var flow = BeforeAsking(out var store);
            void Send(InputButton button, double time)
            {
                flow.EnqueueIntent(new Intent(button, 0, true, time));
                flow.EnqueueIntent(new Intent(button, 0, false, time));
            }

            flow.UpdateFrame(10, 0);
            Send(InputButton.Confirm, 10);
            flow.UpdateFrame(10, 0);
            AssertAsking(flow, store);
            flow.StepTicks(wait);
            if (direction != "none") { Send(InputButton.Down, direction == "old" ? 1 : 10); }
            if (split) { flow.UpdateFrame(10, 0); }
            Send(InputButton.Confirm, oldDecision ? 1 : 10);
            flow.UpdateFrame(10, 0);
            var approved = direction == "new" && !oldDecision;
            Assert.That(store.WriteCalls, Is.EqualTo(approved ? 1 : 0));
            var waiting = oldDecision || (direction != "new" && wait < QuestFlow.GuardTicks);
            Assert.That(flow.ChurchMode, Is.EqualTo(waiting ? ChurchSubMode.OverwriteConfirm : ChurchSubMode.Root));
            if (waiting) { Assert.That(flow.OverwriteCursor, Is.EqualTo(direction == "new" ? 1 : 0)); }
            if (!approved) { Assert.That(store.Content, Is.EqualTo(SaveSteps.Broken)); }
        }

        [Test]
        public void LateHoldCannotRepeatInReopenedChurch([Values(-1, 0, 1)] int offset, [Values] bool manual)
        {
            var flow = BeforeAsking(out var store);
            flow.UpdateFrame(10, 0);
            flow.TapButton(InputButton.Confirm);
            flow.TapButton(InputButton.Cancel);
            flow.StepTicks(40);
            if (manual)
            {
                flow.EnqueueIntent(new Intent(InputButton.Confirm, 0, true, 11));
                flow.EnqueueIntent(new Intent(InputButton.Confirm, 0, false, 11));
                flow.FlushPendingIntents();
            }
            else
            {
                flow.UpdateFrame(11, 0);
                flow.TapButton(InputButton.Confirm);
            }

            AssertAsking(flow, store);
            flow.EnqueueIntent(new Intent(InputButton.Down, 1, true, 11 + (offset * 0.0001)));
            flow.UpdateFrame(11.01, 0);
            Assert.That(flow.OverwriteCursor, Is.EqualTo(offset < 0 ? 0 : 1));
            if (offset < 0)
            {
                for (var i = 0; i < 50; i++)
                {
                    flow.StepTicks(1);
                    Assert.That(flow.OverwriteCursor, Is.Zero);
                }
            }

            flow.EnqueueIntent(new Intent(InputButton.Down, 1, false, 1));
            flow.UpdateFrame(11.02, 0);
            flow.TapButton(InputButton.Down);
            Assert.That(flow.OverwriteCursor, Is.EqualTo(offset < 0 ? 1 : 0));
        }

        [Test]
        public void LatePressBeforeHudOrFocus([Values(false, true)] bool restore)
        {
            var flow = BeforeAsking(out _);
            void Tap(InputButton button, double time)
            {
                flow.EnqueueIntent(new Intent(button, 1, true, time));
                flow.EnqueueIntent(new Intent(button, 1, false, time));
                flow.UpdateFrame(Math.Max(10, time), 0);
            }

            Tap(InputButton.Confirm, 10);
            flow.MarkConfirmationDrawn(11);
            if (restore)
            {
                flow.OnFocusChanged(false, 11.1);
                flow.OnFocusChanged(true, 12);
                flow.OnFocusChanged(true, 13);
            }

            flow.MarkConfirmationDrawn(14);
            var boundary = restore ? 12 : 11;
            Tap(InputButton.Down, boundary - 0.001);
            Assert.That(flow.OverwriteCursor, Is.Zero);
            Tap(InputButton.Down, boundary);
            Assert.That(flow.OverwriteCursor, Is.EqualTo(1));
        }
    }
}
