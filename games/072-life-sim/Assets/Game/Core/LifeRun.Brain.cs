using System;
using System.Collections.Generic;
using IntGeometry;

namespace Game.Core
{
    public sealed partial class LifeRun
    {
        /// <summary>
        /// 選び直しの段。行動中なら割り込みを判定し（飢餓 → 睡眠 0 → 出勤 → キュー）、割り込むなら今の行動を終えてから選ぶ。
        /// 割り込みの判定は、選ぶときと同じ計画（その席が空いていて歩いて届く）を作って決める（068）。出勤で家の外にいる間は何もしない。
        /// </summary>
        private void Think(Resident r)
        {
            var a = r.Activity;
            if (a != null)
            {
                if (a.Stage == Stage.Away) { return; }
                var interrupt = InterruptOf(r, a);
                if (interrupt == ReasonKind.None) { return; }
                EndActivity(r, interrupt);
            }

            Decide(r);
        }

        /// <summary>今の行動を中断する理由（なければ None）。</summary>
        internal ReasonKind InterruptOf(Resident r, Activity a)
        {
            var starving = Starving(r);
            var starvingCook = a.Kind == ActionKind.Cook && a.Reason == ReasonKind.Starving;
            _field.Compute(_grid, r.Cell);
            var canCook = starving && BestSeat(r, FurnitureKind.Stove, -1).Seat >= 0;
            if (canCook && a.Kind != ActionKind.Cook) { return ReasonKind.StarvingInterrupt; }
            if (Exhausted(r) && a.Kind != ActionKind.Sleep && a.Kind != ActionKind.Nap && !starvingCook && !canCook) { return ReasonKind.ExhaustedInterrupt; }
            if (WorkCall(r) && a.Kind != ActionKind.Work && !starvingCook && !canCook) { return ReasonKind.WorkInterrupt; }
            if (a.QueueEntry < 0 && (a.Reason == ReasonKind.Need || a.Reason == ReasonKind.Goal || a.Reason == ReasonKind.Idle) && QueueSeat(r).Seat >= 0)
            {
                return ReasonKind.Superseded;
            }

            return ReasonKind.None;
        }

        internal bool Starving(Resident r) => r.Need(NeedKind.Hunger) < Rules.StarvingBelow;

        internal static bool Exhausted(Resident r) => r.Need(NeedKind.Energy) == 0;

        /// <summary>出勤の呼び出しの間で、まだ出勤していない出勤の目標がある。</summary>
        internal bool WorkCall(Resident r) =>
            Minute >= Rules.WorkCallMinute && Minute < Rules.WorkStartMinute && r.HasOpenGoal(GoalKind.Work);

