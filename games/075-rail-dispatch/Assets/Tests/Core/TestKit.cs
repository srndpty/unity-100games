using System;
using System.Collections.Generic;
using IntGeometry;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>テストの道具：製品の路線、手で書く時刻表、進路の列を順に設定して進める運転、安全な貪欲の運転。</summary>
    internal static class TestKit
    {
        public static readonly TrackLayout Layout = StandardLayout.Create();

        /// <summary>乱れのない製品の設定。</summary>
        public static RailConfig Config()
        {
            var config = new RailConfig { EntryDelayMax = 0, DwellExtraMax = 0 };
            return config;
        }

        /// <summary>時刻表を差し替えた乱れのない設定。停車は「駅:着:発」、折り返しは末尾に R（「3:40:40R」）。</summary>
        public static RailConfig Config(params TrainSchedule[] schedules)
        {
            var config = Config();
            config.MinDwell = 0;
            config.GraceTicks = 5000;
            config.Schedules = schedules;
            return config;
        }

        public static TrainSchedule Train(string name, Side entry, int entryTime, Side exit, int exitTime, string stops)
        {
            var list = new List<ScheduledStop>();
            foreach (var item in stops.Split(' '))
            {
                var reverse = item.EndsWith('R');
                var parts = (reverse ? item.Substring(0, item.Length - 1) : item).Split(':');
                list.Add(new ScheduledStop
                {
                    Station = int.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture),
                    Arrive = int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture),
                    Depart = int.Parse(parts[2], System.Globalization.CultureInfo.InvariantCulture),
                    Reverse = reverse,
                });
            }

            return new TrainSchedule { Name = name, Entry = entry, EntryTime = entryTime, Exit = exit, ExitTime = exitTime, Stops = list.ToArray() };
        }

        /// <summary>西から入って A・B・C・D に止まり東へ出る列車（時刻は早め：遅れても動きは変わらない）。</summary>
        public static TrainSchedule Eastbound(string name, int entry = 0) =>
            Train(name, Side.West, entry, Side.East, entry + 50, $"0:{entry + 10}:{entry + 10} 1:{entry + 20}:{entry + 20} 2:{entry + 30}:{entry + 30} 3:{entry + 40}:{entry + 40}");

        /// <summary>東から入って D・C・B・A に止まり西へ出る列車。</summary>
        public static TrainSchedule Westbound(string name, int entry = 0) =>
            Train(name, Side.East, entry, Side.West, entry + 50, $"3:{entry + 10}:{entry + 10} 2:{entry + 20}:{entry + 20} 1:{entry + 30}:{entry + 30} 0:{entry + 40}:{entry + 40}");

        public static int Route(string name)
        {
            var id = Layout.FindRoute(name);
            Assert.That(id, Is.GreaterThanOrEqualTo(0), $"進路 {name} がありません。");
            return id;
        }

        public static int Signal(string name)
        {
            var id = Layout.FindSignal(name);
            Assert.That(id, Is.GreaterThanOrEqualTo(0), $"信号 {name} がありません。");
            return id;
        }

        public static int Section(string name)
        {
            var id = Layout.FindSection(name);
            Assert.That(id, Is.GreaterThanOrEqualTo(0), $"セクション {name} がありません。");
            return id;
        }

        /// <summary>列車が向かっている信号（道筋の終わり）。いなければ -1。</summary>
        public static int SignalOf(RailRun run, int train)
        {
            for (var s = 0; s < run.Layout.SignalCount; s++)
            {
                if (run.Approaching(s) == train) { return s; }
            }

            return -1;
        }

        /// <summary>
        /// 列車ごとの進路の列を、向かっている信号が始めの信号になったら順に設定しながら進める（拒否されたら次の Tick にやり直す）。
        /// <paramref name="until"/> が成り立つか、上限の Tick で止める。止まったときに条件が成り立っていれば true。
        /// </summary>
        public static bool Drive(RailRun run, IReadOnlyDictionary<int, string[]> plan, int maxTicks, Func<RailRun, bool> until)
        {
            var next = new Dictionary<int, int>();
            foreach (var train in plan.Keys) { next[train] = 0; }
            for (var tick = 0; tick < maxTicks; tick++)
            {
                if (until(run)) { return true; }
                foreach (var pair in plan)
                {
                    var index = next[pair.Key];
                    if (index >= pair.Value.Length) { continue; }
                    var route = Route(pair.Value[index]);
                    if (run.Approaching(run.Layout.RouteAt(route).From) != pair.Key) { continue; }
                    if (run.SetRoute(route).Result == RouteResult.Set) { next[pair.Key] = index + 1; }
                }

                run.Step();
                AssertInvariants(run);
            }

            return until(run);
        }

        /// <summary>
        /// 安全な貪欲の運転：向かっている信号から出る進路を番号の順に試し、設定できる最初の進路を設定する。
        /// 単線へ入る進路（終わりが単線の中間の信号）は、その先の進路のどれかが今空いているときだけ設定する。
        /// </summary>
        public static void DispatchSafely(RailRun run)
        {
            for (var t = 0; t < run.TrainCount; t++)
            {
                var signal = SignalOf(run, t);
                if (signal < 0 || run.RouteSetAt(signal) >= 0) { continue; }
                foreach (var route in run.Layout.RoutesFrom(signal))
                {
                    if (run.CheckRoute(route).Result != RouteResult.Set || !FreeBeyond(run, run.Layout.RouteAt(route))) { continue; }
                    run.SetRoute(route);
                    break;
                }
            }
        }

        /// <summary>試合を安全な貪欲の運転で終わりまで進める。</summary>
        public static void PlaySafely(RailRun run, int maxTicks = 5000)
        {
            for (var tick = 0; tick < maxTicks && run.Status == RunStatus.Running; tick++)
            {
                DispatchSafely(run);
                run.Step();
                AssertInvariants(run);
            }
        }

        /// <summary>
        /// 不変条件：持ち主の表と列車の道筋が一致し、2 つの列車の体が同じセクションに重ならない。進行の信号には設定済みの進路がある。
        /// 進路の持ち主（設定済みの進路は未進入で道筋の先にある・単線の向き・予約の始まり）は Core の <see cref="RailRun.Violations"/> で見る。
        /// </summary>
        public static void AssertInvariants(RailRun run)
        {
            var bodyOwner = new int[run.Layout.SectionCount];
            for (var s = 0; s < bodyOwner.Length; s++) { bodyOwner[s] = -1; }
            for (var t = 0; t < run.TrainCount; t++)
            {
                foreach (var part in run.TrainAt(t).Body)
                {
                    Assert.That(bodyOwner[part.Section], Is.EqualTo(-1), $"Tick {run.Tick}：セクション {run.Layout.SectionAt(part.Section).Name} に 2 つの列車がいます。");
                    bodyOwner[part.Section] = t;
                    Assert.That(run.OwnerOf(part.Section), Is.EqualTo(t), $"Tick {run.Tick}：列車 {t} の体が自分の持たないセクションにあります。");
                    Assert.That(part.From, Is.GreaterThanOrEqualTo(0));
                    Assert.That(part.To, Is.LessThanOrEqualTo(run.Layout.SectionAt(part.Section).Length));
                }
            }

            for (var s = 0; s < bodyOwner.Length; s++)
            {
                Assert.That(run.IsOccupied(s), Is.EqualTo(bodyOwner[s] >= 0), $"Tick {run.Tick}：セクション {run.Layout.SectionAt(s).Name} の占有が体と食い違います。");
            }

            for (var signal = 0; signal < run.Layout.SignalCount; signal++)
            {
                Assert.That(run.AspectOf(signal) == Aspect.Proceed, Is.EqualTo(run.RouteSetAt(signal) >= 0));
            }

            var violations = run.Violations();
            Assert.That(violations, Is.Empty, $"Tick {run.Tick}：{string.Join(" / ", violations)}");
        }

        /// <summary>進路が単線の中間の信号で終わるなら、その先の進路のどれかの全てのセクションが空いていて、反対向きの持ち主がいない。</summary>
        public static bool FreeBeyond(RailRun run, Route route)
        {
            var end = run.Layout.SignalAt(route.To);
            if (run.Layout.SectionAt(end.Section).Kind != SectionKind.Line) { return true; }
            foreach (var next in run.Layout.RoutesFrom(route.To))
            {
                var free = true;
                foreach (var section in run.Layout.RouteAt(next).Sections) { free &= run.OwnerOf(section) < 0; }
                if (free) { return true; }
            }

            return false;
        }

        public static IReadOnlyDictionary<int, string[]> Plan(params (int Train, string Routes)[] items)
        {
            var plan = new Dictionary<int, string[]>();
            foreach (var (train, routes) in items) { plan[train] = routes.Split(' '); }
            return plan;
        }

        public static Vec2i P(int x, int y) => new(x, y);
    }
}
