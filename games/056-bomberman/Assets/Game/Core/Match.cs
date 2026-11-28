using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using TileMotion;

namespace Game.Core
{
    /// <summary>
    /// 1 試合の進行。1 Tick の順序：
    /// 1. 入力の反映（座席の順）：爆弾の設置と移動の向き
    /// 2. 移動（角の補助を含む）と通過の印の更新
    /// 3. アイテムの取得（座席の順）
    /// 4. 炎の残り Tick を進め、燃え終わった壁を床にしてアイテムを出す
    /// 5. 導火線を進め、連鎖を解決する（<see cref="ResolveChain"/>）
    /// 6. いるマスが燃えている人物が倒れる（同じ Tick は同時）
    /// 7. 決着：生き残りが 1 人ならその人の勝ち、0 人なら引き分け。時間切れも引き分け
    /// </summary>
    public sealed class Match : IBlastField
    {
        public const int Seats = 4;

        private readonly Arena _arena;
        private readonly Fighter[] _fighters;
        private readonly List<Bomb> _bombs;
        private readonly int[] _bombAt;
        private readonly List<MatchEvent> _events = new();
        private readonly List<BlastCell> _scan = new();
        private readonly List<(Bomb Bomb, int Cause)> _queue = new();
        private readonly List<int> _burned = new();
        private readonly SeatGrid[] _grids;
        private int _nextBombId = 1;

        private Match(MatchRules rules, Arena arena, Fighter[] fighters)
        {
            Rules = rules;
            _arena = arena;
            _fighters = fighters;
            _bombs = new List<Bomb>();
            _bombAt = new int[arena.CellCount];
            Fighters = Array.AsReadOnly(_fighters);
            Bombs = _bombs.AsReadOnly();
            Events = _events.AsReadOnly();
            _grids = CreateGrids();
        }

        private Match(Match source)
        {
            Rules = source.Rules; // 変更できないので共有してよい
            _arena = source._arena.Clone();
            _fighters = new Fighter[Seats];
            for (var i = 0; i < Seats; i++) { _fighters[i] = source._fighters[i].Clone(); }
            _bombs = new List<Bomb>(source._bombs.Count);
            foreach (var b in source._bombs) { _bombs.Add(b.Clone()); }
            _bombAt = (int[])source._bombAt.Clone();
            _nextBombId = source._nextBombId;
            Tick = source.Tick;
            IsOver = source.IsOver;
            Winner = source.Winner;
            TimedOut = source.TimedOut;
            Fighters = Array.AsReadOnly(_fighters);
            Bombs = _bombs.AsReadOnly();
            Events = _events.AsReadOnly();
            _grids = CreateGrids();
        }

        /// <summary>検証済みの規則（変更できない写し）。</summary>
        public MatchRules Rules { get; }

        public Arena Arena => _arena;

        public ReadOnlyCollection<Fighter> Fighters { get; }

        /// <summary>置かれている爆弾（設置の順）。</summary>
        public ReadOnlyCollection<Bomb> Bombs { get; }

        /// <summary>直前の <see cref="Step"/> の出来事（起きた順）。</summary>
        public ReadOnlyCollection<MatchEvent> Events { get; }

        /// <summary>進めた Tick の数（最初の Step の後が 1）。</summary>
        public int Tick { get; private set; }

        public bool IsOver { get; private set; }

        /// <summary>勝者の座席。引き分け・進行中は −1。</summary>
        public int Winner { get; private set; } = -1;

        /// <summary>時間切れで終わったか。</summary>
        public bool TimedOut { get; private set; }

        public int Width => _arena.Width;

        public int Height => _arena.Height;

        public int RemainingTicks => Math.Max(0, Rules.TimeLimitTicks - Tick);

        /// <summary>標準の盤で、シードから壁とアイテムを置いて 4 人を開始マスに置く。</summary>
        public static Match Create(MatchConfig config, int seed)
        {
            var rules = Checked(config);
            var arena = Arena.Generate(rules.ToConfig(), seed);
            var fighters = new Fighter[Seats];
            for (var seat = 0; seat < Seats; seat++)
            {
                fighters[seat] = Spawn(rules, seat, Arena.SpawnColumn(arena.Width, seat), Arena.SpawnRow(arena.Height, seat));
            }

            return new Match(rules, arena, fighters);
        }