        /// <summary>
        /// 行動を選ぶ（Utility AI）。候補は家具ごと（その家具の空いた席のうち一番近い席）・出勤（呼び出しの間）。
        /// 効用 ＝ 欲求の曲線 × 広告 ÷ 100（飢餓の料理は固定の効用）− 距離 × 費用 ＋ 目標の加点 ＋ キューの効用 ＋ 2 人で見る加点。
        /// 効用の高い順、同点は行動の種類・家具の番号の順で、始められる（席が空いている）最初の候補を選ぶ。効用が 0 以下なら選ばない。
        /// 何も選べなければ近くをうろうろする。睡眠 0 なら（飢餓で料理できるときを除き）その場で眠り込む。
        /// </summary>
        internal void Decide(Resident r)
        {
            _field.Compute(_grid, r.Cell);
            var starving = Starving(r);
            var candidates = new List<Candidate>();
            var queued = QueueSeat(r);
            for (var f = 0; f < Rules.Map.FurnitureCount; f++)
            {
                var furniture = Rules.Map.Furniture[f];
                var kind = furniture.Kind;
                var action = Actions.Of(kind);
                var needU = starving && kind == FurnitureKind.Stove
                    ? Rules.StarvingUtility
                    : (int)((long)Rules.Curve(r.Need(Kinds.NeedOf(kind))) * Rules.AdvertOf(kind) / 100);
                var goal = GoalBonusOf(r, action);
                var queue = queued.Furniture == f ? Rules.QueueUtility : 0;
                var bonus = kind == FurnitureKind.Tv && OtherUsingOrHeading(r, f) ? Rules.TogetherBonus : 0;
                if (needU + goal + queue + bonus <= 0) { continue; }
                var seat = BestSeat(r, kind, f).Seat;
                var distance = seat >= 0 ? -(int)Math.Min((long)_field.DistanceTo(Rules.Map.SeatCell(seat)) * Rules.DistanceCost, 1_000_000) : 0;
                candidates.Add(new Candidate(action, f, seat, new UtilityParts(needU, distance, goal, queue, bonus), seat >= 0 ? CandidateStatus.Available : CandidateStatus.Reserved));
            }

            if (WorkCall(r))
            {
                var dist = _field.DistanceTo(Rules.Map.Entrance);
                var parts = new UtilityParts(Rules.WorkUtility, -(int)Math.Min((long)dist * Rules.DistanceCost, 1_000_000), 0, 0, 0);
                candidates.Add(new Candidate(ActionKind.Work, -1, -1, parts, CandidateStatus.Available));
            }

            candidates.Sort(Compare);
            var log = candidates.Count <= CandidateLogLimit ? candidates.ToArray() : candidates.GetRange(0, CandidateLogLimit).ToArray();

            var canCook = false;
            foreach (var c in candidates) { canCook |= starving && c.Action == ActionKind.Cook && c.Status == CandidateStatus.Available; }
            if (Exhausted(r) && !canCook)
            {
                Begin(r, new Activity(ActionKind.Nap, -1, -1, r.Cell, ReasonKind.Exhausted, -1) { Stage = Stage.Use }, log);
                return;
            }

            foreach (var c in candidates)
            {
                if (c.Status != CandidateStatus.Available || c.Utility <= 0) { continue; }
                if (c.Action == ActionKind.Work)
                {
                    Begin(r, new Activity(ActionKind.Work, -1, -1, Rules.Map.Entrance, ReasonKind.WorkTime, -1), log);
                    return;
                }

                var reason = starving && c.Action == ActionKind.Cook ? ReasonKind.Starving
                    : c.Parts.Queue > 0 ? ReasonKind.Queued
                    : c.Parts.Goal > 0 ? ReasonKind.Goal
                    : ReasonKind.Need;
                var entry = c.Parts.Queue > 0 ? queued.Entry : -1;
                if (!_reservations.TryReserve(r.Id, c.Seat)) { throw new InvalidOperationException("空いているはずの席を予約できない"); }
                Begin(r, new Activity(c.Action, c.Furniture, c.Seat, Rules.Map.SeatCell(c.Seat), reason, entry), log);
                return;
            }

            Begin(r, new Activity(ActionKind.Idle, -1, -1, WanderTarget(r), ReasonKind.Idle, -1), log);
        }

        /// <summary>効用の高い順、同点は行動の種類・家具の番号の順。</summary>
        private static int Compare(Candidate x, Candidate y)
        {
            if (x.Utility != y.Utility) { return y.Utility.CompareTo(x.Utility); }
            if (x.Action != y.Action) { return x.Action.CompareTo(y.Action); }
            return x.Furniture.CompareTo(y.Furniture);
        }

        private void Begin(Resident r, Activity activity, Candidate[] candidates)
        {
            r.Activity = activity;
            r.SetCandidates(candidates);
            r.Record(new LogEntry(Tick, false, activity.Kind, activity.Furniture, activity.Seat, activity.Reason, r.NeedsSnapshot(), candidates));
            _events.Add(new LifeEvent(LifeEventKind.Began, r.Id, activity.Kind, activity.Furniture, activity.Reason));
        }

