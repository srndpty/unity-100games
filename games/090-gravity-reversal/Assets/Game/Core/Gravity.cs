using System;
using TileMotion;

namespace Game.Core
{
    /// <summary>
    /// 世界の座標での重力の向き。番号を 1 増やすと、重力の向きが反時計回りに 90 度回る
    /// （下 → 右 → 上 → 左）。カメラの z 軸の回転は <c>番号 × 90</c> 度で、重力がいつも画面の下になる。
    /// </summary>
    public enum Gravity
    {
        Down = 0,
        Right = 1,
        Up = 2,
        Left = 3,
    }

    /// <summary>重力の切り替えの指定。画面（＝重力から見たローカルの座標）での向き。</summary>
    public enum Turn
    {
        None = 0,

        /// <summary>画面の上へ（反転）。</summary>
        Up,

        /// <summary>画面の左へ。</summary>
        Left,

        /// <summary>画面の右へ。</summary>
        Right,
    }

    /// <summary>
    /// 重力から見たローカルの座標系。世界 ↔ ローカルの変換はここだけで行う（Core の移動・接地・ジャンプ、
    /// App の入力、Unity のカメラと体の向きが全てこの表を読む）。
    /// ローカルの「右」は、重力の向き（下）を反時計回りに 90 度回した向き。ローカルの「上」は重力の反対。
    /// </summary>
    public static class GravityFrame
    {
        public const int Count = 4;

        /// <summary>重力の向き（ローカルの下）の世界の単位ベクトル。</summary>
        public static (int X, int Y) Down(Gravity gravity)
        {
            return gravity switch
            {
                Gravity.Down => (0, -1),
                Gravity.Right => (1, 0),
                Gravity.Up => (0, 1),
                Gravity.Left => (-1, 0),
                _ => throw new ArgumentOutOfRangeException(nameof(gravity), gravity, null),
            };
        }

        /// <summary>ローカルの右の世界の単位ベクトル（下を反時計回りに 90 度）。</summary>
        public static (int X, int Y) Right(Gravity gravity)
        {
            var (x, y) = Down(gravity);
            return (-y, x);
        }

        /// <summary>ローカルの上の世界の単位ベクトル。</summary>
        public static (int X, int Y) Up(Gravity gravity)
        {
            var (x, y) = Down(gravity);
            return (-x, -y);
        }

        /// <summary>重力が左右なら true（ローカルの横が世界の縦になる）。</summary>
        public static bool IsSideways(Gravity gravity) => ((int)gravity & 1) == 1;

        /// <summary>ローカルの (右, 上) の量を世界の (x, y) に写す。</summary>
        public static (int X, int Y) ToWorld(Gravity gravity, int right, int up)
        {
            var r = Right(gravity);
            var u = Up(gravity);
            return ((r.X * right) + (u.X * up), (r.Y * right) + (u.Y * up));
        }

        /// <summary>世界の (x, y) の量をローカルの (右, 上) に写す。</summary>
        public static (int Right, int Up) ToLocal(Gravity gravity, int x, int y)
        {
            var r = Right(gravity);
            var u = Up(gravity);
            return ((r.X * x) + (r.Y * y), (u.X * x) + (u.Y * y));
        }

        /// <summary>今の重力から見た画面の向きの指定を、世界の重力の向きに直す。<see cref="Turn.None"/> は今のまま。</summary>
        public static Gravity Apply(Gravity current, Turn turn)
        {
            var step = turn switch
            {
                Turn.None => 0,
                Turn.Right => 1,
                Turn.Up => 2,
                Turn.Left => 3,
                _ => throw new ArgumentOutOfRangeException(nameof(turn), turn, null),
            };
            return Rotate(current, step);
        }

        /// <summary>重力の向きを反時計回りに <paramref name="quarters"/> × 90 度回す。</summary>
        public static Gravity Rotate(Gravity gravity, int quarters) => (Gravity)((((int)gravity + quarters) % Count + Count) % Count);

        /// <summary>カメラの z 軸の回転（度、反時計回り）。この角度で重力が画面の下になる。</summary>
        public static int CameraDegrees(Gravity gravity) => (int)gravity * 90;

        /// <summary>体の世界の箱の大きさ。ローカルの幅・高さを、重力が左右なら入れ替える。</summary>
        public static (int Width, int Height) BodySize(Gravity gravity, int localWidth, int localHeight) =>
            IsSideways(gravity) ? (localHeight, localWidth) : (localWidth, localHeight);

        /// <summary>
        /// 体の箱を、マス <paramref name="column"/>・<paramref name="row"/> の重力の側の面に足を着け、横は中央にして置く。
        /// </summary>
        public static Box PlaceInTile(Gravity gravity, int column, int row, int localWidth, int localHeight)
        {
            var (w, h) = BodySize(gravity, localWidth, localHeight);
            var left = column * Units.Tile;
            var bottom = row * Units.Tile;
            return gravity switch
            {
                Gravity.Down => new Box(left + ((Units.Tile - w) / 2), bottom, w, h),
                Gravity.Up => new Box(left + ((Units.Tile - w) / 2), bottom + Units.Tile - h, w, h),
                Gravity.Right => new Box(left + Units.Tile - w, bottom + ((Units.Tile - h) / 2), w, h),
                Gravity.Left => new Box(left, bottom + ((Units.Tile - h) / 2), w, h),
                _ => throw new ArgumentOutOfRangeException(nameof(gravity), gravity, null),
            };
        }

        /// <summary>
        /// 箱を、正方形の領域（一辺 <paramref name="size"/>）の中心のまわりに反時計回りに 90 度回す。
        /// 部屋を回した地図との照合（操作の一貫性のテスト）に使う。
        /// </summary>
        public static Box RotateInSquare(Box box, int size) => new(size - box.Top, box.Left, box.Height, box.Width);
    }
}
