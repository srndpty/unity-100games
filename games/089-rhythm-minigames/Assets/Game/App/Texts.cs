using Game.Core;

namespace Game.App
{
    /// <summary>画面の文言。ゲームの名前は譜面の title を使う。</summary>
    public static class Texts
    {
        public const string Title = "ビート ポケット";
        public const string Start = "あそぶ";
        public const string Begin = "はじめる";
        public const string Resume = "つづける";
        public const string ToList = "一覧へ";
        public const string Retry = "もう一度";
        public const string ApplyOffset = "ずれを補正に反映";
        public const string Measure = "ずれを測る";
        public const string Entry = "補正値を入力";
        public const string MeasureAgain = "もう一度測る";
        public const string ToTitle = "タイトルへ";
        public const string Decide = "決定";
        public const string Cancel = "やめる";
        public const string MeasureHowTo = "クリックに合わせて Space を押す（最初の 1 小節は数えるだけ）。押した時刻と音のずれの中央値を補正値にする。Esc でやめる。";
        public const string EntryEmpty = "数字を入力してください。";
        public const string EntryRange = "−200〜300 ms の範囲で入力してください。";

        public static string TapSoundName(TapSound mode) => mode switch
        {
            TapSound.OnChart => "譜面どおり",
            TapSound.Off => "なし",
            _ => "押した時",
        };

        public static string TapSoundItem(TapSound mode) => "打鍵音：" + TapSoundName(mode);

        public const string TapSoundHint = "Bluetooth など補正が大きい環境では、押した時に鳴らす音は必ずその分遅れて聞こえる。打鍵音を「譜面どおり」にすると、押す音を曲と同じ時刻に鳴らす（押さなくても鳴る）。";

        public static string Keys(GameKind kind) => kind switch
        {
            GameKind.Mimic => "Space",
            GameKind.Hold => "Space（押して、離す）",
            GameKind.Side => "F（左）／ J（右）",
            GameKind.Pose => "← ↑ ↓ →",
            _ => "Space",
        };

        public static string HowTo(GameKind kind) => kind switch
        {
            GameKind.Mimic => "手本のリズムが鳴ったら、次の小節で同じリズムを Space でまねる。",
            GameKind.Hold => "合図の 1 拍後に Space を押して溜め、離す合図の拍で離す。早く離すと失敗。",
            GameKind.Side => "1 拍前の合図の音で来る側が分かる。低い音は左（F）、高い音は右（J）。",
            GameKind.Pose => "1 小節かけて見せる向きを覚えて、次の小節の同じ拍で矢印キーで返す。",
            _ => "クリックの間（8 分の裏）で Space を押す。クリックが止まっても数え続ける。",
        };

        public static string RankName(Rank rank) => rank switch
        {
            Rank.Superb => "見事",
            Rank.Pass => "合格",
            Rank.Retry => "もう一度",
            _ => "―",
        };

        public static string Grade(Grade grade) => grade switch
        {
            Game.Core.Grade.Good => "良",
            Game.Core.Grade.Fair => "可",
            Game.Core.Grade.Miss => "ミス",
            _ => string.Empty,
        };

        /// <summary>サンプルを ms の文字列にする（符号付き、小数 1 桁）。</summary>
        public static string Ms(long samples) =>
            (samples / (double)Clock.SamplesPerMs).ToString("+0.0;-0.0;0.0", System.Globalization.CultureInfo.InvariantCulture) + " ms";

        public static string Offset(int ms) =>
            (ms > 0 ? "+" : string.Empty) + ms.ToString(System.Globalization.CultureInfo.InvariantCulture) + " ms";
    }
}
