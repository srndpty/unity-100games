using System;

namespace SaveText.TestSupport
{
    /// <summary>
    /// テスト用。保存先を包み、呼ばれた回数を数え、決めた失敗・例外だけを起こす。
    /// <list type="bullet">
    /// <item><c>…Calls</c> は呼ばれた回数。成功・失敗・例外（直前の処理が投げた例外も）の全てで増える。
    /// 成功した回数は <see cref="SuccessfulWrites"/> だけ。<see cref="MemorySaveStore.Writes"/> も成功した回数なので、取り違えないこと。</item>
    /// <item>1 回の呼び出しの順序は、数える（<c>ThrowAt…</c> の残りも進める）→ 直前の処理 → 例外 → 失敗 → 包んだ保存先 → 直後の処理。
    /// 例外と失敗の両方を決めたら例外になる。直前の処理が投げた例外は、どちらよりも優先する。</item>
    /// <item>起こした例外・失敗では、包んだ保存先を呼ばない（<see cref="DeleteLands"/> だけは別）。何も決めていなければ、引数・結果・例外をそのまま通す。</item>
    /// </list>
    /// </summary>
    public sealed class ProbeStore : ISaveStore
    {
        private readonly ISaveStore _inner;
        private int _throwAtRead;
        private int _throwAtWrite;
        private int _throwAtDelete;

        /// <summary>メモリ上の保存先を包む（null は記録なし）。</summary>
        public ProbeStore(string? content = null)
            : this(new MemorySaveStore { Content = content })
        {
        }

        public ProbeStore(ISaveStore inner) => _inner = inner ?? throw new ArgumentNullException(nameof(inner));

        /// <summary>包んでいるメモリ上の保存先。その WriteFailure は書き込みと消去の両方を失敗させる。</summary>
        public MemorySaveStore Memory => _inner as MemorySaveStore ?? throw new InvalidOperationException("メモリ上の保存先を包んでいません");

        /// <summary>メモリ上の保存先の中身。ここを読み書きしても回数には数えない。</summary>
        public string? Content { get => Memory.Content; set => Memory.Content = value; }

        /// <summary>読み込みが呼ばれた回数（Loaded・Missing・Failed・例外の全て）。</summary>
        public int ReadCalls { get; private set; }

        /// <summary>書き込みが呼ばれた回数（失敗・例外も）。</summary>
        public int WriteCalls { get; private set; }

        /// <summary>消去が呼ばれた回数（失敗・例外と、記録がなくて何も消さなかった正常終了も）。</summary>
        public int DeleteCalls { get; private set; }

        /// <summary>包んだ保存先が書けたと返した回数。</summary>
        public int SuccessfulWrites { get; private set; }

        /// <summary>null でない間、読み込みがこの理由で失敗する。</summary>
        public string? ReadFailure { get; set; }

        /// <summary>null でない間、書き込みがこの理由で失敗する（消去には効かない）。</summary>
        public string? WriteFailure { get; set; }

        /// <summary>null でない間、消去がこの理由で失敗する。</summary>
        public string? DeleteFailure { get; set; }

        /// <summary>true の間、読み込みのたびに例外を投げる。</summary>
        public bool ReadThrows { get; set; }

        /// <summary>true の間、書き込みのたびに例外を投げる。</summary>
        public bool WriteThrows { get; set; }

        /// <summary>true の間、消去のたびに例外を投げる。</summary>
        public bool DeleteThrows { get; set; }

        /// <summary>
        /// 消去の失敗・例外を起こすとき、実際には消してから起こす。包んだ保存先が消せなければ「消えたのに失敗」にならないので、
        /// <see cref="InvalidOperationException"/> で知らせる（<see cref="LastInjected"/> には入らない）。包んだ保存先の例外はそのまま通す。
        /// </summary>
        public bool DeleteLands { get; set; }

        /// <summary>今から数えて何回目の読み込みで、1 回だけ例外を投げるか（1 が次の呼び出し。0 は投げない）。
        /// 直前の処理が投げた呼び出しも 1 回に数える。直前の処理の中で決めると、その次の呼び出しから数える。</summary>
        public int ThrowAtRead { get => _throwAtRead; set => _throwAtRead = NotNegative(value); }

        /// <summary>今から数えて何回目の書き込みで、1 回だけ例外を投げるか。</summary>
        public int ThrowAtWrite { get => _throwAtWrite; set => _throwAtWrite = NotNegative(value); }

        /// <summary>今から数えて何回目の消去で、1 回だけ例外を投げるか。</summary>
        public int ThrowAtDelete { get => _throwAtDelete; set => _throwAtDelete = NotNegative(value); }

        /// <summary>最後に起こした例外。包んだ保存先が投げた例外はここに入らないので、同じ物かどうかで見分けられる。</summary>
        public Exception? LastInjected { get; private set; }

        /// <summary>次の読み込みの直前に 1 回だけ行う（続けて行うなら、処理の中で設定し直す）。</summary>
        public Action? BeforeRead { get; set; }

        /// <summary>次の書き込みの直前に 1 回だけ行う。失敗・例外になる書き込みでも行う。</summary>
        public Action? BeforeWrite { get; set; }

        /// <summary>次に書けた直後に 1 回だけ行う。書けなかったときは行わず、書けるまで残る。</summary>
        public Action? AfterWrite { get; set; }

        public SaveReadStatus TryRead(out string content, out string failure)
        {
            ReadCalls++;
            var due = Due(ref _throwAtRead);
            var before = BeforeRead;
            BeforeRead = null;
            before?.Invoke();
            if (due || ReadThrows) { throw Inject($"読む {ReadCalls}"); }
            if (ReadFailure == null) { return _inner.TryRead(out content, out failure); }
            content = "";
            failure = ReadFailure;
            return SaveReadStatus.Failed;
        }

        public bool TryWrite(string content, out string failure)
        {
            WriteCalls++;
            var due = Due(ref _throwAtWrite);
            var before = BeforeWrite;
            BeforeWrite = null;
            before?.Invoke();
            if (due || WriteThrows) { throw Inject($"書く {WriteCalls}"); }
            if (WriteFailure != null)
            {
                failure = WriteFailure;
                return false;
            }

            if (!_inner.TryWrite(content, out failure)) { return false; }
            SuccessfulWrites++;
            var after = AfterWrite;
            AfterWrite = null;
            after?.Invoke();
            return true;
        }

        public bool TryDelete(out string failure)
        {
            DeleteCalls++;
            var throws = Due(ref _throwAtDelete) || DeleteThrows;
            if (!throws && DeleteFailure == null) { return _inner.TryDelete(out failure); }
            if (DeleteLands && !_inner.TryDelete(out var reason))
            {
                throw new InvalidOperationException($"DeleteLands の前提が成り立たない：包んだ保存先が消せなかった（{reason}）");
            }

            if (throws) { throw Inject($"消す {DeleteCalls}"); }
            failure = DeleteFailure!;
            return false;
        }

        private static bool Due(ref int remaining) => remaining > 0 && --remaining == 0;

        private static int NotNegative(int value) =>
            value >= 0 ? value : throw new ArgumentOutOfRangeException(nameof(value), "回数は 0 以上");

        // 保存領域が結果に変えない種類の例外を使う（製品のコードが握りつぶしていないことを確かめるため）
        private Exception Inject(string message) => LastInjected = new NotSupportedException(message);
    }
}
