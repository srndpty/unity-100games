using Game.Core;
using IntGeometry;

namespace Game.Core.Tests
{
    /// <summary>乱数で両方の英雄に命令を出す（受け付けるかは問わない）。</summary>
    internal sealed class Chaos
    {
        private readonly RandomSeries _r;

        public Chaos(int seed)
        {
            _r = new RandomSeries(seed);
        }

        public int Issued { get; private set; }

        public int Accepted { get; private set; }

        public void Act(Match m)
        {
            foreach (Team t in new[] { Team.Blue, Team.Red })
            {
                if (_r.Next(6) != 0) { continue; }
                var c = Make(m, t);
                Issued++;
                if (m.Issue(t, c) == Rejection.None) { Accepted++; }
            }
        }

        private Vec2i Point(Match m, Team t)
        {
            var h = m.Hero(t);
            if (h != null && _r.Next(3) > 0) { return h.Position + new Vec2i(_r.Range(-8 * Lane.Cell, 8 * Lane.Cell), _r.Range(-4 * Lane.Cell, 4 * Lane.Cell)); }
            return new Vec2i(_r.Range(-Lane.Cell, Lane.Width + Lane.Cell), _r.Range(-Lane.Cell, Lane.Height + Lane.Cell));
        }

        private Command Make(Match m, Team t)
        {
            switch (_r.Next(10))
            {
                case 0:
                case 1:
                    return Command.Move(Point(m, t));
                case 2:
                    return Command.AttackMove(Point(m, t));
                case 3:
                    {
                        var a = m.Actors[_r.Next(m.Actors.Count)];
                        return Command.Attack(_r.Next(10) == 0 ? _r.Range(-2, 200) : a.Id);
                    }

                case 4:
                    return Command.Stop();
                case 5:
                    return Command.Buy((UpgradeKind)_r.Range(-1, 4));
                default:
                    return Command.Cast(_r.Range(-1, 4), Point(m, t));
            }
        }
    }
}
