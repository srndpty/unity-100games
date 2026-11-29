using System;
using System.Collections.Generic;
using Game.Core;
using IntGeometry;

namespace Game.App
{
    /// <summary>CPU の強さと癖（設定アセットから作る。遊んで決める値）。</summary>
    public sealed class CpuSettings
    {
        /// <summary>判断の間隔（Tick）。</summary>
        public int ThinkTicks { get; set; } = 10;

        /// <summary>作業員の目標の数。</summary>
        public int WorkerTarget { get; set; } = 12;

        /// <summary>作業員のうち木材を集める割合（%）。</summary>
        public int WoodPercent { get; set; } = 35;

        /// <summary>最初の攻撃の兵の数と、攻撃ごとに増やす数・上限。</summary>
        public int FirstWave { get; set; } = 6;
        public int WaveGrowth { get; set; } = 2;
        public int MaxWave { get; set; } = 24;

        /// <summary>この Tick より前には攻めない（人間が準備する時間）。</summary>
        public int FirstAttackTicks { get; set; } = 3600;

        /// <summary>本拠地の中心からこの距離に入った敵を迎え撃つ。</summary>
        public int DefendRange { get; set; } = 12 * Space.Cell;

        /// <summary>2 つ目の兵舎を建て始める Tick。</summary>
        public int SecondBarracksTicks { get; set; } = 6000;

        /// <summary>人口の余りがこれ以下になったら補給所を建てる。</summary>
        public int SupplyMargin { get; set; } = 4;

        /// <summary>この Tick のあいだ攻撃を始めなければ、そろっていなくても自陣の兵で攻める（膠着から抜ける）。</summary>
        public int StallTicks { get; set; } = 3600;

        public CpuSettings Copy() => (CpuSettings)MemberwiseClone();

        /// <summary>早く攻める組（作業員 8・木材 25 %・90 秒から 4 体で攻める・4 分から 2 つ目の兵舎）。戦略の比較と操縦役の通しで使う。</summary>
        public static CpuSettings EarlyAttack() => new() { WorkerTarget = 8, WoodPercent = 25, FirstAttackTicks = 1800, FirstWave = 4, SecondBarracksTicks = 4800 };

        /// <summary>経済を厚くする組（作業員 16・木材 40 %・4 分から 10 体で攻める）。戦略の比較で使う。</summary>
        public static CpuSettings Economy() => new() { WorkerTarget = 16, WoodPercent = 40, FirstAttackTicks = 4800, FirstWave = 10, SecondBarracksTicks = 6000 };

        public IReadOnlyList<string> Validate()
        {
            var e = new List<string>();
            void Range(string name, int value, int min, int max)
            {
                if (value < min || value > max) { e.Add($"{name} は {min}〜{max}（{value}）"); }
            }

            Range(nameof(ThinkTicks), ThinkTicks, 1, 200);
            Range(nameof(WorkerTarget), WorkerTarget, 1, 40);
            Range(nameof(WoodPercent), WoodPercent, 0, 100);
            Range(nameof(FirstWave), FirstWave, 1, 50);
            Range(nameof(WaveGrowth), WaveGrowth, 0, 20);
            Range(nameof(MaxWave), MaxWave, 1, 50);
            Range(nameof(FirstAttackTicks), FirstAttackTicks, 0, 72000);
            Range(nameof(DefendRange), DefendRange, Space.Cell, 40 * Space.Cell);
            Range(nameof(SecondBarracksTicks), SecondBarracksTicks, 0, 72000);
            Range(nameof(SupplyMargin), SupplyMargin, 0, 20);
            Range(nameof(StallTicks), StallTicks, 200, 72000);
            if (FirstWave > MaxWave) { e.Add($"FirstWave（{FirstWave}）は MaxWave（{MaxWave}）以下"); }
            return e;
        }
    }

    /// <summary>乱数の用途（試合シード × 陣営 × 用途の系列）。</summary>
    public static class RandomPurpose
    {
        public const int Cpu = 1;
    }

