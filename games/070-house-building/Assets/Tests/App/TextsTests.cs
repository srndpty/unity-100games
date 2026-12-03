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

        [Test]
        public void HelpNamesWhatTheMostCompleteRoomLacks()
        {
            var rules = HouseRules.Default;

            // ひとり暮らしの設計図から冷蔵庫だけを抜く：台所にコンロと流し台はあるが冷蔵庫がない
            var b = new Builder(rules, 0);
            foreach (var c in Blueprints.For(rules, 0))
            {
                if (c.Kind == CommandKind.PlaceFurniture && rules.Furniture[c.Furniture].Tag == FurnitureTag.Fridge) { continue; }
                Assert.That(b.Apply(c), Is.EqualTo(Refusal.None), c.ToString());
            }

            var kitchen = Find(b, RequirementKind.Rooms, RoomKind.Kitchen);
            Assert.That(kitchen.Passed, Is.False);
            Assert.That(Texts.Help(b, kitchen), Is.EqualTo("台所が 1 つ以上：台所＝コンロ・流し台・冷蔵庫を、壁で囲まれた 1 つの部屋に揃える。→ あと 1 つ。いちばん揃っている部屋に足りないもの：冷蔵庫"));

            // 揃えると全て「満たしています」
            var full = new Builder(rules, 0);
            foreach (var c in Blueprints.For(rules, 0)) { Assert.That(full.Apply(c), Is.EqualTo(Refusal.None)); }
            foreach (var r in full.Evaluate().Results) { Assert.That(Texts.Help(full, r), Does.EndWith("→ 満たしています"), r.Requirement.Kind.ToString()); }
        }

        [Test]
        public void HelpOnEmptyLotSaysWhatToPlaceFirst()
        {
            var b = new Builder(HouseRules.Default, 0);
            Assert.That(Texts.Help(b, Find(b, RequirementKind.Rooms, RoomKind.Bathroom)), Does.EndWith("まだどの部屋にもトイレ・浴槽か洗面台を置いていません"));
            Assert.That(Texts.Help(b, Find(b, RequirementKind.Connected, RoomKind.None)), Does.EndWith("玄関がありません（外周の壁に扉を付けます）"));
            foreach (var r in b.Evaluate().Results) { Assert.That(Texts.Help(b, r), Does.StartWith(Texts.Requirement(r.Requirement) + "：")); }
        }

        private static RequirementResult Find(Builder b, RequirementKind kind, RoomKind room)
        {
            foreach (var r in b.Evaluate().Results)
            {
                if (r.Requirement.Kind == kind && (kind != RequirementKind.Rooms || r.Requirement.Room == room)) { return r; }
            }

            throw new InvalidOperationException($"{kind} {room} の要件がありません");
        }
    }
}
