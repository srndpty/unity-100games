using System;
using System.Collections.Generic;

namespace SaveText
{
    /// <summary>通算記録について、今プレイヤーが選べる操作。</summary>
    public enum RecoveryAction
    {
        /// <summary>選べる操作ではない（default の値）。</summary>
        None,

        /// <summary>未保存の分を書き直す。</summary>
        Retry,

        /// <summary>読めない記録を読み直す。書かない。</summary>
        Reload,

        /// <summary>読めない記録の代わりを作る。プレイヤーに確かめてから行う。</summary>
        Remake,
    }

    /// <summary>1 回の操作の結末。保存できた・できなかったと知らせるのは <see cref="Saved"/> と <see cref="Failed"/> だけ。</summary>
    public enum RecoveryResult
    {
        /// <summary>何も試していない（default の値）。選べない操作を断ったときも。</summary>
        NotAttempted,

        /// <summary>書けた。</summary>
        Saved,

        /// <summary>書けなかった、書けたか分からない、または元の記録を守るため未保存の分が残った。</summary>
        Failed,

        /// <summary>元の記録を読めた。書いていない。</summary>
        Restored,

        /// <summary>元の記録を読めないまま。書いておらず、未保存の分もない。</summary>
        StillProtected,
    }

    /// <summary>
    /// <see cref="TallySave{T}"/> の復旧。今選べる操作を決め、選べない操作は保存領域に触れずに断り、結末を分類する。
    /// 記録の状態は持たず、毎回 <see cref="TallySave{T}"/> から求める。画面・文言・出来事は作品が決める。
    /// <list type="bullet">
    /// <item>結末は <see cref="Result"/> で受け取る。保存領域などの例外はそのまま伝えるが、そのときも先に決まるので、finally で 1 回だけ知らせる。</item>
    /// <item>merge が例外を出さない記録で使う。例外を出しうるなら、受理したかが分かる <see cref="TallySave{T}.Record(T, out bool)"/> を直接使う。</item>
    /// </list>
    /// </summary>
    public sealed class TallyRecovery<T>
        where T : struct
    {
        private readonly TallySave<T> _records;

        /// <param name="records">以後はここを通して使う。渡した側から直接書かない。</param>
        public TallyRecovery(TallySave<T> records) => _records = records ?? throw new ArgumentNullException(nameof(records));

        /// <summary>画面に出す累計。<see cref="ReadFailure"/> がある間は、今回の起動ぶんだけ。</summary>
        public T Total => _records.Total;

        /// <summary>書けたと確かめていない記録がある。</summary>
        public bool HasUnsaved => _records.HasUnsaved;

        /// <summary>元の記録を読めず、守っている理由。読めていれば null。</summary>
        public string? ReadFailure =>
            _records.Existing is ExistingSave.Unreadable or ExistingSave.Rejected or ExistingSave.Vanished
                ? _records.ExistingReason
                : null;

        /// <summary>直近の書き込みが失敗した理由。次の操作で消える。守って書かなかったときは <see cref="ReadFailure"/> だけになる。</summary>
        public string? WriteFailure { get; private set; }

        /// <summary>直近の操作の結末。</summary>
        public RecoveryResult Result { get; private set; }

        /// <summary>今選べる操作。並びは <see cref="RecoveryAction"/> の順。</summary>
        public RecoveryAction[] Available()
        {
            var actions = new List<RecoveryAction>();
            for (var action = RecoveryAction.Retry; action <= RecoveryAction.Remake; action++)
            {
                if (Can(action)) { actions.Add(action); }
            }

            return actions.ToArray();
        }

        /// <summary>1 試合ぶんを受理して保存する。例外で抜けても受理済みなので、もう一度渡さずに <see cref="Retry"/> でやり直す。</summary>
        public void Record(T delta) => Write(() => _records.Record(delta));

        /// <summary>未保存の分を書き直す。元の記録を読めていなければ、先に読み直して合算する。</summary>
        public void Retry()
        {
            if (Accept(RecoveryAction.Retry)) { Write(_records.Save); }
        }

        /// <summary>元の記録を読み直す。書かないので、例外でも <see cref="RecoveryResult.Failed"/> にはしない。</summary>
        public void Reload()
        {
            if (!Accept(RecoveryAction.Reload)) { return; }
            WriteFailure = null;
            Result = RecoveryResult.StillProtected;
            if (_records.ReloadIfProtected() == ExistingSave.Valid) { Result = RecoveryResult.Restored; }
        }

        /// <summary>
        /// 読めない記録の代わりを、未保存の分から作る（プレイヤーが確かめた 1 回だけ呼ぶ）。
        /// 先に 1 回だけ読み直し、元の記録が戻っていれば捨てずに残す。
        /// </summary>
        public void RemakeConfirmed()
        {
            if (Accept(RecoveryAction.Remake)) { Write(_records.RemakeUnlessRestored); }
        }

        private bool Can(RecoveryAction action) => action switch
        {
            RecoveryAction.Retry => HasUnsaved,

            // 未保存の分があれば、読み直しは再試行が兼ねる
            RecoveryAction.Reload => _records.Existing == ExistingSave.Unreadable && !HasUnsaved,
            RecoveryAction.Remake => _records.CanRemake,
            _ => false,
        };

        private bool Accept(RecoveryAction action)
        {
            if (Can(action)) { return true; }
            Result = RecoveryResult.NotAttempted;
            return false;
        }

        private void Write(Func<SaveWriteResult> write)
        {
            try
            {
                var result = write();
                WriteFailure = result.Status == SaveWriteStatus.Failed ? result.Reason : null;
                Result = result.Status switch
                {
                    SaveWriteStatus.Saved => RecoveryResult.Saved,
                    SaveWriteStatus.NotAttempted => RecoveryResult.Restored,
                    SaveWriteStatus.Blocked when !HasUnsaved => RecoveryResult.StillProtected,
                    _ => RecoveryResult.Failed,
                };
            }
            catch (Exception error)
            {
                WriteFailure = error.Message;
                Result = RecoveryResult.Failed;
                throw;
            }
        }
    }

    /// <summary>失敗の理由を画面に出す形にする。</summary>
    public static class FailureReason
    {
        /// <summary>改行をつぶし、長ければ中ほどを省く（OS の説明は末尾に理由がある）。</summary>
        public static string OneLine(string reason, int maxLength)
        {
            if (reason == null) { throw new ArgumentNullException(nameof(reason)); }
            if (maxLength < 1) { throw new ArgumentOutOfRangeException(nameof(maxLength)); }
            var line = reason.Replace("\r", "").Replace('\n', ' ');
            if (line.Length <= maxLength) { return line; }
            var head = maxLength / 2;
            var tail = maxLength - 1 - head;
            return line.Substring(0, head) + "…" + line.Substring(line.Length - tail);
        }
    }
}
