using System;
using System.Collections.Generic;
using Game.Core;
using IntGeometry;
using NUnit.Framework;
using SaveText;
using TileMotion;

namespace Game.Core.Tests
{
    public sealed class PuzzleAndSaveTests
    {
        private static readonly int[] _one = { 1 };
        private static readonly int[] _intMax = { int.MaxValue };
        private static readonly int[] _belowMin = { -1000 };
        private static readonly int[] _aboveMax = { 1000 };
        [Test]
        public void AllTenReferenceSolutionsPassFixedAndRandomInputs()
        {
            var rules = new CircuitConfig().ToRules();
            var catalog = PuzzleCatalog.CreateDefault();
            Assert.AreEqual(10, catalog.Count);

            for (int p = 0; p < catalog.Count; p++)
            {
                var puzzle = catalog.GetPuzzle(p);
                Assert.AreEqual(3, puzzle.HintCount, $"{puzzle.Code} のヒント数が 3 ではありません。");
                for (int h = 0; h < puzzle.HintCount; h++)
                {
                    Assert.IsNotEmpty(puzzle.GetHint(h), $"{puzzle.Code} ヒント {h + 1} が空です。");
                }

                var assembled = Assembler.Assemble(puzzle.ReferenceSource, rules.MaxInstructions, rules.MaxSourceLength);
                Assert.IsTrue(assembled.IsSuccess, $"{puzzle.Code} アセンブル失敗");
                Assert.LessOrEqual(assembled.Program!.Count, rules.MaxInstructions);

                // 固定ケースの期待出力が参照関数と一致
                for (int c = 0; c < puzzle.CaseCount; c++)
                {
                    var tc = puzzle.GetCase(c);
                    var refOut = puzzle.EvaluateReference(tc.CopyIn0(), tc.CopyIn1());
                    Assert.AreEqual(refOut, tc.CopyExpected(), $"{puzzle.Code} case {c}");
                }

                // 固定 3 ケースすべてに合格
                var verified = Verifier.VerifyAll(assembled.Program!, puzzle, rules.StepLimit);
                Assert.IsTrue(verified.AllPassed, $"{puzzle.Code} 検証失敗 (failedCase={verified.FailedCaseIndex})");

                // 乱択入力（20 シード）でも参照関数と一致
                for (int seed = 1; seed <= 20; seed++)
                {
                    var tc = GenerateRandomCaseForPuzzle(p, seed);
                    var trace = TraceRecorder.Run(assembled.Program!, tc, rules.StepLimit);
                    Assert.IsTrue(trace.Passed, $"{puzzle.Code} random seed={seed} halt={trace.FinalState.Halt}");
                }
            }
        }

        [Test]
        public void UnicodeEditingSourceRoundTripsWithoutLosingProgress()
        {
            var rules = new CircuitConfig().ToRules();
            var catalog = PuzzleCatalog.CreateDefault();
            var progress = new CircuitProgress(catalog.Count);

            // P01〜P03 をクリア済みにしておく
            for (int i = 0; i < 3; i++)
            {
                var puzzle = catalog.GetPuzzle(i);
                var prog = Assembler.Assemble(puzzle.ReferenceSource, rules.MaxInstructions, rules.MaxSourceLength).Program!;
                var ver = Verifier.VerifyAll(prog, puzzle, rules.StepLimit);
                Assert.IsTrue(ver.AllPassed);
                progress.RecordPass(i, puzzle.ReferenceSource, ver.TotalCycles, ver.InstructionCount);
            }

            // 日本語・全角英数字・絵文字（サロゲートペア）・改行・タブ・バックスラッシュを含む編集中原文
            var unicodeSource = "# ここで入力を読む ＡＢＣ１２３ 🔧🚀\n\tmov in0 out # \\escape\\test\r\n";
            progress.SetSource(3, unicodeSource);

            var encoded = ProgressCodec.Encode(progress, rules, catalog);
            Assert.IsTrue(ProgressCodec.TryDecode(encoded, rules, catalog, out var decoded, out var err), err?.Message);
            Assert.IsNotNull(decoded);
            Assert.AreEqual(unicodeSource, decoded!.Get(3).Source);
            Assert.AreEqual(3, decoded.SolvedCount);
            Assert.AreEqual(progress.ComputeHash(), decoded.ComputeHash());
        }