        /// <summary>
        /// 文字の地図から作る（テスト・撮影の決まった場面）。先頭の行が上。
        /// '#' 硬い壁、'+' 壊せる壁、'F' / 'B' 火力 / 爆弾数を隠した壁、'f' / 'b' 床のアイテム、'.' 床、'0'〜'3' 人物（床）。
        /// 地図に無い座席は参加しない。
        /// </summary>
        public static Match FromMap(MatchConfig config, params string[] rows)
        {
            if (rows == null || rows.Length < 3) { throw new ArgumentException("地図は 3 行以上です。", nameof(rows)); }
            var rules = Checked(config);
            var height = rows.Length;
            var width = rows[0].Length;
            var arena = new Arena(width, height);
            var fighters = new Fighter[Seats];
            for (var i = 0; i < Seats; i++) { fighters[i] = new Fighter(i); }
            for (var y = 0; y < height; y++)
            {
                if (rows[y].Length != width) { throw new ArgumentException($"地図の {y + 1} 行目の幅が違います。", nameof(rows)); }
                var row = height - 1 - y;
                for (var column = 0; column < width; column++)
                {
                    var cell = arena.Index(column, row);
                    var ch = rows[y][column];
                    switch (ch)
                    {
                        case '#': arena.SetTile(cell, Tile.Hard); break;
                        case '+': arena.SetTile(cell, Tile.Soft); break;
                        case 'F': arena.SetTile(cell, Tile.Soft); arena.SetItem(cell, Item.Fire); break;
                        case 'B': arena.SetTile(cell, Tile.Soft); arena.SetItem(cell, Item.Bomb); break;
                        case 'f': arena.SetItem(cell, Item.Fire); break;
                        case 'b': arena.SetItem(cell, Item.Bomb); break;
                        case '.': break;
                        case >= '0' and <= '3':
                            fighters[ch - '0'] = Spawn(rules, ch - '0', column, row);
                            break;
                        default: throw new ArgumentException($"地図の文字 '{ch}' は使えません。", nameof(rows));
                    }
                }
            }

            return new Match(rules, arena, fighters);
        }

        private static MatchRules Checked(MatchConfig config)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            var errors = config.Validate();
            if (errors.Count > 0) { throw new ArgumentException("設定が範囲外です: " + string.Join(" / ", errors), nameof(config)); }
            return new MatchRules(config);
        }

        private static Fighter Spawn(MatchRules config, int seat, int column, int row) => new(seat)
        {
            Present = true,
            Alive = true,
            Body = new Box(column * Units.Tile, row * Units.Tile, Units.Tile, Units.Tile),
            Range = config.InitialRange,
            Capacity = config.InitialBombs,
        };

        public Match Clone() => new(this);

        /// <summary>
        /// 場面を作るために爆弾を置く（テスト・撮影の決まった場面）。始める前（Tick 0）か予測用の複製（<see cref="Forecast"/>）だけで、置ける数の上限は見ない。
        /// 床で爆弾の無いマスに限る。重なっている人物には通過の印を付ける。
        /// </summary>
        public Bomb AddBomb(int owner, int column, int row, int fuse, int range)
        {
            if (Tick != 0 && !IsForecast) { throw new InvalidOperationException("爆弾を直接置けるのは始める前（か予測用の複製）だけです。"); }
            if (owner < 0 || owner >= Seats || !_fighters[owner].Present) { throw new ArgumentOutOfRangeException(nameof(owner)); }
            if (!_arena.InBounds(column, row)) { throw new ArgumentOutOfRangeException(nameof(column)); }
            if (fuse < 1 || range < 1) { throw new ArgumentOutOfRangeException(nameof(fuse), "導火線と火力は 1 以上です。"); }
            var cell = _arena.Index(column, row);
            if (_arena.TileAt(cell) != Tile.Floor || _bombAt[cell] != 0) { throw new ArgumentException("床で爆弾の無いマスに置きます。", nameof(column)); }
            return Put(owner, cell, fuse, range);
        }

