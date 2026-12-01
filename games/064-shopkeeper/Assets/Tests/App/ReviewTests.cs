using System.Linq;
using Game.Core;
using NUnit.Framework;
using SaveText;

namespace Game.App.Tests
{
    /// <summary>レビュー対応：全方針の照合（P2-8）・命令の記録の価格（P2-9）・セーブの日（P2-5）・試合の切り替え（P3-1〜3）・夜への時計（P3-6）・方針の検証（P3-9）。</summary>
    public sealed class ReviewTests
    {
        private static FlowSettings Quick => new() { EnterTicks = 1, LeaveTicks = 1 };

        [Test]
        public void EveryBaselineStrategyRunsAsIntended()
        {
            foreach (var s in Strategy.Baselines())
            {
                var r = Playability.Play(new ShopConfig(), 2, s);
                Assert.That(Playability.Executed(r, 2), Is.Empty, s.Name + "：" + string.Join("\n", Playability.Executed(r, 2)));
                Assert.That(r.Merchant.Sent, Is.GreaterThan(30), s.Name);
            }
        }

        [Test]
        public void ExecutedReportsFailuresAndUnverifiedClicks()
        {
            var r = Playability.Play(new ShopConfig { Days = 1 }, 2, Strategy.Fair());
            Assert.That(Playability.Executed(r, 2), Is.Empty);

            // 途中でやめた試合は「終わらない」として報告する
            var m = new Merchant();
            var flow = new ShopFlow(new ShopConfig(), new MemorySaveStore(), 2, Quick);
            flow.StartNew();
            for (int t = 0; t < 20; t++)
            {
                foreach (var i in m.Next(flow)) { flow.Enqueue(i); }
                flow.StepTicks(1);
            }

            var partial = Playability.Executed(new PlayResult(flow.Run!, m.Failures, m), 2);
            Assert.That(partial.Any(x => x.Contains("終わらない", System.StringComparison.Ordinal)), Is.True);
        }

        [Test]
        public void OfferRecordCarriesPriceVisitorDayAndSerial()
        {
            var flow = new ShopFlow(new ShopConfig { BrowseWeight = 0 }, new MemorySaveStore(), 7, Quick);
            flow.StartNew();
            flow.Enqueue(Intent.Pick(PickTarget.Buy, 0, flow.PickVersion));
            flow.Enqueue(Intent.Pick(PickTarget.Shelve, 0, flow.PickVersion));
            flow.Enqueue(Intent.Pick(PickTarget.TagUp, 0, flow.PickVersion));
            flow.Enqueue(Intent.Pick(PickTarget.Open, 0, flow.PickVersion));
            flow.FlushIntents();
            var tag = flow.Log.Single(r => r.Kind == CommandKind.SetTag);
            Assert.That(tag.Percent, Is.EqualTo(105));
            Assert.That(flow.Log.Single(r => r.Kind == CommandKind.Buy).Quantity, Is.EqualTo(1));
            for (int t = 0; t < 100 && flow.Visit != Visit.Haggling; t++) { flow.StepTicks(1); }
            var d = flow.Run!.Deal!;
            flow.Enqueue(Intent.Pick(PickTarget.OfferUp, 0, flow.PickVersion));
            flow.Enqueue(Intent.Pick(PickTarget.Offer, 0, flow.PickVersion));
            flow.FlushIntents();
            var offer = flow.Log.Last(r => r.Kind == CommandKind.Offer);
            Assert.That(offer.Price, Is.EqualTo(d.TagPrice + flow.OfferStep(d.Item)));
            Assert.That(offer.Visitor, Is.EqualTo(d.Visitor));
            Assert.That(offer.Day, Is.EqualTo(1));
            Assert.That(offer.Serial, Is.EqualTo(flow.Serial));
        }

