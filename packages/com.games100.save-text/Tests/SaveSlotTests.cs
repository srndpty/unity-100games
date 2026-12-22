using System;
using System.IO;
using NUnit.Framework;

namespace SaveText.Tests
{
    public sealed class SaveSlotTests
    {
        private static readonly string _good = Count.Encode(new Count(9));

        private static ExistingSave Load(SaveSlot slot) => slot.Load<Count>(Count.Decode, out _);

        /// <summary>書き込みを確認なしに許さない状態を、実際の手順で作る。</summary>
        private static SaveSlot Protected(ExistingSave state, ProbeStore store)
        {
            var slot = new SaveSlot(store);
            switch (state)
            {
                case ExistingSave.Unread:
                    store.Content = _good;
                    break;
                case ExistingSave.Unreadable:
                    store.Content = _good;
                    store.ReadFailure = "ロック中";
                    Load(slot);
                    break;
                case ExistingSave.Rejected:
                    store.Content = "壊れている";
                    Load(slot);
                    break;
                case ExistingSave.Vanished:
                    store.Content = "壊れている";
                    Load(slot);
                    store.Content = null;
                    Load(slot);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(state));
            }

            Assert.That(slot.Existing, Is.EqualTo(state));
            return slot;
        }

        [TestCase(ExistingSave.Unread)]
        [TestCase(ExistingSave.Unreadable)]
        [TestCase(ExistingSave.Rejected)]
        [TestCase(ExistingSave.Vanished)]
        public void T01_Protected_WriteAndDelete_NeverReachTheStore(ExistingSave state)
        {
            var store = new ProbeStore();
            var slot = Protected(state, store);
            var before = store.Content;
            Assert.That(slot.CanWrite, Is.False);
            Assert.That(slot.NeedsConfirm, Is.EqualTo(state != ExistingSave.Unread));

            var result = slot.Write("新しい内容");
            Assert.That(result.Status, Is.EqualTo(SaveWriteStatus.Blocked));
            Assert.That(result.Saved, Is.False);
            Assert.That(result.Reason, Is.Not.Empty);
            Assert.That(slot.Delete(out var failure), Is.False);
            Assert.That(failure, Is.Not.Empty);

            Assert.That(store.WriteCalls, Is.EqualTo(0), "保存領域の書き込みを呼ばない");
            Assert.That(store.DeleteCalls, Is.EqualTo(0), "保存領域の削除を呼ばない");
            Assert.That(store.Content, Is.EqualTo(before));
            Assert.That(slot.Existing, Is.EqualTo(state));
        }

