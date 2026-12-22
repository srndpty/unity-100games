using System;

namespace SaveText
{
    /// <summary>
    /// プレイヤーに上書きを確かめている相手。確認を開いた時点の <see cref="SnapshotSave{T}.AskOverwrite"/> だけが作り、
    /// それを作った <see cref="SnapshotSave{T}"/> への 1 回の書き込みにだけ使える。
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
    /// 進行のスナップショット（続きから遊ぶ、1 つだけのセーブ）。既存のセーブが「今の進行のもの」と分かっているときだけ、確かめずに書く。
    /// 今の進行・未保存の判定・保存の時期・画面・案内の文は知らない。メインスレッドから使う。単一ライターが前提。
    /// <list type="bullet">
    /// <item>今の進行のものとみなすのは、起動の時から読めていた・<see cref="TryTake"/> で引き継いだ・自分で書いたセーブだけ。
    /// 「無い・読めない」と見た後に読めたセーブは <see cref="Found"/> として守る。</item>
    /// <item><typeparamref name="T"/> は可変でよい。復号の関数は毎回新しい値を返す。<see cref="TryTake"/> で渡した値は手放し、渡した側だけが持つ。</item>
    /// <item>I/O の失敗と復号の拒否は戻り値で返す。復号の関数・保存領域が投げた例外はそのまま伝え、そのときも守りは外れない。</item>
    /// </list>
    /// </summary>
    public sealed class SnapshotSave<T>
        where T : class
    {
        private readonly SaveSlot _slot;
        private readonly SaveDecoder<T> _decode;
        private OverwriteTicket? _open;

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

        /// <summary>既存のセーブを守っている（<see cref="Write"/> は書かない）。<see cref="Found"/> のほか、読めない・拒否した・消えたときも true。</summary>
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
        public bool TryTake(out T value)
        {
            if (!IsOwn || Stored == null) { Reload(); }
            value = Stored!;
            if (Stored == null) { return false; }
            Stored = null;
            Found = false;
            _open = null;
            return true;
        }

        /// <summary>
        /// 確かめずに保存する。今の進行のものと分かっていなければ先に読み直し、守るべきセーブがあれば書かずに Blocked を返す。
        /// そのとき <see cref="CanAskOverwrite"/> なら、<see cref="AskOverwrite"/> で上書きを確かめられる。
        /// </summary>
        public SaveWriteResult Write(string content)
        {
            Require(content);
            if (!IsOwn) { Reload(); }
            return IsProtected ? Blocked(Found ? "別のセーブが見つかりました" : ExistingReason) : Commit(_slot.Write(content), content);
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
        public SaveWriteResult WriteConfirmed(OverwriteTicket ticket, string content)
        {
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

            return Commit(_slot.NeedsConfirm ? _slot.WriteConfirmed(content) : _slot.Write(content), content);
        }

        private static SaveWriteResult Blocked(string reason) => new(SaveWriteStatus.Blocked, reason);

        private static void Require(string content)
        {
            if (string.IsNullOrEmpty(content)) { throw new ArgumentException("空のセーブは書けません", nameof(content)); }
        }

        private SaveWriteResult Commit(SaveWriteResult result, string content)
        {
            if (result.Saved)
            {
                Content = content;
                Stored = null;
                Found = false;
                _open = null;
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
