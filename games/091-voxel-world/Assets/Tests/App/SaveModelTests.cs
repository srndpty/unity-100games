using System;
using System.Collections.Generic;
using Game.Core;
using IntGeometry;
using NUnit.Framework;
using SaveText;
using SaveText.TestSupport;
using static Game.App.Tests.SaveSteps;

namespace Game.App.Tests
{
    /// <summary>
    /// 簡単な参照モデルと固定シードの操作列の照合。モデルは「ディスクの中身」「今の世界」「失っても困らない世界」「最後に見たセーブの状態」を
    /// 文字列で別々に持ち、許していない上書きと、確かめていない破棄が起きないことを、操作ごとに確かめる。
    /// </summary>
    public sealed class SaveModelTests
    {
        /// <summary>最後に見たセーブ。Own は確かめずに上書きしてよいもの、Found は読めるが今の世界と関わりのないもの。</summary>
        private enum Seen
        {
            Missing,
            Own,
            Found,
            Unreadable,
            Broken,
            Vanished,
        }

        private enum Next
        {
            Stay,
            Title,
            NewWorld,
        }

        private const string PlayingAnd = "守って遊ぶ間に、";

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
            public FlowScreen Screen = FlowScreen.Title;
            public ConfirmKind Asking;
            private FlowScreen _from;
            private Next _next;
            private string? _asked;

            /// <summary>次に書けた直後に、ファイルを <see cref="AfterWrite"/> に差し替える。</summary>
            public bool SwapsAfterWrite;
            public string? AfterWrite;

            /// <summary>読めるが、確かめるまで書いてはいけないセーブ。入れ替わったと気づいた物か、失うと確かめて始めた後、まだ残っている物。</summary>
            private string? _swapped;

            /// <summary>この中身だけは、次の 1 回、確かめ直さずに置き換えてよい。</summary>
            private string? _agreed;

            /// <summary>「始める」と答えた相手。始めた世界を渡されるまでの間だけ持つ。</summary>
            private string? _started;

            /// <summary>確かめるまで書いてはいけないセーブがある。この間は、遊んでいる途中に外から変わっても見落とさないはず。</summary>
            public bool Guarding => _swapped != null;

            public Model(string? disk, bool readFails)
            {
                (Disk, ReadFails) = (disk, readFails);
                Seen = readFails ? Seen.Unreadable : disk == null ? Seen.Missing : IsBroken(disk) ? Seen.Broken : Seen.Own;
            }

            public static bool IsBroken(string disk) => disk is Broken or Broken2;

            public void Reread() => Seen =
                ReadFails ? Seen.Unreadable :
                Disk == null ? (Seen is Seen.Missing or Seen.Own or Seen.Found ? Seen.Missing : Seen.Vanished) :
                IsBroken(Disk) ? Seen.Broken :
                Seen == Seen.Own ? Seen.Own : Seen.Found;

            public void ToTitle()
            {
                (Current, Kept, _swapped, _agreed, Failed, Screen) = (null, null, null, null, false, FlowScreen.Title);
                Reread();
            }

            public void Begin(string content)
            {
                (Current, Kept, _swapped, _agreed, Failed, Screen) = (content, content, null, null, false, FlowScreen.Play);
            }

            /// <summary>新しい世界を始めたら true（中身は呼ぶ側が渡す）。</summary>
            public bool RequestNew()
            {
                Reread();
                if (Current != null && (Seen != Seen.Own || Disk != Current))
                {
                    LoseSaved();
                    return false;
                }

                if (Seen != Seen.Own) { return true; }
                Ask(ConfirmKind.NewWorld, Disk, Next.Stay);
                return false;
            }

            public void BeginNew(string content)
            {
                Begin(content);
                Failed = Seen is Seen.Unreadable or Seen.Broken or Seen.Vanished or Seen.Found;
                (_swapped, _agreed, _started) = (_started, _started, null);
            }

            public void Autosave()
            {
                if (MayWrite()) { Write(); }
                else { Failed = true; }
            }

            /// <summary>確かめずに書いてよいか。始めた同意は、答えに関わらず使い切る。</summary>
            private bool MayWrite()
            {
                var (agreed, guarding) = (_agreed, Guarding);
                _agreed = null;
                if (guarding || Seen != Seen.Own) { Reread(); }
                if (!guarding) { return Seen is Seen.Own or Seen.Missing; }
                _swapped = Seen == Seen.Own ? Disk : null;
                return Seen == Seen.Missing || (Seen == Seen.Own && Disk == agreed);
            }

            /// <summary>新しい世界を始めたら true。</summary>
            public bool Save(Next next)
            {
                if (MayWrite()) { return WriteThen(next); }
                Failed = true;
                if (Seen != Seen.Unreadable) { Ask(ConfirmKind.Overwrite, _swapped ?? Disk, next); }
                return false;
            }

            public void Leave()
            {
                if (Current == Kept) { ToTitle(); }
                else { Ask(ConfirmKind.Leave, null, Next.Stay); }
            }

