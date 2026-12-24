using System;
using System.Collections.Generic;
using System.Globalization;
using Game.Core;
using SaveText;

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

        public static string[] ResultItems => new[] { "もう一度", "タイトルへ" };

        /// <summary>つくりなおしの確認。既定は「やめる」。</summary>
        public static string[] RemakeItems => new[] { "やめる", "つくりなおす" };

        public const string RetryItem = "保存を再試行";
        public const string RereadItem = "記録を読みなおす";
        public const string RemakeItem = "読めない記録をつくりなおす";
        public const string Saved = "記録を保存しました。";
        public const string ReadBack = "元の記録を読めました。";

        /// <summary>保存の操作の項目名。選んだ操作は、名前ではなく <see cref="RecoveryAction"/> で見分ける。</summary>
        public static string SaveItem(RecoveryAction action) => action switch
        {
            RecoveryAction.Retry => RetryItem,
            RecoveryAction.Reload => RereadItem,
            RecoveryAction.Remake => RemakeItem,
            _ => throw new ArgumentOutOfRangeException(nameof(action)),
        };

        /// <summary>画面に出す失敗理由の長さの上限。長いパスで項目が画面から出ないようにする。</summary>
        private const int MaxReasonLength = 120;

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

        /// <param name="partial">元の記録を読めていないので、今回の起動ぶんだけを出す。</param>
        /// <param name="unsaved">書けたと確かめていないクリアがある。「記録した」とは書かない。</param>
        public static string[] ResultLines(
            int clears, int solutions, bool floatedRoute = false, bool partial = false, bool unsaved = false) => new[]
        {
            "祭壇に到達した！",
            floatedRoute ? "今回の経路　浮いた板" : "今回の経路　木の橋",
            RecordLine(clears, solutions, partial) + (partial ? "" : unsaved ? "（未保存分を含む）" : "を記録"),
        };

        public static string RecordLine(int clears, int solutions, bool partial) =>
            (partial ? "今回の起動ぶん：" : "通算") +
            $"{clears.ToString(CultureInfo.InvariantCulture)}回クリア" +
            $"／解法{solutions.ToString(CultureInfo.InvariantCulture)}種";

        /// <summary>つくりなおしの確認の本文。引数は、読めない記録に含まれない今回の起動ぶん。</summary>
        public static string RemakeQuestion(int clears, int solutions) => string.Join(
            "\n",
            "読めない記録の代わりに、新しい記録をつくります。",
            "失われるもの：読めない記録に入っていたクリア回数と解法",
            "残るもの：" + (clears > 0 ? RecordLine(clears, solutions, true) : "なし（0回から数えます）"),
            "元の記録を読めるようになっていたら、捨てずに残します。");

        /// <summary>タイトルと結果画面に出す、未保存と失敗の理由。知らせることがなければ null。</summary>
        /// <param name="unsaved">書けたと確かめていないクリアがある。</param>
        /// <param name="writeFailure">直近の書き込みが失敗した理由。</param>
        /// <param name="readFailure">元の記録を読めない理由。読めていれば null。</param>
        public static string? SaveNotice(bool unsaved, string? writeFailure, string? readFailure)
        {
            var lines = new List<string>();
            if (unsaved)
            {
                lines.Add("未保存のクリアと解法があります。このまま終了すると失われます。");
            }

            if (writeFailure != null)
            {
                lines.Add($"保存できませんでした：{FailureReason.OneLine(writeFailure, MaxReasonLength)}");
            }

            if (readFailure != null)
            {
                lines.Add($"記録を読み込めませんでした：{FailureReason.OneLine(readFailure, MaxReasonLength)} 元の記録を保護しています。");
            }

            return lines.Count > 0 ? string.Join("\n", lines) : null;
        }

        /// <summary>遊んでいる間などの短い案内。理由と操作はタイトルと結果画面に出す。</summary>
        public static string? ShortSaveNotice(bool unsaved, bool unreadable) =>
            unsaved ? "未保存のクリアがあります。"
            : unreadable ? "元の記録を読めていません。"
            : null;
    }
}
