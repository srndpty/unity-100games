using System;
using Game.Core;
using IntGeometry;
using NUnit.Framework;

namespace Game.App.Tests
{
    public sealed class TextsTests
    {
        [Test]
        public void EveryRefusalAndRequirementHasText()
        {
            for (var r = Refusal.None; r <= Refusal.OverBudget; r++)
            {
                Assert.That(Texts.Refusal(r).Length > 0, Is.EqualTo(r != Refusal.None), r.ToString());
            }

            foreach (var brief in HouseRules.Default.Briefs)
            {
                foreach (var q in brief.Requirements) { Assert.That(Texts.Requirement(q), Is.Not.Empty); }
            }
        }

        [Test]
        public void DoneAndWillDescribeTheSameCommand()
        {
            var rules = HouseRules.Default;
            var wall = Command.BuildWalls(new Vec2i(0, 0), new Vec2i(4, 0));
            Assert.That(Texts.Done(wall, 80, rules), Is.EqualTo("壁を建てました（−80 円）"));
            Assert.That(Texts.Will(wall, 80, rules), Is.EqualTo("壁を建てる（80 円かかる）"));
            var sofa = Command.PlaceFurniture(5, new Vec2i(1, 1), 0);
            Assert.That(Texts.Will(sofa, 400, rules), Is.EqualTo("ソファを置く（400 円かかる）"));
            var clear = Command.ClearFloor(new Vec2i(1, 1), new Vec2i(2, 1));
            Assert.That(Texts.Done(clear, -20, rules), Is.EqualTo("床をはがしました（＋20 円）"));
            Assert.That(Texts.Will(clear, -20, rules), Is.EqualTo("床をはがす（20 円戻る）"));
            Assert.That(Texts.Will(Command.MoveFurniture(3, new Vec2i(1, 1), 1), 0, rules), Is.EqualTo("家具を動かす"));
        }
    }
}
