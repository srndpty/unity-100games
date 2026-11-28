using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    /// <summary>
    /// 危険の地図：各マスが「何 Step 後から何 Step 後まで燃えているか」（Step k の終わりに燃えていれば k を含む）。
    /// 今ある爆弾の導火線と炎から、Core と同じ爆風の走査（<see cref="BlastScan"/>）で求める。
    /// 連鎖を見る（<c>chain</c>）なら、爆風が届いた爆弾はその時刻に爆発するとして時刻の早い順に解く。
    /// 置いたと仮定する爆弾（<c>extraCell</c>）を 1 つ足せる（置いた後に逃げられるかの見積もり）。
    /// </summary>
    public sealed class DangerMap
    {
        /// <summary>危険が無いマスの開始時刻。</summary>
        public const int Never = int.MaxValue;

        private readonly List<BlastCell> _scan = new();
        private readonly List<(int Cell, int Range, int Time)> _bombs = new();
        private readonly bool[] _done = new bool[64];
        private int[] _start = Array.Empty<int>();
        private int[] _end = Array.Empty<int>();

        public int CellCount => _start.Length;

        /// <summary>燃え始める Step（危険が無ければ <see cref="Never"/>）。</summary>
        public int Start(int cell) => _start[cell];

        /// <summary>燃え終わる最後の Step。</summary>
        public int End(int cell) => _end[cell];

        public bool IsDangerous(int cell) => _start[cell] != Never;

        /// <summary>Step <paramref name="from"/>〜<paramref name="to"/>（両端を含む）のどこかで燃えているか。</summary>
        public bool Overlaps(int cell, int from, int to) => _start[cell] != Never && _start[cell] <= to && _end[cell] >= from;

        /// <summary><paramref name="from"/> 以降は燃えない（危険が無いか、それより前に燃え終わる）。</summary>
        public bool SafeFrom(int cell, int from) => _start[cell] == Never || _end[cell] < from;

        public void Compute(Match match, bool chain, int extraCell = -1, int extraRange = 0)
        {
            if (match == null) { throw new ArgumentNullException(nameof(match)); }
            var arena = match.Arena;
            if (_start.Length != arena.CellCount)
            {
                _start = new int[arena.CellCount];
                _end = new int[arena.CellCount];
            }

            for (var cell = 0; cell < arena.CellCount; cell++)
            {
                _start[cell] = Never;
                _end[cell] = 0;
                var fire = arena.Fire(cell);

                // 今の炎は Step k の終わりに fire − k が正なら燃えている
                if (fire > 1) { Mark(cell, 1, fire - 1); }
            }

            _bombs.Clear();
            foreach (var b in match.Bombs) { _bombs.Add((b.Cell, b.Range, b.Fuse)); }
            if (extraCell >= 0) { _bombs.Add((extraCell, extraRange, match.Config.FuseTicks)); }
            if (_bombs.Count > _done.Length) { throw new InvalidOperationException("爆弾が多すぎます。"); }
            Array.Clear(_done, 0, _bombs.Count);

            var field = new Field(match, extraCell);
            var fireTicks = match.Config.FireTicks;
            for (var round = 0; round < _bombs.Count; round++)
            {
                // まだ解いていない中で最も早く爆発する爆弾（同時刻は並びの順）
                var pick = -1;
                for (var i = 0; i < _bombs.Count; i++)
                {
                    if (!_done[i] && (pick < 0 || _bombs[i].Time < _bombs[pick].Time)) { pick = i; }
                }

                _done[pick] = true;
                var (cell, range, time) = _bombs[pick];
                _scan.Clear();
                BlastScan.Scan(field, arena.Column(cell), arena.Row(cell), range, _scan);
                foreach (var hit in _scan)
                {
                    Mark(hit.Cell, time, time + fireTicks - 1);
                    if (!chain || hit.Stop != BlastProbe.Bomb) { continue; }
                    for (var i = 0; i < _bombs.Count; i++)
                    {
                        if (!_done[i] && _bombs[i].Cell == hit.Cell && _bombs[i].Time > time) { _bombs[i] = (_bombs[i].Cell, _bombs[i].Range, time); }
                    }
                }
            }
        }

        private void Mark(int cell, int from, int to)
        {
            if (from < _start[cell]) { _start[cell] = from; }
            if (to > _end[cell]) { _end[cell] = to; }
        }

        /// <summary>対戦の盤に、仮定の爆弾を 1 つ足して見る。</summary>
        private readonly struct Field : IBlastField
        {
            private readonly Match _match;
            private readonly int _extra;

            public Field(Match match, int extra)
            {
                _match = match;
                _extra = extra;
            }

            public int Width => _match.Width;

            public int Height => _match.Height;

            public BlastProbe Probe(int column, int row)
            {
                if (_extra >= 0 && (row * _match.Width) + column == _extra) { return BlastProbe.Bomb; }
                return _match.Probe(column, row);
            }
        }
    }
}
