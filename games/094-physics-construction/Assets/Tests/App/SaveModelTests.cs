using System;
using System.Collections.Generic;
using System.Linq;
using Game.Core;
using NUnit.Framework;
using SaveText;
using SaveText.TestSupport;
using static Game.App.Tests.SaveSteps;

namespace Game.App.Tests
{
    /// <summary>
    /// 簡単な参照モデルと固定シードの操作列の照合。モデルは「ディスクの中身」「今の進行（機械のマス・達成・課題・実行時間・物理）」
    /// 「失っても困らない中身」「最後に見たセーブの状態」を別々に持ち、許していない上書きと、確かめていない破棄が起きないことを、
    /// 操作ごとに確かめる。物理のハッシュも毎回照合し、保存が物理を変えないことを見る。
    /// </summary>
    public sealed class SaveModelTests
    {
        /// <summary>最後に見たセーブ。Own は確かめずに上書きしてよいもの、Found は読めるが今の進行と関わりのないもの。</summary>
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
            public string? Kept;
            public bool Failed;
            public int Writes;
            public FlowScreen Screen = FlowScreen.Title;
            public ConfirmKind Asking;
            public Part[][] Cells = Array.Empty<Part[]>();
            public bool[] Cleared = new bool[3];
            public int Challenge;
            public long RunTicks;
            public Simulation? Physics;
            private int _goalWait;
            private FlowScreen _from;
            private FlowScreen _pausedFrom;
            private bool _titleAfter;
            private string? _asked;

            /// <summary>始めるときに失うと確かめた既存のセーブが、まだ残っている。その中身（入れ替わったら、入れ替わった物）。</summary>
            private string? _old;

            /// <summary>この中身だけは、次の 1 回、確かめ直さずに置き換えてよい。</summary>
            private string? _agreed;

            /// <summary>この周回で最後に書けた中身。続きから読んだだけの物は入らない。</summary>
            private string? _mine;

            /// <summary>次の周回の始めに残っているセーブと、それを 1 回だけ置き換えてよいか。</summary>
            private (string? Old, bool Agreed) _next;

            /// <summary>最後に読んだか書いた中身。</summary>
            private string? _known;

            /// <summary>
            /// 「もう一度」のために読み直す。知っていた物と違う正常なセーブに気づいたら、答えに関わらず、確かめるまで守る。
            /// 自分の書いた物に戻っていれば守らない。
            /// </summary>
            private void Discover()
            {
                var known = _old ?? _known;
                Reread();
                if (Screen == FlowScreen.Title) { return; }
                if (Seen != Seen.Own || Disk == _mine) { (_old, _agreed) = (null, null); }
                else if (Disk != known) { (_old, _agreed) = (Disk, null); }
            }

            private void Prepare(string? agreed) => _next = (Seen == Seen.Own ? Disk : null, Seen == Seen.Own && Disk == agreed);

            /// <summary>自分で書いたか引き継いだセーブではない物が、確かめずに書ける状態で残っている。外から変わっても見落とさないはずの場面。</summary>
            public bool OldSaveRemains => _old != null;

            public Model(string? disk, bool readFails)
            {
                (Disk, ReadFails) = (disk, readFails);
                _known = readFails ? null : disk;
                Seen = readFails ? Seen.Unreadable : disk == null ? Seen.Missing : IsBroken(disk) ? Seen.Broken : Seen.Own;
            }

            public string? Current => Kept == null ? null : Text();

            public Machine Machine => ToMachine(Cells[Challenge]);

            public bool Waiting => _goalWait > 0;

            private static bool IsBroken(string disk) => disk is Broken or Broken2;

            private static Machine ToMachine(Part[] cells) => Machine.FromBytes(cells.Select(x => (byte)x).ToArray());

            private string Text() => SaveCodec.Encode(
                Rules, Cells.Select(ToMachine).ToArray(), Cleared, _goalWait > 0 ? Next() : Challenge, RunTicks);

            private int Next()
            {
                foreach (var next in new[] { (Challenge + 1) % 3, (Challenge + 2) % 3 })
                {
                    if (!Cleared[next]) { return next; }
                }

                return Challenge;
            }

            /// <summary>保存できていない達成。中身の文字列どうしを比べて求める。</summary>
            public string UnsavedClears()
            {
                if (Kept == null) { return ""; }
                var lost = Enumerable.Range(0, 3)
                    .Where(x => Cleared[x] && Kept.Contains($"cleared{x}=0", StringComparison.Ordinal)).Select(x => x + 1).ToArray();
                return lost.Length == 0 ? "" : "課題 " + string.Join("・", lost);
            }

