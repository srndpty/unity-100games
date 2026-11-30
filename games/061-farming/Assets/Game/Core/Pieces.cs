namespace Game.Core
{
    /// <summary>
    /// 畑の 1 マスの状態（永続化の対象）。値型なので、取り出した写しを書き換えても畑は変わらない。
    /// </summary>
    public readonly struct Plot
    {
        public const int NoCrop = -1;

        public Plot(bool tilled, bool watered, int crop, int growth, int regrow, int lastGrownDay)
        {
            Tilled = tilled;
            Watered = watered;
            Crop = crop;
            Growth = growth;
            Regrow = regrow;
            LastGrownDay = lastGrownDay;
        }

        public static Plot Empty => new(false, false, NoCrop, 0, 0, 0);

        public bool Tilled { get; }

        /// <summary>その日に水が入ったか。夜の処理で消える。</summary>
        public bool Watered { get; }

        /// <summary>作物の種類（なければ <see cref="NoCrop"/>）。</summary>
        public int Crop { get; }

        /// <summary>まいてから育った夜の数（実る日数で止まる）。</summary>
        public int Growth { get; }

        /// <summary>再収穫までに残る、育つ夜の数（0 なら実っている／再収穫しない）。</summary>
        public int Regrow { get; }

        /// <summary>最後に育った夜の日付（0 ならまだ育っていない）。同じ夜に 2 度育てない印。</summary>
        public int LastGrownDay { get; }

        public bool HasCrop => Crop != NoCrop;

        public bool IsMature(FarmRules rules) => HasCrop && Growth >= rules.Crop(Crop).GrowDays && Regrow == 0;

        internal Plot With(bool? tilled = null, bool? watered = null, int? crop = null, int? growth = null, int? regrow = null, int? lastGrownDay = null) =>
            new(tilled ?? Tilled, watered ?? Watered, crop ?? Crop, growth ?? Growth, regrow ?? Regrow, lastGrownDay ?? LastGrownDay);
    }

    public enum Tool
    {
        Hoe,
        Can,
        Seeds,
    }

    /// <summary>人物の位置と歩きの状態。</summary>
    public sealed class Farmer
    {
        public const int NoDir = -1;

        /// <summary>いるマス（歩いている途中なら行き先のマス）。</summary>
        public int X { get; internal set; }

        public int Y { get; internal set; }

        /// <summary>歩き始めたマス（描画の補間に使う）。</summary>
        public int FromX { get; internal set; }

        public int FromY { get; internal set; }

        public Dir Facing { get; internal set; } = Dir.Down;

        /// <summary>今の 1 歩の残り Tick（0 なら止まっている）。</summary>
        public int StepLeft { get; internal set; }

        /// <summary>前の Tick に押していた方向（<see cref="NoDir"/> なら押していない）。</summary>
        public int PrevHeld { get; internal set; } = NoDir;

        /// <summary>今の方向を押し続けている Tick 数（上限で止まる）。</summary>
        public int HoldTicks { get; internal set; }

        /// <summary>今の押下で歩くと決まったか（短く押しただけなら向くだけ）。</summary>
        public bool Committed { get; internal set; }

        /// <summary>歩いている途中に「使う」を押したか（1 歩が終わった Tick に使う）。</summary>
        public bool UseQueued { get; internal set; }

        public int TargetX => X + FarmMap.Dx(Facing);

        public int TargetY => Y + FarmMap.Dy(Facing);

        internal Farmer Clone() => (Farmer)MemberwiseClone();

        internal void PlaceAt(int x, int y, Dir facing)
        {
            X = x;
            Y = y;
            FromX = x;
            FromY = y;
            Facing = facing;
            StepLeft = 0;
            PrevHeld = NoDir;
            HoldTicks = 0;
            Committed = false;
            UseQueued = false;
        }
    }
}