    /// <summary>
    /// CPU：決まった順で経済（補給所と兵舎・作業員の割り振り・作業員の生産）を整え、兵を作り、兵がそろうごとに相手の本拠地へ攻撃移動で攻める。
    /// 自陣に敵が入ったら迎え撃つ。人間と同じ <see cref="Command"/> だけを出し、Core の状態を直接変えない（霧はないので全体を見る）。
    /// 1 回の判断で複数の指示を出すので、判断の中で資源・作業員・建設場所・人口を予約し、同じ作業員に 2 つの指示を出さず、払えない・置けない指示を出さない。
    /// 呼んだ側は指示ごとに <see cref="Report"/> で受付の結果を返す。兵種の順と攻撃の回数は、受け付けられたときだけ進める。
    /// 置き場所・資源の同点は「陣営から見たマスの順」で決め、点対称の面で座席に偏らない（058）。
    /// </summary>
    public sealed class CpuPlayer
    {
        private static readonly UnitKind[] _mix = { UnitKind.Infantry, UnitKind.Archer, UnitKind.Infantry, UnitKind.Archer, UnitKind.Siege };

        private readonly CpuSettings _s;
        private readonly RandomSeries _rng;
        private readonly List<Command> _out = new();
        private readonly Dictionary<Command, Action> _onAccept = new();
        private readonly HashSet<int> _reserved = new();
        private readonly List<CellRect> _planned = new();
        private readonly List<int> _ids = new();
        private readonly Dictionary<int, bool> _reachable = new();
        private readonly PathFinder _finder = new();
        private readonly List<int> _cells = new();
        private int _reachVersion = -1;
        private int _nextThink;
        private int _mixIndex;
        private int _wave;
        private int _lastWaveTick;
        private int _ore;
        private int _wood;
        private int _supplyFree;

        public CpuPlayer(int side, CpuSettings settings, int matchSeed)
        {
            if (side < 0 || side >= Match.Sides) { throw new ArgumentOutOfRangeException(nameof(side)); }
            _s = settings?.Copy() ?? throw new ArgumentNullException(nameof(settings));
            var errors = _s.Validate();
            if (errors.Count > 0) { throw new ArgumentException("設定が範囲の外です：" + string.Join("、", errors), nameof(settings)); }
            Side = side;
            _rng = RandomSeries.Derive(matchSeed, side, RandomPurpose.Cpu);
            _wave = _s.FirstWave;
        }

        public int Side { get; }

        /// <summary>攻撃を始めた回数（受け付けられた攻撃移動だけ）。</summary>
        public int Waves { get; private set; }

        /// <summary>今の攻撃の兵の数。</summary>
        public int WaveSize => _wave;

        /// <summary>受付で拒否された指示の数（統計とテスト用。0 のはず）。</summary>
        public int Rejected { get; private set; }

        /// <summary>作業員で相手の本拠地を攻めた回数（終わらない試合を作らないための最後の手）。</summary>
        public int Desperate { get; private set; }

        /// <summary>判断の時なら指示の列を作る（呼んだ側が順に <see cref="Match.Issue"/> し、結果を <see cref="Report"/> で返す）。</summary>
        public IReadOnlyList<Command> Think(Match m)
        {
            if (m == null) { throw new ArgumentNullException(nameof(m)); }
            _out.Clear();
            _onAccept.Clear();
            _reserved.Clear();
            _planned.Clear();
            if (m.IsOver || m.Tick < _nextThink) { return _out; }
            _nextThink = m.Tick + _s.ThinkTicks;
            var hq = Base(m, Side);
            if (hq == null) { return _out; }
            var t = m.TreasuryOf(Side);
            _ore = t.Ore;
            _wood = t.Wood;

            // 建設費は基礎を置くときに払うので、現場へ歩いている作業員の分は先に除いておく（後の判断で使い込んで基礎を置けなくしない）。
            foreach (var u in m.Units)
            {
                if (u.Side != Side || u.Order.Kind != OrderKind.Build || u.SiteId >= 0) { continue; }
                var cost = m.Rules.CostOf(u.Order.Building);
                _ore -= Math.Min(_ore, cost.Ore);
                _wood -= Math.Min(_wood, cost.Wood);
            }

            _supplyFree = m.SupplyCap(Side) - m.SupplyUsed(Side) - QueuedPop(m);

            // 建物（補給所の費用を先に確保する）→ 採掘の割り振り → 作業員 → 兵 → 軍。
            Structures(m, hq);
            Gather(m, hq);
            Workers(m, hq);
            Soldiers(m);
            Army(m, hq);
            return _out;
        }

        /// <summary>指示の受付の結果を返す。受け付けられた指示だけが兵種の順・攻撃の回数を進める。</summary>
        public void Report(Command command, Rejection result)
        {
            if (command == null) { throw new ArgumentNullException(nameof(command)); }
            if (result != Rejection.None)
            {
                Rejected++;
                return;
            }

            if (_onAccept.TryGetValue(command, out var accept)) { accept(); }
        }

