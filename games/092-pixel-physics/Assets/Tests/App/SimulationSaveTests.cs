using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Game.Core;
using IntGeometry;
using NUnit.Framework;
using SaveText;
using SaveText.TestSupport;
using static Game.App.Tests.SaveSteps;

namespace Game.App.Tests
{
    /// <summary>
    /// シミュレーションと保存の関係：復元した世界の以後の一致、達成の自動保存が書く盤面、保存の結果が世界を変えないこと、
    /// 未保存の判定、最も大きな盤面、符号化の回数。
    /// </summary>
    public sealed class SimulationSaveTests
    {
        private static readonly string _a = World(7);
        private static readonly string _almost = AlmostDone();

        // ---- 復元 ----

        /// <summary>
        /// どの Tick（走査の向きが違う偶数・奇数）で保存しても、復元した世界は同じ編集を続けると、元の世界と毎 Tick 一致する。
        /// 乱数の系列は持たず (シード, Tick, 位置) から引くので、保存するシードと Tick だけで続きが決まる。
        /// </summary>
        [Test]
        public void RestoredWorldContinuesExactly([Range(1, 12)] int seed)
        {
            var config = new SandConfig { SandGoalHeight = 30, WoodBurnLife = 40 };
            var random = new SeededRandom(seed);
            var run = new SandRun(config, seed);
            var fires = 0;
            for (var i = 0; i < 200 + seed; i++) { Edit(random, run); }
            for (var round = 0; round < 6; round++)
            {
                for (var i = 0; i < 7 + round; i++) { Edit(random, run); }
                if (round % 2 == 1) { run.Paint(random.Next(SandWorld.Width), 100, 3, Material.Fire); } // Tick の間に塗った直後
                fires += run.World.CountOf(Material.Fire);
                var text = SaveCodec.Encode(run, config);
                Assert.That(SaveCodec.TryDecode(text, config, out var loaded, out var reason), Is.True, reason);
                Assert.That(SaveCodec.Encode(loaded!, config), Is.EqualTo(text));
                var same = new SeededRandom(1000 + round);
                var other = new SeededRandom(1000 + round);
                var original = run.Clone();
                for (var i = 0; i < 120; i++)
                {
                    Edit(same, original);
                    Edit(other, loaded!);
                    Assert.That(loaded!.Hash(), Is.EqualTo(original.Hash()), $"{round} 回目の保存から {i}");
                    Assert.That((loaded.World.EditedCells, loaded.GoalTick), Is.EqualTo((original.World.EditedCells, original.GoalTick)));
                }

                Assert.That(SaveCodec.Encode(loaded!, config), Is.EqualTo(SaveCodec.Encode(original, config)));
            }

            Assert.That(fires, Is.GreaterThan(0), "燃えている途中を保存した");
        }

        private static void Edit(SeededRandom random, SandRun run)
        {
            if (random.Next(4) == 0)
            {
                run.Paint(random.Next(SandWorld.Width), random.Next(SandWorld.Height), random.Next(8), (Material)random.Next(6));
            }

            if (random.Next(8) != 0) { run.Step(); }
        }

