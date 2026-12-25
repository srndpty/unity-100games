using System;

namespace SaveText
{
    /// <summary>
    /// 通算記録。ファイルにあると分かっている分と、まだ書けていない分を別に持ち、合計は毎回この 2 つから作る。
    /// 読み直しは前者を置き換えるだけなので、何度読み直しても二重に数えない。メインスレッドから使う。単一ライターが前提。
    /// <list type="bullet">
    /// <item>merge は、empty を足しても変わらず、足す順と括り方に依らない関数にする（飽和加算・最小・最大・論理和）。引数を書き換えない。</item>
    /// <item><typeparamref name="T"/> は不変の値にする（readonly struct）。配列などの参照を入れると、渡した側の変更が保存前の記録に混ざる。</item>
    /// <item>I/O の失敗と復号の拒否は戻り値で返す。merge・encode・decode・保存領域が投げた例外はそのまま伝え、そのときもファイルと未保存の分は失わない。</item>
    /// </list>
    /// </summary>
    public sealed class TallySave<T>
        where T : struct
    {
        private readonly SaveSlot _slot;
        private readonly T _empty;
        private readonly Func<T, string> _encode;
        private readonly SaveDecoder<T> _decode;
        private readonly Func<T, T, T> _merge;
        private T _stored;
        private T _unsaved;

        /// <summary>作ると同時に 1 回読む。<paramref name="empty"/> は merge の単位元（default とは限らない）。</summary>
        public TallySave(ISaveStore store, T empty, Func<T, string> encode, SaveDecoder<T> decode, Func<T, T, T> merge)
        {
            _slot = new SaveSlot(store);
            _encode = encode ?? throw new ArgumentNullException(nameof(encode));
            _decode = decode ?? throw new ArgumentNullException(nameof(decode));
            _merge = merge ?? throw new ArgumentNullException(nameof(merge));
            _empty = empty;
            _unsaved = empty;
            _stored = _slot.Load(_decode, out var stored) == ExistingSave.Valid ? stored : empty;
            Total = _stored;
        }

        /// <summary>画面に出す累計。既存データを読めていない間は、読めた分と今回の起動ぶんだけ。</summary>
        public T Total { get; private set; }

        /// <summary>受理した記録のうち、ファイルに書けたと確かめていないものがある。</summary>
        public bool HasUnsaved { get; private set; }

        /// <summary>
        /// 受理したが、書けたと確かめていない分だけを合わせたもの（なければ empty）。「未保存が何回」のような案内に使う。
        /// <see cref="Total"/> と元の記録の差では、飽和した回数・最短・最多から求められない。
        /// </summary>
        public T Unsaved => _unsaved;

        /// <summary>既存の記録について、最後に読んで分かったこと。</summary>
        public ExistingSave Existing => _slot.Existing;

        /// <summary>既存の記録を読めない理由。読めていれば空。</summary>
        public string ExistingReason => _slot.ExistingReason;

        /// <summary>
        /// 確認の後に作り直せるか。復号を拒否した・読めなかった後に消えたときだけで、後で読めるかもしれない I/O の失敗では作り直させない。
        /// </summary>
        public bool CanRemake => _slot.Existing == ExistingSave.Rejected || _slot.Existing == ExistingSave.Vanished;

        /// <summary>
        /// 1 試合ぶんを受理して保存する。戻ってきたら、保存の成否に依らず受理済み。
        /// 例外を受け止めてやり直すなら、受理したかが分かる <see cref="Record(T, out bool)"/> を使う。
        /// </summary>
        public SaveWriteResult Record(T delta) => Record(delta, out _);

        /// <summary>
        /// 1 試合ぶんを受理して保存する。<paramref name="accepted"/> は例外で抜けたときも正しい。
        /// true なら受理済みなので、もう一度渡さずに <see cref="Save"/> でやり直す。false なら何も変わっていないので、渡し直す。
        /// 合算の例外（読み直した後の合算を含む）では false、読み込み・復号・符号化・書き込みの例外では true。
        /// </summary>
        public SaveWriteResult Record(T delta, out bool accepted)
        {
            accepted = false;
            var unsaved = _merge(_unsaved, delta);
            var total = _merge(_stored, unsaved);
            var (oldUnsaved, oldTotal, hadUnsaved) = (_unsaved, Total, HasUnsaved);
            _unsaved = unsaved;
            Total = total;
            HasUnsaved = true;
            accepted = true;
            LoadIfProtected();
            try
            {
                Total = _merge(_stored, _unsaved);
            }
            catch
            {
                // 読み直して初めて分かった既存の分と合算できなかった。受理する前に戻す
                _unsaved = oldUnsaved;
                Total = oldTotal;
                HasUnsaved = hadUnsaved;
                accepted = false;
                throw;
            }

            return Commit(_slot.Write(_encode(Total)));
        }

        /// <summary>保存し直す（記録は増えない）。既存データを読めていなければ、先に読み直す。</summary>
        public SaveWriteResult Save()
        {
            Reload();
            return Commit(_slot.Write(_encode(Total)));
        }

        /// <summary>
        /// 既存データを読めていなければ読み直す。書き込み・削除・符号化はしないので、ファイルは変わらない。
        /// 読めたら <see cref="Total"/> を元の記録と未保存の分の合算にする。未保存の分は残るので、書くには <see cref="Save"/> を呼ぶ。
        /// 既に読めている・初めから無いときは、読まずに今の状態を返す（読めた後に外で変わったことは調べない）。
        /// 読み込み・復号・合算の例外はそのまま伝え、直ってから呼び直せば続きから合算する。
        /// </summary>
        /// <returns>呼んだ後の <see cref="Existing"/>。</returns>
        public ExistingSave ReloadIfProtected()
        {
            Reload();
            return _slot.Existing;
        }

        /// <summary>
        /// 読めない記録を、まだ書けていない分から作り直す（プレイヤーが確かめた 1 回だけ呼ぶ）。0 に戻す操作ではない。
        /// 先に読み直し、読めたら捨てずに合算して書く。I/O の失敗に変わっていたら書かない。失敗しても未保存の分は残る。
        /// </summary>
        public SaveWriteResult RemakeConfirmed()
        {
            Reload();
            return WriteRemade();
        }

        /// <summary>
        /// <see cref="RemakeConfirmed"/> と同じ操作。ただし、書くか決めるのと同じ 1 回の読み直しで元の記録が戻り（既に読めている・
        /// 初めから無いときも）、未保存の分もなければ、書かずに <see cref="SaveWriteStatus.NotAttempted"/> を返す。
        /// 戻った記録は 1 バイトも変わらない。読み直してから書くまでの間に外で変わったことは分からない（単一ライターが前提）。
        /// </summary>
        public SaveWriteResult RemakeUnlessRestored()
        {
            Reload();
            return _slot.CanWrite && !HasUnsaved ? default : WriteRemade();
        }

        private SaveWriteResult WriteRemade()
        {
            var content = _encode(Total);
            return Commit(CanRemake ? _slot.WriteConfirmed(content) : _slot.Write(content));
        }

        private void Reload()
        {
            LoadIfProtected();
            Total = _merge(_stored, _unsaved);
        }

        /// <summary>既存データを読めていなければ読み直す。読めたら置き換えるだけで、足し込まない。</summary>
        private void LoadIfProtected()
        {
            if (!_slot.CanWrite && _slot.Load(_decode, out var stored) == ExistingSave.Valid) { _stored = stored; }
        }

        private SaveWriteResult Commit(SaveWriteResult result)
        {
            if (result.Saved)
            {
                _stored = Total;
                _unsaved = _empty;
                HasUnsaved = false;
            }

            return result;
        }
    }
}
