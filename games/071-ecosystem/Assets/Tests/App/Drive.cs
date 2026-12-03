using Game.Core;

namespace Game.App.Tests
{
    /// <summary>Flow を操縦役で動かす補助。</summary>
    internal static class Drive
    {
        public static void ToEnd(EcoFlow flow, Ranger ranger) => Playability.RunToEnd(flow, ranger);

        public static EcoFlow Start(int seed, EcoConfig? config = null)
        {
            var c = config ?? new EcoConfig();
            var flow = new EcoFlow(c, 1);
            flow.StartNew(EcoSetup.Default(c, seed));
            return flow;
        }
    }
}