        [Test]
        public void MerchantCatchesAnOfferAtAnotherPrice()
        {
            var flow = new ShopFlow(new ShopConfig { BrowseWeight = 0 }, new MemorySaveStore(), 7, Quick);
            flow.StartNew();
            var m = new Merchant();
            for (int t = 0; t < 2000 && !(flow.Visit == Visit.Haggling && flow.Run!.Deal!.Offers == 0 && flow.OfferPrice == flow.Run.Deal.TagPrice && !m.Pending); t++)
            {
                foreach (var i in m.Next(flow)) { flow.Enqueue(i); }
                flow.StepTicks(1);
            }

            Assert.That(flow.Visit, Is.EqualTo(Visit.Haggling));
            var intents = m.Next(flow);
            Assert.That(intents.Single().Target, Is.EqualTo(PickTarget.Offer), "相場の方針は値札の額で出す");

            // 操縦役の「値段を出す」の前に、値段を 1 段上げるクリックが割り込む：記録の値段が違うので失敗として数える
            flow.Enqueue(Intent.Pick(PickTarget.OfferUp, 0, flow.PickVersion));
            flow.Enqueue(intents[0]);
            flow.StepTicks(1);
            m.Verify(flow);
            Assert.That(m.Failures.Count, Is.EqualTo(1));
            Assert.That(m.Failures[0], Does.Contain("Offer"));
        }

        [Test]
        public void MerchantDropsExpectationsWhenTheFlowChanges()
        {
            // 別の Flow（試合の通し番号は同じ 1）へ移っても、前の Flow で送ったクリックを新しい Flow の記録で照合しない（P3-1・P3-2）
            var m = new Merchant();
            var a = new ShopFlow(new ShopConfig(), new MemorySaveStore(), 3, Quick);
            a.StartNew();
            Assert.That(m.Next(a).Count, Is.EqualTo(1));
            Assert.That(m.Pending, Is.True);
            var b = new ShopFlow(new ShopConfig(), new MemorySaveStore(), 4, Quick);
            b.StartNew();
            Assert.That(a.Serial, Is.EqualTo(b.Serial));
            for (int t = 0; t < 50; t++)
            {
                foreach (var i in m.Next(b)) { b.Enqueue(i); }
                b.StepTicks(1);
            }

            Assert.That(m.Failures, Is.Empty);
        }

        [Test]
        public void ReusedMerchantRunsCleanly()
        {
            var config = new ShopConfig();
            var m = new Merchant();
            var flow = new ShopFlow(config, new MemorySaveStore(), 2026, Quick);
            flow.StartNew();
            for (int t = 0; t < 300; t++)
            {
                foreach (var i in m.Next(flow)) { flow.Enqueue(i); }
                flow.StepTicks(1);
            }

            var again = new ShopFlow(config, new MemorySaveStore(), 2026, Quick);
            again.StartNew();
            for (int t = 0; t < Playability.MaxTicks && again.Screen != FlowScreen.Result; t++)
            {
                foreach (var i in m.Next(again)) { again.Enqueue(i); }
                again.StepTicks(1);
            }

            m.Verify(again);
            Assert.That(m.Failures, Is.Empty, "P3-3");
            Assert.That(m.Pending, Is.False);
            Assert.That(again.Run!.StateHash(), Is.EqualTo(Playability.Play(config, 2026, Strategy.Fair()).Run.StateHash()));
        }

        [Test]
        public void SaveFailureIsKeptAndThePauseKnowsTheSavedMorning()
        {
            var store = new MemorySaveStore();
            var flow = new ShopFlow(new ShopConfig(), store, 3, Quick);
            flow.StartNew();
            Assert.That(flow.SavedDay, Is.EqualTo(1));
            Assert.That(flow.SaveBehind, Is.False);

            // 2 日目の朝のセーブに失敗する
            store.WriteFailure = "書き込めません";
            var m = new Merchant();
            for (int t = 0; t < 20_000 && !(flow.Screen == FlowScreen.Morning && flow.Run!.Day == 2); t++)
            {
                foreach (var i in m.Next(flow)) { flow.Enqueue(i); }
                flow.StepTicks(1);
            }

            Assert.That(flow.Run!.Day, Is.EqualTo(2));
            Assert.That(flow.SaveFailed, Is.True);
            Assert.That(flow.SavedDay, Is.EqualTo(1), "保存領域には 1 日目の朝が残る");
            Assert.That(flow.SaveBehind, Is.True);
            flow.StepTicks(new FlowSettings().NoticeTicks + 10);
            Assert.That(flow.SaveFailed, Is.True, "案内が消えても失敗の状態は残る");

            // 3 日目の朝に書ければ戻る
            store.WriteFailure = null;
            for (int t = 0; t < 20_000 && !(flow.Screen == FlowScreen.Morning && flow.Run!.Day == 3); t++)
            {
                foreach (var i in m.Next(flow)) { flow.Enqueue(i); }
                flow.StepTicks(1);
            }

            Assert.That(flow.SaveFailed, Is.False);
            Assert.That(flow.SavedDay, Is.EqualTo(3));
            Assert.That(flow.SaveBehind, Is.False);
        }

