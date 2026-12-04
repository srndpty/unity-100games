using Game.Core;

namespace Game.App
{
    /// <summary>
    /// 操縦役の方針：今の状態から、住人に出す命令を 1 つ決める（なければ null）。命令は積むか、出勤の直前の取り消し。
    /// <see cref="Playability"/>（Core に直接出す）と <see cref="Caretaker"/>（人と同じ入力で出す）が同じ方針を使う。
    /// <list type="number">
    /// <item>出勤中・決着の後は何もしない。出勤の呼び出しの直前にキューが残っていれば取り消す（出勤で中断された行動はキューに残り、帰宅後に再開して夜の段取りを崩す）。</item>
    /// <item>キューに何か積んであれば積まない。</item>
    /// <item>就寝の目標があり、就寝の時刻の少し前を過ぎて眠っていなければベッド。</item>
    /// <item>目標の残り（料理・読書）が 1 日の残りに対して詰まってきたら、その家具。</item>
    /// <item>出勤前は <see cref="BeforeWork"/> の段取り。</item>
    /// <item>欲求が <see cref="CareBelow"/> を下回っていれば、一番低い欲求の家具。今その欲求を満たしているなら積まない。</item>
    /// </list>
    /// </summary>
    public static class CarePlan
    {
        /// <summary>この値を下回った欲求を満たしに行かせる。</summary>
        public const int CareBelow = 4000;

        /// <summary>出勤前（出勤の目標が未達成）は、家の外で減る分を見込んで早めに満たす。</summary>
        public const int BeforeWorkBelow = 7000;

        /// <summary>出勤前の料理を始める、呼び出しの前の余裕（分）。</summary>
        public const int PrepLead = 15;

        /// <summary>出勤前の行動に見込む歩く時間（分）。</summary>
        public const int PrepWalk = 10;

        /// <summary>眠る前に、この値を下回る他の欲求を先に満たす。</summary>
        public const int BedFirstBelow = 6000;

        /// <summary>就寝の時刻のこれだけ前からベッドへ向かわせる（分）。</summary>
        public const int BedLead = 20;

        /// <summary>目標の残りの作業にこれだけの余裕（分）を見込む。</summary>
        public const int GoalSlack = 120;

        public static LifeCommand? Next(LifeRun run, int resident)
        {
            if (run.Finished) { return null; }
            var r = run.ResidentAt(resident);
            if (r.Away) { return null; }
            var rules = run.Rules;
            var minute = run.Minute;
            if (r.Queue.Count > 0)
            {
                var call = r.HasOpenGoal(GoalKind.Work) && minute >= rules.WorkCallMinute - 1;
                return call ? LifeCommand.Cancel(resident, r.Queue[0].Id) : null;
            }

            var f = Pick(run, r);
            return f < 0 ? null : LifeCommand.Queue(resident, f);
        }

        /// <summary>積む家具（なければ −1）。</summary>
        private static int Pick(LifeRun run, Resident r)
        {
            var rules = run.Rules;
            var minute = run.Minute;

            if (r.HasOpenGoal(GoalKind.Bedtime) && minute >= rules.BedtimeMinute - BedLead)
            {
                return r.Action == ActionKind.Sleep ? -1 : First(run, FurnitureKind.Bed);
            }

            var left = rules.StartMinute + rules.DayTicks - minute;
            foreach (var g in r.Goals)
            {
                if (r.IsGoalMet(g)) { continue; }
                var kind = g.Kind == GoalKind.Cook ? FurnitureKind.Stove : g.Kind == GoalKind.Read ? FurnitureKind.Bookshelf : (FurnitureKind?)null;
                if (kind == null || r.Action == Actions.Of(kind.Value)) { continue; }
                var work = g.Kind == GoalKind.Cook ? (g.Amount - r.CooksDone) * rules.DurationOf(FurnitureKind.Stove) : g.Amount - r.ReadTicks;
                if (work + GoalSlack >= left) { return First(run, kind.Value); }
            }

            if (r.HasOpenGoal(GoalKind.Work)) { return BeforeWork(run, r); }
            var lowest = -1;
            for (var n = 0; n < Kinds.NeedCount; n++)
            {
                var v = r.Need((NeedKind)n);
                if (v < CareBelow && (lowest < 0 || v < r.Need((NeedKind)lowest))) { lowest = n; }
            }

            if (lowest < 0) { return -1; }
            if (lowest == (int)NeedKind.Energy && BeforeBed(run, r) is var first && first >= 0) { return first; }
            var furniture = FurnitureFor((NeedKind)lowest);
            if (r.Action == Actions.Of(furniture) || (lowest == (int)NeedKind.Fun && r.Action == ActionKind.Read)) { return -1; }
            return First(run, furniture);
        }

