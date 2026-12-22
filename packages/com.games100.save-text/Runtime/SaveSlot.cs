using System;

namespace SaveText
{
    /// <summary>保存先にある既存データについて、最後に読んで分かったこと。</summary>
    public enum ExistingSave
    {
        /// <summary>まだ読んでいない。</summary>
        Unread,

        /// <summary>無い（読めなかったことは一度もない）。</summary>
        Missing,

        /// <summary>読めて、復号できた（または自分が書いた）。</summary>
        Valid,

        /// <summary>I/O の失敗か例外で読めない（後で読めるかもしれない）。</summary>
        Unreadable,

        /// <summary>読めたが復号を拒否した（破損・版・指紋・範囲）。</summary>
        Rejected,

        /// <summary>読めなかったデータが、その後に消えた。</summary>
        Vanished,
    }

    /// <summary>1 回の保存の結末。</summary>
    public enum SaveWriteStatus
    {
        /// <summary>保存を試していない（default の値。成功として扱わない）。</summary>
        NotAttempted,

        /// <summary>書けた。</summary>
        Saved,

        /// <summary>既存データを守るため書かなかった。</summary>
        Blocked,

        /// <summary>書こうとして失敗した。</summary>
        Failed,
    }

    /// <summary>1 回の保存の結果。通知はこの戻り値から呼び出し側が 1 回だけ行う。</summary>
    public readonly struct SaveWriteResult
    {
        private readonly string? _reason;

        internal SaveWriteResult(SaveWriteStatus status, string reason)
        {
            Status = status;
            _reason = reason;
        }

        public SaveWriteStatus Status { get; }

        /// <summary>Saved・NotAttempted なら空。</summary>
        public string Reason => _reason ?? "";

        public bool Saved => Status == SaveWriteStatus.Saved;
    }

    /// <summary>作品のコーデック。拒否したら false と理由を返し、例外にしない。</summary>
    public delegate bool SaveDecoder<T>(string content, out T value, out string reason);

    /// <summary>
    /// 1 つの保存先の既存データを守る。中身の型・形式・保存の時期・未保存の変更は知らない。単一ライターが前提。
    /// 上書きの許可は状態として持たず、<see cref="WriteConfirmed"/> の 1 回の呼び出しだけに効く。
    /// I/O の失敗と復号の拒否は戻り値で返す。例外は、引数の誤りと、保存領域・復号の関数が投げたものだけ。
    /// </summary>
    public sealed class SaveSlot
    {
        private readonly ISaveStore _store;

        public SaveSlot(ISaveStore store) => _store = store ?? throw new ArgumentNullException(nameof(store));

        public ExistingSave Existing { get; private set; }

        /// <summary>Unreadable・Rejected・Vanished の理由。それ以外は空。</summary>
        public string ExistingReason { get; private set; } = "";

        /// <summary>確認なしで書いてよいか。</summary>
        public bool CanWrite => Existing == ExistingSave.Missing || Existing == ExistingSave.Valid;

        /// <summary>プレイヤーに確かめれば書けるか（読めなかった・拒否した・消えた）。</summary>
        public bool NeedsConfirm => Existing != ExistingSave.Unread && !CanWrite;

        /// <summary>
        /// 読む。<paramref name="value"/> は Valid を返したときだけ意味を持つ（ほかは default）。
        /// 保存領域か復号が例外を投げたら、状態を Unreadable にしてそのまま伝えるので、前の Valid を根拠に書けない。
        /// </summary>
        public ExistingSave Load<T>(SaveDecoder<T> decode, out T value)
        {
            if (decode == null) { throw new ArgumentNullException(nameof(decode)); }
            var wasProtected = NeedsConfirm;
            value = default!;
            Set(ExistingSave.Unreadable, "読み込みを終えられませんでした");
            switch (_store.TryRead(out var content, out var failure))
            {
                case SaveReadStatus.Missing:
                    return wasProtected
                        ? Set(ExistingSave.Vanished, "読めなかったセーブが見つからなくなりました")
                        : Set(ExistingSave.Missing, "");
                case SaveReadStatus.Loaded:
                    if (!decode(content, out var decoded, out var reason)) { return Set(ExistingSave.Rejected, Describe(reason)); }
                    value = decoded;
                    return Set(ExistingSave.Valid, "");
                default:
                    return Set(ExistingSave.Unreadable, Describe(failure));
            }
        }

        /// <summary>書く。既存データを読めていなければ Blocked。</summary>
        public SaveWriteResult Write(string content) => CanWrite ? Store(content) : Blocked(content);

        /// <summary>
        /// プレイヤーが既存データを捨てると確かめた、この 1 回だけ書く。失敗しても許可は残らない。
        /// 確認の対象がない（読めている・まだ読んでいない）ときは書かずに Blocked を返す。
        /// </summary>
        public SaveWriteResult WriteConfirmed(string content) => NeedsConfirm ? Store(content) : Blocked(content);

        /// <summary>終わった試合のセーブを消す。読めないデータは消さない（確認付きの口は持たない）。</summary>
        public bool Delete(out string failure)
        {
            if (!CanWrite)
            {
                failure = BlockedReason;
                return false;
            }

            if (!_store.TryDelete(out failure))
            {
                failure = Describe(failure);
                return false;
            }

            Set(ExistingSave.Missing, "");
            return true;
        }

        private string BlockedReason => Existing == ExistingSave.Unread ? "まだ読み込んでいません"
            : CanWrite ? "既存のセーブの状態が変わりました"
            : ExistingReason;

        private SaveWriteResult Blocked(string content)
        {
            Require(content);
            return new SaveWriteResult(SaveWriteStatus.Blocked, BlockedReason);
        }

        private SaveWriteResult Store(string content)
        {
            Require(content);
            if (!_store.TryWrite(content, out var failure)) { return new SaveWriteResult(SaveWriteStatus.Failed, Describe(failure)); }
            Set(ExistingSave.Valid, "");
            return new SaveWriteResult(SaveWriteStatus.Saved, "");
        }

        /// <summary>保存領域やコーデックが理由を返さなくても、画面の案内が空にならないようにする。</summary>
        private static string Describe(string? reason) => string.IsNullOrEmpty(reason) ? "理由は分かりません" : reason!;

        private static void Require(string content)
        {
            if (string.IsNullOrEmpty(content)) { throw new ArgumentException("空のセーブは書けません", nameof(content)); }
        }

        private ExistingSave Set(ExistingSave state, string reason)
        {
            Existing = state;
            ExistingReason = reason;
            return state;
        }
    }
}
