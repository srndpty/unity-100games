using System.Collections.Generic;

namespace Game.Core
{
    /// <summary>向き。爆風の走査はこの並び（上・右・下・左）で行う。</summary>
    public enum Dir
    {
        None = 0,
        Up,
        Right,
        Down,
        Left,
    }

    public static class Dirs
    {
        /// <summary>走査の順。</summary>
        public static Dir At(int index) => (Dir)(index + 1);

        public const int Count = 4;

        public static int Dx(Dir dir) => dir == Dir.Right ? 1 : dir == Dir.Left ? -1 : 0;

        public static int Dy(Dir dir) => dir == Dir.Up ? 1 : dir == Dir.Down ? -1 : 0;

        public static bool IsHorizontal(Dir dir) => dir == Dir.Left || dir == Dir.Right;
    }

    /// <summary>爆風の走査から見たマス。</summary>
    public enum BlastProbe
    {
        /// <summary>通り抜ける（床・炎・人物）。</summary>
        Open = 0,

        /// <summary>硬い壁：このマスを含めずに止まる。</summary>
        Hard,

        /// <summary>壊せる壁（壊れる途中も）：含めて止まる。</summary>
        Wall,

        /// <summary>爆弾（この Tick に爆発した物も）：含めて止まり、連鎖させる。</summary>
        Bomb,

        /// <summary>床のアイテム：含めて止まり、消す。</summary>
        Item,
    }

    /// <summary>爆風の走査が読む盤。</summary>
    public interface IBlastField
    {
        int Width { get; }

        int Height { get; }

        BlastProbe Probe(int column, int row);
    }

    /// <summary>爆風が届いた 1 マスと、そこで止まった理由（Open なら通過）。</summary>
    public readonly struct BlastCell
    {
        public BlastCell(int cell, BlastProbe stop)
        {
            Cell = cell;
            Stop = stop;
        }

        public int Cell { get; }

        public BlastProbe Stop { get; }
    }

    /// <summary>
    /// 1 個の爆弾の爆風の走査（純粋関数）。中心のマス、続いて上・右・下・左の順に 1 マスずつ火力のマス数まで進む。
    /// 盤の外と硬い壁は含めずに止まり、壊せる壁・爆弾・アイテムは含めて止まる。
    /// 対戦（<see cref="Match"/>）と CPU の危険の見積もりが同じ関数を使う。
    /// </summary>
    public static class BlastScan
    {
        public static void Scan(IBlastField field, int column, int row, int range, List<BlastCell> output)
        {
            output.Add(new BlastCell((row * field.Width) + column, BlastProbe.Open));
            for (var d = 0; d < Dirs.Count; d++)
            {
                var dir = Dirs.At(d);
                for (var k = 1; k <= range; k++)
                {
                    var c = column + (Dirs.Dx(dir) * k);
                    var r = row + (Dirs.Dy(dir) * k);
                    if (c < 0 || r < 0 || c >= field.Width || r >= field.Height) { break; }
                    var probe = field.Probe(c, r);
                    if (probe == BlastProbe.Hard) { break; }
                    output.Add(new BlastCell((r * field.Width) + c, probe));
                    if (probe != BlastProbe.Open) { break; }
                }
            }
        }
    }
}
