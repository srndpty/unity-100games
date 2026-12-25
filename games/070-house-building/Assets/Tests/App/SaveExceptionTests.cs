using System;
using Game.Core;
using NUnit.Framework;
using SaveText.TestSupport;
using static Game.App.Tests.SaveSteps;

namespace Game.App.Tests
{
    /// <summary>F27：保存の途中で保存領域が例外を投げても、保存できていないことが分かり、家も編集も失わない。</summary>
    public sealed class SaveExceptionTests
    {
        private const string Full = "ディスクがいっぱいです";

        private static BuildFlow Edited(ProbeStore store)
        {
            var flow = NewFlow(store);
            StartNew(flow);
            Build(flow, 0);
            return flow;
        }

        /// <summary>例外で抜けた後：一時停止に残り、未保存と分かる。家・編集・保存先はそのまま。</summary>
        private static void ThrowsAndStaysUnsaved(BuildFlow flow, ProbeStore store, Action operation)
        {
            var (builder, hash, disk, saves, writes) = (flow.Builder!, flow.Builder!.StateHash(), store.Content, flow.Cues.Save, store.SuccessfulWrites);
            var error = Assert.Throws<NotSupportedException>(() => operation());
            Assert.That(error, Is.SameAs(store.LastInjected), "元の例外をそのまま伝える");
            Assert.That((flow.Notice, flow.NoticeIsWarning, flow.SaveFailed, flow.HasUnsaved), Is.EqualTo((Texts.SaveUnfinished, true, true, true)));
            Assert.That((flow.Screen, flow.Cues.Save, store.Content, store.SuccessfulWrites), Is.EqualTo((FlowScreen.Paused, saves, disk, writes)));
            Assert.That(flow.Builder, Is.SameAs(builder));
            Assert.That(builder.StateHash(), Is.EqualTo(hash));
        }

        /// <summary>前の案内（なし・成功・失敗・例外）に関わらず、例外の後は未保存と出る。次に書けたときだけ消える。</summary>
        [Test]
        public void SaveException_SaysItIsNotSaved([Values("なし", "成功", "失敗", "例外")] string before, [Values] bool leave)
        {
            var store = new ProbeStore();
            var flow = Edited(store);
            switch (before)
            {
                case "成功":
                    Save(flow);
                    Assert.That(flow.Notice, Is.EqualTo("保存しました"));
                    Pick(flow, BuildFlow.PauseResume);
                    Build(flow, 1);
                    break;
                case "失敗":
                    store.WriteFailure = Full;
                    Save(flow);
                    Assert.That(flow.Notice.Contains(Full, StringComparison.Ordinal), Is.True, "通常の失敗は理由を出す");
                    store.WriteFailure = null;
                    break;
                case "例外":
                    store.WriteThrows = true;
                    ThrowsAndStaysUnsaved(flow, store, () => Save(flow));
                    break;
            }

            store.WriteThrows = true;
            ThrowsAndStaysUnsaved(flow, store, () => Pause(flow, leave ? BuildFlow.PauseSaveAndTitle : BuildFlow.PauseSave));
            store.WriteThrows = false;
            var house = HouseSaveCodec.Encode(flow.Builder!);
            Pause(flow, leave ? BuildFlow.PauseSaveAndTitle : BuildFlow.PauseSave);
            Assert.That((flow.Screen, flow.SaveFailed, store.Content), Is.EqualTo((leave ? FlowScreen.Title : FlowScreen.Paused, false, house)));
            if (!leave) { Assert.That((flow.Notice, flow.NoticeIsWarning, flow.HasUnsaved), Is.EqualTo(("保存しました", false, false))); }
        }