        [Test]
        public void T02_LockedFile_IsNotOverwrittenAfterTheLockIsGone()
        {
            var dir = Path.Combine(Path.GetTempPath(), "save-slot-tests-" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new FileSaveStore(Path.Combine(dir, "save.txt"));
                Assert.That(store.TryWrite(_good, out var failure), Is.True, failure);
                var slot = new SaveSlot(store);
                using (new FileStream(store.FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    Assert.That(Load(slot), Is.EqualTo(ExistingSave.Unreadable));
                }

                Assert.That(slot.Write("新しい内容").Status, Is.EqualTo(SaveWriteStatus.Blocked));
                Assert.That(slot.Delete(out _), Is.False);
                Assert.That(File.ReadAllText(store.FilePath), Is.EqualTo(_good));
                Assert.That(Load(slot), Is.EqualTo(ExistingSave.Valid), "読み直せば書ける");
                Assert.That(slot.Write("新しい内容").Saved, Is.True);
            }
            finally
            {
                if (Directory.Exists(dir)) { Directory.Delete(dir, recursive: true); }
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void T08_MissingUnreadableRejectedVanished_AreDistinguished(bool file)
        {
            var dir = Path.Combine(Path.GetTempPath(), "save-slot-tests-" + Guid.NewGuid().ToString("N"));
            try
            {
                var path = Path.Combine(dir, "save.txt");
                var memory = new MemorySaveStore();
                ISaveStore store = file ? new FileSaveStore(path) : memory;
                var slot = new SaveSlot(store);
                Assert.That(slot.Existing, Is.EqualTo(ExistingSave.Unread));
                Assert.That(Load(slot), Is.EqualTo(ExistingSave.Missing));
                Assert.That(slot.ExistingReason, Is.Empty);

                // 読めない：ファイルの場所にフォルダがある
                if (file) { Directory.CreateDirectory(path); } else { memory.ReadFailure = "読めない"; }
                Assert.That(Load(slot), Is.EqualTo(ExistingSave.Unreadable));
                Assert.That(slot.ExistingReason, Is.Not.Empty);

                if (file) { Directory.Delete(path); } else { memory.ReadFailure = null; }
                Assert.That(Load(slot), Is.EqualTo(ExistingSave.Vanished));
                Assert.That(slot.ExistingReason, Is.Not.Empty);

                Assert.That(store.TryWrite("壊れている", out _), Is.True);
                Assert.That(Load(slot), Is.EqualTo(ExistingSave.Rejected));
                Assert.That(slot.ExistingReason, Is.Not.Empty);

                Assert.That(store.TryWrite(_good, out _), Is.True);
                Assert.That(slot.Load<Count>(Count.Decode, out var value), Is.EqualTo(ExistingSave.Valid));
                Assert.That(value.Clears, Is.EqualTo(9));
                Assert.That(slot.ExistingReason, Is.Empty);
            }
            finally
            {
                if (Directory.Exists(dir)) { Directory.Delete(dir, recursive: true); }
            }
        }

        [Test]
        public void MissingAndValid_AreWritableWithoutConfirmation()
        {
            var store = new ProbeStore();
            var slot = new SaveSlot(store);
            Assert.That(Load(slot), Is.EqualTo(ExistingSave.Missing));
            Assert.That(slot.CanWrite, Is.True);
            Assert.That(slot.NeedsConfirm, Is.False);
            var first = slot.Write(_good);
            Assert.That(first.Saved, Is.True);
            Assert.That(first.Reason, Is.Empty);
            Assert.That(slot.Existing, Is.EqualTo(ExistingSave.Valid));
            Assert.That(slot.Write("次").Saved, Is.True);
            Assert.That(slot.Delete(out var failure), Is.True, failure);
            Assert.That(slot.Existing, Is.EqualTo(ExistingSave.Missing));
            Assert.That(store.Content, Is.Null);
        }

        [Test]
        public void WriteAndDeleteFailures_KeepTheDataAndTheState()
        {
            var store = new ProbeStore { Content = _good };
            var slot = new SaveSlot(store);
            Load(slot);
            store.WriteFailure = "容量不足";
            var result = slot.Write("新しい内容");
            Assert.That(result.Status, Is.EqualTo(SaveWriteStatus.Failed));
            Assert.That(result.Reason, Is.EqualTo("容量不足"));
            Assert.That(slot.Delete(out var failure), Is.False);
            Assert.That(failure, Is.EqualTo("容量不足"));
            Assert.That(store.Content, Is.EqualTo(_good));
            Assert.That(slot.Existing, Is.EqualTo(ExistingSave.Valid));
            store.WriteFailure = "";
            Assert.That(slot.Write("新しい内容").Reason, Is.Not.Empty, "保存領域が理由を返さなくても案内を空にしない");
        }

        [TestCase(ExistingSave.Unreadable)]
        [TestCase(ExistingSave.Rejected)]
        public void T13_DisappearingAfterAFailure_StaysProtected(ExistingSave first)
        {
            var store = new ProbeStore();
            var slot = Protected(first, store);
            store.ReadFailure = null;
            store.Content = null;
            for (int i = 0; i < 3; i++)
            {
                Assert.That(Load(slot), Is.EqualTo(ExistingSave.Vanished), $"{i + 1} 回目");
                Assert.That(slot.Write(_good).Status, Is.EqualTo(SaveWriteStatus.Blocked));
            }

            store.ReadFailure = "また読めない";
            Assert.That(Load(slot), Is.EqualTo(ExistingSave.Unreadable));
            store.ReadFailure = null;
            Assert.That(Load(slot), Is.EqualTo(ExistingSave.Vanished));
            store.Content = _good;
            Assert.That(Load(slot), Is.EqualTo(ExistingSave.Valid), "戻ってきた");
            Assert.That(store.WriteCalls, Is.EqualTo(0));
        }

        [TestCase(ExistingSave.Unreadable)]
        [TestCase(ExistingSave.Rejected)]
        [TestCase(ExistingSave.Vanished)]
        public void T14_Confirmation_IsForOneCallOnly(ExistingSave state)
        {
            var store = new ProbeStore();
            var slot = Protected(state, store);
            var before = store.Content;
            store.WriteFailure = "容量不足";
            Assert.That(slot.WriteConfirmed("確認した内容").Status, Is.EqualTo(SaveWriteStatus.Failed));
            store.WriteFailure = null;
            Assert.That(store.WriteCalls, Is.EqualTo(1));
            Assert.That(slot.Existing, Is.EqualTo(state), "失敗しても守ったまま");

            Assert.That(slot.Write("別の内容").Status, Is.EqualTo(SaveWriteStatus.Blocked));
            Assert.That(slot.Delete(out _), Is.False, "上書きの確認を削除に使わない");
            Assert.That(store.WriteCalls, Is.EqualTo(1));
            Assert.That(store.DeleteCalls, Is.EqualTo(0));
            Assert.That(store.Content, Is.EqualTo(before));

            Assert.That(slot.WriteConfirmed("もう一度確認した内容").Saved, Is.True);
            Assert.That(slot.Existing, Is.EqualTo(ExistingSave.Valid));
            Assert.That(slot.ExistingReason, Is.Empty);
            Assert.That(slot.WriteConfirmed("古い確認").Status, Is.EqualTo(SaveWriteStatus.Blocked), "確認の対象がもうない");
            Assert.That(store.Content, Is.EqualTo("もう一度確認した内容"));
        }

        [Test]
        public void T14_WriteConfirmed_WithoutSomethingToConfirm_IsBlocked()
        {
            var store = new ProbeStore { Content = _good };
            var slot = new SaveSlot(store);
            Assert.That(slot.WriteConfirmed("x").Status, Is.EqualTo(SaveWriteStatus.Blocked), "未読");
            Load(slot);
            var valid = slot.WriteConfirmed("x");
            Assert.That(valid.Status, Is.EqualTo(SaveWriteStatus.Blocked), "読めている");
            Assert.That(valid.Reason, Is.Not.Empty);
            store.Content = null;
            Load(slot);
            Assert.That(slot.Existing, Is.EqualTo(ExistingSave.Missing));
            Assert.That(slot.WriteConfirmed("x").Status, Is.EqualTo(SaveWriteStatus.Blocked), "無い");
            Assert.That(store.WriteCalls, Is.EqualTo(0));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void T12_ExceptionWhileLoading_DoesNotLeaveTheOldValid(bool storeThrows)
        {
            var store = new ProbeStore { Content = _good };
            var slot = new SaveSlot(store);
            Assert.That(Load(slot), Is.EqualTo(ExistingSave.Valid));
            store.ReadThrows = storeThrows;
            Assert.Throws<InjectedException>(() => slot.Load<Count>(Throwing, out _));
            Assert.That(slot.Existing, Is.EqualTo(ExistingSave.Unreadable));
            Assert.That(slot.ExistingReason, Is.Not.Empty);
            Assert.That(slot.Write("新しい内容").Status, Is.EqualTo(SaveWriteStatus.Blocked));
            Assert.That(slot.Delete(out _), Is.False);
            Assert.That(store.WriteCalls + store.DeleteCalls, Is.EqualTo(0));

            store.ReadThrows = false;
            Assert.That(Load(slot), Is.EqualTo(ExistingSave.Valid), "直れば読み直せる");
        }

        [Test]
        public void T12_ExceptionWhileWriting_DoesNotChangeTheProtection()
        {
            var store = new ProbeStore { Content = "壊れている" };
            var slot = new SaveSlot(store);
            Load(slot);
            store.WriteThrows = true;
            Assert.Throws<InjectedException>(() => slot.WriteConfirmed("x"));
            store.WriteThrows = false;
            Assert.That(slot.Existing, Is.EqualTo(ExistingSave.Rejected));
            Assert.That(slot.Write("x").Status, Is.EqualTo(SaveWriteStatus.Blocked));
            Assert.That(store.Content, Is.EqualTo("壊れている"));
        }

        [Test]
        public void T17_DefaultResult_IsNotSuccess()
        {
            var result = default(SaveWriteResult);
            Assert.That(result.Saved, Is.False);
            Assert.That(result.Status, Is.EqualTo(SaveWriteStatus.NotAttempted));
            Assert.That(result.Reason, Is.Empty);
        }

        [Test]
        public void Misuse_Throws()
        {
            Assert.Throws<ArgumentNullException>(() => _ = new SaveSlot(null!));
            var slot = new SaveSlot(new ProbeStore());
            Assert.Throws<ArgumentNullException>(() => slot.Load<Count>(null!, out _));
            Assert.That(slot.Existing, Is.EqualTo(ExistingSave.Unread));
            Assert.Throws<ArgumentException>(() => slot.Write(""), "未読でも引数の誤りは隠さない");
            Load(slot);
            Assert.Throws<ArgumentException>(() => slot.Write(""));
            Assert.Throws<ArgumentException>(() => slot.Write(null!));
        }

        private static bool Throwing(string content, out Count value, out string reason) => throw new InjectedException();
    }
}
