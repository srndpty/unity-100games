using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    /// <summary>
    /// 操縦役（撮影・テスト用）。画面を見て、人間と同じ意図（キーの押下・解放）を Flow に送る。
    /// 朝に 1 日の段取り（収穫 → 水やり → 種を買う → 耕して植える → 出荷 → 寝る）を決め、1 つずつ人物を歩かせて行う。
    /// 1 Tick に 1 回 <see cref="Drive"/> を呼び、その後で Flow の Tick を進める。
    /// 使う・道具の切り替え・購入は、送った後に期待した事後条件（耕した・まいた作物・水・収穫物の数・出荷箱・店が開いた・種の数）を確かめてから次へ進む。
    /// <see cref="AwaitTicks"/> の間に成り立たなければ理由を <see cref="Failures"/> に記録し、その日の段取りを今の状態から作り直す（寝るのに失敗しても止まらない）。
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
            public Job(JobKind kind, int x = 0, int y = 0, Dir dir = Dir.Down, int arg = 0, int count = 0, EventKind expect = EventKind.Rejected)
            {
                Kind = kind;
                X = x;
                Y = y;
                Dir = dir;
                Arg = arg;
                Count = count;
                Expect = expect;
            }

            public JobKind Kind { get; }

            /// <summary>歩く行き先。使うときは対象の畑のマス。</summary>
            public int X { get; }
            public int Y { get; }
            public Dir Dir { get; }

            /// <summary>道具・種の種類・まく作物。</summary>
            public int Arg { get; }
            public int Count { get; }

            /// <summary>使ったときに起きるはずの操作（耕す・まく・水・収穫・出荷・寝る・店を開く）。</summary>
            public EventKind Expect { get; }
        }

        /// <summary>送った操作の事後条件を確かめる猶予（Tick）。意図は次の Tick に当たるので、数 Tick あれば足りる。</summary>
        public const int AwaitTicks = 8;

        private readonly Queue<Job> _jobs = new();
        private readonly List<string> _failures = new();
        private Action<Intent> _send = _ => { };
        private InputButton? _held;
        private int _plannedSerial = -1;
        private int _plannedDay;
        private bool _awaiting;
        private long _sentTick;
        private int _awaitDrives;
        private Plot _before;
        private int _beforeCount;
        private readonly int[] _beforeProduce = new int[FarmConfig.CropCount];
        private bool _buying;

        /// <summary>結果の画面で「もう一度」を選ぶ（既定は止まる）。</summary>
        public bool Replay { get; set; }

        /// <summary>何もせずに寝るだけ（「何もしないと目標に届かない」の確認用）。</summary>
        public bool OnlySleep { get; set; }

        /// <summary>送った意図の数（テストの確認用）。</summary>
        public int Sent { get; private set; }

        /// <summary>期待した結果にならなかった操作の理由（テストは空であることを確かめる）。</summary>
        public IReadOnlyList<string> Failures => _failures;

        /// <summary>事後条件を確かめて進んだ操作の数。</summary>
        public int Confirmed { get; private set; }

        /// <summary>植える作物を固定する（-1 なら日ごとに <see cref="BestCrop"/> で選ぶ）。作物の比較の実験用。</summary>
        public int FixedCrop { get; set; } = -1;

        // ---- 比較の実験用の集計（試合をまたいで足していく） ----

        public int Harvests { get; private set; }
        public int Planted { get; private set; }

        /// <summary>寝るまでに使った体力の合計。</summary>
        public long EnergyUsed { get; private set; }

        /// <summary>寝たときに残っていた体力の合計。</summary>
        public long EnergyLeft { get; private set; }

        /// <summary>歩いていた Tick の数。</summary>
        public long WalkTicks { get; private set; }

        /// <summary>結果の時点で、実らないまま・収穫しないまま畑に残った作物の数。</summary>
        public int Wasted { get; private set; }

        /// <summary>画面を見て意図を送る。<paramref name="send"/> を省くと Flow に直接積む（PlayMode は仮想キーボードのキーに変える）。</summary>
        public void Drive(FarmFlow flow, Action<Intent>? send = null)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            _send = send ?? flow.Enqueue;
            Count(flow);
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
                case FlowScreen.Confirm:
                    // 操縦役は既存のセーブを上書きしない
                    if (_failures.Count == 0 || _failures[^1] != flow.ConfirmQuestion) { _failures.Add(flow.ConfirmQuestion); }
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

        // 集計済みの夜・結果の印。Flow ごとに通し番号は 1 から始まるので、Flow 自体も比べる（実験は試合ごとに Flow を作る）
        private FarmFlow? _countedFlow;
        private int _countedNight = -1;
        private int _countedResult = -1;
        private int _lastEnergy;

        /// <summary>画面を見て集計だけを進める（意図は送らない）。結果の画面で呼ぶと、畑に残った作物を数える。</summary>
        public void Observe(FarmFlow flow)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            Count(flow);
        }

        private void Count(FarmFlow flow)
        {
            var s = flow.State;
            if (s == null) { return; }
            if (!ReferenceEquals(_countedFlow, flow))
            {
                _countedFlow = flow;
                _countedNight = -1;
                _countedResult = -1;
            }

            if (flow.Screen == FlowScreen.Farm)
            {
                _lastEnergy = s.Energy;
                if (s.Farmer.StepLeft > 0) { WalkTicks++; }
            }
            else if (flow.Screen == FlowScreen.Night && flow.LastNight != null && _countedNight != (flow.Serial * 16) + flow.LastNight.Day)
            {
                _countedNight = (flow.Serial * 16) + flow.LastNight.Day;
                EnergyUsed += s.Rules.MaxEnergy - _lastEnergy;
                EnergyLeft += _lastEnergy;
            }
            else if (flow.Screen == FlowScreen.Result && _countedResult != flow.Serial)
            {
                _countedResult = flow.Serial;
                foreach (var (x, y) in FieldCells())
                {
                    if (s.PlotAt(x, y).HasCrop) { Wasted++; }
                }
            }
        }

        private void Forget()
        {
            _jobs.Clear();
            _held = null;
            _plannedSerial = -1;
            _plannedDay = 0;
            _awaiting = false;
            _buying = false;
            _awaitDrives = 0;
        }

        /// <summary>送った操作が効いたか待つ。効いたら次へ、猶予を過ぎたら失敗を記録して段取りを作り直す。まだなら true（今回は何も送らない）。</summary>
        private bool Await(FarmFlow flow, FarmState s, Job job)
        {
            if (!_awaiting) { return false; }
            if (Done(flow, s, job))
            {
                _awaiting = false;
                _jobs.Dequeue();
                Confirmed++;
                if (job.Expect == EventKind.Harvested) { Harvests++; }
                if (job.Expect == EventKind.Planted) { Planted++; }
                return false;
            }

            _awaitDrives++;
            if (s.Tick - _sentTick <= AwaitTicks && _awaitDrives <= AwaitTicks) { return true; }
            _awaiting = false;
            Fail(flow, s, $"{s.Day} 日目 Tick {s.Tick}：{Describe(job)}が効きません（{flow.Notice}）");
            return true;
        }

        private void Send(FarmFlow flow, FarmState s, InputButton button)
        {
            Tap(flow, button);
            _awaiting = true;
            _sentTick = s.Tick;
            _awaitDrives = 0;
            _before = s.PlotAt(_jobs.Peek().X, _jobs.Peek().Y);
            _beforeCount = s.SeedCount(_jobs.Peek().Arg);
            for (int c = 0; c < FarmConfig.CropCount; c++) { _beforeProduce[c] = s.ProduceCount(c); }
        }

        /// <summary>事後条件。</summary>
        private bool Done(FarmFlow flow, FarmState s, Job job)
        {
            var p = s.PlotAt(job.X, job.Y);
            switch (job.Kind)
            {
                case JobKind.Tool:
                    return s.Tool == (Tool)job.Arg;
                case JobKind.Shop:
                    return flow.Screen == FlowScreen.Shop;
                case JobKind.Use:
                    switch (job.Expect)
                    {
                        case EventKind.Tilled: return p.Tilled;
                        case EventKind.Planted: return p.HasCrop && p.Crop == job.Arg && p.Growth == 0;
                        case EventKind.Watered: return p.Watered;
                        case EventKind.Harvested:
                            return _before.HasCrop && s.ProduceCount(_before.Crop) == _beforeProduce[_before.Crop] + 1 && !p.IsMature(s.Rules);
                        case EventKind.Shipped:
                            for (int c = 0; c < FarmConfig.CropCount; c++)
                            {
                                if (s.ProduceCount(c) != 0 || (_beforeProduce[c] > 0 && s.BinCount(c) < _beforeProduce[c])) { return false; }
                            }

                            return true;
                        default:
                            // 寝る：成り立てば夜の報告に移り、翌朝に段取りを作り直すので、ここで同じ日の農場にいるのは効いていないとき
                            return false;
                    }

                default:
                    return true;
            }
        }

        private void Fail(FarmFlow flow, FarmState s, string why)
        {
            _failures.Add(why);
            Release(flow);
            _jobs.Clear();
            Plan(s);
        }

        private static string Describe(Job job) => job.Kind switch
        {
            JobKind.Tool => $"道具 {(Tool)job.Arg} への切り替え",
            JobKind.Shop => "種屋を開く操作",
            _ => job.Expect switch
            {
                EventKind.Tilled => $"({job.X}, {job.Y}) を耕す操作",
                EventKind.Planted => $"({job.X}, {job.Y}) に作物 {job.Arg} をまく操作",
                EventKind.Watered => $"({job.X}, {job.Y}) に水をやる操作",
                EventKind.Harvested => $"({job.X}, {job.Y}) の収穫",
                EventKind.Shipped => "出荷",
                _ => "寝る操作",
            },
        };

        private void DriveShop(FarmFlow flow)
        {
            var s = flow.State!;
            if (_jobs.Count == 0 || _jobs.Peek().Kind != JobKind.Shop)
            {
                Tap(flow, InputButton.Cancel);
                return;
            }

            var job = _jobs.Peek();
            if (_awaiting)
            {
                // 種屋を開く操作が効いた（店の画面にいる）
                _awaiting = false;
                Confirmed++;
            }

            if (_buying)
            {
                if (s.SeedCount(job.Arg) == _beforeCount + job.Count)
                {
                    _buying = false;
                    Confirmed++;
                    _jobs.Dequeue();
                    Tap(flow, InputButton.Cancel);
                    return;
                }

                if (++_awaitDrives <= AwaitTicks) { return; }
                _buying = false;
                _failures.Add($"{s.Day} 日目：種 {job.Arg} を {job.Count} 個買えません（{flow.Notice}）");
                _jobs.Clear();
                Tap(flow, InputButton.Cancel); // 農場に戻ると今の状態から段取りを作り直す
                _plannedSerial = -1;
                return;
            }

            if (flow.ShopCursor != job.Arg) { Tap(flow, InputButton.Down); }
            else if (flow.ShopCount < job.Count) { Tap(flow, InputButton.NextSeed); }
            else if (flow.ShopCount > job.Count) { Tap(flow, InputButton.PrevSeed); }
            else
            {
                Tap(flow, InputButton.Use);
                _buying = true;
                _awaitDrives = 0;
                _beforeCount = s.SeedCount(job.Arg);
            }
        }

        private void DriveFarm(FarmFlow flow, FarmState s)
        {
            if (_plannedSerial != flow.Serial || _plannedDay != s.Day)
            {
                Release(flow);
                _jobs.Clear();
                _awaiting = false;
                _buying = false;
                Plan(s);
                _plannedSerial = flow.Serial;
                _plannedDay = s.Day;
            }

            if (_jobs.Count == 0)
            {
                // 段取りの最後は寝る。農場に残っているのは段取りが尽きたとき
                Fail(flow, s, $"{s.Day} 日目：段取りが尽きました");
                return;
            }

            var job = _jobs.Peek();
            if (Await(flow, s, job)) { return; }
            if (_jobs.Count == 0) { return; }
            job = _jobs.Peek();
            switch (job.Kind)
            {
                case JobKind.Walk:
                    if (Walk(flow, s, job)) { _jobs.Dequeue(); }
                    return;
                case JobKind.Tool:
                    Release(flow);
                    if (s.Tool == (Tool)job.Arg) { _jobs.Dequeue(); }
                    else { Send(flow, s, job.Arg == 0 ? InputButton.ToolHoe : job.Arg == 1 ? InputButton.ToolCan : InputButton.ToolSeeds); }
                    return;
                case JobKind.Seed:
                    Release(flow);
                    if (s.SeedChoice != job.Arg) { Tap(flow, InputButton.NextSeed); }
                    else { _jobs.Dequeue(); }
                    return;
                case JobKind.Use:
                case JobKind.Shop:
                    if (s.Farmer.StepLeft > 0 || _held != null)
                    {
                        Release(flow);
                        return;
                    }

                    // 店は台の前で使うと開く（店の画面で買って閉じる）
                    Send(flow, s, InputButton.Use);
                    return;
                default:
                    throw new InvalidOperationException($"未知の段取り {job.Kind}");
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
                _jobs.Enqueue(new Job(JobKind.Use, expect: EventKind.Slept));
                return;
            }

            var r = s.Rules;
            var cells = FieldCells();
            int energy = s.Energy;

            // 1. 実った作物を収穫する（体力 0）
            foreach (var (x, y) in cells)
            {
                if (s.PlotAt(x, y).IsMature(r)) { WorkPlot(x, y, null, EventKind.Harvested); }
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
                WorkPlot(x, y, Tool.Can, EventKind.Watered);
                energy -= r.WaterCost;
            }

            // 3. 種を選んで買い、空いたマス（耕したマス → 未耕のマス）に植える
            int crop = FixedCrop >= 0 ? (r.Crop(FixedCrop).GrowDays <= r.Days - s.Day ? FixedCrop : -1) : BestCrop(s);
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
                    _jobs.Enqueue(new Job(JobKind.Shop, sx, sy, arg: crop, count: Math.Min(99, buy)));
                }

                if (plant.Count > 0)
                {
                    _jobs.Enqueue(new Job(JobKind.Seed, arg: crop));
                    plant.Sort((a, b) => a.y != b.y ? a.y.CompareTo(b.y) : a.x.CompareTo(b.x));
                    foreach (var c in plant)
                    {
                        if (!c.tilled) { WorkPlot(c.x, c.y, Tool.Hoe, EventKind.Tilled); }
                        WorkPlot(c.x, c.y, Tool.Seeds, EventKind.Planted, walk: c.tilled, crop: crop);
                        if (!(c.tilled && s.PlotAt(c.x, c.y).Watered)) { WorkPlot(c.x, c.y, Tool.Can, EventKind.Watered, walk: false); }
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
                _jobs.Enqueue(new Job(JobKind.Use, bx, by, expect: EventKind.Shipped));
            }

            // 5. 寝る
            _jobs.Enqueue(new Job(JobKind.Walk, DayScheduler.Wake.X, DayScheduler.Wake.Y, Dir.Up));
            _jobs.Enqueue(new Job(JobKind.Use, expect: EventKind.Slept));
        }

        private static bool HasMature(FarmState s)
        {
            foreach (var (x, y) in FieldCells())
            {
                if (s.PlotAt(x, y).IsMature(s.Rules)) { return true; }
            }

            return false;
        }

        private void WorkPlot(int x, int y, Tool? tool, EventKind expect, bool walk = true, int crop = 0)
        {
            if (walk) { _jobs.Enqueue(new Job(JobKind.Walk, x, y + 1, Dir.Up)); }
            if (tool != null) { _jobs.Enqueue(new Job(JobKind.Tool, x, y, arg: (int)tool.Value)); }
            _jobs.Enqueue(new Job(JobKind.Use, x, y, arg: crop, expect: expect));
        }

        /// <summary>
        /// 今から毎日水をやれば、最後の日までに（もう一度）実るか。今日実っている再収穫の作物は今日収穫するので、収穫した後の残り（再収穫の日数）で数える。
        /// </summary>
        public static bool WillMatureInTime(FarmState s, Plot p)
        {
            var rule = s.Rules.Crop(p.Crop);
            int nightsNeeded = p.Growth < rule.GrowDays ? rule.GrowDays - p.Growth : p.Regrow > 0 ? p.Regrow : rule.RegrowDays;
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
