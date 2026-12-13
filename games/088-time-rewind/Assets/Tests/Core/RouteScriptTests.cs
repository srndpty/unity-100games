using System.Linq;
using Game.Core;
using NUnit.Framework;

namespace Game.Core.Tests
{
    public sealed class RouteScriptTests
    {
        [Test]
        public void 字句を区間にする()
        {
            var route = RouteScript.Parse("R20 LJ3 N1 B30 X NJ2");
            Assert.That(route.Steps.Count, Is.EqualTo(6));
            Assert.That(route.Steps[0], Is.EqualTo(new RouteStep(RouteAction.Forward, new PlayerInput(1, false), 20)));
            Assert.That(route.Steps[1], Is.EqualTo(new RouteStep(RouteAction.Forward, new PlayerInput(-1, true), 3)));
            Assert.That(route.Steps[3], Is.EqualTo(new RouteStep(RouteAction.Rewind, PlayerInput.None, 30)));
            Assert.That(route.Steps[4].Action, Is.EqualTo(RouteAction.Restart));
            Assert.That(route.TotalTicks, Is.EqualTo(20 + 3 + 1 + 30 + 1 + 2));
            Assert.That(route.Ticks().Count(), Is.EqualTo(57));
            Assert.That(route.ToString(), Is.EqualTo("R20 LJ3 N1 B30 X NJ2"));
        }

        [TestCase("")]
        [TestCase("R")]
        [TestCase("R0")]
        [TestCase("R-1")]
        [TestCase("R01")]
        [TestCase("BJ3")]
        [TestCase("Q3")]
        [TestCase("R100001")]
        [TestCase("RJ")]
        public void 正しくない字句を拒否する(string text)
        {
            Assert.That(RouteScript.TryParse(text, out _, out var error), Is.False);
            Assert.That(error, Is.Not.Null.And.Not.Empty);
        }

        [Test]
        public void やり直しの後は_何も押さずに1Tick進む()
        {
            var level = Lab.Map("....\n.S.G\n####");
            var run = Lab.Run(level);
            RouteScript.Parse("R10 X").Play(run);
            Assert.That(run.Restarts, Is.EqualTo(1));
            Assert.That(run.WorldTick, Is.EqualTo(1));
        }

        [Test]
        public void 解答の帳面を検証する()
        {
            Assert.That(SolutionBook.Parse("1 R3\n2 L4\n", 2).Ok, Is.True);
            Assert.That(SolutionBook.Parse("1 R3\n", 2).Ok, Is.False, "足りない");
            Assert.That(SolutionBook.Parse("1 R3\n1 L4\n2 N1\n", 2).Ok, Is.False, "重複");
            Assert.That(SolutionBook.Parse("3 R3\n1 R1\n2 R1\n", 2).Ok, Is.False, "番号が範囲外");
            Assert.That(SolutionBook.Parse("1 R3\n2 Z4\n", 2).Ok, Is.False, "字句");
            var bad = SolutionBook.Parse("// c\n1 R3\n2 Z4\n", 2);
            Assert.That(bad.Errors[0].Line, Is.EqualTo(3));
        }
    }
}
