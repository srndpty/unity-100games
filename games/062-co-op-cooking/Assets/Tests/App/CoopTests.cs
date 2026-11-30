using System;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>
    /// 予定表を共有しない相方との協調（P2-1・P2-2・P2-3・P2-4・P2-7・P2-8）。CPU は 2P（人と遊ぶときと同じ）、1P は別の予定表の操縦役か、台本で動く相方。
    /// 拒否や期待と違う結果が起きるのは自然なので数は問わず、止まり続けないこと・人の物に触らないことを確かめる。
    /// </summary>
    public sealed class CoopTests
    {
        /// <summary>人物が出した皿の数。</summary>
        private static int ServedBy(Shift s, int chef, int fromTick = 0)
        {
            var n = 0;
            foreach (var o in s.History)
            {
                if (o.Outcome == OrderOutcome.Served && o.Chef == chef && o.ResolvedTick >= fromTick) { n++; }
            }

            return n;
        }

        /// <summary>CPU の押下が期待どおりに進まない最も長い間（Tick）。</summary>
        private sealed class Gap
        {
            private int _last;
            private int _matched;

            public int Longest { get; private set; }

            public void Observe(Shift s, ChefBot bot)
            {
                var m = bot.Count(PressOutcome.Matched);
                if (m != _matched)
                {
                    _matched = m;
                    _last = s.Tick;
                }

                Longest = Math.Max(Longest, s.Tick - _last);
            }
        }

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        [TestCase(5)]
        public void CpuWorksWithAnIndependentPartner(int seed)
        {
            // 1P は予定表を共有しない操縦役（人と同じく CPU の予約を見ない。先に同じレシピの注文を出すこともある）
            var s = Shift.Create(new ShiftConfig(), seed);
            var partner = new ChefBot(0, new Brigade());
            var cpu = new ChefBot(1, new Brigade());
            var gap = new Gap();
            while (!s.IsOver)
            {
                var a = partner.Next(s);
                var b = cpu.Next(s);

                // CPU が判断した後の予定表（相方が出した注文は CPU の次の判断で消える）
                Assert.That(cpu.Brigade.Violation(s), Is.Null);
                s.Step(a, b);
                gap.Observe(s, cpu);
            }

            Assert.That(ServedBy(s, 1), Is.GreaterThanOrEqualTo(3), $"CPU が出した皿（得点 {s.Score}、やり直し {cpu.Replans}）");
            Assert.That(gap.Longest, Is.LessThan(1800), "CPU が 30 秒以上止まり続けない");
        }

        [Test]
        public void CpuCarriesOnWhenThePartnerStopsHalfway()
        {
            var s = Shift.Create(new ShiftConfig(), 7);
            var brigade = new Brigade();
            var partner = new ChefBot(0, brigade);
            var cpu = new ChefBot(1, brigade);
            while (!s.IsOver)
            {
                // 1P は 3000 Tick で手を止める（持っている物も台に置いた物もそのまま、通路に立ったまま）
                var a = s.Tick < 3000 ? partner.Next(s) : ChefInput.None;
                s.Step(a, cpu.Next(s));
            }

            Assert.That(ServedBy(s, 1, 3000), Is.GreaterThanOrEqualTo(4), "相方が止まった後も CPU が出し続ける");
        }

        /// <summary>1P を台本で動かす：皿にごはんを盛り、CPU の組み立ての台が空いたらそこへ置き、以後は動かない。</summary>
        [TestCase(3)]
        [TestCase(8)]
        public void CpuLeavesThePartnersPlateAloneAndMovesToAnotherCounter(int seed)
        {
            var s = Shift.Create(new ShiftConfig(), seed);
            var cpu = new ChefBot(1, new Brigade());
            var rack = -1;
            var rice = -1;
            for (var i = 0; i < s.Stations.Count; i++)
            {
                if (s.Stations[i].Kind == StationKind.PlateRack) { rack = i; }
                if (s.Stations[i].Kind == StationKind.Crate && s.Stations[i].Spot.CrateNode == s.Book.Node(DefaultMenu.Rice)) { rice = i; }
            }

            var placedAt = -1;
            var placedTick = -1;
            var gap = new Gap();
            while (!s.IsOver)
            {
                var a = ChefInput.None;
                var hand = s.Chefs[0].Hand;
                if (placedAt < 0)
                {
                    var goal = hand.IsEmpty ? rack : hand.Plate.Count == 0 ? rice : cpu.Assembly;
                    // CPU の台が空くまでは近づかずに待つ（前のマスを塞がない）
                    var free = goal >= 0 && (goal != cpu.Assembly || s.Stations[goal].Item.IsEmpty);
                    if (free)
                    {
                        a = Steering.Toward(s, 0, goal, out var facing);
                        if (facing) { a = new ChefInput(0, 0, s.CheckGrab(0) == Refusal.None, false); }
                    }
                }

                var b = cpu.Next(s);
                var station = cpu.Assembly;
                s.Step(a, b);
                if (placedAt < 0)
                {
                    foreach (var e in s.Events)
                    {
                        if (e.Kind == ShiftEventKind.Placed && e.Chef == 0)
                        {
                            placedAt = e.Station;
                            placedTick = s.Tick;
                            Assert.That(placedAt, Is.EqualTo(station), "CPU の予約した台に置いた");
                        }
                    }
                }
                else
                {
                    var item = s.Stations[placedAt].Item;
                    Assert.That(item.IsPlate && item.Plate.Count == 1 && item.Plate[0] == s.Book.Node(DefaultMenu.Rice), Is.True, $"Tick {s.Tick}：CPU は相方の皿に触らない");
                    Assert.That(cpu.Assembly, Is.Not.EqualTo(placedAt), "CPU は別の作業台へ移る");
                    gap.Observe(s, cpu);
                }
            }

            Assert.That(placedAt, Is.GreaterThanOrEqualTo(0), "台本が CPU の台に皿を置けた");
            Assert.That(ServedBy(s, 1, placedTick), Is.GreaterThanOrEqualTo(3), "置かれた後も CPU が出し続ける");
            Assert.That(gap.Longest, Is.LessThan(1800));
        }

        [TestCase(3)]
        [TestCase(8)]
        public void CpuRecoversWhenThePartnerBlocksTheOnlyWayToItsCounter(int seed)
        {
            // 1P は CPU が組み立ての台に皿を置いたら、その台の前のマス（作業台は 1 方向からしか届かない）に立ち続ける
            var s = Shift.Create(new ShiftConfig(), seed);
            var cpu = new ChefBot(1, new Brigade());
            var blocked = -1;
            var blockTick = -1;
            while (!s.IsOver)
            {
                var a = ChefInput.None;
                if (blocked < 0 && cpu.Assembly >= 0 && cpu.Mine.Count > 0 && s.Stations[cpu.Assembly].Item.IsPlate)
                {
                    blocked = cpu.Assembly;
                    blockTick = s.Tick;
                }

                if (blocked >= 0)
                {
                    var cell = Steering.ApproachCells(s.Layout, blocked)[0];
                    a = s.CellOf(0) == cell ? ChefInput.None : Steering.TowardCell(s.Chefs[0].Body, Steering.NextCellTo(s, 0, cell) ?? cell, s.ChefSpeed);
                }

                s.Step(a, cpu.Next(s));
            }

            Assert.That(blocked, Is.GreaterThanOrEqualTo(0));
            Assert.That(cpu.Replans, Is.GreaterThanOrEqualTo(1), "塞がれて進まないので計画し直す");
            Assert.That(cpu.Assembly, Is.Not.EqualTo(blocked), "別の作業台で作り直す");
            Assert.That(ServedBy(s, 1, blockTick), Is.GreaterThanOrEqualTo(3), $"塞がれた後も CPU が出し続ける（得点 {s.Score}）");
        }

        [Test]
        public void CpuWaitsWithoutPressingWhenNoCounterCanBeReserved()
        {
            // 全ての作業台が別の人の予約のとき、CPU は組み立ての台を持てず、押せない場所で押さずに待つ（台番号 -1 で止まる）
            var s = Shift.Create(new ShiftConfig(), 2);
            var brigade = new Brigade();
            foreach (var st in s.Stations)
            {
                if (st.Kind == StationKind.Counter) { Assert.That(brigade.TryReserveStation(st.Index, 0), Is.True); }
            }

            var cpu = new ChefBot(1, brigade);
            for (var i = 0; i < 600; i++) { s.Step(ChefInput.None, cpu.Next(s)); }
            Assert.That(cpu.Assembly, Is.EqualTo(-1));
            Assert.That(cpu.Failures, Is.Empty, "押せない場所で押さない");
            Assert.That(s.FoodsTrashed, Is.Zero);
        }

        [Test]
        public void TransferMovesTheOrderInTheTableOnly()
        {
            // 同じレシピの注文 2 つ：A（0）が B（1）の担当（古い方）に出したら、A の担当（新しい方）が B の担当になる
            var c = new ShiftConfig { OrderIntervalTicks = 60, MaxOrders = 6, OrderLifetimeTicks = 6000 };
            var s = Shift.Create(c, 4);
            for (var i = 0; i < 61 * 5; i++) { s.Step(ChefInput.None, ChefInput.None); }
            var recipe = s.History[0].Recipe;
            int older = -1, newer = -1;
            foreach (var o in s.History)
            {
                if (o.Recipe != recipe) { continue; }
                if (older < 0) { older = o.Id; }
                else if (newer < 0) { newer = o.Id; }
            }

            Assert.That(newer, Is.GreaterThan(older));
            var brigade = new Brigade();
            Assert.That(brigade.TryTakeOrder(older, 1), Is.True);
            Assert.That(brigade.TryTakeOrder(newer, 0), Is.True);
            brigade.Transfer(s, older, 0);
            Assert.That(brigade.OrderOf(1), Is.EqualTo(newer), "B は予定表から新しい担当を読む");
            Assert.That(brigade.OrderOf(0), Is.EqualTo(-1));
            Assert.That(brigade.Violation(s), Is.Null);

            // 渡す担当がもう待っていなければ渡さない
            var b2 = new Brigade();
            b2.TryTakeOrder(older, 1);
            b2.TryTakeOrder(newer, 0);
            for (var i = 0; i < 7000 && s.History[newer].Outcome == OrderOutcome.Pending; i++) { s.Step(ChefInput.None, ChefInput.None); }
            b2.Transfer(s, older, 0);
            Assert.That(b2.OrderOf(1), Is.EqualTo(-1));
            Assert.That(b2.OrderOf(0), Is.EqualTo(-1));
        }

        [Test]
        public void TakingASecondOrderReleasesTheFirst()
        {
            var s = Shift.Create(new ShiftConfig { OrderIntervalTicks = 60 }, 1);
            for (var i = 0; i < 130; i++) { s.Step(ChefInput.None, ChefInput.None); }
            var brigade = new Brigade();
            Assert.That(brigade.TryTakeOrder(0, 1), Is.True);
            Assert.That(brigade.TryTakeOrder(1, 1), Is.True);
            Assert.That(brigade.OrderOf(1), Is.EqualTo(1));
            Assert.That(brigade.OrderOwner(0), Is.EqualTo(-1));
            Assert.That(brigade.TryTakeOrder(1, 0), Is.False, "人の担当は取れない");
            Assert.That(brigade.Violation(s), Is.Null);
        }

        [Test]
        public void PressWithoutTheNextTickIsMissing()
        {
            // 押した次の Tick が来なかった（一時停止で入力が捨てられたなど）ときは Missing と数える
            var s = Shift.Create(new ShiftConfig(), 1);
            var cpu = new ChefBot(0, new Brigade());
            for (var i = 0; i < 2000 && cpu.Presses == 0; i++) { s.Step(cpu.Next(s), ChefInput.None); }
            Assert.That(cpu.Presses, Is.EqualTo(1));
            s.Step(ChefInput.None, ChefInput.None);
            cpu.Next(s);
            Assert.That(cpu.Count(PressOutcome.Missing), Is.EqualTo(1));
            StringAssert.Contains("Missing", cpu.Failures[0]);
        }

        [Test]
        public void CpuAlonePressesExactlyWhatItExpects()
        {
            // 邪魔の入らない CPU の押下は、出来事の種類・台・物まで全て期待どおり（照合が結果の中身まで見ている）
            var s = Shift.Create(new ShiftConfig(), 5);
            var cpu = new ChefBot(1, new Brigade());
            while (!s.IsOver) { s.Step(ChefInput.None, cpu.Next(s)); }
            cpu.Next(s);
            Assert.That(cpu.Presses, Is.GreaterThan(30));
            Assert.That(cpu.Count(PressOutcome.Matched), Is.EqualTo(cpu.Presses), string.Join(" / ", cpu.Failures));
        }
    }
}
