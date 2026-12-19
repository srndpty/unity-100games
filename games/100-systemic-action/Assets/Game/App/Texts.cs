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
            "WASD 移動　Space ジャンプ　1 火　2 水　3 風　4 電気　Tab 対象　E 放つ　Esc ポーズ";

        public static string[] TitleItems => new[] { "スタート", "あそびかた" };

        public static string HowToBody() => string.Join(
            "\n",
            "素材の作用を使って祠の祭壇を目指す。",
            "火は狙った木に着火、水は消火。燃えている木に風を当てると隣へ火が移る。",
            "解法はひとつではない。橋を渡るか、燃やして板で渡るか。",
            "金属箱か水路に電気を流し、対岸の接点にもう一度電気を使う。",
            "板を浮かせるか、松明・反射板で合図する。",
            "仕掛けがそろったら、扉の先の祭壇へ歩く。");

        public static string EffectName(Effect effect) => effect switch
        {
            Effect.Fire => "火",
            Effect.Water => "水",
            Effect.Wind => "風",
            _ => "電気",
        };

        public static string Objective(Shrine shrine, CrossingRoute route) =>
            route == CrossingRoute.None && shrine.CrossingLost
                ? "橋と板が燃え尽きた。Escから最初からやり直そう" :
            route != CrossingRoute.None && shrine.AltarReady ? "開いた扉の先へ。祭壇まで歩こう" :
            !shrine.SourcePowered ? "金属箱か水路に電気を流そう" :
            route == CrossingRoute.None && !shrine.CanCross ? "対岸へ渡る足場を作ろう" :
            !shrine.DoorPowered ? "対岸に渡り、接点に電気を使おう" : "リフトを動かすか、合図を灯そう";

        public static string ImpactLine(string name, Impact impact)
        {
            var change = impact.Change;
            var message = change == Change.None ? impact.Reason :
                (change & Change.BurnedOut) != 0 ? "燃え尽きた" :
                (change & Change.Doused) != 0 ? "火が消えた" :
                (change & Change.Floated) != 0 ? "浮き上がった" :
                (change & Change.Powered) != 0 ? "電気が流れた" :
                (change & Change.Ignited) != 0 ? "火がついた" :
                (change & Change.Moved) != 0 ? "風で動いた" :
                (change & Change.Fanned) != 0 ? "風が火を広げた" : "水に濡れた";
            return $"{name}　{message}";
        }

        public static string StatusLine(Shrine shrine, Effect selected)
        {
            string Mark(bool ok) => ok ? "○" : "×";
            return $"道具：{EffectName(selected)}　" +
                $"橋{Mark(shrine.CanCross)} 通電{Mark(shrine.DoorPowered)} " +
                $"リフト{Mark(shrine.LiftReady)} 合図{Mark(shrine.SignalLit)} " +
                $"祭壇{Mark(shrine.AltarReady)}";
        }

        public static string[] ResultLines(int clears, int solutions, bool floatedRoute = false) => new[]
        {
            "祭壇に到達した！",
            floatedRoute ? "今回の経路　浮いた板" : "今回の経路　木の橋",
            $"通算{clears.ToString(CultureInfo.InvariantCulture)}回クリア" +
            $"／解法{solutions.ToString(CultureInfo.InvariantCulture)}種を記録",
        };
    }
}
