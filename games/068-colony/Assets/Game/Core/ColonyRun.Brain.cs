using System.Collections.Generic;

namespace Game.Core
{
    public sealed partial class ColonyRun
    {
        private static readonly ToilStep[] _eatSteps = { ToilStep.GoSource, ToilStep.Pick, ToilStep.Eat };
        private static readonly ToilStep[] _bedSteps = { ToilStep.GoDest, ToilStep.Sleep };
        private static readonly ToilStep[] _groundSleepSteps = { ToilStep.Sleep };
        private static readonly ToilStep[] _workSteps = { ToilStep.GoDest, ToilStep.Work };
        private static readonly ToilStep[] _carrySteps = { ToilStep.GoSource, ToilStep.Pick, ToilStep.GoDest, ToilStep.Put };
        private static readonly ToilStep[] _cookSteps = { ToilStep.GoSource, ToilStep.Pick, ToilStep.GoDest, ToilStep.Work };
        private static readonly ToilStep[] _waitSteps = { ToilStep.Wait };

        /// <summary>
        /// 1 つの候補の計画：行動・取る山・行き先・品目・数と、始めるときにまとめて取る予約。
        /// </summary>
        private readonly struct Plan
        {
            public Plan(ActionKind kind, ToilStep[] steps, int source, int dest, ItemKind item, int count, bool adjacent, int distance)
            {
                Kind = kind;
                Steps = steps;
                Source = source;
                Dest = dest;
                Item = item;
                Count = count;
                Adjacent = adjacent;
                Distance = distance;
            }

            public ActionKind Kind { get; }
            public ToilStep[] Steps { get; }
            public int Source { get; }
            public int Dest { get; }
            public ItemKind Item { get; }
            public int Count { get; }
            public bool Adjacent { get; }
            public int Distance { get; }

            public bool Valid => Steps != null;

            public int Target => Dest >= 0 ? Dest : Source;
        }

        /// <summary>
        /// cell から飢餓の住民が食べに行けるか。<see cref="Decide"/> が食べる計画を作るのと同じ条件（歩いて届く・予約されていない食事か作物）で判定する。
        /// 中断の判定で、飢餓の住民にだけ使う（距離場を 1 回求める）。
        /// </summary>
        internal bool CanEatFrom(int cell)
        {
            _field.Compute(this, cell);
            return PlanEat(starving: true).Valid;
        }

        /// <summary>
        /// 行動を選ぶ（Utility AI）。候補：食べる（空腹）・寝る（疲れ）・優先度が 0 でない仕事 5 種。効用の一番大きい候補を選び、同点は行動の種類の順。
        /// 選んだ候補の予約をまとめて取り（取れなければ次の候補）、選んだ記録と比べた候補を残す。何もなければ待つ。
        /// 休息 0 なら（飢餓で食べ物があるときを除き）その場に倒れ込んで眠る。
        /// </summary>
        internal void Decide(Colonist c)
        {
            _field.Compute(this, c.Cell);
            var plans = new List<(Plan Plan, int Utility)>();
            var candidates = new List<Candidate>();
            var starving = c.Hunger < Rules.StarvingBelow;

            var eatU = Rules.EatUtility(c.Hunger);
            if (eatU > 0)
            {
                var food = PlanEat(starving);
                candidates.Add(new Candidate(ActionKind.Eat, food.Valid ? food.Source : -1, eatU, food.Valid));
                if (food.Valid) { plans.Add((food, eatU)); }
            }

            var exhausted = c.Rest == 0 && !(starving && plans.Count > 0);
            if (exhausted)
            {
                var ground = new Plan(ActionKind.Sleep, _groundSleepSteps, -1, -1, ItemKind.None, 0, false, 0);
                Begin(c, ground, ReasonKind.Exhausted, new List<Candidate> { new(ActionKind.Sleep, -1, Rules.SleepMaxUtility, true) });
                return;
            }

            var sleepU = Rules.SleepUtility(c.Rest);
            if (sleepU > 0)
            {
                var bed = PlanBed();
                var sleep = bed.Valid ? bed : new Plan(ActionKind.Sleep, _groundSleepSteps, -1, -1, ItemKind.None, 0, false, 0);
                candidates.Add(new Candidate(ActionKind.Sleep, sleep.Dest, sleepU, true));
                plans.Add((sleep, sleepU));
            }

            for (var j = 0; j < Kinds.JobCount; j++)
            {
                var job = (JobKind)j;
                var p = c.PriorityOf(job);
                if (p == 0) { continue; }
                var plan = PlanJob(job);
                var u = plan.Valid ? Rules.WorkUtility(p, plan.Distance) : 0;
                candidates.Add(new Candidate(Actions.Of(job), plan.Valid ? plan.Target : -1, u, plan.Valid));
                if (plan.Valid) { plans.Add((plan, u)); }
            }

            // 効用の高い順、同点は行動の種類の順（安定な挿入ソート）
            Sort(plans);
            candidates.Sort((x, y) => x.Utility != y.Utility ? y.Utility.CompareTo(x.Utility) : x.Action.CompareTo(y.Action));
            foreach (var (plan, _) in plans)
            {
                var reason = plan.Kind switch
                {
                    ActionKind.Eat => starving ? ReasonKind.Starving : ReasonKind.Hungry,
                    ActionKind.Sleep => ReasonKind.Tired,
                    _ => ReasonKind.Priority,
                };
                if (Begin(c, plan, reason, candidates)) { return; }
            }

            Begin(c, new Plan(ActionKind.Idle, _waitSteps, -1, -1, ItemKind.None, 0, false, 0), ReasonKind.NothingToDo, candidates);
        }

