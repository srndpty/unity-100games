using System;

namespace Game.Core
{
    /// <summary>
    /// インフラ接続のグラフ探索の結果（中心課題）。建設・撤去のたびに <see cref="Compute"/> で全体を作り直す（32 × 24 マスなら安い）。
    /// <list type="bullet">
    /// <item>電力：発電所・電線・区画が上下左右の隣接で電気を伝える。全ての発電所を始点とする多始点 BFS で距離を求め、
    /// つながった成分ごとに容量（発電所の数 × 1 基の容量）を、区画の（距離, マス番号）の順に配る。配られなかった区画は停電。</item>
    /// <item>道路：外部の道路の入口から道路の BFS。区画は隣に入口とつながった道路があれば道路接続あり。</item>
    /// <item>通勤：仕事の区画（商業・工業）に隣り合う道路を始点とする道路の多始点 BFS の距離場で、住宅は隣の道路の距離が通勤距離以内なら働き口に届く。
    /// 商業は同じく住宅への距離場で客に届く。工業は入口につながっていればよい。</item>
    /// </list>
    /// 区画の段階には依らない（段階 0 の区画も働き口・客の行き先に数える）ので、月の成長の途中で結果は変わらない。
    /// </summary>
    public sealed class Connectivity
    {
        public const int Unreached = -1;
        private const int N = CityConfig.Width * CityConfig.Height;

        private static readonly int[] _dx = { 1, -1, 0, 0 };
        private static readonly int[] _dy = { 0, 0, 1, -1 };

        private readonly int[] _powerDistance = new int[N];
        private readonly int[] _component = new int[N];
        private readonly bool[] _powered = new bool[N];
        private readonly bool[] _roadLinked = new bool[N];
        private readonly bool[] _roadAccess = new bool[N];
        private readonly bool[] _reach = new bool[N];
        private readonly int[] _jobDistance = new int[N];
        private readonly int[] _homeDistance = new int[N];
        private readonly int[] _queue = new int[N];
        private readonly int[] _keys = new int[N];
        private readonly int[] _capacity = new int[N];

        /// <summary>最も近い発電所からの距離（電気が届かない・伝えないマスは <see cref="Unreached"/>）。</summary>
        public int PowerDistance(int index) => _powerDistance[index];

        /// <summary>通電している区画か（区画以外は false）。</summary>
        public bool Powered(int index) => _powered[index];

        /// <summary>入口とつながった道路のマスか。</summary>
        public bool RoadLinked(int index) => _roadLinked[index];

        /// <summary>隣に入口とつながった道路がある区画か。</summary>
        public bool RoadAccess(int index) => _roadAccess[index];

        /// <summary>種類ごとの通勤の条件を満たす区画か（住宅：働き口、商業：客、工業：道路接続）。</summary>
        public bool Reach(int index) => _reach[index];

        /// <summary>道路のマスから最も近い仕事の区画の隣の道路までの距離（届かなければ <see cref="Unreached"/>）。</summary>
        public int JobDistance(int index) => _jobDistance[index];

        /// <summary>道路のマスから最も近い住宅の隣の道路までの距離。</summary>
        public int HomeDistance(int index) => _homeDistance[index];

        public int Zones { get; private set; }

        public int PoweredZones { get; private set; }

        /// <summary>電気の届いた区画のうち、容量が足りずに停電した数。</summary>
        public int ShortZones { get; private set; }

        public int Plants { get; private set; }

        /// <summary>全ての発電所の容量の合計。</summary>
        public int Capacity { get; private set; }

        /// <summary>区画が育つ条件（通電 ＆ 道路接続 ＆ 通勤）。</summary>
        public bool CanGrow(int index) => _powered[index] && _roadAccess[index] && _reach[index];

        public Connectivity Clone()
        {
            var c = new Connectivity();
            CopyTo(c);
            return c;
        }

