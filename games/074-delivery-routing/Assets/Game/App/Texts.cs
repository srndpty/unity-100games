using System;
using Game.Core;

namespace Game.App
{
    /// <summary>画面の文言。規則の値（容量・上限・距離）は盤と評価から読み、文に数を書き込まない。</summary>
    public static class Texts
    {
        public static string Vehicle(int vehicle) => $"トラック{vehicle + 1}";

        /// <summary>注文の番号（画面では 1 から）。</summary>
        public static string OrderNumber(int order) => $"#{order + 1}";

        /// <summary>注文の札：「#1 倉庫A → 港 量 4」。</summary>
        public static string Order(DeliveryRound round, int order)
        {
            var o = round.Orders[order];
            return $"{OrderNumber(order)} {round.Map.SiteName(o.Depot)} → {round.Map.SiteName(o.Customer)} 量 {o.Amount}";
        }

        /// <summary>車両の札：「トラック1（倉庫A・容量 10・上限 340）」。</summary>
        public static string VehicleCard(DeliveryRound round, int vehicle)
        {
            var v = round.Vehicles[vehicle];
            return $"{Vehicle(vehicle)}（{round.Map.SiteName(v.Home)}・容量 {v.Capacity}・上限 {v.Range}）";
        }

        /// <summary>経路の一覧の作業：「積む #1（倉庫A）」。</summary>
        public static string Job(DeliveryRound round, Job job) =>
            $"{(job.IsPickup ? "積む" : "届ける")} {OrderNumber(job.Order)}（{round.Map.SiteName(job.Site(round))}）";

        public static string Added(DeliveryRound round, int vehicle, Job job) => $"{Vehicle(vehicle)}：{Job(round, job)}";

        /// <summary>出発できない理由。</summary>
        public static string Issue(DeliveryRound round, PlanIssue issue) => issue.Problem switch
        {
            PlanProblem.Unassigned => $"注文 {OrderNumber(issue.Order)} をどのトラックにも積んでいません。",
            PlanProblem.NotDelivered => $"注文 {OrderNumber(issue.Order)} を積んだまま届けていません（{Vehicle(issue.Vehicle)}）。",
            PlanProblem.OverCapacity => $"{Vehicle(issue.Vehicle)}：{issue.JobIndex + 1} 番目の作業の後の積載 {issue.Value} が容量 {round.Vehicles[issue.Vehicle].Capacity} を超えます。",
            PlanProblem.OverRange => $"{Vehicle(issue.Vehicle)}：走行距離 {issue.Value} が上限 {round.Vehicles[issue.Vehicle].Range} を超えます。",
            PlanProblem.Unreachable => $"{Vehicle(issue.Vehicle)}：通行止めで {issue.JobIndex + 1} 番目の場所へ行けません。",
            _ => throw new ArgumentOutOfRangeException(nameof(issue)),
        };

        /// <summary>盤を作れなかったときの案内（タイトル・結果に留まる）。</summary>
        public static string CannotStart(string reason) => "注文を用意できませんでした：" + reason;

        public static string Refusal(CommandRefusal refusal) => refusal switch
        {
            CommandRefusal.UnknownVehicle => "そのトラックはありません。",
            CommandRefusal.UnknownOrder => "その注文はありません。",
            CommandRefusal.OtherVehicle => "その注文は別のトラックに積んでいます。外してから積み直してください。",
            CommandRefusal.AlreadyPlanned => "その注文は積んで届けるところまで組んであります。",
            CommandRefusal.NoSuchJob => "外す作業がありません。",
            CommandRefusal.NothingToUndo => "戻す操作がありません。",
            CommandRefusal.NothingToRedo => "やり直す操作がありません。",
            CommandRefusal.NotComplete => "まだ出発できません。",
            _ => throw new ArgumentOutOfRangeException(nameof(refusal)),
        };

        public static string Shown(ShownPlan shown) => shown switch
        {
            ShownPlan.Human => "あなたの案",
            ShownPlan.Initial => "初期ルート（最安挿入）",
            ShownPlan.Optimized => "最適化後（局所探索）",
            ShownPlan.Exact => "最適値（厳密解）",
            _ => throw new ArgumentOutOfRangeException(nameof(shown)),
        };

        public static string Improvement(ImprovementKind kind) => kind switch
        {
            ImprovementKind.Initial => "初期ルート",
            ImprovementKind.Relocate => "注文の入れ直し",
            ImprovementKind.TwoOpt => "区間の反転",
            ImprovementKind.Swap => "注文の交換",
            ImprovementKind.Restart => "別の出発点",
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

        /// <summary>採点：「★★☆」か「敗北」。</summary>
        public static string Grade(Grade grade) => grade.Lost ? "敗北" : new string('★', grade.Stars) + new string('☆', 3 - grade.Stars);

        /// <summary>最適値との差：「+4.2%」（千分率の切り上げを 1 桁の小数で）。</summary>
        public static string Over(Grade grade) => grade.OverPermille == 0 ? "最適" : $"+{grade.OverPermille / 10}.{grade.OverPermille % 10}%";

        public static string Title(int item) => item switch
        {
            RoutingFlow.TitleStart => "はじめる",
            RoutingFlow.TitleHowTo => "遊び方",
            RoutingFlow.TitleQuit => "終わる",
            _ => throw new ArgumentOutOfRangeException(nameof(item)),
        };

        public static string Pause(int item) => item switch
        {
            RoutingFlow.PauseResume => "続ける",
            RoutingFlow.PauseRetry => "同じ注文で組み直す",
            RoutingFlow.PauseTitle => "タイトルへ",
            _ => throw new ArgumentOutOfRangeException(nameof(item)),
        };

        public static string Result(int item) => item switch
        {
            RoutingFlow.ResultRetry => "同じ注文でもう一度",
            RoutingFlow.ResultNext => "次の注文",
            RoutingFlow.ResultTitle => "タイトルへ",
            _ => throw new ArgumentOutOfRangeException(nameof(item)),
        };
    }
}
