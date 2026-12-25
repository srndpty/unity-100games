using System;
using System.Collections.Generic;
using System.Globalization;
using Game.Core;
using IntGeometry;
using NUnit.Framework;
using SaveText;
using SaveText.TestSupport;
using static Game.App.Tests.SaveSteps;

namespace Game.App.Tests
{
    /// <summary>
    /// 簡単な参照モデルと固定シードの操作列の照合。モデルは「ディスクの中身」「今の探索」「失っても困らない探索」「最後に見たセーブの状態」を
    /// 文字列で別々に持ち、許していない上書きと、確かめていない破棄が起きないことを、操作ごとに確かめる。
    /// 自動保存の成功・失敗の数、失うと示すクリア、クリアの待ちの間に探索が進まないことも照合する。
    /// </summary>
    public sealed class SaveModelTests
    {
        private const string Solved = "解く";

        /// <summary>最後に見たセーブ。Own は確かめずに上書きしてよいもの、Found は読めるが今の探索と関わりのないもの。</summary>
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
            public string? Current;
            public string? Kept;
            public bool Failed;
            public int Writes;
            public int AutoSaves;
            public int AutoSaveFailures;
            public FlowScreen Screen = FlowScreen.Title;
            public ConfirmKind Asking;
            private int _clearWait;
            private FlowScreen _from;
            private bool _titleAfter;
            private string? _asked;

            /// <summary>始めるときに失うと確かめた既存のセーブが、まだ残っている。その中身（入れ替わったら、入れ替わった物）。</summary>
            private string? _old;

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

            /// <summary>この中身だけは、次の 1 回、確かめ直さずに置き換えてよい。</summary>
            private string? _agreed;

            /// <summary>自分で書いたか引き継いだセーブではない物が、確かめずに書ける状態で残っている。外から変わっても見落とさないはずの場面。</summary>
            public bool OldSaveRemains => _old != null;

            public Model(string? disk, bool readFails)
            {
                (Disk, ReadFails) = (disk, readFails);
                _known = readFails ? null : disk;
                Seen = readFails ? Seen.Unreadable : disk == null ? Seen.Missing : IsBroken(disk) ? Seen.Broken : Seen.Own;
            }

            public static bool IsBroken(string disk) => disk is Broken or Broken2;

            public static int StageOf(string? save)
            {
                if (save == null) { return 0; }
                var from = save.IndexOf("stage=", StringComparison.Ordinal) + 6;
                return int.Parse(save.AsSpan(from, save.IndexOf('\n', from) - from), NumberStyles.None, CultureInfo.InvariantCulture);
            }

