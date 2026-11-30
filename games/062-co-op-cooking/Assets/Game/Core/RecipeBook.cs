using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using TileMotion;

namespace Game.Core
{
    /// <summary>台の種類。</summary>
    public enum StationKind
    {
        /// <summary>食材箱。決まった生の食材を何度でも出す。</summary>
        Crate,

        /// <summary>作業台。何でも 1 つ置ける。</summary>
        Counter,

        /// <summary>まな板。「切る」工程を、作業する人がいる Tick だけ進める。</summary>
        Board,

        /// <summary>コンロ。「焼く」工程を、置いている間は毎 Tick 進める。</summary>
        Stove,

        /// <summary>皿置き場。空の皿を何枚でも出す。</summary>
        PlateRack,

        /// <summary>提供口。</summary>
        Serve,

        /// <summary>ゴミ箱。</summary>
        Trash,
    }

    /// <summary>工程 DAG の節点（食材の 1 つの状態）の定義。</summary>
    public sealed class NodeDef
    {
        public NodeDef(string id, string name, char crate = '\0', bool waste = false)
        {
            Id = id;
            Name = name;
            Crate = crate;
            Waste = waste;
        }

        public string Id { get; }

        public string Name { get; }

        /// <summary>この節点を出す食材箱の地図の記号（'\0' なら箱から出ない）。</summary>
        public char Crate { get; }

        /// <summary>捨てるしかない状態（焦げ）。</summary>
        public bool Waste { get; }
    }

    /// <summary>工程 DAG の辺（工程）の定義。</summary>
    public sealed class ProcessDef
    {
        public ProcessDef(string from, string to, StationKind station, int ticks)
        {
            From = from;
            To = to;
            Station = station;
            Ticks = ticks;
        }

        public string From { get; }

        public string To { get; }

        public StationKind Station { get; }

        public int Ticks { get; }
    }

    /// <summary>レシピの定義。皿に載る節点の多重集合と基本点。</summary>
    public sealed class RecipeDef
    {
        public RecipeDef(string id, string name, int points, params string[] parts)
        {
            Id = id;
            Name = name;
            Points = points;
            Parts = parts;
        }

        public string Id { get; }

        public string Name { get; }

        public int Points { get; }

        public IReadOnlyList<string> Parts { get; }
    }

    /// <summary>検証を通った工程 DAG の辺。</summary>
    public readonly struct Process
    {
        public Process(int to, StationKind station, int ticks)
        {
            To = to;
            Station = station;
            Ticks = ticks;
        }

        public int To { get; }

        public StationKind Station { get; }

        public int Ticks { get; }
    }

    /// <summary>
    /// 料理の工程 DAG。節点は食材の状態、辺は工程（台の種類と必要 Tick）、レシピは皿に載る節点の多重集合。
    /// 進みを食材が持つので、1 つの節点から出る工程は 1 本まで（どの工程の進みかが一意に決まる）。
    /// 焦げは「焼いた」からコンロの工程で移る節点（<see cref="NodeDef.Waste"/>）として書く。
    /// </summary>
    public sealed class RecipeBook
    {
        private readonly string[] _ids;
        private readonly string[] _names;
        private readonly char[] _crates;
        private readonly bool[] _waste;
        private readonly Process?[] _next;
        private readonly PlateItems[] _recipes;
        private readonly string[] _recipeIds;
        private readonly string[] _recipeNames;
        private readonly int[] _points;

        private RecipeBook(IReadOnlyList<NodeDef> nodes, Process?[] next, IReadOnlyList<RecipeDef> recipes, PlateItems[] parts)
        {
            var n = nodes.Count;
            _ids = new string[n];
            _names = new string[n];
            _crates = new char[n];
            _waste = new bool[n];
            for (var i = 0; i < n; i++)
            {
                _ids[i] = nodes[i].Id;
                _names[i] = nodes[i].Name;
                _crates[i] = nodes[i].Crate;
                _waste[i] = nodes[i].Waste;
            }

            _next = next;
            _recipes = parts;
            _recipeIds = new string[recipes.Count];
            _recipeNames = new string[recipes.Count];
            _points = new int[recipes.Count];
            for (var r = 0; r < recipes.Count; r++)
            {
                _recipeIds[r] = recipes[r].Id;
                _recipeNames[r] = recipes[r].Name;
                _points[r] = recipes[r].Points;
            }

            Fingerprint = ComputeFingerprint();
        }

        public int NodeCount => _ids.Length;

        public int RecipeCount => _recipes.Length;