        [Test]
        public void HiddenCasesRejectOverfittedConstantOutputAndTestCaseValidatesRange()
        {
            var catalog = PuzzleCatalog.CreateDefault();
            var p01 = catalog.GetPuzzle(0);
            Assert.GreaterOrEqual(p01.HiddenCaseCount, 2);

            // 公開ケースの期待値だけを定数出力しても非表示ケースで不合格になる
            var fakeProg = Assembler.Assemble("mov 0 out").Program!;
            var ver = Verifier.VerifyAll(fakeProg, p01, 2000);
            Assert.IsFalse(ver.AllPassed);
            Assert.IsFalse(ver.HiddenPassed);

            // TestCase は値域外・空期待出力を拒否する
            Assert.Throws<ArgumentOutOfRangeException>(() => new TestCase(_intMax, Array.Empty<int>(), _one));
            Assert.Throws<ArgumentOutOfRangeException>(() => new TestCase(_belowMin, Array.Empty<int>(), _one));
            Assert.Throws<ArgumentOutOfRangeException>(() => new TestCase(_one, Array.Empty<int>(), _aboveMax));
            Assert.Throws<ArgumentException>(() => new TestCase(_one, Array.Empty<int>(), Array.Empty<int>()));
        }

        [Test]
        public void DeterminismHashMatchesAcrossRuns()
        {
            var rules = new CircuitConfig().ToRules();
            var catalog = PuzzleCatalog.CreateDefault();

            var hash1 = ComputeCatalogRunHash(rules, catalog);
            var hash2 = ComputeCatalogRunHash(rules, PuzzleCatalog.CreateDefault());
            Assert.AreEqual(hash1, hash2);
            // 固定ハッシュは .NET と Mono の両ランタイムで一致することを照合する
            const uint expectedCatalogRunHash = 2325770540u;
            Assert.AreEqual(expectedCatalogRunHash, hash1);
        }

        [Test]
        public void SaveCodecRoundTripsAndRejectsTamperingOrTruncation()
        {
            var rules = new CircuitConfig().ToRules();
            var catalog = PuzzleCatalog.CreateDefault();
            var progress = new CircuitProgress(catalog.Count);

            // 問題 0 と 1 を解き、問題 2 には文字数上限ちょうどの編集中ソースを書く
            for (int i = 0; i < 2; i++)
            {
                var puzzle = catalog.GetPuzzle(i);
                var prog = Assembler.Assemble(puzzle.ReferenceSource, rules.MaxInstructions, rules.MaxSourceLength).Program!;
                var ver = Verifier.VerifyAll(prog, puzzle, rules.StepLimit);
                Assert.IsTrue(ver.AllPassed);
                progress.RecordPass(i, puzzle.ReferenceSource, ver.TotalCycles, ver.InstructionCount);
            }

            var maxLenSource = new string(' ', rules.MaxSourceLength - 3) + "nop";
            progress.SetSource(2, maxLenSource);

            var encoded = ProgressCodec.Encode(progress, rules, catalog);
            Assert.IsTrue(ProgressCodec.TryDecode(encoded, rules, catalog, out var decoded, out var err), err?.Message);
            Assert.IsNotNull(decoded);
            Assert.AreEqual(progress.ComputeHash(), decoded!.ComputeHash());
            Assert.IsTrue(decoded.IsUnlocked(0));
            Assert.IsTrue(decoded.IsUnlocked(1));
            Assert.IsTrue(decoded.IsUnlocked(2));
            Assert.IsFalse(decoded.IsUnlocked(3));

            // すべての切り位置での切り詰めを拒否
            for (int cut = 0; cut < encoded.Length; cut++)
            {
                var truncated = encoded.Substring(0, cut);
                Assert.IsFalse(ProgressCodec.TryDecode(truncated, rules, catalog, out _, out _), $"cut={cut}");
            }

            // 1 文字改変を拒否（先頭・中央・末尾）
            var tamperPositions = new[] { 0, encoded.Length / 2, encoded.Length - 2 };
            foreach (var pos in tamperPositions)
            {
                var chars = encoded.ToCharArray();
                chars[pos] = chars[pos] == 'A' ? 'B' : 'A';
                Assert.IsFalse(ProgressCodec.TryDecode(new string(chars), rules, catalog, out _, out _), $"pos={pos}");
            }

            // 設定指紋違いを拒否
            var otherRules = new CircuitConfig { StepLimit = rules.StepLimit + 1 }.ToRules();
            Assert.IsFalse(ProgressCodec.TryDecode(encoded, otherRules, catalog, out _, out var fpErr));
            Assert.AreEqual(SaveErrorKind.Fingerprint, fpErr!.Kind);

            // スコア改ざん（チェックサムを再計算しても再検証で弾かれる）
            var fakeCycles = encoded.Replace("p0.cycles=" + progress.Get(0).BestCycles, "p0.cycles=1", StringComparison.Ordinal);
            var bodyEnd = fakeCycles.LastIndexOf("checksum=", StringComparison.Ordinal);
            var resigned = SaveLines.Sign(fakeCycles.Substring(0, bodyEnd));
            Assert.IsFalse(ProgressCodec.TryDecode(resigned, rules, catalog, out _, out var tamperErr));
            Assert.AreEqual(SaveErrorKind.Invalid, tamperErr!.Kind);
        }