            public void Reread()
            {
                _known = ReadFails ? null : Disk;
                Seen = ReadFails ? Seen.Unreadable
                : Disk == null ? (Seen is Seen.Unreadable or Seen.Broken or Seen.Vanished ? Seen.Vanished : Seen.Missing)
                : IsBroken(Disk) ? Seen.Broken
                : Seen == Seen.Own ? Seen.Own
                : Seen.Found;
            }

            private void ToTitle()
            {
                (Kept, Failed, Screen, _goalWait, Physics) = (null, false, FlowScreen.Title, 0, null);
                (_old, _agreed, _mine) = (null, null, null);
                Reread();
            }

            public void Begin(string start)
            {
                Assert.That(
                    SaveCodec.TryDecode(start, Rules, out var machines, out var cleared, out Challenge, out RunTicks, out var reason),
                    Is.True, reason);
                Cells = machines!.Select(x => x.ToBytes().Select(part => (Part)part).ToArray()).ToArray();
                Cleared = cleared!;
                (Kept, Failed, _goalWait, Physics) = (start, false, 0, null);
                _mine = null;
                Screen = Cleared.All(x => x) ? FlowScreen.Result : FlowScreen.Edit;
            }

            public void BeginNew()
            {
                Begin(Fresh());
                (_old, _agreed) = (_next.Old, _next.Agreed ? _next.Old : null);
                Failed = Seen is Seen.Unreadable or Seen.Broken or Seen.Vanished or Seen.Found || (_old != null && _agreed == null);
            }

            public void Place(int x, int y, Part part)
            {
                var cells = Cells[Challenge];
                if (part == Part.Core && Array.IndexOf(cells, Part.Core) is >= 0 and var core) { cells[core] = Part.Empty; }
                cells[x + (Machine.Width * y)] = part;
            }

            public void ToggleRun()
            {
                if (Screen == FlowScreen.Run)
                {
                    if (Waiting) { RunTick(false); }
                    else { (Screen, Physics) = (FlowScreen.Edit, null); }
                    return;
                }

                if (!Machine.HasCore || Machine.TotalCost() > Challenges.Budget(Challenge)) { return; }
                Physics = new Simulation(Rules, Machine, Challenge);
                Screen = FlowScreen.Run;
                RunTick(false);
            }

            /// <summary>実行の画面の 1 Tick。達成の待ちの間は、物理も実行時間も進まない。</summary>
            public void RunTick(bool right)
            {
                if (_goalWait > 0)
                {
                    if (--_goalWait > 0) { return; }
                    Physics = null;
                    if (Cleared.All(x => x))
                    {
                        Screen = FlowScreen.Result;
                        return;
                    }

                    Challenge = Next();
                    Screen = FlowScreen.Edit;
                    return;
                }

                Physics!.Step(new DriveIntent(right ? 1 : 0, false));
                RunTicks++;
                if (Physics.ReachedGoal)
                {
                    Cleared[Challenge] = true;
                    _goalWait = new FlowSettings().GoalDelayTicks;
                    Autosave();
                }
                else if (Physics.Tick >= Rules.TimeLimitTicks)
                {
                    (Screen, Physics) = (FlowScreen.Edit, null);
                }
            }

            public void Pause() => (_pausedFrom, Screen) = (Screen, FlowScreen.Paused);

            public void Resume()
            {
                Screen = _pausedFrom;
                if (Screen == FlowScreen.Run) { RunTick(false); }
            }

            public void RequestNew()
            {
                Discover();
                if (Seen == Seen.Own && Disk != _mine)
                {
                    Ask(ConfirmKind.NewRun, Disk, false);
                    return;
                }

                Prepare(_mine);
                BeginNew();
            }

            public void Autosave() => TryWrite();

            /// <summary>確かめずに書いてよければ書く。守って書かなければ false。</summary>
            private bool TryWrite()
            {
                var (agreed, old) = (_agreed, _old != null);
                _agreed = null;
                if (Seen != Seen.Own || old) { Reread(); }
                if (old) { _old = Seen == Seen.Own ? Disk : null; }
                Failed = true;
                if (Seen is not (Seen.Own or Seen.Missing) || (_old != null && Disk != agreed)) { return false; }
                Write();
                return true;
            }

            public void Save(bool titleAfter)
            {
                if (TryWrite()) { AfterWrite(titleAfter); }
                else if (Seen != Seen.Unreadable) { Ask(ConfirmKind.Overwrite, Disk, titleAfter); }
            }