        /// <summary>続きからの世界は時間が動いていて、押したままだった入力も結果への待ちも持ち越さない。</summary>
        [Test]
        public void ContinuedWorldStartsWithTheClockRunning()
        {
            var store = new ProbeStore(_almost);
            var flow = Continue(store);
            Tap(flow, FlowKey.PauseToggle);
            Achieve(flow);
            Pause(flow, Texts.SaveAndTitle);
            Pick(flow, Texts.Continue);
            Assert.That((flow.Screen, flow.TimeFrozen, flow.Run!.Goal.All), Is.EqualTo((FlowScreen.Play, false, true)));
            Wait(flow, 200);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play), "達成済みの世界を続けても、結果へは移らない（移行前と同じ）");
        }

        // ---- 達成の自動保存 ----

        /// <summary>
        /// 達成の起き方のどれでも、書くのは 1 回だけで、中身はその Tick を終えた盤面と一致する（更新の途中を書かない）。
        /// </summary>
        [Test]
        public void AchievementSavesTheFinishedBoardOnce(
            [Values("Tick の進行", "1 コマ送り", "ブラシ", "止めたままのブラシ", "ブラシと同じ Tick の一時停止")] string way)
        {
            var step = way is "Tick の進行" or "1 コマ送り";
            var store = new ProbeStore(step ? LastGrain() : _almost);
            var flow = NewFlow(store);
            Press(flow, FlowKey.Confirm);
            if (way is "1 コマ送り" or "止めたままのブラシ")
            {
                flow.StepOneTick();
                Tap(flow, FlowKey.PauseToggle);
            }
            else
            {
                flow.StepOneTick();
            }

            var run = flow.Run!;
            Assert.That(run.Goal.All, Is.False);
            flow.TakeEvents();
            if (step)
            {
                for (var i = 0; i < 200 && !run.Goal.All; i++)
                {
                    if (way == "1 コマ送り") { Press(flow, FlowKey.StepOnce); }
                    flow.StepOneTick();
                }
            }
            else
            {
                Press(flow, FlowKey.Digit2);
                Brush(flow, 20, 135);
                if (way == "ブラシと同じ Tick の一時停止") { Press(flow, FlowKey.Back, after: 0.003); }
                flow.StepOneTick();
            }

            Assert.That(run.Goal.All, Is.True);
            Assert.That((store.WriteCalls, store.Memory.Content), Is.EqualTo((1, Encode(run))));
            Assert.That((flow.HasUnsaved, flow.SaveFailed, flow.Notice), Is.EqualTo((false, false, Texts.GoalAchieved)));
            Assert.That(flow.TakeEvents().FindAll(x => x is FlowEvent.GoalAchieved or FlowEvent.Saved),
                Is.EqualTo(new[] { FlowEvent.GoalAchieved, FlowEvent.Saved }));
            Wait(flow, 120);
            Assert.That(store.WriteCalls, Is.EqualTo(1));
        }

        /// <summary>達成した Tick のうちに C で初期化しても、達成した世界の自動保存は失われない。</summary>
        [Test]
        public void ResetInTheSameTickKeepsTheAchievedSave()
        {
            var store = new ProbeStore(_almost);
            var flow = Continue(store);
            Press(flow, FlowKey.Digit2);
            Brush(flow, 20, 135);
            Press(flow, FlowKey.Reset, after: 0.003);
            flow.StepOneTick();
            Assert.That((flow.Run!.Goal.All, flow.Run.World.Tick, store.WriteCalls), Is.EqualTo((false, 1L, 1)));
            Assert.That(SaveCodec.TryDecode(store.Memory.Content, new SandConfig(), out var saved, out _), Is.True);
            Assert.That((saved!.Goal.All, saved.World.EditedCells), Is.EqualTo((true, 529L)));
            Wait(flow, 100);
            Assert.That((flow.Screen, store.WriteCalls), Is.EqualTo((FlowScreen.Play, 1)));
        }

        // ---- 保存の結果と世界 ----

        /// <summary>
        /// 保存の成功・失敗・保留・例外のどれでも、同じ入力なら世界は毎 Tick 同じで、保存領域を持たない素の世界とも一致する。
        /// </summary>
        [Test]
        public void SaveResultsNeverChangeTheSimulation()
        {
            var names = new[] { "成功", "失敗", "保留", "例外" };
            var flows = new List<SandFlow>();
            var stores = new List<ProbeStore>();
            foreach (var name in names)
            {
                var store = new ProbeStore(name == "保留" ? Broken : null);
                store.Memory.WriteFailure = name == "失敗" ? "容量が足りません" : null;
                stores.Add(store);
                var flow = NewFlow(store);
                if (name == "保留") { Tap(flow, FlowKey.Down); } else { flow.StepOneTick(); }
                Tap(flow, FlowKey.Confirm);
                flows.Add(flow);
            }

            var plain = new SandRun(new SandConfig(), 42);
            plain.Step();
            var random = new SeededRandom(5);
            for (var i = 0; i < 500; i++)
            {
                var (paint, x, material) = (random.Next(3) == 0, 40 + random.Next(170), 1 + random.Next(5));
                if (material == (int)Material.Water) { material = (int)Material.Stone; } // 途中で達成して結果へ移らないように、水は足さない
                foreach (var flow in flows)
                {
                    if (paint)
                    {
                        Press(flow, FlowKey.Digit1 + (material - 1));
                        Brush(flow, x, 120);
                    }

                    flow.StepOneTick();
                    if (i % 40 == 7)
                    {
                        var at = flows.IndexOf(flow);
                        if (names[at] == "例外")
                        {
                            stores[at].ThrowAtWrite = 1;
                            Assert.Throws<NotSupportedException>(() => flow.SaveNow());
                        }
                        else
                        {
                            Assert.That(flow.SaveNow(), Is.EqualTo(names[at] == "成功"));
                        }
                    }
                }

                if (paint) { plain.Paint(x, 120, 3, (Material)material); }
                plain.Step();
                for (var at = 0; at < flows.Count; at++)
                {
                    Assert.That(flows[at].Screen, Is.EqualTo(FlowScreen.Play), $"{names[at]} {i}");
                    Assert.That(flows[at].Run!.Hash(), Is.EqualTo(plain.Hash()), $"{names[at]} {i}");
                    Assert.That(flows[at].Records.Count, Is.EqualTo(i + 2), names[at]);
                }
            }
        }

        /// <summary>達成の自動保存が失敗・例外でも、達成した Tick から結果の画面まで、成功したときと同じに進む。</summary>
        [Test]
        public void FailedAchievementSaveKeepsTheSameTimeline([Values("失敗", "例外")] string kind)
        {
            var good = Continue(new ProbeStore(_almost));
            var store = new ProbeStore(_almost);
            var bad = Continue(store);
            Achieve(good);
            if (kind == "失敗")
            {
                store.Memory.WriteFailure = "容量が足りません";
                Achieve(bad);
                Assert.That(bad.Notice, Is.EqualTo(bad.SaveMessage), "失敗の理由を、達成の案内で上書きしない");
            }
            else
            {
                store.ThrowAtWrite = 1;
                Assert.Throws<NotSupportedException>(() => Achieve(bad));
            }

            for (var i = 0; i < 70; i++)
            {
                Assert.That((bad.Tick, bad.Screen, bad.Run!.Hash()), Is.EqualTo((good.Tick, good.Screen, good.Run!.Hash())), $"{i}");
                Assert.That(bad.SaveFailed, Is.True);
                good.StepOneTick();
                bad.StepOneTick();
            }

            Assert.That(bad.Screen, Is.EqualTo(FlowScreen.Result));
        }

        // ---- 未保存の判定 ----

        /// <summary>符号化しない判定が、保存する文字列の比較といつも一致する（止めたままの塗り・何も変えない塗り・1 コマ・初期化を含む）。</summary>
        [Test]
        public void UnsavedMatchesTheEncodedContent([Range(1, 8)] int seed)
        {
            var store = new ProbeStore();
            var flow = NewFlow(store, seed);
            StartNew(flow);
            var kept = World(seed);
            var random = new SeededRandom(seed);
            var counts = new int[2];
            var frozenPaints = 0;
            for (var i = 0; i < 300; i++)
            {
                var operation = random.Next(12);
                switch (operation)
                {
                    case 0:
                    case 1:
                        Tap(flow, FlowKey.PauseToggle);
                        break;
                    case 2:
                    case 3:
                    case 4:
                        var before = Encode(flow.Run!);
                        Press(flow, FlowKey.Digit1 + random.Next(5));
                        Brush(flow, 10 + random.Next(4), 130);
                        flow.StepOneTick();
                        if (flow.TimeFrozen && Encode(flow.Run!) != before) { frozenPaints++; }
                        break;
                    case 5:
                        Tap(flow, FlowKey.StepOnce);
                        break;
                    case 6 when random.Next(4) == 0:
                        Tap(flow, FlowKey.Reset);
                        kept = World(seed);
                        break;
                    case 7:
                    case 8:
                        store.Memory.WriteFailure = operation == 7 ? null : "容量が足りません";
                        if (flow.SaveNow()) { kept = Encode(flow.Run!); }
                        break;
                    default:
                        flow.StepOneTick();
                        break;
                }

                var unsaved = Encode(flow.Run!) != kept;
                Assert.That(flow.HasUnsaved, Is.EqualTo(unsaved), $"{i}: {operation}");
                counts[unsaved ? 1 : 0]++;
            }

            Assert.That((counts[0] > 10, counts[1] > 10, frozenPaints > 0), Is.EqualTo((true, true, true)), string.Join("/", counts));
        }

        /// <summary>何も塗り替えないブラシでも、初めの地形が満たしていた目標はそこで達成になる。セルも Tick も同じでも未保存とする。</summary>
        [Test]
        public void GoalWithoutAnyCellChangeIsUnsaved()
        {
            var config = new SandConfig { WaterGoalCount = 1 };
            var store = new ProbeStore();
            var flow = new SandFlow(config, new FlowSettings(), store, 7);
            flow.Start(0);
            Press(flow, FlowKey.Confirm);
            Press(flow, FlowKey.Confirm, 30, 0.002);
            flow.StepOneTick();
            Tap(flow, FlowKey.PauseToggle);
            Press(flow, FlowKey.Digit5);
            Press(flow, FlowKey.Reset, after: 0.002);
            flow.StepOneTick();
            Assert.That((flow.Run!.World.Tick, flow.HasUnsaved, flow.Run.Goal.WaterPooled), Is.EqualTo((0L, false, false)));
            Brush(flow, 0, 0);
            flow.StepOneTick();
            Assert.That((flow.Run.World.Tick, flow.Run.World.EditedCells, flow.Run.Goal.WaterPooled), Is.EqualTo((0L, 0L, true)));
            Assert.That(flow.HasUnsaved, Is.True);
        }

        /// <summary>保存に失敗した後で初期化すると、失う分は初期化した後だけを数える。何もしていなければ確かめない。</summary>
        [Test]
        public void LeavingAfterAResetCountsOnlyTheNewBoard()
        {
            var store = new ProbeStore(_a);
            var flow = Continue(store);
            store.Memory.WriteFailure = "容量が足りません";
            Wait(flow, 300);
            Assert.That(flow.SaveNow(), Is.False);
            Tap(flow, FlowKey.PauseToggle);
            Tap(flow, FlowKey.Reset);
            Assert.That((flow.SaveFailed, flow.HasUnsaved, flow.SaveMessage.Length > 0), Is.EqualTo((true, false, true)));
            Brush(flow, 20, 135);
            flow.StepOneTick();
            Pause(flow, Texts.LeaveWithoutSaving);
            Assert.That(flow.ConfirmMessage.Contains("失う分：0.0 秒、編集 29 セル", StringComparison.Ordinal), Is.True, flow.ConfirmMessage);
            Yes(flow);
            Assert.That((flow.Screen, store.Memory.Content), Is.EqualTo((FlowScreen.Title, _a)));
        }

        // ---- 大きさと費用 ----

        /// <summary>火の寿命の桁が最も多くなる設定。</summary>
        private static readonly SandConfig _longLife = new() { WoodBurnLife = short.MaxValue };

        /// <summary>1 セルごとに物質が変わる（RLE が効かない）・全てが火・その混ざりの盤面。</summary>
        private static SandRun Dense(string kind)
        {
            var start = new SandRun(_longLife, int.MinValue);
            var cells = new byte[SandWorld.CellCount];
            var life = new short[SandWorld.CellCount];
            for (var i = 0; i < cells.Length; i++)
            {
                var fire = kind == "全て火" || (kind == "火と石" && i % 2 == 0) || (kind == "火 2 つと石" && i % 3 != 0);
                cells[i] = (byte)(fire ? Material.Fire : i % 2 == 0 ? Material.Sand : Material.Stone);
                life[i] = fire ? short.MaxValue : (short)0;
            }

            var world = SandWorld.Restore(
                _longLife, int.MinValue, long.MaxValue - 1000, cells, life, long.MaxValue - 1000000, long.MaxValue - 1000000);
            return SandRun.Restore(world, start.InitialWood, new GoalState(true, true, true), long.MaxValue - 1000);
        }

        /// <summary>どの盤面でも、書いたセーブは自分で読める大きさに収まる（1 セルに、セルの記録 4 文字と火の寿命 12 文字まで）。</summary>
        [TestCase("砂と石")]
        [TestCase("火と石")]
        [TestCase("火 2 つと石")]
        [TestCase("全て火")]
        public void LargestBoardsRoundTripThroughARealFile(string kind)
        {
            var run = Dense(kind);
            var text = SaveCodec.Encode(run, _longLife);
            TestContext.Out.WriteLine($"{kind}: {text.Length} 文字");
            Assert.That(text.Length, Is.LessThan((SandWorld.CellCount * 16) + 1000));
            Assert.That((SandWorld.CellCount * 16) + 1000, Is.LessThan(600_000).And.LessThan(1024 * 1024), "SaveCodec.MaxFileBytes の説明の値");
            var folder = Path.Combine(Path.GetTempPath(), "g092-dense-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                var store = new FileSaveStore(Path.Combine(folder, "sandlab-save.txt"), SaveCodec.MaxFileBytes);
                Assert.That(store.TryWrite(text, out var failure), Is.True, failure);
                var flow = new SandFlow(_longLife, new FlowSettings(), store, 1);
                flow.Start(0);
                Assert.That(flow.HasSave, Is.True, flow.SaveMessage);
                Pick(flow, Texts.Continue);
                Assert.That(flow.SaveNow(), Is.True, flow.SaveMessage);
                run.Step();
                Assert.That(store.TryRead(out var written, out _), Is.EqualTo(SaveReadStatus.Loaded));
                Assert.That(written, Is.EqualTo(SaveCodec.Encode(run, _longLife)));
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        }

        /// <summary>
        /// 保存できていない印と未保存の判定を毎 Tick 見ても、符号化（1 回で 100 KB 以上を割り当てる）も保存領域の呼び出しもしない。
        /// 割り当ての量は .NET でだけ測れる（Mono は常に 0 を返す）。
        /// </summary>
        [Test]
        public void PlayingNeverEncodesOrTouchesTheStore()
        {
            var store = new ProbeStore(_a);
            var flow = Continue(store);
            store.Memory.WriteFailure = "容量が足りません";
            Assert.That(flow.SaveNow(), Is.False);
            Wait(flow, 10);
            var (reads, writes) = (store.ReadCalls, store.WriteCalls);
            var start = GC.GetAllocatedBytesForCurrentThread();
            Encode(flow.Run!);
            var encode = GC.GetAllocatedBytesForCurrentThread() - start;
            start = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 600; i++)
            {
                if (i % 5 == 0) { Brush(flow, 60 + (i % 90), 120); }
                flow.StepOneTick();
                Assert.That(flow.HasUnsaved && flow.SaveFailed, Is.True);
            }

            var play = (GC.GetAllocatedBytesForCurrentThread() - start) / 600;
            TestContext.Out.WriteLine($"符号化 1 回 {encode} バイト、1 Tick {play} バイト");
            Assert.That((store.ReadCalls, store.WriteCalls), Is.EqualTo((reads, writes)));
            if (encode > 0)
            {
                Assert.That(encode, Is.GreaterThan(100_000));
                Assert.That(play, Is.LessThan(2_000));
            }
        }

        [Test]
        [Explicit("性能計測。evidence に記録するときに手で流す")]
        public void SaveTiming([Values("始めた世界", "砂と石", "火と石", "全て火")] string kind)
        {
            var run = kind == "始めた世界" ? new SandRun(_longLife, 7) : Dense(kind);
            var text = string.Empty;
            var encode = new List<double>();
            var decode = new List<double>();
            for (var i = 0; i < 120; i++)
            {
                var watch = Stopwatch.StartNew();
                text = SaveCodec.Encode(run, _longLife);
                encode.Add(watch.Elapsed.TotalMilliseconds);
                watch.Restart();
                Assert.That(SaveCodec.TryDecode(text, _longLife, out _, out _), Is.True);
                decode.Add(watch.Elapsed.TotalMilliseconds);
            }

            encode.RemoveRange(0, 20);
            decode.RemoveRange(0, 20);
            encode.Sort();
            decode.Sort();
            TestContext.Out.WriteLine(
                $"{kind}: {text.Length} 文字、符号化 p50 {encode[50]:F2} ms p95 {encode[95]:F2} ms、復号 p50 {decode[50]:F2} ms p95 {decode[95]:F2} ms");
        }
    }
}
