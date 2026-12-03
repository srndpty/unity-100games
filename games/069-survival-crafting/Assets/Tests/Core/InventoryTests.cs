using Game.Core;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>所持品の取引：加える順・取り除く順・重ね上限・満杯・枠の増加・失敗で何も変えない。</summary>
    public class InventoryTests
    {
        private static SurvivalRules Rules() => SurvivalRules.Create(Lab.Config());

        [Test]
        public void AddFillsSameItemSlotsThenEmptySlotsInOrder()
        {
            var rules = Rules();
            var inv = new Inventory(rules.Slots);
            var limit = rules.StackLimit(ItemKind.Twig);
            Assert.That(inv.TryApply(new Transaction().Add(ItemKind.Grass, 1), rules), Is.EqualTo(Reject.None));
            Assert.That(inv.TryApply(new Transaction().Add(ItemKind.Twig, limit - 1), rules), Is.EqualTo(Reject.None));
            Assert.That(inv.TryApply(new Transaction().Add(ItemKind.Twig, 3), rules), Is.EqualTo(Reject.None));
            Assert.That(inv.ItemAt(0), Is.EqualTo(ItemKind.Grass));
            Assert.That(inv.ItemAt(1), Is.EqualTo(ItemKind.Twig));
            Assert.That(inv.CountAt(1), Is.EqualTo(limit));
            Assert.That(inv.ItemAt(2), Is.EqualTo(ItemKind.Twig));
            Assert.That(inv.CountAt(2), Is.EqualTo(2));
            Assert.That(inv.Total(ItemKind.Twig), Is.EqualTo(limit + 2));
        }

        [Test]
        public void RemoveTakesFromSmallestStackFirst()
        {
            var rules = Rules();
            var inv = new Inventory(rules.Slots);
            var limit = rules.StackLimit(ItemKind.Twig);
            inv.TryApply(new Transaction().Add(ItemKind.Twig, limit + 3), rules);
            Assert.That(inv.TryApply(new Transaction().Remove(ItemKind.Twig, 3), rules), Is.EqualTo(Reject.None));
            Assert.That(inv.ItemAt(1), Is.EqualTo(ItemKind.None), "3 個の枠が先に空く");
            Assert.That(inv.CountAt(0), Is.EqualTo(limit));
        }

        [Test]
        public void RemoveFromNamedSlotUsesOnlyThatSlot()
        {
            var rules = Rules();
            var inv = new Inventory(rules.Slots);
            var limit = rules.StackLimit(ItemKind.Berry);
            inv.TryApply(new Transaction().Add(ItemKind.Berry, limit + 1), rules);
            Assert.That(inv.TryApply(new Transaction().Remove(ItemKind.Berry, 1, 0), rules), Is.EqualTo(Reject.None));
            Assert.That(inv.CountAt(0), Is.EqualTo(limit - 1));
            Assert.That(inv.CountAt(1), Is.EqualTo(1));
            Assert.That(inv.TryApply(new Transaction().Remove(ItemKind.Berry, 2, 1), rules), Is.EqualTo(Reject.MissingInput));
            Assert.That(inv.TryApply(new Transaction().Remove(ItemKind.Twig, 1, 1), rules), Is.EqualTo(Reject.MissingInput));
        }

        [Test]
        public void StackLimitExactFitsAndOneMoreNeedsAnotherSlot()
        {
            var rules = Rules();
            var inv = new Inventory(4);
            var limit = rules.StackLimit(ItemKind.Stone);
            Assert.That(inv.TryApply(new Transaction().Add(ItemKind.Stone, limit * 4), rules), Is.EqualTo(Reject.None));
            Assert.That(inv.FreeSlots, Is.EqualTo(0));
            var version = inv.Version;
            Assert.That(inv.TryApply(new Transaction().Add(ItemKind.Stone, 1), rules), Is.EqualTo(Reject.NoSpace));
            Assert.That(inv.Version, Is.EqualTo(version));
            Assert.That(inv.Total(ItemKind.Stone), Is.EqualTo(limit * 4));
        }

        [Test]
        public void FailedTransactionChangesNothingEvenAfterPartialProgress()
        {
            var rules = Rules();
            var inv = new Inventory(4);
            inv.TryApply(new Transaction().Add(ItemKind.Twig, 5).Add(ItemKind.Grass, 5).Add(ItemKind.Log, 1).Add(ItemKind.Axe, 1), rules);
            var version = inv.Version;

            // 取り除くのは成り立つが、加える 2 品目目で入らない
            var t = new Transaction().Remove(ItemKind.Log, 1).Add(ItemKind.Rope, 1).Add(ItemKind.Pickaxe, 1);
            Assert.That(inv.TryApply(t, rules), Is.EqualTo(Reject.NoSpace));
            Assert.That(inv.Version, Is.EqualTo(version));
            Assert.That(inv.Total(ItemKind.Log), Is.EqualTo(1));
            Assert.That(inv.Total(ItemKind.Rope), Is.EqualTo(0));

            // 取り除く 2 品目目が足りない
            var t2 = new Transaction().Remove(ItemKind.Twig, 5).Remove(ItemKind.Grass, 6);
            Assert.That(inv.TryApply(t2, rules), Is.EqualTo(Reject.MissingInput));
            Assert.That(inv.Total(ItemKind.Twig), Is.EqualTo(5));
        }

        [Test]
        public void GrowSlotsAddsRoomBeforeAdding()
        {
            var rules = Rules();
            var inv = new Inventory(4);
            inv.TryApply(new Transaction().Add(ItemKind.Twig, 1).Add(ItemKind.Grass, 1).Add(ItemKind.Log, 1).Add(ItemKind.Axe, 1), rules);
            Assert.That(inv.TryApply(new Transaction().GrowSlots(2).Add(ItemKind.Rope, 1).Add(ItemKind.Pickaxe, 1), rules), Is.EqualTo(Reject.None));
            Assert.That(inv.SlotCount, Is.EqualTo(6));
            Assert.That(inv.ItemAt(5), Is.EqualTo(ItemKind.Pickaxe));
            Assert.That(inv.TryApply(new Transaction().GrowSlots(SurvivalConfig.MaxSlots), rules), Is.EqualTo(Reject.BadCommand));
        }

        [Test]
        public void InvalidItemsAndCountsAreRejected()
        {
            var rules = Rules();
            var inv = new Inventory(4);
            Assert.That(inv.TryApply(new Transaction().Add(ItemKind.None, 1), rules), Is.EqualTo(Reject.BadCommand));
            Assert.That(inv.TryApply(new Transaction().Add(ItemKind.Twig, 0), rules), Is.EqualTo(Reject.BadCommand));
            Assert.That(inv.TryApply(new Transaction().Remove(ItemKind.Twig, -1), rules), Is.EqualTo(Reject.BadCommand));
            Assert.That(inv.Version, Is.EqualTo(0));
        }

        [Test]
        public void ReadingOutsideSlotsIsEmpty()
        {
            var inv = new Inventory(4);
            Assert.That(inv.ItemAt(-1), Is.EqualTo(ItemKind.None));
            Assert.That(inv.ItemAt(4), Is.EqualTo(ItemKind.None));
            Assert.That(inv.CountAt(99), Is.EqualTo(0));
        }
    }
}
