using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Game.Core;
using IntGeometry;

namespace Game.App
{
    /// <summary>操縦役の方針。</summary>
    public enum WayfarerPolicy
    {
        /// <summary>素直：斧 → 丸太・枝・木の実を集める → 夕方に野営地へ焚火 → 夜は火のそばでくべて焼いて食べる。</summary>
        Straight,

        /// <summary>焚火を作らない（他は素直と同じ）。夜の闇で倒れるはず。</summary>
        NoFire,

        /// <summary>何もしない。</summary>
        Idle,
    }

    /// <summary>
    /// 操縦役。人と同じ意図（移動キーの押下と解放・E・数字キー・枠のクリック）だけを Flow に送る。
    /// 毎 Tick <see cref="Drive"/> を呼んでから Flow の Tick を 1 つ進める。
    /// 命令は「Flow が受理した」と「期待した事後条件（採れた・作れた・食べた・くべた）が起きた」を分けて確かめ、外れたら理由を <see cref="Failures"/> に残す（061・067）。
    /// 移動はマスの中心を結ぶ経路（4 近傍の幅優先探索）を、ずれの小さい軸から合わせて 1 軸ずつ進む（056）。
    /// </summary>
    public sealed class Wayfarer
    {
        /// <summary>夜の前に野営地へ戻り始める余裕（Tick）。</summary>
        public const int PrepTicks = 700;

        /// <summary>操縦役のキーの番号（人のキーと区別する）。</summary>
        public const int PilotKey = 9;

        private static readonly InputButton[] _moveButtons = { InputButton.Up, InputButton.Right, InputButton.Down, InputButton.Left };
        private static readonly Facing[] _neighborFacing = { Facing.Right, Facing.Left, Facing.Up, Facing.Down };
        private static readonly ItemKind[] _fuelsLargeFirst = { ItemKind.Log, ItemKind.Twig, ItemKind.Grass };
        private static readonly int[] _dx = { 1, -1, 0, 0 };
        private static readonly int[] _dy = { 0, 0, 1, -1 };

        private readonly List<string> _failures = new();
        private readonly bool[] _pressed = new bool[4];
        private readonly Dictionary<int, long> _avoidUntil = new();
        private int[] _parent = Array.Empty<int>();
        private int _serial = -1;
        private int _camp = -1;
        private int _campFire = -1;
        private Facing _campFacing;
        private (string Label, Func<SurvivalRun, bool> Done, long Deadline)? _expect;
        private int _acceptedBefore = -1;
        private int _sentBefore;
        private Vec2i _lastCenter;
        private int _stuckTicks;

        public Wayfarer(WayfarerPolicy policy)
        {
            Policy = policy;
            Failures = _failures.AsReadOnly();
        }

        public WayfarerPolicy Policy { get; }

        /// <summary>受理されなかった命令・事後条件が起きなかった命令・動けなくなった、の記録。</summary>
        public ReadOnlyCollection<string> Failures { get; }

        /// <summary>送った命令の数と、事後条件まで確かめられた数。</summary>
        public int Commands { get; private set; }
        public int Confirmed { get; private set; }

        /// <summary>今の試合の野営地（立つマス）と焚火のマス（決めていなければ -1）。</summary>
        public int Camp => _camp;
        public int CampFire => _campFire;

        /// <summary>1 Tick ぶんの判断。試合中でなければキーを離すだけ。</summary>
        public void Drive(SurvivalFlow flow)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            var run = flow.Run;
            if (flow.Screen != FlowScreen.Playing || run == null || run.Finished)
            {
                SetMove(flow, 0, 0);
                return;
            }

            if (flow.Serial != _serial) { BeginRun(flow, run); }
            if (!Verify(flow, run)) { return; }
            if (Policy == WayfarerPolicy.Idle || run.GatherCell >= 0)
            {
                SetMove(flow, 0, 0);
                return;
            }

            Decide(flow, run);
        }

        // ---- 試合の始め ----