        private void Emit(Command c, Action? onAccept = null)
        {
            _out.Add(c);
            foreach (var id in c.Units) { _reserved.Add(id); }
            if (onAccept != null) { _onAccept[c] = onAccept; }
        }

        private static Building? Base(Match m, int side)
        {
            foreach (var b in m.Buildings)
            {
                if (b.Side == side && b.Kind == BuildingKind.Base) { return b; }
            }

            return null;
        }

        private int QueuedPop(Match m)
        {
            var n = 0;
            foreach (var b in m.Buildings)
            {
                if (b.Side != Side) { continue; }
                for (var i = 0; i < b.Queue.Count; i++) { n += m.Rules.Pop(b.Queue[i]); }
            }

            return n;
        }

        private bool Spend(Cost c)
        {
            if (c.Ore > _ore || c.Wood > _wood) { return false; }
            _ore -= c.Ore;
            _wood -= c.Wood;
            return true;
        }

        // ---- 建物 ----

        private void Structures(Match m, Building hq)
        {
            var barracks = 0;
            var depotPending = false;
            foreach (var b in m.Buildings)
            {
                if (b.Side != Side) { continue; }
                if (b.Kind == BuildingKind.Barracks) { barracks++; }
                if (b.Kind == BuildingKind.Depot && !b.Complete) { depotPending = true; }
            }

            foreach (var u in m.Units)
            {
                if (u.Side != Side || u.Order.Kind != OrderKind.Build) { continue; }
                if (u.Order.Building == BuildingKind.Barracks) { barracks++; }
                if (u.Order.Building == BuildingKind.Depot) { depotPending = true; }
            }

            // 作業員が離れた基礎には別の作業員を送る（1 つの判断で同じ作業員を 2 つに使わない）。
            foreach (var b in m.Buildings)
            {
                if (b.Side == Side && !b.Complete && b.Builders == 0 && !Assigned(m, b) && NearestWorker(m, b.Rect.CenterUnits) is { } w)
                {
                    Emit(Command.Resume(new[] { w.Id }, b.Id));
                }
            }

            if (!depotPending && m.SupplyCap(Side) < m.Rules.MaxSupply && _supplyFree <= _s.SupplyMargin)
            {
                // 補給所の費用は兵や作業員より先に確保する：払えなければ、この判断では手元の資源をその分だけ使わずに貯める。
                var cost = m.Rules.CostOf(BuildingKind.Depot);
                if (cost.Ore > _ore || cost.Wood > _wood)
                {
                    _ore -= Math.Min(_ore, cost.Ore);
                    _wood -= Math.Min(_wood, cost.Wood);
                }
                else
                {
                    Place(m, hq, BuildingKind.Depot);
                }
            }

            var workers = 0;
            foreach (var u in m.Units)
            {
                if (u.Side == Side && u.Kind == UnitKind.Worker) { workers++; }
            }

            if (barracks == 0 && workers >= 6) { Place(m, hq, BuildingKind.Barracks); }
            else if (barracks == 1 && m.Tick >= _s.SecondBarracksTicks && _ore >= 300) { Place(m, hq, BuildingKind.Barracks); }
        }

        private bool Assigned(Match m, Building b)
        {
            foreach (var u in m.Units)
            {
                if (u.Side == Side && (u.SiteId == b.Id || (u.Order.Kind == OrderKind.Resume && u.Order.Target == b.Id))) { return true; }
            }

            return false;
        }

        /// <summary>建物を置く指示を出す（費用・場所・作業員の全てがそろったときだけ、費用と作業員と場所と人口を予約する）。</summary>
        private void Place(Match m, Building hq, BuildingKind kind)
        {
            var cost = m.Rules.CostOf(kind);
            if (cost.Ore > _ore || cost.Wood > _wood) { return; }
            if (Site(m, hq, kind) is not { } site) { return; }
            var size = m.Rules.Size(kind);
            var rect = new CellRect(site.X, site.Y, size, size);
            var w = NearestWorker(m, rect.CenterUnits);
            if (w == null) { return; }
            Spend(cost);
            _planned.Add(new CellRect(rect.X - 1, rect.Y - 1, size + 2, size + 2));
            if (kind == BuildingKind.Depot) { _supplyFree += m.Rules.Supply(BuildingKind.Depot); }
            Emit(Command.Build(w.Id, kind, site.X, site.Y));
        }

