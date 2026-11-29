using IntGeometry;

namespace Game.Core
{
    /// <summary>
    /// 1 レーンの地図（固定）。72 × 12 マスの横長、点対称（青は左、赤は右）。座標は 1 マス ＝ <see cref="Cell"/> 単位の整数で y は上向き。
    /// 上下の縁が壁で、レーンの中に障害物はない。建物は円の体。
    /// </summary>
    public static class Lane
    {
        public const int Cell = 1024;
        public const int TicksPerSecond = 20;
        public const int WidthCells = 72;
        public const int HeightCells = 12;
        public const int Width = WidthCells * Cell;
        public const int Height = HeightCells * Cell;

        /// <summary>ミニオンが進むレーンの中心線の高さ。</summary>
        public const int CenterY = Height / 2;

        public static Team Other(Team t) => t == Team.Blue ? Team.Red : Team.Blue;

        /// <summary>点対称の写し（青の位置 ⇔ 赤の位置）。</summary>
        public static Vec2i Mirror(Vec2i p) => new(Width - p.X, Height - p.Y);

        /// <summary>陣営の位置：青の位置を与え、赤なら写す。</summary>
        public static Vec2i ForTeam(Team t, Vec2i bluePosition) => t == Team.Blue ? bluePosition : Mirror(bluePosition);

        /// <summary>敵の基地へ向かう x の向き（青は +1、赤は -1）。</summary>
        public static int Forward(Team t) => t == Team.Blue ? 1 : -1;

        private static Vec2i Cells(int x2, int y2) => new(x2 * Cell / 2, y2 * Cell / 2);

        /// <summary>基地の中心（青は (4, 6) マス）。</summary>
        public static Vec2i BasePosition(Team t) => ForTeam(t, Cells(8, 12));

        /// <summary>泉の中心（基地の後ろ、青は (1.5, 6) マス）。攻める側は基地の正面・上下から泉に入らずに殴れる。</summary>
        public static Vec2i FountainCenter(Team t) => ForTeam(t, Cells(3, 12));

        /// <summary>内塔（青は (16, 8) マス。レーンの中心線から外して、正面から歩いてもぶつからない）。</summary>
        public static Vec2i InnerTowerPosition(Team t) => ForTeam(t, Cells(32, 16));

        /// <summary>外塔（青は (27, 8) マス）。</summary>
        public static Vec2i OuterTowerPosition(Team t) => ForTeam(t, Cells(54, 16));

        /// <summary>英雄が生まれる・復活する位置（泉の中で基地の斜め後ろ、青は (1.5, 4.5) マス。正面へ歩くと基地の縁を回り込む）。</summary>
        public static Vec2i HeroSpawn(Team t) => ForTeam(t, Cells(3, 9));

        /// <summary>波の <paramref name="index"/> 番目のミニオンが生まれる位置（近接は前列、遠隔は後列）。</summary>
        public static Vec2i WaveSlot(Team t, MinionKind kind, int index)
        {
            // 前列は (7, 6) を中心に上下へ 0.8 マスずつ、後列は (6.4, 6) を中心に。
            var x = kind == MinionKind.Melee ? 7 * Cell : (6 * Cell) + (Cell * 2 / 5);
            var offset = ((index + 1) / 2) * (index % 2 == 1 ? 1 : -1) * (Cell * 4 / 5);
            if (kind == MinionKind.Ranged) { offset += Cell * 2 / 5; }
            return ForTeam(t, new Vec2i(x, CenterY + offset));
        }

        public static bool Inside(Vec2i p) => p.X >= 0 && p.X <= Width && p.Y >= 0 && p.Y <= Height;

        /// <summary>体が地図の中に収まるよう中心を寄せる。</summary>
        public static Vec2i Clamp(Vec2i p, int radius) =>
            new(IntMath.Clamp(p.X, radius, Width - radius), IntMath.Clamp(p.Y, radius, Height - radius));

        /// <summary>中心どうしの距離が <paramref name="reach"/> 以下か（long で比べる）。</summary>
        public static bool Within(Vec2i a, Vec2i b, long reach) => reach >= 0 && Vec2i.DistanceSquared(a, b) <= reach * reach;

        /// <summary><paramref name="from"/> から <paramref name="to"/> へ最大 <paramref name="step"/> 進む（届けばちょうど止まる）。</summary>
        public static Vec2i Toward(Vec2i from, Vec2i to, int step)
        {
            var d = to - from;
            if (d.LengthSquared <= (long)step * step) { return to; }
            return from + IntMath.Scale(d, step);
        }

        /// <summary>線分の長さの上限（<see cref="SegmentWithin"/> が long で厳密に計算できる範囲）。</summary>
        public const int MaxSegment = 16 * Cell;

        /// <summary>
        /// 点 <paramref name="p"/> が線分（<paramref name="a"/> から <paramref name="b"/>）から <paramref name="reach"/> 以内か。整数で厳密に判定する。
        /// <paramref name="along"/> は線分上の最も近い点の位置（a からの距離の 2 乗の比較に使える a・b 方向の内積、0〜長さの 2 乗）。
        /// 線分の長さは <see cref="MaxSegment"/> 以下、<paramref name="reach"/> は 4 マス以下（設定の検証で保証）。
        /// </summary>
        public static bool SegmentWithin(Vec2i a, Vec2i b, Vec2i p, int reach, out long along)
        {
            along = 0;
            var ab = b - a;
            var ap = p - a;
            var len2 = ab.LengthSquared;
            if (len2 > (long)MaxSegment * MaxSegment) { throw new System.ArgumentOutOfRangeException(nameof(b), "線分が長すぎる"); }

            // 遠い点は計算しない（以下の積が long に収まる範囲に限る）。
            var box = MaxSegment + reach;
            if (System.Math.Abs((long)ap.X) > box || System.Math.Abs((long)ap.Y) > box) { return false; }

            var r2 = (long)reach * reach;
            if (len2 == 0) { return ap.LengthSquared <= r2; }
            var dot = Vec2i.Dot(ap, ab);
            if (dot <= 0) { return ap.LengthSquared <= r2; }
            if (dot >= len2)
            {
                along = len2;
                return (p - b).LengthSquared <= r2;
            }

            along = dot;

            // 距離^2 = 外積^2 / |ab|^2。外積は 2^30 未満、外積^2 と r^2 |ab|^2 は 2^62 未満。
            var cross = ((long)ab.X * ap.Y) - ((long)ab.Y * ap.X);
            return cross * cross <= r2 * len2;
        }
    }
}
