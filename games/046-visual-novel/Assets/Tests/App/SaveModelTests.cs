using System;
using System.Collections.Generic;
using Game.Core.Runtime;
using Game.Core.Save;
using NUnit.Framework;
using SaveText.TestSupport;

namespace Game.App.Tests
{
    /// <summary>
    /// 2 つの保存先の簡単な参照モデルと、固定シードの操作列の照合。モデルはファイルごとに「ディスクの中身」と「最後に見た状態」を別々に持ち、
    /// 製品の SaveSlot・SnapshotSave・ReadLog の合算は使わない。既読は文と結末の ID の集合で持つ。
    /// </summary>
    public sealed class SaveModelTests
    {
        private const string BrokenRead = "kind=read\nversion=1\nbroken\n";

        /// <summary>どの環境でも同じ列になる小さな乱数（xorshift）。</summary>
        private sealed class Dice
        {
            private uint _state;

            public Dice(int seed) => _state = unchecked((uint)seed * 2654435769u) | 1u;

            public int Next(int count)
            {
                _state ^= _state << 13;
                _state ^= _state >> 17;
                _state ^= _state << 5;
                return (int)((_state >> 8) % (uint)count);
            }
        }

        private enum Seen
        {
            Missing,
            Own,
            Found,
            Unreadable,
            Broken,
            Vanished,
        }

        /// <summary>1 つのファイルと、それについて最後に見たこと。</summary>
        private sealed class Disk
        {
            private readonly bool _guardsFound;

            public Disk(string? content, bool readFails, bool guardsFound)
            {
                (Content, ReadFails, _guardsFound) = (content, readFails, guardsFound);
                Seen = readFails ? Seen.Unreadable : content == null ? Seen.Missing : IsBroken ? Seen.Broken : Seen.Own;
            }

            public string? Content { get; set; }

            public bool ReadFails { get; set; }

            public bool WriteFails { get; set; }

            public Seen Seen { get; set; }

            public int Writes { get; private set; }

            public bool Free => Seen is Seen.Missing or Seen.Own;

            private bool IsBroken => Content is SaveSteps.Broken or SaveSteps.Broken2 or BrokenRead;

            public void Reread()
            {
                if (ReadFails) { Seen = Seen.Unreadable; }
                else if (Content == null) { Seen = Seen is Seen.Missing or Seen.Own or Seen.Found ? Seen.Missing : Seen.Vanished; }
                else if (IsBroken) { Seen = Seen.Broken; }
                else { Seen = Seen == Seen.Own || !_guardsFound ? Seen.Own : Seen.Found; }
            }

            public bool Write(string content)
            {
                Writes++;
                if (WriteFails) { return false; }
                (Content, Seen) = (content, Seen.Own);
                return true;
            }
        }

        private sealed class Model
        {
            private readonly CompiledScript _script = AppLab.Script;

            public Model(Disk quick, Disk read)
            {
                (Quick, Read) = (quick, read);
                if (read.Seen == Seen.Own) { Merge(); }
            }

            public Disk Quick { get; }

            public Disk Read { get; }

            /// <summary>読んだ文と、「.」を付けた着いた結末。</summary>
            public HashSet<string> Known { get; } = new(StringComparer.Ordinal);

            public bool Dirty { get; set; }

            public FlowScreen Screen { get; set; } = FlowScreen.Title;

            public string? Story { get; set; }

            public string? Asked { get; private set; }

            /// <summary>クイックセーブの保存が成功した回数。</summary>
            public int Saves { get; private set; }

            public void Mark(string id) => Dirty |= Known.Add(id);

            public void SaveRead()
            {
                if (!Dirty && Read.Free) { return; }
                RereadLog();
                if (Read.Free && Dirty && Read.Write(Text())) { Dirty = false; }
            }

            public void Remake()
            {
                RereadLog();
                var allowed = Read.Free ? Dirty : Read.Seen is Seen.Broken or Seen.Vanished;
                if (allowed && Read.Write(Text())) { Dirty = false; }
            }

            public void ToTitle()
            {
                (Story, Screen) = (null, FlowScreen.Title);
                SaveRead();
                Quick.Reread();
            }

            public void SaveQuick()
            {
                Quick.Reread();
                if (Quick.Free) { WriteQuick(); }
                else if (Quick.Seen != Seen.Unreadable) { (Asked, Screen) = (Quick.Content, FlowScreen.QuickOverwriteConfirm); }
            }

            public void Overwrite()
            {
                var before = Quick.Seen;
                Quick.Reread();
                Screen = FlowScreen.Reading;
                if (Quick.Seen == before && Quick.Content == Asked) { WriteQuick(); }
            }

            public bool LoadQuick()
            {
                Quick.Reread();
                if (Quick.Seen is not (Seen.Own or Seen.Found)) { return false; }
                (Quick.Seen, Story, Screen) = (Seen.Own, Quick.Content, FlowScreen.Reading);
                return true;
            }

