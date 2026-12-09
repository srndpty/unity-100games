using System;
using Game.Core;
using NUnit.Framework;

namespace Game.Core.Tests
{
    public sealed class AssemblerTests
    {
        [Test]
        public void AllInstructionsAndCaseInsensitiveLabelsAssemble()
        {
            var src =
                "# comment line\n" +
                "START: MOV in0 acc # inline comment\n" +
                "  Add 10\n" +
                "  sub -5\n" +
                "  MUL 2\n" +
                "  neg\n" +
                "  swp\n" +
                "  nop\n" +
                "  jez end_lbl\n" +
                "  jnz end_lbl\n" +
                "  jgz end_lbl\n" +
                "  jlz end_lbl\n" +
                "  mov acc out\n" +
                "  jmp start\n" +
                "end_lbl:\n";

            var res = Assembler.Assemble(src);
            Assert.IsTrue(res.IsSuccess, res.DiagnosticCount > 0 ? res.GetDiagnostic(0).Message : string.Empty);
            Assert.IsNotNull(res.Program);
            Assert.AreEqual(13, res.Program!.Count);
            // 末尾の単独ラベルは先頭（PC = 0）へラップする
            Assert.AreEqual(0, res.Program[7].JumpTarget);
            Assert.AreEqual(0, res.Program[12].JumpTarget);
        }

        [Test]
        public void LiteralBoundariesAreChecked()
        {
            var ok = Assembler.Assemble("mov -999 acc\nadd 999\nmov acc out");
            Assert.IsTrue(ok.IsSuccess);

            var low = Assembler.Assemble("mov -1000 acc");
            Assert.IsFalse(low.IsSuccess);
            Assert.AreEqual(DiagnosticKind.LiteralOutOfRange, low.GetDiagnostic(0).Kind);
            Assert.AreEqual(1, low.GetDiagnostic(0).Line);

            var high = Assembler.Assemble("add 1000");
            Assert.IsFalse(high.IsSuccess);
            Assert.AreEqual(DiagnosticKind.LiteralOutOfRange, high.GetDiagnostic(0).Kind);

            var overflow = Assembler.Assemble("add 99999999999999999999");
            Assert.IsFalse(overflow.IsSuccess);
            Assert.AreEqual(DiagnosticKind.LiteralOutOfRange, overflow.GetDiagnostic(0).Kind);
        }

        [Test]
        public void RejectsSyntaxAndSemanticErrorsWithLineNumbers()
        {
            var src =
                "dup:\n" +
                "dup:\n" +
                "mov out acc\n" +
                "mov 1 in0\n" +
                "mov 1 2\n" +
                "foo 1\n" +
                "add 1 2\n" +
                "jmp missing\n" +
                "acc:\n" +
                "nop\n";

            var res = Assembler.Assemble(src);
            Assert.IsFalse(res.IsSuccess);
            Assert.IsNull(res.Program);
            Assert.GreaterOrEqual(res.DiagnosticCount, 7);

            Assert.AreEqual(2, res.GetDiagnostic(0).Line);
            Assert.AreEqual(DiagnosticKind.DuplicateLabel, res.GetDiagnostic(0).Kind);
            Assert.AreEqual(3, res.GetDiagnostic(1).Line);
            Assert.AreEqual(DiagnosticKind.InvalidOperand, res.GetDiagnostic(1).Kind);
        }

        [Test]
        public void EnforcesInstructionAndSourceLengthLimits()
        {
            var lines16 = string.Join("\n", new string[16]).Replace("\n", "nop\n", StringComparison.Ordinal) + "nop";
            // 16 行の nop を作成
            var sixteen = string.Empty;
            for (int i = 0; i < 16; i++)
            {
                sixteen += "nop\n";
            }

            Assert.IsTrue(Assembler.Assemble(sixteen, 16, 1000).IsSuccess);

            var seventeen = sixteen + "nop\n";
            var tooMany = Assembler.Assemble(seventeen, 16, 1000);
            Assert.IsFalse(tooMany.IsSuccess);
            Assert.AreEqual(DiagnosticKind.TooManyInstructions, tooMany.GetDiagnostic(0).Kind);
            Assert.AreEqual(17, tooMany.GetDiagnostic(0).Line);

            // 文字数上限ちょうどと 1 超え
            var exactLen = new string(' ', 997) + "nop";
            Assert.AreEqual(1000, exactLen.Length);
            Assert.IsTrue(Assembler.Assemble(exactLen, 16, 1000).IsSuccess);

            var overLen = exactLen + " ";
            var tooLong = Assembler.Assemble(overLen, 16, 1000);
            Assert.IsFalse(tooLong.IsSuccess);
            Assert.AreEqual(DiagnosticKind.SourceTooLong, tooLong.GetDiagnostic(0).Kind);
            _ = lines16;
        }

        [Test]
        public void RejectsNonAsciiAndEmptyPrograms()
        {
            var nonAscii = Assembler.Assemble("mov in0 out # 日本語");
            Assert.IsFalse(nonAscii.IsSuccess);
            Assert.AreEqual(DiagnosticKind.NonAsciiCharacter, nonAscii.GetDiagnostic(0).Kind);

            var empty = Assembler.Assemble("  # only comment\n\n");
            Assert.IsFalse(empty.IsSuccess);
            Assert.AreEqual(DiagnosticKind.EmptyProgram, empty.GetDiagnostic(0).Kind);
        }
    }
}
