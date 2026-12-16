using Game.Core;

namespace Game.App
{
    /// <summary>画面の文言。</summary>
    public static class Texts
    {
        public const string Title = "ECHOWALK";
        public const string Subtitle = "音を頼りに進む迷路";
        public const string MenuGuide = "↑↓ 選択　Enter 決定　Esc 戻る";
        public const string PlayGuide =
            "WASD 移動　マウス 視点　Shift ゆっくり　Space 反響ピン　H 補助表示　F1 音響表示　Esc メニュー";

        public static string[] TitleItems(bool hasSave) => hasSave
            ? new[] { "つづきから", "最初から", "あそびかた" }
            : new[] { "最初から", "あそびかた" };

        public static string[] HowToItems => new[] { "戻る" };

        public static string[] PauseItems => new[] { "つづける", "保存する", "保存してタイトルへ" };

        public static string[] StageClearItems => new[] { "次の問へ" };

        public static string[] ResultItems => new[] { "もう一度", "タイトルへ" };

        public static string HowToBody(EchoConfig config) => string.Join("\n", new[]
        {
            "暗い迷路で、ゴールの鐘の音を頼りに進みます。",
            "鐘は近いほど大きく、右にあるほど右から聞こえます。",
            "壁に遮られると小さくこもります。開けた方向ほど澄んで聞こえます。",
            "水音と風音は目印です。Space の反響ピンは壁までの距離を返りの音で知らせます。",
            $"全 {config.StageCount} 問。問が進むほど迷路は広くなります。",
            "",
            PlayGuide,
            "音が出せないときは H で補助表示（方向と距離）が出ます。",
            "保存は1スロット。",
        });

        public static string StageLine(EchoRun run) =>
            $"第 {run.Stage + 1} 問 / {run.Config.StageCount}　衝突 {run.Collisions}";

        public static string[] ResultLines(EchoRun run)
        {
            var seconds = run.TotalTicks / 60;
            return new[]
            {
                "すべての問を解きました。",
                $"時間 {seconds / 60}:{seconds % 60:D2}",
                $"壁への衝突 {run.TotalCollisions} 回",
                $"シード {run.Seed}",
            };
        }

        public static string CueLine(string name, SoundCue cue) =>
            $"{name}: パン {cue.PanPermille}　音量 {cue.GainPermille}　帯域 {cue.CutoffHz}Hz　遮蔽 {cue.Occlusions} 枚";
    }
}