        private void BeginRun(SurvivalFlow flow, SurvivalRun run)
        {
            _serial = flow.Serial;
            _expect = null;
            _acceptedBefore = -1;
            _avoidUntil.Clear();
            _stuckTicks = 0;
            _lastCenter = run.PlayerCenter;
            Array.Clear(_pressed, 0, _pressed.Length);
            _parent = new int[run.Rules.Map.CellCount];
            ChooseCamp(run);
        }

        /// <summary>開始位置から一番近い、隣に火を置ける空き地を野営地にする。</summary>
        private void ChooseCamp(SurvivalRun run)
        {
            var map = run.Rules.Map;
            _camp = -1;
            _campFire = -1;
            Bfs(run, run.OwnCell);
            foreach (var cell in _order)
            {
                if (!Open(run, cell)) { continue; }
                for (var d = 0; d < 4; d++)
                {
                    var x = map.X(cell) + _dx[d];
                    var y = map.Y(cell) + _dy[d];
                    if (!map.InMap(x, y)) { continue; }
                    var f = map.Cell(x, y);
                    if (!Open(run, f)) { continue; }
                    _camp = cell;
                    _campFire = f;
                    _campFacing = _neighborFacing[d];
                    return;
                }
            }
        }

        private static bool Open(SurvivalRun run, int cell) =>
            !run.Rules.Map.Water(cell) && run.NodeAt(cell) == NodeKind.None && run.FireAt(cell) == FireKind.None;

        // ---- 確かめ ----

        /// <summary>前の命令が受理されたか・事後条件が起きたかを確かめる。待っている間は false（何もしない）。</summary>
        private bool Verify(SurvivalFlow flow, SurvivalRun run)
        {
            if (_acceptedBefore >= 0)
            {
                if (flow.CommandsSent != _sentBefore + 1)
                {
                    _failures.Add($"Tick {run.Tick}：命令が Flow に届かなかった（{_expect?.Label}）");
                    _expect = null;
                }
                else if (flow.CommandsAccepted != _acceptedBefore + 1)
                {
                    _failures.Add($"Tick {run.Tick}：{_expect?.Label} が拒否された（{flow.LastRefusal}）");
                    _expect = null;
                }

                _acceptedBefore = -1;
            }

            if (_expect is { } e)
            {
                if (e.Done(run))
                {
                    Confirmed++;
                    _expect = null;
                }
                else if (run.Tick > e.Deadline)
                {
                    _failures.Add($"Tick {run.Tick}：{e.Label} の結果が起きなかった");
                    _expect = null;
                }
                else
                {
                    SetMove(flow, 0, 0);
                    return false;
                }
            }

            return true;
        }

        private void Send(SurvivalFlow flow, Intent intent, string label, Func<SurvivalRun, bool> done, long deadline)
        {
            SetMove(flow, 0, 0);
            Commands++;
            _sentBefore = flow.CommandsSent;
            _acceptedBefore = flow.CommandsAccepted;
            _expect = (label, done, deadline);
            flow.Enqueue(intent);
        }

        // ---- 判断 ----

