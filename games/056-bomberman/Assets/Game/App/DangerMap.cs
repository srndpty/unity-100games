using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    /// <summary>
    /// 危険の地図：各マスが燃えている Step の区間の集合（Step k の終わりに燃えていれば k を含む。今の Step が 0）。
    /// 連鎖を見る（<c>chain</c>）なら、予測用の複製（<see cref="Match.Forecast"/>）を本番と同じ処理（<see cref="Match.AdvanceBoard"/>）で
    /// 1 Step ずつ進めて燃えるマスを記録する。先に爆発した爆弾・焼けたアイテム・燃え終わった壁の跡は本番と同じ時刻に消えるので、
    /// 後の爆風がその跡を通ることも、同じ Tick の連鎖の間は障害物が残ることも本番と一致する。
    /// 他の人物がこれから置く爆弾やアイテムの取得は予測しない。
    /// 連鎖を見ない（弱い CPU）なら、今の盤で各爆弾を導火線どおりに 1 つずつ走査するだけの近似にする。
    /// 予測は作った Tick を基準に持ち、次の Tick に同じ条件で求めるとき、本番の盤が予測のその時刻の盤と同じ（<see cref="Match.BoardHash"/>）なら作り直さずにずらして使う
    /// （他の人物が爆弾を置く・アイテムを取るなど、予測と違う変化があれば作り直す）。問い合わせの時刻は常に「今から何 Step 後か」。
    /// 置いたと仮定する爆弾（<c>extraCell</c>）を 1 つ足せる。次の Step に置くので、導火線は <see cref="MatchRules.FuseTicks"/> Step 目に尽きる
    /// （置いた直後の既存の爆弾は残り 149 なら 149 Step 目、残り 1 なら 1 Step 目）。
    /// </summary>
    public sealed class DangerMap
    {
        /// <summary>危険が無いマスの開始時刻。</summary>
        public const int Never = int.MaxValue;

        private readonly List<BlastCell> _scan = new();
        private readonly List<uint> _boards = new();
        private List<(int From, int To)>[] _spans = Array.Empty<List<(int From, int To)>>();
        private bool _cached;
        private int _baseTick;
        private int _offset;
        private int _keyCell;
        private int _keyRange;
        private int _extraId;
        private Match? _keyMatch;

        public int CellCount => _spans.Length;

        /// <summary>予測を作り直した回数（テスト用）。</summary>
        public int Rebuilds { get; private set; }

        /// <summary>予測した Step の数（連鎖を見る予測で、盤が静かになるまで）。</summary>
        public int Horizon { get; private set; }

        /// <summary>燃え始める最初の Step（今から。危険が無ければ <see cref="Never"/>）。</summary>
        public int Start(int cell)
        {
            foreach (var (f, t) in _spans[cell])
            {
                if (t > _offset) { return Math.Max(f, _offset + 1) - _offset; }
            }

            return Never;
        }

        /// <summary>燃え終わる最後の Step（今から。危険が無ければ 0）。</summary>
        public int End(int cell)
        {
            var spans = _spans[cell];
            return spans.Count == 0 ? 0 : Math.Max(0, spans[spans.Count - 1].To - _offset);
        }

        /// <summary>燃えている区間（今からの Step。重なる・接する区間はまとめてある。時刻の順）。</summary>
        public IReadOnlyList<(int From, int To)> Spans(int cell)
        {
            var list = new List<(int From, int To)>();
            foreach (var (f, t) in _spans[cell])
            {
                if (t > _offset) { list.Add((Math.Max(f, _offset + 1) - _offset, t - _offset)); }
            }

            return list;
        }

        public bool IsDangerous(int cell) => End(cell) > 0;

        /// <summary>Step <paramref name="from"/>〜<paramref name="to"/>（今から、両端を含む）のどこかで燃えているか。区間の間の燃えていない時間は危険にしない。</summary>
        public bool Overlaps(int cell, int from, int to)
        {
            from += _offset;
            to += _offset;
            foreach (var (f, t) in _spans[cell])
            {
                if (f <= to && t >= from) { return true; }
            }

            return false;
        }

        /// <summary><paramref name="from"/> Step 後から先は燃えない。</summary>
        public bool SafeFrom(int cell, int from) => End(cell) < from;

        public void Compute(Match match, bool chain, int extraCell = -1, int extraRange = 0)
        {
            if (match == null) { throw new ArgumentNullException(nameof(match)); }
            var arena = match.Arena;
            if (_spans.Length != arena.CellCount)
            {
                _spans = new List<(int From, int To)>[arena.CellCount];
                for (var i = 0; i < _spans.Length; i++) { _spans[i] = new List<(int From, int To)>(); }
            }

            if (chain && Reusable(match, extraCell, extraRange)) { return; }
            foreach (var s in _spans) { s.Clear(); }
            Horizon = 0;
            _baseTick = match.Tick;
            _offset = 0;
            _cached = false;
            Rebuilds++;
            if (chain) { Simulate(match, extraCell, extraRange); }
            else { Approximate(match, extraCell, extraRange); }
        }

        /// <summary>前の予測をずらして使えるか：同じ試合・同じ仮定で、本番の盤が予測のその時刻の盤と同じ。</summary>
        private bool Reusable(Match match, int extraCell, int extraRange)
        {
            if (!_cached || _keyMatch != match || _keyCell != extraCell || _keyRange != extraRange) { return false; }
            var k = match.Tick - _baseTick;
            // 仮定の爆弾は「今置く」予測なので、ずらすと導火線が短くなる。同じ Tick の中でだけ使い回す
            if (k < 0 || (extraCell >= 0 && k != 0)) { return false; }
            if (match.BoardHash() != _boards[Math.Min(k, _boards.Count - 1)]) { return false; }
            _offset = k;
            return true;
        }

        /// <summary>予測用の複製を、爆弾と炎が無くなるまで本番と同じ処理で進める。</summary>
        private void Simulate(Match match, int extraCell, int extraRange)
        {
            var forecast = match.Forecast();
            _extraId = 0;
            if (extraCell >= 0)
            {
                var owner = 0;
                while (!forecast.Fighters[owner].Present) { owner++; }
                _extraId = forecast.AddBomb(owner, forecast.Arena.Column(extraCell), forecast.Arena.Row(extraCell), match.Rules.FuseTicks, extraRange).Id;
            }

            // 本番の盤と比べる予測の盤のハッシュ（仮定の爆弾は本番に無いので数えない）
            _boards.Clear();
            _boards.Add(forecast.BoardHash(_extraId));

            // 導火線の最長 + 炎の長さで必ず静かになる（連鎖は早めるだけ）。念のための上限
            var limit = match.Rules.FuseTicks + match.Rules.FireTicks + 2;
            foreach (var b in forecast.Bombs) { limit = Math.Max(limit, b.Fuse + match.Rules.FireTicks + 2); }
            var arena = forecast.Arena;
            for (var step = 1; step <= limit && forecast.HasPendingBlasts; step++)
            {
                forecast.AdvanceBoard();
                Horizon = step;
                _boards.Add(forecast.BoardHash(_extraId));
                for (var cell = 0; cell < arena.CellCount; cell++)
                {
                    if (arena.IsBurning(cell)) { Mark(cell, step, step); }
                }
            }

            _cached = true;
            _keyMatch = match;
            _keyCell = extraCell;
            _keyRange = extraRange;
        }

        /// <summary>連鎖を見ない近似：今の炎と、今の盤で各爆弾を導火線どおりに 1 つずつ走査した爆風。</summary>
        private void Approximate(Match match, int extraCell, int extraRange)
        {
            var arena = match.Arena;
            var fireTicks = match.Rules.FireTicks;
            for (var cell = 0; cell < arena.CellCount; cell++)
            {
                var fire = arena.Fire(cell);

                // 今の炎は Step k の終わりに fire − k が正なら燃えている
                if (fire > 1) { Mark(cell, 1, fire - 1); }
            }

            var field = new Field(match, extraCell);
            foreach (var b in match.Bombs) { MarkBlast(field, arena, b.Cell, b.Range, b.Fuse, fireTicks); }
            if (extraCell >= 0) { MarkBlast(field, arena, extraCell, extraRange, match.Rules.FuseTicks, fireTicks); }
        }

        private void MarkBlast(IBlastField field, Arena arena, int cell, int range, int time, int fireTicks)
        {
            _scan.Clear();
            BlastScan.Scan(field, arena.Column(cell), arena.Row(cell), range, _scan);
            foreach (var hit in _scan) { Mark(hit.Cell, time, time + fireTicks - 1); }
        }

        /// <summary>区間を足す。重なる・接する区間はまとめ、時刻の順に保つ。</summary>
        private void Mark(int cell, int from, int to)
        {
            var spans = _spans[cell];
            var i = 0;
            while (i < spans.Count && spans[i].To < from - 1) { i++; }
            while (i < spans.Count && spans[i].From <= to + 1)
            {
                from = Math.Min(from, spans[i].From);
                to = Math.Max(to, spans[i].To);
                spans.RemoveAt(i);
            }

            spans.Insert(i, (from, to));
        }

        /// <summary>対戦の盤に、仮定の爆弾を 1 つ足して見る（連鎖を見ない近似で使う）。</summary>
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