        /// <summary>
        /// 本拠地から面の中央の方へ 4 マス寄せた点に近い順で、周り 1 マスも空いている置き場所（資源と通り道をふさがない）。
        /// 歩いている作業員の建設の予定と、この判断で決めた予定にも重ならない。同じ距離は陣営から見たマスの順。
        /// </summary>
        private (int X, int Y)? Site(Match m, Building hq, BuildingKind kind)
        {
            var size = m.Rules.Size(kind);
            var center = hq.Rect.CenterUnits;
            var mid = new Vec2i(m.Grid.Width * Space.Half, m.Grid.Height * Space.Half);
            var anchor = center + IntMath.Scale(mid - center, 4 * Space.Cell);
            (int X, int Y)? best = null;
            long bestD = long.MaxValue;
            var bestR = int.MaxValue;
            for (var y = hq.Rect.Y - 9; y <= hq.Rect.Y + 9; y++)
            {
                for (var x = hq.Rect.X - 9; x <= hq.Rect.X + 9; x++)
                {
                    if (m.CheckSite(Side, kind, x, y) != Rejection.None) { continue; }
                    var rect = new CellRect(x, y, size, size);
                    if (!m.Grid.IsFree(rect) || !Margin(m, rect)) { continue; }
                    var d = Vec2i.DistanceSquared(rect.CenterUnits, anchor);
                    var r = m.Relative(Side, x, y);
                    if (d < bestD || (d == bestD && r < bestR))
                    {
                        best = (x, y);
                        bestD = d;
                        bestR = r;
                    }
                }
            }

            return best;
        }

        /// <summary>矩形の周り 1 マスが地図の中で通れ、予定の基礎（歩いている作業員・この判断の予定）とも重ならないか。</summary>
        private bool Margin(Match m, CellRect rect)
        {
            for (var y = rect.Y - 1; y <= rect.Top; y++)
            {
                for (var x = rect.X - 1; x <= rect.Right; x++)
                {
                    if (!m.Grid.Passable(x, y)) { return false; }
                }
            }

            foreach (var p in _planned)
            {
                if (p.Overlaps(rect)) { return false; }
            }

            foreach (var u in m.Units)
            {
                if (u.Side != Side || u.Order.Kind != OrderKind.Build) { continue; }
                var s = m.Rules.Size(u.Order.Building);
                var planned = new CellRect(u.Order.CellX - 1, u.Order.CellY - 1, s + 2, s + 2);
                if (planned.Overlaps(rect)) { return false; }
            }

            return true;
        }

        /// <summary>建設に回す作業員：建てていない・この判断で指示していない作業員のうち、運んでいない者を優先して最も近い者。</summary>
        private Unit? NearestWorker(Match m, Vec2i p)
        {
            Unit? best = null;
            long bestD = long.MaxValue;
            foreach (var u in m.Units)
            {
                if (u.Side != Side || u.Kind != UnitKind.Worker || _reserved.Contains(u.Id)) { continue; }
                if (u.Order.Kind is OrderKind.Build or OrderKind.Resume) { continue; }
                var d = Vec2i.DistanceSquared(u.Position, p) + (u.CarryAmount > 0 ? 64L * Space.Cell * Space.Cell : 0);
                if (d < bestD || (d == bestD && u.Id < best!.Id))
                {
                    best = u;
                    bestD = d;
                }
            }

            return best;
        }

        // ---- 経済 ----

        private void Gather(Match m, Building hq)
        {
            var workers = 0;
            var wood = 0;
            foreach (var u in m.Units)
            {
                if (u.Side != Side || u.Kind != UnitKind.Worker) { continue; }
                workers++;
                if (u.Order.Kind == OrderKind.Gather && u.GatherKind == ResourceKind.Wood) { wood++; }
            }

            var woodWanted = ((workers * _s.WoodPercent) + 50) / 100;
            foreach (var u in m.Units)
            {
                if (u.Side != Side || u.Kind != UnitKind.Worker || u.Order.Kind != OrderKind.Idle || _reserved.Contains(u.Id)) { continue; }
                var kind = wood < woodWanted ? ResourceKind.Wood : ResourceKind.Ore;
                var node = NearestNode(m, hq, kind) ?? NearestNode(m, hq, kind == ResourceKind.Wood ? ResourceKind.Ore : ResourceKind.Wood);
                if (node == null) { return; }
                if (node.Kind == ResourceKind.Wood) { wood++; }
                Emit(Command.Gather(new[] { u.Id }, node.Id));
            }
        }

