using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    /// <summary>
    /// 操縦役（撮影・テスト用）。画面を見て、人間と同じ意図（キーの押下・解放）を Flow に送る。
    /// 朝に 1 日の段取り（収穫 → 水やり → 種を買う → 耕して植える → 出荷 → 寝る）を決め、1 つずつ人物を歩かせて行う。
    /// 1 Tick に 1 回 <see cref="Drive"/> を呼び、その後で Flow の Tick を進める。
    /// </summary>
    public sealed class Autopilot
    {
        private enum JobKind
        {
            Walk,
            Tool,
            Seed,
            Use,
            Shop,
        }

        private readonly struct Job
        {
            public Job(JobKind kind, int x = 0, int y = 0, Dir dir = Dir.Down, int arg = 0, int count = 0)
            {
                Kind = kind;
                X = x;
                Y = y;
                Dir = dir;
                Arg = arg;
                Count = count;
            }

            public JobKind Kind { get; }
            public int X { get; }
            public int Y { get; }
            public Dir Dir { get; }
            public int Arg { get; }
            public int Count { get; }
        }

        private readonly Queue<Job> _jobs = new();
        private Action<Intent> _send = _ => { };
        private InputButton? _held;
        private int _plannedSerial = -1;
        private int _plannedDay;
        private bool _bought;

        /// <summary>結果の画面で「もう一度」を選ぶ（既定は止まる）。</summary>
        public bool Replay { get; set; }

        /// <summary>何もせずに寝るだけ（「何もしないと目標に届かない」の確認用）。</summary>
        public bool OnlySleep { get; set; }

        /// <summary>送った意図の数（テストの確認用）。</summary>
        public int Sent { get; private set; }

        /// <summary>画面を見て意図を送る。<paramref name="send"/> を省くと Flow に直接積む（PlayMode は仮想キーボードのキーに変える）。</summary>
        public void Drive(FarmFlow flow, Action<Intent>? send = null)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            _send = send ?? flow.Enqueue;
            switch (flow.Screen)
            {
                case FlowScreen.Title:
                    Forget();
                    if (flow.MenuCursor != FarmFlow.TitleStart) { Tap(flow, InputButton.Up); }
                    else { Tap(flow, InputButton.Confirm); }
                    return;
                case FlowScreen.HowTo:
                case FlowScreen.Paused:
                    Tap(flow, InputButton.Cancel);
                    return;
                case FlowScreen.Night:
                    Tap(flow, InputButton.Confirm);
                    return;
                case FlowScreen.Result:
                    if (Replay) { Tap(flow, flow.MenuCursor == FarmFlow.ResultAgain ? InputButton.Confirm : InputButton.Up); }
                    return;
                case FlowScreen.Shop:
                    DriveShop(flow);
                    return;
                default:
                    DriveFarm(flow, flow.State!);
                    return;
            }
        }

        private void Forget()
        {
            _jobs.Clear();
            _held = null;
            _plannedSerial = -1;
        }

        private void DriveShop(FarmFlow flow)
        {
            if (_jobs.Count == 0 || _jobs.Peek().Kind != JobKind.Shop || _bought)
            {
                if (_jobs.Count > 0 && _jobs.Peek().Kind == JobKind.Shop) { _jobs.Dequeue(); }
                _bought = false;
                Tap(flow, InputButton.Cancel);
                return;
            }

            var job = _jobs.Peek();
            if (flow.ShopCursor != job.Arg) { Tap(flow, InputButton.Down); }
            else if (flow.ShopCount < job.Count) { Tap(flow, InputButton.NextSeed); }
            else if (flow.ShopCount > job.Count) { Tap(flow, InputButton.PrevSeed); }
            else
            {
                Tap(flow, InputButton.Use);
                _bought = true;
            }
        }

        private void DriveFarm(FarmFlow flow, FarmState s)
        {
            if (_plannedSerial != flow.Serial || _plannedDay != s.Day)
            {
                Release(flow);
                _jobs.Clear();
                Plan(s);
                _plannedSerial = flow.Serial;
                _plannedDay = s.Day;
            }

            if (_jobs.Count == 0) { return; }
            var job = _jobs.Peek();
            switch (job.Kind)
            {
                case JobKind.Walk:
                    if (Walk(flow, s, job)) { _jobs.Dequeue(); }
                    return;
                case JobKind.Tool:
                    Release(flow);
                    if (s.Tool != (Tool)job.Arg) { Tap(flow, job.Arg == 0 ? InputButton.ToolHoe : job.Arg == 1 ? InputButton.ToolCan : InputButton.ToolSeeds); }
                    _jobs.Dequeue();
                    return;
                case JobKind.Seed:
                    Release(flow);
                    if (s.SeedChoice != job.Arg) { Tap(flow, InputButton.NextSeed); }
                    else { _jobs.Dequeue(); }
                    return;
                case JobKind.Use:
                    if (s.Farmer.StepLeft > 0 || _held != null)
                    {
                        Release(flow);
                        return;
                    }

                    Tap(flow, InputButton.Use);
                    _jobs.Dequeue();
                    return;
                default:
                    // 店の台の前で使うと店が開く（店の画面で買って閉じる）
                    if (s.Farmer.StepLeft > 0 || _held != null)
                    {
                        Release(flow);
                        return;
                    }

                    Tap(flow, InputButton.Use);
                    return;
            }
        }

        /// <summary>(x, y) まで歩いて dir を向く。着いて向いたら true。</summary>
        private bool Walk(FarmFlow flow, FarmState s, Job job)
        {
            var f = s.Farmer;
            if (f.StepLeft > 1) { return false; }
            if (f.StepLeft == 1)
            {
                // この Tick で 1 歩が終わる。着いたら離し、続けるなら次の向きを押したまま（止まらずに曲がる）
                if (f.X == job.X && f.Y == job.Y) { Release(flow); }
                else { Hold(flow, ToButton(NextDir(f.X, f.Y, job.X, job.Y))); }
                return false;
            }

            if (f.X == job.X && f.Y == job.Y)
            {
                if (_held != null)
                {
                    Release(flow);
                    return false;
                }

                if (f.Facing == job.Dir) { return true; }
                Hold(flow, ToButton(job.Dir)); // 短く押して向くだけ（次の Drive で離す）
                return false;
            }

            Hold(flow, ToButton(NextDir(f.X, f.Y, job.X, job.Y)));
            return false;
        }

        private void Tap(FarmFlow flow, InputButton button)
        {
            _send(Intent.Press(button));
            _send(Intent.Release(button));
            Sent += 2;
        }

        private void Hold(FarmFlow flow, InputButton button)
        {
            if (_held == button) { return; }
            Release(flow);
            _send(Intent.Press(button));
            _held = button;
            Sent++;
        }

        private void Release(FarmFlow flow)
        {
            if (_held == null) { return; }
            _send(Intent.Release(_held.Value));
            _held = null;
            Sent++;
        }

        private static InputButton ToButton(Dir d) => d switch
        {
            Dir.Up => InputButton.Up,
            Dir.Right => InputButton.Right,
            Dir.Down => InputButton.Down,
            _ => InputButton.Left,
        };

        // ---- 1 日の段取り ----

        private void Plan(FarmState s)
        {
            if (OnlySleep)
            {
                _jobs.Enqueue(new Job(JobKind.Walk, DayScheduler.Wake.X, DayScheduler.Wake.Y, Dir.Up));
                _jobs.Enqueue(new Job(JobKind.Use));
                return;
            }

            var r = s.Rules;
            var cells = FieldCells();
            int energy = s.Energy;

            // 1. 実った作物を収穫する（体力 0）
            foreach (var (x, y) in cells)
            {
                if (s.PlotAt(x, y).IsMature(r)) { WorkPlot(x, y, null); }
            }

            // 2. 育っている作物に水をやる（収穫した後に残る再収穫の作物も）
            var harvested = new HashSet<(int, int)>();
            foreach (var (x, y) in cells)
            {
                var p = s.PlotAt(x, y);
                if (p.IsMature(r) && !r.Crop(p.Crop).Regrows) { harvested.Add((x, y)); }
            }

            foreach (var (x, y) in cells)
            {
                var p = s.PlotAt(x, y);
                if (!p.HasCrop || p.Watered || harvested.Contains((x, y)) || energy < r.WaterCost) { continue; }
                if (!WillMatureInTime(s, p)) { continue; }
                WorkPlot(x, y, Tool.Can);
                energy -= r.WaterCost;
            }

            // 3. 種を選んで買い、空いたマス（耕したマス → 未耕のマス）に植える
            int crop = BestCrop(s);
            if (crop >= 0)
            {
                var rule = r.Crop(crop);
                var free = new List<(int x, int y, bool tilled)>();
                foreach (var (x, y) in cells)
                {
                    var p = s.PlotAt(x, y);
                    bool empty = !p.HasCrop || harvested.Contains((x, y));
                    if (empty) { free.Add((x, y, p.Tilled)); }
                }

                free.Sort((a, b) => b.tilled.CompareTo(a.tilled));
                long money = s.Money;
                int have = s.SeedCount(crop);
                var plant = new List<(int x, int y, bool tilled)>();
                foreach (var c in free)
                {
                    int cost = r.PlantCost + r.WaterCost + (c.tilled ? 0 : r.TillCost);
                    bool rainWatered = c.tilled && s.PlotAt(c.x, c.y).Watered;
                    if (rainWatered) { cost -= r.WaterCost; }
                    if (cost > energy) { continue; }
                    if (have == 0)
                    {
                        if (money < rule.SeedPrice) { break; }
                        money -= rule.SeedPrice;
                    }
                    else
                    {
                        have--;
                    }

                    energy -= cost;
                    plant.Add(c);
                }

                int buy = Math.Max(0, plant.Count - s.SeedCount(crop));
                if (buy > 0)
                {
                    var (sx, sy) = Find(Ground.Shop);
                    _jobs.Enqueue(new Job(JobKind.Walk, sx - 1, sy, Dir.Right));
                    _jobs.Enqueue(new Job(JobKind.Shop, arg: crop, count: Math.Min(99, buy)));
                }

                if (plant.Count > 0)
                {
                    _jobs.Enqueue(new Job(JobKind.Seed, arg: crop));
                    plant.Sort((a, b) => a.y != b.y ? a.y.CompareTo(b.y) : a.x.CompareTo(b.x));
                    foreach (var c in plant)
                    {
                        if (!c.tilled) { WorkPlot(c.x, c.y, Tool.Hoe); }
                        WorkPlot(c.x, c.y, Tool.Seeds, walk: c.tilled);
                        if (!(c.tilled && s.PlotAt(c.x, c.y).Watered)) { WorkPlot(c.x, c.y, Tool.Can, walk: false); }
                    }
                }
            }

            // 4. 収穫物を出荷する（今日の収穫も今夜精算される）
            bool produce = harvested.Count > 0 || HasMature(s);
            for (int c = 0; c < FarmConfig.CropCount && !produce; c++) { produce = s.ProduceCount(c) > 0; }
            if (produce)
            {
                var (bx, by) = Find(Ground.ShipBox);
                _jobs.Enqueue(new Job(JobKind.Walk, bx - 1, by, Dir.Right));
                _jobs.Enqueue(new Job(JobKind.Use));
            }

            // 5. 寝る
            _jobs.Enqueue(new Job(JobKind.Walk, DayScheduler.Wake.X, DayScheduler.Wake.Y, Dir.Up));
            _jobs.Enqueue(new Job(JobKind.Use));
        }

        private static bool HasMature(FarmState s)
        {
            foreach (var (x, y) in FieldCells())
            {
                if (s.PlotAt(x, y).IsMature(s.Rules)) { return true; }
            }

            return false;
        }

        private void WorkPlot(int x, int y, Tool? tool, bool walk = true)
        {
            if (walk) { _jobs.Enqueue(new Job(JobKind.Walk, x, y + 1, Dir.Up)); }
            if (tool != null) { _jobs.Enqueue(new Job(JobKind.Tool, arg: (int)tool.Value)); }
            _jobs.Enqueue(new Job(JobKind.Use));
        }

        /// <summary>今から毎日水をやれば、最後の日までに（もう一度）実るか。</summary>
        private static bool WillMatureInTime(FarmState s, Plot p)
        {
            var rule = s.Rules.Crop(p.Crop);
            int nightsNeeded = p.Growth < rule.GrowDays ? rule.GrowDays - p.Growth : p.Regrow;
            return nightsNeeded <= s.Rules.Days - s.Day;
        }

        /// <summary>今日まいて最後の日までに実る作物のうち、種代あたりの売上が最も大きいもの（なければ -1）。</summary>
        private static int BestCrop(FarmState s)
        {
            var r = s.Rules;
            int nightsLeft = r.Days - s.Day;
            int best = -1;
            long bestNum = 0, bestDen = 1;
            for (int c = 0; c < FarmConfig.CropCount; c++)
            {
                var rule = r.Crop(c);
                if (rule.GrowDays > nightsLeft) { continue; }
                int harvests = 1 + (rule.Regrows ? (nightsLeft - rule.GrowDays) / rule.RegrowDays : 0);
                long gain = ((long)rule.SellPrice * harvests) - rule.SeedPrice;

                // 1 夜あたりの利益率で比べる（早く実るほど、お金を次に回せる）
                long num = gain;
                long den = (long)rule.SeedPrice * rule.GrowDays;
                if (best < 0 || num * bestDen > bestNum * den)
                {
                    best = c;
                    bestNum = num;
                    bestDen = den;
                }
            }

            return best;
        }

        private static List<(int x, int y)> FieldCells()
        {
            var cells = new List<(int x, int y)>();
            for (int y = 0; y < FarmMap.Height; y++)
            {
                for (int x = 0; x < FarmMap.Width; x++)
                {
                    if (FarmMap.At(x, y) == Ground.Field) { cells.Add((x, y)); }
                }
            }

            return cells;
        }

        private static (int x, int y) Find(Ground g)
        {
            for (int y = 0; y < FarmMap.Height; y++)
            {
                for (int x = 0; x < FarmMap.Width; x++)
                {
                    if (FarmMap.At(x, y) == g) { return (x, y); }
                }
            }

            throw new InvalidOperationException($"{g} がない");
        }

        /// <summary>行き先から BFS して、今の位置から距離が減る方向（上・右・下・左の順）。</summary>
        private static Dir NextDir(int fx, int fy, int tx, int ty)
        {
            var dist = new int[FarmMap.Width * FarmMap.Height];
            for (int i = 0; i < dist.Length; i++) { dist[i] = -1; }
            var q = new Queue<(int x, int y)>();
            dist[FarmMap.Index(tx, ty)] = 0;
            q.Enqueue((tx, ty));
            while (q.Count > 0)
            {
                var (x, y) = q.Dequeue();
                for (int d = 0; d < 4; d++)
                {
                    int nx = x + FarmMap.Dx((Dir)d), ny = y + FarmMap.Dy((Dir)d);
                    if (!FarmMap.Walkable(nx, ny) || dist[FarmMap.Index(nx, ny)] >= 0) { continue; }
                    dist[FarmMap.Index(nx, ny)] = dist[FarmMap.Index(x, y)] + 1;
                    q.Enqueue((nx, ny));
                }
            }

            int here = dist[FarmMap.Index(fx, fy)];
            if (here < 0) { throw new InvalidOperationException($"({tx}, {ty}) に届かない"); }
            for (int d = 0; d < 4; d++)
            {
                int nx = fx + FarmMap.Dx((Dir)d), ny = fy + FarmMap.Dy((Dir)d);
                if (FarmMap.Walkable(nx, ny) && dist[FarmMap.Index(nx, ny)] == here - 1) { return (Dir)d; }
            }

            throw new InvalidOperationException("道がない");
        }
    }
}