        private void Decide(SurvivalFlow flow, SurvivalRun run)
        {
            var rules = run.Rules;
            var inv = run.Inventory;
            var untilNight = rules.NightStart - run.TimeOfDay;
            var night = run.Phase == DayPhase.Night || untilNight <= PrepTicks;
            var wantFire = Policy == WayfarerPolicy.Straight && _campFire >= 0;
            var firePlaced = _campFire >= 0 && run.FireAt(_campFire) != FireKind.None;

            if (TryEat(flow, run)) { return; }

            if (night && wantFire)
            {
                if (!firePlaced)
                {
                    if (inv.Total(ItemKind.Log) >= 2 && inv.Total(ItemKind.Twig) >= 3)
                    {
                        if (StandAndFace(flow, run, _camp, _campFacing, _campFire)) { Craft(flow, run, 4); }
                        return;
                    }
                }
                else
                {
                    if (run.OwnCell != _camp)
                    {
                        WalkTo(flow, run, _camp);
                        return;
                    }

                    if (TryFeed(flow, run, true) || TryCook(flow, run)) { return; }
                    SetMove(flow, 0, 0);
                    return;
                }
            }

            // 昼：斧 → 足りない物を近い順に集める
            if (inv.Total(ItemKind.Axe) == 0 && inv.Total(ItemKind.Twig) >= 2 && inv.Total(ItemKind.Stone) >= 1)
            {
                Craft(flow, run, 0);
                return;
            }

            var wanted = Wanted(run);
            if (wanted.Count > 0 && GoGather(flow, run, wanted)) { return; }

            // 集め終えたら野営地で焼いておく
            if (firePlaced && wantFire)
            {
                if (run.OwnCell != _camp)
                {
                    WalkTo(flow, run, _camp);
                    return;
                }

                if (TryFeed(flow, run, false) || TryCook(flow, run)) { return; }
            }

            SetMove(flow, 0, 0);
        }

        /// <summary>集めたい採集物の種類（持っている数が目標より少ない物）。</summary>
        private static List<NodeKind> Wanted(SurvivalRun run)
        {
            var inv = run.Inventory;
            var list = new List<NodeKind>();
            var axe = inv.Total(ItemKind.Axe) > 0;
            if (!axe && inv.Total(ItemKind.Stone) < 1) { list.Add(NodeKind.Pebble); }
            if (inv.Total(ItemKind.Berry) < 9) { list.Add(NodeKind.BerryBush); }
            if (inv.Total(ItemKind.Twig) < (axe ? 8 : 2)) { list.Add(NodeKind.TwigBush); }
            if (axe && inv.Total(ItemKind.Log) < 6) { list.Add(NodeKind.Tree); }
            return list;
        }

        private bool TryEat(SurvivalFlow flow, SurvivalRun run)
        {
            var inv = run.Inventory;
            ItemKind? choice = null;
            if (run.Hunger < 2500)
            {
                if (inv.Total(ItemKind.Skewer) > 0) { choice = ItemKind.Skewer; }
                else if (inv.Total(ItemKind.RoastBerry) > 0) { choice = ItemKind.RoastBerry; }
            }

            if (choice == null && run.Hunger < 1200 && inv.Total(ItemKind.Berry) > 0) { choice = ItemKind.Berry; }
            if (choice is not { } item) { return false; }
            var meals = run.Ledger.Meals;
            Send(flow, Intent.Slot(SlotOf(inv, item), item, false), $"{Texts.Item(item)} を食べる", r => r.Ledger.Meals > meals, run.Tick + 2);
            return true;
        }

        /// <summary>夜（と夜の前の支度）に、朝まで（と余裕）もつまで野営地の火にくべる。上限に収まる一番大きい燃料から、収まる物がなければ一番小さい物。</summary>
        private bool TryFeed(SurvivalFlow flow, SurvivalRun run, bool night)
        {
            if (!night) { return false; }
            var rules = run.Rules;
            var fuel = run.FuelAt(_campFire);
            var max = rules.FireMaxFuel(run.FireAt(_campFire));
            var need = (rules.DayTicks - run.TimeOfDay) + 200;
            if (fuel >= need || fuel >= max) { return false; }
            var inv = run.Inventory;
            var pick = ItemKind.None;
            foreach (var item in _fuelsLargeFirst)
            {
                if (inv.Total(item) > 0 && fuel + rules.FuelValue(item) <= max)
                {
                    pick = item;
                    break;
                }
            }

            if (pick == ItemKind.None)
            {
                for (var i = _fuelsLargeFirst.Length - 1; i >= 0; i--)
                {
                    if (inv.Total(_fuelsLargeFirst[i]) > 0)
                    {
                        pick = _fuelsLargeFirst[i];
                        break;
                    }
                }
            }

            if (pick == ItemKind.None) { return false; }
            var feeds = run.Ledger.Feeds;
            Send(flow, Intent.Slot(SlotOf(inv, pick), pick, false), $"{Texts.Item(pick)} をくべる", r => r.Ledger.Feeds > feeds, run.Tick + 2);
            return true;
        }

