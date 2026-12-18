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

        public static string[] UnsavedItems => new[] { "保存を再試行", "未保存の記録を破棄してタイトルへ" };

        public static string[] ResultItems => new[] { "もう一度", "タイトルへ" };

        public static string HowToBody(OrbitConfig config)
        {
            var lines = new System.Collections.Generic.List<string>
            {
                "Space で発進し、指定の軌道に入れてください。大気はありません。",
                "真上へ進むだけでは落ちます。高度を稼いだら横へ倒して速度を稼ぐのが鍵です。",
                "条件を満たした数値は緑色の「OK」に変わります。予測線を見ながら噴射を調整してください。",
                "",
            };
            for (var i = 0; i < config.MissionCount; i++)
            {
                lines.Add($"ミッション {i + 1}: {Missions.Name(i)}（{Missions.Condition(i)}）");
            }

            lines.Add("");
            lines.Add(FlightGuide);
            lines.Add("条件を満たした状態を5 秒間維持すると達成です。自動で 1 周したら Enter で進みます。");
            return string.Join("\n", lines);
        }

        public static string MissionLine(int mission) =>
            $"ミッション {mission + 1}  {Missions.Name(mission)}　{Missions.Condition(mission)}";

        public static string FlightTime(long ticks)
        {
            var seconds = ticks / 60;
            return $"{seconds / 60}:{seconds % 60:D2}";
        }
    }
}