            public void Cancel() => (Screen, Asking) = (_from, ConfirmKind.None);

            /// <summary>新しい世界を始めたら true。</summary>
            public bool Confirm()
            {
                var kind = Asking;
                var before = Seen;
                Cancel();
                if (kind == ConfirmKind.Leave)
                {
                    ToTitle();
                    return false;
                }

                Reread();
                var same = Seen == before && Disk == _asked;
                if (kind == ConfirmKind.NewWorld)
                {
                    _started = same ? _asked : null;
                    if (same) { return true; }
                    if (Current != null) { LoseSaved(); }
                    return false;
                }

                if (same) { return WriteThen(_next); }
                Failed = true;
                _swapped = _swapped != null && Seen == Seen.Own ? Disk : null;
                return false;
            }

            /// <summary>保存したはずの今の世界が、もうファイルにあるとは言えない。</summary>
            private void LoseSaved()
            {
                (Kept, Failed) = (null, true);
                _swapped = Seen == Seen.Own ? Disk : null;
            }

            private bool WriteThen(Next next)
            {
                if (!Write()) { return false; }
                if (next == Next.Title) { ToTitle(); }
                return next == Next.NewWorld && RequestNew();
            }

            private bool Write()
            {
                Writes++;
                Failed = WriteFails;
                if (WriteFails) { return false; }
                Disk = Kept = Current;
                (Seen, _swapped) = (Seen.Own, null);
                if (SwapsAfterWrite) { (Disk, SwapsAfterWrite) = (AfterWrite, false); }
                return true;
            }

            private void Ask(ConfirmKind kind, string? target, Next next) =>
                (_from, Screen, Asking, _asked, _next) = (Screen, FlowScreen.Confirm, kind, target, next);
        }

        [Test]
        public void RandomOperationsMatchTheModel([Range(1, 16)] int seed) => Check(seed, 300, true);

        /// <summary>多くのシードでの照合（手で流す）。</summary>
        [Explicit]
        [TestCase(1000)]
        [TestCase(1500)]
        [TestCase(2000)]
        [TestCase(2500)]
        public void ManySeedsMatchTheModel(int first)
        {
            var changes = 0;
            for (var seed = first; seed < first + 500; seed++)
            {
                changes += Check(seed, 300, false).FindAll(x => x.StartsWith(PlayingAnd, StringComparison.Ordinal)).Count;
            }

            TestContext.WriteLine($"{PlayingAnd}外から変わる：{changes} 回");
            // この場面を通らない乱択になっていないことだけを見る（500 シードの実測は 46〜67 回）
            Assert.That(changes, Is.GreaterThan(20));
        }

        private static List<string> Check(int seed, int steps, bool coverage)
        {
            var almost = AlmostDone();
            var other = World(8);
            var model = new Model(new[] { almost, almost, null, Broken }[seed % 4], seed % 5 == 0);
            var store = new ProbeStore(model.Disk);
            store.Memory.ReadFailure = model.ReadFails ? Locked : null;
            var flow = NewFlow(store);
            var random = new SeededRandom(seed);
            var log = new List<string>();
            for (var i = 0; i < steps; i++)
            {
                log.Add(Step(random, model, store, flow, almost, other));
                var trace = $"シード {seed} の {i}: {string.Join(" → ", log.GetRange(Math.Max(0, log.Count - 12), Math.Min(12, log.Count)))}";
                Assert.That((flow.Screen, flow.Confirming), Is.EqualTo((model.Screen, model.Asking)), trace);
                Assert.That((store.Memory.Content, store.WriteCalls, store.DeleteCalls), Is.EqualTo((model.Disk, model.Writes, 0)), trace);
                Assert.That((flow.FoundSave, flow.HasSave), Is.EqualTo((model.Seen == Seen.Found, model.Seen is Seen.Own or Seen.Found)), trace);
                Assert.That(flow.SaveFailed, Is.EqualTo(model.Failed), trace);
                Assert.That(flow.Run == null ? null : Encode(flow.Run), Is.EqualTo(model.Current), trace);
                Assert.That(flow.HasUnsaved, Is.EqualTo(model.Current != model.Kept), trace);
            }

            if (coverage)
            {
                Assert.That(log.FindAll(x => x.StartsWith("はい", StringComparison.Ordinal)), Has.Count.GreaterThan(3), string.Join(" → ", log));
            }

            return log;
        }

        private static void Play(Model model, VoxelFlow flow, int ticks)
        {
            for (var i = 0; i < ticks && flow.Screen == FlowScreen.Play; i++)
            {
                var done = flow.Run!.Goal.All;
                flow.StepOneTick();
                model.Current = Encode(flow.Run);
                if (!done && flow.Run.Goal.All) { model.Autosave(); }
            }

            // 結果へ移る時機は GoalFlowTests が見る
            if (flow.Screen == FlowScreen.Result) { model.Screen = FlowScreen.Result; }
        }

