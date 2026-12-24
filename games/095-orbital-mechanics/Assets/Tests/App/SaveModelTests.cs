using System;
using System.Collections.Generic;
using Game.Core;
using IntGeometry;
using NUnit.Framework;
using SaveText;
using SaveText.TestSupport;

namespace Game.App.Tests
{
    /// <summary>
    /// 簡単な参照モデルと固定シードの操作列の照合。モデルは「ディスクの中身」「今の進行」「失っても困らない進行」「最後に見たセーブの状態」を別々に持ち、
    /// 許していない上書きと、確かめていない破棄が起きないことを、操作ごとに確かめる。
    /// </summary>
    public sealed class SaveModelTests
    {
        /// <summary>モデルが覚える、最後に見たセーブ。Own は確かめずに上書きしてよいもの、Found は読めるが今の進行と関わりのないもの。</summary>
        private enum Seen
        {
            Missing,
            Own,
            Found,
            Unreadable,
            Broken,
            Vanished,
        }

        private sealed class Model
        {
            public string? Disk;
            public bool ReadFails;
            public bool WriteFails;
            public Seen Seen;
            public string Current = "";
            public string Kept = "";
            public int Cleared;
            public int Unsaved;
            public bool Failed;
            public int Writes;
            public FlowScreen Screen = FlowScreen.Title;
            private FlowScreen _from;
            private bool _leave;
            private string? _asked;

            public Model(string? disk, bool readFails)
            {
                Disk = disk;
                ReadFails = readFails;
                Seen = readFails ? Seen.Unreadable : disk == null ? Seen.Missing : IsBroken(disk) ? Seen.Broken : Seen.Own;
            }

            private static bool IsBroken(string disk) => disk == SaveSteps.Broken || disk == SaveSteps.Broken2;

            public void Reread() => Seen =
                ReadFails ? Seen.Unreadable :
                Disk == null ? (Seen is Seen.Missing or Seen.Own or Seen.Found ? Seen.Missing : Seen.Vanished) :
                IsBroken(Disk) ? Seen.Broken :
                Seen == Seen.Own ? Seen.Own : Seen.Found;

            public void ToTitle()
            {
                (Unsaved, Failed, Screen) = (0, false, FlowScreen.Title);
                Reread();
            }

            public void Begin(string content, int cleared)
            {
                Current = Kept = content;
                (Cleared, Unsaved, Failed) = (cleared, 0, false);
                Screen = cleared == 3 ? FlowScreen.Result : FlowScreen.Flight;
            }

            public void Achieve(string content)
            {
                Current = content;
                Cleared++;
                Unsaved++;
                Screen = FlowScreen.Victory;
                if (Seen != Seen.Own) { Reread(); }
                if (Seen is Seen.Own or Seen.Missing) { Write(false); }
                else { Failed = true; }
            }

            public void Save(bool leave)
            {
                if (Seen != Seen.Own) { Reread(); }
                if (Seen == Seen.Unreadable) { Failed = true; }
                else if (Seen is Seen.Own or Seen.Missing) { Write(leave); }
                else { (_from, _leave, _asked, Screen) = (Screen, leave, Disk, FlowScreen.OverwriteConfirm); }
            }

            public void Leave()
            {
                if (Current == Kept) { ToTitle(); }
                else { (_from, Screen) = (Screen, FlowScreen.DiscardConfirm); }
            }

            public void Cancel() => Screen = _from;

            public void ConfirmOverwrite()
            {
                var before = Seen;
                Reread();
                Screen = _from;
                if (Seen == before && Disk == _asked) { Write(_leave); }
                else { Failed = true; }
            }

            private void Write(bool leave)
            {
                Writes++;
                if (WriteFails)
                {
                    Failed = true;
                    return;
                }

                Disk = Kept = Current;
                (Seen, Unsaved, Failed) = (Seen.Own, 0, false);
                if (leave) { ToTitle(); }
            }
        }

