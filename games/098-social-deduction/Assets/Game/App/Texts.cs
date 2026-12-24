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
        public const string Title = "AMONG ROOMS";
        public const string Subtitle = "正体隠匿対戦";
        public const string MenuGuide = "↑↓ 選択　Enter 決定　Esc 戻る";
        public const string PlayGuide =
            "1〜6 部屋移動　T タスク　K キル　R 通報　B 緊急　会議中 1〜4 発言/投票　Esc メニュー";

        public static readonly string[] RoomNames =
        {
            "機関室", "配線室", "温室", "倉庫", "通信室", "医務室",
        };

        public static string[] TitleItems => new[]
        {
            "AIと対戦（1台）",
            "ホスト（UDP 待受）",
            "参加（UDP 接続）",
            "あそびかた",
        };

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
            "4人のうち1人が妨害者。生存クルーがタスクを全部終えれば勝ち。",
            "妨害者は同室のクルーをキルできる。死体を見つけたら通報。",
            "会議で話し合い、投票で追放する。同点なら誰も追放されない。",
            "自分の役職は自分にだけ表示される。");

        public static string PhaseName(Phase phase) => phase switch
        {
            Phase.Action => "行動",
            Phase.Meeting => "会議",
            Phase.Voting => "投票",
            _ => "終了",
        };

        public static string TaskName(TaskKind kind) => kind switch
        {
            TaskKind.Wiring => "配線つなぎ",
            TaskKind.Watering => "給水",
            _ => "コード入力",
        };

        public static string StatusLine(PlayerView view)
        {
            var role = view.IAmImpostor ? "妨害者" : "クルー";
            var seconds = (view.PhaseTicksLeft + 59) / 60;
            return $"あなたは{role}　{PhaseName(view.Phase)}" +
                (view.Phase is Phase.Meeting or Phase.Voting
                    ? $" 残り{seconds.ToString(CultureInfo.InvariantCulture)}秒"
                    : string.Empty) +
                $"　タスク {view.TasksDoneTotal.ToString(CultureInfo.InvariantCulture)}/" +
                view.TasksTotal.ToString(CultureInfo.InvariantCulture) +
                (view.Phase == Phase.Voting
                    ? $"　投票 {view.VotesCast.ToString(CultureInfo.InvariantCulture)}票" +
                      (view.IHaveVoted ? "（投票済み）" : string.Empty)
                    : string.Empty);
        }

        public static string MyTaskLine(PlayerView view)
        {
            if (!view.Players[view.Me].Alive)
            {
                return "脱落（観戦中）";
            }

            if (view.IAmImpostor)
            {
                return view.KillCooldownLeft > 0
                    ? $"キルまで {((view.KillCooldownLeft + 59) / 60).ToString(CultureInfo.InvariantCulture)}秒"
                    : "キル可能（同室で K）";
            }

            foreach (var task in view.MyTasks)
            {
                if (!task.Done)
                {
                    return $"タスク：{RoomNames[task.Room]}で{TaskName(task.Kind)} " +
                        $"{task.Progress.ToString(CultureInfo.InvariantCulture)}/" +
                        task.Required.ToString(CultureInfo.InvariantCulture);
                }
            }

            return "タスク完了";
        }

        /// <param name="partial">元の記録を読めていないので、今回の起動ぶんだけを出す。</param>
        /// <param name="unsaved">書けたと確かめていない勝敗を含む。</param>
        public static string[] ResultLines(
            PlayerView view, int crewWins, int impostorWins, bool partial = false, bool unsaved = false) =>
            new[]
            {
                view.CrewWon ? "クルーの勝利！" : "妨害者の勝利！",
                $"妨害者は P{(view.ImpostorId + 1).ToString(CultureInfo.InvariantCulture)} でした。",
                RecordLine(crewWins, impostorWins, partial, unsaved),
            };

        public static string RecordLine(int crewWins, int impostorWins, bool partial = false, bool unsaved = false) =>
            (partial ? "今回の起動ぶん：" : "通算 ") +
            $"クルー{crewWins.ToString(CultureInfo.InvariantCulture)}勝" +
            $"／妨害者{impostorWins.ToString(CultureInfo.InvariantCulture)}勝" +
            (unsaved && !partial ? "（未保存分を含む）" : string.Empty);

        /// <summary>つくりなおしの確認の本文。引数は、読めない記録に含まれない今回の起動ぶん。</summary>
        public static string RemakeQuestion(int crewWins, int impostorWins) => string.Join(
            "\n",
            "読めない記録の代わりに、新しい記録をつくります。",
            "失われるもの：読めない記録に入っていた勝敗の数",
            "残るもの：" + (crewWins > 0 || impostorWins > 0
                ? RecordLine(crewWins, impostorWins, partial: true)
                : "なし（0勝から数えます）"),
            "元の記録を読めるようになっていたら、捨てずに残します。");

        public static string TransportFailure(string reason) => FailureReason.OneLine(reason, MaxReasonLength);

        /// <summary>タイトルと結果画面に出す、未保存と失敗の理由。知らせることがなければ null。</summary>
        /// <param name="unsaved">書けたと確かめていない勝敗がある。</param>
        /// <param name="writeFailure">直近の書き込みが失敗した理由。</param>
        /// <param name="readFailure">元の記録を読めない理由。読めていれば null。</param>
        public static string? SaveNotice(bool unsaved, string? writeFailure, string? readFailure)
        {
            var lines = new List<string>();
            if (unsaved)
            {
                lines.Add("未保存の勝敗があります。このまま終了すると失われます。");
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
            unsaved ? "未保存の勝敗があります。"
            : unreadable ? "元の記録を読めていません。"
            : null;
    }
}