            public void Discard(ConfirmKind kind)
            {
                if (Current != Kept) { Ask(kind, null, false); }
                else if (kind == ConfirmKind.Restart) { RequestNew(); }
                else { Discarded(kind); }
            }

            private void Discarded(ConfirmKind kind)
            {
                if (kind != ConfirmKind.Restart)
                {
                    ToTitle();
                    return;
                }

                Reread();
                Prepare(_mine);
                BeginNew();
            }

            public void Cancel() => (Screen, Asking) = (_from, ConfirmKind.None);

            public void Confirm()
            {
                var (kind, before) = (Asking, Seen);
                Cancel();
                if (kind is ConfirmKind.Leave or ConfirmKind.Restart)
                {
                    Discarded(kind);
                    return;
                }

                if (kind == ConfirmKind.NewRun) { Discover(); }
                else { Reread(); }

                var same = Seen == before && Disk == _asked;
                if (kind == ConfirmKind.NewRun)
                {
                    if (same)
                    {
                        // 始めた後の保存は、この中身への 1 回だけ
                        Prepare(_asked);
                        BeginNew();
                    }

                    return;
                }

                if (_old != null) { _old = Seen == Seen.Own ? Disk : null; }

                Failed = true;
                if (!same) { return; }
                Write();
                AfterWrite(_titleAfter);
            }

            private void AfterWrite(bool titleAfter)
            {
                if (!Failed && titleAfter) { ToTitle(); }
            }

            private void Write()
            {
                Writes++;
                Failed = WriteFails;
                if (WriteFails) { return; }
                Disk = Kept = Current;
                Seen = Seen.Own;
                _old = null;
                _mine = _known = Disk;
            }

            private void Ask(ConfirmKind kind, string? target, bool titleAfter) =>
                (_from, Screen, Asking, _asked, _titleAfter) = (Screen, FlowScreen.Confirm, kind, target, titleAfter);
        }

        /// <summary>シードだけで決まる乱数（xorshift32）。</summary>
        private sealed class Dice
        {
            private uint _state;

            public Dice(int seed)
            {
                _state = ((uint)seed * 2654435761u) | 1u;
                for (var i = 0; i < 8; i++) { Next(2); }
            }

            public int Next(int count)
            {
                _state ^= _state << 13;
                _state ^= _state >> 17;
                _state ^= _state << 5;
                return (int)((_state >> 8) % (uint)count);
            }
        }

        [Test]
        public void RandomOperationsMatchTheModel([Range(1, 16)] int seed) => Check(seed, 200);

        /// <summary>多くのシードでの照合（手で流す）。</summary>
        [Explicit]
        [TestCase(1000)]
        [TestCase(1500)]
        [TestCase(2000)]
        [TestCase(2500)]
        public void ManySeedsMatchTheModel(int first)
        {
            var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
            for (var seed = first; seed < first + 500; seed++)
            {
                foreach (var step in Check(seed, 200))
                {
                    counts[step] = counts.TryGetValue(step, out var count) ? count + 1 : 1;
                }
            }

            foreach (var (step, count) in counts) { TestContext.WriteLine($"{step}：{count} 回"); }
            foreach (var step in new[] { "はい：NewRun", "はい：Overwrite", "はい：Leave", "はい：Restart", "達成", "達成の待ちに一時停止", "始めた後に、B が現れる", "もう一度：始まる", "もう一度：NewRun", "見つけたセーブを守る SaveNow" })
            {
                Assert.That(counts.ContainsKey(step), Is.True, step);
            }
        }

