using System;

namespace SaveText
{
    /// <summary>
    /// プレイヤーに上書きを確かめている相手。確認を開いた時点の <see cref="SnapshotSave{T}.AskOverwrite"/> だけが作り、
    /// それを作った <see cref="SnapshotSave{T}"/> での 1 回の決定（上書きか、その相手の引き継ぎ）にだけ使える。
    /// </summary>
    public sealed class OverwriteTicket
    {
        internal OverwriteTicket(ExistingSave existing, string? content)
        {
            Existing = existing;
            Content = content;
        }

        internal ExistingSave Existing { get; }

        internal string? Content { get; }
    }

    /// <summary>
    /// 1 回の保存・引き継ぎで自分のものになったセーブを、消してよい権限。成功した <see cref="SnapshotSave{T}"/> だけが作る。
    /// 次に保存・引き継ぎが成功するか、削除が完了すると失効する（書いた文字列が同じでも、前の権限では消せない）。
    /// </summary>
    public sealed class SaveOwnership
    {
        internal SaveOwnership(object owner, string content)
        {
            Owner = owner;
            Content = content;
        }

        /// <summary>自分のものになったときの文字列。消すのは、保存先がこれと同じときだけ。</summary>
        public string Content { get; }

        internal object Owner { get; }
    }

    /// <summary>1 回の削除の結末。</summary>
    public enum SaveDeleteStatus
    {
        /// <summary>削除を試していない（default の値、別の <see cref="SnapshotSave{T}"/> の権限）。成功として扱わない。</summary>
        NotAttempted,

        /// <summary>権限のセーブはもう無い（消した、または既に無かった）。</summary>
        Deleted,

        /// <summary>権限のセーブは残っていない（別のセーブに替わった、または権限が失効している）ので、何も消さなかった。やり直さなくてよい。</summary>
        Replaced,

        /// <summary>読めない・消せない。権限のセーブが残っているかもしれないので、同じ権限でやり直せる。</summary>
        Failed,
    }

    /// <summary>1 回の削除の結果。</summary>
    public readonly struct SaveDeleteResult
    {
        private readonly string? _reason;

        internal SaveDeleteResult(SaveDeleteStatus status, string reason)
        {
            Status = status;
            _reason = reason;
        }

        public SaveDeleteStatus Status { get; }

        /// <summary>権限のセーブは残っていないと分かり、やり直さなくてよい（Deleted・Replaced）。ほかの値では権限を捨てない。</summary>
        public bool Completed => Status == SaveDeleteStatus.Deleted || Status == SaveDeleteStatus.Replaced;

        /// <summary>Deleted と default なら空。</summary>
        public string Reason => _reason ?? "";
    }

