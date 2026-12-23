using System;
using SaveText;

namespace Game.App.Tests
{
    /// <summary>読み・書き・消すの失敗と例外を別々に起こし、呼ばれた回数を数える保存領域。</summary>
    internal sealed class ProbeStore : ISaveStore
    {
        public string? Content { get; set; }

        public string? ReadFailure { get; set; }

        public string? WriteFailure { get; set; }

        public string? DeleteFailure { get; set; }

        /// <summary>失敗と返すが、実際には消えている。</summary>
        public bool DeleteLands { get; set; }

        public bool ReadThrows { get; set; }

        /// <summary>書く前に例外を投げる。</summary>
        public bool WriteThrows { get; set; }

        /// <summary>例外を投げる。<see cref="DeleteLands"/> なら、消してから投げる。</summary>
        public bool DeleteThrows { get; set; }

        private readonly int[] _throwAt = new int[3];

        /// <summary>今から数えて何回目の読む・書く・消すで 1 回だけ例外を投げるか（0 は投げない）。</summary>
        public void ThrowAt(int read, int write, int delete) => (_throwAt[0], _throwAt[1], _throwAt[2]) = (read, write, delete);

        private bool Due(int operation) => _throwAt[operation] > 0 && --_throwAt[operation] == 0;

        /// <summary>次の読み込みの直前に 1 回だけ呼ぶ（決定の直前の差し替え）。</summary>
        public Action? BeforeRead { get; set; }

        public int Reads { get; private set; }

        public int Writes { get; private set; }

        public int Deletes { get; private set; }

        public SaveReadStatus TryRead(out string content, out string failure)
        {
            var hook = BeforeRead;
            BeforeRead = null;
            hook?.Invoke();
            Reads++;
            if (ReadThrows || Due(0)) { throw new NotSupportedException("テストが起こした例外（読む）"); }
            content = ReadFailure == null ? Content ?? "" : "";
            failure = ReadFailure ?? "";
            return ReadFailure != null ? SaveReadStatus.Failed : Content == null ? SaveReadStatus.Missing : SaveReadStatus.Loaded;
        }

        public bool TryWrite(string content, out string failure)
        {
            Writes++;
            if (WriteThrows || Due(1)) { throw new NotSupportedException("テストが起こした例外（書く）"); }
            failure = WriteFailure ?? "";
            if (WriteFailure == null) { Content = content; }
            return WriteFailure == null;
        }

        public bool TryDelete(out string failure)
        {
            Deletes++;
            if (DeleteLands) { Content = null; }
            if (DeleteThrows || Due(2)) { throw new NotSupportedException("テストが起こした例外（消す）"); }
            failure = DeleteFailure ?? "";
            if (DeleteFailure == null) { Content = null; }
            return DeleteFailure == null;
        }
    }
}