        private static void Sort(List<(Plan Plan, int Utility)> plans)
        {
            for (var i = 1; i < plans.Count; i++)
            {
                var x = plans[i];
                var j = i - 1;
                while (j >= 0 && (plans[j].Utility < x.Utility || (plans[j].Utility == x.Utility && plans[j].Plan.Kind > x.Plan.Kind)))
                {
                    plans[j + 1] = plans[j];
                    j--;
                }

                plans[j + 1] = x;
            }
        }

        /// <summary>予約をまとめて取って行動を始める。1 件でも取れなければ false（何も変えない）。</summary>
        private bool Begin(Colonist c, Plan plan, ReasonKind reason, List<Candidate> candidates)
        {
            var wanted = new List<Reservation>();
            switch (plan.Kind)
            {
                case ActionKind.Eat:
                    wanted.Add(new Reservation(c.Id, ReserveKind.Pile, plan.Source, plan.Item, 1));
                    break;

                case ActionKind.Sleep:
                    if (plan.Dest >= 0) { wanted.Add(new Reservation(c.Id, ReserveKind.Target, plan.Dest, ItemKind.None, 1)); }
                    break;

                case ActionKind.Build:
                case ActionKind.Chop:
                case ActionKind.Grow:
                    wanted.Add(new Reservation(c.Id, ReserveKind.Target, plan.Dest, ItemKind.None, 1));
                    break;

                case ActionKind.Haul:
                    wanted.Add(new Reservation(c.Id, ReserveKind.Pile, plan.Source, plan.Item, plan.Count));
                    wanted.Add(IsBlueprint(plan.Dest)
                        ? new Reservation(c.Id, ReserveKind.Target, plan.Dest, ItemKind.None, 1)
                        : new Reservation(c.Id, ReserveKind.Space, plan.Dest, plan.Item, plan.Count));
                    break;

                case ActionKind.Cook:
                    wanted.Add(new Reservation(c.Id, ReserveKind.Pile, plan.Source, ItemKind.Crop, plan.Count));
                    wanted.Add(new Reservation(c.Id, ReserveKind.Target, plan.Dest, ItemKind.None, 1));
                    break;
            }

            if (wanted.Count > 0 && !Reservations.TryReserveAll(this, wanted)) { return false; }
            var count = plan.Kind == ActionKind.Eat ? 1 : plan.Count;
            c.Activity = new Activity(plan.Kind, plan.Steps, plan.Source, plan.Dest, plan.Item, count, plan.Adjacent);
            c.LastReason = reason;
            c.SetCandidates(candidates);
            c.Record(new LogEntry(Tick, false, plan.Kind, plan.Target, reason, c.Hunger, c.Rest));
            if (plan.Kind == ActionKind.Sleep && plan.Steps.Length == 1)
            {
                _events.Add(new ColonyEvent(ColonyEventKind.FellAsleep, c.Id, c.Cell, 0));
            }

            return true;
        }

        private bool IsBlueprint(int cell) =>
            _structure[cell] != StructureKind.None && !_built[cell] && !Kinds.IsZone(_structure[cell]);