        /// <summary>そのマスの爆弾（無ければ null）。</summary>
        public Bomb? BombAt(int cell)
        {
            var id = _bombAt[cell];
            if (id == 0) { return null; }
            foreach (var b in _bombs)
            {
                if (b.Id == id) { return b; }
            }

            return null;
        }

        /// <summary>爆風の走査から見たマス。爆弾・アイテムは連鎖の解決が終わるまで盤に残る（順序に依らない）。</summary>
        public BlastProbe Probe(int column, int row)
        {
            var cell = _arena.Index(column, row);
            switch (_arena.TileAt(cell))
            {
                case Tile.Hard: return BlastProbe.Hard;
                case Tile.Soft: return BlastProbe.Wall;
            }

            if (_bombAt[cell] != 0) { return BlastProbe.Bomb; }
            return _arena.VisibleItem(cell) != Item.None ? BlastProbe.Item : BlastProbe.Open;
        }

        /// <summary>座席 <paramref name="seat"/> の人物から見て通れないマスか（盤の外・壁・通過の印の無い爆弾）。</summary>
        public bool IsSolidFor(int seat, int column, int row)
        {
            if (!_arena.InBounds(column, row)) { return true; }
            var cell = _arena.Index(column, row);
            if (_arena.TileAt(cell) != Tile.Floor) { return true; }
            var bomb = BombAt(cell);
            return bomb != null && !bomb.CanPass(seat);
        }

        /// <summary>今この人物が爆弾を置けるか（置けないなら理由）。</summary>
        public PlaceVerdict CheckPlace(int seat)
        {
            if (IsOver) { return PlaceVerdict.GameOver; }
            var f = _fighters[seat];
            if (!f.Present) { return PlaceVerdict.Absent; }
            if (!f.Alive) { return PlaceVerdict.Down; }
            if (f.Placed >= f.Capacity) { return PlaceVerdict.NoBombLeft; }
            var cell = _arena.Index(f.Column, f.Row);
            if (_bombAt[cell] != 0) { return PlaceVerdict.Occupied; }
            return _arena.IsBurning(cell) ? PlaceVerdict.Burning : PlaceVerdict.None;
        }

        /// <summary>1 Tick 進める。<paramref name="inputs"/> は座席の順（足りない座席は入力なし）。決着の後は何もしない。</summary>
        public void Step(IReadOnlyList<FighterInput> inputs)
        {
            if (IsForecast) { throw new InvalidOperationException("予測用の複製は Step で進めません（AdvanceBoard を使う）。"); }
            _events.Clear();
            if (IsOver) { return; }
            if (inputs == null) { throw new ArgumentNullException(nameof(inputs)); }
            Tick++;

            // 1. 爆弾の設置（移動の前のいるマスに置く）
            for (var seat = 0; seat < Seats; seat++)
            {
                if (seat < inputs.Count && inputs[seat].Bomb && _fighters[seat].Alive) { Place(seat); }
            }

            // 2. 移動と通過の印
            for (var seat = 0; seat < Seats; seat++)
            {
                var f = _fighters[seat];
                f.Moved = false;
                if (!f.Alive || seat >= inputs.Count || inputs[seat].Move == Dir.None) { continue; }
                var dir = inputs[seat].Move;
                var body = f.Body;
                FighterMotion.Move(_grids[seat], ref body, dir, Rules.Speed, Rules.CornerAssist);
                var moved = Math.Abs(body.X - f.Body.X) + Math.Abs(body.Y - f.Body.Y);
                f.Facing = dir;
                f.Moved = moved > 0;
                f.Walked += moved;
                f.Body = body;
            }

            UpdatePassMasks();

            // 3. アイテムの取得
            for (var seat = 0; seat < Seats; seat++)
            {
                var f = _fighters[seat];
                if (!f.Alive) { continue; }
                var cell = _arena.Index(f.Column, f.Row);
                var item = _arena.VisibleItem(cell);
                if (item == Item.None) { continue; }
                if (item == Item.Fire) { f.Range = Math.Min(Rules.MaxRange, f.Range + 1); }
                else { f.Capacity = Math.Min(Rules.MaxBombs, f.Capacity + 1); }
                _arena.SetItem(cell, Item.None);
                _events.Add(new MatchEvent(MatchEventKind.ItemTaken, seat, cell: cell, item: item));
            }

            // 4. 炎を進める・5. 導火線と連鎖
            AdvanceFireAndFuses();

            // 6. 倒れる
            for (var seat = 0; seat < Seats; seat++)
            {
                var f = _fighters[seat];
                if (!f.Alive || !_arena.IsBurning(_arena.Index(f.Column, f.Row))) { continue; }
                f.Alive = false;
                f.DownTick = Tick;
                _events.Add(new MatchEvent(MatchEventKind.Down, seat));
            }

            // 7. 決着
            var alive = 0;
            var last = -1;
            for (var seat = 0; seat < Seats; seat++)
            {
                if (_fighters[seat].Alive) { alive++; last = seat; }
            }

            if (alive <= 1)
            {
                IsOver = true;
                Winner = alive == 1 ? last : -1;
            }
            else if (Tick >= Rules.TimeLimitTicks)
            {
                IsOver = true;
                TimedOut = true;
            }

            if (IsOver) { _events.Add(new MatchEvent(MatchEventKind.Ended, Winner)); }
        }