        /// <summary>本拠地の隣から行ける、本拠地に最も近い資源（直線で近くても行けない資源は選ばない。行けるかは格子の版ごとに覚える）。</summary>
        private ResourceNode? NearestNode(Match m, Building hq, ResourceKind kind)
        {
            if (_reachVersion != m.Grid.Version)
            {
                _reachVersion = m.Grid.Version;
                _reachable.Clear();
            }

            ResourceNode? best = null;
            long bestD = long.MaxValue;
            var c = hq.Rect.CenterUnits;
            foreach (var n in m.Nodes)
            {
                if (n.Kind != kind) { continue; }
                var d = Vec2i.DistanceSquared(c, n.Rect.CenterUnits);
                if (d > bestD || (d == bestD && m.Relative(Side, n.X, n.Y) > m.Relative(Side, best!.X, best.Y))) { continue; }
                if (!Reachable(m, hq, n)) { continue; }
                best = n;
                bestD = d;
            }

            return best;
        }

        private bool Reachable(Match m, Building hq, ResourceNode n)
        {
            if (_reachable.TryGetValue(n.Id, out var ok)) { return ok; }
            ok = Start(m, hq.Rect) is { } s && _finder.Find(m.Grid, s.X, s.Y, PathGoal.Beside(n.Rect), _cells, out _, Side == 1);
            _reachable[n.Id] = ok;
            return ok;
        }

        /// <summary>本拠地の隣の通れる最初のマス（陣営から見たマスの順）。</summary>
        private (int X, int Y)? Start(Match m, CellRect r)
        {
            (int X, int Y)? best = null;
            var bestR = int.MaxValue;
            for (var y = r.Y - 1; y <= r.Top; y++)
            {
                for (var x = r.X - 1; x <= r.Right; x++)
                {
                    if (r.Chebyshev(x, y) != 1 || !m.Grid.Passable(x, y)) { continue; }
                    var rel = m.Relative(Side, x, y);
                    if (rel < bestR)
                    {
                        best = (x, y);
                        bestR = rel;
                    }
                }
            }

            return best;
        }

        private void Workers(Match m, Building hq)
        {
            var count = 0;
            foreach (var u in m.Units)
            {
                if (u.Side == Side && u.Kind == UnitKind.Worker) { count++; }
            }

            for (var i = 0; i < hq.Queue.Count; i++) { count++; }
            if (count >= _s.WorkerTarget || hq.Queue.Count >= 2) { return; }
            var pop = m.Rules.Pop(UnitKind.Worker);
            if (_supplyFree < pop || !Spend(m.Rules.CostOf(UnitKind.Worker))) { return; }
            _supplyFree -= pop;
            Emit(Command.Train(hq.Id, UnitKind.Worker));
        }

        // ---- 兵 ----

        /// <summary>兵舎の予約が 2 未満なら次の兵種を予約する。人口の空き（建設中の補給所を含む）がない兵は予約しない。</summary>
        private void Soldiers(Match m)
        {
            var planned = 0;
            var pending = PendingSupply(m);
            foreach (var b in m.Buildings)
            {
                if (b.Side != Side || b.Kind != BuildingKind.Barracks || !b.Complete || b.Queue.Count >= 2) { continue; }
                var kind = _mix[(_mixIndex + planned) % _mix.Length];
                var pop = m.Rules.Pop(kind);
                if (_supplyFree + pending < pop || !Spend(m.Rules.CostOf(kind))) { continue; }
                _supplyFree -= pop;
                planned++;
                Emit(Command.Train(b.Id, kind), () => _mixIndex++);
            }
        }

        /// <summary>建設中の補給所が増やす人口（予約を先に入れておける分）。</summary>
        private int PendingSupply(Match m)
        {
            var n = 0;
            foreach (var b in m.Buildings)
            {
                if (b.Side == Side && !b.Complete && b.Kind == BuildingKind.Depot) { n += m.Rules.Supply(BuildingKind.Depot); }
            }

            return n;
        }

