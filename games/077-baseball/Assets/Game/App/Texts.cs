using System;
using Game.Core;

namespace Game.App
{
    /// <summary>画面の文言。規則の数値は設定から作る（文と規則が食い違わないように、070）。</summary>
    public static class Texts
    {
        public const string Title = "さんにん野球";

        public static string TeamName(BallGame game, int team) => game == null ? throw new ArgumentNullException(nameof(game)) : game.Team(team).Name;

        public static string KindName(PitchKind kind) => kind switch
        {
            PitchKind.Straight => "ストレート",
            PitchKind.Curve => "カーブ",
            PitchKind.Slow => "遅い球",
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

        public static string ResultName(PlateResult result) => result switch
        {
            PlateResult.Strikeout => "三振",
            PlateResult.Walk => "四球",
            PlateResult.GroundOut => "ゴロアウト",
            PlateResult.FlyOut => "フライアウト",
            PlateResult.InfieldHit => "内野安打",
            PlateResult.OneBaseHit => "ヒット",
            PlateResult.TwoBaseHit => "ツーベース",
            PlateResult.ThreeBaseHit => "スリーベース",
            PlateResult.HomeRun => "ホームラン！",
            _ => throw new ArgumentOutOfRangeException(nameof(result)),
        };

        public static string CallName(PitchCall call) => call switch
        {
            PitchCall.CalledStrike => "ストライク",
            PitchCall.Ball => "ボール",
            PitchCall.SwingingStrike => "空振り",
            PitchCall.Foul => "ファウル",
            PitchCall.InPlay => string.Empty,
            _ => string.Empty,
        };

        public static string BattedName(BattedKind kind) => kind switch
        {
            BattedKind.Grounder => "ゴロ",
            BattedKind.Liner => "ライナー",
            BattedKind.Fly => "フライ",
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

        public static string InningLabel(int inning, HalfInning half) => $"{inning + 1}回{(half == HalfInning.Top ? "表" : "裏")}";

        /// <summary>今の場面の案内（HUD の下の帯）。受け付けるかから決める（016）。</summary>
        public static string Prompt(BallFlow flow)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            if (flow.CanStartPitch) { return $"1/2/3：球種（{KindName(flow.SelectedKind)}）　矢印：コース　Space：投げる"; }
            if (flow.CanRelease) { return "Space：ゲージが満ちたところで離す"; }
            if (flow.HumanBats && flow.Game != null && (flow.Game.Phase == BallPhase.PitchSelect || flow.Game.Phase == BallPhase.Windup)) { return "矢印：ミートカーソル　球が来たら Space で振る"; }
            if (flow.CanSwing) { return "矢印：ミートカーソル　Space：振る"; }
            return "F：早送り　Esc：一時停止";
        }

        /// <summary>遊び方の本文（数は設定から）。</summary>
        public static string HowTo(BallConfig config)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            return $"{config.Innings} イニング、各チーム打者 3 人。あなたのチームが先攻です。\n"
                + "表：打つ。矢印でミートカーソル（円）を球の通る所へ動かし、Space で振る。\n"
                + $"　円の外・時機のずれ {config.TimingWindow} Tick 超えは空振り。球の上を叩くとゴロ、下を叩くとフライ。早いと引っ張り、遅いと流し。\n"
                + "裏：投げる。1/2/3 で球種、矢印でコース、Space で投げ始め、ゲージが満ちたところでもう一度 Space。ずれるほど球がぶれる。\n"
                + $"走塁と守備は自動。3 アウトで攻守交代、{config.Innings} 回で同点は引き分け。\n"
                + "F：早送り　Esc：一時停止　Space で始める";
        }

        /// <summary>出来事の知らせ（空なら知らせない）。</summary>
        public static string Describe(BallGame game, GameEvent e)
        {
            if (game == null) { throw new ArgumentNullException(nameof(game)); }
            return e.Kind switch
            {
                GameEventKind.PlateStarted => $"{game.Team(e.Value).Batter(e.Extra).Name} の打席",
                GameEventKind.Called => CallName((PitchCall)e.Value),
                GameEventKind.Contact => BattedName((BattedKind)e.Value),
                GameEventKind.PlateEnded => ResultName((PlateResult)e.Value),
                GameEventKind.Scored => $"{game.Team(e.Value).Name} 得点！",
                GameEventKind.RunsCancelled => e.Extra == 1 ? "3 アウト目のゴロアウト：得点は数えません" : string.Empty,
                GameEventKind.HalfEnded => $"攻守交代　{InningLabel(e.Value, (HalfInning)e.Extra)}",
                GameEventKind.GameEnded => Outcome(game),
                _ => string.Empty,
            };
        }

        /// <summary>結果の見出し（人のチームから見た勝ち・負け・引き分け）。</summary>
        public static string Outcome(BallGame game)
        {
            if (game == null) { throw new ArgumentNullException(nameof(game)); }
            var score = $"{game.Runs(0)} - {game.Runs(1)}";
            return game.Winner switch
            {
                GameWinner.Visitors => $"勝ち！ {score}",
                GameWinner.Home => $"負け… {score}",
                GameWinner.Draw => $"引き分け {score}",
                _ => score,
            };
        }
    }
}
