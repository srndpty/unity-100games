using System.Collections.Generic;
using Game.Core;
using IntGeometry;

namespace Game.Core.Tests
{
    /// <summary>乱択の指示を両方の陣営に出す（不正なものも混ぜる）。シードが同じなら同じ指示の列になる。</summary>
    internal sealed class Chaos
    {
        private readonly SeededRandom _r;
        private readonly List<int> _ids = new();

        public Chaos(int seed)
        {
            _r = new SeededRandom(seed);
        }

        /// <summary>受け付けられた指示の数。</summary>
        public int Accepted { get; private set; }

        public int Rejected { get; private set; }

        public void Act(Match m)
        {
            if (m.Tick % 5 != 0) { return; }
            for (var side = 0; side < Match.Sides; side++)
            {
                for (var k = 0; k < 2; k++)
                {
                    var c = Make(m, side);
                    if (c == null) { continue; }
                    if (m.Issue(side, c) == Rejection.None) { Accepted++; }
                    else { Rejected++; }
                }
            }
        }

        private int Pick(List<int> list) => list.Count == 0 ? -1 : list[_r.Next(list.Count)];

        private List<int> Own(Match m, int side, bool workers)
        {
            _ids.Clear();
            foreach (var u in m.Units)
            {
                if (u.Side == side && (!workers || u.Kind == UnitKind.Worker)) { _ids.Add(u.Id); }
            }

            return _ids;
        }

        private List<int> Some(List<int> all)
        {
            var list = new List<int>();
            foreach (var id in all)
            {
                if (_r.Next(3) == 0) { list.Add(id); }
            }

            if (list.Count == 0 && all.Count > 0) { list.Add(all[_r.Next(all.Count)]); }
            return list;
        }

        private Vec2i RandomPoint(Match m) => new(_r.Next(m.Grid.Width * Space.Cell), _r.Next(m.Grid.Height * Space.Cell));

        private Command? Make(Match m, int side)
        {
            switch (_r.Next(12))
            {
                case 0: return Command.Move(Some(Own(m, side, false)), RandomPoint(m));
                case 1:
                    {
                        var foe = m.Buildings[_r.Next(m.Buildings.Count)];
                        return Command.AttackMove(Some(Own(m, side, false)), foe.Rect.CenterUnits);
                    }

                case 2:
                    {
                        var targets = new List<int>();
                        foreach (var u in m.Units) { targets.Add(u.Id); }
                        foreach (var b in m.Buildings) { targets.Add(b.Id); }
                        return Command.Attack(Some(Own(m, side, false)), Pick(targets));
                    }

                case 3:
                case 4:
                case 5:
                    {
                        if (m.Nodes.Count == 0) { return null; }
                        var node = m.Nodes[_r.Next(m.Nodes.Count)];
                        return Command.Gather(Some(Own(m, side, true)), node.Id);
                    }

                case 6:
                    {
                        var w = Pick(Own(m, side, true));
                        if (w < 0) { return null; }
                        var kind = _r.Next(2) == 0 ? BuildingKind.Barracks : BuildingKind.Depot;
                        var near = m.UnitById(w)!.Position;
                        return Command.Build(w, kind, Space.CellOf(near.X) + _r.Range(-4, 5), Space.CellOf(near.Y) + _r.Range(-4, 5));
                    }

                case 7:
                    {
                        var foundations = new List<int>();
                        foreach (var b in m.Buildings)
                        {
                            if (!b.Complete) { foundations.Add(b.Id); }
                        }

                        if (foundations.Count == 0) { return null; }
                        return Command.Resume(Some(Own(m, side, true)), Pick(foundations));
                    }

                case 8: return Command.Stop(Some(Own(m, side, false)));
                case 9:
                case 10:
                    {
                        var b = m.Buildings[_r.Next(m.Buildings.Count)];
                        return Command.Train(b.Id, (UnitKind)_r.Next(4));
                    }

                default:
                    {
                        var b = m.Buildings[_r.Next(m.Buildings.Count)];
                        if (_r.Next(8) == 0 && !b.Complete) { return Command.CancelFoundation(b.Id); }
                        return Command.CancelTrain(b.Id, b.Queue.Count > 0 && _r.Next(4) > 0 ? b.Queue.EntryId(_r.Next(b.Queue.Count)) : _r.Range(-1, 4));
                    }
            }
        }
    }
}
