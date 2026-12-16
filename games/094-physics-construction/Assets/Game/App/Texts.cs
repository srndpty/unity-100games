using Game.Core;

namespace Game.App
{
    /// <summary>画面の文言。</summary>
    public static class Texts
    {
        public const string Title = "CONTRAPTION";
        public const string Subtitle = "部品を組んで課題を解く";
        public const string MenuGuide = "↑↓ 選択　Enter 決定　Esc 戻る";
        public const string EditGuide =
            "クリック 置く　右クリック 消す　1〜8・ホイール・下の札 部品選択　R 実行　Tab 課題切替　Esc メニュー";
        public const string RunGuide = "←→ 車輪　↑ プロペラ　R 編集に戻る　Esc メニュー";

        public static string[] TitleItems(bool hasSave) => hasSave
            ? new[] { "つづきから", "最初から", "あそびかた" }
            : new[] { "最初から", "あそびかた" };

        public static string[] HowToItems => new[] { "戻る" };

        public static string[] PauseItems => new[] { "つづける", "保存する", "保存してタイトルへ" };

        public const string RetrySave = "保存し直す";

        /// <summary>結果の画面の項目。保存できていなければ先頭に保存し直す項目を出す。</summary>
        public static string[] ResultItems(bool unsaved) => unsaved
            ? new[] { RetrySave, "もう一度", "タイトルへ" }
            : new[] { "もう一度", "タイトルへ" };

        /// <summary>保存できていない進捗があるときの知らせ（次の課題・結果の画面でも消さない）。</summary>
        public static string UnsavedNotice(string failure) =>
            $"達成の記録を保存できていません（{failure}）。保存し直さずにタイトルへ戻ると失われます。";

        public static string HowToBody(ContraptionConfig config)
        {
            var lines = new System.Collections.Generic.List<string>
            {
                "部品をグリッドに置いて機械を組み、実行して課題を解きます。",
                "隣り合う部品は自動で接続されます。コアに繋がっていない部品は落ちます。",
                "",
            };
            for (var i = 1; i <= Parts.KindCount; i++)
            {
                var part = (Part)i;
                lines.Add($"{i}. {Parts.Name(part)}（コスト {Parts.Cost(part)}）");
            }

            lines.Add("");
            lines.Add($"課題は {config.ChallengeCount} つ。コアがゴール旗に届けば達成です。");
            lines.Add(EditGuide);
            lines.Add(RunGuide);
            lines.Add("構造は課題ごとに保存されます（1スロット）。");
            return string.Join("\n", lines);
        }

        public static string ChallengeLine(int challenge, Machine machine, bool cleared) =>
            $"課題 {challenge + 1}: {Challenges.Name(challenge)}　" +
            $"コスト {machine.TotalCost()} / {Challenges.Budget(challenge)}" +
            (cleared ? "　達成済み" : string.Empty);

        /// <summary>
        /// 実行中のコアからゴール旗までの残り（m、切り上げ、0 未満にしない）。
        /// カメラがコアを追うので、画面だけでは進んでいるかが分かりにくい。
        /// </summary>
        public static int RemainingMeters(Simulation simulation)
        {
            var core = simulation.CoreParticle();
            if (core == null)
            {
                return 0;
            }

            var remaining = Challenges.GoalX(simulation.Challenge) - core.X;
            return remaining <= 0 ? 0 : (remaining + 4095) / 4096;
        }

        public static string RunLine(Simulation simulation) =>
            $"ゴールまで {RemainingMeters(simulation)}m";

        public static string[] ResultLines(long totalTicks)
        {
            var seconds = totalTicks / 60;
            return new[]
            {
                "すべての課題を達成しました。",
                $"実行時間の合計 {seconds / 60}:{seconds % 60:D2}",
            };
        }
    }
}
