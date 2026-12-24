#nullable enable
using System;
using System.Runtime.CompilerServices;
using Game.Unity.Evidence;
using UnityEngine;

[assembly: InternalsVisibleTo("Games100.UnitySupport.Tests")]

namespace Game.Unity
{
    /// <summary>
    /// 遊ぶ人のセーブを、撮影とバッチ実行（差し替えを忘れたテストも）から守る判定。
    /// 保存先の型・パス・上限と、テスト用の差し替えを持つのは作品の側。
    /// </summary>
    public static class SaveIsolation
    {
        /// <summary>
        /// Awake が最初に使う保存先を選ぶ。テストが決めた保存先があれば必ずそれを使い、
        /// なければ撮影中・バッチ実行かどうか（隔離するか）を <paramref name="create"/> に渡して作る。
        /// 実際の保存先を作る・読む前に呼ぶ（読んだ後で差し替えても遅い）。
        /// </summary>
        public static T Choose<T>(T? forTests, Func<bool, T> create)
            where T : class =>
            Choose(forTests, create, EvidenceCapture.IsRunning, Application.isBatchMode);

        /// <summary>
        /// 撮影台本の始めに、Awake が最初に使った保存先が隔離されていたことを確かめる。隔離が破れていれば撮影を失敗にする。
        /// 画像が同じでも隔離の証拠にはならないので、確かめたことを撮影の記録に残す。
        /// </summary>
        public static void VerifyCapture(CaptureContext capture, bool isolated)
        {
            if (!isolated)
            {
                throw new InvalidOperationException("撮影の始めに、隔離していない保存先を読みました。");
            }

            capture.Record("firstSaveStore", "isolated");
        }

        internal static T Choose<T>(T? forTests, Func<bool, T> create, bool capturing, bool batchMode)
            where T : class =>
            forTests ?? create(capturing || batchMode);
    }
}