    /// <summary>
    /// 進行のスナップショット（続きから遊ぶ、1 つだけのセーブ）。既存のセーブが「今の進行のもの」と分かっているときだけ、確かめずに書く。
    /// 今の進行・未保存の判定・保存の時期・画面・案内の文は知らない。メインスレッドから使う。単一ライターが前提。
    /// <list type="bullet">
    /// <item>今の進行のものとみなすのは、起動の時から読めていた・<see cref="TryTake(out T)"/> で引き継いだ・自分で書いたセーブだけ。
    /// 「無い・読めない」と見た後に読めたセーブは <see cref="Found"/> として守る。</item>
    /// <item><typeparamref name="T"/> は可変でよい。復号の関数は毎回新しい値を返す。<see cref="TryTake(out T)"/> で渡した値は手放し、渡した側だけが持つ。</item>
    /// <item>消せるのは、保存・引き継ぎに成功したときに受け取った <see cref="SaveOwnership"/> のセーブだけ。最後の 1 つだけが有効。</item>
    /// <item>I/O の失敗と復号の拒否は戻り値で返す。復号の関数・保存領域が投げた例外はそのまま伝え、そのときも守りは外れない。</item>
    /// </list>
    /// </summary>
    public sealed class SnapshotSave<T>
        where T : class
    {
        private const string FoundReason = "別のセーブが見つかりました";

        private readonly SaveSlot _slot;
        private readonly SaveDecoder<T> _decode;
        private OverwriteTicket? _open;
        private SaveOwnership? _owned;

        /// <summary>作ると同時に 1 回読む。</summary>
        public SnapshotSave(ISaveStore store, SaveDecoder<T> decode)
        {
            _slot = new SaveSlot(store);
            _decode = decode ?? throw new ArgumentNullException(nameof(decode));
            Reload();
        }

        /// <summary>既存のセーブについて、最後に読んで分かったこと。</summary>
        public ExistingSave Existing => _slot.Existing;

        /// <summary>既存のセーブを読めない理由。読めていれば空。</summary>
        public string ExistingReason => _slot.ExistingReason;

        /// <summary>最後に読んだ・書いた文字列そのもの（復号を拒否したときも）。無い・読めないなら null。</summary>
        public string? Content { get; private set; }

        /// <summary>最後に読めた中身。案内に使うだけで、書き換えない。引き継いだ・書いた・読めなかった後は null。</summary>
        public T? Stored { get; private set; }

        /// <summary>
        /// 「無い・読めない」と見ていたセーブが読めるようになり、まだ引き継いでも上書きしてもいない。最後に読めたときだけ true。
        /// また読めなくなると false になるが、守りは <see cref="IsProtected"/> で続く。無くなったら守るものがないので、どちらも false になる。
        /// </summary>
        public bool Found { get; private set; }

        /// <summary>既存のセーブを守っている（<see cref="Write(string)"/> は書かない）。<see cref="Found"/> のほか、読めない・拒否した・消えたときも true。</summary>
        public bool IsProtected => _slot.NeedsConfirm || Found;

        /// <summary>確かめれば上書きできるか。後で読めるかもしれない I/O の失敗では、確かめても上書きさせない。</summary>
        public bool CanAskOverwrite => IsProtected && Existing != ExistingSave.Unreadable;

        private bool IsOwn => Existing == ExistingSave.Valid && !Found;

        /// <summary>読み直す。書き込み・削除をせず、渡した進行にも、開いている確認の相手にも触れない。</summary>
        /// <returns>呼んだ後の <see cref="Existing"/>。</returns>
        public ExistingSave Reload()
        {
            var foreign = Found || Existing == ExistingSave.Missing || _slot.NeedsConfirm;
            Stored = null;
            Content = null;
            Found = false;
            if (_slot.Load<T>(Decode, out var stored) == ExistingSave.Valid)
            {
                Stored = stored;
                Found = foreign;
            }

            return Existing;
        }

        /// <summary>
        /// 「続きから」。読めた中身を渡して手放し、以後はそのセーブを今の進行のものとして確かめずに書く。
        /// 今の進行のものと分かっていなければ、先に読み直す（案内した後の変化を見落とさない）。
        /// </summary>
        /// <returns>読めるセーブがなければ false。</returns>
        public bool TryTake(out T value) => TryTake(out value, out _);

        /// <summary><see cref="TryTake(out T)"/> と同じ。true のとき、引き継いだセーブを消せる権限も渡す（false なら null）。</summary>
        public bool TryTake(out T value, out SaveOwnership? ownership)
        {
            ownership = null;
            if (!IsOwn || Stored == null) { Reload(); }
            value = Stored!;
            if (Stored == null) { return false; }
            ownership = HandOver();
            return true;
        }

        /// <summary>
        /// 確認の画面で、上書きの代わりに「見つかったセーブを使う」と決めたときに 1 回だけ呼ぶ。
        /// 1 回だけ読み直し、読めた文字列が確かめた相手と同じときだけ、比べたその値を引き継ぐ（<see cref="TryTake(out T)"/> は今あるものを引き継ぐので、
        /// 先に比べても別のセーブを受け取りうる）。違えば何も引き継がず、見つけたセーブの守りも外れない。
        /// 券は、引き継げた・違った・読めない・例外のどれでも使い切る。使い終えた・やめた・別の保存先の券では、何も読まない。
        /// </summary>
        public bool TryTakeConfirmed(OverwriteTicket ticket, out T value)
        {
            value = null!;
            if (ticket == null) { throw new ArgumentNullException(nameof(ticket)); }
            if (!ReferenceEquals(_open, ticket)) { return false; }
            _open = null;
            Reload();
            if (Stored == null || !string.Equals(ticket.Content, Content, StringComparison.Ordinal)) { return false; }
            value = Stored;
            HandOver();
            return true;
        }

        /// <summary>
        /// 確かめずに保存する。今の進行のものと分かっていなければ先に読み直し、守るべきセーブがあれば書かずに Blocked を返す。
        /// そのとき <see cref="CanAskOverwrite"/> なら、<see cref="AskOverwrite"/> で上書きを確かめられる。
        /// </summary>
        public SaveWriteResult Write(string content) => Write(content, out _);

        /// <summary><see cref="Write(string)"/> と同じ。Saved のとき、書いたセーブを消せる権限も渡す（ほかは null で、前の権限は有効のまま）。</summary>
        public SaveWriteResult Write(string content, out SaveOwnership? ownership)
        {
            ownership = null;
            Require(content);
            if (!IsOwn) { Reload(); }
            return IsProtected ? Blocked(Found ? FoundReason : ExistingReason) : Commit(_slot.Write(content), content, out ownership);
        }

        /// <summary>
        /// 上書きを確かめ始める。相手は、画面で説明する今の <see cref="Existing"/> と <see cref="Content"/> に固定する（読み直さない）。
        /// 前に開いた確認は使えなくなる。確かめる相手がなければ null。
        /// </summary>
        public OverwriteTicket? AskOverwrite() => _open = CanAskOverwrite ? new OverwriteTicket(Existing, Content) : null;

        /// <summary>確認をやめる。渡した券はもう使えない。</summary>
        public void CancelOverwrite() => _open = null;

        /// <summary>
        /// プレイヤーが上書きを決めたときに 1 回だけ呼ぶ。直前に読み直し、確かめた相手と状態か文字列が違えば書かずに Blocked を返す。
        /// 券は、書けた・書けなかった・例外のどれでも使い切る。使い終えた・やめた・別の保存先の券では、何も読まず書かない。
        /// </summary>
        public SaveWriteResult WriteConfirmed(OverwriteTicket ticket, string content) => WriteConfirmed(ticket, content, out _);

        /// <summary><see cref="WriteConfirmed(OverwriteTicket, string)"/> と同じ。Saved のとき、書いたセーブを消せる権限も渡す（ほかは null）。</summary>
        public SaveWriteResult WriteConfirmed(OverwriteTicket ticket, string content, out SaveOwnership? ownership)
        {
            ownership = null;
            if (ticket == null) { throw new ArgumentNullException(nameof(ticket)); }
            if (!ReferenceEquals(ticket, _open)) { return Blocked("この確認はもう使えません"); }
            _open = null;
            Require(content);
            Reload();
            if (Existing == ExistingSave.Unreadable) { return Blocked(ExistingReason); }
            if (Existing != ticket.Existing || !string.Equals(Content, ticket.Content, StringComparison.Ordinal))
            {
                return Blocked("確かめている間に、既存のセーブが変わりました");
            }

            return Commit(_slot.NeedsConfirm ? _slot.WriteConfirmed(content) : _slot.Write(content), content, out ownership);
        }

        /// <summary>
        /// 自分のセーブを消す。直前に読み直し、権限を得たときの文字列と違えば消さない。
        /// 読んだだけ・見つけただけのセーブには権限がないので、消すには先に <see cref="TryTake(out T, out SaveOwnership)"/> で引き継ぐ。
        /// Failed・例外の後も権限は有効で、同じ権限でやり直せる。失効した権限と別の保存先の権限では、何も読まず消さない。
        /// </summary>
        public SaveDeleteResult Delete(SaveOwnership ownership)
        {
            if (ownership == null) { throw new ArgumentNullException(nameof(ownership)); }
            if (!ReferenceEquals(ownership.Owner, this)) { return new SaveDeleteResult(SaveDeleteStatus.NotAttempted, "別の保存先のセーブです"); }
            if (!ReferenceEquals(ownership, _owned)) { return new SaveDeleteResult(SaveDeleteStatus.Replaced, "このセーブはもう残っていません"); }
            Reload();
            if (Existing == ExistingSave.Unreadable) { return new SaveDeleteResult(SaveDeleteStatus.Failed, ExistingReason); }
            if (Content != null && !string.Equals(Content, ownership.Content, StringComparison.Ordinal))
            {
                // 今の進行のものではないと分かったので、以後の Write からも守る
                Found = Existing == ExistingSave.Valid;
                _owned = null;
                return new SaveDeleteResult(SaveDeleteStatus.Replaced, Found ? FoundReason : ExistingReason);
            }

            if (Content != null)
            {
                if (!_slot.Delete(out var failure)) { return new SaveDeleteResult(SaveDeleteStatus.Failed, failure); }
                Content = null;
                Stored = null;
                Found = false;
            }

            _open = null;
            _owned = null;
            return new SaveDeleteResult(SaveDeleteStatus.Deleted, "");
        }

        /// <summary>読めた中身を手放し、以後は今の進行のものとして扱う。</summary>
        private SaveOwnership HandOver()
        {
            Stored = null;
            Found = false;
            _open = null;
            return _owned = new SaveOwnership(this, Content!);
        }

        private static SaveWriteResult Blocked(string reason) => new(SaveWriteStatus.Blocked, reason);

        private static void Require(string content)
        {
            if (string.IsNullOrEmpty(content)) { throw new ArgumentException("空のセーブは書けません", nameof(content)); }
        }

        private SaveWriteResult Commit(SaveWriteResult result, string content, out SaveOwnership? ownership)
        {
            ownership = null;
            if (result.Saved)
            {
                Content = content;
                Stored = null;
                Found = false;
                _open = null;
                ownership = _owned = new SaveOwnership(this, content);
            }

            return result;
        }

        private bool Decode(string content, out T value, out string reason)
        {
            Content = content;
            if (!_decode(content, out value, out reason)) { return false; }
            if (value == null) { throw new InvalidOperationException("復号の関数が、成功なのに null を返しました"); }
            return true;
        }
    }
}
