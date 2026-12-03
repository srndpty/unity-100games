using System;
using System.Collections.Generic;

namespace Game.Core
{
    public sealed partial class ColonyRun
    {
        /// <summary>1 Tick 進める。決着後は何もしない（出来事は消す、047）。</summary>
        public void Step()
        {
            _events.Clear();
            if (Finished) { return; }
            if (Tick > 0 && TimeOfDay == 0) { _events.Add(new ColonyEvent(ColonyEventKind.DayBegan, -1, -1, Day)); }

            PlaceHeld();
            NeedsPhase();
            DecidePhase();
            ToilPhase();
            Tick++;

            if (AliveCount == 0)
            {
                Result = ColonyOutcome.Lost;
                _events.Add(new ColonyEvent(ColonyEventKind.Lost, -1, -1, 0));
            }
            else if (Tick >= Rules.TotalTicks)
            {
                Result = ColonyOutcome.Won;
                _events.Add(new ColonyEvent(ColonyEventKind.Won, -1, -1, AliveCount));
            }
        }

        /// <summary>今の Tick で段を処理する住民の順（Tick ごとに先頭を 1 人ずつ回す）。</summary>
        internal int OrderAt(int i) => (int)((Tick + i) % _colonists.Length);

        // ---- 段 1：欲求 ----

        internal void NeedsPhase()
        {
            for (var i = 0; i < _colonists.Length; i++)
            {
                var c = _colonists[OrderAt(i)];
                if (!c.Alive) { continue; }
                c.Hunger = Math.Max(0, c.Hunger - Rules.HungerDecay);
                if (c.Sleeping)
                {
                    var gain = c.Activity!.Dest >= 0 ? Rules.BedRestGain : Rules.GroundRestGain;
                    c.Rest = Math.Min(Rules.NeedMax, c.Rest + gain);
                }
                else
                {
                    c.Rest = Math.Max(0, c.Rest - Rules.RestDecay);
                }

                c.StarveCount = c.Hunger == 0 ? c.StarveCount + 1 : 0;
                if (c.StarveCount >= Rules.StarveTicks) { Collapse(c); }
            }
        }

        private void Collapse(Colonist c)
        {
            if (c.Activity != null) { EndActivity(c, ReasonKind.Collapsed); }
            c.Alive = false;
            c.CollapsedAt = Tick;
            c.Next = -1;
            c.MoveDone = 0;
            c.MoveTotal = 0;
            _events.Add(new ColonyEvent(ColonyEventKind.Collapsed, c.Id, c.Cell, 0));
        }

        // ---- 段 2：選び直し ----

        /// <summary>
        /// 中断の判定をしてから、行動のない止まっている住民に行動を選ばせる。歩いている途中の住民は次のマスに着いてから選ぶ。
        /// <list type="bullet">
        /// <item>飢餓で、食べに行ける（<see cref="Decide"/> と同じ条件：歩いて届く・予約されていない食べ物がある）→ 中断して食べる。</item>
        /// <item>休息 0 → 中断してその場で眠る。ただし飢餓で食べに行ける、または飢餓で既に食べに行っている（食べ物を予約・手に持っている）ときは食べるのを先にする。</item>
        /// </list>
        /// 判定に食べ物の有無だけを使うと、届かない食べ物のために中断と選び直しを毎 Tick 繰り返し、予約・手に持った食べ物は数えずに食べるのを休息 0 で止める。
        /// </summary>
        internal void DecidePhase()
        {
            for (var i = 0; i < _colonists.Length; i++)
            {
                var c = _colonists[OrderAt(i)];
                if (!c.Alive) { continue; }
                var a = c.Activity;
                if (a != null)
                {
                    var starving = c.Hunger < Rules.StarvingBelow;
                    var eating = starving && (a.Kind == ActionKind.Eat || CanEatFrom(c.Moving ? c.Next : c.Cell));
                    if (eating && a.Kind != ActionKind.Eat)
                    {
                        EndActivity(c, ReasonKind.StarvingInterrupt);
                    }
                    else if (!eating && a.Kind != ActionKind.Sleep && c.Rest == 0)
                    {
                        EndActivity(c, ReasonKind.ExhaustedInterrupt);
                    }
                }

                if (c.Activity == null && !c.Moving) { Decide(c); }
            }
        }

