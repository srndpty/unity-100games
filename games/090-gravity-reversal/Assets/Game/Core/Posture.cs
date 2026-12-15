using TileMotion;

namespace Game.Core
{
    /// <summary>
    /// 重力を切り替えたときの姿勢の補正（純粋関数）。体の箱を新しい重力の向きに回し（中心は同じ）、固体と重なれば
    /// 近い位置へ押し出す。押し出しの候補は新しい重力のローカルの座標で並べるので、部屋を回しても同じ選び方になる。
    /// </summary>
    public static class Posture
    {
        /// <summary>回しただけの箱（中心を保ち、ローカルの幅・高さを新しい重力の向きに合わせる）。</summary>
        public static Box Rotated(Box body, Gravity target)
        {
            var (w, h) = GravityFrame.BodySize(target, Player.Width, Player.Height);
            var x = ((2 * body.X) + body.Width - w) / 2;
            var y = ((2 * body.Y) + body.Height - h) / 2;
            return new Box(x, y, w, h);
        }

        /// <summary>
        /// 回した箱を固体と重ならない位置に置く。ローカルの押し出し (右 a, 上 b) を |a| + |b| の小さい順、同じなら
        /// 上（b の大きい方）から、さらに同じなら左（a の小さい方）から試し、<paramref name="nudge"/> 以内に無ければ null。
        /// </summary>
        public static Box? Place(ISolidGrid grid, Box body, Gravity target, int nudge)
        {
            var rotated = Rotated(body, target);
            for (var d = 0; d <= nudge; d++)
            {
                for (var b = d; b >= -d; b--)
                {
                    var rest = d - System.Math.Abs(b);
                    for (var sign = -1; sign <= 1; sign += 2)
                    {
                        var a = sign * rest;
                        if (rest == 0 && sign > 0) { continue; }
                        var (x, y) = GravityFrame.ToWorld(target, a, b);
                        var candidate = rotated.Offset(x, y);
                        if (!SolidQuery.Overlaps(grid, candidate)) { return candidate; }
                    }
                }
            }

            return null;
        }
    }
}
