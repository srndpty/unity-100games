using System;
using System.Collections.Generic;
using Game.Core;
using IntGeometry;
using TileMotion;

namespace Game.App
{
    /// <summary>
    /// 1 人の CPU。<see cref="Decide"/> を毎 Tick 呼び、人間の入力と同じ <see cref="FighterInput"/> を返す。
    /// 考え直すとき（間隔ごと、注意深い段階は危ないとき）に危険の地図を作り、
    /// 1. いるマスが危ないなら、燃える前に届く安全なマスへ逃げる
    /// 2. 置く価値があり、置いた後の危険の地図でも燃える前に安全なマスへ逃げられるなら、その逃げ道を
    ///    対戦の複製（<see cref="Match.Clone"/>）で本番の移動として再生し、生き残れるときだけ置いて逃げる
    /// 3. 安全に届くマスから、アイテム → 相手を狙う位置 → 壁を壊す位置 を選んで近づく
    /// 道は幅優先の近似：各マスに最初に届いた経路だけを見て（待つ・回り道で後から通れる経路は見ない）、深さは <see cref="MaxDepth"/> マスまで。
    /// 最初のマスは今の箱の位置から抜け出す Tick を向きごとに求め、抜け出す前に今のマスが燃えるなら、その向きへは逃げない。
    /// 2 マス目からは「1 マスの Tick ± 余裕」の滞在の見込みに燃えないマスだけを通る。乱数は（試合シード × 座席 × CPU）の系列。
    /// </summary>
    public sealed class CpuBrain
    {
        /// <summary>道を探す深さ（マス）。これより遠い逃げ場・目的地は見ない。</summary>
        public const int MaxDepth = 16;

        /// <summary>逃げられないとした置き場所を覚えておく Tick（盤が変わらなくても、炎が消えるなどで逃げられるようになるので見直す）。</summary>
        public const int NoEscapeTtl = 60;

        private readonly CpuProfile _profile;
        private readonly RandomSeries _random;
        private readonly DangerMap _danger = new();
        private readonly DangerMap _what = new();
        private readonly List<int> _path = new();
        private readonly List<BlastCell> _scan = new();
        private int[] _parent = Array.Empty<int>();
        private int[] _depth = Array.Empty<int>();
        private int[] _enter = Array.Empty<int>();
        private readonly Queue<int> _queue = new();
        private readonly HashSet<int> _noEscape = new();
        private int _boardSignature = -1;
        private int _noEscapeSince;
        private int _cooldown;
        private int _stuck;
        private Dir _lastMove;

        public CpuBrain(int seat, CpuProfile profile, int matchSeed)
        {
            if (profile == null) { throw new ArgumentNullException(nameof(profile)); }
            Seat = seat;
            _profile = profile.Copy();
            _random = RandomSeries.Derive(matchSeed, seat, RandomPurpose.Cpu);
        }

        public int Seat { get; }

        /// <summary>今向かっているマス（描画のデバッグ・テスト用、無ければ −1）。</summary>
        public int Goal => _path.Count > 0 ? _path[_path.Count - 1] : -1;

        /// <summary>考え直した回数（テスト用）。</summary>
        public int Thoughts { get; private set; }

        /// <summary>逃げられないとして外している置き場所の数（テスト用）。</summary>
        internal int RememberedNoEscape => _noEscape.Count;

        /// <summary>置く前の再生で、逃げ切れないとして置くのをやめた回数（テスト用）。</summary>
        internal int RejectedByReplay { get; private set; }

        /// <summary>覚えておく期限が切れて、逃げられないとした置き場所を見直した回数（テスト用）。</summary>
        internal int NoEscapeExpiries { get; private set; }

        public FighterInput Decide(Match match)
        {
            if (match == null) { throw new ArgumentNullException(nameof(match)); }
            var me = match.Fighters[Seat];
            if (!me.Alive || match.IsOver) { return FighterInput.Idle; }

            var bomb = false;
            if (_cooldown > 0) { _cooldown--; }

            // 押しているのに動けない（他人の爆弾が置かれたなど）なら道を捨てて考え直す
            _stuck = _lastMove != Dir.None && !me.Moved ? _stuck + 1 : 0;
            if (_stuck >= 3)
            {
                _path.Clear();
                _cooldown = 0;
                _stuck = 0;
            }

            if (_cooldown == 0 || (_profile.Watchful && InTrouble(match, me)))
            {
                bomb = Think(match, me);
                _cooldown = _profile.ThinkInterval;
            }

            _lastMove = Steer(match, me);
            return new FighterInput(_lastMove, bomb);
        }

