using System;
using System.Linq;
using Game.Core;
using NUnit.Framework;
using SaveText.TestSupport;

namespace Game.App.Tests
{
    /// <summary>確認の画面と記録の操作の前後の入力：画面が変わる前に受け取った決定と方向で、変わった後の項目を選ばない。</summary>
    public sealed class ConfirmInputTests
    {
        private const string FromCenter = "冒険の上書き";
        private const string FromResult = "結果からの作り直し";
        private const string FromTitle = "タイトルからの作り直し";

        /// <summary>確認を開く項目にカーソルを合わせた所。<paramref name="store"/> は確認が守る方の保存先。</summary>
        private static KeeperFlow BeforeAsking(string from, out ProbeStore store)
        {
            KeeperFlow f;
            if (from == FromCenter)
            {
                store = new ProbeStore(SaveSteps.BrokenSave);
                f = SaveSteps.AtCenter(store);
                SaveSteps.MoveTo(f, SaveSteps.SaveItem);
            }
            else
            {
                store = new ProbeStore(SaveSteps.BrokenRecords);
                f = SaveSteps.NewFlow(records: store);
                SaveSteps.QuickClear(f);
                if (from == FromTitle) { SaveSteps.Choose(f, SaveSteps.ToTitle); }
                SaveSteps.MoveTo(f, SaveSteps.Remake);
            }

            f.StepTicks(KeeperFlow.GuardTicks);
            return f;
        }

        private static FlowScreen Asking(string from) => from == FromCenter ? FlowScreen.SaveOverwriteConfirm : FlowScreen.RecordConfirm;

