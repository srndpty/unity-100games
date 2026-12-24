using System;
using System.IO;
using System.Text;
using Game.App;
using Game.Core;
using NUnit.Framework;
using SaveText;
using SaveText.TestSupport;

namespace Game.App.Tests
{
    /// <summary>つくりなおしの確認中に、元の記録の状態が変わったとき。決めるのは、確認の後の 1 回の読み直しだけ。</summary>
    public sealed class RestoredRemakeTests
    {
        private const string Broken = "壊れた成績";
        private string _folder = "";

        private string SavePath => Path.Combine(_folder, "two-keys-save.txt");

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "g097-remake-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        [TearDown]
        public void TearDown() => Directory.Delete(_folder, true);

        /// <summary>未保存がないまま元の記録が戻ったら、書かない。今の形と違うファイル（BOM・追加項目）も 1 バイトも変わらない。</summary>
        [Test]
        public void RestoredRecordIsNotRewritten([Values("通常", "BOM", "追加項目")] string kind)
        {
            File.WriteAllText(SavePath, Broken);
            var calls = new ProbeStore(new FileSaveStore(SavePath, SaveCodec.MaxFileBytes));
            var flow = SaveSteps.NewFlow(calls);
            SaveSteps.Choose(flow, SaveSteps.Remake);
            var config = new CoopConfig();
            var text = kind != "追加項目"
                ? SaveSteps.Saved(9)
                : SaveLines.Sign(
                    SaveLines.Header(SaveCodec.Kind, SaveCodec.Version, SaveCodec.Fingerprint(config)) +
                    SaveLines.Line("clears", "9") + SaveLines.Line("extra", "残す"));
            File.WriteAllText(SavePath, text, new UTF8Encoding(kind == "BOM"));
            var before = File.ReadAllBytes(SavePath);
            var reads = calls.ReadCalls;
            flow.TakeEvents();
            SaveSteps.Choose(flow, "つくりなおす");

            Assert.That(File.ReadAllBytes(SavePath), Is.EqualTo(before));
            calls.AssertOnlyRead();
            Assert.That(calls.ReadCalls, Is.EqualTo(reads + 1));
            Assert.That(SaveSteps.SaveEvents(flow), Is.Empty, "書いていないので、保存したとは知らせない");
            Assert.That(flow.Clears, Is.EqualTo(9));
            Assert.That(flow.Notice, Is.Null);
            Assert.That(flow.CurrentItems[flow.Cursor], Is.EqualTo("記録を読めました"));
            Assert.That(flow.RemakeBody, Does.Contain("通算クリア 9回"));
            Assert.That(flow.RemakeBody.Contains("保存しました", StringComparison.Ordinal), Is.False);
            SaveSteps.Choose(flow, "もどる");
            Assert.That(flow.ShowsSaveItems, Is.False);

            SaveSteps.Clear(flow);
            Assert.That(calls.WriteCalls, Is.EqualTo(1));
            Assert.That(SaveSteps.NewFlow(calls).Clears, Is.EqualTo(10), "次のクリアは、戻った記録に足す");
        }

        /// <summary>読むたびに違う結果が返っても、確認の後の最初の読み直しだけで決め、もう一度は読まない。</summary>
        [Test]
        public void OnlyTheFirstReadAfterTheAnswerDecides(
            [Values("正常", "破損", "消失", "読めない")] string first,
            [Values("正常", "破損", "消失", "読めない")] string second,
            [Values(0, 2)] int unsaved)
        {
            var memory = new MemorySaveStore { Content = Broken };
            var script = new ScriptedReadStore(memory);
            var store = new ProbeStore(script) { DeleteThrows = true };
            var flow = SaveSteps.NewFlow(store);
            for (var i = 0; i < unsaved; i++) { SaveSteps.Clear(flow); }
            SaveSteps.Choose(flow, SaveSteps.Remake);
            script.Script(State(first), State(second));
            var reads = store.ReadCalls;
            flow.TakeEvents();
            SaveSteps.Choose(flow, "つくりなおす");

            Assert.That(store.ReadCalls, Is.EqualTo(reads + 1));
            int? written = first switch
            {
                "正常" when unsaved == 0 => null,
                "正常" => 9 + unsaved,
                "読めない" => null,
                _ => unsaved,
            };
            Assert.That(store.WriteCalls, Is.EqualTo(written == null ? 0 : 1));
            Assert.That(memory.Content, Is.EqualTo(written is { } count ? SaveSteps.Saved(count) : Broken));
            Assert.That(SaveSteps.SaveEvents(flow), Is.EqualTo(
                written != null ? new[] { FlowEvent.Saved }
                : first == "読めない" ? new[] { FlowEvent.SaveFailed }
                : Array.Empty<FlowEvent>()));
            Assert.That(flow.Clears, Is.EqualTo((first == "正常" ? 9 : 0) + unsaved));
            Assert.That((flow.Notice ?? "").Contains("未保存", StringComparison.Ordinal), Is.EqualTo(first == "読めない" && unsaved > 0));
        }

        private static ScriptedRead State(string name) => name switch
        {
            "正常" => ScriptedRead.Loaded(SaveSteps.Saved(9)),
            "破損" => ScriptedRead.Loaded(Broken),
            "消失" => ScriptedRead.Missing,
            _ => ScriptedRead.Failed("ロック中"),
        };
    }
}
