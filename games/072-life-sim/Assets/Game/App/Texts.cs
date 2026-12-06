using System.Text;
using Game.Core;

namespace Game.App
{
    /// <summary>名前と案内の文。行動根拠の文は Core の記録（理由の種類・欲求の値・効用の内訳）から作る（Core は文を持たない、068）。</summary>
    public static class Texts
    {
        public static string FurnitureName(FurnitureKind kind) => kind switch
        {
            FurnitureKind.Stove => "コンロ",
            FurnitureKind.Bed => "ベッド",
            FurnitureKind.Shower => "シャワー",
            FurnitureKind.Tv => "テレビ",
            _ => "本棚",
        };

        public static string NeedName(NeedKind need) => need switch
        {
            NeedKind.Hunger => "空腹",
            NeedKind.Energy => "睡眠",
            NeedKind.Hygiene => "衛生",
            _ => "楽しみ",
        };

        public static string ActionName(ActionKind action) => action switch
        {
            ActionKind.Cook => "料理する",
            ActionKind.Sleep => "眠る",
            ActionKind.Shower => "シャワーを浴びる",
            ActionKind.Watch => "テレビを見る",
            ActionKind.Read => "本を読む",
            ActionKind.Work => "出勤する",
            ActionKind.Nap => "眠り込む",
            _ => "うろうろする",
        };

        /// <summary>欲求の値の百分率（切り捨て、「63%」）。</summary>
        public static string Percent(LifeRules rules, int value) => $"{value * 100L / rules.NeedMax}%";

        /// <summary>時刻（分）を「7:05」の形に。24:00 も 24:00 と書く。</summary>
        public static string Clock(int minute) => $"{minute / 60}:{minute % 60:00}";

        /// <summary>選んだ理由（行動根拠ログ・住人の札）。</summary>
        public static string StartReason(ReasonKind reason) => reason switch
        {
            ReasonKind.Need => "欲求",
            ReasonKind.Goal => "目標",
            ReasonKind.Starving => "飢餓",
            ReasonKind.Exhausted => "睡眠 0",
            ReasonKind.Queued => "指示",
            ReasonKind.WorkTime => "出勤の時刻",
            _ => "することがない",
        };

        /// <summary>終えた理由。</summary>
        public static string EndReason(ReasonKind reason) => reason switch
        {
            ReasonKind.Completed => "最後までやった",
            ReasonKind.CancelledByPlayer => "指示を取り消した",
            ReasonKind.StarvingInterrupt => "飢えて中断",
            ReasonKind.ExhaustedInterrupt => "眠気で中断",
            ReasonKind.WorkInterrupt => "出勤の時刻で中断",
            ReasonKind.Superseded => "指示の行動に替えた",
            ReasonKind.TooLate => "出勤に間に合わない",
            _ => "1 日が終わった",
        };

        public static string RejectText(Refusal reason) => reason switch
        {
            Refusal.Finished => "1 日は終わっています",
            Refusal.NoResident => "住人を選んでください（住人か札をクリック）",
            Refusal.NoFurniture => "家具がありません",
            Refusal.QueueFull => "指示の欄がいっぱいです（札の × で取り消し）",
            Refusal.NoEntry => "その指示はもうありません",
            _ => "これ以上は指示できません",
        };

        public static string GoalText(GoalSpec goal) => goal.Kind switch
        {
            GoalKind.Cook => $"料理を {goal.Amount} 回",
            GoalKind.Read => $"本を {goal.Amount} 分読む",
            GoalKind.Work => "9:00 までに出勤",
            _ => "24:00 にベッドで眠っている",
        };

        /// <summary>
        /// 目標の進み（「料理 1/2」など）。就寝は 1 日の終わりの状態で決まるので、日中は「24:00 に判定」（眠っていれば「眠っている」も）と出し、
        /// 一度達成すれば戻らない目標の「済」と区別する。
        /// </summary>
        public static string GoalProgress(Resident r, GoalSpec goal, bool dayOver) => goal.Kind switch
        {
            GoalKind.Cook => $"{System.Math.Min(r.CooksDone, goal.Amount)}/{goal.Amount}",
            GoalKind.Read => $"{System.Math.Min(r.ReadTicks, goal.Amount)}/{goal.Amount}",
            GoalKind.Bedtime when !dayOver => r.IsGoalMet(goal) ? "眠っている（24:00 に判定）" : "24:00 に判定",
            _ => r.IsGoalMet(goal) ? "済" : "まだ",
        };

