using System.Collections.Generic;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>工程 DAG と地図の検証。</summary>
    public sealed class MenuTests
    {
        private static List<NodeDef> Nodes() => new(DefaultMenu.Nodes());

        private static List<ProcessDef> Processes() => new(DefaultMenu.Processes(new ShiftConfig()));

        private static List<RecipeDef> Recipes() => new(DefaultMenu.Recipes(new ShiftConfig()));

        private static void ExpectError(List<NodeDef> n, List<ProcessDef> p, List<RecipeDef> r, string text)
        {
            var errors = RecipeBook.Validate(n, p, r);
            Assert.That(errors, Has.Some.Contains(text));
            Assert.That(() => RecipeBook.Build(n, p, r), Throws.ArgumentException);
        }

        [Test]
        public void DefaultMenuIsValidAndReachable()
        {
            var book = DefaultMenu.Build(new ShiftConfig());
            Assert.That(book.RecipeCount, Is.EqualTo(3));
            Assert.That(KitchenLayout.Validate(KitchenLayout.DefaultRows, book), Is.Empty);
            Assert.That(KitchenLayout.Validate(Lab.TwinRows, book), Is.Empty);
        }

        [Test]
        public void GraphFollowsTheProcessChains()
        {
            var book = DefaultMenu.Build(new ShiftConfig());
            Assert.That(book.Leads(book.Node(DefaultMenu.Meat), book.Node(DefaultMenu.MeatGrilled)), Is.True);
            Assert.That(book.Leads(book.Node(DefaultMenu.Meat), book.Node(DefaultMenu.MeatBurnt)), Is.True);
            Assert.That(book.Leads(book.Node(DefaultMenu.MeatGrilled), book.Node(DefaultMenu.Meat)), Is.False);
            Assert.That(book.Leads(book.Node(DefaultMenu.Fish), book.Node(DefaultMenu.MeatGrilled)), Is.False);
            Assert.That(book.Leads(book.Node(DefaultMenu.Rice), book.Node(DefaultMenu.Rice)), Is.True);
            Assert.That(book.IsWaste(book.Node(DefaultMenu.FishBurnt)), Is.True);
        }

        [Test]
        public void CycleIsRejected()
        {
            var p = Processes();
            p.Add(new ProcessDef(DefaultMenu.TomatoCut, DefaultMenu.Tomato, StationKind.Board, 10));
            ExpectError(Nodes(), p, Recipes(), "閉路");
        }

        [Test]
        public void TwoProcessesFromOneNodeAreRejected()
        {
            var p = Processes();
            p.Add(new ProcessDef(DefaultMenu.Tomato, DefaultMenu.Greens, StationKind.Stove, 10));
            ExpectError(Nodes(), p, Recipes(), "2 本");
        }

        [Test]
        public void ProcessOnACounterIsRejected()
        {
            var p = Processes();
            p.Add(new ProcessDef(DefaultMenu.Rice, DefaultMenu.Greens, StationKind.Counter, 10));
            ExpectError(Nodes(), p, Recipes(), "工程を進められません");
        }

        [Test]
        public void ProcessFromWasteAndZeroTicksAreRejected()
        {
            var p = Processes();
            p.Add(new ProcessDef(DefaultMenu.MeatBurnt, DefaultMenu.Rice, StationKind.Board, 0));
            var errors = RecipeBook.Validate(Nodes(), p, Recipes());
            Assert.That(errors, Has.Some.Contains("捨てるしかない"));
            Assert.That(errors, Has.Some.Contains("Tick"));
        }

        [Test]
        public void MissingNodesAndWastePartsAreRejected()
        {
            var r = Recipes();
            r.Add(new RecipeDef("ghost", "幽霊", 10, "nothing"));
            ExpectError(Nodes(), Processes(), r, "nothing");

            r = Recipes();
            r.Add(new RecipeDef("burnt", "焦げ", 10, DefaultMenu.FishBurnt));
            ExpectError(Nodes(), Processes(), r, "捨てるしかない");
        }

        [Test]
        public void SamePartSetTwiceIsRejected()
        {
            var r = Recipes();
            r.Add(new RecipeDef("salad2", "サラダ 2", 10, DefaultMenu.GreensCut, DefaultMenu.TomatoCut));
            ExpectError(Nodes(), Processes(), r, "同じ部品の組");
        }

        [Test]
        public void MoreThanAPlateHoldsIsRejected()
        {
            var r = Recipes();
            r.Add(new RecipeDef("big", "大盛り", 10, DefaultMenu.Rice, DefaultMenu.Rice, DefaultMenu.Rice, DefaultMenu.Rice));
            ExpectError(Nodes(), Processes(), r, "部品は 1〜3");
        }

        [Test]
        public void DuplicateIdsAndCrateSymbolsAreRejected()
        {
            var n = Nodes();
            n.Add(new NodeDef(DefaultMenu.Rice, "もう一つのごはん"));
            ExpectError(n, Processes(), Recipes(), "重複");

            n = Nodes();
            n.Add(new NodeDef("egg", "卵", 'T'));
            ExpectError(n, Processes(), Recipes(), "箱の記号");
        }

        [Test]
        public void LayoutWithoutStovesCannotMakeGrilledParts()
        {
            var book = DefaultMenu.Build(new ShiftConfig());
            var rows = new List<string>(KitchenLayout.DefaultRows);
            for (var i = 0; i < rows.Count; i++) { rows[i] = rows[i].Replace('S', '='); }
            var errors = KitchenLayout.Validate(rows, book);
            Assert.That(errors, Has.Some.Contains(DefaultMenu.MeatGrilled));
            Assert.That(errors, Has.Some.Contains(DefaultMenu.FishGrilled));
            Assert.That(() => KitchenLayout.Parse(rows, book), Throws.ArgumentException);
        }

        [Test]
        public void LayoutWithoutAFishCrateCannotMakeTheFishPlate()
        {
            var book = DefaultMenu.Build(new ShiftConfig());
            var rows = new List<string>(KitchenLayout.DefaultRows);
            rows[0] = rows[0].Replace('F', '=');
            Assert.That(KitchenLayout.Validate(rows, book), Has.Some.Contains(DefaultMenu.FishGrilled));
        }

        [Test]
        public void LayoutErrorsAreReported()
        {
            var book = DefaultMenu.Build(new ShiftConfig());
            List<string> Rows() => new(KitchenLayout.DefaultRows);

            var noServe = Rows();
            noServe[0] = noServe[0].Replace('W', '=');
            Assert.That(KitchenLayout.Validate(noServe, book), Has.Some.Contains("Serve"));

            var badSymbol = Rows();
            badSymbol[4] = "=....?.........=";
            Assert.That(KitchenLayout.Validate(badSymbol, book), Has.Some.Contains("記号 ?"));

            var unknownCrate = Rows();
            unknownCrate[4] = "=....Q.........=";
            Assert.That(KitchenLayout.Validate(unknownCrate, book), Has.Some.Contains("記号 Q"));

            var twoSpawns = Rows();
            twoSpawns[4] = "=..1...........=";
            Assert.That(KitchenLayout.Validate(twoSpawns, book), Has.Some.Contains("初めの位置"));

            var walled = Rows();
            walled[1] = "=.............##";
            walled[2] = "B.............#S";
            walled[3] = "B.....====....#S";
            walled[4] = "=.............##";
            Assert.That(KitchenLayout.Validate(walled, book), Has.Some.Contains("届きません"));

            var ragged = Rows();
            ragged[2] = "B...";
            Assert.That(KitchenLayout.Validate(ragged, book), Has.Some.Contains("幅"));
        }

        [Test]
        public void PlateItemsAreAMultiset()
        {
            var a = PlateItems.Empty.With(3).With(1).With(3);
            Assert.That(a.Count, Is.EqualTo(3));
            Assert.That(a[0], Is.EqualTo(1));
            Assert.That(a.IsFull, Is.True);
            Assert.That(() => a.With(5), Throws.InvalidOperationException);
            Assert.That(PlateItems.Empty.With(3).With(1), Is.EqualTo(PlateItems.Empty.With(1).With(3)));
            Assert.That(PlateItems.Empty.With(3).With(3).IsSubsetOf(a), Is.True);
            Assert.That(PlateItems.Empty.With(1).With(1).IsSubsetOf(a), Is.False);
            Assert.That(a.Without(PlateItems.Empty.With(3)), Is.EqualTo(PlateItems.Empty.With(1).With(3)));
        }
    }
}