        private static List<string> Check(int seed, int steps)
        {
            // 残り 1 課題・残り 2 課題・全て達成のどれかから始める
            var mine = Saved(true, seed % 3 != 0, seed % 3 == 2 && seed % 7 == 0);
            var other = Saved(false, false, false, 1200);
            var model = new Model(new[] { mine, mine, null, Broken }[seed % 4], seed % 5 == 0);
            var store = new ProbeStore(model.Disk);
            store.Memory.ReadFailure = model.ReadFails ? Locked : null;
            var flow = NewFlow(store);
            var random = new Dice(seed);
            var log = new List<string>();
            for (var i = 0; i < steps; i++)
            {
                log.Add(Step(random, model, store.Memory, flow, mine, other));
                var trace = $"シード {seed} の {i}: {string.Join(" → ", log.GetRange(Math.Max(0, log.Count - 12), Math.Min(12, log.Count)))}";
                Assert.That((flow.Screen, flow.Confirming), Is.EqualTo((model.Screen, model.Asking)), trace);
                Assert.That((store.Memory.Content, store.WriteCalls, store.DeleteCalls), Is.EqualTo((model.Disk, model.Writes, 0)), trace);
                Assert.That((flow.FoundSave, flow.HasSave), Is.EqualTo((model.Seen == Seen.Found, model.Seen is Seen.Own or Seen.Found)), trace);
                Assert.That((flow.SaveFailed, flow.UnsavedClears), Is.EqualTo((model.Failed, model.UnsavedClears())), trace);
                Assert.That(flow.HasUnsaved, Is.EqualTo(model.Current != model.Kept), trace);
                Assert.That(flow.HasUnsaved && flow.Notice == Texts.Saved, Is.False, $"未保存なのに「保存しました。」が残る：{trace}");
                if (model.Current == null) { continue; }
                Assert.That(Encode(flow), Is.EqualTo(model.Current), trace);
                Assert.That(
                    (flow.Challenge, flow.GoalPending, flow.Simulation?.Hash()),
                    Is.EqualTo((model.Challenge, model.Waiting, model.Physics?.Hash())), trace);
            }

            return log;
        }

        private static void Run(Model model, ContraptionFlow flow, int ticks, bool right)
        {
            Hold(flow, FlowKey.Right, right);
            for (var i = 0; i < ticks && flow.Screen == FlowScreen.Run; i++)
            {
                flow.StepOneTick();
                model.RunTick(right);
                if (right && flow.GoalPending) { break; }
            }

            Hold(flow, FlowKey.Right, false);
            if (flow.Screen != FlowScreen.Run) { flow.StepOneTick(); }
        }

        /// <summary>違うマスだけをクリックして、今の課題の見本を組む。</summary>
        private static void Build(Model model, ContraptionFlow flow)
        {
            var design = SampleDesigns.For(model.Challenge);
            for (var y = 0; y < Machine.Height; y++)
            {
                for (var x = 0; x < Machine.Width; x++)
                {
                    var part = design.At(x, y);
                    if (flow.Machine.At(x, y) == part) { continue; }
                    Edit(model, flow, x, y, part);
                }
            }
        }

        private static void Edit(Model model, ContraptionFlow flow, int x, int y, Part part)
        {
            if (part == Part.Empty) { Cell(flow, x, y, erase: true); }
            else
            {
                flow.PartClick(flow.TimeOf(flow.Tick) + 0.001, part);
                Cell(flow, x, y);
            }

            flow.StepOneTick();
            model.Place(x, y, part);
        }