        /// <summary>目標の加点：料理・読書は未達成の目標、眠るは就寝の時刻の後で未達成の就寝の目標。</summary>
        private int GoalBonusOf(Resident r, ActionKind action) => action switch
        {
            ActionKind.Cook when r.HasOpenGoal(GoalKind.Cook) => Rules.GoalBonus,
            ActionKind.Read when r.HasOpenGoal(GoalKind.Read) => Rules.GoalBonus,
            ActionKind.Sleep when Minute >= Rules.BedtimeMinute && r.HasOpenGoal(GoalKind.Bedtime) => Rules.GoalBonus,
            _ => 0,
        };

        /// <summary>
        /// キューの先頭を始めるなら使う（家具・席・番号）。先頭の家具に空いた席がなければ同じ種類の別の家具の空いた席（一番近い）。
        /// どれもなければ席は −1 で、家具は先頭の家具（候補には予約済みとして残る）。キューが空なら全て −1。距離場は呼ぶ側が求めておく。
        /// </summary>
        internal (int Furniture, int Seat, int Entry) QueueSeat(Resident r)
        {
            if (r.Queue.Count == 0) { return (-1, -1, -1); }
            var head = r.Queue[0];
            var kind = Rules.Map.Furniture[head.Furniture].Kind;
            var own = BestSeat(r, kind, head.Furniture);
            if (own.Seat >= 0) { return (head.Furniture, own.Seat, head.Id); }
            var other = BestSeat(r, kind, -1);
            return other.Seat >= 0 ? (other.Furniture, other.Seat, head.Id) : (head.Furniture, -1, head.Id);
        }

        /// <summary>
        /// 種類 kind の家具（only が 0 以上ならその家具だけ）の空いた席のうち一番近い席（同点は席の番号の順）。なければ (−1, −1)。
        /// 自分が予約している席も空いているとみなさない（選び直しの前に予約は返している）。距離場は呼ぶ側が求めておく。
        /// </summary>
        internal (int Furniture, int Seat) BestSeat(Resident r, FurnitureKind kind, int only)
        {
            _ = r;
            var map = Rules.Map;
            int bestSeat = -1, bestFurniture = -1, bestDist = PathField.Unreachable;
            for (var s = 0; s < map.SeatCount; s++)
            {
                var f = map.SeatFurniture(s);
                if (map.Furniture[f].Kind != kind || (only >= 0 && f != only) || !_reservations.IsFree(s)) { continue; }
                var d = _field.DistanceTo(map.SeatCell(s));
                if (d >= bestDist) { continue; }
                bestDist = d;
                bestSeat = s;
                bestFurniture = f;
            }

            return (bestFurniture, bestSeat);
        }

        /// <summary>他の住人がそのテレビを見ている・見に向かっている。</summary>
        private bool OtherUsingOrHeading(Resident r, int furniture)
        {
            foreach (var o in _residents)
            {
                if (o.Id != r.Id && o.Activity != null && o.Activity.Furniture == furniture) { return true; }
            }

            return false;
        }

        /// <summary>近く（チェビシェフ距離 <see cref="LifeRules.IdleRadius"/> 以内）の歩いて届く床から 1 つ（試合シード × Tick × 住人 × 用途の乱数）。</summary>
        private int WanderTarget(Resident r)
        {
            var map = Rules.Map;
            var options = new List<int>();
            var x0 = map.XOf(r.Cell);
            var y0 = map.YOf(r.Cell);
            for (var cell = 0; cell < map.CellCount; cell++)
            {
                if (!_field.Reaches(cell) || map.SeatAt(cell) >= 0 || cell == map.Entrance) { continue; }
                if (Math.Abs(map.XOf(cell) - x0) > Rules.IdleRadius || Math.Abs(map.YOf(cell) - y0) > Rules.IdleRadius) { continue; }
                options.Add(cell);
            }

            if (options.Count == 0) { return r.Cell; }
            var rng = RandomSeries.Derive(Seed, (int)(Tick * HouseMap.ResidentCount) + r.Id, PurposeWander);
            return options[rng.Next(options.Count)];
        }
    }
}