        internal void CopyTo(Connectivity c)
        {
            Array.Copy(_powerDistance, c._powerDistance, N);
            Array.Copy(_component, c._component, N);
            Array.Copy(_powered, c._powered, N);
            Array.Copy(_roadLinked, c._roadLinked, N);
            Array.Copy(_roadAccess, c._roadAccess, N);
            Array.Copy(_reach, c._reach, N);
            Array.Copy(_jobDistance, c._jobDistance, N);
            Array.Copy(_homeDistance, c._homeDistance, N);
            c.Zones = Zones;
            c.PoweredZones = PoweredZones;
            c.ShortZones = ShortZones;
            c.Plants = Plants;
            c.Capacity = Capacity;
        }

        /// <summary>地図から全体を作り直す（Core の建設・撤去だけが呼ぶ。外から別の地図の結果に差し替えられないよう internal）。</summary>
        internal void Compute(CityTile[] tiles, CityRules rules)
        {
            if (tiles == null) { throw new ArgumentNullException(nameof(tiles)); }
            if (rules == null) { throw new ArgumentNullException(nameof(rules)); }
            if (tiles.Length != N) { throw new ArgumentException("地図の大きさが違います", nameof(tiles)); }
            ComputePower(tiles, rules.PlantCapacity);
            ComputeRoads(tiles, rules);
        }

        private void ComputePower(CityTile[] tiles, int plantCapacity)
        {
            int head = 0, tail = 0;
            Zones = 0;
            Plants = 0;
            for (var i = 0; i < N; i++)
            {
                _powerDistance[i] = Unreached;
                _component[i] = Unreached;
                _powered[i] = false;
                _capacity[i] = 0;
                if (tiles[i].IsZone) { Zones++; }
                if (tiles[i].Facility != Facility.Plant) { continue; }
                _powerDistance[i] = 0;
                _queue[tail++] = i;
                if (tiles[i].PlantAnchor == i) { Plants++; }
            }

            Capacity = Plants * plantCapacity;

            // 多始点 BFS：発電所の全てのマスを距離 0 にする
            while (head < tail)
            {
                var i = _queue[head++];
                int x = i % CityConfig.Width, y = i / CityConfig.Width;
                for (var d = 0; d < 4; d++)
                {
                    int nx = x + _dx[d], ny = y + _dy[d];
                    if (!CityRules.Inside(nx, ny)) { continue; }
                    var n = CityRules.Index(nx, ny);
                    if (_powerDistance[n] != Unreached || !tiles[n].Conducts) { continue; }
                    _powerDistance[n] = _powerDistance[i] + 1;
                    _queue[tail++] = n;
                }
            }

            // つながった成分ごとに番号を振り、成分の容量を足す（成分の番号は成分の最小のマス番号）
            for (var s = 0; s < N; s++)
            {
                if (_powerDistance[s] == Unreached || _component[s] != Unreached) { continue; }
                head = 0;
                tail = 0;
                _component[s] = s;
                _queue[tail++] = s;
                while (head < tail)
                {
                    var i = _queue[head++];
                    if (tiles[i].Facility == Facility.Plant && tiles[i].PlantAnchor == i) { _capacity[s] += plantCapacity; }
                    int x = i % CityConfig.Width, y = i / CityConfig.Width;
                    for (var d = 0; d < 4; d++)
                    {
                        int nx = x + _dx[d], ny = y + _dy[d];
                        if (!CityRules.Inside(nx, ny)) { continue; }
                        var n = CityRules.Index(nx, ny);
                        if (_powerDistance[n] == Unreached || _component[n] != Unreached) { continue; }
                        _component[n] = s;
                        _queue[tail++] = n;
                    }
                }
            }

            // 電気の届いた区画を（距離, マス番号）の順に並べ、成分の容量が残っている間だけ通電する
            var count = 0;
            for (var i = 0; i < N; i++)
            {
                if (tiles[i].IsZone && _powerDistance[i] != Unreached) { _keys[count++] = (_powerDistance[i] * N) + i; }
            }

            Array.Sort(_keys, 0, count);
            PoweredZones = 0;
            ShortZones = 0;
            for (var k = 0; k < count; k++)
            {
                var i = _keys[k] % N;
                var c = _component[i];
                if (_capacity[c] > 0)
                {
                    _capacity[c]--;
                    _powered[i] = true;
                    PoweredZones++;
                }
                else
                {
                    ShortZones++;
                }
            }
        }

