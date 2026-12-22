using NUnit.Framework;

namespace SaveText.Tests
{
    /// <summary>README の「スナップショットの利用例」を動く形で置き、確認なしに上書きしないことを確かめる。</summary>
    public sealed class SnapshotUsageTests
    {
        private static readonly string _old = Count.Encode(new Count(7));

        /// <summary>進行（ここでは 1 つの数）を持つ作品の Flow。未保存の印と中身は作品が一緒に持つ。</summary>
        private sealed class SnapshotFlow
        {
            private readonly SaveSlot _slot;
            private Count? _stored;

            public SnapshotFlow(ISaveStore store)
            {
                _slot = new SaveSlot(store);
                ReadTitle();
            }

            public Count? Current { get; private set; }

            public bool HasUnsaved { get; private set; }

            public bool CanContinue => _stored != null;

            /// <summary>タイトルで「無い・読めない」と見せた後に現れた、まだ扱いを決めていないセーブがある。</summary>
            public bool Found { get; private set; }

            public bool TryContinue()
            {
                ReadTitle();
                if (_stored == null) { return false; }
                Current = _stored;
                Found = false;
                return true;
            }

            /// <summary>「はじめから」。false なら上書きの確認を出す。</summary>
            public bool TryStartNew()
            {
                ReadTitle();
                if (_slot.NeedsConfirm || Found) { return false; }
                Current = new Count(0);
                HasUnsaved = true;
                return true;
            }

            /// <summary>確認の画面で「上書きして始める」を選んだ。確認の間に新しく現れたら、上書きせず false。</summary>
            public bool StartNewConfirmed()
            {
                if (ReadTitle()) { return false; }
                var fresh = new Count(0);
                var content = Count.Encode(fresh);
                var result = _slot.NeedsConfirm ? _slot.WriteConfirmed(content) : _slot.Write(content);
                if (!result.Saved) { return false; }
                Current = fresh;
                HasUnsaved = false;
                Found = false;
                return true;
            }

            public void CancelStartNew() => ReadTitle();

            public void Advance()
            {
                Current = new Count(Current!.Value.Clears + 1);
                HasUnsaved = true;
            }

            public bool SaveNow()
            {
                if (Current == null || !_slot.Write(Count.Encode(Current.Value)).Saved) { return false; }
                HasUnsaved = false;
                return true;
            }

            /// <summary>未保存なら移らない（作品が再試行・破棄・取り消しを選ばせる）。</summary>
            public bool TryLeave()
            {
                if (HasUnsaved) { return false; }
                Current = null;
                ReadTitle();
                return true;
            }

            /// <summary>読み直す。無い・読めないと見ていたセーブが読めたら true。</summary>
            private bool ReadTitle()
            {
                var nothingToContinue = _slot.Existing == ExistingSave.Missing || _slot.NeedsConfirm;
                var existing = _slot.Load<Count>(Count.Decode, out var value);
                _stored = existing == ExistingSave.Valid ? value : (Count?)null;
                var found = nothingToContinue && existing == ExistingSave.Valid;
                Found = existing == ExistingSave.Valid && (Found || found);
                return found;
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SaveThatAppearsLater_IsNotOverwrittenWithoutConfirmation(bool unreadableAtFirst)
        {
            var store = new ProbeStore();
            if (unreadableAtFirst)
            {
                store.Content = _old;
                store.ReadFailure = "ロック中";
            }

            var flow = new SnapshotFlow(store);
            Assert.That(flow.CanContinue, Is.False);
            store.Content = _old;
            store.ReadFailure = null;
            for (int i = 0; i < 3; i++)
            {
                Assert.That(flow.TryStartNew(), Is.False, "続けて押しても始めない");
                flow.CancelStartNew();
            }

            Assert.That(store.WriteCalls, Is.EqualTo(0));
            Assert.That(flow.TryContinue(), Is.True);
            Assert.That(flow.Current!.Value.Clears, Is.EqualTo(7));
            Assert.That(flow.TryLeave(), Is.True);
            Assert.That(flow.TryStartNew(), Is.True, "扱いを決めた後は残らない");
        }

        [Test]
        public void SaveThatAppearsDuringTheConfirmation_IsNotOverwritten()
        {
            var store = new ProbeStore { Content = _old, ReadFailure = "ロック中" };
            var flow = new SnapshotFlow(store);
            Assert.That(flow.TryStartNew(), Is.False);
            store.ReadFailure = null;
            Assert.That(flow.StartNewConfirmed(), Is.False);
            Assert.That(store.Content, Is.EqualTo(_old));
            Assert.That(flow.TryStartNew(), Is.False, "現れたセーブの上書きは、もう一度確かめる");
            Assert.That(flow.StartNewConfirmed(), Is.True);
            Assert.That(store.Content, Is.EqualTo(Count.Encode(new Count(0))));
        }

        [Test]
        public void OwnSave_IsNotTreatedAsFound_AndUnsavedIsNotLost()
        {
            var store = new ProbeStore();
            var flow = new SnapshotFlow(store);
            Assert.That(flow.TryStartNew(), Is.True);
            flow.Advance();
            store.WriteFailure = "容量不足";
            Assert.That(flow.SaveNow(), Is.False);
            Assert.That(flow.TryLeave(), Is.False);
            Assert.That(flow.Current!.Value.Clears, Is.EqualTo(1));
            store.WriteFailure = null;
            Assert.That(flow.SaveNow(), Is.True);
            Assert.That(flow.TryLeave(), Is.True);
            Assert.That(flow.Found, Is.False);
        }
    }
}
