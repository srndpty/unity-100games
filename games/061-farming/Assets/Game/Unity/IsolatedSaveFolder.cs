#nullable enable
using System;
using System.IO;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// バッチ実行・撮影で使う、この実行だけの一時フォルダ。名前に GUID を付けるので、強制終了で残った前の実行のセーブは読まない。
    /// 同じ実行の中ではシーンを読み直しても同じ場所で、終了時に自分のフォルダだけを消す。
    /// </summary>
    public static class IsolatedSaveFolder
    {
        private static string? _current;

        /// <summary>この実行の一時フォルダ。初めて使うときに場所を決め、終了時の片付けを予約する。</summary>
        public static string Current
        {
            get
            {
                if (_current == null)
                {
                    _current = Path.Combine(Application.temporaryCachePath, "hidamari_isolated_" + Guid.NewGuid().ToString("N"));
                    Application.quitting += OnQuitting;
                }

                return _current;
            }
        }

        /// <summary>
        /// フォルダを消す。使用中・権限がないときは、場所と理由を警告に残して続ける（終了を止めない）。それ以外の例外は隠さない。
        /// </summary>
        public static void Delete(string folder, Action<string> delete)
        {
            try
            {
                delete(folder);
            }
            catch (DirectoryNotFoundException)
            {
                // 一度も保存しなかった実行には、フォルダがない
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Debug.LogWarning($"一時セーブのフォルダを消せませんでした（{folder}）：{e.GetType().Name} {e.Message}");
            }
        }

        /// <summary>Domain Reload を切ったエディタでは静的な値が残る。前の実行のフォルダを次の実行で使わない。</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Forget()
        {
            Application.quitting -= OnQuitting;
            _current = null;
        }

        private static void OnQuitting()
        {
            var folder = _current;
            Forget();
            if (folder != null) { Delete(folder, path => Directory.Delete(path, recursive: true)); }
        }
    }
}