        // ---- 段 3：手順 ----

        internal void ToilPhase()
        {
            for (var i = 0; i < _colonists.Length; i++)
            {
                var c = _colonists[OrderAt(i)];
                if (!c.Alive) { continue; }
                if (c.Moving)
                {
                    c.MoveDone++;
                    if (c.MoveDone >= c.MoveTotal) { Arrive(c); }
                    continue;
                }

                if (c.Activity != null) { RunToil(c); }
            }
        }

        private static void Arrive(Colonist c)
        {
            c.Cell = c.Next;
            c.Next = -1;
            c.MoveDone = 0;
            c.MoveTotal = 0;
        }

        /// <summary>今の段を進める。行き先に着いている・取る・置くは同じ Tick の中で次の段へ続け、歩く 1 歩・作業・食べる・眠る・待つで Tick を使う。</summary>
        private void RunToil(Colonist c)
        {
            for (var guard = 0; guard < 16; guard++)
            {
                var a = c.Activity;
                if (a == null) { return; }
                switch (a.Current)
                {
                    case ToilStep.GoSource:
                    case ToilStep.GoDest:
                        if (!Walk(c, a)) { return; }
                        break;

                    case ToilStep.Pick:
                        if (!PickStep(c, a)) { return; }
                        break;

                    case ToilStep.Put:
                        PutStep(c, a);
                        if (c.Activity == null) { return; }
                        break;

                    case ToilStep.Work:
                        WorkStep(c, a);
                        return;

                    case ToilStep.Eat:
                        EatStep(c, a);
                        return;

                    case ToilStep.Sleep:
                        if (c.Rest >= Rules.NeedMax)
                        {
                            _events.Add(new ColonyEvent(ColonyEventKind.WokeUp, c.Id, c.Cell, 0));
                            EndActivity(c, ReasonKind.Completed);
                        }

                        return;

                    case ToilStep.Wait:
                        a.Progress++;
                        if (a.Progress >= Rules.IdleTicks) { EndActivity(c, ReasonKind.Completed); }
                        return;
                }
            }

            throw new InvalidOperationException("手順が同じ Tick の中で進み続けた");
        }

        /// <summary>行き先へ歩く。着いていれば段を進めて true（同じ Tick で次の段へ）、1 歩を始めたら false。</summary>
        private bool Walk(Colonist c, Activity a)
        {
            var goal = a.Current == ToilStep.GoSource ? a.Source : a.Dest;
            if (AtGoal(c.Cell, goal, a.DestAdjacent && a.Current == ToilStep.GoDest))
            {
                Advance(a);
                return true;
            }

            if (a.Path == null || a.PathIndex >= a.Path.Count || !Walkable(a.Path[a.PathIndex]))
            {
                var path = PlanPath(c.Cell, goal, a.DestAdjacent && a.Current == ToilStep.GoDest);
                if (path == null || path.Count == 0)
                {
                    EndActivity(c, ReasonKind.NoPath);
                    return false;
                }

                a.Path = path;
                a.PathIndex = 0;
            }

            var next = a.Path[a.PathIndex++];
            c.Next = next;
            c.MoveTotal = EnterCost(next);
            c.MoveDone = 1;
            if (c.MoveDone >= c.MoveTotal) { Arrive(c); }
            return false;
        }

        private bool AtGoal(int cell, int goal, bool adjacent)
        {
            if (!adjacent) { return cell == goal; }
            for (var d = 0; d < 4; d++)
            {
                if (Rules.Map.Neighbor(goal, d) == cell) { return true; }
            }

            return false;
        }

