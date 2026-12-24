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

            public Model(string? disk, bool readFails)
            {
                (Disk, ReadFails) = (disk, readFails);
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

            public void Reread() => Seen =
                ReadFails ? Seen.Unreadable
                : Disk == null ? (Seen is Seen.Unreadable or Seen.Broken or Seen.Vanished ? Seen.Vanished : Seen.Missing)
                : IsBroken(Disk) ? Seen.Broken
                : Seen == Seen.Own ? Seen.Own
                : Seen.Found;

            public void ToTitle()
            {
                (Current, Kept, Failed, Screen, _clearWait) = (null, null, false, FlowScreen.Title, 0);
                Reread();
            }

            public void Begin(string start)
            {
                (Current, Kept, Failed, _clearWait, AutoSaves, AutoSaveFailures) = (start, start, false, 0, 0, 0);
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
                Reread();
                if (Seen != Seen.Own) { return true; }
                Ask(ConfirmKind.NewRun, Disk, false);
                return false;
            }

            public void BeginNew(string start)
            {
                Begin(start);
                Failed = Seen is Seen.Unreadable or Seen.Broken or Seen.Vanished or Seen.Found;
            }

            public void Autosave()
            {
                if (Seen != Seen.Own) { Reread(); }
                if (Seen is Seen.Own or Seen.Missing) { Write(); }
                else { Failed = true; }
            }

            public void Save(bool titleAfter)
            {
                Autosave();
                if (Seen is Seen.Own or Seen.Missing) { AfterWrite(titleAfter); }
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

                return Discarded(kind);
            }

            private bool Discarded(ConfirmKind kind)
            {
                if (kind == ConfirmKind.Restart) { return true; }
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
                Reread();
                var same = Seen == before && Disk == _asked;
                if (kind == ConfirmKind.NewRun) { return same; }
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

            // 自分のセーブが外から変わるのは、直前に読み直す場面（探索のないタイトルと、その確認）だけにする（単一ライター）
            if ((outside == 2 || (outside < 6 && model.Screen == FlowScreen.Confirm)) && (model.Seen != Seen.Own || model.Current == null))
            {
                var kind = random.Next(5);
                store.Content = model.Disk = new[] { null, almost, other, Broken, Broken2 }[kind];
                return new[] { "消える", "A が現れる", "B が現れる", "壊れる", "別に壊れる" }[kind];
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
                            return Texts.PlayAgain;
                        case 2:
                            flow.SaveNow();
                            model.Autosave();
                            return "メニューでの SaveNow";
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
