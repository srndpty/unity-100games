using System;
using Game.App;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>既定値を決めるための測定（手で流す）。方針ごとに日ごとの体力・空腹・持ち物を出す。</summary>
    public class MeasureProbe
    {
        [Test]
        [Explicit("測定用")]
        public void PoliciesBySeed()
        {
            var config = new SurvivalConfig();
            foreach (var policy in new[] { WayfarerPolicy.Straight, WayfarerPolicy.NoFire, WayfarerPolicy.Idle })
            {
                for (var seed = 1; seed <= (policy == WayfarerPolicy.Straight ? Playability.Seeds : 2); seed++)
                {
                    var r = Playability.Play(config, seed, policy);
                    Console.WriteLine(r);
                    if (seed == 1)
                    {
                        foreach (var d in r.Days) { Console.WriteLine("  " + d); }
                    }

                    foreach (var f in r.Failures) { Console.WriteLine("  ! " + f); }
                }
            }
        }
    }
}
