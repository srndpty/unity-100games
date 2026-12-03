using IntGeometry;

namespace Game.Core
{
    /// <summary>
    /// 動物の個体。値を変えるのは <see cref="Ecosystem"/> だけ（setter は internal）なので、一覧をそのまま見せても試合を通さずに書き換えられない（032・042）。
    /// </summary>
    public sealed class Creature
    {
        internal Creature(int id, Animal animal, Vec2i position, int energy, int age, int lifespan)
        {
            Id = id;
            Animal = animal;
            Position = position;
            Energy = energy;
            Age = age;
            Lifespan = lifespan;
        }

        /// <summary>試合ごとに 1 から増える番号。乱数を引かずに決まり、再利用しない。</summary>
        public int Id { get; }

        public Animal Animal { get; }

        public Vec2i Position { get; internal set; }

        public int Energy { get; internal set; }

        /// <summary>年齢（Tick）。</summary>
        public int Age { get; internal set; }

        /// <summary>この個体の寿命（Tick）。年齢がこれに達すると倒れる。</summary>
        public int Lifespan { get; }

        /// <summary>繁殖の後の残りの待ち（Tick）。</summary>
        public int Cooldown { get; internal set; }

        /// <summary>倒れた・食べられた・間引かれた。その Tick の後始末で一覧から除く。</summary>
        public bool Gone { get; internal set; }

        internal Creature Clone() => new(Id, Animal, Position, Energy, Age, Lifespan) { Cooldown = Cooldown, Gone = Gone };
    }
}