        /// <summary>1 Tick の 4・5（炎を進めて燃え終わった壁を床にし、導火線を進めて連鎖を解く）。予測（<see cref="AdvanceBoard"/>）と同じ処理。</summary>
        private void AdvanceFireAndFuses()
        {
            for (var cell = 0; cell < _arena.CellCount; cell++)
            {
                var fire = _arena.Fire(cell);
                if (fire <= 0) { continue; }
                _arena.SetFire(cell, fire - 1);
                if (fire - 1 == 0 && _arena.IsBreaking(cell))
                {
                    _arena.SetBreaking(cell, false);
                    _arena.SetTile(cell, Tile.Floor);
                    var item = _arena.ItemUnder(cell);
                    if (item != Item.None) { _events.Add(new MatchEvent(MatchEventKind.ItemRevealed, cell: cell, item: item)); }
                }
            }

            ResolveChain();
        }

        /// <summary>予測用の複製か（<see cref="Forecast"/>）。</summary>
        public bool IsForecast { get; private set; }

        /// <summary>
        /// 予測用の複製を作る。盤だけを Tick ごとに進め（<see cref="AdvanceBoard"/>）、爆弾をいつでも足せる（<see cref="AddBomb"/>）。
        /// 人物の入力・移動・取得・倒れる・決着は扱わないので、<see cref="Step"/> は使えない。
        /// </summary>
        public Match Forecast() => new(this) { IsForecast = true };

        /// <summary>
        /// 予測用：本番の 1 Tick の 4・5 だけを進める（炎の残り・燃え終わった壁を床にする・導火線と連鎖）。
        /// 炎や壁の跡・焼けたアイテムの跡は本番と同じ時刻に変わるので、後の爆風は消えた障害物の跡を通る。
        /// 人物は動かず倒れず、<see cref="Tick"/> と決着も変えない。
        /// </summary>
        public void AdvanceBoard()
        {
            if (!IsForecast) { throw new InvalidOperationException("盤だけを進めるのは予測用の複製（Forecast）だけです。"); }
            _events.Clear();
            AdvanceFireAndFuses();
        }

        /// <summary>盤に燃えているマスか、置かれた爆弾が残っているか（予測を続ける必要があるか）。</summary>
        public bool HasPendingBlasts
        {
            get
            {
                if (_bombs.Count > 0) { return true; }
                for (var cell = 0; cell < _arena.CellCount; cell++)
                {
                    if (_arena.IsBurning(cell)) { return true; }
                }

                return false;
            }
        }

        private void Place(int seat)
        {
            var verdict = CheckPlace(seat);
            if (verdict != PlaceVerdict.None)
            {
                _events.Add(new MatchEvent(MatchEventKind.PlaceRejected, seat, verdict: verdict));
                return;
            }

            var f = _fighters[seat];
            var bomb = Put(seat, _arena.Index(f.Column, f.Row), Rules.FuseTicks, f.Range);
            _events.Add(new MatchEvent(MatchEventKind.BombPlaced, seat, bomb.Id, bomb.Cell));
        }

