using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    /// <summary>画面に出す文。規則の文は Core の語データから作る（新しい語を足しても画面がそのまま追う）。</summary>
    public static class Texts
    {
        public const string Title = "RULEWRIGHT";
        public const string Subtitle = "言葉のブロックを押して、ルールを書き換えるパズル";
        public const string KeyGuide = "矢印・WASD 移動　Z・Backspace 戻す　R やり直す　Esc 一時停止";
        public const string MenuGuide = "矢印で選ぶ　Enter・Space・クリックで決定　Esc 戻る";
        public const string Stuck = "操作できる物がありません。Z で戻すか、R でやり直してください。";
        public const string Won = "クリア！";

        private static readonly string[] _titleItems = { "問題をえらぶ", "遊び方" };
        private static readonly string[] _howToItems = { "タイトルへ戻る" };
        private static readonly string[] _pauseItems = { "続ける", "はじめからやり直す", "問題の一覧へ" };
        private static readonly string[] _resultItems = { "次の問題へ", "もう一度", "問題の一覧へ" };

        private static readonly string[] _howTo =
        {
            "盤に並んだ言葉が、この面のルールです。「名詞 IS 性質」が横（左→右）か縦（上→下）に並ぶと、そのルールが成り立ちます。",
            "言葉のブロックは押して動かせます。並びを崩すとルールはすぐに消え、新しく並べるとすぐに効きます。",
            "ME の物を動かし、GOAL の物に重ねるとクリアです。ME の物がいなくなったら、戻すかやり直してください。",
            "BOT IS ME　自分が BOT になる　/　WALL IS SOLID　壁を通れない　/　CRATE IS PUSH　木箱を押せる",
            "STAR IS GOAL　星に触れたらクリア　/　EMBER IS HOT・BOT IS MELT　熱い物に触れた MELT は溶ける",
            "POOL IS SINK　池に入った物は一緒に沈む　/　STAR IS HARM　触れた ME の物が壊れる",
            "WALL IS STAR　壁が星に変わる。STAR IS STAR があると星は別の物に変わらない",
        };

        public static IReadOnlyList<string> TitleItems => _titleItems;
        public static IReadOnlyList<string> HowToItems => _howToItems;
        public static IReadOnlyList<string> PauseItems => _pauseItems;
        public static IReadOnlyList<string> ResultItems => _resultItems;
        public static IReadOnlyList<string> HowTo => _howTo;

        /// <summary>規則の文（例：BOT IS ME）。</summary>
        public static string Sentence(Rule rule, WordBook words)
        {
            if (words == null) { throw new ArgumentNullException(nameof(words)); }
            return $"{words.NounName(rule.Subject)} {WordBook.IsName} {words.NameOf(rule.Complement)}";
        }

        /// <summary>同じ意味の文は 1 行にまとめ、データの順（名詞・補語）で並べる。</summary>
        public static IReadOnlyList<Rule> DistinctRules(RuleSet rules)
        {
            if (rules == null) { throw new ArgumentNullException(nameof(rules)); }
            var list = new List<Rule>();
            foreach (var rule in rules.Rules)
            {
                if (list.Count > 0 && list[list.Count - 1].Subject == rule.Subject && list[list.Count - 1].Complement == rule.Complement) { continue; }
                list.Add(rule);
            }

            return list;
        }

        public static string LevelLabel(Level level)
        {
            if (level == null) { throw new ArgumentNullException(nameof(level)); }
            return $"問題 {level.Index + 1}　{level.Name}";
        }

        public static string Counter(Puzzle puzzle)
        {
            if (puzzle == null) { throw new ArgumentNullException(nameof(puzzle)); }
            return $"手数 {puzzle.Moves}　戻した {puzzle.Undos}";
        }
    }
}
