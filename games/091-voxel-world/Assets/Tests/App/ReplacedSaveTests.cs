using System;
using Game.Core;
using NUnit.Framework;
using SaveText.TestSupport;
using static Game.App.Tests.SaveSteps;

namespace Game.App.Tests
{
    /// <summary>
    /// 今の世界を保存したファイルが、読み直したら別の物に替わっていた場合の守り。
    /// 気づく時機（新規開始の確認の前・後、上書きの決定）と、そこで起きる例外のどちらでも、守りと世界を失わないこと。
    /// </summary>
    public sealed class ReplacedSaveTests
    {
        private const string Same = "B のまま";
        private const string Other = "別の C";
        private const string Rotten = "壊れる";
        private const string Gone = "消える";
        private const string Unread = "読めない";
        private const string Thrown = "例外";
        private const string ToTitle = "タイトルへ";

        private static readonly string _almost = AlmostDone();
        private static readonly string _b = World(8);
        private static readonly string _c = World(9);

        private static void Put(ProbeStore store, string now)
        {
            store.Memory.Content = now switch { Other => _c, Rotten => Broken, Gone => null, _ => _b };
            store.Memory.ReadFailure = now == Unread ? Locked : null;
            store.ThrowAtRead = now == Thrown ? 1 : 0;
        }

        /// <summary>結果の画面に、世界も選んでいた行もそのまま残り、保存済みと見せていない。</summary>
        private static void AssertKept(VoxelFlow flow, VoxelRun run, int cursor, string when)
        {
            Assert.That((flow.Screen, flow.Confirming, flow.Cursor), Is.EqualTo((FlowScreen.Result, ConfirmKind.None, cursor)), when);
            Assert.That(flow.Run, Is.SameAs(run), when);
            Assert.That((flow.SaveFailed, flow.HasUnsaved, flow.SaveMessage.Length > 0), Is.EqualTo((true, true, true)), when);
        }

        /// <summary>
        /// 結果の画面からの 3 つの操作が、既存のセーブを確かめずに書かないこと。読めない間は確認も出さず、読めたら確かめて置き換えられること。
        /// </summary>
        private static void AssertProtected(ProbeStore store, VoxelFlow flow, bool mayWriteFreely = false)
        {
            var (run, disk, writes) = (flow.Run!, store.Memory.Content, store.WriteCalls);
            if (mayWriteFreely)
            {
                Pick(flow, Texts.RetrySave);
                Assert.That((flow.Screen, flow.SaveFailed, store.Memory.Content), Is.EqualTo((FlowScreen.Result, false, Encode(run))));
                return;
            }

            Assert.That(flow.SaveNow(), Is.False);
            foreach (var item in new[] { Texts.RetrySave, Texts.NewWorld, ToTitle })
            {
                Pick(flow, item);
                if (store.Memory.ReadFailure != null)
                {
                    AssertKept(flow, run, flow.Cursor, item);
                    continue;
                }

                Assert.That(flow.Confirming, Is.EqualTo(ConfirmKind.Overwrite), item);
                No(flow);
                AssertKept(flow, run, flow.Cursor, item);
            }

            Assert.That((store.WriteCalls, store.Memory.Content), Is.EqualTo((writes, disk)));
            store.Memory.ReadFailure = null;
            Pick(flow, Texts.RetrySave);
            Yes(flow);
            Assert.That((flow.Screen, flow.SaveFailed, flow.HasUnsaved), Is.EqualTo((FlowScreen.Result, false, false)));
            Assert.That((flow.Run, store.Memory.Content), Is.EqualTo((run, Encode(run))));
        }

        /// <summary>結果 → 新規開始の確認中に B へ替わる → 中止して B を守っている所まで。</summary>
        private static VoxelFlow Guarding(ProbeStore store)
        {
            var flow = Finished(store);
            Pick(flow, Texts.NewWorld);
            store.Memory.Content = _b;
            Yes(flow);
            AssertKept(flow, flow.Run!, 1, "B に気づいた");
            return flow;
        }

        /// <summary>P2-1：守っている相手を読み直す途中で例外になり、その後にどう変わっていても、守りも世界も失わない。</summary>
        [Test]
        public void ExceptionWhileReplacingKeepsTheGuard(
            [Values(Same, Other, Rotten, Gone, Unread)] string later,
            [Values(Texts.RetrySave, Texts.NewWorld, ToTitle)] string item,
            [Values(1, 2)] int times)
        {
            var store = new ProbeStore(_almost);
            var flow = Guarding(store);
            var (run, writes) = (flow.Run!, store.WriteCalls);
            Pick(flow, item);
            for (var i = 0; i < times; i++)
            {
                store.ThrowAtRead = 1;
                Assert.Throws<NotSupportedException>(() =>
                {
                    if (flow.Screen == FlowScreen.Confirm) { Yes(flow); }
                    else { Pick(flow, item); }
                });
                AssertKept(flow, run, flow.Cursor, "例外の後");
                Assert.That(flow.Items[flow.Cursor], Is.EqualTo(item));
            }

            Assert.That((store.WriteCalls, store.Memory.Content), Is.EqualTo((writes, _b)));
            Put(store, later);
            AssertProtected(store, flow);
        }