        /// <summary>燃えている火のそばで木の実を焼く（串焼き → 焼き実）。</summary>
        private bool TryCook(SurvivalFlow flow, SurvivalRun run)
        {
            if (run.FuelAt(_campFire) <= 0) { return false; }
            var inv = run.Inventory;
            if (inv.Total(ItemKind.Berry) >= 3 && inv.Total(ItemKind.Twig) >= 4)
            {
                Craft(flow, run, 8);
                return true;
            }

            if (inv.Total(ItemKind.Berry) >= 2)
            {
                Craft(flow, run, 7);
                return true;
            }

            return false;
        }

        private void Craft(SurvivalFlow flow, SurvivalRun run, int recipe)
        {
            var before = run.Ledger.Crafted(recipe);
            Send(flow, Intent.Craft(recipe), $"レシピ {recipe + 1}（{run.Rules.Recipes[recipe].Name}）", r => r.Ledger.Crafted(recipe) > before, run.Tick + 2);
        }

        private static int SlotOf(Inventory inv, ItemKind item)
        {
            for (var i = 0; i < inv.SlotCount; i++)
            {
                if (inv.ItemAt(i) == item) { return i; }
            }

            return -1;
        }

        // ---- 採集 ----

        /// <summary>一番近い（歩数）採れる物の隣へ行き、向いて E を押す。見つからなければ false。</summary>
        private bool GoGather(SurvivalFlow flow, SurvivalRun run, List<NodeKind> wanted)
        {
            var map = run.Rules.Map;
            Bfs(run, run.OwnCell);
            foreach (var cell in _order)
            {
                for (var d = 0; d < 4; d++)
                {
                    var x = map.X(cell) + _dx[d];
                    var y = map.Y(cell) + _dy[d];
                    if (!map.InMap(x, y)) { continue; }
                    var n = map.Cell(x, y);
                    if (!run.NodeReady(n) || !wanted.Contains(run.NodeAt(n))) { continue; }
                    if (_avoidUntil.TryGetValue(n, out var until) && run.Tick < until) { continue; }
                    if (StandAndFace(flow, run, cell, _neighborFacing[d], n))
                    {
                        var gathers = run.Ledger.Gathers;
                        Send(flow, Intent.Press(InputButton.Gather, PilotKey), $"{Texts.Node(run.NodeAt(n))} を採る",
                            r => r.Ledger.Gathers > gathers, run.Tick + run.Rules.GatherTicks(run.NodeAt(n)) + 3);
                        flow.Enqueue(Intent.Release(InputButton.Gather, PilotKey));
                    }

                    return true;
                }
            }

            return false;
        }

        // ---- 歩く ----

        private readonly List<int> _order = new();

        /// <summary>今のマスから通れるマスを歩数の順に並べる（4 近傍、右・左・上・下の順）。</summary>
        private void Bfs(SurvivalRun run, int start)
        {
            var map = run.Rules.Map;
            if (_parent.Length != map.CellCount) { _parent = new int[map.CellCount]; }
            for (var i = 0; i < _parent.Length; i++) { _parent[i] = -2; }
            _order.Clear();
            if (start < 0) { return; }
            _parent[start] = -1;
            _order.Add(start);
            for (var head = 0; head < _order.Count; head++)
            {
                var c = _order[head];
                for (var d = 0; d < 4; d++)
                {
                    var x = map.X(c) + _dx[d];
                    var y = map.Y(c) + _dy[d];
                    if (!map.InMap(x, y)) { continue; }
                    var n = map.Cell(x, y);
                    if (_parent[n] != -2 || run.IsSolid(x, y)) { continue; }
                    _parent[n] = c;
                    _order.Add(n);
                }
            }
        }