        /// <summary>一番近い、予約されていない食べ物（食事。飢餓なら作物も、食事を先に）。</summary>
        private Plan PlanEat(bool starving)
        {
            var best = NearestPile(ItemKind.Meal, 1);
            if (best < 0 && starving) { best = NearestPile(ItemKind.Crop, 1); }
            if (best < 0) { return default; }
            return new Plan(ActionKind.Eat, _eatSteps, best, -1, _pileItem[best], 1, false, _field.DistanceTo(best));
        }

        private Plan PlanBed()
        {
            var best = -1;
            var bestDist = PathField.Unreachable;
            for (var i = 0; i < _tree.Length; i++)
            {
                if (!IsBuiltKind(i, StructureKind.Bed) || Reservations.TargetOwner(i) >= 0) { continue; }
                var d = _field.DistanceTo(i);
                if (d < bestDist) { best = i; bestDist = d; }
            }

            return best < 0 ? default : new Plan(ActionKind.Sleep, _bedSteps, -1, best, ItemKind.None, 0, false, bestDist);
        }

        /// <summary>一番近い、予約されていない分が min 以上ある品目の山（同点はマスの番号の小さい方）。</summary>
        private int NearestPile(ItemKind item, int min, PathField? field = null, bool outsideStorage = false)
        {
            var f = field ?? _field;
            var best = -1;
            var bestDist = PathField.Unreachable;
            for (var i = 0; i < _tree.Length; i++)
            {
                if (_pileItem[i] != item || (outsideStorage && IsStorage(i))) { continue; }
                var d = f.DistanceTo(i);
                if (d >= bestDist || Reservations.AvailableAt(this, i) < min) { continue; }
                best = i;
                bestDist = d;
            }

            return best;
        }

        private Plan PlanJob(JobKind job) => job switch
        {
            JobKind.Build => PlanBuild(),
            JobKind.Haul => PlanHaul(),
            JobKind.Chop => PlanChop(),
            JobKind.Grow => PlanGrow(),
            _ => PlanCook(),
        };

        /// <summary>建設：材料が揃った、予約されていない一番近い設計図。</summary>
        private Plan PlanBuild()
        {
            var best = -1;
            var bestDist = PathField.Unreachable;
            for (var i = 0; i < _tree.Length; i++)
            {
                if (!IsBlueprint(i) || _delivered[i] < Rules.CostOf(_structure[i]) || Reservations.TargetOwner(i) >= 0) { continue; }

                // 壁は建てる住民が上に立つので、隣に退く先のない壁は建てに行かない（完成を見合わせて選び直すのを繰り返さない）
                if (_structure[i] == StructureKind.Wall && EscapeOf(i) < 0) { continue; }
                var d = _field.DistanceTo(i);
                if (d < bestDist) { best = i; bestDist = d; }
            }

            return best < 0 ? default : new Plan(ActionKind.Build, _workSteps, -1, best, ItemKind.None, 0, false, bestDist);
        }

        /// <summary>
        /// 運搬：材料の足りない設計図があれば、一番近い木材の山からその山に一番近い設計図へ（設計図が先）。
        /// なければ、置き場の外の一番近い山から、その山に一番近い空きのある運び先へ。
        /// 効用の距離は歩く全ての区間（住民 → 山 → 運び先）。組は近い順の貪欲で選び、全ての組は比べない。
        /// </summary>
        private Plan PlanHaul()
        {
            var needy = false;
            for (var i = 0; i < _tree.Length && !needy; i++)
            {
                needy = IsBlueprint(i) && _delivered[i] < Rules.CostOf(_structure[i]) && Reservations.TargetOwner(i) < 0 && _field.Reaches(i);
            }

            if (needy)
            {
                var source = NearestPile(ItemKind.Wood, 1);
                if (source >= 0)
                {
                    _field2.Compute(this, source);
                    var best = -1;
                    var bestDist = PathField.Unreachable;
                    for (var i = 0; i < _tree.Length; i++)
                    {
                        if (!IsBlueprint(i) || _delivered[i] >= Rules.CostOf(_structure[i]) || Reservations.TargetOwner(i) >= 0) { continue; }
                        var d = _field2.DistanceTo(i);
                        if (d < bestDist) { best = i; bestDist = d; }
                    }

                    if (best >= 0)
                    {
                        var need = Rules.CostOf(_structure[best]) - _delivered[best];
                        var n = Min(need, Rules.CarryCap, Reservations.AvailableAt(this, source));
                        return new Plan(ActionKind.Haul, _carrySteps, source, best, ItemKind.Wood, n, false, _field.DistanceTo(source) + bestDist);
                    }
                }
            }

            // 置き場の外の山を運び先へ（一番近い山から順に、運び先が見つかるまで）
            var tried = new bool[_tree.Length];
            while (true)
            {
                var source = -1;
                var sourceDist = PathField.Unreachable;
                for (var i = 0; i < _tree.Length; i++)
                {
                    if (tried[i] || _pileCount[i] == 0 || IsStorage(i)) { continue; }
                    var d = _field.DistanceTo(i);
                    if (d >= sourceDist || Reservations.AvailableAt(this, i) < 1) { continue; }
                    source = i;
                    sourceDist = d;
                }

                if (source < 0) { return default; }
                tried[source] = true;
                var item = _pileItem[source];
                if (!AnyStorageFor(item)) { continue; }
                _field2.Compute(this, source);
                var dest = -1;
                var destDist = PathField.Unreachable;
                for (var i = 0; i < _tree.Length; i++)
                {
                    if (!IsStorage(i) || Reservations.FreeSpaceAt(this, i, item) < 1) { continue; }
                    var d = _field2.DistanceTo(i);
                    if (d < destDist) { dest = i; destDist = d; }
                }

                if (dest < 0) { continue; }
                var count = Min(Reservations.AvailableAt(this, source), Rules.CarryCap, Reservations.FreeSpaceAt(this, dest, item));
                return new Plan(ActionKind.Haul, _carrySteps, source, dest, item, count, false, sourceDist + destDist);
            }
        }

