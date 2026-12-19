using System.Globalization;
using Game.Core;

namespace Game.App
{
    /// <summary>画面の文字列。</summary>
    public static class Texts
    {
        public const string Title = "ELEMENT SHRINE";
        public const string Subtitle = "システミック・アクション";
        public const string MenuGuide = "↑↓ 選択　Enter 決定　Esc 戻る";
        public const string PlayGuide =
            "WASD 移動　マウス 視点　1 火　2 水　3 風　4 電気　E 作用　Esc メニュー";

        public static string[] TitleItems => new[] { "スタート", "あそびかた" };

        public static string HowToBody() => string.Join(
            "\n",
            "素材の作用を使って祠の祭壇を目指す。",
            "木は燃えて浮く、金属と水は電気を通す、水は火を消す、風は火を広げる。",
            "解法はひとつではない。橋を渡るか、燃やして板で渡るか。",
            "通電も金属箱からでも、水路からでもよい。");

        public static string EffectName(Effect effect) => effect switch
        {
            Effect.Fire => "火",
            Effect.Water => "水",
            Effect.Wind => "風",
            _ => "電気",
        };

        public static string StatusLine(Shrine shrine, Effect selected)
        {
            string Mark(bool ok) => ok ? "○" : "×";
            return $"道具：{EffectName(selected)}　" +
                $"橋{Mark(shrine.CanCross)} 通電{Mark(shrine.DoorPowered)} " +
                $"リフト{Mark(shrine.LiftReady)} 合図{Mark(shrine.SignalLit)} " +
                $"祭壇{Mark(shrine.CanReachAltar)}";
        }

        public static string[] ResultLines(int clears, int solutions) => new[]
        {
            "祭壇に到達した！",
            $"通算{clears.ToString(CultureInfo.InvariantCulture)}回クリア" +
            $"／解法{solutions.ToString(CultureInfo.InvariantCulture)}種を記録",
        };
    }
}