        /// <summary>マスへ歩いて、着いたら向きを合わせる。前のマスが目当て（<paramref name="front"/>、省略なら向きだけ）になったら true。</summary>
        private bool StandAndFace(SurvivalFlow flow, SurvivalRun run, int cell, Facing facing, int front = -1)
        {
            if (run.OwnCell == cell && run.Facing == facing && (front < 0 || run.FrontCell == front))
            {
                return true;
            }

            if (run.OwnCell == cell && Aligned(run, cell))
            {
                // 向きを変えるために 1 Tick だけその方向へ押す（通れない物の前なら動かない）
                var (dx, dy) = facing switch
                {
                    Facing.Right => (1, 0),
                    Facing.Left => (-1, 0),
                    Facing.Up => (0, 1),
                    _ => (0, -1),
                };
                SetMove(flow, dx, dy);
                return false;
            }

            WalkTo(flow, run, cell);
            return false;
        }

        private static bool Aligned(SurvivalRun run, int cell)
        {
            var c = SurvivalRun.CellCenter(run.Rules.Map, cell);
            var p = run.PlayerCenter;
            var t = Threshold(run);
            return Math.Abs(c.X - p.X) <= t && Math.Abs(c.Y - p.Y) <= t;
        }

        private static int Threshold(SurvivalRun run) => Math.Max(1, run.Rules.PlayerSpeed / 2);

        /// <summary>経路の次のマスの中心へ、ずれの小さい軸から合わせて 1 軸ずつ進む。着かない・動けないときは記録して避ける。</summary>
        private void WalkTo(SurvivalFlow flow, SurvivalRun run, int goal)
        {
            var own = run.OwnCell;
            Bfs(run, own);
            if (goal < 0 || _parent[goal] == -2)
            {
                _failures.Add($"Tick {run.Tick}：マス {goal} へ行く道がない");
                _avoidUntil[goal] = run.Tick + 600;
                SetMove(flow, 0, 0);
                return;
            }

            // 経路を戻って、今のマスの次のマスを探す
            var next = goal;
            while (_parent[next] >= 0 && _parent[next] != own) { next = _parent[next]; }
            var target = SurvivalRun.CellCenter(run.Rules.Map, goal == own ? own : next);
            var p = run.PlayerCenter;
            var ox = target.X - p.X;
            var oy = target.Y - p.Y;
            var t = Threshold(run);
            var dx = 0;
            var dy = 0;
            var needX = Math.Abs(ox) > t;
            var needY = Math.Abs(oy) > t;
            if (needX && needY)
            {
                if (Math.Abs(ox) <= Math.Abs(oy)) { dx = Math.Sign(ox); }
                else { dy = Math.Sign(oy); }
            }
            else if (needX)
            {
                dx = Math.Sign(ox);
            }
            else if (needY)
            {
                dy = Math.Sign(oy);
            }

            if (p == _lastCenter && (dx != 0 || dy != 0))
            {
                if (++_stuckTicks > 45)
                {
                    _failures.Add($"Tick {run.Tick}：マス {own} で動けなくなった");
                    _avoidUntil[goal] = run.Tick + 600;
                    _stuckTicks = 0;
                }
            }
            else
            {
                _stuckTicks = 0;
            }

            _lastCenter = p;
            SetMove(flow, dx, dy);
        }

        /// <summary>押している移動キーを、向き (dx, dy) に合うように押す・離す（変わったキーだけ送る）。</summary>
        private void SetMove(SurvivalFlow flow, int dx, int dy)
        {
            for (var i = 0; i < 4; i++)
            {
                var want = _moveButtons[i] switch
                {
                    InputButton.Up => dy > 0,
                    InputButton.Down => dy < 0,
                    InputButton.Right => dx > 0,
                    _ => dx < 0,
                };
                if (want == _pressed[i]) { continue; }
                _pressed[i] = want;
                flow.Enqueue(want ? Intent.Press(_moveButtons[i], PilotKey) : Intent.Release(_moveButtons[i], PilotKey));
            }
        }
    }
}