        /// <summary>いるマスか次のマスが、そろそろ燃える。</summary>
        private bool InTrouble(Match match, Fighter me)
        {
            _danger.Compute(match, _profile.ChainAware);
            var stepTicks = StepTicks(match);
            var here = match.Arena.Index(me.Column, me.Row);
            if (_danger.Overlaps(here, 1, stepTicks * 2)) { return true; }
            if (_path.Count == 0) { return false; }
            var next = _path[0];
            return next != here && _danger.Overlaps(next, 1, stepTicks * 2);
        }

        /// <summary>考え直す。戻り値は爆弾を置くか。</summary>
        private bool Think(Match match, Fighter me)
        {
            Thoughts++;
            var arena = match.Arena;
            var here = arena.Index(me.Column, me.Row);
            _danger.Compute(match, _profile.ChainAware);

            // 1. 逃げる
            if (_danger.IsDangerous(here))
            {
                // 安全なマスが無ければ、いちばん遅く燃えるマスへ（逃げ道が開くのを待つ）
                if (!Route(match, me, _danger, here, Purpose.Shelter) && !Route(match, me, _danger, here, Purpose.Linger)) { _path.Clear(); }
                return false;
            }

            // 2. 置く。見積もりで逃げ道が見つかっても、本番の移動で再生して逃げ切れなければ置かず、しばらくその場所を外す
            ForgetStaleSpots(match);
            if (match.CheckPlace(Seat) == PlaceVerdict.None && !_noEscape.Contains(here) && WorthBombing(match, me) && _random.Chance(_profile.BombChance))
            {
                _what.Compute(match, _profile.ChainAware, here, me.Range);
                if (Route(match, me, _what, here, Purpose.Shelter, bombedStart: true))
                {
                    if (SurvivesBombing(match, _path)) { return true; }
                    RejectedByReplay++;
                    _noEscape.Add(here);
                    _path.Clear();
                }
            }

            // 3. 近づく。置く位置を目指すなら、そこに置いて逃げられるかを先に確かめ、逃げられない位置はしばらく外す
            for (var attempt = 0; attempt < 4; attempt++)
            {
                if (!Route(match, me, _danger, here, Purpose.Forage)) { break; }
                var goal = Goal;
                if (!IsBombSpot(match, me, goal)) { return false; }
                if (CanEscapeAfterBombing(match, me, goal))
                {
                    // 確かめるのに道を上書きしたので、同じ道を探し直す
                    Route(match, me, _danger, here, Purpose.Forage);
                    return false;
                }

                _noEscape.Add(goal);
            }

            if (_path.Count > 0 && !RouteStillSafe(match)) { _path.Clear(); }
            return false;
        }

        /// <summary>
        /// 逃げられないとした位置を忘れる：壁・爆弾の数が変わったとき（逃げ道が開いた・塞がった）と、
        /// <see cref="NoEscapeTtl"/> Tick たったとき（爆弾の位置だけが変わった・炎が消えた・火力が伸びたなど、数では分からない変化）。
        /// </summary>
        private void ForgetStaleSpots(Match match)
        {
            if (_noEscape.Count > 0 && match.Tick - _noEscapeSince >= NoEscapeTtl)
            {
                NoEscapeExpiries++;
                _noEscape.Clear();
                _noEscapeSince = match.Tick;
            }

            if (_noEscape.Count == 0) { _noEscapeSince = match.Tick; }

            var soft = 0;
            for (var cell = 0; cell < match.Arena.CellCount; cell++)
            {
                if (match.Arena.TileAt(cell) == Tile.Soft) { soft++; }
            }

            var signature = soft + (match.Bombs.Count * 1000);
            if (signature == _boardSignature) { return; }
            _boardSignature = signature;
            _noEscape.Clear();
        }