        [Test]
        public void ClockIsHandedOverToTheNightWithoutCountingTwice()
        {
            // 客 1 人の日：売って帰る段（10 Tick）の途中から 1 秒進めると、夜に切り替わった後の時間は二重にも数えず、捨てもしない
            var config = new ShopConfig { BrowseWeight = 0, CustomersMin = 1, CustomersMax = 1 };
            var flow = new ShopFlow(config, new MemorySaveStore(), 7, new FlowSettings { EnterTicks = 1, LeaveTicks = 10, MaxTicksPerFrame = 60, NoticeTicks = 300 });
            flow.StartNew();
            flow.Enqueue(Intent.Pick(PickTarget.Buy, 0, flow.PickVersion));
            flow.Enqueue(Intent.Pick(PickTarget.Shelve, 0, flow.PickVersion));
            flow.FlushIntents();
            flow.Advance(0);
            flow.Enqueue(Intent.Pick(PickTarget.Open, 0, flow.PickVersion, 0));
            flow.Advance(0);
            flow.Advance(1.0 / 60);
            Assert.That(flow.Visit, Is.EqualTo(Visit.Haggling));
            flow.Enqueue(Intent.Pick(PickTarget.OfferDown, 0, flow.PickVersion, 1.0 / 60));
            flow.Enqueue(Intent.Pick(PickTarget.Offer, 0, flow.PickVersion, 1.0 / 60));
            flow.Enqueue(Intent.Pick(PickTarget.Offer, 0, flow.PickVersion + 1, 1.0 / 60));
            flow.Advance(1.0 / 60);
            Assert.That(flow.Visit, Is.EqualTo(Visit.Leaving));
            var notice = flow.NoticeTicks;

            flow.Advance(1.0 / 60 + 1.0);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Night));
            Assert.That(flow.NoticeTicks, Is.EqualTo(notice - 10), "夜に替わったフレームは、替わった Tick で止める");
            flow.Advance(1.0 / 60 + 1.0);
            Assert.That(flow.NoticeTicks, Is.EqualTo(notice - 60), "残りの 50 Tick は次のフレームで夜に数える（合わせて 1 秒）");
        }

        [Test]
        public void StrategiesAreValidated()
        {
            foreach (var s in Strategy.Baselines()) { Assert.That(s.Validate(), Is.Empty, s.Name); }
            Assert.That(new Strategy { Split = 101 }.Validate(), Is.Not.Empty);
            Assert.That(new Strategy { Stock = 0 }.Validate(), Is.Not.Empty);
            Assert.That(new Strategy { Tag = 45 }.Validate(), Is.Not.Empty);
            Assert.That(new Strategy { FirstOffer = 301 }.Validate(), Is.Not.Empty);
            Assert.That(() => new Merchant(new Strategy { Split = -1 }), Throws.ArgumentException);
        }

        [Test]
        public void BestSetPicksTheBestAssortmentByEnumeration()
        {
            // 全ての集合を素朴に比べ直して、選んだ集合の見込みが最大であることを確かめる
            var rules = ShopRules.Default;
            var plan = DayPlan.Create(rules, 9, 1);
            var policy = new Strategy { Assortment = Assortment.BestSet };
            var mask = Merchant.BestSet(policy, rules, plan);
            Assert.That(mask, Is.Not.EqualTo(0));
            var m = new Merchant(policy);
            var wanted = m.Wanted(rules, plan);
            Assert.That(wanted.Count, Is.LessThanOrEqualTo(ShopConfig.ShelfKinds));
            Assert.That(wanted.Aggregate(0, (acc, i) => acc | (1 << i)), Is.EqualTo(mask));
            Assert.That(m.Wanted(rules, plan), Is.SameAs(wanted), "日ごとに 1 回だけ求める");
        }
    }
}
