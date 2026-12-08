using System;

namespace Game.App
{
    /// <summary>現在時刻（UTC Unix 秒）の供給口。テストと証跡撮影では FakeClock を注入する。</summary>
    public interface IClock
    {
        long NowUtcSeconds { get; }
    }

    public sealed class FakeClock : IClock
    {
        public FakeClock(long initialUtcSeconds)
        {
            if (initialUtcSeconds < 0) { throw new ArgumentOutOfRangeException(nameof(initialUtcSeconds)); }
            NowUtcSeconds = initialUtcSeconds;
        }

        public long NowUtcSeconds { get; private set; }

        public void Set(long utcSeconds)
        {
            if (utcSeconds < 0) { throw new ArgumentOutOfRangeException(nameof(utcSeconds)); }
            NowUtcSeconds = utcSeconds;
        }

        public void Advance(long seconds)
        {
            if (seconds < 0) { throw new ArgumentOutOfRangeException(nameof(seconds)); }
            NowUtcSeconds += seconds;
        }

        public void Rewind(long seconds)
        {
            if (seconds < 0) { throw new ArgumentOutOfRangeException(nameof(seconds)); }
            NowUtcSeconds = Math.Max(0, NowUtcSeconds - seconds);
        }
    }
}
