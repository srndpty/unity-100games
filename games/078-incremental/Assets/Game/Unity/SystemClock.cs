#nullable enable
using System;
using Game.App;

namespace Game.Unity
{
    public sealed class SystemClock : IClock
    {
        public long NowUtcSeconds => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    }
}
