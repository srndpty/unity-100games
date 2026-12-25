using System;
using System.Collections.Generic;
using System.Globalization;
using Game.Core;
using NUnit.Framework;
using SaveText.TestSupport;

namespace Game.App.Tests
{
    /// <summary>
    /// 2 つの保存先の簡単な参照モデルと、固定シードの操作列の照合。モデルは「ディスクの中身」「最後に見た状態」と、
    /// 保存済みの記録・まだ保存できていないクリアの一覧を別々に持ち、製品の SaveSlot・TallySave・合算は使わない。
    /// </summary>
    public sealed class SaveModelTests
    {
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

            public Disk(ProbeStore store, bool guardsFound)
            {
                (Store, Content, _guardsFound) = (store, store.Content, guardsFound);
                Seen = ReadFails ? Seen.Unreadable : Content == null ? Seen.Missing : IsBroken ? Seen.Broken : Seen.Own;
            }

            public ProbeStore Store { get; }

            public string? Content { get; set; }

            public Seen Seen { get; set; }

            public int Writes { get; private set; }

            public bool Free => Seen is Seen.Missing or Seen.Own;

            private bool ReadFails => Store.ReadFailure != null || Store.ReadThrows;

            private bool IsBroken => Content is SaveSteps.BrokenSave or SaveSteps.BrokenSave2 or SaveSteps.BrokenRecords;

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
                if (Store.WriteFailure != null || Store.WriteThrows) { return false; }
                (Content, Seen) = (content, Seen.Own);
                return true;
            }
        }

        private sealed class Model
        {
            public Model(ProbeStore save, ProbeStore records)
            {
                (Save, Records) = (new Disk(save, guardsFound: true), new Disk(records, guardsFound: false));
                if (Records.Seen == Seen.Own) { ReadStored(); }
            }

            public Disk Save { get; }

            public Disk Records { get; }

            /// <summary>まだ保存できていないクリア（1 回ずつ）。</summary>
            public List<(long Ticks, int Caught)> Pending { get; } = new();

            public FlowScreen Screen { get; set; } = FlowScreen.Title;

            public string? Asked { get; private set; }

            public int Saves { get; private set; }

            private long _clears;
            private long _best;
            private long _caught;

            public (int Clears, long Ticks, int Caught) Total
            {
                get
                {
                    var (clears, best, caught) = (_clears + Pending.Count, _best, _caught);
                    foreach (var p in Pending)
                    {
                        if (best == 0 || p.Ticks < best) { best = p.Ticks; }
                        if (p.Caught > caught) { caught = p.Caught; }
                    }

                    return (clears > int.MaxValue ? int.MaxValue : (int)clears, best, (int)caught);
                }
            }

            public void Clear(long ticks, int caught)
            {
                Pending.Add((ticks, caught));
                Screen = FlowScreen.Result;
                Retry();
            }

            public void Retry()
            {
                RereadRecords();
                if (Records.Free) { WriteRecords(); }
            }

            public void Remake()
            {
                RereadRecords();
                var allowed = Records.Free ? Pending.Count > 0 : Records.Seen is Seen.Broken or Seen.Vanished;
                if (allowed) { WriteRecords(); }
            }

            public void ToTitle()
            {
                Screen = FlowScreen.Title;
                Save.Reread();
                RereadRecords();
            }

            public void SaveHere(string text)
            {
                Save.Reread();
                if (Save.Free) { WriteSave(text); }
                else if (Save.Seen != Seen.Unreadable) { (Asked, Screen) = (Save.Content, FlowScreen.SaveOverwriteConfirm); }
            }

            public void Overwrite(string text)
            {
                var before = Save.Seen;
                Save.Reread();
                Screen = FlowScreen.CenterMenu;
                if (Save.Seen == before && Save.Content == Asked) { WriteSave(text); }
            }

            public bool Continue()
            {
                Save.Reread();
                if (Save.Seen is not (Seen.Own or Seen.Found)) { return false; }
                (Save.Seen, Screen) = (Seen.Own, FlowScreen.CenterMenu);
                return true;
            }

            private void WriteSave(string text)
            {
                if (Save.Write(text)) { Saves++; }
            }

            private void WriteRecords()
            {
                var t = Total;
                if (!Records.Write(new Records(t.Clears, t.Ticks, t.Caught).Encode())) { return; }
                (_clears, _best, _caught) = t;
                Pending.Clear();
            }

            /// <summary>読めた後と、初めから無かったときは、もう読まない（単一ライター）。</summary>
            private void RereadRecords()
            {
                if (Records.Free) { return; }
                Records.Reread();
                if (Records.Seen == Seen.Own) { ReadStored(); }
            }

            /// <summary>ディスクの文字列を、製品のコードを使わずに読む。</summary>
            private void ReadStored()
            {
                long Value(string key)
                {
                    foreach (var line in Records.Content!.Split('\n'))
                    {
                        if (line.StartsWith(key + "=", StringComparison.Ordinal)) { return long.Parse(line.AsSpan(key.Length + 1), NumberStyles.None, CultureInfo.InvariantCulture); }
                    }

                    throw new InvalidOperationException(key);
                }

                (_clears, _best, _caught) = (Value("clears"), Value("best_ticks"), Value("best_caught"));
            }
        }

        private readonly Dictionary<string, int> _count = new(StringComparer.Ordinal);
        private static readonly string[] _saves = { SaveSteps.Adventure(seed: 7), SaveSteps.Adventure(seed: 8, caught: 4) };
        private static readonly string[] _recordFiles =
        {
            new Records(10, 30_000, 3).Encode(), new Records(int.MaxValue - 2, 9_000, 1).Encode(), Records.Empty.Encode(),
        };

        [Test]
        public void RandomOperationsMatchTheModel([Range(1, 24)] int seed)
        {
            var random = new Dice(seed);
            var save = new ProbeStore(new[] { null, _saves[0], SaveSteps.BrokenSave }[seed % 3]) { ReadFailure = seed % 4 == 0 ? SaveSteps.Locked : null };
            var records = new ProbeStore(new[] { null, _recordFiles[0], SaveSteps.BrokenRecords, _recordFiles[1] }[seed / 3 % 4]) { ReadFailure = seed % 5 == 0 ? SaveSteps.Locked : null };
            var model = new Model(save, records);
            var flow = SaveSteps.NewFlow(save, records);
            var log = new List<string>();
            _count.Clear();
            for (int i = 0; i < 400; i++)
            {
                var op = Outside(random, model.Save, _saves, SaveSteps.BrokenSave, "冒険", model.Screen == FlowScreen.SaveOverwriteConfirm, model.Save.Seen != Seen.Own)
                    ?? Outside(random, model.Records, _recordFiles, SaveSteps.BrokenRecords, "記録", model.Screen == FlowScreen.RecordConfirm, !model.Records.Free)
                    ?? Step(random, model, flow);
                log.Add(op);
                _count[op] = _count.TryGetValue(op, out var n) ? n + 1 : 1;
                var trace = $"{i}: {string.Join(" → ", log.GetRange(Math.Max(0, log.Count - 12), Math.Min(12, log.Count)))}";
                Assert.That(flow.Screen, Is.EqualTo(model.Screen), trace);
                Assert.That(save.Content, Is.EqualTo(model.Save.Content), trace);
                Assert.That(records.Content, Is.EqualTo(model.Records.Content), trace);
                Assert.That((save.WriteCalls, records.WriteCalls), Is.EqualTo((model.Save.Writes, model.Records.Writes)), trace);
                Assert.That((save.DeleteCalls, records.DeleteCalls, flow.Cues.Save), Is.EqualTo((0, 0, model.Saves)), trace);
                Assert.That(SaveSteps.Numbers(flow.Records), Is.EqualTo(model.Total), trace);
                Assert.That(flow.HasUnsavedRecords, Is.EqualTo(model.Pending.Count > 0), trace);
                Assert.That(flow.RecordNotice.Contains($"クリアが {model.Pending.Count} 回", StringComparison.Ordinal), Is.EqualTo(model.Pending.Count > 0), trace);
                if (model.Screen == FlowScreen.Title) { Assert.That(SaveSteps.Has(flow, SaveSteps.Continue), Is.EqualTo(model.Save.Seen is Seen.Own or Seen.Found), trace); }
                if (model.Screen is FlowScreen.Title or FlowScreen.Result)
                {
                    var remake = model.Records.Seen is Seen.Broken or Seen.Vanished && (model.Pending.Count > 0 || model.Screen == FlowScreen.Title);
                    Assert.That(SaveSteps.Has(flow, SaveSteps.Retry), Is.EqualTo(model.Pending.Count > 0), trace);
                    Assert.That(SaveSteps.Has(flow, SaveSteps.Remake), Is.EqualTo(remake), trace);
                }
            }

            foreach (var op in new[] { "クリア", "記録する", "タイトルへ" }) { Assert.That(_count.ContainsKey(op), Is.True, op); }
        }

        /// <summary>外の変化。自分のものになったファイルの中身は外から変わらない（単一ライター）。確認の間は、入れ替わりを多めに起こす。</summary>
        private static string? Outside(Dice random, Disk disk, string[] valid, string broken, string name, bool confirming, bool canChange)
        {
            var store = disk.Store;
            switch (random.Next(confirming ? 8 : 24))
            {
                case 0:
                    var read = random.Next(4);
                    store.ReadFailure = read == 0 ? SaveSteps.Locked : null;
                    store.ReadThrows = read == 1;
                    return name + (read == 0 ? "を読めなくする" : read == 1 ? "を読むと例外" : "を読めるようにする");
                case 1:
                    var write = random.Next(4);
                    store.WriteFailure = write == 0 ? SaveSteps.Full : null;
                    store.WriteThrows = write == 1;
                    return name + (write == 0 ? "を書けなくする" : write == 1 ? "を書くと例外" : "を書けるようにする");
                case 2 when canChange:
                case 3 when confirming && canChange:
                    var next = random.Next(valid.Length + 2);
                    store.Content = disk.Content = next < valid.Length ? valid[next] : next == valid.Length ? broken : null;
                    return name + (next < valid.Length ? $"が {next} になる" : next == valid.Length ? "が壊れる" : "が消える");
                default:
                    return null;
            }
        }

        /// <summary>保存先の例外は入口から元のまま伝わる。操作はどれも、保存先を使うのが最後なので、受け止めた後の状態を比べられる。</summary>
        private static void Do(Action act)
        {
            try
            {
                act();
            }
            catch (Exception error) when (error is NotSupportedException or AggregateException)
            {
            }
        }

        private static string Step(Dice random, Model model, KeeperFlow flow)
        {
            switch (model.Screen)
            {
                case FlowScreen.Title:
                    return Title(random, model, flow);
                case FlowScreen.CenterMenu:
                    if (random.Next(3) > 0)
                    {
                        Do(() => SaveSteps.Choose(flow, SaveSteps.SaveItem));
                        model.SaveHere(SaveSteps.Text(flow.World!));
                        SaveSteps.Read(flow);
                        return "記録する";
                    }

                    SaveSteps.Key(flow, InputButton.Cancel);
                    SaveSteps.Boost(flow.World!);
                    flow.World!.AddPlayTicks(random.Next(40_000));
                    SaveSteps.SetCaught(flow.World, random.Next(1 << AppLab.Data.Species.Count));
                    Do(() => SaveSteps.Finish(flow));
                    model.Clear(flow.World.PlayTicks, flow.World.CaughtCount);
                    return "クリア";
                case FlowScreen.Result:
                    if (model.Pending.Count > 0 && random.Next(3) > 0)
                    {
                        if (SaveSteps.Has(flow, SaveSteps.Remake) && random.Next(2) == 0) { return OpenRemake(model, flow); }
                        Do(() => SaveSteps.Choose(flow, SaveSteps.Retry));
                        model.Retry();
                        return "保存しなおす";
                    }

                    Do(() => SaveSteps.Choose(flow, SaveSteps.ToTitle));
                    model.ToTitle();
                    return "タイトルへ";
                case FlowScreen.SaveOverwriteConfirm:
                    if (random.Next(3) == 0)
                    {
                        SaveSteps.Key(flow, random.Next(2) == 0 ? InputButton.Cancel : InputButton.Confirm);
                        model.Screen = FlowScreen.CenterMenu;
                        return "上書きをやめる";
                    }

                    SaveSteps.Now(flow, InputButton.Down);
                    Do(() => SaveSteps.Key(flow, InputButton.Confirm));
                    model.Overwrite(SaveSteps.Text(flow.World!));
                    SaveSteps.Read(flow);
                    return "上書きする";
                default:
                    var cancel = random.Next(3) == 0;
                    if (!cancel) { SaveSteps.Now(flow, InputButton.Down); }
                    Do(() => SaveSteps.Key(flow, cancel ? InputButton.Cancel : InputButton.Confirm));
                    model.Screen = _remakeFrom;
                    if (!cancel) { model.Remake(); }
                    return cancel ? "つくりなおしをやめる" : "つくりなおす";
            }
        }

        [ThreadStatic]
        private static FlowScreen _remakeFrom;

        private static string OpenRemake(Model model, KeeperFlow flow)
        {
            _remakeFrom = model.Screen;
            SaveSteps.Choose(flow, SaveSteps.Remake);
            model.Screen = FlowScreen.RecordConfirm;
            return "つくりなおしを選ぶ";
        }

        private static string Title(Dice random, Model model, KeeperFlow flow)
        {
            if (SaveSteps.Has(flow, SaveSteps.Remake) && random.Next(4) == 0) { return OpenRemake(model, flow); }
            if (model.Pending.Count > 0 && random.Next(4) == 0)
            {
                Do(() => SaveSteps.Choose(flow, SaveSteps.Retry));
                model.Retry();
                return "タイトルで保存しなおす";
            }

            switch (random.Next(3))
            {
                case 0:
                    SaveSteps.Choose(flow, "あそびかた");
                    Do(() => SaveSteps.Key(flow, InputButton.Cancel));
                    model.ToTitle();
                    return "あそびかた";
                case 1 when SaveSteps.Has(flow, SaveSteps.Continue):
                    Do(() => SaveSteps.Choose(flow, SaveSteps.Continue));
                    if (!model.Continue()) { return "つづきからできない"; }
                    SaveSteps.OpenCenter(flow);
                    return "つづきから";
                default:
                    SaveSteps.StartNew(flow);
                    SaveSteps.OpenCenter(flow);
                    model.Screen = FlowScreen.CenterMenu;
                    return "はじめから";
            }
        }
    }
}