        /// <summary>経路を作る（行き先は対象そのもの、または対象の隣で一番近いマス）。届かなければ null。</summary>
        internal List<int>? PlanPath(int from, int goal, bool adjacent)
        {
            _field.Compute(this, from);
            if (!adjacent) { return _field.PathTo(goal); }
            var (cell, _) = _field.NearestNeighborOf(this, goal);
            return cell < 0 ? null : _field.PathTo(cell);
        }

        private static void Advance(Activity a)
        {
            a.Stage++;
            a.Progress = 0;
            a.Path = null;
            a.PathIndex = 0;
        }

        private bool PickStep(Colonist c, Activity a)
        {
            if (_pileItem[a.Source] != a.Item || Reservations.CountOf(c.Id, ReserveKind.Pile, a.Source) < a.Count)
            {
                EndActivity(c, ReasonKind.TargetGone);
                return false;
            }

            TakeFromPile(c, a.Source, a.Count);
            Advance(a);
            return true;
        }

        private void PutStep(Colonist c, Activity a)
        {
            var dest = a.Dest;
            if (_structure[dest] != StructureKind.None && !_built[dest] && !Kinds.IsZone(_structure[dest]))
            {
                // 設計図へ納める
                if (Reservations.TargetOwner(dest) != c.Id)
                {
                    EndActivity(c, ReasonKind.TargetGone);
                    return;
                }

                var need = Rules.CostOf(_structure[dest]) - _delivered[dest];
                var n = Math.Min(need, c.CarryCount);
                _delivered[dest] += n;
                c.CarryCount -= n;
                if (c.CarryCount == 0) { c.CarryItem = ItemKind.None; }
            }
            else
            {
                // 運び先へ置く（予約した空きに置く）
                if (Reservations.CountOf(c.Id, ReserveKind.Space, dest) < c.CarryCount)
                {
                    EndActivity(c, ReasonKind.TargetGone);
                    return;
                }

                Reservations.ReleaseSpace(c.Id, dest);
                _pileItem[dest] = c.CarryItem;
                _pileCount[dest] += c.CarryCount;
                c.CarryItem = ItemKind.None;
                c.CarryCount = 0;
            }

            EndActivity(c, ReasonKind.Completed);
        }

        private int WorkRateAt(int cell) => IsLit(cell) ? ColonyConfig.LitWorkRate : ColonyConfig.DarkWorkRate;