        private static uint ComputeCatalogRunHash(CircuitRules rules, PuzzleCatalog catalog)
        {
            var hash = StateHash.Start();
            hash.Mix(rules.ComputeFingerprint(catalog));
            for (int p = 0; p < catalog.Count; p++)
            {
                var puzzle = catalog.GetPuzzle(p);
                var prog = Assembler.Assemble(puzzle.ReferenceSource, rules.MaxInstructions, rules.MaxSourceLength).Program!;
                var ver = Verifier.VerifyAll(prog, puzzle, rules.StepLimit);
                hash.Mix(ver.TotalCycles);
                hash.Mix(ver.InstructionCount);
                for (int c = 0; c < ver.CaseCount; c++)
                {
                    hash.Mix(ver.GetTrace(c).ComputeHash());
                }

                for (int h = 0; h < ver.HiddenCaseCount; h++)
                {
                    hash.Mix(ver.GetHiddenTrace(h).ComputeHash());
                }
            }

            return hash.Value;
        }

        private static TestCase GenerateRandomCaseForPuzzle(int puzzleIndex, int seed)
        {
            var catalog = PuzzleCatalog.CreateDefault();
            var puzzle = catalog.GetPuzzle(puzzleIndex);
            var rng = RandomSeries.Derive(seed * 97, puzzleIndex, 7);

            int[] in0;
            var in1 = Array.Empty<int>();
            switch (puzzleIndex)
            {
                case 0:
                    in0 = new[] { -999, 0, 999, rng.Range(-50, 50), rng.Range(-50, 50) };
                    break;
                case 1:
                    in0 = new[] { -400, -333, 0, 333, 400, rng.Range(-400, 400) };
                    break;
                case 2:
                    in0 = new[] { -600, 600, 0, rng.Range(-600, 600), rng.Range(-600, 600) };
                    in1 = new[] { -600, 600, 0, rng.Range(-600, 600), rng.Range(-600, 600) };
                    break;
                case 3:
                case 4:
                    in0 = new[] { -400, 400, 0, rng.Range(-400, 400), rng.Range(-400, 400) };
                    in1 = new[] { 400, -400, 0, rng.Range(-400, 400), rng.Range(-400, 400) };
                    break;
                case 5:
                    in0 = new[] { -999, -1, 0, 1, 999, rng.Range(-100, 100) };
                    break;
                case 6:
                    in0 = new[] { 500, 500, -999, -999, rng.Range(-100, 100) };
                    break;
                case 7:
                    var seg = new List<int> { 0, rng.Range(-20, 20) | 1, 0, rng.Range(-20, 20) | 1, rng.Range(-20, 20) | 1, 0 };
                    in0 = seg.ToArray();
                    break;
                case 8:
                    in0 = new[] { 1, 5, rng.Range(1, 5), rng.Range(1, 5) };
                    break;
                default:
                    in0 = new[] { 0, 1, 3, 4, 7, 8, 60, rng.Range(0, 60) };
                    break;
            }

            var expected = puzzle.EvaluateReference(in0, in1);
            return new TestCase(in0, in1, expected);
        }
    }
}