        private void Army(Match m, Building hq)
        {
            var home = hq.Rect.CenterUnits;
            var range2 = (long)_s.DefendRange * _s.DefendRange;
            var enemyBase = Base(m, 1 - Side);
            if (enemyBase == null) { return; }

            // 自陣に入った敵のうち、本拠地に最も近い者（同じ距離は ID の小さい方）。
            Unit? intruder = null;
            long nearest = long.MaxValue;
            foreach (var u in m.Units)
            {
                if (u.Side == Side) { continue; }
                var d = Vec2i.DistanceSquared(u.Position, home);
                if (d <= range2 && (d < nearest || (d == nearest && u.Id < intruder!.Id)))
                {
                    intruder = u;
                    nearest = d;
                }
            }

            if (intruder != null)
            {
                _ids.Clear();
                foreach (var u in m.Units)
                {
                    if (u.Side != Side || u.Kind == UnitKind.Worker || u.Phase is JobPhase.Attacking or JobPhase.Chasing) { continue; }
                    if (Vec2i.DistanceSquared(u.Position, home) > range2 * 4) { continue; }
                    if (u.Order.Kind == OrderKind.AttackMove && Vec2i.DistanceSquared(u.Order.Point, intruder.Position) <= 9L * Space.Cell * Space.Cell) { continue; }
                    _ids.Add(u.Id);
                }

                if (_ids.Count > 0) { Emit(Command.AttackMove(_ids, intruder.Position)); }
                return;
            }

            // 自陣で待つ兵がそろったら攻める。外で止まった兵は攻め続ける。
            var target = enemyBase.Rect.CenterUnits;
            _ids.Clear();
            var waiting = 0;
            var army = 0;
            foreach (var u in m.Units)
            {
                if (u.Side != Side || u.Kind == UnitKind.Worker) { continue; }
                army++;
                if (u.Order.Kind != OrderKind.Idle || u.Phase != JobPhase.Idle) { continue; }
                if (Vec2i.DistanceSquared(u.Position, home) <= range2) { waiting++; }
                else { _ids.Add(u.Id); }
            }

            if (_ids.Count > 0) { Emit(Command.AttackMove(_ids, target)); }

            // 攻撃の数がそろわなくても、兵を補充できないか、長く攻めていなければ、自陣の兵で攻める（膠着から抜ける）。
            var canReplenish = CanProduceSoldier(m);
            var stalled = m.Tick - _lastWaveTick >= _s.StallTicks;
            if (m.Tick >= _s.FirstAttackTicks && waiting > 0 && (waiting >= _wave || !canReplenish || stalled))
            {
                _ids.Clear();
                foreach (var u in m.Units)
                {
                    if (u.Side == Side && u.Kind != UnitKind.Worker && u.Order.Kind == OrderKind.Idle && u.Phase == JobPhase.Idle && Vec2i.DistanceSquared(u.Position, home) <= range2) { _ids.Add(u.Id); }
                }

                var grow = _s.WaveGrowth + _rng.Next(2);
                var tick = m.Tick;
                Emit(Command.AttackMove(_ids, target), () =>
                {
                    Waves++;
                    _lastWaveTick = tick;
                    _wave = Math.Min(_s.MaxWave, _wave + grow);
                });
            }

            // 兵が無く、兵を作れず、資源も集められなければ、作業員で本拠地を攻める（終わらない試合を作らない）。
            if (army > 0 || canReplenish || !NoIncome(m, hq)) { return; }
            _ids.Clear();
            foreach (var u in m.Units)
            {
                if (u.Side == Side && u.Kind == UnitKind.Worker && u.Order.Kind != OrderKind.Attack && !_reserved.Contains(u.Id)) { _ids.Add(u.Id); }
            }

            if (_ids.Count > 0) { Emit(Command.Attack(_ids, enemyBase.Id), () => Desperate++); }
        }

        /// <summary>兵を作れるか：完成した兵舎があり、どれかの兵を払え、人口に空きがある。</summary>
        private bool CanProduceSoldier(Match m)
        {
            var barracks = false;
            foreach (var b in m.Buildings)
            {
                if (b.Side == Side && b.Kind == BuildingKind.Barracks && b.Complete) { barracks = true; }
            }

            if (!barracks) { return false; }
            var t = m.TreasuryOf(Side);
            var room = m.SupplyCap(Side) - m.SupplyUsed(Side);
            foreach (var k in _mix)
            {
                if (t.CanAfford(m.Rules.CostOf(k)) && m.Rules.Pop(k) <= room) { return true; }
            }

            return false;
        }

        /// <summary>資源を集められないか：採掘の指示を持つ作業員がいず、本拠地から行ける資源も無い。</summary>
        private bool NoIncome(Match m, Building hq)
        {
            foreach (var u in m.Units)
            {
                if (u.Side == Side && u.Kind == UnitKind.Worker && u.Order.Kind == OrderKind.Gather) { return false; }
            }

            return NearestNode(m, hq, ResourceKind.Ore) == null && NearestNode(m, hq, ResourceKind.Wood) == null;
        }
    }
}
