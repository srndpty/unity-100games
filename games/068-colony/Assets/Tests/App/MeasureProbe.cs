using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>測定（既定値を決めるときに手で流す）。方針 × シードの結果を出す。</summary>
    public sealed class MeasureProbe
    {
        [Test]
        [Explicit("測定用")]
        public void PlansAcrossSeeds()
        {
            var rules = ColonyRules.Default;
            foreach (var plan in new[] { Plans.Plan.Straight, Plans.Plan.NoField, Plans.Plan.NoStove, Plans.Plan.Nothing })
            {
                for (var seed = 1; seed <= 6; seed++)
                {
                    var r = Playability.Simulate(rules, plan, seed);
                    TestContext.WriteLine($"{r} ハッシュ {r.Hash}");
                }
            }
        }
    }
}