        /// <summary>行動の対象（家具の名前、出勤は玄関）。</summary>
        public static string TargetName(LifeRules rules, ActionKind action, int furniture) =>
            furniture >= 0 ? FurnitureName(rules.Map.Furniture[furniture].Kind) : action == ActionKind.Work ? "玄関" : "";

        /// <summary>
        /// 行動根拠ログの 1 行。選んだ記録は「7:19 テレビを見る ← 欲求：楽しみ 63%」（選んだ時点の値。札の棒と同じ百分率）、
        /// 終えた記録は「8:00 テレビを見るを終えた（出勤の時刻で中断）」。
        /// </summary>
        public static string DecisionLine(LifeRules rules, LogEntry e)
        {
            var clock = Clock(rules.StartMinute + (int)e.Tick);
            if (e.IsEnd) { return $"{clock} {ActionName(e.Action)}を終えた（{EndReason(e.Reason)}）"; }
            var why = e.Reason switch
            {
                ReasonKind.Need or ReasonKind.Goal or ReasonKind.Starving when Actions.UsesFurniture(e.Action) =>
                    $"{StartReason(e.Reason)}：{NeedName(Kinds.NeedOf(Actions.FurnitureOf(e.Action)))} {Percent(rules, e.NeedAt(Kinds.NeedOf(Actions.FurnitureOf(e.Action))))}",
                ReasonKind.Exhausted => $"{StartReason(e.Reason)}：睡眠 {Percent(rules, e.NeedAt(NeedKind.Energy))}",
                _ => StartReason(e.Reason),
            };
            return $"{clock} {ActionName(e.Action)} ← {why}";
        }

        /// <summary>
        /// 候補 1 つ（優先の段・効用と内訳）。「テレビを見る 85 = 欲求 100 − 距離 15」。ふだんより上の段は頭に［飢餓］［出勤］［指示］、
        /// 他の住人に席を予約されて始められない候補は末尾に（予約済み）。
        /// </summary>
        public static string CandidateLine(Candidate c)
        {
            var p = c.Parts;
            var sb = new StringBuilder();
            sb.Append(PriorityLabel(c.Priority));
            sb.Append(ActionName(c.Action)).Append(' ').Append(c.Utility).Append(" = ");
            sb.Append(c.Action == ActionKind.Work ? "出勤 " : "欲求 ").Append(p.Need);
            if (p.Distance != 0) { sb.Append(" − 距離 ").Append(-p.Distance); }
            if (p.Goal != 0) { sb.Append(" ＋ 目標 ").Append(p.Goal); }
            if (p.Queue != 0) { sb.Append(" ＋ 指示 ").Append(p.Queue); }
            if (p.Bonus != 0) { sb.Append(" ＋ 2 人で ").Append(p.Bonus); }
            sb.Append(StatusSuffix(c.Status));
            return sb.ToString();
        }

        /// <summary>優先の段の頭書き（ふだんは空）。</summary>
        public static string PriorityLabel(PriorityClass priority) => priority switch
        {
            PriorityClass.Emergency => "［飢餓］",
            PriorityClass.Work => "［出勤］",
            PriorityClass.Queued => "［指示］",
            _ => "",
        };

        /// <summary>始められない理由の末尾（始められるなら空）。</summary>
        public static string StatusSuffix(CandidateStatus status) => status == CandidateStatus.ReservedByOther ? "（予約済み）" : "";

        /// <summary>住人の今の行動（札の 1 行目）。</summary>
        public static string DoingText(LifeRules rules, Resident r)
        {
            if (!r.HasActivity) { return "考え中"; }
            if (r.Away) { return $"出勤中（{Clock(rules.WorkEndMinute)} に帰る）"; }
            var target = TargetName(rules, r.Action, r.ActionFurniture);
            var moving = r.Using || r.Action == ActionKind.Idle ? "" : $"{(target.Length > 0 ? target + "へ" : "")}向かっている・";
            return $"{moving}{ActionName(r.Action)}（{StartReason(r.ActionReason)}）";
        }

        /// <summary>勝敗の文（結果の画面）。</summary>
        public static string OutcomeText(LifeRun run) => run.Outcome switch
        {
            DayOutcome.Won => "よい 1 日でした",
            _ when !run.AllGoalsMet => "目標が残りました",
            _ => "欲求が 0 の時間が長すぎました",
        };
    }
}