        /// <summary>規則の指紋（状態のハッシュに混ぜる）。</summary>
        public uint Fingerprint { get; }

        public string NodeId(int node) => _ids[node];

        public string NodeName(int node) => _names[node];

        public char CrateSymbol(int node) => _crates[node];

        public bool IsWaste(int node) => _waste[node];

        /// <summary>節点から出る工程（無ければ null）。</summary>
        public Process? Next(int node) => _next[node];

        public string RecipeId(int recipe) => _recipeIds[recipe];

        public string RecipeName(int recipe) => _recipeNames[recipe];

        public int RecipePoints(int recipe) => _points[recipe];

        public PlateItems RecipeParts(int recipe) => _recipes[recipe];

        public int Node(string id)
        {
            var i = Array.IndexOf(_ids, id);
            if (i < 0) { throw new ArgumentException($"節点 {id} はありません", nameof(id)); }
            return i;
        }

        public int Recipe(string id)
        {
            var i = Array.IndexOf(_recipeIds, id);
            if (i < 0) { throw new ArgumentException($"レシピ {id} はありません", nameof(id)); }
            return i;
        }

        /// <summary>記号の箱が出す節点（無ければ -1）。</summary>
        public int CrateNode(char symbol)
        {
            if (symbol == '\0') { return -1; }
            return Array.IndexOf(_crates, symbol);
        }

        /// <summary>いずれかのレシピの部品（皿に載せてよい節点）か。</summary>
        public bool IsPart(int node)
        {
            foreach (var r in _recipes)
            {
                if (r.Contains(node)) { return true; }
            }

            return false;
        }

        /// <summary>この中身の皿が、いずれかのレシピの部分（多重集合として含まれる）か。</summary>
        public bool FitsSomeRecipe(PlateItems plate)
        {
            foreach (var r in _recipes)
            {
                if (plate.IsSubsetOf(r)) { return true; }
            }

            return false;
        }

        /// <summary>中身と完全に一致するレシピ（無ければ -1）。</summary>
        public int Match(PlateItems plate)
        {
            for (var r = 0; r < _recipes.Length; r++)
            {
                if (_recipes[r].Equals(plate)) { return r; }
            }

            return -1;
        }

        /// <summary><paramref name="from"/> から工程をたどって <paramref name="to"/> に着くか（同じ節点も含む）。</summary>
        public bool Leads(int from, int to)
        {
            var node = from;
            for (var guard = 0; guard <= _next.Length; guard++)
            {
                if (node == to) { return true; }
                var p = _next[node];
                if (p == null) { return false; }
                node = p.Value.To;
            }

            return false;
        }

        /// <summary>検証して作る。誤りがあれば理由を全て並べた例外。</summary>
        public static RecipeBook Build(IReadOnlyList<NodeDef> nodes, IReadOnlyList<ProcessDef> processes, IReadOnlyList<RecipeDef> recipes)
        {
            var errors = Validate(nodes, processes, recipes);
            if (errors.Count > 0) { throw new ArgumentException("工程 DAG の検証に失敗しました：" + string.Join(" / ", errors)); }

            var index = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var i = 0; i < nodes.Count; i++) { index[nodes[i].Id] = i; }
            var next = new Process?[nodes.Count];
            foreach (var p in processes) { next[index[p.From]] = new Process(index[p.To], p.Station, p.Ticks); }
            var parts = new PlateItems[recipes.Count];
            for (var r = 0; r < recipes.Count; r++)
            {
                var plate = PlateItems.Empty;
                foreach (var id in recipes[r].Parts) { plate = plate.With(index[id]); }
                parts[r] = plate;
            }

            return new RecipeBook(nodes, next, recipes, parts);
        }

