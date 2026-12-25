using System;
using System.Collections.Generic;
using System.Text;
using Game.Core.Runtime;
using Game.Core.Save;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>
    /// 保存の形式の固定。期待値は、保存領域を共通パッケージへ移す前のコード（main の 5bf15664 の時点）で作った。
    /// 1 バイトでも変わると、遊んだ人の今のセーブを読めなくなる。
    /// </summary>
    public sealed class SaveFormatTests
    {
        private static CompiledScript Script => ScenarioTests.Script;

        /// <summary>1 つの結末までの、全ての待ち（文・選択肢）のクイックセーブと、読み終えた既読の記録。</summary>
        private static (List<string> Quicks, string Read) Play(string ending)
        {
            var r = new ScriptRunner(Script);
            var log = new ReadLog(Script);
            var route = Scenario.RouteTo(ScenarioTests.Compiled, ending);
            var quicks = new List<string>();
            var next = 0;
            while (r.Phase != RunnerPhase.Ended)
            {
                quicks.Add(NovelSaveCodec.EncodeQuick(r));
                if (r.Phase == RunnerPhase.Text)
                {
                    log.MarkRead(r.Current.TextId);
                    r.Advance();
                }
                else
                {
                    r.Choose(route[next++]);
                }
            }

            log.MarkEnding(r.EndingIndex);
            return (quicks, NovelSaveCodec.EncodeRead(log));
        }

        private static ReadLog Full()
        {
            var log = new ReadLog(Script);
            foreach (var id in Script.TextIds) { log.MarkRead(id); }
            for (int i = 0; i < Script.Endings.Count; i++) { log.MarkEnding(i); }
            return log;
        }

        /// <summary>UTF-8 のバイト列の長さと FNV-1a（64 ビット）。</summary>
        private static string Digest(string text)
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            var h = 14695981039346656037UL;
            foreach (var b in bytes) { h = unchecked((h ^ b) * 1099511628211UL); }
            return $"{bytes.Length}:{h:X16}";
        }

        [TestCase("truth", 152, "31096:5E715E44550227CD", "3025:74477A0BCBF7D3C3")]
        [TestCase("normal", 151, "30977:580380BD56C67B0B", "3006:8BC29252A616282A")]
        [TestCase("bad", 147, "29993:4E44079337FDCB72", "2889:EEE349DBC646834F")]
        public void EveryWaitAndTheReadLogKeepTheirBytes(string ending, int waits, string quicks, string read)
        {
            var (all, log) = Play(ending);
            Assert.That((all.Count, Digest(string.Concat(all)), Digest(log)), Is.EqualTo((waits, quicks, read)));
        }

        [Test]
        public void EmptyAndFullReadLogsKeepTheirBytes()
        {
            Assert.That(Digest(NovelSaveCodec.EncodeRead(new ReadLog(Script))), Is.EqualTo("116:3039252CB825D041"));
            Assert.That(Digest(NovelSaveCodec.EncodeRead(Full())), Is.EqualTo("5080:5CD09E805F677B5E"));
        }

        [Test]
        public void TheFirstQuickSaveIsThisText()
        {
            Assert.That(NovelSaveCodec.EncodeQuick(new ScriptRunner(Script)), Is.EqualTo(
                "kind=quick\n" +
                "version=1\n" +
                "fingerprint=FE5A8E61\n" +
                "pc=1\n" +
                "var.clue=0\n" +
                "var.trust=0\n" +
                "var.tracks=0\n" +
                "var.diary=0\n" +
                "var.gloves=0\n" +
                "var.spare_key=0\n" +
                "bg=lighthouse\n" +
                "slot.left=-\n" +
                "slot.center=-\n" +
                "slot.right=-\n" +
                "checksum=897E36B9\n"));
        }
    }
}