        private void WorkStep(Colonist c, Activity a)
        {
            var dest = a.Dest;
            var rate = WorkRateAt(c.Cell);
            switch (a.Kind)
            {
                case ActionKind.Build:
                    {
                        var kind = _structure[dest];
                        if (kind == StructureKind.None || _built[dest] || _delivered[dest] < Rules.CostOf(kind))
                        {
                            EndActivity(c, ReasonKind.TargetGone);
                            return;
                        }

                        _work[dest] = Math.Min(Rules.WorkOf(kind), _work[dest] + rate);
                        if (_work[dest] < Rules.WorkOf(kind)) { return; }
                        if (!CanComplete(dest))
                        {
                            // 壁の上の住民の逃げ場がない：完成を見合わせ（作業の進みは満ちたまま）、逃げ場ができたら建て直す
                            EndActivity(c, ReasonKind.WouldTrap);
                            return;
                        }

                        // 行動を先に終えてから完成させる（壁なら建てた住民も他の住民と同じく隣へ退く）
                        EndActivity(c, ReasonKind.Completed);
                        CompleteStructure(dest);
                        return;
                    }

                case ActionKind.Chop:
                    if (!_tree[dest] || !_chopMark[dest])
                    {
                        EndActivity(c, ReasonKind.TargetGone);
                        return;
                    }

                    _work[dest] += rate;
                    if (_work[dest] >= Rules.ChopWork)
                    {
                        _tree[dest] = false;
                        _chopMark[dest] = false;
                        _work[dest] = 0;
                        Ledger.TreesChopped++;
                        Ledger.Produce(ItemKind.Wood, Rules.ChopYield);
                        EndActivity(c, ReasonKind.Completed);
                        DropNear(dest, ItemKind.Wood, Rules.ChopYield);
                        _events.Add(new ColonyEvent(ColonyEventKind.Chopped, c.Id, dest, Rules.ChopYield));
                    }

                    return;

                case ActionKind.Grow:
                    {
                        if (_structure[dest] != StructureKind.Field)
                        {
                            EndActivity(c, ReasonKind.TargetGone);
                            return;
                        }

                        var harvest = Planted(dest);
                        if (harvest && !Ripe(dest))
                        {
                            EndActivity(c, ReasonKind.TargetGone);
                            return;
                        }

                        _work[dest] += rate;
                        if (_work[dest] < (harvest ? Rules.HarvestWork : Rules.PlantWork)) { return; }
                        _work[dest] = 0;
                        if (harvest)
                        {
                            _readyAt[dest] = -1;
                            Ledger.Harvests++;
                            Ledger.Produce(ItemKind.Crop, Rules.CropYield);
                            EndActivity(c, ReasonKind.Completed);
                            DropNear(dest, ItemKind.Crop, Rules.CropYield);
                            _events.Add(new ColonyEvent(ColonyEventKind.Harvested, c.Id, dest, Rules.CropYield));
                        }
                        else
                        {
                            _readyAt[dest] = Tick + Rules.GrowTicks + _growRng.Range(-Rules.GrowJitter, Rules.GrowJitter);
                            EndActivity(c, ReasonKind.Completed);
                            _events.Add(new ColonyEvent(ColonyEventKind.Planted, c.Id, dest, 0));
                        }

                        return;
                    }

                case ActionKind.Cook:
                    if (_structure[dest] != StructureKind.Stove || !_built[dest])
                    {
                        EndActivity(c, ReasonKind.TargetGone);
                        return;
                    }

                    a.Progress += rate;
                    if (a.Progress < Rules.CookWork) { return; }
                    Ledger.Consume(ItemKind.Crop, c.CarryCount);
                    c.CarryItem = ItemKind.None;
                    c.CarryCount = 0;
                    Ledger.Produce(ItemKind.Meal, 1);
                    Ledger.MealsCooked++;
                    EndActivity(c, ReasonKind.Completed);
                    DropNear(dest, ItemKind.Meal, 1);
                    _events.Add(new ColonyEvent(ColonyEventKind.Cooked, c.Id, dest, 1));
                    return;

                default:
                    throw new InvalidOperationException($"作業の段のない行動 {a.Kind}");
            }
        }

        private void EatStep(Colonist c, Activity a)
        {
            a.Progress++;
            if (a.Progress < EatTicksAt(c.Cell)) { return; }
            var item = c.CarryItem;
            var nutrition = item == ItemKind.Meal ? Rules.MealNutrition : Rules.CropNutrition;
            Ledger.Consume(item, 1);
            if (item == ItemKind.Meal) { Ledger.MealsEaten++; }
            else { Ledger.CropsEaten++; }
            c.CarryCount--;
            if (c.CarryCount == 0) { c.CarryItem = ItemKind.None; }
            c.Hunger = Math.Min(Rules.NeedMax, c.Hunger + nutrition);
            c.StarveCount = 0;
            _events.Add(new ColonyEvent(ColonyEventKind.Ate, c.Id, c.Cell, (int)item));
            EndActivity(c, ReasonKind.Completed);
        }

        /// <summary>そのマスで食べる Tick（同じマスか隣に完成したテーブルがあれば短い）。</summary>
        public int EatTicksAt(int cell)
        {
            if (IsBuiltKind(cell, StructureKind.Table)) { return Rules.TableEatTicks; }
            for (var d = 0; d < 4; d++)
            {
                var n = Rules.Map.Neighbor(cell, d);
                if (n >= 0 && IsBuiltKind(n, StructureKind.Table)) { return Rules.TableEatTicks; }
            }

            return Rules.EatTicks;
        }

        private bool IsBuiltKind(int cell, StructureKind kind) => _structure[cell] == kind && _built[cell];

