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
            "kind=synchro-kobo\n" +
            "version=1\n" +
            "fingerprint=B761E86E\n" +
            "p0_cleared=0\np0_cycles=0\np0_ops=0\np0_stars=0\np0_draft_0=\np0_best_0=\n" +
            "p1_cleared=0\np1_cycles=0\np1_ops=0\np1_stars=0\np1_draft_0=\np1_best_0=\n" +
            "p2_cleared=0\np2_cycles=0\np2_ops=0\np2_stars=0\np2_draft_0=\np2_best_0=\np2_draft_1=\np2_best_1=\n" +
            "p3_cleared=0\np3_cycles=0\np3_ops=0\np3_stars=0\np3_draft_0=\np3_best_0=\np3_draft_1=\np3_best_1=\n" +
            "p4_cleared=0\np4_cycles=0\np4_ops=0\np4_stars=0\np4_draft_0=\np4_best_0=\np4_draft_1=\np4_best_1=\n" +
            "checksum=4F31FA73\n";

        [TestCase("最小", 476, 0, "6376799CB2B27A45ED4CFF71DBBA5DF9FD913559F99FFF44C5E0CCD7BE7916AC")]
        [TestCase("途中", 1015, 3, "81E8CC064A07FFA345FEC525FC61BA89663CD52C770760B7D300A2B01FF886E9")]
        [TestCase("全問", 1846, 5, "37ACF45B8E3202F5F9748E089847131A1D372139243FE5E096878824B3B0F652")]
        [TestCase("下書きと最良の解", 1478, 5, "86C4CEDD3CA0D558F8150ACC9A38BA614C2F6779213CE94624E7857FE11CA6FC")]
        [TestCase("最大（既定の設定）", 194258, 5, "ED18DE7D3E7AA7C2468A47039CE0C45EFCEF48EEBF8503A045C0FF06906F5239")]
        [TestCase("最大（設定の上限）", 1570514, 5, "818E8C84F3D9C942E96F98EEEA710121588A8DF555A8D6BE82209CFEAC6345EF")]
        public void TheOldCodeWroteTheSameBytes(string name, int bytes, int cleared, string sha256)
        {
            var config = ConfigOf(name);
            var raw = Write(name);
            var utf8 = Encoding.UTF8.GetBytes(raw);
            TestContext.Progress.WriteLine($"{name} {utf8.Length} {Hash(utf8)}");
            Assert.That(utf8.Length, Is.EqualTo(bytes));
            Assert.That(Hash(utf8), Is.EqualTo(sha256));

            // 替える前のコードが書いたのと同じ文字列を、今のコードで読んで書き直す
            var store = new MemorySaveStore { Content = raw };
            var flow = new AutomationFlow(config, store);
            Assert.That(flow.SaveLoadFailed, Is.False, flow.SaveLoadError);
            Assert.That(flow.Progress.ClearedCount, Is.EqualTo(cleared));
            Assert.That(flow.Progress.Serialize(flow.Rules), Is.EqualTo(raw));
            Assert.That(store.Writes, Is.Zero, "読んだだけでは書き直さない");
        }

        [Test]
        public void TheSmallestOldSaveIsReadLiterally()
        {
            Assert.That(Write("最小"), Is.EqualTo(SmallestOld));
        }

        internal static AutomationConfig ConfigOf(string name) =>
            name == "最大（設定の上限）" ? new AutomationConfig { MaxCycles = 500, MaxInstructionsPerBot = 256, MaxSourceLength = 16384 } : new AutomationConfig();

        /// <summary>画面の操作だけで進め、書かれたセーブを返す。</summary>
        internal static string Write(string name)
        {
            var store = new MemorySaveStore();
            var flow = new AutomationFlow(ConfigOf(name), store);
            var length = flow.Rules.MaxSourceLength;
            Do(flow, AutomationIntent.OpenSelect());
            var max = name.StartsWith("最大", StringComparison.Ordinal);
            var solve = name == "最小" ? 0 : name == "途中" ? 3 : PuzzleCatalog.Count;
            for (int i = 0; i < solve; i++)
            {
                Do(flow, AutomationIntent.OpenPuzzle(i));
                for (int b = 0; b < flow.CurrentPuzzle.Actuators.Count; b++)
                {
                    var source = flow.CurrentPuzzle.ReferenceSources[b];
                    if (max) { source += "\n#" + new string('\uD800', length - source.Length - 2); }
                    Do(flow, AutomationIntent.EditSource(b, source));
                }

                Do(flow, AutomationIntent.JumpToEnd());
                Assert.That(flow.Screen, Is.EqualTo(ScreenId.Result));
                Do(flow, AutomationIntent.BackToSelect());
            }

            for (int i = 0; i < PuzzleCatalog.Count && name != "全問" && flow.Progress.IsUnlocked(i); i++)
            {
                Do(flow, AutomationIntent.OpenPuzzle(i));
                for (int b = 0; b < flow.CurrentPuzzle.Actuators.Count; b++)
                {
                    var draft = max ? new string('\uDC00', length)
                        : name == "最小" ? ""
                        : $"# 下書き {i} {b} 🔧 \\n\n\tWAIT";
                    Do(flow, AutomationIntent.EditSource(b, draft));
                }

                Do(flow, AutomationIntent.BackToSelect());
            }

            return store.Content!;
        }

        private static void Do(AutomationFlow flow, AutomationIntent intent) => Assert.That(flow.Dispatch(intent), Is.True, intent.Kind.ToString());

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
