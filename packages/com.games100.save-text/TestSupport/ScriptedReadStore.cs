using System;
using System.Collections.Generic;

namespace SaveText.TestSupport
{
    /// <summary>予定する 1 回の読み込みの結果。</summary>
    public sealed class ScriptedRead
    {
        /// <summary>記録がない。</summary>
        public static readonly ScriptedRead Missing = new(SaveReadStatus.Missing, "", "");

        private ScriptedRead(SaveReadStatus status, string content, string failure) => (Status, Content, Failure) = (status, content, failure);

        public SaveReadStatus Status { get; }

        public string Content { get; }

        public string Failure { get; }

        /// <summary>読めた（中身が正しいとは限らない）。</summary>
        public static ScriptedRead Loaded(string content) => new(SaveReadStatus.Loaded, content, "");

        /// <summary>読み込み自体の失敗。</summary>
        public static ScriptedRead Failed(string failure) => new(SaveReadStatus.Failed, "", failure);
    }

    /// <summary>
    /// テスト用。読み込みの結果を、予定した順に 1 回ずつ返す。
    /// 予定するまでの読み込みと、書き込み・消去は、包んだ保存先へそのまま渡す。
    /// 予定を使い切った後の読み込みは例外にする（最後の結果を繰り返すと、余分な読み込みに気づけない）。
    /// 回数を数えるときは <see cref="ProbeStore"/> で包む。
    /// </summary>
    public sealed class ScriptedReadStore : ISaveStore
    {
        private readonly ISaveStore _inner;
        private Queue<ScriptedRead>? _reads;

        public ScriptedReadStore(ISaveStore inner) => _inner = inner ?? throw new ArgumentNullException(nameof(inner));

        /// <summary>まだ読まれていない予定の数。</summary>
        public int Remaining => _reads?.Count ?? 0;

        /// <summary>以後の読み込みの結果を決める。残っている予定は捨てる。</summary>
        public void Script(params ScriptedRead[] reads) => _reads = new Queue<ScriptedRead>(reads);

        public SaveReadStatus TryRead(out string content, out string failure)
        {
            if (_reads == null) { return _inner.TryRead(out content, out failure); }
            if (_reads.Count == 0) { throw new InvalidOperationException("予定にない読み込み"); }
            var read = _reads.Dequeue();
            (content, failure) = (read.Content, read.Failure);
            return read.Status;
        }

        public bool TryWrite(string content, out string failure) => _inner.TryWrite(content, out failure);

        public bool TryDelete(out string failure) => _inner.TryDelete(out failure);
    }
}