        private bool IsBombSpot(Match match, Fighter me, int cell)
        {
            if (cell < 0 || match.Arena.VisibleItem(cell) != Item.None) { return false; }
            var (walls, rivals, near) = BlastValue(match, me, cell);
            return walls > 0 || rivals > 0 || (near > 0 && _profile.Cornering);
        }

        /// <summary>
        /// 目的地を選ぶための見積もり：そのマスに置いたとき、そこから燃える前に安全なマスへ逃げられるか（着いた時点から数える近似）。道は上書きする。
        /// 候補ごとに時刻順の予測を作ると重いので、今の盤で各爆弾を導火線どおりに走査する近似の地図を使う。
        /// 実際に置くときは、時刻順の予測と本番の移動の再生で確かめ直す（<see cref="Think"/> の 2）。
        /// </summary>
        private bool CanEscapeAfterBombing(Match match, Fighter me, int cell)
        {
            if (match.BombAt(cell) != null) { return false; }
            _what.Compute(match, chain: false, cell, me.Range);
            return Route(match, me, _what, cell, Purpose.Shelter, bombedStart: true);
        }

        private enum Purpose
        {
            /// <summary>以後ずっと燃えないマスへ。</summary>
            Shelter,

            /// <summary>アイテム・相手・壁へ。</summary>
            Forage,

            /// <summary>安全なマスが無いとき、いちばん遅く燃えるマスへ。</summary>
            Linger,
        }

        private static int StepTicks(Match match) => (Units.Tile + match.Rules.Speed - 1) / match.Rules.Speed;

        /// <summary>
        /// 今の箱の位置から、<paramref name="dir"/> の隣のマスへ中心が移るまでの Tick の見込み。
        /// 直交するずれ（通路の中心へそろえる分）と、進む向きの境界までの距離を足して速さで割る（切り上げ）。
        /// </summary>
        internal static int ExitTicks(Match match, Fighter me, Dir dir)
        {
            var speed = match.Rules.Speed;
            var cx = me.Body.X + (Units.Tile / 2);
            var cy = me.Body.Y + (Units.Tile / 2);
            var col = me.Column;
            var row = me.Row;
            int along, across;
            switch (dir)
            {
                case Dir.Right:
                    along = ((col + 1) * Units.Tile) - cx;
                    across = Math.Abs(me.Body.Y - (row * Units.Tile));
                    break;
                case Dir.Left:
                    along = cx - (col * Units.Tile) + 1;
                    across = Math.Abs(me.Body.Y - (row * Units.Tile));
                    break;
                case Dir.Up:
                    along = ((row + 1) * Units.Tile) - cy;
                    across = Math.Abs(me.Body.X - (col * Units.Tile));
                    break;
                default:
                    along = cy - (row * Units.Tile) + 1;
                    across = Math.Abs(me.Body.X - (col * Units.Tile));
                    break;
            }

            return (Math.Max(1, along) + across + speed - 1) / speed;
        }

        /// <summary>今いるマスから燃える前の安全なマスへの道があるか（テスト用。道は上書きする）。</summary>
        internal bool CanReachShelter(Match match)
        {
            var me = match.Fighters[Seat];
            _danger.Compute(match, _profile.ChainAware);
            return Route(match, me, _danger, match.Arena.Index(me.Column, me.Row), Purpose.Shelter);
        }

        /// <summary>
        /// 今のマスに置いて <paramref name="path"/> をたどったとき、本番の移動（<see cref="Match.Step"/>）で生き残るかを、
        /// 対戦の複製で置いた爆弾が爆発して炎が消えるまで再生して確かめる。ほかの人物は動かず置かないとする。
        /// </summary>
        internal bool SurvivesBombing(Match match, IReadOnlyList<int> path)
        {
            var sim = match.Clone();
            var route = new List<int>(path);
            var inputs = new FighterInput[Match.Seats];
            var steps = sim.Rules.FuseTicks + sim.Rules.FireTicks + 2;
            for (var t = 0; t < steps && !sim.IsOver; t++)
            {
                var me = sim.Fighters[Seat];
                inputs[Seat] = new FighterInput(SteerAlong(sim, me, route), t == 0);
                sim.Step(inputs);
                if (!sim.Fighters[Seat].Alive) { return false; }
            }

            return sim.Fighters[Seat].Alive;
        }

