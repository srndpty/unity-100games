using System;
using System.Collections.Generic;
using System.Text;
using Game.Core;

namespace Game.App
{
    /// <summary>画面の文言。規則の数値は設定から作る（文と規則が食い違わないように、070）。</summary>
    public static class Texts
    {
        public const string Title = "ころころ双六";

        public const string RollPrompt = "サイコロを選んで Space で振る（← 通常 / → 小）";

        public static string SeatName(int seat) => seat == 0 ? "あなた" : $"CPU {seat}";

        public static string SquareName(SquareKind kind) => kind switch
        {
            SquareKind.Start => "スタート",
            SquareKind.Blue => "青",
            SquareKind.Red => "赤",
            SquareKind.Lucky => "幸運",
            SquareKind.Forward => "進む",
            SquareKind.Back => "戻る",
            SquareKind.Swap => "入れ替え",
            SquareKind.Donate => "寄付",
            SquareKind.Rest => "休み",
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

        /// <summary>マスの効果の説明（遊び方と止まったときの知らせ）。</summary>
        public static string SquareEffect(SquareKind kind, PartyConfig config)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            return kind switch
            {
                SquareKind.Start => $"ちょうど止まるとコイン +{config.GoalBonus}（通過は +{config.LapBonus}）",
                SquareKind.Blue => $"コイン +{config.BlueCoins}",
                SquareKind.Red => $"コイン −{config.RedCoins}",
                SquareKind.Lucky => $"コイン +{config.LuckyMin}〜+{config.LuckyMax}",
                SquareKind.Forward => $"{config.ForwardSteps} マス進む",
                SquareKind.Back => $"{config.BackSteps} マス戻る",
                SquareKind.Swap => "誰か 1 人と位置を入れ替える",
                SquareKind.Donate => $"他の全員に {config.DonateCoins} 枚ずつ払う",
                SquareKind.Rest => "次の自分の番を休む",
                _ => throw new ArgumentOutOfRangeException(nameof(kind)),
            };
        }

        /// <summary>盤のマスの札（短い 1 行。数は設定から）。</summary>
        public static string SquareTag(SquareKind kind, PartyConfig config)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            return kind switch
            {
                SquareKind.Start => "スタート",
                SquareKind.Blue => $"青 +{config.BlueCoins}",
                SquareKind.Red => $"赤 −{config.RedCoins}",
                SquareKind.Lucky => "幸運",
                SquareKind.Forward => $"進む {config.ForwardSteps}",
                SquareKind.Back => $"戻る {config.BackSteps}",
                SquareKind.Swap => "入れ替え",
                SquareKind.Donate => "寄付",
                SquareKind.Rest => "休み",
                _ => throw new ArgumentOutOfRangeException(nameof(kind)),
            };
        }

        public static string DieName(DieKind kind) => kind switch
        {
            DieKind.Normal => "通常（1〜6）",
            DieKind.Small => "小（1〜3）",
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

        public static string Order(PartyMatch match)
        {
            if (match == null) { throw new ArgumentNullException(nameof(match)); }
            var names = new string[PartyConfig.Players];
            for (var i = 0; i < names.Length; i++) { names[i] = SeatName(match.OrderAt(i)); }
            return "手番の順：" + string.Join(" → ", names);
        }

        public static string Round(int round, int rounds) => $"ラウンド {round + 1} / {rounds}";

        /// <summary>出来事の知らせ（知らせにしない出来事は空）。</summary>
        public static string Describe(PartyEvent e, BoardLayout board, PartyConfig config)
        {
            if (board == null) { throw new ArgumentNullException(nameof(board)); }
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            var who = e.Seat >= 0 ? SeatName(e.Seat) : string.Empty;
            return e.Kind switch
            {
                PartyEventKind.RoundStarted => Round(e.Value, config.Rounds),
                PartyEventKind.Rolled => $"{who}：{DieName((DieKind)e.Extra)} で {e.Value}",
                PartyEventKind.PassedStart => $"{who}：スタートを通過 コイン +{config.LapBonus}",
                PartyEventKind.Landed => $"{who}：{SquareName((SquareKind)e.Extra)}のマス（{SquareEffect((SquareKind)e.Extra, config)}）",
                PartyEventKind.Goal => $"{who}：ゴール！ {e.Value} 周目",
                PartyEventKind.CoinsChanged => $"{who}：コイン {(e.Value >= 0 ? "+" : "−")}{Math.Abs(e.Value)}（{e.Extra} 枚）",
                PartyEventKind.Moved => $"{who}：{(e.Value == board.Ahead(e.Extra, config.ForwardSteps) ? "進んで" : "戻って")}マス {e.Value} へ",
                PartyEventKind.Swapped => $"{who}：{SeatName(e.Value)} と位置を入れ替えた",
                PartyEventKind.RestSet => $"{who}：次の番は休み",
                PartyEventKind.Rested => $"{who}：休み",
                PartyEventKind.Finished => "試合終了！",
                _ => string.Empty,
            };
        }

        /// <summary>結果の見出し。</summary>
        public static string Outcome(PartyMatch match)
        {
            if (match == null) { throw new ArgumentNullException(nameof(match)); }
            var rank = match.Ranks()[0];
            var shared = 0;
            foreach (var r in match.Ranks())
            {
                if (r == rank) { shared++; }
            }

            var tie = shared > 1 ? "（同率）" : string.Empty;
            return rank == 1 ? $"あなたの勝ち！ {rank} 位{tie}" : $"あなたは {rank} 位{tie}";
        }

        /// <summary>順位の表の行（順位の小さい順、同順位は座席の順）。</summary>
        public static IReadOnlyList<string> Standings(PartyMatch match)
        {
            if (match == null) { throw new ArgumentNullException(nameof(match)); }
            var ranks = match.Ranks();
            var rows = new List<string>();
            for (var rank = 1; rank <= PartyConfig.Players; rank++)
            {
                for (var s = 0; s < PartyConfig.Players; s++)
                {
                    if (ranks[s] != rank) { continue; }
                    var p = match.Player(s);
                    rows.Add($"{rank} 位　{SeatName(s)}　コイン {p.Coins}　{p.Laps} 周");
                }
            }

            return rows.AsReadOnly();
        }

        public static string HowTo(PartyConfig config, BoardLayout board)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            if (board == null) { throw new ArgumentNullException(nameof(board)); }
            var text = new StringBuilder();
            text.Append($"{board.Count} マスの輪を 4 人で回り、{config.Rounds} ラウンド後のコインの多さを競います（同じなら周回数）。\n");
            text.Append("駒はスタートから右へ、盤を反時計回りに進みます（あなたの駒は白い輪付き）。\n");
            text.Append("自分の番では、サイコロを ← 通常（1〜6）か → 小（1〜3）から選び、Space で振ります。\n");
            text.Append($"止まったマスだけで効果が起き、通ったマスでは起きません。スタートを通るとコイン +{config.LapBonus}、ちょうど止まると +{config.GoalBonus}。\n");
            text.Append("進む・戻る・入れ替えで移った先では、何も起きません。\n");
            foreach (SquareKind kind in Enum.GetValues(typeof(SquareKind)))
            {
                if (kind == SquareKind.Start) { continue; }
                text.Append($"　{SquareName(kind)}：{SquareEffect(kind, config)}\n");
            }

            text.Append("F で早送り、Esc で一時停止。");
            return text.ToString();
        }
    }
}
