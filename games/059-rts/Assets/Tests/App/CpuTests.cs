using System.Linq;
using Game.App;
using Game.Core;
using IntGeometry;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>CPU と操縦役：経済を整え、攻め、決着させる。座席に偏らない。</summary>
    public sealed class CpuTests
    {
        [Test]
        public void CpuBuildsAnArmyAndDestroysAnIdleOpponent()
        {
            var m = Match.Create(AppLab.Rules, 3);
            var cpu = new CpuPlayer(1, new CpuSettings(), 3);
            var rejected = 0;
            var sawBarracks = false;
            var sawDepot = false;
            while (!m.IsOver && m.Tick < 36000)
            {
                foreach (var c in cpu.Think(m))
                {
                    var r = m.Issue(1, c);
                    cpu.Report(c, r);
                    if (r != Rejection.None) { rejected++; }
                }

                m.Step();
                sawBarracks |= m.Buildings.Any(b => b.Side == 1 && b.Kind == BuildingKind.Barracks && b.Complete);
                sawDepot |= m.Buildings.Any(b => b.Side == 1 && b.Kind == BuildingKind.Depot && b.Complete);
            }

            Assert.That(m.IsOver, Is.True, "30 分以内に決着");
            Assert.That(m.Winner, Is.EqualTo(1));
            Assert.That(sawBarracks && sawDepot, Is.True);
            Assert.That(cpu.Waves, Is.GreaterThanOrEqualTo(1));
            Assert.That(m.Tick, Is.GreaterThanOrEqualTo(new CpuSettings().FirstAttackTicks), "最初の攻撃の時刻より前には攻めない");
            Assert.That(rejected, Is.Zero, "CPU は受け付けられる指示だけを出す");
        }

        [Test]
        public void CpuDuelsEndAndStayConsistent([Values(1, 2)] int seed)
        {
            var violations = 0;
            var (m, a, b, rejected) = AppLab.CpuDuel(seed, 36000, each: x =>
            {
                for (var s = 0; s < Match.Sides; s++)
                {
                    var t = x.TreasuryOf(s);
                    if (t.Ore < 0 || t.Wood < 0 || !t.Balanced) { violations++; }
                }

                foreach (var u in x.Units)
                {
                    if (!x.Grid.Passable(Space.CellOf(u.Position.X), Space.CellOf(u.Position.Y))) { violations++; }
                }
            });
            Assert.That(m.IsOver, Is.True);
            Assert.That(violations, Is.Zero);
            Assert.That(rejected, Is.Zero);
            Assert.That(a.Waves + b.Waves, Is.GreaterThan(0));
        }

        /// <summary>点対称の面で同じ CPU どうしなら、最初の数分は 2 つの陣営が回した形のまま進む（同点の決め方が陣営に依らない）。</summary>
        [Test]
        public void EarlyGameIsPointSymmetric()
        {
            var calm = new CpuSettings { FirstAttackTicks = 72000 };
            var w = 40 * Space.Cell;
            var h = 22 * Space.Cell;
            string Key(Unit u, bool mirror) => $"{u.Kind}:{(mirror ? w - u.Position.X : u.Position.X)},{(mirror ? h - u.Position.Y : u.Position.Y)}:{u.Phase}:{u.CarryAmount}";
            var asymmetric = -1;
            AppLab.CpuDuel(1, 2000, calm, calm, m =>
            {
                if (asymmetric >= 0) { return; }
                var a = m.Units.Where(u => u.Side == 0).Select(u => Key(u, false)).OrderBy(x => x, System.StringComparer.Ordinal);
                var b = m.Units.Where(u => u.Side == 1).Select(u => Key(u, true)).OrderBy(x => x, System.StringComparer.Ordinal);
                if (!a.SequenceEqual(b) || m.TreasuryOf(0).Ore != m.TreasuryOf(1).Ore || m.TreasuryOf(0).Wood != m.TreasuryOf(1).Wood) { asymmetric = m.Tick; }
            });
            Assert.That(asymmetric, Is.EqualTo(-1), $"Tick {asymmetric} で回した形から外れた");
        }

        [Test]
        public void SettingsValidation()
        {
            Assert.That(new CpuSettings().Validate(), Is.Empty);
            Assert.That(new CpuSettings { FirstWave = 30, MaxWave = 10 }.Validate(), Is.Not.Empty);
            Assert.That(new CpuSettings { ThinkTicks = 0 }.Validate(), Is.Not.Empty);
            Assert.Throws<System.ArgumentException>(() => _ = new CpuPlayer(0, new CpuSettings { WoodPercent = 101 }, 1));
        }

        [Test]
        public void ThePilotDestroysTheCpuBaseThroughRealInputs()
        {
            var (flow, pilot) = AppLab.PilotGame(5, 30000);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result), "決着して結果の画面");
            Assert.That(flow.Outcome, Is.EqualTo(Outcome.Win));
            Assert.That(pilot.Done, Is.GreaterThan(30));
            Assert.That(pilot.Mismatched, Is.Zero, "届いた入力は頭の指示と同じ内容で実行される");
            Assert.That(pilot.Expired, Is.LessThanOrEqualTo(pilot.Done / 10), "入力に変える途中で失効する指示は少ない");
            Assert.That(flow.Stats[0].Razed, Is.GreaterThanOrEqualTo(1));
        }

        /// <summary>撮影台本の流れ（シード 1、攻撃を遅らせた操縦役）：CPU が先に攻めてきて、操縦役が最後に勝つ。</summary>
        [Test]
        public void TheCaptureTimelineHasACpuAttackAndAWin()
        {
            var flow = new RtsFlow(AppLab.Rules, new CpuSettings(), 1, AppLab.Flow());
            var pilot = new Pilot(Pilot.PatientBrain());
            flow.Press(InputButton.Confirm);
            flow.StepTicks(0);
            var cpuAttackedFirst = false;
            for (var t = 0; t < 40000 && flow.Screen == FlowScreen.Playing; t++)
            {
                pilot.Drive(flow, flow.Enqueue);
                flow.StepTicks(1);
                if (flow.Cpu!.Waves > 0 && flow.Match!.Tick < 4800) { cpuAttackedFirst = true; }
            }

            Assert.That(cpuAttackedFirst, Is.True, "CPU の攻撃が操縦役の攻撃より先");
            Assert.That(flow.Outcome, Is.EqualTo(Outcome.Win));
        }

        [Test]
        public void TheSameSeedReplaysTheSameMatch()
        {
            var (f1, _) = AppLab.PilotGame(9, 4000);
            var (f2, _) = AppLab.PilotGame(9, 4000);
            Assert.That(f1.Match!.Hash(), Is.EqualTo(f2.Match!.Hash()));
        }
    }
}