        /// <summary>工程 DAG とレシピの誤りを全て挙げる（空なら有効）。</summary>
        public static IReadOnlyList<string> Validate(IReadOnlyList<NodeDef> nodes, IReadOnlyList<ProcessDef> processes, IReadOnlyList<RecipeDef> recipes)
        {
            var e = new List<string>();
            if (nodes == null || nodes.Count == 0) { e.Add("節点がありません"); return e; }
            if (nodes.Count > 64) { e.Add($"節点は 64 まで（{nodes.Count}）"); }
            var index = new Dictionary<string, int>(StringComparer.Ordinal);
            var crates = new HashSet<char>();
            for (var i = 0; i < nodes.Count; i++)
            {
                var n = nodes[i];
                if (n == null || string.IsNullOrWhiteSpace(n.Id)) { e.Add($"節点 {i + 1} の ID が空です"); continue; }
                if (index.ContainsKey(n.Id)) { e.Add($"節点 {n.Id} が重複しています"); continue; }
                index[n.Id] = i;
                if (n.Crate != '\0' && !crates.Add(n.Crate)) { e.Add($"箱の記号 {n.Crate} が重複しています（{n.Id}）"); }
                if (n.Crate != '\0' && n.Waste) { e.Add($"箱から捨てるしかない節点 {n.Id} は出せません"); }
            }

            var next = new int[nodes.Count];
            for (var i = 0; i < next.Length; i++) { next[i] = -1; }
            foreach (var p in processes ?? Array.Empty<ProcessDef>())
            {
                if (p == null) { e.Add("工程が null です"); continue; }
                var label = $"工程 {p.From}→{p.To}";
                if (!index.TryGetValue(p.From, out var from)) { e.Add($"{label} の始点がありません"); continue; }
                if (!index.TryGetValue(p.To, out var to)) { e.Add($"{label} の終点がありません"); continue; }
                if (from == to) { e.Add($"{label} は自分自身への工程です"); continue; }
                if (p.Station != StationKind.Board && p.Station != StationKind.Stove) { e.Add($"{label} の台 {p.Station} では工程を進められません"); }
                if (p.Ticks < 1 || p.Ticks > 60 * 60) { e.Add($"{label} の Tick は 1〜3600（{p.Ticks}）"); }
                if (next[from] >= 0) { e.Add($"節点 {p.From} から工程が 2 本出ています（進みは食材が持つので 1 本まで）"); continue; }
                if (nodes[from].Waste) { e.Add($"捨てるしかない節点 {p.From} から工程は出せません"); }
                next[from] = to;
            }

            // 閉路（出る辺が 1 本までなので、たどって節点の数を超えたら閉路）
            for (var i = 0; i < next.Length; i++)
            {
                var node = i;
                var steps = 0;
                while (node >= 0 && steps <= next.Length)
                {
                    node = next[node];
                    steps++;
                }

                if (node >= 0) { e.Add($"節点 {nodes[i]?.Id} からの工程が閉路になっています"); break; }
            }

            if (recipes == null || recipes.Count == 0) { e.Add("レシピがありません"); return e; }
            var recipeIds = new HashSet<string>(StringComparer.Ordinal);
            var seen = new List<PlateItems>();
            foreach (var r in recipes)
            {
                if (r == null || string.IsNullOrWhiteSpace(r.Id)) { e.Add("レシピの ID が空です"); continue; }
                var label = $"レシピ {r.Id}";
                if (!recipeIds.Add(r.Id)) { e.Add($"{label} が重複しています"); }
                if (r.Points < 0 || r.Points > 9999) { e.Add($"{label} の点は 0〜9999（{r.Points}）"); }
                if (r.Parts == null || r.Parts.Count == 0 || r.Parts.Count > PlateItems.Capacity)
                {
                    e.Add($"{label} の部品は 1〜{PlateItems.Capacity} 個（{r.Parts?.Count ?? 0}）");
                    continue;
                }

                var plate = PlateItems.Empty;
                var ok = true;
                foreach (var id in r.Parts)
                {
                    if (!index.TryGetValue(id, out var node)) { e.Add($"{label} の部品 {id} がありません"); ok = false; continue; }
                    if (nodes[node].Waste) { e.Add($"{label} の部品 {id} は捨てるしかない節点です"); ok = false; }
                    plate = plate.With(node);
                }

                if (!ok) { continue; }
                foreach (var other in seen)
                {
                    if (other.Equals(plate)) { e.Add($"{label} と同じ部品の組のレシピがあります"); }
                }

                seen.Add(plate);
            }

            return e;
        }

        /// <summary>箱の記号の集合から、全てのレシピの部品が作れるか（作れない部品を挙げる）。</summary>
        public IReadOnlyList<string> Unreachable(IEnumerable<char> crateSymbols, IEnumerable<StationKind> stations)
        {
            var have = new HashSet<StationKind>(stations);
            var e = new List<string>();
            var reachable = new bool[NodeCount];
            foreach (var s in crateSymbols)
            {
                var node = CrateNode(s);
                while (node >= 0 && !reachable[node])
                {
                    reachable[node] = true;
                    var p = _next[node];
                    if (p == null || !have.Contains(p.Value.Station)) { break; }
                    node = p.Value.To;
                }
            }

            for (var r = 0; r < _recipes.Length; r++)
            {
                for (var i = 0; i < _recipes[r].Count; i++)
                {
                    var part = _recipes[r][i];
                    if (!reachable[part]) { e.Add($"レシピ {_recipeIds[r]} の部品 {_ids[part]} を、地図の箱と台から作れません"); }
                }
            }

            return e;
        }