        /// <summary>確認で説明するのは、例外の前に見た B ではなく、今あるセーブ。</summary>
        [Test]
        public void QuestionAfterTheExceptionShowsTheCurrentSave()
        {
            var store = new ProbeStore(_almost);
            var flow = Guarding(store);
            Pick(flow, Texts.RetrySave);
            store.ThrowAtRead = 1;
            Assert.Throws<NotSupportedException>(() => Yes(flow));
            store.Memory.Content = _almost;
            Pick(flow, Texts.RetrySave);
            Assert.That(flow.ConfirmMessage.Contains("掘った 6、置いた 20", StringComparison.Ordinal), Is.True, flow.ConfirmMessage);
        }

        /// <summary>置き換えの書き込みが失敗・例外になっても、B は守られたまま。</summary>
        [Test]
        public void FailedReplacementKeepsTheGuard([Values(true, false)] bool thrown)
        {
            var store = new ProbeStore(_almost);
            var flow = Guarding(store);
            Pick(flow, Texts.RetrySave);
            if (thrown)
            {
                store.ThrowAtWrite = 1;
                Assert.Throws<NotSupportedException>(() => Yes(flow));
            }
            else
            {
                store.Memory.WriteFailure = "容量が足りません";
                Yes(flow);
                store.Memory.WriteFailure = null;
            }

            AssertKept(flow, flow.Run!, 3, "書けなかった");
            Assert.That(store.Memory.Content, Is.EqualTo(_b));
            AssertProtected(store, flow);
        }

        /// <summary>新規開始の決定での読み直しが例外になったら、保存済みとは言わず、後で見つけた物を守る。</summary>
        [Test]
        public void ExceptionWhileAnsweringTheNewWorldQuestionIsNotTakenAsSaved(
            [Values(Same, Other, Rotten, Gone, Unread)] string later)
        {
            var store = new ProbeStore(_almost);
            var flow = Finished(store);
            Pick(flow, Texts.NewWorld);
            store.ThrowAtRead = 1;
            Assert.Throws<NotSupportedException>(() => Yes(flow));
            AssertKept(flow, flow.Run!, 1, "例外の後");
            Put(store, later);
            AssertProtected(store, flow);
        }

        /// <summary>P2-2：保存に成功した直後の読み直しで、保存した世界がもうないと分かったら、始めず、世界を持ったまま守る。</summary>
        [Test]
        public void SaveReplacedRightAfterSavingStopsTheNewWorld(
            [Values(Same, Other, Rotten, Gone, Unread, Thrown)] string now)
        {
            var store = new ProbeStore(_almost);
            var flow = Finished(store);
            var (run, round, writes) = (flow.Run!, flow.Round, store.WriteCalls);
            store.AfterWrite = () => Put(store, now);
            if (now == Thrown) { Assert.Throws<NotSupportedException>(() => Pick(flow, Texts.NewWorld)); }
            else { Pick(flow, Texts.NewWorld); }
            Assert.That((store.WriteCalls, flow.Round), Is.EqualTo((writes + 1, round)));
            AssertKept(flow, run, 1, now);
            Assert.That(
                flow.SaveMessage.StartsWith("始めていません", StringComparison.Ordinal) || flow.SaveMessage == Texts.ReadUnfinished,
                Is.EqualTo(true), flow.SaveMessage);
            Assert.That(flow.SaveMessage == Texts.ReadUnfinished, Is.EqualTo(now == Thrown));
            if (now != Thrown)
            {
                // 続けて押した決定は、保存のやり直しや確認に進まない
                Tap(flow, FlowKey.Confirm);
                Tap(flow, FlowKey.Jump);
                AssertKept(flow, run, 1, "連打");
                Assert.That(store.WriteCalls, Is.EqualTo(writes + 1));
            }

            AssertProtected(store, flow, mayWriteFreely: now == Gone);
        }

        /// <summary>替わっていなければ、確認をやめた後も保存済みのまま（守りを増やしすぎない）。</summary>
        [Test]
        public void UnchangedSaveStaysOursAfterCancelling()
        {
            var store = new ProbeStore(_almost);
            var flow = Finished(store);
            Pick(flow, Texts.NewWorld);
            Assert.That(flow.Confirming, Is.EqualTo(ConfirmKind.NewWorld));
            No(flow);
            Assert.That((flow.Screen, flow.SaveFailed, flow.HasUnsaved, flow.SaveMessage), Is.EqualTo((FlowScreen.Result, false, false, string.Empty)));
            Pick(flow, ToTitle);
            Assert.That((flow.Screen, flow.HasSave), Is.EqualTo((FlowScreen.Title, true)));
        }

        /// <summary>保存せずにタイトルへ戻れば、替わったセーブは普通の既存のセーブになり、新規開始の前に確かめる。</summary>
        [Test]
        public void LeavingHandsTheReplacedSaveToTheTitle()
        {
            var store = new ProbeStore(_almost);
            var flow = Guarding(store);
            Pick(flow, Texts.LeaveWithoutSaving);
            Yes(flow);
            Assert.That((flow.Screen, flow.HasSave, store.Memory.Content), Is.EqualTo((FlowScreen.Title, true, _b)));
            Pick(flow, Texts.NewWorld);
            Assert.That(flow.Confirming, Is.EqualTo(ConfirmKind.NewWorld));
            Yes(flow);
            Assert.That((flow.Screen, flow.SaveFailed, store.Memory.Content), Is.EqualTo((FlowScreen.Play, false, _b)));
        }
    }
}
