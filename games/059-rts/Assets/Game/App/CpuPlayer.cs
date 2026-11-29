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

        public CpuSettings Copy() => (CpuSettings)MemberwiseClone();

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
    /// CPU：決まった順で経済（作業員の割り振り・作業員の生産・補給所・兵舎）を整え、兵を作り、兵がそろうごとに相手の本拠地へ攻撃移動で攻める。
    /// 自陣に敵が入ったら迎え撃つ。人間と同じ <see cref="Command"/> だけを出し、Core の状態を直接変えない（霧はないので全体を見る）。
    /// 置き場所の候補の同点は「陣営から見たマスの順」で決め、点対称の面で座席に偏らない（058）。
    /// </summary>
    public sealed class CpuPlayer
    {
        private static readonly UnitKind[] _mix = { UnitKind.Infantry, UnitKind.Archer, UnitKind.Infantry, UnitKind.Archer, UnitKind.Siege };

        private readonly CpuSettings _s;
        private readonly RandomSeries _rng;
        private readonly List<Command> _out = new();
        private readonly List<int> _ids = new();
        private int _nextThink;
        private int _mixIndex;
        private int _wave;
        private int _ore;
        private int _wood;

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

        /// <summary>攻撃を始めた回数（統計とテスト用）。</summary>
        public int Waves { get; private set; }

        /// <summary>今の攻撃の兵の数。</summary>
        public int WaveSize => _wave;

        /// <summary>判断の時なら指示の列を作る（呼んだ側が順に <see cref="Match.Issue"/> する）。</summary>
        public IReadOnlyList<Command> Think(Match m)
        {
            if (m == null) { throw new ArgumentNullException(nameof(m)); }
            _out.Clear();
            if (m.IsOver || m.Tick < _nextThink) { return _out; }
            _nextThink = m.Tick + _s.ThinkTicks;
            var hq = Base(m, Side);
            if (hq == null) { return _out; }
            var t = m.TreasuryOf(Side);
            _ore = t.Ore;
            _wood = t.Wood;
            Gather(m, hq);
            Workers(m, hq);
            Structures(m, hq);
            Soldiers(m);
            Army(m, hq);
            return _out;
        }

        private static Building? Base(Match m, int side)
        {
            foreach (var b in m.Buildings)
            {
                if (b.Side == side && b.Kind == BuildingKind.Base) { return b; }
            }

            return null;
        }

        private bool Spend(Cost c)
        {
            if (c.Ore > _ore || c.Wood > _wood) { return false; }
            _ore -= c.Ore;
            _wood -= c.Wood;
            return true;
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
                if (u.Side != Side || u.Kind != UnitKind.Worker || u.Order.Kind != OrderKind.Idle) { continue; }
                var kind = wood < woodWanted ? ResourceKind.Wood : ResourceKind.Ore;
                var node = NearestNode(m, hq, kind) ?? NearestNode(m, hq, kind == ResourceKind.Wood ? ResourceKind.Ore : ResourceKind.Wood);
                if (node == null) { return; }
                if (node.Kind == ResourceKind.Wood) { wood++; }
                _out.Add(Command.Gather(new[] { u.Id }, node.Id));
            }
        }

        private ResourceNode? NearestNode(Match m, Building hq, ResourceKind kind)
        {
            ResourceNode? best = null;
            long bestD = long.MaxValue;
            var c = hq.Rect.CenterUnits;
            foreach (var n in m.Nodes)
            {
                if (n.Kind != kind) { continue; }
                var d = Vec2i.DistanceSquared(c, n.Rect.CenterUnits);
                if (d < bestD || (d == bestD && m.Relative(Side, n.X, n.Y) < m.Relative(Side, best!.X, best.Y)))
                {
                    best = n;
                    bestD = d;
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
            if (Spend(m.Rules.CostOf(UnitKind.Worker))) { _out.Add(Command.Train(hq.Id, UnitKind.Worker)); }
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
                if (!b.Complete && b.Builders == 0 && !Assigned(m, b)) { Resume(m, b); }
            }

            // 歩いている作業員の建設の予定も数える（基礎を置く前は建物の一覧にない）。
            foreach (var u in m.Units)
            {
                if (u.Side != Side || u.Order.Kind != OrderKind.Build) { continue; }
                if (u.Order.Building == BuildingKind.Barracks) { barracks++; }
                if (u.Order.Building == BuildingKind.Depot) { depotPending = true; }
            }

            var queuedPop = 0;
            foreach (var b in m.Buildings)
            {
                if (b.Side != Side) { continue; }
                for (var i = 0; i < b.Queue.Count; i++) { queuedPop += m.Rules.Pop(b.Queue[i]); }
            }

            var cap = m.SupplyCap(Side);
            var free = cap - m.SupplyUsed(Side) - queuedPop;
            if (!depotPending && cap < m.Rules.MaxSupply && free <= _s.SupplyMargin) { Place(m, hq, BuildingKind.Depot); }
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

        private void Resume(Match m, Building b)
        {
            var w = NearestWorker(m, b.Rect.CenterUnits);
            if (w != null) { _out.Add(Command.Resume(new[] { w.Id }, b.Id)); }
        }

        private void Place(Match m, Building hq, BuildingKind kind)
        {
            var cost = m.Rules.CostOf(kind);
            if (cost.Ore > _ore || cost.Wood > _wood) { return; }
            if (Site(m, hq, kind) is not { } site) { return; }
            var w = NearestWorker(m, new CellRect(site.X, site.Y, m.Rules.Size(kind), m.Rules.Size(kind)).CenterUnits);
            if (w == null) { return; }
            Spend(cost);
            _out.Add(Command.Build(w.Id, kind, site.X, site.Y));
        }

        /// <summary>
        /// 本拠地から面の中央の方へ 4 マス寄せた点に近い順で、周り 1 マスも空いている置き場所（資源と通り道をふさがない）。
        /// 同じ距離は陣営から見たマスの順。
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

        /// <summary>矩形の周り 1 マスが地図の中で通れ、予定の基礎とも重ならないか。</summary>
        private bool Margin(Match m, CellRect rect)
        {
            for (var y = rect.Y - 1; y <= rect.Top; y++)
            {
                for (var x = rect.X - 1; x <= rect.Right; x++)
                {
                    if (!m.Grid.Passable(x, y)) { return false; }
                }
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

        /// <summary>建設に回す作業員：建てていない作業員のうち、運んでいない者を優先して最も近い者。</summary>
        private Unit? NearestWorker(Match m, Vec2i p)
        {
            Unit? best = null;
            long bestD = long.MaxValue;
            foreach (var u in m.Units)
            {
                if (u.Side != Side || u.Kind != UnitKind.Worker) { continue; }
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

        // ---- 兵 ----

        private void Soldiers(Match m)
        {
            foreach (var b in m.Buildings)
            {
                if (b.Side != Side || b.Kind != BuildingKind.Barracks || !b.Complete || b.Queue.Count >= 2) { continue; }
                var kind = _mix[_mixIndex % _mix.Length];
                if (!Spend(m.Rules.CostOf(kind))) { continue; }
                _mixIndex++;
                _out.Add(Command.Train(b.Id, kind));
            }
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

                if (_ids.Count > 0) { _out.Add(Command.AttackMove(_ids, intruder.Position)); }
                return;
            }

            // 自陣で待つ兵がそろったら攻める。外で止まった兵は攻め続ける。
            var target = enemyBase.Rect.CenterUnits;
            _ids.Clear();
            var waiting = 0;
            var any = false;
            foreach (var u in m.Units)
            {
                if (u.Side != Side || u.Kind == UnitKind.Worker) { continue; }
                any = true;
                if (u.Order.Kind != OrderKind.Idle || u.Phase != JobPhase.Idle) { continue; }
                if (Vec2i.DistanceSquared(u.Position, home) <= range2) { waiting++; }
                else { _ids.Add(u.Id); }
            }

            if (_ids.Count > 0) { _out.Add(Command.AttackMove(_ids, target)); }
            if (m.Tick >= _s.FirstAttackTicks && waiting >= _wave)
            {
                _ids.Clear();
                foreach (var u in m.Units)
                {
                    if (u.Side == Side && u.Kind != UnitKind.Worker && u.Order.Kind == OrderKind.Idle && Vec2i.DistanceSquared(u.Position, home) <= range2) { _ids.Add(u.Id); }
                }

                _out.Add(Command.AttackMove(_ids, target));
                Waves++;
                _wave = Math.Min(_s.MaxWave, _wave + _s.WaveGrowth + _rng.Next(2));
            }

            // 兵が無く、兵を作れず、集める作業員もいなければ、作業員で本拠地を攻める（終わらない試合を作らない）。
            if (any || CanAffordSoldier(m) || m.Nodes.Count > 0) { return; }
            _ids.Clear();
            foreach (var u in m.Units)
            {
                if (u.Side == Side && u.Kind == UnitKind.Worker && u.Order.Kind != OrderKind.Attack) { _ids.Add(u.Id); }
            }

            if (_ids.Count > 0) { _out.Add(Command.Attack(_ids, enemyBase.Id)); }
        }

        private bool CanAffordSoldier(Match m)
        {
            foreach (var k in _mix)
            {
                var c = m.Rules.CostOf(k);
                if (c.Ore <= _ore && c.Wood <= _wood) { return true; }
            }

            return false;
        }
    }
}