        private Bomb Put(int owner, int cell, int fuse, int range)
        {
            var bomb = new Bomb(_nextBombId++, owner, cell, fuse, range);
            var cellBox = CellBox(cell);
            for (var seat = 0; seat < Seats; seat++)
            {
                var o = _fighters[seat];
                if (o.Alive && o.Body.Overlaps(cellBox)) { bomb.PassMask |= 1 << seat; }
            }

            _bombs.Add(bomb);
            _bombAt[cell] = bomb.Id;
            _fighters[owner].Placed++;
            return bomb;
        }

        private void UpdatePassMasks()
        {
            foreach (var bomb in _bombs)
            {
                if (bomb.PassMask == 0) { continue; }
                var cellBox = CellBox(bomb.Cell);
                for (var seat = 0; seat < Seats; seat++)
                {
                    var f = _fighters[seat];
                    if (bomb.CanPass(seat) && (!f.Alive || !f.Body.Overlaps(cellBox))) { bomb.PassMask &= ~(1 << seat); }
                }
            }
        }

        /// <summary>
        /// 導火線が尽きた爆弾を設置の順に FIFO の列へ入れ、先頭から 1 つずつ爆発させる。
        /// 走査で見つけた爆弾は見つけた順に末尾へ足す（列に入るのは 1 個につき 1 回）。
        /// 爆発した爆弾と消したアイテムは解決が終わるまで盤に残すので、燃えるマス・爆発する集合・壊れる壁は列の順序に依らない。
        /// 壁を壊す・アイテムを消すのは、複数の爆風が当たってもそれぞれ 1 回。
        /// </summary>
        private void ResolveChain()
        {
            _queue.Clear();
            _burned.Clear();
            foreach (var bomb in _bombs)
            {
                bomb.Fuse--;
                if (bomb.Fuse <= 0) { Enqueue(bomb, 0); }
            }

            if (_queue.Count == 0) { return; }
            for (var i = 0; i < _queue.Count; i++)
            {
                var (bomb, cause) = _queue[i];
                _fighters[bomb.Owner].Placed--;
                _events.Add(new MatchEvent(MatchEventKind.Detonated, bomb.Owner, bomb.Id, bomb.Cell, cause, i + 1));
                _scan.Clear();
                BlastScan.Scan(this, _arena.Column(bomb.Cell), _arena.Row(bomb.Cell), bomb.Range, _scan);
                foreach (var hit in _scan)
                {
                    var cell = hit.Cell;
                    _arena.SetFire(cell, Math.Max(_arena.Fire(cell), Rules.FireTicks));
                    _events.Add(new MatchEvent(MatchEventKind.Flame, bomb.Owner, bomb.Id, cell));
                    switch (hit.Stop)
                    {
                        case BlastProbe.Wall:
                            if (!_arena.IsBreaking(cell))
                            {
                                _arena.SetBreaking(cell, true);
                                _events.Add(new MatchEvent(MatchEventKind.WallBroken, bomb.Owner, bomb.Id, cell));
                            }

                            break;
                        case BlastProbe.Bomb:
                            var other = BombAt(cell);
                            if (other != null && !other.Queued) { Enqueue(other, bomb.Id); }
                            break;
                        case BlastProbe.Item:
                            if (!_burned.Contains(cell))
                            {
                                _burned.Add(cell);
                                _events.Add(new MatchEvent(MatchEventKind.ItemBurned, bomb.Owner, bomb.Id, cell, item: _arena.VisibleItem(cell)));
                            }

                            break;
                    }
                }
            }

            foreach (var (bomb, _) in _queue)
            {
                _bombAt[bomb.Cell] = 0;
                _bombs.Remove(bomb);
            }

            foreach (var cell in _burned) { _arena.SetItem(cell, Item.None); }
        }

        private void Enqueue(Bomb bomb, int cause)
        {
            bomb.Queued = true;
            _queue.Add((bomb, cause));
        }

        private Box CellBox(int cell) => new(_arena.Column(cell) * Units.Tile, _arena.Row(cell) * Units.Tile, Units.Tile, Units.Tile);