        [Test]
        public void RandomOperationsMatchTheModel([Range(1, 24)] int seed)
        {
            var a = SaveSteps.Cleared(1);
            var other = SaveSteps.Cleared(2);
            var starts = new[] { null, a, SaveSteps.Broken };
            var model = new Model(starts[seed % 3], seed % 4 == 0);
            var store = new ProbeStore(model.Disk);
            store.Memory.ReadFailure = model.ReadFails ? SaveSteps.Locked : null;
            var flow = SaveSteps.NewFlow(store);
            var random = new SeededRandom(seed);
            var log = new List<string>();
            for (var i = 0; i < 400; i++)
            {
                log.Add(Step(random, model, store.Memory, flow, a, other));
                var trace = $"シード {seed} の {i}: {string.Join(" → ", log.GetRange(Math.Max(0, log.Count - 12), Math.Min(12, log.Count)))}";
                Assert.That(flow.Screen, Is.EqualTo(model.Screen), trace);
                Assert.That((store.Memory.Content, store.WriteCalls, store.DeleteCalls), Is.EqualTo((model.Disk, model.Writes, 0)), trace);
                Assert.That(flow.FoundSave, Is.EqualTo(model.Seen == Seen.Found), trace);
                Assert.That((flow.UnsavedRecords, flow.SaveFailed), Is.EqualTo((model.Unsaved, model.Failed)), trace);
                if (model.Screen == FlowScreen.Title)
                {
                    Assert.That(flow.HasSave, Is.EqualTo(model.Seen is Seen.Own or Seen.Found), trace);
                }
                else
                {
                    Assert.That(Content(flow), Is.EqualTo(model.Current), trace);
                    Assert.That(flow.HasUnsaved, Is.EqualTo(model.Current != model.Kept), trace);
                }
            }

            int Count(string op) => log.FindAll(x => x == op).Count;
            Assert.That(Count("上書きする") > 0 && Count("捨てる") > 0 && Count("達成") > 5, Is.True, string.Join(" → ", log));
        }

        /// <summary>今の進行がどう保存されるべきかを、公開している状態だけから組み立てる。</summary>
        private static string Content(OrbitFlow flow)
        {
            var records = new Spacecraft?[flow.MissionCount];
            var cleared = 0;
            for (var i = 0; i < records.Length; i++)
            {
                records[i] = flow.RecordAt(i);
                cleared += records[i] == null ? 0 : 1;
            }

            var onPad = cleared < 3 && (cleared > flow.Mission || flow.Ship.Stopped);
            return SaveCodec.Encode(
                flow.Config, records, Math.Min(cleared, 2), onPad ? new Spacecraft(flow.Config) : flow.Ship, flow.TotalFlightTicks);
        }

        private static int ClearedIn(string content) =>
            Array.FindAll(content.Split('\n'), line => line.Contains("_shipHash=", StringComparison.Ordinal)).Length;

        /// <summary>飛行中のセーブから続けると、決定と同じ Tick に噴射なしで 1 歩進む（移行前から）。</summary>
        private static string AfterResume(string content)
        {
            var config = new OrbitConfig();
            Assert.That(SaveCodec.TryDecode(content, config, out var records, out var mission, out var ship, out var ticks, out var reason), Is.True, reason);
            if (ClearedIn(content) < 3 && ship!.Tick > 0)
            {
                ship.Step(new FlightIntent(0, 1000, false));
                ticks++;
            }

            return SaveCodec.Encode(config, records!, mission, ship!.Stopped ? new Spacecraft(config) : ship, ticks);
        }