        /// <summary>伐採：印の付いた、予約されていない一番近い木（隣に立つ）。</summary>
        private Plan PlanChop()
        {
            var best = -1;
            var bestDist = PathField.Unreachable;
            for (var i = 0; i < _tree.Length; i++)
            {
                if (!_tree[i] || !_chopMark[i] || Reservations.TargetOwner(i) >= 0) { continue; }
                var (_, d) = _field.NearestNeighborOf(this, i);
                if (d < bestDist) { best = i; bestDist = d; }
            }

            return best < 0 ? default : new Plan(ActionKind.Chop, _workSteps, -1, best, ItemKind.None, 0, true, bestDist);
        }

        /// <summary>栽培：植わっていない、または育ちきった、予約されていない一番近い畑のマス。</summary>
        private Plan PlanGrow()
        {
            var best = -1;
            var bestDist = PathField.Unreachable;
            for (var i = 0; i < _tree.Length; i++)
            {
                if (_structure[i] != StructureKind.Field || (Planted(i) && !Ripe(i)) || Reservations.TargetOwner(i) >= 0) { continue; }
                var d = _field.DistanceTo(i);
                if (d < bestDist) { best = i; bestDist = d; }
            }

            return best < 0 ? default : new Plan(ActionKind.Grow, _workSteps, -1, best, ItemKind.None, 0, false, bestDist);
        }

        /// <summary>
        /// 調理：食事 1 つ分の作物が予約されずに残る一番近い山と、予約されていない一番近い調理台。
        /// 効用の距離は歩く全ての区間（住民 → 山 → 調理台）。
        /// </summary>
        private Plan PlanCook()
        {
            var stove = -1;
            var stoveDist = PathField.Unreachable;
            for (var i = 0; i < _tree.Length; i++)
            {
                if (!IsBuiltKind(i, StructureKind.Stove) || Reservations.TargetOwner(i) >= 0) { continue; }
                var d = _field.DistanceTo(i);
                if (d < stoveDist) { stove = i; stoveDist = d; }
            }

            if (stove < 0) { return default; }
            var source = NearestPile(ItemKind.Crop, Rules.CropsPerMeal);
            if (source < 0) { return default; }
            _field2.Compute(this, source);
            if (!_field2.Reaches(stove)) { return default; }
            var walk = _field.DistanceTo(source) + _field2.DistanceTo(stove);
            return new Plan(ActionKind.Cook, _cookSteps, source, stove, ItemKind.Crop, Rules.CropsPerMeal, false, walk);
        }

        private bool AnyStorageFor(ItemKind item)
        {
            for (var i = 0; i < _tree.Length; i++)
            {
                if (IsStorage(i) && Reservations.FreeSpaceAt(this, i, item) > 0) { return true; }
            }

            return false;
        }

        private static int Min(int a, int b, int c) => a < b ? (a < c ? a : c) : (b < c ? b : c);
    }
}