            private void WriteQuick()
            {
                if (Quick.Write(Story!)) { Saves++; }
            }

            private void RereadLog()
            {
                Read.Reread();
                if (Read.Seen == Seen.Own) { Merge(); }
            }

            /// <summary>ディスクの文字列を、製品のコードを使わずに読む。</summary>
            private void Merge()
            {
                foreach (var line in Read.Content!.Split('\n'))
                {
                    var at = line.IndexOf('=', StringComparison.Ordinal);
                    if (line.StartsWith("read.", StringComparison.Ordinal) && !line.StartsWith("read.count=", StringComparison.Ordinal)) { Known.Add(line.Substring(at + 1)); }
                    else if (line.StartsWith("ending.", StringComparison.Ordinal) && line.EndsWith("=1", StringComparison.Ordinal)) { Known.Add(line.Substring(6, at - 6)); }
                }
            }

            private string Text() => TextOf(_script, Known);
        }

        /// <summary>集合を書いたときのファイル。符号化だけは製品のもの（形式は固定値で確かめている）。</summary>
        private static string TextOf(CompiledScript script, HashSet<string> known)
        {
            var log = new ReadLog(script);
            foreach (var id in script.TextIds)
            {
                if (known.Contains(id)) { log.MarkRead(id); }
            }

            for (int i = 0; i < script.Endings.Count; i++)
            {
                if (known.Contains("." + script.Endings[i].Id)) { log.MarkEnding(i); }
            }

            return NovelSaveCodec.EncodeRead(log);
        }

        private readonly Dictionary<string, int> _count = new(StringComparer.Ordinal);

        [Test]
        public void RandomOperationsMatchTheModel([Range(1, 24)] int seed)
        {
            var random = new Dice(seed);
            var quicks = new[] { SaveSteps.QuickAt(0), SaveSteps.QuickAt(1), SaveSteps.QuickAt(2, 5) };
            var reads = new[] { SaveSteps.ReadAfter("bad"), SaveSteps.ReadAfter("truth"), NovelSaveCodec.EncodeRead(new ReadLog(AppLab.Script)) };
            var model = new Model(
                new Disk(new[] { null, quicks[0], SaveSteps.Broken }[seed % 3], seed % 4 == 0, guardsFound: true),
                new Disk(new[] { null, reads[0], BrokenRead, reads[2] }[seed / 3 % 4], seed % 5 == 0, guardsFound: false));
            var quick = new ProbeStore(model.Quick.Content) { ReadFailure = model.Quick.ReadFails ? SaveSteps.Locked : null };
            var read = new ProbeStore(model.Read.Content) { ReadFailure = model.Read.ReadFails ? SaveSteps.Locked : null };
            var flow = SaveSteps.NewFlow(quick, read);
            var log = new List<string>();
            _count.Clear();
            for (int i = 0; i < 700; i++)
            {
                var op = Outside(random, model.Quick, quick, quicks, SaveSteps.Broken, "クイック", model.Screen == FlowScreen.QuickOverwriteConfirm)
                    ?? Outside(random, model.Read, read, reads, BrokenRead, "既読", model.Screen == FlowScreen.ReadLogConfirm)
                    ?? Step(random, model, flow);
                log.Add(op);
                _count[op] = _count.TryGetValue(op, out var n) ? n + 1 : 1;
                var trace = $"{i}: {string.Join(" → ", log.GetRange(Math.Max(0, log.Count - 12), Math.Min(12, log.Count)))}";
                Assert.That(flow.Screen, Is.EqualTo(model.Screen), trace);
                Assert.That(quick.Content, Is.EqualTo(model.Quick.Content), trace);
                Assert.That(read.Content, Is.EqualTo(model.Read.Content), trace);
                Assert.That((quick.WriteCalls, read.WriteCalls), Is.EqualTo((model.Quick.Writes, model.Read.Writes)), trace);
                Assert.That((quick.DeleteCalls, read.DeleteCalls, flow.Cues.Save), Is.EqualTo((0, 0, model.Saves)), trace);
                Assert.That(flow.Runner == null || flow.Screen == FlowScreen.Result ? null : SaveSteps.Story(flow), Is.EqualTo(model.Story), trace);
                Assert.That(NovelSaveCodec.EncodeRead(flow.Log), Is.EqualTo(TextOf(AppLab.Script, model.Known)), trace);
                if (model.Screen == FlowScreen.Title)
                {
                    Assert.That(flow.TitleItems[NovelFlow.TitleContinue].Enabled, Is.EqualTo(model.Quick.Seen is Seen.Own or Seen.Found), trace);
                    Assert.That(flow.TitleItems.Count == 5, Is.EqualTo(model.Read.Seen is Seen.Broken or Seen.Vanished), trace);
                }
            }

            foreach (var op in new[] { "進む", "クイックセーブ", "ロード" }) { Assert.That(_count.ContainsKey(op), Is.True, op); }
        }