            public string UnsavedClears()
            {
                var (from, to) = (StageOf(Kept) + 1, StageOf(Current));
                return Current == null || to < from ? "" : from == to ? $"第 {to} 問" : $"第 {from}〜{to} 問";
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

            public void ToTitle()
            {
                (Current, Kept, Failed, Screen, _clearWait) = (null, null, false, FlowScreen.Title, 0);
                (_old, _agreed, _mine) = (null, null, null);
                Reread();
            }

            public void Begin(string start)
            {
                (Current, Kept, Failed, _clearWait, AutoSaves, AutoSaveFailures) = (start, start, false, 0, 0, 0);
                _mine = null;
                Screen = StageOf(start) == Rules.StageCount ? FlowScreen.Result : FlowScreen.Play;
            }

            /// <summary>遊ぶ画面の 1 Tick。クリアの待ちの間は、探索が進まない。</summary>
            public void PlayTick(string now)
            {
                if (_clearWait > 0)
                {
                    Assert.That(now, Is.EqualTo(Current), "クリアの待ちの間は進まない");
                    LeaveClearWait(now);
                    return;
                }

                var cleared = StageOf(now) > StageOf(Current);
                Current = now;
                if (!cleared) { return; }
                _clearWait = new FlowSettings().StageClearDelayTicks;
                LeaveClearWait(now);
                Autosave();
                if (Failed) { AutoSaveFailures++; }
                else { AutoSaves++; }
            }

            private void LeaveClearWait(string now)
            {
                if (--_clearWait == 0) { Screen = StageOf(now) == Rules.StageCount ? FlowScreen.Result : FlowScreen.StageClear; }
            }

            /// <summary>新しい探索を始めたら true（中身は呼ぶ側が渡す）。</summary>
            public bool RequestNew()
            {
                Discover();
                if (Seen == Seen.Own && Disk != _mine)
                {
                    Ask(ConfirmKind.NewRun, Disk, false);
                    return false;
                }

                Prepare(_mine);
                return true;
            }

            public void BeginNew(string start)
            {
                Begin(start);
                (_old, _agreed) = (_next.Old, _next.Agreed ? _next.Old : null);
                Failed = Seen is Seen.Unreadable or Seen.Broken or Seen.Vanished or Seen.Found || (_old != null && _agreed == null);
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

            /// <summary>捨てる。結果から新しい探索を始めたら true。</summary>
            public bool Discard(ConfirmKind kind)
            {
                if (Current != Kept)
                {
                    Ask(kind, null, false);
                    return false;
                }

                return kind == ConfirmKind.Restart ? RequestNew() : Discarded(kind);
            }

            private bool Discarded(ConfirmKind kind)
            {
                if (kind == ConfirmKind.Restart)
                {
                    Reread();
                    Prepare(_mine);
                    return true;
                }

                ToTitle();
                return false;
            }

            public void Cancel() => (Screen, Asking) = (_from, ConfirmKind.None);

            /// <summary>新しい探索を始めたら true。</summary>
            public bool Confirm()
            {
                var (kind, before) = (Asking, Seen);
                Cancel();
                if (kind is ConfirmKind.Leave or ConfirmKind.Restart) { return Discarded(kind); }
                if (kind == ConfirmKind.NewRun) { Discover(); }
                else { Reread(); }

                var same = Seen == before && Disk == _asked;
                if (kind == ConfirmKind.NewRun)
                {
                    // 始めた後の保存は、この中身への 1 回だけ
                    if (same) { Prepare(_asked); }
                    return same;
                }

                if (_old != null) { _old = Seen == Seen.Own ? Disk : null; }
                Failed = true;
                if (same)
                {
                    Write();
                    AfterWrite(_titleAfter);
                }

                return false;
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

        [Test]
        public void RandomOperationsMatchTheModel([Range(1, 16)] int seed) => Check(seed, 200, true);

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
                foreach (var step in Check(seed, 200, false))
                {
                    counts[step] = counts.TryGetValue(step, out var count) ? count + 1 : 1;
                }
            }

            foreach (var (step, count) in counts) { TestContext.WriteLine($"{step}：{count} 回"); }
            foreach (var kind in new[] { ConfirmKind.NewRun, ConfirmKind.Overwrite, ConfirmKind.Leave, ConfirmKind.Restart })
            {
                Assert.That(counts.ContainsKey("はい：" + kind), Is.True, kind.ToString());
            }

            foreach (var step in new[] { "始めた後に、B が現れる", "もう一度：始まる", "もう一度：NewRun", "見つけたセーブを守る SaveNow" }) { Assert.That(counts.ContainsKey(step), Is.True, step); }
        }

        private static List<string> Check(int seed, int steps, bool coverage)
        {
            var almost = AlmostClear(seed % 3);
            var other = Fresh(8);
            var model = new Model(new[] { almost, almost, null, Broken }[seed % 4], seed % 5 == 0);
            var store = new ProbeStore(model.Disk);
            store.Memory.ReadFailure = model.ReadFails ? Locked : null;
            var flow = NewFlow(store);
            var random = new SeededRandom(seed);
            var log = new List<string>();
            for (var i = 0; i < steps; i++)
            {
                log.Add(Step(random, model, store.Memory, flow, almost, other));
                var trace = $"シード {seed} の {i}: {string.Join(" → ", log.GetRange(Math.Max(0, log.Count - 12), Math.Min(12, log.Count)))}";
                Assert.That((flow.Screen, flow.Confirming), Is.EqualTo((model.Screen, model.Asking)), trace);
                Assert.That((store.Memory.Content, store.WriteCalls, store.DeleteCalls), Is.EqualTo((model.Disk, model.Writes, 0)), trace);
                Assert.That((flow.FoundSave, flow.HasSave), Is.EqualTo((model.Seen == Seen.Found, model.Seen is Seen.Own or Seen.Found)), trace);
                Assert.That(flow.SaveFailed, Is.EqualTo(model.Failed), trace);
                Assert.That(flow.Run == null ? null : Encode(flow.Run), Is.EqualTo(model.Current), trace);
                Assert.That((flow.HasUnsaved, flow.UnsavedClears), Is.EqualTo((model.Current != model.Kept, model.UnsavedClears())), trace);
                if (model.Current != null)
                {
                    Assert.That((flow.AutoSaves, flow.AutoSaveFailures), Is.EqualTo((model.AutoSaves, model.AutoSaveFailures)), trace);
                }

                if (model.Asking is ConfirmKind.Leave or ConfirmKind.Restart && model.UnsavedClears().Length > 0)
                {
                    Assert.That(flow.ConfirmMessage.Contains($"失うクリア：{model.UnsavedClears()}\n", StringComparison.Ordinal), Is.True, trace);
                }
            }

            if (coverage)
            {
                Assert.That(log.FindAll(x => x.StartsWith("はい", StringComparison.Ordinal)), Has.Count.GreaterThan(2), string.Join(" → ", log));
            }

            return log;
        }

        private static void Play(Model model, EchoFlow flow, int ticks)
        {
            for (var i = 0; i < ticks && flow.Screen == FlowScreen.Play; i++) { PlayTick(model, flow); }
        }

        private static void PlayTick(Model model, EchoFlow flow)
        {
            flow.StepOneTick();
            model.PlayTick(Encode(flow.Run!));
        }

        private static string Step(SeededRandom random, Model model, MemorySaveStore store, EchoFlow flow, string almost, string other)
        {
            // 決定した Tick から探索が進む
            void New(bool begun)
            {
                if (!begun) { return; }
                model.BeginNew(Fresh(flow.Run!.Seed));
                model.PlayTick(Encode(flow.Run));
            }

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
                store.WriteFailure = model.WriteFails ? "容量が足りません" : null;
                return model.WriteFails ? "書けなくなる" : "書けるようになる";
            }

            // 自分のセーブが外から変わるのは、直前に読み直す場面だけにする（単一ライター）：進行のないタイトルとその確認、確かめて始めてからまだ置き換えていない間、結果と「もう一度」の確認
            if ((outside == 2 || (outside < 6 && model.Screen == FlowScreen.Confirm)) && (model.Seen != Seen.Own || model.Current == null || model.OldSaveRemains || model.Screen == FlowScreen.Result || model.Asking is ConfirmKind.NewRun or ConfirmKind.Restart))
            {
                var kind = random.Next(5);
                store.Content = model.Disk = new[] { null, almost, other, Broken, Broken2 }[kind];
                return (model.OldSaveRemains ? "始めた後に、" : "") + new[] { "消える", "A が現れる", "B が現れる", "壊れる", "別に壊れる" }[kind];
            }

            switch (model.Screen)
            {
                case FlowScreen.Title:
                    switch (random.Next(4))
                    {
                        case 0:
                            Pick(flow, Texts.NewRun);
                            New(model.RequestNew());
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
                            if (readable && model.Seen is Seen.Own or Seen.Found && readable)
                            {
                                model.Begin(model.Disk!);
                                model.Seen = Seen.Own;
                                if (model.Screen == FlowScreen.Play) { model.PlayTick(Encode(flow.Run!)); }
                                return "つづきから";
                            }

                            return "読み直す";
                    }

                case FlowScreen.Play:
                    switch (random.Next(9))
                    {
                        case 0:
                            Press(flow, FlowKey.Ping);
                            flow.Look(flow.TimeOf(flow.Tick) + 0.001, random.Next(9000) - 4500);
                            Hold(flow, FlowKey.Up, true);
                            Play(model, flow, 1);
                            Hold(flow, FlowKey.Up, false);
                            return "歩いて鳴らす";
                        case 1:
                            Play(model, flow, 1 + random.Next(40));
                            return "待つ";
                        case 2:
                            flow.SaveNow();
                            model.Autosave();
                            return "SaveNow";
                        case 3:
                            if (random.Next(2) == 0) { flow.FocusLost(); }
                            else { flow.AudioReset(); }
                            model.Screen = FlowScreen.Paused;
                            return "フォーカス喪失・音の再初期化";
                        case 4:
                            Play(model, flow, EchoFlow.GuardTicks + 1);
                            if (flow.Screen == FlowScreen.Play)
                            {
                                Tap(flow, FlowKey.Back);
                                model.Screen = FlowScreen.Paused;
                            }

                            return "一時停止";
                        default:
                            Play(model, flow, 60);
                            if (flow.Screen != FlowScreen.Play) { return "クリアの待ち"; }
                            SolveStage(flow, () => PlayTick(model, flow));
                            return Solved;
                    }

                case FlowScreen.StageClear:
                case FlowScreen.Paused:
                case FlowScreen.Result:
                    var paused = model.Screen == FlowScreen.Paused;
                    var result = model.Screen == FlowScreen.Result;
                    switch (random.Next(6))
                    {
                        case 0 when paused:
                            Pick(flow, Texts.SaveAndTitle);
                            model.Save(titleAfter: true);
                            return Texts.SaveAndTitle;
                        case 1 when paused && model.Failed:
                            Pick(flow, Texts.LeaveWithoutSaving);
                            model.Discard(ConfirmKind.Leave);
                            return Texts.LeaveWithoutSaving;
                        case 0 when result:
                            Pick(flow, Texts.ToTitle);
                            model.Discard(ConfirmKind.Leave);
                            return Texts.ToTitle;
                        case 1 when result:
                            Pick(flow, Texts.PlayAgain);
                            New(model.Discard(ConfirmKind.Restart));
                            return $"{Texts.PlayAgain}：{(model.Asking == ConfirmKind.None ? "始まる" : model.Asking.ToString())}";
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
                            if (result) { return "（何もしない）"; }
                            Pick(flow, paused ? Texts.Resume : Texts.NextStage);
                            model.Screen = FlowScreen.Play;
                            model.PlayTick(Encode(flow.Run!));
                            return paused ? Texts.Resume : Texts.NextStage;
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
                            New(model.Confirm());
                            return "はい：" + asked;
                    }
            }
        }
    }
}