        /// <summary>
        /// 幅優先で道を探して <see cref="_path"/> に入れる。各マスの滞在の見込み（深さ × 1 マスの Tick ± 余裕）に燃えないマスだけを通る。
        /// <paramref name="bombedStart"/> なら、今のマスには仮定の爆弾があるが自分は離れるまで通れる。
        /// </summary>
        private bool Route(Match match, Fighter me, DangerMap danger, int start, Purpose purpose, bool bombedStart = false)
        {
            var arena = match.Arena;
            if (_parent.Length != arena.CellCount)
            {
                _parent = new int[arena.CellCount];
                _depth = new int[arena.CellCount];
            }

            if (_enter.Length != arena.CellCount) { _enter = new int[arena.CellCount]; }
            for (var i = 0; i < _parent.Length; i++) { _depth[i] = -1; }
            var stepTicks = StepTicks(match);
            var margin = (stepTicks / 2) + 2;
            _queue.Clear();
            _queue.Enqueue(start);
            _depth[start] = 0;
            _enter[start] = 0;
            _parent[start] = -1;
            var best = -1;
            var bestScore = int.MinValue;
            while (_queue.Count > 0)
            {
                var cell = _queue.Dequeue();
                var depth = _depth[cell];
                var arrive = _enter[cell];
                var score = Score(match, me, danger, cell, depth, arrive, purpose, bombedStart && cell == start);
                if (score > bestScore)
                {
                    bestScore = score;
                    best = cell;
                }

                if (depth >= MaxDepth) { continue; }
                for (var d = 0; d < Dirs.Count; d++)
                {
                    var dir = Dirs.At(d);
                    var c = arena.Column(cell) + Dirs.Dx(dir);
                    var r = arena.Row(cell) + Dirs.Dy(dir);
                    if (!arena.InBounds(c, r)) { continue; }
                    var next = arena.Index(c, r);
                    if (_depth[next] >= 0 || arena.TileAt(next) != Tile.Floor || match.BombAt(next) != null) { continue; }

                    // 最初のマスは今の箱の位置から抜け出す Tick を求め、抜け出すまで今のマスが燃えないこと
                    int enter;
                    if (cell == start)
                    {
                        enter = ExitTicks(match, me, dir);
                        if (danger.Overlaps(start, 1, enter + 2)) { continue; }
                    }
                    else
                    {
                        enter = _enter[cell] + stepTicks;
                    }

                    // 入ってから離れるまで（中心がこのマスにある間 ± 余裕）燃えない
                    if (danger.Overlaps(next, Math.Max(1, enter - margin), enter + stepTicks + margin)) { continue; }
                    _depth[next] = depth + 1;
                    _enter[next] = enter;
                    _parent[next] = cell;
                    _queue.Enqueue(next);
                }
            }

            if (best < 0 || bestScore <= 0) { return false; }
            _path.Clear();
            for (var cell = best; cell != start && cell >= 0; cell = _parent[cell]) { _path.Add(cell); }
            _path.Reverse();
            if (_path.Count == 0) { _path.Add(start); }
            return true;
        }

        /// <summary>マスの点数（0 以下なら目的地にしない）。近いほど高く、同点は乱数を混ぜない並び（幅優先の順）で先の方。</summary>
        private int Score(Match match, Fighter me, DangerMap danger, int cell, int depth, int arrive, Purpose purpose, bool onBomb)
        {
            if (purpose == Purpose.Linger)
            {
                if (onBomb) { return 0; }
                return Math.Min(danger.Start(cell), 100_000) * 4 - depth;
            }

            if (purpose == Purpose.Shelter)
            {
                if (onBomb || !danger.SafeFrom(cell, arrive)) { return 0; }
                return 1000 - depth;
            }

            if (danger.IsDangerous(cell)) { return 0; }
            var arena = match.Arena;
            var score = 0;
            if (arena.VisibleItem(cell) != Item.None && depth <= 8) { score = 3000; }
            else if (!_noEscape.Contains(cell))
            {
                var (walls, rivals, near) = BlastValue(match, me, cell);
                if (rivals > 0 && _profile.HuntDistance > 0 && depth <= _profile.HuntDistance) { score = 2000; }
                else if (near > 0 && _profile.Cornering && depth <= _profile.HuntDistance) { score = 1500; }
                else if (walls > 0) { score = 1000 + (walls * 10); }
            }

            if (score > 0) { return score - (depth * 20); }

            // 何も無ければ、いちばん近い相手に近づく（盤が開けた終盤に止まらない）
            var nearest = int.MaxValue;
            foreach (var other in match.Fighters)
            {
                if (other.Seat == Seat || !other.Alive) { continue; }
                nearest = Math.Min(nearest, Math.Abs(other.Column - arena.Column(cell)) + Math.Abs(other.Row - arena.Row(cell)));
            }

            return nearest == int.MaxValue ? 0 : Math.Max(1, 300 - (nearest * 10) - depth);
        }

