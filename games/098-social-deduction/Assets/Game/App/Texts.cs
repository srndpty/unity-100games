using System.Globalization;
using Game.Core;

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

        public static string[] ResultLines(PlayerView view, int crewWins, int impostorWins) =>
            new[]
            {
                view.CrewWon ? "クルーの勝利！" : "妨害者の勝利！",
                $"妨害者は P{(view.ImpostorId + 1).ToString(CultureInfo.InvariantCulture)} でした。",
                $"通算 クルー{crewWins.ToString(CultureInfo.InvariantCulture)}勝" +
                $"／妨害者{impostorWins.ToString(CultureInfo.InvariantCulture)}勝",
            };
    }
}
