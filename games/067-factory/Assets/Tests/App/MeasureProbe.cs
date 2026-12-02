using System;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>既定値の測定（手で走らせる）。配置ごとの決着の Tick とボトルネックを出す。</summary>
    public sealed class MeasureProbe
    {
        [Test]
        [Explicit("測定")]
        public void PlansOnDefaultRules()
        {
            foreach (var plan in Blueprints.All)
            {
                TestContext.Progress.WriteLine(Playability.Simulate(FactoryRules.Default, plan).ToString());
            }

            foreach (var e in Playability.Check(new FactoryConfig())) { TestContext.Progress.WriteLine("検証：" + e); }
        }
    }
}
