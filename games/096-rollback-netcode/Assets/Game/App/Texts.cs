using Game.Core;

namespace Game.App
{
    /// <summary>画面の文言。</summary>
    public static class Texts
    {
        public const string Title = "ROLLBACK RALLY";
        public const string Subtitle = "ロールバック式オンライン対戦";
        public const string MenuGuide = "↑↓ 選択　Enter 決定　Esc 戻る";
        public const string PlayGuide = "↑↓ パドル　Esc メニュー";

        public static string[] TitleItems => new[]
        {
            "仮想相手と対戦（疑似回線）",
            "ホスト（UDP 待ち受け）",
            "参加（UDP 接続）",
            "あそびかた",
        };

        public static string[] HowToItems => new[] { "戻る" };

        public static string[] PauseItems => new[] { "つづける", "タイトルへ" };

        public static string[] ResultItems => new[] { "再戦", "タイトルへ" };

        public static string HowToBody(PongConfig config) => string.Join("\n", new[]
        {
            $"2人対戦のPong。先に{config.WinScore}点で勝利です。",
            "入力は上／なし／下の3状態。相手の入力が遅れて届く間は予測で進み、",
            "本物が届いて予測と違えば、過去へ巻き戻して再シミュレーションします。",
            "仮想相手モードは遅延・ジッタ・欠損・順序入替を注入した疑似回線で対戦します。",
            "ホスト／参加はUDP（localhost／LAN）です。IPとポートは設定アセットで指定します。",
            "",
            PlayGuide,
        });

        public static string ScoreLine(PongState state) =>
            $"{state.LeftScore} - {state.RightScore}";

        public static string MetricsLine(RollbackSession session, bool hashMismatch) =>
            $"Tick {session.CurrentTick}　ロールバック {session.RollbackCount}回" +
            $"（最大{session.MaxRollbackTicks}Tick）　予測外れ {session.PredictionMisses}回" +
            (hashMismatch ? "　ハッシュ不一致！" : string.Empty);

        public static string[] ResultLines(bool won, int wins, int losses) => new[]
        {
            won ? "勝利！" : "敗北…",
            $"通算 {wins}勝 {losses}敗",
        };
    }
}