        /// <summary>
        /// 出勤前：家の外で減る分を見込む。空腹は帰る時刻に飢餓を下回る見込みなら、呼び出しの直前（料理の長さ ＋ <see cref="PrepLead"/>）に料理。
        /// それまでは衛生・楽しみのうち <see cref="BeforeWorkBelow"/> を下回る低い方を、呼び出しまでに終わるときだけ満たす。
        /// ベッドは積まない（眠るは満ちるまで続き、出勤で中断されてもキューに残って帰宅後に再開する）。
        /// </summary>
        private static int BeforeWork(LifeRun run, Resident r)
        {
            var rules = run.Rules;
            var minute = run.Minute;
            var left = rules.WorkCallMinute - minute;
            if (left <= 0) { return -1; }
            var away = rules.WorkEndMinute - minute;
            var cook = rules.DurationOf(FurnitureKind.Stove);
            var hungerAtReturn = r.Need(NeedKind.Hunger) - ((long)rules.DecayOf(r.Id, NeedKind.Hunger) * away);
            if (hungerAtReturn < rules.StarvingBelow && left <= cook + PrepLead)
            {
                return r.Action == ActionKind.Cook ? -1 : First(run, FurnitureKind.Stove);
            }

            var pick = -1;
            foreach (var need in new[] { NeedKind.Hygiene, NeedKind.Fun })
            {
                var v = r.Need(need);
                var furniture = FurnitureFor(need);
                if (v >= BeforeWorkBelow || r.Action == Actions.Of(furniture) || rules.DurationOf(furniture) + PrepWalk > left - cook - PrepLead) { continue; }
                if (pick < 0 || v < r.Need((NeedKind)pick)) { pick = (int)need; }
            }

            return pick < 0 ? -1 : First(run, FurnitureFor((NeedKind)pick));
        }

        /// <summary>
        /// 眠る前に片付けるもの（なければ −1）：眠るは満ちるまで続くので、その前に睡眠が持つ間に終わる行動を先にする。
        /// 料理の目標が残っていれば料理、次に <see cref="BedFirstBelow"/> を下回る睡眠以外の一番低い欲求。
        /// </summary>
        private static int BeforeBed(LifeRun run, Resident r)
        {
            var rules = run.Rules;
            bool Lasts(FurnitureKind kind) =>
                r.Need(NeedKind.Energy) - ((long)rules.DecayOf(r.Id, NeedKind.Energy) * (rules.DurationOf(kind) + PrepWalk)) > 0;

            if (r.HasOpenGoal(GoalKind.Cook) && Lasts(FurnitureKind.Stove) && r.Action != ActionKind.Cook) { return First(run, FurnitureKind.Stove); }
            var pick = -1;
            foreach (var need in new[] { NeedKind.Hunger, NeedKind.Hygiene, NeedKind.Fun })
            {
                var furniture = FurnitureFor(need);
                if (r.Need(need) >= BedFirstBelow || !Lasts(furniture) || r.Action == Actions.Of(furniture)) { continue; }
                if (pick < 0 || r.Need(need) < r.Need((NeedKind)pick)) { pick = (int)need; }
            }

            return pick < 0 ? -1 : First(run, FurnitureFor((NeedKind)pick));
        }

        private static FurnitureKind FurnitureFor(NeedKind need) => need switch
        {
            NeedKind.Hunger => FurnitureKind.Stove,
            NeedKind.Energy => FurnitureKind.Bed,
            NeedKind.Hygiene => FurnitureKind.Shower,
            _ => FurnitureKind.Tv,
        };

        /// <summary>その種類の最初の家具（番号の順）。</summary>
        public static int First(LifeRun run, FurnitureKind kind)
        {
            foreach (var f in run.Rules.Map.Furniture)
            {
                if (f.Kind == kind) { return f.Id; }
            }

            return -1;
        }
    }
}
