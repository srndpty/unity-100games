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
    /// ファイルの保存領域。一時ファイルに書いてから原子的に置き換える（途中で止まっても古い記録か新しい記録のどちらかが残る）。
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

        private string TempPath => FilePath + ".tmp";

        public SaveReadStatus TryRead(out string content, out string failure)
        {
            content = "";
            failure = "";
            try
            {
                if (!File.Exists(FilePath)) { return SaveReadStatus.Missing; }
                content = File.ReadAllText(FilePath, _utf8NoBom);
                return SaveReadStatus.Loaded;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                failure = ex.Message;
                return SaveReadStatus.Failed;
            }
        }

        public bool TryWrite(string content, out string failure)
        {
            try
            {
                var dir = Path.GetDirectoryName(FilePath);
                if (!string.IsNullOrEmpty(dir)) { Directory.CreateDirectory(dir); }
                File.WriteAllText(TempPath, content ?? "", _utf8NoBom);
                if (File.Exists(FilePath))
                {
                    File.Replace(TempPath, FilePath, destinationBackupFileName: null);
                }
                else
                {
                    File.Move(TempPath, FilePath);
                }

                failure = "";
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                failure = ex.Message;
                return false;
            }
        }

        public bool TryDelete(out string failure)
        {
            try
            {
                if (File.Exists(FilePath)) { File.Delete(FilePath); }
                if (File.Exists(TempPath)) { File.Delete(TempPath); }
                failure = "";
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                failure = ex.Message;
                return false;
            }
        }
    }
}
