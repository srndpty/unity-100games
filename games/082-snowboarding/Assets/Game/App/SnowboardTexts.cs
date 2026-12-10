using System.Globalization;
using Game.Core;

namespace Game.App
{
    /// <summary>HUD・結果画面・操作説明の文言整形。</summary>
    public static class SnowboardTexts
    {
        public const string GameTitle = "SLOPE LINE";
        public const string ControlsHint = "A/D: 旋回・スピン  |  W: 前傾加速  |  S: ブレーキ  |  Space: ジャンプ  |  J: Indy  |  K: Method  |  L: Backflip  |  Esc: 停止";

        public static string FormatTrickName(TrickKind kind) =>
            kind switch
            {
                TrickKind.IndyGrab => "INDY GRAB",
                TrickKind.MethodGrab => "METHOD GRAB",
                TrickKind.Spin360 => "SPIN 360",
                TrickKind.Backflip => "BACKFLIP",
                _ => string.Empty,
            };

        public static string FormatFailureReason(LandingFailureReason reason) =>
            reason switch
            {
                LandingFailureReason.GrabNotReleased => "WIPEOUT! GRAB HELD",
                LandingFailureReason.BadPitch => "WIPEOUT! BAD PITCH",
                LandingFailureReason.BadYaw => "WIPEOUT! SIDEWAYS",
                LandingFailureReason.ObstacleHit => "CRASH! ROCK HIT",
                _ => string.Empty,
            };

        public static string FormatTime(int ticks)
        {
            var totalTenths = ticks * 10 / SnowboardConfig.TicksPerSecond;
            var minutes = totalTenths / 600;
            var seconds = (totalTenths / 10) % 60;
            var tenths = totalTenths % 10;
            return string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}.{2:0}", minutes, seconds, tenths);
        }

        public static string FormatStars(int stars) =>
            stars switch
            {
                3 => "★★★",
                2 => "★★☆",
                1 => "★☆☆",
                _ => "☆☆☆",
            };

        public static string FormatOutcomeTitle(RunOutcome outcome) =>
            outcome switch
            {
                RunOutcome.Completed => "COURSE CLEAR!",
                RunOutcome.TimeExpired => "TIME UP",
                _ => string.Empty,
            };
    }
}
