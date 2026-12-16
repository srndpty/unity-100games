using Game.Core;

namespace Game.App
{
    /// <summary>画面の文言。</summary>
    public static class Texts
    {
        public const string Title = "ORBITAL";
        public const string Subtitle = "軌道投入ミッション";
        public const string MenuGuide = "↑↓ 選択　Enter 決定　Esc 戻る";
        public const string FlightGuide =
            "←→ 姿勢　Shift/Ctrl スロットル　Space 推力　1/2/3 時間加速　P 予測線　R リトライ　Esc メニュー";

        public static string[] TitleItems(bool hasSave) => hasSave
            ? new[] { "つづきから", "最初から", "あそびかた" }
            : new[] { "最初から", "あそびかた" };

        public static string[] HowToItems => new[] { "戻る" };

        public static string[] PauseItems => new[] { "つづける", "保存する", "保存してタイトルへ" };

        public static string[] ResultItems => new[] { "もう一度", "タイトルへ" };

        public static string HowToBody(OrbitConfig config)
        {
            var lines = new System.Collections.Generic.List<string>
            {
                "地表から打ち上げ、指定の軌道に入れてください。大気はありません。",
                "真上へ進むだけでは落ちます。高度を稼いだら横へ倒して速度を稼ぐのが鍵です。",
                "予測線と近点・遠点を見ながら噴射を調整してください。",
                "",
            };
            for (var i = 0; i < config.MissionCount; i++)
            {
                lines.Add($"ミッション {i + 1}: {Missions.Name(i)}（{Missions.Condition(i)}）");
            }

            lines.Add("");
            lines.Add(FlightGuide);
            lines.Add("条件を満たした状態をしばらく維持すると達成です。保存は1スロット。");
            return string.Join("\n", lines);
        }

        public static string MissionLine(int mission, bool cleared) =>
            $"ミッション {mission + 1}: {Missions.Name(mission)}　{Missions.Condition(mission)}" +
            (cleared ? "　達成済み" : string.Empty);

        public static string ElementsLine(Spacecraft ship)
        {
            var elements = ship.Elements();
            return $"高度 {ship.Altitude:F0}　速度 {ship.Speed:F1}　" +
                $"近点 {elements.PeriapsisAlt:F0}　遠点 {elements.ApoapsisAlt:F0}　" +
                $"離心率 {elements.Eccentricity:F3}　燃料 {ship.Fuel / (double)Spacecraft.Scale:F0}";
        }

        public static string[] ResultLines(int totalTicks)
        {
            var seconds = totalTicks / 60;
            return new[]
            {
                "すべてのミッションを達成しました。",
                $"飛行時間の合計 {seconds / 60}:{seconds % 60:D2}",
            };
        }
    }
}
