using TileMotion;

namespace Game.Core
{
    /// <summary>置かれた爆弾。書き換えは <see cref="Match"/> だけが行う。</summary>
    public sealed class Bomb
    {
        internal Bomb(int id, int owner, int cell, int fuse, int range)
        {
            Id = id;
            Owner = owner;
            Cell = cell;
            Fuse = fuse;
            Range = range;
        }

        /// <summary>設置の通し番号（1 から）。導火線が同じ Tick に尽きた爆弾はこの順に爆発する。</summary>
        public int Id { get; }

        public int Owner { get; }

        public int Cell { get; }

        /// <summary>爆発までの残り Tick。</summary>
        public int Fuse { get; internal set; }

        /// <summary>火力（置いたときの値）。</summary>
        public int Range { get; }

        /// <summary>通過の印：設置したときに重なっていた人物（座席のビット）は、離れるまでこの爆弾を通れる。</summary>
        public int PassMask { get; internal set; }

        /// <summary>この Tick の連鎖の列に入ったか（2 度目に列へ入れない）。</summary>
        internal bool Queued { get; set; }

        public bool CanPass(int seat) => (PassMask & (1 << seat)) != 0;

        internal Bomb Clone() => new(Id, Owner, Cell, Fuse, Range) { PassMask = PassMask };
    }

    /// <summary>人物。位置は 1 マスと同じ大きさの箱（左下の角、1 マス = 256 単位）。</summary>
    public sealed class Fighter
    {
        internal Fighter(int seat)
        {
            Seat = seat;
        }

        public int Seat { get; }

        /// <summary>この対戦に参加しているか（テストの盤では参加しない座席がある）。</summary>
        public bool Present { get; internal set; }

        public bool Alive { get; internal set; }

        /// <summary>倒れた Tick（倒れていなければ 0）。</summary>
        public int DownTick { get; internal set; }

        public Box Body { get; internal set; }

        public Dir Facing { get; internal set; } = Dir.Down;

        /// <summary>この Tick に動いたか（描画の歩き）。</summary>
        public bool Moved { get; internal set; }

        /// <summary>歩いた距離の累計（描画の歩きの位相）。</summary>
        public int Walked { get; internal set; }

        public int Range { get; internal set; }

        public int Capacity { get; internal set; }

        /// <summary>置いていてまだ爆発していない爆弾の数。</summary>
        public int Placed { get; internal set; }

        /// <summary>いるマス（箱の中心を含むマス）の列。</summary>
        public int Column => Units.FloorDiv(Body.X + (Units.Tile / 2), Units.Tile);

        /// <summary>いるマスの行。</summary>
        public int Row => Units.FloorDiv(Body.Y + (Units.Tile / 2), Units.Tile);

        internal Fighter Clone() => (Fighter)MemberwiseClone();
    }

    /// <summary>1 Tick の 1 人の入力。</summary>
    public readonly struct FighterInput
    {
        public FighterInput(Dir move, bool bomb)
        {
            Move = move;
            Bomb = bomb;
        }

        public Dir Move { get; }

        /// <summary>この Tick に爆弾を置く（押した瞬間だけ true にするのは入力側）。</summary>
        public bool Bomb { get; }

        public static FighterInput Idle => default;
    }

    /// <summary>爆弾を置けない理由。None なら置ける。拒否は状態を変えない。</summary>
    public enum PlaceVerdict
    {
        None = 0,
        GameOver,
        Absent,
        Down,
        NoBombLeft,
        Occupied,
        Burning,
    }
}