        private uint ComputeFingerprint()
        {
            var h = StateHash.Start();
            h.Mix(_ids.Length);
            for (var i = 0; i < _ids.Length; i++)
            {
                MixText(ref h, _ids[i]);
                h.Mix(_crates[i]);
                h.Mix(_waste[i]);
                var p = _next[i];
                h.Mix(p.HasValue);
                if (p.HasValue)
                {
                    h.Mix(p.Value.To);
                    h.Mix((int)p.Value.Station);
                    h.Mix(p.Value.Ticks);
                }
            }

            h.Mix(_recipes.Length);
            for (var r = 0; r < _recipes.Length; r++)
            {
                MixText(ref h, _recipeIds[r]);
                h.Mix(_points[r]);
                _recipes[r].Mix(ref h);
            }

            return h.Value;
        }

        internal static void MixText(ref StateHash h, string text)
        {
            h.Mix(text.Length);
            foreach (var c in text) { h.Mix(c); }
        }
    }

    /// <summary>既定の献立（3 レシピ）。工程の Tick と点は設定から渡す。</summary>
    public static class DefaultMenu
    {
        public const string Tomato = "tomato";
        public const string TomatoCut = "tomato_cut";
        public const string Greens = "greens";
        public const string GreensCut = "greens_cut";
        public const string Meat = "meat";
        public const string MeatCut = "meat_cut";
        public const string MeatGrilled = "meat_grilled";
        public const string MeatBurnt = "meat_burnt";
        public const string Fish = "fish";
        public const string FishCut = "fish_cut";
        public const string FishGrilled = "fish_grilled";
        public const string FishBurnt = "fish_burnt";
        public const string Rice = "rice";

        public const string Salad = "salad";
        public const string Don = "meat_don";
        public const string FishPlate = "fish_plate";

        public static IReadOnlyList<NodeDef> Nodes()
        {
            return new ReadOnlyCollection<NodeDef>(new[]
            {
                new NodeDef(Tomato, "トマト", 'T'),
                new NodeDef(TomatoCut, "切ったトマト"),
                new NodeDef(Greens, "菜っ葉", 'L'),
                new NodeDef(GreensCut, "切った菜っ葉"),
                new NodeDef(Meat, "肉", 'M'),
                new NodeDef(MeatCut, "切った肉"),
                new NodeDef(MeatGrilled, "焼いた肉"),
                new NodeDef(MeatBurnt, "焦げた肉", waste: true),
                new NodeDef(Fish, "魚", 'F'),
                new NodeDef(FishCut, "切った魚"),
                new NodeDef(FishGrilled, "焼いた魚"),
                new NodeDef(FishBurnt, "焦げた魚", waste: true),
                new NodeDef(Rice, "ごはん", 'R'),
            });
        }

        public static IReadOnlyList<ProcessDef> Processes(ShiftConfig c)
        {
            return new ReadOnlyCollection<ProcessDef>(new[]
            {
                new ProcessDef(Tomato, TomatoCut, StationKind.Board, c.ChopTicks),
                new ProcessDef(Greens, GreensCut, StationKind.Board, c.ChopTicks),
                new ProcessDef(Meat, MeatCut, StationKind.Board, c.ChopTicks),
                new ProcessDef(MeatCut, MeatGrilled, StationKind.Stove, c.GrillTicks),
                new ProcessDef(MeatGrilled, MeatBurnt, StationKind.Stove, c.BurnTicks),
                new ProcessDef(Fish, FishCut, StationKind.Board, c.ChopTicks),
                new ProcessDef(FishCut, FishGrilled, StationKind.Stove, c.GrillTicks),
                new ProcessDef(FishGrilled, FishBurnt, StationKind.Stove, c.BurnTicks),
            });
        }

        public static IReadOnlyList<RecipeDef> Recipes(ShiftConfig c)
        {
            return new ReadOnlyCollection<RecipeDef>(new[]
            {
                new RecipeDef(Salad, "トマトサラダ", c.SaladPoints, TomatoCut, GreensCut),
                new RecipeDef(Don, "焼き肉丼", c.DonPoints, MeatGrilled, Rice),
                new RecipeDef(FishPlate, "焼き魚の盛り合わせ", c.FishPoints, FishGrilled, GreensCut, TomatoCut),
            });
        }

        public static RecipeBook Build(ShiftConfig c) => RecipeBook.Build(Nodes(), Processes(c), Recipes(c));
    }
}