        /// <summary>
        /// 完成させられるか。壁は、そのマスに立つ住民が隣の歩けるマスへ退けるときだけ（壁や岩を越えて逃がさない）。
        /// 歩いている途中で入ろうとしている住民は今のマスに留まるので数えない。
        /// </summary>
        private bool CanComplete(int cell)
        {
            if (_structure[cell] != StructureKind.Wall) { return true; }
            foreach (var c in _colonists)
            {
                if (c.Alive && c.Cell == cell) { return EscapeOf(cell) >= 0; }
            }

            return true;
        }

        /// <summary>壁のマスから退く先：上・右・下・左の順で最初の歩けるマス（なければ −1）。</summary>
        private int EscapeOf(int cell)
        {
            for (var d = 0; d < 4; d++)
            {
                var n = Rules.Map.Neighbor(cell, d);
                if (n >= 0 && Walkable(n)) { return n; }
            }

            return -1;
        }

        /// <summary>
        /// 設計図を完成させる。納めた木材は消費に数える。壁なら、そのマスの住民を退かせる（<see cref="CanComplete"/> で確かめた後に呼ぶ）。
        /// <list type="bullet">
        /// <item>壁のマスに立つ住民：出て行く途中なら行き先のマスへ、そうでなければ隣の歩けるマスへ退く。</item>
        /// <item>壁のマスへ入ろうとしていた住民：今のマスに留まる。</item>
        /// </list>
        /// どちらも経路を作り直し、作業の段で対象から離れてしまった住民は行動を中断する（予約を返す）。
        /// </summary>
        private void CompleteStructure(int cell)
        {
            var kind = _structure[cell];
            _built[cell] = true;
            Ledger.Consume(ItemKind.Wood, _delivered[cell]);
            _delivered[cell] = 0;
            _work[cell] = 0;
            Ledger.Built++;
            if (kind == StructureKind.Torch) { RecomputeLight(); }
            if (kind == StructureKind.Wall)
            {
                foreach (var c in _colonists)
                {
                    if (!c.Alive) { continue; }
                    if (c.Cell == cell)
                    {
                        var to = c.Moving && c.Next != cell && Walkable(c.Next) ? c.Next : EscapeOf(cell);
                        if (to < 0) { throw new InvalidOperationException($"壁 {cell} の上の住民 {c.Id} の逃げ場がない（CanComplete を確かめていない）"); }
                        c.Cell = to;
                    }
                    else if (c.Next != cell)
                    {
                        continue;
                    }

                    c.Next = -1;
                    c.MoveDone = 0;
                    c.MoveTotal = 0;
                    var a = c.Activity;
                    if (a == null) { continue; }
                    a.Path = null;
                    a.PathIndex = 0;
                    if (a.Current == ToilStep.Work && !AtGoal(c.Cell, a.Dest, a.DestAdjacent)) { EndActivity(c, ReasonKind.Displaced); }
                }
            }

            _events.Add(new ColonyEvent(ColonyEventKind.Built, -1, cell, (int)kind));
        }

        /// <summary>
        /// 行動を終える（完了・取消・中断の全てがここを通る）。予約を全て解放し、運んでいた物は今のマスの近くに置き、終えた記録を残す。
        /// 歩いている途中なら次のマスまでは歩き切る（位置は手順に依らない）。
        /// </summary>
        internal void EndActivity(Colonist c, ReasonKind reason)
        {
            var a = c.Activity;
            if (a == null) { return; }
            c.Activity = null;
            Reservations.ReleaseOwner(c.Id);
            if (c.CarryCount > 0)
            {
                var item = c.CarryItem;
                var count = c.CarryCount;
                c.CarryItem = ItemKind.None;
                c.CarryCount = 0;
                DropNear(c.Moving ? c.Next : c.Cell, item, count);
            }

            c.Record(new LogEntry(Tick, true, a.Kind, a.Dest >= 0 ? a.Dest : a.Source, reason, c.Hunger, c.Rest));
            if (reason != ReasonKind.Completed)
            {
                _events.Add(new ColonyEvent(ColonyEventKind.Interrupted, c.Id, c.Cell, (int)reason));
            }
        }
    }
}