        /// <summary>上書きの「はい」の後の例外（読み直し・書き込み）。同意は使い切り、次もまた確かめる。</summary>
        [Test]
        public void ExceptionAfterYes_SaysItIsNotSaved_AndAsksAgain([Values] bool reading, [Values] bool leave)
        {
            var store = new ProbeStore(Broken);
            var flow = Edited(store);
            var row = leave ? BuildFlow.PauseSaveAndTitle : BuildFlow.PauseSave;
            Pause(flow, row);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.OverwriteConfirm));
            (store.ReadThrows, store.WriteThrows) = (reading, !reading);
            ThrowsAndStaysUnsaved(flow, store, () => Yes(flow));
            (store.ReadThrows, store.WriteThrows) = (false, false);

            Pick(flow, row);
            Assert.That((flow.Screen, store.Content), Is.EqualTo((FlowScreen.OverwriteConfirm, Broken)), "前の同意を使わない");
            var house = HouseSaveCodec.Encode(flow.Builder!);
            Yes(flow);
            Assert.That((flow.Screen, flow.SaveFailed, store.Content), Is.EqualTo((leave ? FlowScreen.Title : FlowScreen.Paused, false, house)));
        }

        /// <summary>守っているセーブの読み直しで例外になったときも、未保存と分かる。</summary>
        [Test]
        public void ReadExceptionBeforeAsking_SaysItIsNotSaved([Values(Broken, Locked)] string kind)
        {
            var store = new ProbeStore(kind == Broken ? Broken : HouseA()) { ReadFailure = kind == Locked ? Locked : null };
            var flow = Edited(store);
            store.ReadFailure = null;
            store.ReadThrows = true;
            ThrowsAndStaysUnsaved(flow, store, () => Save(flow));
        }

        /// <summary>書けた後に例外になった。中身は届いていても、保存できたとは言わず、次の保存で確かめ直して収まる。</summary>
        [Test]
        public void ExceptionAfterLanding_IsNotCalledSaved()
        {
            var store = new ProbeStore { AfterWrite = () => throw new NotSupportedException("書けた後") };
            var flow = Edited(store);
            Assert.Throws<NotSupportedException>(() => Save(flow));
            Assert.That((flow.Screen, flow.Notice, flow.SaveFailed, flow.HasUnsaved, flow.Cues.Save), Is.EqualTo((FlowScreen.Paused, Texts.SaveUnfinished, true, true, 0)));
        }

        /// <summary>確認を開いただけ・やめただけでは、保存に失敗したことにしない。</summary>
        [Test]
        public void AskingAndCancelling_IsNotAFailure([Values] bool failedBefore)
        {
            var store = new ProbeStore(Broken);
            var flow = Edited(store);
            if (failedBefore)
            {
                store.WriteFailure = Full;
                Save(flow);
                Yes(flow);
                store.WriteFailure = null;
            }

            Pause(flow, BuildFlow.PauseSave);
            Assert.That((flow.Screen, flow.SaveFailed), Is.EqualTo((FlowScreen.OverwriteConfirm, failedBefore)));
            No(flow);
            Assert.That((flow.Screen, flow.SaveFailed, flow.HasUnsaved, store.Content), Is.EqualTo((FlowScreen.Paused, failedBefore, true, Broken)));
        }

        /// <summary>例外で抜けた回に残っていた入力は、次の回に当てない（もう一度保存する・捨てる確認へ進む・再開する、をしない）。</summary>
        [Test]
        public void InputLeftBehindByASaveException_DoesNothingNextTime([Values("決定", "Esc", "下と決定", "タイトルへ", "再開")] string left, [Values] bool confirming)
        {
            var store = new ProbeStore(confirming ? Broken : null);
            var flow = Edited(store);
            if (confirming) { Pause(flow, BuildFlow.PauseSave); }
            else { Key(flow, InputKey.Back); }
            store.WriteThrows = true;
            flow.Enqueue(Intent.Pick(PickTarget.Menu, confirming ? BuildFlow.ConfirmYes : BuildFlow.PauseSave, flow.PickVersion));
            switch (left)
            {
                case "決定":
                    flow.Enqueue(Intent.KeyPress(InputKey.Confirm));
                    break;
                case "Esc":
                    flow.Enqueue(Intent.KeyPress(InputKey.Back));
                    break;
                case "下と決定":
                    flow.Enqueue(Intent.KeyPress(InputKey.Down));
                    flow.Enqueue(Intent.KeyPress(InputKey.Confirm));
                    break;
                default:
                    flow.Enqueue(Intent.Pick(PickTarget.Menu, left == "再開" ? BuildFlow.PauseResume : BuildFlow.PauseTitle, flow.PickVersion));
                    break;
            }

            Assert.That(Assert.Throws<NotSupportedException>(flow.Advance), Is.SameAs(store.LastInjected));
            store.WriteThrows = false;
            var (row, writes) = (flow.MenuCursor, store.WriteCalls);
            flow.Advance();
            Assert.That((flow.Screen, flow.MenuCursor, flow.Notice, store.WriteCalls), Is.EqualTo((FlowScreen.Paused, row, Texts.SaveUnfinished, writes)));
            Key(flow, InputKey.Back);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Editing), "次に押したものは効く");
        }

        /// <summary>乱択：保存の成否・例外と案内・未保存の印・保存先が、いつも同じことを言う。</summary>
        [Test]
        public void RandomSaves_NeverClaimMoreThanTheStoreHolds([Range(1, 30)] int seed)
        {
            var rng = new IntGeometry.SeededRandom(seed);
            var store = new ProbeStore(seed % 3 == 0 ? Broken : seed % 3 == 1 ? HouseA() : null);
            var flow = Edited(store);
            var exceptions = 0;
            for (var i = 0; i < 80; i++)
            {
                if (flow.Screen == FlowScreen.Title) { StartNew(flow); Build(flow, 0); }
                (store.ReadThrows, store.WriteThrows, store.WriteFailure) = (rng.Next(5) == 0, rng.Next(3) == 0, rng.Next(4) == 0 ? Full : null);
                var (disk, cues, house) = (store.Content, flow.Cues.Save, HouseSaveCodec.Encode(flow.Builder!));
                var (leave, writes) = (rng.Next(4) == 0, store.SuccessfulWrites);
                var threw = false;
                try
                {
                    Pause(flow, leave ? BuildFlow.PauseSaveAndTitle : BuildFlow.PauseSave);
                    if (flow.Screen == FlowScreen.OverwriteConfirm) { Pick(flow, rng.Next(4) == 0 ? BuildFlow.ConfirmCancel : BuildFlow.ConfirmYes); }
                }
                catch (NotSupportedException) { (threw, exceptions) = (true, exceptions + 1); }

                store.ReadThrows = false;
                var wrote = store.SuccessfulWrites > writes;
                Assert.That(store.Content, Is.EqualTo(wrote ? house : disk), $"{i}");
                Assert.That(flow.Cues.Save - cues, Is.EqualTo(wrote ? 1 : 0), $"{i}");
                if (flow.Screen == FlowScreen.Title)
                {
                    Assert.That(wrote && leave, Is.True, $"{i}: 保存できずにタイトルへ戻った");
                    continue;
                }

                Assert.That((flow.Screen, HouseSaveCodec.Encode(flow.Builder!)), Is.EqualTo((FlowScreen.Paused, house)), $"{i}");
                if (wrote) { Assert.That((flow.SaveFailed, flow.Notice), Is.EqualTo((false, "保存しました")), $"{i}"); }
                else if (threw) { Assert.That((flow.SaveFailed, flow.Notice), Is.EqualTo((true, Texts.SaveUnfinished)), $"{i}"); }
                else { Assert.That(flow.Notice, Is.Not.EqualTo("保存しました"), $"{i}"); }

                (store.WriteThrows, store.WriteFailure) = (false, null);
                Pick(flow, BuildFlow.PauseResume);
                if (rng.Next(2) == 0)
                {
                    FlowTests.Gesture(flow, Command.PaintFloor(new IntGeometry.Vec2i(0, i % 12), new IntGeometry.Vec2i(2, i % 12), i % 2 == 0 ? FloorKind.Tile : FloorKind.Wood));
                }
            }

            Assert.That(exceptions, Is.GreaterThan(5));
        }
    }
}