        private static string Step(SeededRandom random, Model model, MemorySaveStore store, OrbitFlow flow, string a, string other)
        {
            // 外の変化。自分のセーブの中身は、外から変わらない（単一ライター）
            var outside = random.Next(12);
            if (outside == 0)
            {
                model.ReadFails = !model.ReadFails;
                store.ReadFailure = model.ReadFails ? SaveSteps.Locked : null;
                return model.ReadFails ? "読めなくなる" : "読めるようになる";
            }

            if (outside == 1)
            {
                model.WriteFails = !model.WriteFails;
                store.WriteFailure = model.WriteFails ? "容量が足りません" : null;
                return model.WriteFails ? "書けなくなる" : "書けるようになる";
            }

            // 確認の間の入れ替わりは、画面にいる時間が短いので多めに起こす
            if ((outside == 2 || (outside < 6 && model.Screen == FlowScreen.OverwriteConfirm)) && model.Seen != Seen.Own)
            {
                var kind = random.Next(5);
                store.Content = model.Disk = new[] { null, a, other, SaveSteps.Broken, SaveSteps.Broken2 }[kind];
                return new[] { "消える", "A が現れる", "B が現れる", "壊れる", "別に壊れる" }[kind];
            }

            switch (model.Screen)
            {
                case FlowScreen.Title:
                    switch (random.Next(3))
                    {
                        case 0:
                            SaveSteps.StartNew(flow);
                            model.Begin(Content(flow), 0);
                            return "最初から";
                        case 1 when model.Seen != Seen.Missing:
                            var asked = model.Seen is Seen.Own or Seen.Found;
                            SaveSteps.Pick(flow, asked ? Texts.Continue : Texts.Reread);
                            model.Reread();
                            if (asked && model.Seen is Seen.Own or Seen.Found)
                            {
                                model.Begin(model.Disk!, ClearedIn(model.Disk!));
                                model.Current = AfterResume(model.Disk!);
                                model.Seen = Seen.Own;
                                return "つづきから";
                            }

                            return "読み直す";
                        default:
                            SaveSteps.Pick(flow, Texts.HowTo);
                            SaveSteps.Tap(flow, FlowKey.Back);
                            model.ToTitle();
                            return "あそびかた";
                    }

                case FlowScreen.Flight:
                    switch (random.Next(5))
                    {
                        case 0:
                            SaveSteps.Launch(flow);
                            model.Current = Content(flow);
                            return "飛ぶ";
                        case 1:
                            SaveSteps.Tap(flow, FlowKey.Retry);
                            model.Current = Content(flow);
                            return "リトライ";
                        case 2:
                            SaveSteps.Achieve(flow);
                            model.Achieve(Content(flow));
                            return "達成";
                        case 3:
                            flow.FocusLost();
                            model.Screen = FlowScreen.Paused;
                            return "フォーカス喪失";
                        default:
                            // 飛んでいる機体は、止めるまでに 1 Tick 進まない（同じ Tick の先に当たる）
                            SaveSteps.Tap(flow, FlowKey.Back);
                            model.Screen = FlowScreen.Paused;
                            return "一時停止";
                    }

                case FlowScreen.Victory:
                    SaveSteps.Next(flow);
                    model.Screen = model.Cleared == 3 ? FlowScreen.Result : FlowScreen.Flight;
                    return "次へ";
                case FlowScreen.Paused:
                    switch (random.Next(5))
                    {
                        case 0:
                            SaveSteps.Pause(flow, SaveSteps.PauseTitle);
                            model.Leave();
                            return "タイトルへ";
                        case 1:
                            SaveSteps.Tap(flow, FlowKey.Back);
                            model.Screen = FlowScreen.Flight;
                            model.Current = Content(flow);
                            return "再開";
                        case 2:
                            SaveSteps.Pause(flow, SaveSteps.PauseSaveAndTitle);
                            model.Save(leave: true);
                            return "保存してタイトルへ";
                        default:
                            SaveSteps.Pause(flow, SaveSteps.PauseSave);
                            model.Save(leave: false);
                            return "保存する";
                    }

                case FlowScreen.Result:
                    if (model.Failed)
                    {
                        if (random.Next(4) == 0)
                        {
                            SaveSteps.Pick(flow, 1);
                            model.Leave();
                            return "タイトルへ";
                        }

                        SaveSteps.Pick(flow, 0);
                        model.Save(leave: false);
                        return "再試行";
                    }

                    if (random.Next(2) == 0)
                    {
                        SaveSteps.Pick(flow, "もう一度");
                        model.Begin(Content(flow), 0);
                        return "もう一度";
                    }

                    SaveSteps.Pick(flow, "タイトルへ");
                    model.ToTitle();
                    return "タイトルへ";
                default:
                    var overwrite = model.Screen == FlowScreen.OverwriteConfirm;
                    if (random.Next(3) == 0)
                    {
                        // 確認を待つ間は何もしない（モデルも動かさない）
                        Assert.That(flow.SaveNow(), Is.False);
                        return "確認中の SaveNow";
                    }

                    if (random.Next(2) == 0)
                    {
                        if (random.Next(2) == 0) { SaveSteps.No(flow); }
                        else { SaveSteps.Tap(flow, FlowKey.Back); }
                        model.Cancel();
                        return "やめる";
                    }

                    SaveSteps.Yes(flow);
                    if (overwrite) { model.ConfirmOverwrite(); }
                    else { model.ToTitle(); }
                    return overwrite ? "上書きする" : "捨てる";
            }
        }
    }
}
