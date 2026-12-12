namespace Game.Core
{
    public sealed class PlatformerRound
    {
        public const int CollectibleCount = 10;
        private int _collectedMask;

        public int Collected { get; private set; }
        public int Falls { get; private set; }
        public int Ticks { get; private set; }
        public bool Cleared => Collected == CollectibleCount;

        public bool HasCollected(int id) =>
            id >= 0 && id < CollectibleCount && (_collectedMask & (1 << id)) != 0;

        public bool Collect(int id)
        {
            if (Cleared || id < 0 || id >= CollectibleCount || HasCollected(id))
            {
                return false;
            }

            _collectedMask |= 1 << id;
            Collected++;
            return true;
        }

        public void Tick()
        {
            if (!Cleared && Ticks < int.MaxValue)
            {
                Ticks++;
            }
        }

        public void Fall()
        {
            if (!Cleared && Falls < int.MaxValue)
            {
                Falls++;
            }
        }
    }
}