        /// <summary>外の変化。自分のクイックセーブの中身は外から変わらない（単一ライター）。確認の間は、入れ替わりを多めに起こす。</summary>
        private static string? Outside(Dice random, Disk disk, ProbeStore store, string[] valid, string broken, string name, bool confirming)
        {
            switch (random.Next(confirming ? 8 : 24))
            {
                case 0:
                    disk.ReadFails = !disk.ReadFails;
                    store.ReadFailure = disk.ReadFails ? SaveSteps.Locked : null;
                    return name + (disk.ReadFails ? "を読めなくする" : "を読めるようにする");
                case 1:
                    disk.WriteFails = !disk.WriteFails;
                    store.WriteFailure = disk.WriteFails ? "容量が足りません" : null;
                    return name + (disk.WriteFails ? "を書けなくする" : "を書けるようにする");
                case 2 when disk.Seen != Seen.Own:
                case 3 when confirming:
                    var next = random.Next(valid.Length + 2);
                    store.Content = disk.Content = next < valid.Length ? valid[next] : next == valid.Length ? broken : null;
                    return name + (next < valid.Length ? $"が {next} になる" : next == valid.Length ? "が壊れる" : "が消える");
                default:
                    return null;
            }
        }

        private static string Step(Dice random, Model model, NovelFlow flow)
        {
            switch (model.Screen)
            {
                case FlowScreen.Title:
                    if (model.Read.Seen is Seen.Broken or Seen.Vanished && random.Next(2) == 0)
                    {
                        SaveSteps.Click(flow, NovelFlow.TitleRemake);
                        model.Screen = FlowScreen.ReadLogConfirm;
                        return "つくりなおしを選ぶ";
                    }

                    switch (random.Next(3))
                    {
                        case 0:
                            SaveSteps.Click(flow, NovelFlow.TitleNew);
                            (model.Story, model.Screen) = (SaveSteps.Story(flow), FlowScreen.Reading);
                            return "はじめから";
                        case 1:
                            SaveSteps.Key(flow, InputButton.QuickLoad);
                            if (!model.LoadQuick()) { return "タイトルでロードできない"; }
                            return "ロード";
                        default:
                            SaveSteps.Click(flow, NovelFlow.TitleHowTo);
                            SaveSteps.Key(flow, InputButton.Cancel);
                            model.ToTitle();
                            return "操作説明";
                    }

                case FlowScreen.Reading:
                    switch (random.Next(8))
                    {
                        case 0:
                        case 1:
                            SaveSteps.Key(flow, InputButton.QuickSave);
                            model.SaveQuick();
                            return "クイックセーブ";
                        case 2:
                            SaveSteps.Key(flow, InputButton.QuickLoad);
                            return model.LoadQuick() ? "ロード" : "ロードできない";
                        case 3:
                            SaveSteps.ToTitle(flow);
                            model.ToTitle();
                            return "タイトルへ";
                        case 4:
                            flow.SaveReadLog();
                            model.SaveRead();
                            return "ウィンドウを閉じる";
                        default:
                            return Advance(random, model, flow);
                    }

                case FlowScreen.Result:
                    SaveSteps.Key(flow, InputButton.Confirm);
                    model.ToTitle();
                    return "結果を閉じる";
                default:
                    var quick = model.Screen == FlowScreen.QuickOverwriteConfirm;
                    if (random.Next(3) == 0)
                    {
                        if (random.Next(2) == 0) { SaveSteps.Key(flow, InputButton.Cancel); }
                        else { SaveSteps.Click(flow, 0); }
                        if (quick) { model.Screen = FlowScreen.Reading; }
                        else
                        {
                            model.Screen = FlowScreen.Title;
                            model.Quick.Reread();
                        }

                        return quick ? "上書きをやめる" : "つくりなおしをやめる";
                    }

                    SaveSteps.Click(flow, 1);
                    if (quick)
                    {
                        model.Overwrite();
                        return "上書きする";
                    }

                    model.Screen = FlowScreen.Title;
                    model.Remake();
                    model.Quick.Reread();
                    return "つくりなおす";
            }
        }

        /// <summary>1〜40 の文を送るか、選択肢を選ぶ。</summary>
        private static string Advance(Dice random, Model model, NovelFlow flow)
        {
            SaveSteps.Rest(flow);
            var steps = 1 + random.Next(40);
            for (int i = 0; i < steps && !flow.IsChoice && flow.Screen == FlowScreen.Reading; i++)
            {
                model.Mark(flow.Runner!.Current.TextId);
                AppLab.Next(flow);
            }

            if (flow.IsChoice)
            {
                AppLab.Choose(flow, random.Next(flow.Options.Count));
                model.SaveRead();
            }

            if (flow.Screen == FlowScreen.Result)
            {
                model.Known.Add("." + AppLab.Script.Endings[flow.Runner!.EndingIndex].Id);
                model.Dirty = true;
                (model.Story, model.Screen) = (null, FlowScreen.Result);
                model.SaveRead();
                return "結末";
            }

            model.Story = SaveSteps.Story(flow);
            return "進む";
        }
    }
}