        private static string Step(Dice random, Model model, MemorySaveStore store, ContraptionFlow flow, string mine, string other)
        {
            var outside = random.Next(14);
            if (outside == 0)
            {
                model.ReadFails = !model.ReadFails;
                store.ReadFailure = model.ReadFails ? Locked : null;
                return model.ReadFails ? "読めなくなる" : "読めるようになる";
            }

            if (outside == 1)
            {
                model.WriteFails = !model.WriteFails;
                store.WriteFailure = model.WriteFails ? Full : null;
                return model.WriteFails ? "書けなくなる" : "書けるようになる";
            }

            // 自分のセーブが外から変わるのは、直前に読み直す場面だけにする（単一ライター）：進行のないタイトルとその確認、確かめて始めてからまだ置き換えていない間、結果と「もう一度」の確認
            if ((outside == 2 || (outside < 6 && model.Screen == FlowScreen.Confirm)) && (model.Seen != Seen.Own || model.Current == null || model.OldSaveRemains || model.Screen == FlowScreen.Result || model.Asking is ConfirmKind.NewRun or ConfirmKind.Restart))
            {
                var kind = random.Next(5);
                store.Content = model.Disk = new[] { null, mine, other, Broken, Broken2 }[kind];
                return (model.OldSaveRemains ? "始めた後に、" : "") + new[] { "消える", "A が現れる", "B が現れる", "壊れる", "別に壊れる" }[kind];
            }

            switch (model.Screen)
            {
                case FlowScreen.Title:
                    switch (random.Next(4))
                    {
                        case 0:
                            Pick(flow, Texts.NewRun);
                            model.RequestNew();
                            return "最初から";
                        case 1:
                            Pick(flow, Texts.HowTo);
                            Wait(flow);
                            Tap(flow, FlowKey.Back);
                            return Texts.HowTo;
                        default:
                            if (model.Seen == Seen.Missing) { return "（何もしない）"; }
                            var readable = model.Seen is Seen.Own or Seen.Found;
                            Pick(flow, readable ? Texts.Continue : Texts.Reread);
                            model.Reread();
                            if (!readable || model.Seen is not (Seen.Own or Seen.Found)) { return "読み直す"; }
                            model.Begin(model.Disk!);
                            model.Seen = Seen.Own;
                            return "つづきから";
                    }

                case FlowScreen.Edit:
                    // 確かめて始めた直後は、しばらくクリックと一時停止を受け付けない
                    Wait(flow);
                    switch (random.Next(9))
                    {
                        case 0:
                        case 1:
                            Edit(model, flow, random.Next(Machine.Width), random.Next(Machine.Height), (Part)random.Next(Parts.KindCount + 1));
                            return "編集";
                        case 2:
                            Tap(flow, FlowKey.NextChallenge);
                            model.Challenge = (model.Challenge + 1) % 3;
                            return "課題の切替";
                        case 3:
                            flow.SaveNow();
                            model.Autosave();
                            return "SaveNow";
                        case 4:
                            if (random.Next(2) == 0) { flow.FocusLost(); }
                            else { Tap(flow, FlowKey.Back); }
                            model.Pause();
                            return "編集から一時停止";
                        case 5:
                            Tap(flow, FlowKey.ToggleRun);
                            model.ToggleRun();
                            return "そのまま実行";
                        default:
                            Build(model, flow);
                            Tap(flow, FlowKey.ToggleRun);
                            model.ToggleRun();
                            Run(model, flow, 700, right: true);
                            return flow.GoalPending ? "達成" : "達成しない";
                    }

                case FlowScreen.Run:
                    switch (random.Next(6))
                    {
                        case 0:
                            flow.SaveNow();
                            model.Autosave();
                            return "実行中の SaveNow";
                        case 1:
                            Tap(flow, FlowKey.ToggleRun);
                            model.ToggleRun();
                            return "R";
                        case 2:
                        case 3:
                            var waiting = model.Waiting;
                            Tap(flow, FlowKey.Back);
                            model.Pause();
                            return waiting ? "達成の待ちに一時停止" : "実行から一時停止";
                        default:
                            Run(model, flow, 1 + random.Next(70), random.Next(2) == 0);
                            return "走らせる";
                    }

                case FlowScreen.Paused:
                case FlowScreen.Result:
                    var paused = model.Screen == FlowScreen.Paused;
                    switch (random.Next(6))
                    {
                        case 0:
                            Pick(flow, paused ? Texts.SaveAndTitle : Texts.ToTitle);
                            if (paused) { model.Save(titleAfter: true); }
                            else { model.Discard(ConfirmKind.Leave); }
                            return paused ? Texts.SaveAndTitle : Texts.ToTitle;
                        case 1:
                            if (paused && !model.Failed) { return "（何もしない）"; }
                            Pick(flow, paused ? Texts.LeaveWithoutSaving : Texts.PlayAgain);
                            model.Discard(paused ? ConfirmKind.Leave : ConfirmKind.Restart);
                            return paused ? Texts.LeaveWithoutSaving : $"{Texts.PlayAgain}：{(model.Asking == ConfirmKind.None ? "始まる" : model.Asking.ToString())}";
                        case 2:
                            var held = model.Screen == FlowScreen.Result && model.OldSaveRemains;
                            flow.SaveNow();
                            model.Autosave();
                            return held ? "見つけたセーブを守る SaveNow" : "メニューでの SaveNow";
                        case 3:
                            if (!paused && !model.Failed) { return "（何もしない）"; }
                            Pick(flow, paused ? Texts.Save : Texts.RetrySave);
                            model.Save(titleAfter: false);
                            return "保存する";
                        default:
                            if (!paused) { return "（何もしない）"; }
                            Pick(flow, Texts.Resume);
                            model.Resume();
                            return Texts.Resume;
                    }

                default:
                    var asked = model.Asking;
                    switch (random.Next(4))
                    {
                        case 0:
                            Assert.That(flow.SaveNow(), Is.False);
                            return "確認中の SaveNow";
                        case 1:
                            if (random.Next(2) == 0) { No(flow); }
                            else
                            {
                                Wait(flow);
                                Tap(flow, FlowKey.Back);
                            }

                            model.Cancel();
                            return "やめる";
                        default:
                            Yes(flow);
                            model.Confirm();
                            return "はい：" + asked;
                    }
            }
        }
    }
}