        private static void Untouched(ProbeStore store, string from)
        {
            Assert.That((store.WriteCalls, store.DeleteCalls, store.Content),
                Is.EqualTo((0, 0, from == FromCenter ? SaveSteps.BrokenSave : SaveSteps.BrokenRecords)));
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
                    case 'Ｓ': f.Press(InputButton.Down, 1); break;
                    case '戻': f.Release(InputButton.Down, 0); break;
                    case '上': f.Press(InputButton.Up, 0); break;
                    case '右': f.Press(InputButton.Right, 0); break;
                    case '消': f.Press(InputButton.Cancel, 0); break;
                    default: throw new ArgumentException(key.ToString());
                }
            }
        }

        // ---- 確認を開く前に受け取った入力 ----

        [Test]
        public void InputQueuedBeforeTheQuestionOpens_NeverDestroys(
            [Values(FromCenter, FromResult, FromTitle)] string from,
            [Values("決下決", "決離下戻決離", "決上定", "決右定", "決下Ｓ定", "決下戻下戻下決定")] string keys,
            [Values] bool frame)
        {
            var f = BeforeAsking(from, out var store);
            Send(f, keys);
            if (frame) { f.UpdateFrame(1.0 / 60); }
            else { f.FlushIntents(); }
            Untouched(store, from);
            Assert.That((f.Screen, f.Cursor), Is.EqualTo((Asking(from), 0)), "確認を読むまで、既定の「やめる」のまま残る");

            // 前の入力の方向は、その後の決定も通さない。
            f.StepTicks(KeeperFlow.GuardTicks - 2);
            Send(f, "定");
            f.FlushIntents();
            Assert.That(f.Screen, Is.EqualTo(Asking(from)));

            // 開いた後の方向なら、キーを押したままでも別のキーで選び直せて、待たずに決められる。
            Send(f, "Ｓ定");
            f.FlushIntents();
            Assert.That((store.WriteCalls, f.Screen == Asking(from)), Is.EqualTo((1, false)));
        }

        /// <summary>方向キーを押したまま確認を開いても、カーソルは動かず、別のキーの決定も通らない。</summary>
        [Test]
        public void DirectionHeldWhileOpening_DoesNotChoose([Values(FromCenter, FromResult, FromTitle)] string from)
        {
            var f = BeforeAsking(from, out var store);
            var cursor = f.Cursor;
            Send(f, "下");
            f.FlushIntents();
            while (f.Cursor != cursor) { SaveSteps.Now(f, InputButton.Up); }
            f.StepTicks(KeeperFlow.GuardTicks);
            Send(f, "決定");
            f.FlushIntents();
            for (int i = 0; i < KeeperFlow.GuardTicks - 1; i++)
            {
                f.StepTicks(1);
                Send(f, i % 2 == 0 ? "決" : "定");
                f.FlushIntents();
            }

            Assert.That((f.Screen, f.Cursor), Is.EqualTo((Asking(from), 0)));
            Untouched(store, from);
        }

        [Test]
        public void CancelAndReleaseQueuedWithTheOpening_StillWork([Values(FromCenter, FromResult, FromTitle)] string from)
        {
            var f = BeforeAsking(from, out var store);
            Send(f, "決下消");
            f.FlushIntents();
            Assert.That(f.Screen, Is.EqualTo(from == FromCenter ? FlowScreen.CenterMenu : from == FromResult ? FlowScreen.Result : FlowScreen.Title));
            Send(f, "戻");
            f.FlushIntents();
            Assert.That(f.HeldDirection, Is.Null);
            Untouched(store, from);
        }

        /// <summary>捨てるのはメニューの操作だけ。同じ入力の列でフィールドまで戻った後の方向は、押したままなら歩く。</summary>
        [Test]
        public void DirectionQueuedAfterLeavingToTheField_Walks()
        {
            var f = BeforeAsking(FromCenter, out _);
            Send(f, "決");
            f.FlushIntents();
            Send(f, "消消下");
            f.FlushIntents();
            Assert.That((f.Screen, f.HeldDirection), Is.EqualTo((FlowScreen.Field, (Direction?)Direction.Down)));
        }

        // ---- 記録の操作の後 ----

        /// <summary>結果とタイトルで記録を操作した後、項目が替わった所へ決定の連打が漏れない。30 Tick 目からは効く。</summary>
        [Test]
        public void ConfirmAfterARecordAction_WaitsForTheGuard(
            [Values] bool title,
            [Values("再試行", "再試行の失敗", "再試行の例外", "作り直し", "作り直しの失敗", "作り直しの例外", "やめる", "Esc")] string action,
            [Values(0, 1, KeeperFlow.GuardTicks - 1, KeeperFlow.GuardTicks)] int wait)
        {
            var f = After(title, action, out _);
            var screen = f.Screen;
            var (confirms, notice) = (f.Cues.Confirm, f.ResultNotice);
            Assert.That(screen, Is.EqualTo(title ? FlowScreen.Title : FlowScreen.Result));
            f.StepTicks(wait);
            Quietly(() => SaveSteps.Now(f, InputButton.Confirm));
            Assert.That(f.Cues.Confirm - confirms, Is.EqualTo(wait < KeeperFlow.GuardTicks ? 0 : 1));
            if (wait >= KeeperFlow.GuardTicks) { return; }
            Assert.That((f.Screen, f.ResultNotice), Is.EqualTo((screen, notice)), "案内を読む前に別の画面へ移らない");

            // 押した後の方向キーは、これまでどおり待たずに選べる。
            SaveSteps.Now(f, InputButton.Down);
            Quietly(() => SaveSteps.Now(f, InputButton.Confirm));
            Assert.That(f.Cues.Confirm - confirms, Is.EqualTo(1));
        }

        /// <summary>同じ入力の列の「決定・下・決定」でも、保存できた案内を残す。</summary>
        [Test]
        public void InputQueuedWithASuccessfulRetry_DoesNotLeave([Values] bool title)
        {
            var records = new ProbeStore { WriteFailure = SaveSteps.Full };
            var f = SaveSteps.NewFlow(records: records);
            SaveSteps.QuickClear(f);
            if (title) { SaveSteps.Choose(f, SaveSteps.ToTitle); }
            SaveSteps.MoveTo(f, SaveSteps.Retry);
            f.StepTicks(KeeperFlow.GuardTicks);
            records.WriteFailure = null;
            Send(f, "決下定");
            f.FlushIntents();
            Assert.That((f.Screen, f.HasUnsavedRecords), Is.EqualTo((title ? FlowScreen.Title : FlowScreen.Result, false)));
            if (!title) { Assert.That(f.ResultNotice, Is.EqualTo("クリアの記録を 保存した")); }
        }

        private static KeeperFlow After(bool title, string action, out ProbeStore records)
        {
            var remake = !action.StartsWith("再試行", StringComparison.Ordinal);
            var store = records = new ProbeStore(remake ? SaveSteps.BrokenRecords : null) { WriteFailure = SaveSteps.Full };
            var f = SaveSteps.NewFlow(records: records);
            SaveSteps.QuickClear(f);
            if (title) { SaveSteps.Choose(f, SaveSteps.ToTitle); }
            if (remake)
            {
                SaveSteps.Choose(f, SaveSteps.Remake);
                SaveSteps.MoveTo(f, action is "やめる" or "Esc" ? SaveSteps.Cancel : SaveSteps.RemakeYes);
            }
            else
            {
                SaveSteps.MoveTo(f, SaveSteps.Retry);
            }

            if (!action.EndsWith("失敗", StringComparison.Ordinal)) { records.WriteFailure = null; }
            records.WriteThrows = action.EndsWith("例外", StringComparison.Ordinal);
            f.StepTicks(KeeperFlow.GuardTicks);
            Quietly(() => SaveSteps.Now(f, action == "Esc" ? InputButton.Cancel : InputButton.Confirm));
            Assert.That(f.HasUnsavedRecords, Is.EqualTo(action is not ("再試行" or "作り直し")));
            Assert.That(store.WriteCalls, Is.EqualTo(action is "やめる" or "Esc" ? 0 : remake ? 1 : 2));
            return f;
        }

        private static void Quietly(Action run)
        {
            try { run(); }
            catch (NotSupportedException) { }
        }

        // ---- タイトルの項目 ----

        /// <summary>つづきから・保存しなおす・つくりなおすの有無の全ての組で、どの項目も名前どおりに動く。</summary>
        [Test]
        public void EveryTitleItemDoesWhatItSays([Values] bool save, [Values] bool retry, [Values] bool remake)
        {
            var expected = new[]
            {
                (SaveSteps.NewGame, true), (SaveSteps.Continue, save), (SaveSteps.Retry, retry), (SaveSteps.Remake, remake), ("あそびかた", true),
            }.Where(x => x.Item2).Select(x => x.Item1).ToArray();
            foreach (var item in expected)
            {
                var records = new ProbeStore(remake ? SaveSteps.BrokenRecords : null) { WriteFailure = SaveSteps.Full };
                var f = SaveSteps.NewFlow(new ProbeStore(save ? SaveSteps.Adventure(77) : null), records);
                if (retry)
                {
                    SaveSteps.QuickClear(f);
                    SaveSteps.Choose(f, SaveSteps.ToTitle);
                }

                Assert.That(f.Items.Select(x => x.Label), Is.EqualTo(expected));
                var writes = records.WriteCalls;
                var reads = records.ReadCalls;
                SaveSteps.Choose(f, item);
                var screen = item switch
                {
                    SaveSteps.NewGame => FlowScreen.StarterPick,
                    SaveSteps.Continue => FlowScreen.Field,
                    SaveSteps.Retry => FlowScreen.Title,
                    SaveSteps.Remake => FlowScreen.RecordConfirm,
                    _ => FlowScreen.HowTo,
                };
                Assert.That(f.Screen, Is.EqualTo(screen), item);
                Assert.That(f.World?.Seed == 77, Is.EqualTo(item == SaveSteps.Continue), item);
                Assert.That((records.ReadCalls + records.WriteCalls) > reads + writes, Is.EqualTo(item == SaveSteps.Retry), item);
            }
        }
    }
}
