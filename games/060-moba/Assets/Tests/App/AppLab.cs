using Game.App;
using Game.Core;

namespace Game.App.Tests
{
    internal static class AppLab
    {
        /// <summary>CPU どうしの 1 試合を決着まで（Flow を通さずに）。</summary>
        public static Match CpuMatch(GameRules rules, CpuSettings blue, CpuSettings red, int seed, HeroKind blueHero, HeroKind redHero, int maxTicks = int.MaxValue)
        {
            var m = new Match(rules, seed, new MatchSetup { BlueHero = blueHero, RedHero = redHero });
            var b = new CpuHero(Team.Blue, blue, seed);
            var r = new CpuHero(Team.Red, red, seed);
            while (m.Status == MatchStatus.Running && m.Tick < maxTicks)
            {
                foreach (var c in b.Think(m)) { m.Issue(Team.Blue, c); }
                foreach (var c in r.Think(m)) { m.Issue(Team.Red, c); }
                m.Step();
            }

            return m;
        }

        public static MobaFlow Flow(int seed = 1, GameRules? rules = null) => new(rules ?? GameRules.Default, new CpuSettings(), seed);

        /// <summary>タイトルから英雄を選んで対戦を始める（キーで）。</summary>
        public static void Start(MobaFlow f, HeroKind hero)
        {
            f.Press(InputButton.Confirm);
            f.FlushIntents();
            while (f.MenuCursor != (int)hero)
            {
                f.Press(InputButton.Down);
                f.FlushIntents();
            }

            f.Press(InputButton.Confirm);
            f.FlushIntents();
        }

        /// <summary>操縦役で 1 試合を結果の画面まで（上限 Tick）。</summary>
        public static Pilot PlayOut(MobaFlow f, CpuSettings pilotSettings, int maxTicks = 20 * 60 * 20)
        {
            var pilot = new Pilot(pilotSettings);
            for (var i = 0; i < maxTicks && f.Screen == FlowScreen.Playing; i++)
            {
                pilot.Act(f);
                f.StepTicks(1);
            }

            return pilot;
        }
    }
}