        private static string Step(SeededRandom random, Model model, ProbeStore probe, VoxelFlow flow, string almost, string other)
        {
            var store = probe.Memory;
            void New(bool begun)
            {
                if (begun) { model.BeginNew(Encode(flow.Run!)); }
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

            // 自分のセーブが外から変わるのは、直前に読み直す場面だけにする（単一ライター）：タイトル・確認と、確かめるまで書いてはいけないセーブがある間
            if ((outside == 2 || (outside < 6 && model.Screen == FlowScreen.Confirm)) &&
                (model.Seen != Seen.Own || model.Guarding || model.Screen is FlowScreen.Title or FlowScreen.Confirm))
            {
                var kind = random.Next(5);
                if (model.Seen == Seen.Own && model.Asking is ConfirmKind.Leave) { return "（何もしない）"; }
                var playing = model.Guarding && model.Screen == FlowScreen.Play;
                store.Content = model.Disk = new[] { null, almost, other, Broken, Broken2 }[kind];
                return (playing ? PlayingAnd : "") + new[] { "消える", "A が現れる", "B が現れる", "壊れる", "別に壊れる" }[kind];
            }

            switch (model.Screen)
            {
                case FlowScreen.Title:
                    switch (random.Next(4))
                    {
                        case 0:
                            Pick(flow, Texts.NewWorld);
                            New(model.RequestNew());
                            return "新しい世界";
                        case 1:
                            Pick(flow, "あそびかた");
                            Wait(flow);
                            Tap(flow, FlowKey.Back);
                            return "あそびかた";
                        default:
                            if (model.Seen == Seen.Missing) { return "（何もしない）"; }
                            var readable = model.Seen is Seen.Own or Seen.Found;
                            Pick(flow, readable ? Texts.Continue : Texts.Reread);
                            model.Reread();
                            if (readable && model.Seen is Seen.Own or Seen.Found && readable)
                            {
                                model.Begin(model.Disk!);
                                model.Seen = Seen.Own;
                                return "つづきから";
                            }

                            return "読み直す";
                    }

                case FlowScreen.Play:
                    switch (random.Next(5))
                    {
                        case 0:
                            flow.Look(flow.TimeOf(flow.Tick) + 0.001, 0, -600);
                            Play(model, flow, 1);
                            flow.Key(flow.TimeOf(flow.Tick) + 0.001, FlowKey.Mine, true);
                            flow.Key(flow.TimeOf(flow.Tick) + 0.001, FlowKey.Mine, false);
                            Play(model, flow, 1);
                            return "掘る";
                        case 1:
                            Play(model, flow, 1 + random.Next(40));
                            return "進む";
                        case 2:
                            flow.SaveNow();
                            model.Autosave();
                            return "自動保存";
                        case 3:
                            flow.FocusLost();
                            model.Screen = FlowScreen.Paused;
                            return "フォーカス喪失";
                        default:
                            Play(model, flow, VoxelFlow.GuardTicks + 1);
                            if (flow.Screen == FlowScreen.Play)
                            {
                                Tap(flow, FlowKey.Back);
                                model.Screen = FlowScreen.Paused;
                            }

                            return "一時停止";
                    }

                case FlowScreen.Paused:
                case FlowScreen.Result:
                    var paused = model.Screen == FlowScreen.Paused;
                    switch (random.Next(6))
                    {
                        case 0:
                            Wait(flow);
                            var pending = flow.ResultPending;
                            Pick(flow, flow.Items[0]);

                            // 達成の後の待ちが残り 1 Tick だったときだけ、再開した Tick に結果へ移る
                            model.Screen = pending && flow.Screen == FlowScreen.Result ? FlowScreen.Result : FlowScreen.Play;
                            return "再開";
                        case 1:
                            Pick(flow, paused ? Texts.SaveAndTitle : "タイトルへ");
                            model.Save(Next.Title);
                            return "保存してタイトルへ";
                        case 2 when model.Failed:
                            Pick(flow, Texts.LeaveWithoutSaving);
                            model.Leave();
                            return "保存せずにタイトルへ";
                        case 3 when !paused:
                            var swap = random.Next(8);
                            if (swap < 4)
                            {
                                // 書けた直後、読み直す前に替わる。書けなければ、次に書けるまで待つ
                                var content = new[] { null, almost, other, Broken }[swap];
                                (model.SwapsAfterWrite, model.AfterWrite) = (true, content);
                                probe.AfterWrite = () => store.Content = content;
                            }

                            Pick(flow, Texts.NewWorld);
                            New(model.Save(Next.NewWorld));
                            return swap < 4 ? "結果から新しい世界（直後に差し替え）" : "結果から新しい世界";
                        case 4:
                            flow.SaveNow();
                            model.Autosave();
                            return "メニューでの SaveNow";
                        default:
                            if (!paused && !model.Failed) { return "（何もしない）"; }
                            Pick(flow, paused ? Texts.Save : Texts.RetrySave);
                            model.Save(Next.Stay);
                            return "保存する";
                    }

                default:
                    var kindAsked = model.Asking;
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
                            return "はい：" + kindAsked;
                    }
            }
        }
    }
}
