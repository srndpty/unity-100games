using Game.Core;
using NUnit.Framework;

namespace Game.Core.Tests
{
    public sealed class ProgramParserTests
    {
        private static AutomationRules DefaultRules => AutomationConfig.CreateDefault().ToRules();

        [Test]
        public void ParsesAllCommandsAndAliasesIgnoringCommentsAndBlankLines()
        {
            const string src = "# テストコメント\n\n  up  \nd\nLEFT # 左へ\nR\ngrab\np\nwait\ns\n";
            var result = ProgramParser.Parse(0, src, DefaultRules);

            Assert.That(result.IsValid, Is.True);
            Assert.That(result.Instructions.Count, Is.EqualTo(8));
            Assert.That(result.Instructions[0].Op, Is.EqualTo(OpCode.Up));
            Assert.That(result.Instructions[0].LineNumber, Is.EqualTo(3));
            Assert.That(result.Instructions[1].Op, Is.EqualTo(OpCode.Down));
            Assert.That(result.Instructions[2].Op, Is.EqualTo(OpCode.Left));
            Assert.That(result.Instructions[3].Op, Is.EqualTo(OpCode.Right));
            Assert.That(result.Instructions[4].Op, Is.EqualTo(OpCode.Grab));
            Assert.That(result.Instructions[5].Op, Is.EqualTo(OpCode.Drop));
            Assert.That(result.Instructions[6].Op, Is.EqualTo(OpCode.Wait));
            Assert.That(result.Instructions[7].Op, Is.EqualTo(OpCode.Sync));
        }

        [Test]
        public void ReportsUnknownCommandAndExtraTokensWithLineNumbers()
        {
            const string src = "GRAB\nJUMP\nRIGHT 2\nDROP";
            var result = ProgramParser.Parse(1, src, DefaultRules);

            Assert.That(result.IsValid, Is.False);
            Assert.That(result.Diagnostics.Count, Is.EqualTo(2));
            Assert.That(result.Diagnostics[0].BotIndex, Is.EqualTo(1));
            Assert.That(result.Diagnostics[0].LineNumber, Is.EqualTo(2));
            Assert.That(result.Diagnostics[1].LineNumber, Is.EqualTo(3));
        }

        [Test]
        public void RejectsTooManyInstructionsAndTooLongSource()
        {
            var rules = new AutomationRules(120, 4, 64);

            var tooMany = ProgramParser.Parse(0, "WAIT\nWAIT\nWAIT\nWAIT\nWAIT", rules);
            Assert.That(tooMany.IsValid, Is.False);
            Assert.That(tooMany.Diagnostics[0].LineNumber, Is.EqualTo(5));

            var tooLong = ProgramParser.Parse(0, new string('W', 65), rules);
            Assert.That(tooLong.IsValid, Is.False);
        }

        [Test]
        public void EmptySourceIsValidWithZeroInstructions()
        {
            var result = ProgramParser.Parse(0, "  # only comment\n\n", DefaultRules);
            Assert.That(result.IsValid, Is.True);
            Assert.That(result.Instructions.Count, Is.EqualTo(0));
        }
    }
}
