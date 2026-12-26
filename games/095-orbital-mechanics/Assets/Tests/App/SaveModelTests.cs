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

            /// <summary>失うと承知で始めたが、まだ置き換えていないファイルの中身と、確かめずに置き換えてよい残り回数。</summary>
            private string? _old;
            private int _permits;

            /// <summary>今の進行が最後に書いた中身。</summary>
            private string? _mine;

            /// <summary>最後に読んだか書いた中身。</summary>
            private string? _known;

            public Model(string? disk, bool readFails)
            {
                Disk = disk;
                ReadFails = readFails;
                _known = readFails ? null : disk;
                Seen = readFails ? Seen.Unreadable : disk == null ? Seen.Missing : IsBroken(disk) ? Seen.Broken : Seen.Own;
            }

            private static bool IsBroken(string disk) => disk == SaveSteps.Broken || disk == SaveSteps.Broken2;

            /// <summary>まだ進行がない（タイトルか、そこから開いた確認）。</summary>
            public bool NoWorld => Screen == FlowScreen.Title || (Screen == FlowScreen.NewGameConfirm && _from == FlowScreen.Title);

            /// <summary>「もう一度」の確認で見つけた別のセーブを守っている。</summary>
            public bool Guards => _old != null && _permits == 0;

            /// <summary>自分のセーブと思っている物が、読んだ後に外で替わっていない（替わった後に読まずに書くのは、単一ライターの前提の外）。</summary>
            public bool NothingUnseen => Seen != Seen.Own || Guards || Disk == _known;

            public void Reread()
            {
                _known = ReadFails ? null : Disk;
                Seen =
                    ReadFails ? Seen.Unreadable :
                    Disk == null ? (Seen is Seen.Missing or Seen.Own or Seen.Found ? Seen.Missing : Seen.Vanished) :
                    IsBroken(Disk) ? Seen.Broken :
                    Seen == Seen.Own ? Seen.Own : Seen.Found;
            }

            /// <summary>
            /// 「最初から」「もう一度」のために読み直す。結果画面で、知っていた物と違う正常なセーブに気づいたら、答えに関わらず、確かめるまで守る。
            /// 自分の書いた物に戻っていれば守らない。
            /// </summary>
            private void Discover()
            {
                var known = _old ?? _known;
                Reread();
                if (Screen != FlowScreen.Result) { return; }
                if (Seen != Seen.Own || Disk == _mine) { (_old, _permits) = (null, 0); }
                else if (Disk != known) { (_old, _permits) = (Disk, 0); }
            }

            public void ToTitle()
            {
                (Unsaved, Failed, Screen) = (0, false, FlowScreen.Title);
                Reread();
            }

            /// <summary>単一ライターの前提の外で、相手が入れ替わりうる場面か（今の進行がまだファイルを持っていない）。</summary>
            public bool FileMayChange => Seen != Seen.Own || _old != null || Screen is FlowScreen.Title or FlowScreen.NewGameConfirm
                || (Screen == FlowScreen.Result && !Failed);

            public void RequestNew(bool replay, string content)
            {
                Discover();
                if (Seen == Seen.Own && !(replay && _mine != null && Disk == _mine))
                {
                    (_from, _asked, Screen) = (Screen, Disk, FlowScreen.NewGameConfirm);
                    return;
                }

                // 自分の記録からの「もう一度」は、確かめずに始まるが、置き換えてよいのは同じく 1 回だけ
                var record = Seen == Seen.Own ? Disk : null;
                Begin(content, 0);
                (_old, _permits) = (record, record == null ? 0 : 1);
            }

            public void ConfirmNew(string content)
            {
                Screen = _from;
                Discover();
                if (Seen != Seen.Own || Disk != _asked) { return; }
                Begin(content, 0);
                (_old, _permits) = (_asked, 1);
            }

            /// <summary>前のセーブが残っていて、確かめずには書けない。読むたびに、残っている物を覚え直す。</summary>
            private bool Held()
            {
                if (_old == null) { return false; }
                var (promised, permits) = (_old, _permits);
                _permits = 0;
                Reread();
                _old = Seen == Seen.Own ? Disk : null;
                return _old != null && (permits == 0 || _old != promised);
            }

            public void Begin(string content, int cleared)
            {
                (_old, _permits, _mine) = (null, 0, null);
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
                Autosave();
            }

            public bool Autosave()
            {
                if (Held())
                {
                    Failed = true;
                    return false;
                }

                if (Seen != Seen.Own) { Reread(); }
                if (Seen is Seen.Own or Seen.Missing) { Write(false); }
                else { Failed = true; }
                return !Failed;
            }

            public void Save(bool leave)
            {
                if (Held())
                {
                    (_from, _leave, _asked, Screen) = (Screen, leave, Disk, FlowScreen.OverwriteConfirm);
                    return;
                }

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
                if (Seen == before && Disk == _asked)
                {
                    Write(_leave);
                    return;
                }

                if (_old != null) { _old = Seen == Seen.Own ? Disk : null; }
                Failed = true;
            }

            private void Write(bool leave)
            {
                Writes++;
                if (WriteFails)
                {
                    Failed = true;
                    return;
                }

                Disk = Kept = _mine = _known = Current;
                _old = null;
                (Seen, Unsaved, Failed) = (Seen.Own, 0, false);
                if (leave) { ToTitle(); }
            }
        }

        private static readonly string _one = SaveSteps.Cleared(1);
        private static readonly string _two = SaveSteps.Cleared(2);
        private static readonly string _complete = SaveSteps.Cleared(3);

        /// <summary>自分の記録からの「もう一度」（確かめずに始まる）。</summary>
        private const string OwnReplay = "もう一度（自分の記録）";

        private const string GuardedSave = "見つけたセーブを守る SaveNow";

        [Test]
        public void RandomOperationsMatchTheModel([Range(1, 24)] int seed)
        {
            var log = Run(seed);
            int Count(string op) => log.FindAll(x => x == op).Count;
            Assert.That(Count("上書きする") > 0 && Count("捨てる") > 0 && Count("達成") > 5, Is.True,
                $"シード {seed} が通っていない場面：{Count("上書きする")}・{Count("捨てる")}・{Count("達成")}");
        }

        /// <summary>固定シードの範囲で、確認の答え・やめる・再プレイのどれも通っている（照合が空回りしていない）。</summary>
        [Test]
        public void FixedSeedsCoverTheNewGameQuestion()
        {
            var log = new List<string>();
            for (var seed = 1; seed <= 30; seed++) { log.AddRange(Run(seed)); }
            int Count(string op) => log.FindAll(x => x.StartsWith(op, StringComparison.Ordinal)).Count;
            TestContext.WriteLine($"確かめる {Count("始めると確かめる")}・やめる {Count("始めるのをやめる")}・もう一度 {Count("もう一度")}・うち自分の記録 {Count(OwnReplay)}");
            Assert.That(Count("始めると確かめる") > 30 && Count("始めるのをやめる") > 10 && Count("もう一度") > 10 && Count(OwnReplay) > 5, Is.True);
        }

        /// <summary>全達成のセーブから始め、結果画面の「もう一度」と公開の SaveNow の周りを集中して照合する（F28）。</summary>
        [Test]
        public void OperationsAroundTheResultMatchTheModel()
        {
            var log = new List<string>();
            for (var seed = 1; seed <= 1500; seed++) { log.AddRange(Run(seed, aroundTheResult: true)); }
            int Count(string op) => log.FindAll(x => x.StartsWith(op, StringComparison.Ordinal)).Count;
            TestContext.WriteLine($"もう一度 {Count("もう一度")}・やめる {Count("始めるのをやめる")}・守る {Count(GuardedSave)}・ほかの SaveNow {Count("結果画面の SaveNow")}");
            Assert.That(Count("もう一度") > 100 && Count("始めるのをやめる") > 50 && Count(GuardedSave) > 5 && Count("結果画面の SaveNow") > 50, Is.True);
        }

        [Test]
        [Explicit("多くのシードで照合する")]
        public void ManySeedsMatchTheModel([Values(1000, 1500, 2000, 2500)] int from)
        {
            var total = new Dictionary<string, int>();
            for (var seed = from; seed < from + 500; seed++)
            {
                foreach (var op in Run(seed)) { total[op] = total.TryGetValue(op, out var n) ? n + 1 : 1; }
                Run(seed, aroundTheResult: true);
            }

            foreach (var pair in total) { TestContext.WriteLine($"{pair.Key} {pair.Value}"); }
            Assert.That(total["始めると確かめる"] > 500 && total["始めるのをやめる"] > 100 && total["もう一度"] > 100 && total[OwnReplay] > 100
                && total["上書きする"] > 500 && total["捨てる"] > 500 && total["達成"] > 5000, Is.True);
        }

        private static List<string> Run(int seed, bool aroundTheResult = false)
        {
            var a = aroundTheResult ? _complete : _one;
            var other = _two;
            var starts = new[] { null, a, SaveSteps.Broken };
            var model = aroundTheResult ? new Model(a, false) : new Model(starts[seed % 3], seed % 4 == 0);
            var store = new ProbeStore(model.Disk);
            store.Memory.ReadFailure = model.ReadFails ? SaveSteps.Locked : null;
            var flow = SaveSteps.NewFlow(store);
            var random = new SeededRandom(seed);
            var log = new List<string>();
            for (var i = 0; i < (aroundTheResult ? 24 : 400); i++)
            {
                log.Add(Step(random, model, store.Memory, flow, a, other));
                var trace = $"シード {seed} の {i}: {string.Join(" → ", log.GetRange(Math.Max(0, log.Count - 12), Math.Min(12, log.Count)))}";
                Assert.That(flow.Screen, Is.EqualTo(model.Screen), trace);
                // 進行のないタイトルでは、公開の SaveNow は何もしない（続く照合で、書かれず、知らせも変わらないことを見る）
                if (model.Screen == FlowScreen.Title) { Assert.That(flow.SaveNow(), Is.False, trace); }
                Assert.That((store.Memory.Content, store.WriteCalls, store.DeleteCalls), Is.EqualTo((model.Disk, model.Writes, 0)), trace);
                Assert.That(flow.FoundSave, Is.EqualTo(model.Seen == Seen.Found), trace);
                Assert.That((flow.UnsavedRecords, flow.SaveFailed), Is.EqualTo((model.Unsaved, model.Failed)), trace);
                if (model.NoWorld)
                {
                    Assert.That(flow.HasSave, Is.EqualTo(model.Seen is Seen.Own or Seen.Found), trace);
                }
                else
                {
                    Assert.That(Content(flow), Is.EqualTo(model.Current), trace);
                    Assert.That(flow.HasUnsaved, Is.EqualTo(model.Current != model.Kept), trace);
                }
            }

            return log;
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

            // 確認と結果の間の入れ替わりは、画面にいる時間が短いので多めに起こす
            if ((outside == 2 || (outside < 6 && model.Screen is FlowScreen.OverwriteConfirm or FlowScreen.NewGameConfirm or FlowScreen.Result)) && model.FileMayChange)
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
                            SaveSteps.Pick(flow, Texts.NewGame);
                            model.RequestNew(false, Content(flow));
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

                    // 結果画面の項目にはない、公開の口からの保存。「保存しました」の行が残る間に失敗すると、
                    // 「保存を再試行」の行が押しても効かない（画面からは届かない既知の P3。plan/TODO.md）ので、その間は試さない
                    if (model.NothingUnseen && !flow.ShowsDoneRow && random.Next(model.Guards ? 2 : 4) == 0)
                    {
                        var guards = model.Guards;
                        Assert.That(flow.SaveNow(), Is.EqualTo(model.Autosave()));
                        return guards ? GuardedSave : "結果画面の SaveNow";
                    }

                    if (random.Next(2) == 0)
                    {
                        SaveSteps.Pick(flow, "もう一度");
                        model.RequestNew(true, Content(flow));
                        return model.Screen == FlowScreen.Flight && model.Seen == Seen.Own ? OwnReplay : "もう一度";
                    }

                    SaveSteps.Pick(flow, "タイトルへ");
                    model.ToTitle();
                    return "タイトルへ";
                case FlowScreen.NewGameConfirm:
                    if (random.Next(3) == 0)
                    {
                        if (random.Next(2) == 0) { SaveSteps.No(flow); }
                        else { SaveSteps.Tap(flow, FlowKey.Back); }
                        model.Cancel();
                        return "始めるのをやめる";
                    }

                    SaveSteps.Yes(flow);
                    model.ConfirmNew(Content(flow));
                    return "始めると確かめる";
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
