using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Game.Core;
using NUnit.Framework;
using SaveText;

namespace Game.App.Tests
{
    /// <summary>
    /// 保存の守りを替える前のコード（d31873a6）が書いたセーブとの互換。同じ操作で書いたセーブが 1 バイトも変わらず、読んで書き直しても同じになる。
    /// 値は、このファイルを替える前のコードに置いて実行して求めた。
    /// </summary>
    public sealed class SaveCompatibilityTests
    {
        /// <summary>最小のセーブは中身ごと持つ。</summary>
        private const string SmallestOld =
            "kind=circuit-puzzle-save\n" +
            "version=1\n" +
            "fingerprint=0E037341\n" +
            "p0.src=\np0.solved=0\np0.best_src=\np0.cycles=0\np0.size=0\n" +
            "p1.src=\np1.solved=0\np1.best_src=\np1.cycles=0\np1.size=0\n" +
            "p2.src=\np2.solved=0\np2.best_src=\np2.cycles=0\np2.size=0\n" +
            "p3.src=\np3.solved=0\np3.best_src=\np3.cycles=0\np3.size=0\n" +
            "p4.src=\np4.solved=0\np4.best_src=\np4.cycles=0\np4.size=0\n" +
            "p5.src=\np5.solved=0\np5.best_src=\np5.cycles=0\np5.size=0\n" +
            "p6.src=\np6.solved=0\np6.best_src=\np6.cycles=0\np6.size=0\n" +
            "p7.src=\np7.solved=0\np7.best_src=\np7.cycles=0\np7.size=0\n" +
            "p8.src=\np8.solved=0\np8.best_src=\np8.cycles=0\np8.size=0\n" +
            "p9.src=\np9.solved=0\np9.best_src=\np9.cycles=0\np9.size=0\n" +
            "checksum=2E4570C1\n";

        [TestCase("最小", 624, 0, "5871D482D8B0523009099E95D46FD5E9F0FFC060531271F23AC9E5F5B2E105FF")]
        [TestCase("途中", 926, 3, "AE11B52A885C85863D4C5A31D28A53AA892E70E8B25835981199F99D2C51BF59")]
        [TestCase("全問", 1850, 10, "D8521C64936103B99171A9461B578488DE9764617ED8836FE75774500E095D29")]
        [TestCase("下書きと最良の解", 1805, 10, "6D21D19983732CE069E7310760CB0D291DFB2014FF7CECD38E2968F2448D9820")]
        [TestCase("最大（既定の設定）", 80129, 10, "A62B43C8630AA4D3130CA55E5CD35ED04CAFDAFED3D63F519B0F9584B4660145")]
        [TestCase("最大（設定の上限）", 320129, 10, "A7395FAC828A1014A3E07C4075AC43DB9CA286BA242B86580D11C26253AB4304")]
        public void TheOldCodeWroteTheSameBytes(string name, int bytes, int solved, string sha256)
        {
            var rules = RulesOf(name);
            var raw = Write(name);
            var utf8 = Encoding.UTF8.GetBytes(raw);
            TestContext.Progress.WriteLine($"{name} {utf8.Length} {Hash(utf8)}");
            Assert.That(utf8.Length, Is.EqualTo(bytes));
            Assert.That(Hash(utf8), Is.EqualTo(sha256));

            // 替える前のコードが書いたのと同じ文字列を、今のコードで読んで書き直す
            var store = new MemorySaveStore { Content = raw };
            var flow = new CircuitFlow(rules, PuzzleCatalog.CreateDefault(), store);
            Assert.That(flow.LoadState, Is.EqualTo(SaveLoadState.Loaded));
            Assert.That(flow.Progress.SolvedCount, Is.EqualTo(solved));
            Assert.That(ProgressCodec.Encode(flow.Progress, rules, flow.Catalog), Is.EqualTo(raw));
            Assert.That(store.Writes, Is.Zero, "読んだだけでは書き直さない");
        }

        [Test]
        public void TheSmallestOldSaveIsReadLiterally()
        {
            Assert.That(Write("最小"), Is.EqualTo(SmallestOld));
        }

        internal static CircuitRules RulesOf(string name) =>
            name == "最大（設定の上限）"
                ? new CircuitConfig { StepLimit = CircuitConfig.MaxStepLimit, MaxInstructions = CircuitConfig.MaxInstructionLimit, MaxSourceLength = CircuitConfig.MaxSourceLengthLimit }.ToRules()
                : new CircuitConfig().ToRules();

        /// <summary>画面の操作だけで進め、書かれたセーブを返す。</summary>
        internal static string Write(string name)
        {
            var rules = RulesOf(name);
            var catalog = PuzzleCatalog.CreateDefault();
            var store = new MemorySaveStore();
            var flow = new CircuitFlow(rules, catalog, store);
            Do(flow, CircuitIntent.StartSelect());
            var max = name.StartsWith("最大", StringComparison.Ordinal);
            var solve = name == "最小" ? 0 : name == "途中" ? 3 : catalog.Count;
            for (int i = 0; i < solve; i++)
            {
                var source = catalog.GetPuzzle(i).ReferenceSource;
                if (max) { source += "\n#" + new string('\t', rules.MaxSourceLength - source.Length - 2); }
                Do(flow, CircuitIntent.OpenPuzzle(i));
                Do(flow, CircuitIntent.EditSource(source));
                Do(flow, CircuitIntent.VerifyAll());
                Assert.That(flow.LastPassed, Is.True);
                Do(flow, CircuitIntent.BackToSelect());
            }

            for (int i = 0; i < catalog.Count && name != "全問" && flow.Progress.IsUnlocked(i); i++)
            {
                var draft = max ? new string('あ', rules.MaxSourceLength)
                    : name == "最小" ? ""
                    : $"# 下書き {i} 🔧 \\n\r\n\tmov in0 out";
                Do(flow, CircuitIntent.OpenPuzzle(i));
                Do(flow, CircuitIntent.EditSource(draft));
                Do(flow, CircuitIntent.BackToSelect());
            }

            return store.Content!;
        }

        private static void Do(CircuitFlow flow, CircuitIntent intent) => Assert.That(flow.Apply(intent), Is.True, intent.Kind.ToString());

        private static string Hash(byte[] bytes)
        {
            using var sha = SHA256.Create();
            var text = new StringBuilder();
#pragma warning disable CA1850 // Unity の .NET Standard 2.1 には HashData がない
            foreach (var b in sha.ComputeHash(bytes)) { text.Append(b.ToString("X2", CultureInfo.InvariantCulture)); }
#pragma warning restore CA1850
            return text.ToString();
        }
    }
}
