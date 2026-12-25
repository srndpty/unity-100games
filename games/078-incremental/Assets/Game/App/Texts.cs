using System.Globalization;
using Game.Core;

namespace Game.App
{
    public static class Texts
    {
        public static string Refusal(RefusalReason reason) => reason switch
        {
            RefusalReason.None => "",
            RefusalReason.GoalAlreadyReached => "目標生産量に到達済みです。",
            RefusalReason.InvalidIndex => "対象が不正です。",
            RefusalReason.InsufficientFunds => "歯車が足りません。",
            RefusalReason.AlreadyPurchased => "この強化は購入済みです。",
            RefusalReason.LockedUpgrade => "対象の施設を先に購入してください。",
            RefusalReason.MaxOwnedReached => "所持上限に達しています。",
            RefusalReason.NegativeElapsedTime => "端末時刻が前回保存より前のためオフライン進行を拒否しました。",
            _ => "操作できません。",
        };

        public static string OfflineBanner(OfflineResult result) => result.Status switch
        {
            OfflineStatus.Applied => $"オフライン進行：{FormatDuration(result.AppliedSeconds)} で +{DecimalMath.FormatShort(result.Produced)} 歯車を生産しました。",
            OfflineStatus.AppliedClamped => $"オフライン進行（上限 {FormatDuration(result.AppliedSeconds)} で計上）：+{DecimalMath.FormatShort(result.Produced)} 歯車を生産しました。",
            OfflineStatus.RejectedNegative => $"警告：経過時間が負（{result.RawElapsedSeconds} 秒）のためオフライン進行を拒否しました。",
            _ => "",
        };

        /// <summary>タイトル：既存のセーブを読めない。知らせることがなければ空。</summary>
        public static string CannotRead(SaveSlotStatus status, string reason) => status switch
        {
            SaveSlotStatus.IoFailed => $"セーブの読み込みに失敗しました：{reason}\nセーブは元のまま残っています。このまま始めると、保存を保留します。",
            SaveSlotStatus.Corrupted => $"セーブデータが壊れています：{reason}\nファイルは元のまま残っています。作り直す前に確かめます。",
            SaveSlotStatus.Vanished => $"{reason}。\n作り直す前に確かめます。",
            _ => "",
        };

        /// <summary>タイトル：「無い・読めない」と見せたセーブが読めた。</summary>
        public static string FoundSave(IncrementalGame saved) => $"セーブが見つかりました（{Describe(saved)}）。「つづきから」で始められます。";

        /// <summary>プレイ中：保存を保留している。</summary>
        public static string SaveHeld(SaveSlotStatus status) => status switch
        {
            SaveSlotStatus.IoFailed => "保存を保留中：既存のセーブを読めません（K で読み直して保存）",
            SaveSlotStatus.Valid => "保存を保留中：別のセーブが見つかりました（K で上書きを確認）",
            _ => "保存を保留中：既存のセーブが壊れているか、消えています（K で作り直しを確認）",
        };

        /// <summary>保存を試し始めてから結末が分かるまでの文。例外で抜けたときだけ画面に残る。</summary>
        public const string SaveUnfinished = "保存を終えられませんでした。今の進行はまだ保存できていません。";

        /// <summary>「続きから」の精算・引き継ぎを書き始めてから結末が分かるまでの文。例外で抜けたときだけ画面に残る。</summary>
        public const string ContinueUnfinished = "セーブを書き終えられなかったため、読み込みを中止しました。";

        /// <summary>結果画面：保存できていない理由と、次にできること。</summary>
        public static string ResultUnsaved(string failure, string hold)
        {
            var reason = failure.Length > 0 ? failure : "クリア状態の保存が未完了です。";
            return reason + "\n" + (hold.Length > 0 ? hold : "K でもう一度保存できます。");
        }

        public static string OverwriteQuestion(ConfirmKind kind, SaveSlotStatus status, string reason, IncrementalGame? saved)
        {
            var target = saved != null ? $"今あるセーブ（{Describe(saved)}）は失われます。"
                : status == SaveSlotStatus.Vanished ? $"{reason}。新しいセーブを作ります。"
                : status == SaveSlotStatus.Corrupted ? $"壊れているセーブ（{reason}）は失われます。"
                : "今あるセーブは失われます。";
            return target + (kind == ConfirmKind.StartNew ? "\n最初から始めて上書きしますか？" : "\n今の進行で上書きしますか？");
        }

        public static string OverwriteStopped(string reason) => $"上書きしていません：{reason}";

        private static string Describe(IncrementalGame game) =>
            $"累計 {DecimalMath.FormatShort(game.TotalProduced)} 歯車・施設 {game.TotalFacilitiesOwned()} 基";

        public static string FormatDuration(long totalSeconds)
        {
            if (totalSeconds < 0) { totalSeconds = 0; }
            var hours = totalSeconds / 3600;
            var minutes = (totalSeconds % 3600) / 60;
            var seconds = totalSeconds % 60;
            if (hours > 0)
            {
                return string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}:{2:00}", hours, minutes, seconds);
            }

            return string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}", minutes, seconds);
        }
    }
}