        private void ComputeRoads(CityTile[] tiles, CityRules rules)
        {
            for (var i = 0; i < N; i++)
            {
                _roadLinked[i] = false;
                _roadAccess[i] = false;
                _reach[i] = false;
                _jobDistance[i] = Unreached;
                _homeDistance[i] = Unreached;
            }

            int head = 0, tail = 0;
            var entrance = rules.Entrance;
            if (tiles[entrance].HasRoad)
            {
                _roadLinked[entrance] = true;
                _queue[tail++] = entrance;
            }

            while (head < tail)
            {
                var i = _queue[head++];
                int x = i % CityConfig.Width, y = i / CityConfig.Width;
                for (var d = 0; d < 4; d++)
                {
                    int nx = x + _dx[d], ny = y + _dy[d];
                    if (!CityRules.Inside(nx, ny)) { continue; }
                    var n = CityRules.Index(nx, ny);
                    if (_roadLinked[n] || !tiles[n].HasRoad) { continue; }
                    _roadLinked[n] = true;
                    _queue[tail++] = n;
                }
            }

            for (var i = 0; i < N; i++)
            {
                if (tiles[i].IsZone) { _roadAccess[i] = AnyNeighbor(i, n => _roadLinked[n]); }
            }

            DistanceField(tiles, _jobDistance, s => s is Facility.Commercial or Facility.Industrial);
            DistanceField(tiles, _homeDistance, s => s == Facility.Residential);
            var limit = rules.CommuteDistance;
            for (var i = 0; i < N; i++)
            {
                switch (tiles[i].Facility)
                {
                    case Facility.Residential:
                        _reach[i] = AnyNeighbor(i, n => _roadLinked[n] && _jobDistance[n] != Unreached && _jobDistance[n] <= limit);
                        break;
                    case Facility.Commercial:
                        _reach[i] = AnyNeighbor(i, n => _roadLinked[n] && _homeDistance[n] != Unreached && _homeDistance[n] <= limit);
                        break;
                    case Facility.Industrial:
                        _reach[i] = _roadAccess[i];
                        break;
                    default:
                        break;
                }
            }
        }

        /// <summary>入口とつながった道路の上で、条件に合う区画に隣り合う道路を距離 0 とした多始点 BFS。</summary>
        private void DistanceField(CityTile[] tiles, int[] dist, Func<Facility, bool> target)
        {
            int head = 0, tail = 0;
            for (var i = 0; i < N; i++)
            {
                if (!_roadLinked[i]) { continue; }
                if (AnyNeighbor(i, n => target(tiles[n].Facility)))
                {
                    dist[i] = 0;
                    _queue[tail++] = i;
                }
            }

            while (head < tail)
            {
                var i = _queue[head++];
                int x = i % CityConfig.Width, y = i / CityConfig.Width;
                for (var d = 0; d < 4; d++)
                {
                    int nx = x + _dx[d], ny = y + _dy[d];
                    if (!CityRules.Inside(nx, ny)) { continue; }
                    var n = CityRules.Index(nx, ny);
                    if (!_roadLinked[n] || dist[n] != Unreached) { continue; }
                    dist[n] = dist[i] + 1;
                    _queue[tail++] = n;
                }
            }
        }

        private static bool AnyNeighbor(int i, Func<int, bool> predicate)
        {
            int x = i % CityConfig.Width, y = i / CityConfig.Width;
            for (var d = 0; d < 4; d++)
            {
                int nx = x + _dx[d], ny = y + _dy[d];
                if (CityRules.Inside(nx, ny) && predicate(CityRules.Index(nx, ny))) { return true; }
            }

            return false;
        }
    }
}
