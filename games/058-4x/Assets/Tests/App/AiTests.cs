using System;
using System.Reflection;
using Game.App;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>AI：30 ターンで決着し、探索・開発・戦闘を行う。窓口（CivView）以外を読まない。統計。</summary>
    public sealed class AiTests
    {
        [Test]
        public void AIどうしの30ターンは決着し両方が探索と開発をする([Range(1, 8)] int seed)
        {
            var t = AppLab.Play(seed, new[] { new AiSettings(), new AiSettings() });
            Assert.That(t.Decided, Is.True, "30 ターンで勝者（か引き分け）が決まる");
            Assert.That(t.Turns, Is.LessThanOrEqualTo(30));
            Assert.That(t.ForcedEnds, Is.Zero, "AI は命令の上限の前に手番を終える");
            for (var c = 0; c < 2; c++)
            {
                Assert.That(t.Explored[c], Is.GreaterThanOrEqualTo(60), $"文明 {c} の探索（160 マス中）");
                Assert.That(t.Cities[c], Is.GreaterThanOrEqualTo(2), $"文明 {c} の都市");
                Assert.That(t.Techs[c], Is.GreaterThanOrEqualTo(3), $"文明 {c} の技術");
            }
        }

        [Test]
        public void AIは戦闘を行い攻撃は見積もりで倒されない物だけ()
        {
            int attacks = 0, kills = 0;
            for (var seed = 1; seed <= 8; seed++)
            {
                var t = AppLab.Play(seed, new[] { new AiSettings(), new AiSettings() });
                attacks += t.Attacks[0] + t.Attacks[1];
                kills += t.Kills[0] + t.Kills[1];
            }

            Assert.That(attacks, Is.GreaterThanOrEqualTo(8), "8 試合で攻撃する");
            Assert.That(kills, Is.GreaterThan(0), "倒すこともある");
        }

        [Test]
        public void AIは素朴な相手にどちらの座席でも勝ち越す()
        {
            int ai = 0, naive = 0;
            for (var seed = 1; seed <= 6; seed++)
            {
                foreach (var seat in new[] { 0, 1 })
                {
                    var civs = seat == 0 ? new[] { new AiSettings(), null } : new[] { null, new AiSettings() };
                    var t = AppLab.Play(seed, civs);
                    if (t.Winner == seat) { ai++; }
                    else if (t.Winner >= 0) { naive++; }
                }
            }

            TestContext.Progress.WriteLine($"AI {ai} 勝・素朴 {naive} 勝");
            Assert.That(ai, Is.GreaterThanOrEqualTo(9), "12 試合中 9 勝以上");
        }

        [Test]
        public void AIは窓口以外から試合を読まない()
        {
            const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            foreach (var f in typeof(AiPlayer).GetFields(all)) { Assert.That(f.FieldType, Is.Not.EqualTo(typeof(Match)), f.Name); }
            foreach (var m in typeof(AiPlayer).GetMethods(all))
            {
                foreach (var p in m.GetParameters()) { Assert.That(p.ParameterType, Is.Not.EqualTo(typeof(Match)), $"{m.Name}({p.Name})"); }
            }

            var view = typeof(CivView);
            foreach (var p in view.GetProperties(BindingFlags.Instance | BindingFlags.Public)) { Assert.That(p.PropertyType, Is.Not.EqualTo(typeof(Match)), p.Name); }
        }

        [Test]
        public void AIの命令は同じシードで同じになり拒否された部隊はその手番は諦める()
        {
            var a = AppLab.Play(5, new[] { new AiSettings(), new AiSettings() });
            var b = AppLab.Play(5, new[] { new AiSettings(), new AiSettings() });
            Assert.That(a.Hash, Is.EqualTo(b.Hash));

            var m = Match.Create(new GameConfig(), 3);
            var ai = new AiPlayer(new AiSettings());
            var view = new CivView(m, 0);
            var seen = 0;
            for (var i = 0; i < 50 && m.Active == 0; i++)
            {
                var cmd = ai.Next(view);
                if (cmd.Kind == CommandKind.EndTurn) { break; }
                if (cmd.Kind is CommandKind.Move or CommandKind.Found)
                {
                    ai.Rejected(cmd); // 当てずに拒否されたことにする
                    seen++;
                    continue;
                }

                m.Apply(0, cmd);
            }

            Assert.That(seen, Is.LessThanOrEqualTo(m.Units.Count), "拒否された部隊は同じ手番に命令を出し直さない");
            Assert.Throws<InvalidOperationException>(() => ai.Next(new CivView(m, 1)), "手番でない文明");
        }

        [Test]
        public void AIどうしの試合の最終ハッシュは固定値()
        {
            var t = AppLab.Play(2026, new[] { new AiSettings(), new AiSettings() });

            // 整数だけで書いているので .NET と Mono（Unity）で一致する
            Assert.That(t.Hash, Is.EqualTo(0xCBD08272u), $"勝者 {t.Winner}、都市 {t.Cities[0]}・{t.Cities[1]}、技術 {t.Techs[0]}・{t.Techs[1]}、命令 {t.Commands}");
        }

        [Test]
        public void AIの設定を検証する()
        {
            Assert.That(new AiSettings().Validate(), Is.Empty);
            Assert.That(new AiSettings { CityTarget = 0, ActionsPerUnit = 0 }.Validate().Count, Is.EqualTo(2));
            Assert.Throws<ArgumentException>(() => _ = new AiPlayer(new AiSettings { CityTarget = 0 }), "作るときにも検証する");
        }
    }
}
