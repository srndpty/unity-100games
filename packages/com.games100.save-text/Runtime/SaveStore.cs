using System;
using System.IO;
using System.Text;

namespace SaveText
{
    public enum SaveReadStatus
    {
        /// <summary>記録がない。</summary>
        Missing,

        /// <summary>読み込めた（中身が正しいかはコーデックが判定する）。</summary>
        Loaded,

        /// <summary>保存領域の読み込み自体に失敗した。</summary>
        Failed,
    }

    /// <summary>保存領域。I/O の失敗は例外ではなく結果と理由で返し、呼び出し側が画面に伝える。</summary>
    public interface ISaveStore
    {
        SaveReadStatus TryRead(out string content, out string failure);

        bool TryWrite(string content, out string failure);

        /// <summary>記録を消す（なければ何もしない）。</summary>
        bool TryDelete(out string failure);
    }

    /// <summary>メモリ上の保存領域（テスト用）。失敗を注入できる。</summary>
    public sealed class MemorySaveStore : ISaveStore
    {
        public string? Content { get; set; }

        /// <summary>読み込みの失敗を起こす。</summary>
        public string? ReadFailure { get; set; }

        /// <summary>書き込み・消去の失敗を起こす。</summary>
        public string? WriteFailure { get; set; }

        public int Writes { get; private set; }

        public SaveReadStatus TryRead(out string content, out string failure)
        {
            content = "";
            failure = "";
            if (ReadFailure != null)
            {
                failure = ReadFailure;
                return SaveReadStatus.Failed;
            }

            if (Content == null) { return SaveReadStatus.Missing; }
            content = Content;
            return SaveReadStatus.Loaded;
        }

        public bool TryWrite(string content, out string failure)
        {
            if (WriteFailure != null)
            {
                failure = WriteFailure;
                return false;
            }

            Content = content;
            Writes++;
            failure = "";
            return true;
        }

        public bool TryDelete(out string failure)
        {
            if (WriteFailure != null)
            {
                failure = WriteFailure;
                return false;
            }

            Content = null;
            failure = "";
            return true;
        }
    }

    /// <summary>
    /// ファイルの保存領域。書き込みごとに別名の一時ファイルへ書いてから原子的に置き換える。
    /// <list type="bullet">
    /// <item>保証すること：操作と操作の間で止まっても、古い記録か新しい記録のどちらかが完全な形で残る。同じパスへ 2 つのプロセスが同時に書いても、互いの一時ファイルは混ざらない（最後に置き換えた方が残る）。</item>
    /// <item>保証しないこと：電源断を含む永続性（一時ファイルはディスクへ書き出してから置き換えるが、置き換え自体の永続化までは確かめない）。書き込みと削除を同時に行ったときの順序（単一ライターを前提にする）。</item>
    /// <item>存在の確認（File.Exists）はしない。権限がないときも false を返し「無い」と区別できないので、読み込み・削除を直接試し、ファイル・フォルダが無いときだけ「無い」とする。</item>
    /// </list>
    /// 置き場所の決定（persistentDataPath・撮影中の一時領域）は Unity 層が行う。
    /// </summary>
    public sealed class FileSaveStore : ISaveStore
    {
        private readonly UTF8Encoding _utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

        public FileSaveStore(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath))
            {
                throw new ArgumentException("セーブファイルのパスが空です。", nameof(filePath));
            }

            FilePath = Path.GetFullPath(filePath);
        }

        public string FilePath { get; }

        /// <summary>この保存領域が書く一時ファイルの名前の形（保存先.〈32 桁〉.tmp）。</summary>
        public string TempPattern => Path.GetFileName(FilePath) + ".*.tmp";

        public SaveReadStatus TryRead(out string content, out string failure)
        {
            content = "";
            failure = "";
            try
            {
                content = File.ReadAllText(FilePath, _utf8NoBom);
                return SaveReadStatus.Loaded;
            }
            catch (FileNotFoundException)
            {
                return SaveReadStatus.Missing;
            }
            catch (DirectoryNotFoundException)
            {
                return SaveReadStatus.Missing;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                content = "";
                failure = ex.Message;
                return SaveReadStatus.Failed;
            }
        }

        public bool TryWrite(string content, out string failure)
        {
            // 書き込みごとに別名の一時ファイルを使い、成功・失敗に関わらず自分が作ったものだけを片付ける
            var temp = FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                var dir = Path.GetDirectoryName(FilePath);
                if (!string.IsNullOrEmpty(dir)) { Directory.CreateDirectory(dir); }
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    var bytes = _utf8NoBom.GetBytes(content ?? "");
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(flushToDisk: true);
                }

                try
                {
                    File.Replace(temp, FilePath, destinationBackupFileName: null);
                }
                catch (FileNotFoundException)
                {
                    // 置き換える先がまだ無い（最初の書き込み）
                    File.Move(temp, FilePath);
                }

                failure = "";
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                failure = ex.Message;
                return false;
            }
            finally
            {
                TryRemoveTemp(temp);
            }
        }

        public bool TryDelete(out string failure)
        {
            try
            {
                // 無いファイルの File.Delete は何もしない。フォルダが無いときも記録は無い
                File.Delete(FilePath);
            }
            catch (DirectoryNotFoundException)
            {
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                failure = ex.Message;
                return false;
            }

            failure = "";
            return true;
        }

        private static void TryRemoveTemp(string temp)
        {
            try
            {
                File.Delete(temp);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                // 片付けの失敗は保存の結果を変えない（自分の一時ファイルが残るだけ）
            }
        }
    }
}
