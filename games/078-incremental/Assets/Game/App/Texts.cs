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