        /// <summary>順位（1 が最上位）。生き残りは 1、倒れた人は「自分より後に倒れた人と生き残りの数 + 1」。同じ Tick は同着。不参加は 0。</summary>
        public int Rank(int seat)
        {
            var f = _fighters[seat];
            if (!f.Present) { return 0; }
            if (f.Alive) { return 1; }
            var rank = 1;
            foreach (var o in _fighters)
            {
                if (o.Present && o.Seat != seat && (o.Alive || o.DownTick > f.DownTick)) { rank++; }
            }

            return rank;
        }

        /// <summary>
        /// 盤だけのハッシュ（マス・アイテム・壊れる途中・炎・爆弾）。人物と Tick は含めない。
        /// 予測（<see cref="Forecast"/>）を進めた盤と本番の盤が同じかを安く比べるのに使う。<paramref name="excludeBombId"/> の爆弾は数えない。
        /// </summary>
        public uint BoardHash(int excludeBombId = 0)
        {
            var h = StateHash.Start();
            for (var cell = 0; cell < _arena.CellCount; cell++)
            {
                h.Mix(((int)_arena.TileAt(cell) * 8) + ((int)_arena.ItemUnder(cell) * 2) + (_arena.IsBreaking(cell) ? 1 : 0));
                h.Mix(_arena.Fire(cell));
            }

            foreach (var b in _bombs)
            {
                if (b.Id == excludeBombId) { continue; }
                h.Mix(b.Cell);
                h.Mix(b.Fuse);
                h.Mix(b.Range);
            }

            return h.Value;
        }

        /// <summary>
        /// 以後の進行を決める試合の状態全てのハッシュ（規則の指紋を含む）。
        /// 描画のための <see cref="Fighter.Moved"/>・<see cref="Fighter.Walked"/> と、CPU の判断の状態（App の <c>CpuBrain</c>）は含めない。
        /// CPU の判断の状態まで含めた識別子ではない（CPU は前の Tick に動けたか（Moved）も見るので、CPU 込みの再現はシードと入力の列で確かめる）。
        /// </summary>
        public uint Hash()
        {
            var h = StateHash.Start();
            Rules.MixInto(ref h);
            h.Mix(Tick);
            h.Mix(IsOver);
            h.Mix(Winner);
            h.Mix(TimedOut);
            h.Mix(_nextBombId);
            h.Mix(_arena.Width);
            h.Mix(_arena.Height);
            for (var cell = 0; cell < _arena.CellCount; cell++)
            {
                h.Mix((int)_arena.TileAt(cell));
                h.Mix((int)_arena.ItemUnder(cell));
                h.Mix(_arena.IsBreaking(cell));
                h.Mix(_arena.Fire(cell));
            }

            h.Mix(_bombs.Count);
            foreach (var b in _bombs)
            {
                h.Mix(b.Id);
                h.Mix(b.Owner);
                h.Mix(b.Cell);
                h.Mix(b.Fuse);
                h.Mix(b.Range);
                h.Mix(b.PassMask);
            }

            foreach (var f in _fighters)
            {
                h.Mix(f.Present);
                h.Mix(f.Alive);
                h.Mix(f.DownTick);
                h.Mix(f.Body.X);
                h.Mix(f.Body.Y);
                h.Mix((int)f.Facing);
                h.Mix(f.Range);
                h.Mix(f.Capacity);
                h.Mix(f.Placed);
            }

            return h.Value;
        }

        private SeatGrid[] CreateGrids()
        {
            var grids = new SeatGrid[Seats];
            for (var seat = 0; seat < Seats; seat++) { grids[seat] = new SeatGrid(this, seat); }
            return grids;
        }

        /// <summary>1 人から見た固体の地形（tile-motion の衝突解決に渡す）。</summary>
        private sealed class SeatGrid : ISolidGrid
        {
            private readonly Match _match;
            private readonly int _seat;

            public SeatGrid(Match match, int seat)
            {
                _match = match;
                _seat = seat;
            }

            public bool IsSolid(int column, int row) => _match.IsSolidFor(_seat, column, row);
        }
    }
}