        /// <summary>このマスに置いたときに壊せる壁の数・爆風に入る相手の数・十字の隣にいる相手の数。</summary>
        private (int Walls, int Rivals, int Near) BlastValue(Match match, Fighter me, int cell)
        {
            var arena = match.Arena;
            _scan.Clear();
            BlastScan.Scan(match, arena.Column(cell), arena.Row(cell), me.Range, _scan);
            int walls = 0, rivals = 0, near = 0;
            foreach (var hit in _scan)
            {
                if (hit.Stop == BlastProbe.Wall && !arena.IsBreaking(hit.Cell)) { walls++; }
            }

            foreach (var other in match.Fighters)
            {
                if (other.Seat == Seat || !other.Alive) { continue; }
                var oc = arena.Index(other.Column, other.Row);
                var inBlast = false;
                var beside = false;
                foreach (var hit in _scan)
                {
                    if (hit.Cell == oc) { inBlast = true; }
                    var dc = Math.Abs(arena.Column(hit.Cell) - other.Column);
                    var dr = Math.Abs(arena.Row(hit.Cell) - other.Row);
                    if (dc + dr == 1) { beside = true; }
                }

                if (inBlast) { rivals++; }
                else if (beside) { near++; }
            }

            return (walls, rivals, near);
        }

        private bool WorthBombing(Match match, Fighter me)
        {
            var (walls, rivals, near) = BlastValue(match, me, match.Arena.Index(me.Column, me.Row));
            if (rivals > 0) { return true; }
            if (near > 0 && _profile.Cornering) { return true; }
            return walls > 0 && _path.Count == 0;
        }

        /// <summary>決めた道が今の危険の地図でも通れるか（通れなければ捨てる）。</summary>
        private bool RouteStillSafe(Match match)
        {
            foreach (var cell in _path)
            {
                if (_danger.IsDangerous(cell) || match.BombAt(cell) != null || match.Arena.TileAt(cell) != Tile.Floor) { return false; }
            }

            return true;
        }

        private Dir Steer(Match match, Fighter me) => SteerAlong(match, me, _path);

        /// <summary>道の次のマスの中心へ向かう向き。中心の近く（速さ未満）に着いたマスは道から外す。</summary>
        private static Dir SteerAlong(Match match, Fighter me, List<int> path)
        {
            var speed = match.Rules.Speed;
            while (path.Count > 0)
            {
                var cell = path[0];
                var dx = (match.Arena.Column(cell) * Units.Tile) - me.Body.X;
                var dy = (match.Arena.Row(cell) * Units.Tile) - me.Body.Y;
                if (Math.Abs(dx) < speed && Math.Abs(dy) < speed)
                {
                    path.RemoveAt(0);
                    continue;
                }

                // 両方の軸がずれているなら、小さい方（通路の中心へのずれ）を先にそろえる。
                // 角の補助は閾値以下のずれしか寄せないので、考え直してマスの途中から曲がるときに壁へ押し続けない
                var horizontal = Math.Abs(dx) >= speed && Math.Abs(dy) >= speed ? Math.Abs(dx) <= Math.Abs(dy) : Math.Abs(dx) >= Math.Abs(dy);
                if (horizontal) { return dx > 0 ? Dir.Right : Dir.Left; }
                return dy > 0 ? Dir.Up : Dir.Down;
            }

            return Dir.None;
        }
    }
}
