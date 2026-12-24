using System;
using System.Collections.Generic;
using Game.Core;
using NUnit.Framework;
using SaveText;
using SaveText.TestSupport;
using static Game.App.Tests.SaveSteps;

namespace Game.App.Tests
{
    /// <summary>
    /// 達成した Tick のうちに C で初期化する場面。達成した盤面の自動保存がどう終わっても、同じ入力なら遊びは同じに進む。
    /// 保存できなければ達成した盤面は失われ（C は確かめずに捨てる仕様）、そのことが知らせに残る。
    /// </summary>
    public sealed class AchievementResetTests
    {
        private const string Good = "成功";
        private const string Fails = "書き込みの失敗";
        private const string Held = "保留";
        private const string ReadThrows = "読み込みの例外";
        private const string WriteThrows = "書き込みの例外";

        private const string ByBrush = "ブラシ";
        private const string ByOneStep = "1 コマ送り";

        private const int Seed = 7;

        /// <summary>達成の直前まで進めた遊び。</summary>
        private sealed class Play
        {
            public Play(string way, string result)
            {
                // 砂山は初めから足りている。ブラシなら水のひと塗り、1 コマ送りなら木が燃え切る Step で全てそろう
                var water = way == ByBrush ? new SandRun(new SandConfig(), Seed).World.CountOf(Material.Water) + 20 : 1;
                Config = new SandConfig { WaterGoalCount = water, SandGoalHeight = 1 };
                Way = way;

                // 読めないセーブがある所から始めた世界は、書く前に必ず読み直す
                var guarded = result is Held or ReadThrows;
                Store = new ProbeStore(guarded ? World(8) : null);
                Store.Memory.ReadFailure = guarded ? Locked : null;
                Before = Store.Memory.Content;
                Flow = new SandFlow(Config, new FlowSettings(), Store, Seed);
                Flow.Start(0);
                StartNew(Flow);
                Wait(Flow);
                for (var i = 0; i < 2; i++) { Tap(Flow, FlowKey.BrushLarger); }
                Paint(FlowKey.Digit4, 200, 110);
                for (var i = 0; i < 2; i++) { Tap(Flow, FlowKey.BrushSmaller); }
                Paint(FlowKey.Digit3, 200, 110);
                if (way == ByOneStep) { Tap(Flow, FlowKey.PauseToggle); }
                for (var i = 0; !Ready(); i++)
                {
                    Assert.That(i, Is.LessThan(2000), "木が燃え切らない");
                    if (way == ByOneStep) { Tap(Flow, FlowKey.StepOnce); } else { Flow.StepOneTick(); }
                }

                Store.Memory.WriteFailure = result == Fails ? "容量が足りません" : null;
                Store.Memory.ReadFailure = result == Held ? Locked : null;
                Store.ThrowAtRead = result == ReadThrows ? 1 : 0;
                Store.ThrowAtWrite = result == WriteThrows ? 1 : 0;
                Writes = Store.WriteCalls;
                Flow.TakeEvents();

                // 達成した時点（その Tick の Step の前）の盤面
                var achieved = Flow.Run!.Clone();
                if (way == ByBrush) { achieved.Paint(20, 135, Flow.BrushRadius, Material.Water); } else { achieved.Step(); }
                Assert.That((Flow.Run.Goal.All, achieved.Goal.All, achieved.GoalTick), Is.EqualTo((false, true, achieved.World.Tick)));
                Achieved = SaveCodec.Encode(achieved, Config);
                Base = (Flow.Tick, Flow.ScreenVersion);
            }

            public ProbeStore Store { get; }

            public SandFlow Flow { get; }

            public SandConfig Config { get; }

            public string? Before { get; }

            public string Achieved { get; }

            public int Writes { get; }

            private (long Tick, int Version) Base { get; }

            private string Way { get; }

            private void Paint(FlowKey material, int x, int y)
            {
                Press(Flow, material);
                Brush(Flow, x, y);
                Flow.StepOneTick();
            }

            /// <summary>あと 1 回のブラシ（1 コマ）で全ての目標がそろう。</summary>
            private bool Ready()
            {
                if (Way == ByBrush) { return Flow.Run!.Goal.WoodBurned; }
                var ahead = Flow.Run!.Clone();
                ahead.Step();
                return ahead.Goal.All;
            }

            /// <summary>保存の結果によらず同じになるはずの、遊びの状態。</summary>
            public string State() => string.Join(
                " ", Flow.Tick - Base.Tick, Flow.Screen, Flow.Run!.World.Tick, Flow.Run.World.EditedCells, Flow.Run.Hash(), Flow.Run.GoalTick,
                Flow.Run.Goal.WaterPooled, Flow.Run.Goal.WoodBurned, Flow.Run.Goal.SandPiled, Flow.Selected, Flow.BrushRadius,
                Flow.TimeFrozen, Flow.Records.Count, Flow.Records.Count == 0 ? 0u : Flow.Records[Flow.Records.Count - 1].Hash,
                Flow.ScreenVersion - Base.Version, Flow.HasUnsaved);

            /// <summary>達成 → C を同じ Tick に届ける。石のキーと C は押したまま、C の後と次の Tick にも古い画面への入力が残っている。</summary>
            public void Queue()
            {
                var time = Flow.TimeOf(Flow.Tick);
                if (Way == ByBrush)
                {
                    Press(Flow, FlowKey.Digit2);
                    Brush(Flow, 20, 135);
                }
                else
                {
                    Press(Flow, FlowKey.StepOnce);
                }

                Flow.Key(time + 0.0025, FlowKey.Digit5, true, 20);
                Flow.Key(time + 0.003, FlowKey.Reset, true, 21);
                Flow.Key(time + 0.004, FlowKey.Digit3, true, 22);
                Flow.BrushPointer(time + 0.005, 100, 135, 0, true);
                Flow.Key(time + 0.020, FlowKey.Digit4, true, 23);
                Flow.BrushPointer(time + 0.021, 110, 135, 0, true);
                Flow.Key(time + 0.022, FlowKey.Reset, false, 21);
            }
        }

        private static void Expect(string result, Action action)
        {
            if (result is ReadThrows or WriteThrows) { Assert.Throws<NotSupportedException>(() => action()); }
            else { action(); }
        }

        private static int Count(List<FlowEvent> events, FlowEvent kind) => events.FindAll(x => x == kind).Count;

        [Test]
        public void ResetInTheAchievementTickIsTheSameForEverySaveResult(
            [Values(ByBrush, ByOneStep)] string way,
            [Values(Good, Fails, Held, ReadThrows, WriteThrows)] string result)
        {
            var good = new Play(way, Good);
            var play = new Play(way, result);
            var (flow, store) = (play.Flow, play.Store);
            good.Queue();
            play.Queue();
            good.Flow.StepOneTick();
            Expect(result, flow.StepOneTick);

            // 初期化した世界が、その Tick の終わりまで進んでいる
            var plain = new SandRun(play.Config, Seed);
            if (way == ByBrush) { plain.Step(); }
            Assert.That(SaveCodec.Encode(flow.Run!, play.Config), Is.EqualTo(SaveCodec.Encode(plain, play.Config)));
            Assert.That((flow.Run!.Goal.All, flow.Run.GoalTick, flow.Selected), Is.EqualTo((false, -1L, Material.Stone)));

            // 書くのは達成した盤面だけで、新しい世界はそこに混ざらない
            Assert.That(store.Memory.Content, Is.EqualTo(result == Good ? play.Achieved : play.Before));
            Assert.That(store.WriteCalls - play.Writes, Is.EqualTo(result is Held or ReadThrows ? 0 : 1));
            Assert.That(flow.SaveFailed, Is.EqualTo(result != Good));
            Assert.That(flow.SaveMessage.StartsWith(Texts.AchievementLost, StringComparison.Ordinal), Is.EqualTo(result != Good), flow.SaveMessage);
            Assert.That(flow.SaveMessage.Length == 0, Is.EqualTo(result == Good));
            if (result is ReadThrows or WriteThrows) { Assert.That(flow.SaveMessage, Does.EndWith(Texts.SaveUnfinished)); }

            var events = flow.TakeEvents();
            Assert.That((Count(events, FlowEvent.GoalAchieved), Count(events, FlowEvent.Reset)), Is.EqualTo((1, 1)));
            Assert.That(
                (Count(events, FlowEvent.Saved), Count(events, FlowEvent.SaveFailed)),
                Is.EqualTo((result == Good ? 1 : 0, result is Fails or Held ? 1 : 0)));
            Assert.That(flow.Notice, Is.EqualTo(good.Flow.Notice));

            // 以後も同じに進む：押したままのキーは効かず、離して押し直せば効く。結果の画面へは移らない
            var writes = store.WriteCalls;
            for (var i = 0; i < 100; i++)
            {
                Assert.That(play.State(), Is.EqualTo(good.State()), $"{i}");
                foreach (var one in new[] { good.Flow, flow })
                {
                    var time = one.TimeOf(one.Tick);
                    if (i == 5) { one.Key(time + 0.001, FlowKey.Digit5, true, 20); }
                    if (i == 6) { one.Key(time + 0.001, FlowKey.Digit3, false, 22); }
                    if (i == 7) { Press(one, FlowKey.Digit3, 22); }
                    if (i is >= 10 and < 14) { Brush(one, 60 + i, 120); }
                    if (i == 40) { Press(one, FlowKey.Reset, 21); }
                    if (i == 50) { Brush(one, 90, 120); }
                    one.StepOneTick();
                }
            }

            events = flow.TakeEvents();
            Assert.That((Count(events, FlowEvent.Reset), Count(events, FlowEvent.GoalAchieved)), Is.EqualTo((1, 0)));
            Assert.That((flow.Screen, flow.Selected, store.WriteCalls), Is.EqualTo((FlowScreen.Play, Material.Fire, writes)));

            // 直った後の保存は今の世界を書く（達成した盤面は戻らない）
            store.Memory.WriteFailure = null;
            store.Memory.ReadFailure = null;
            Pause(flow, Texts.Save);
            Assert.That(flow.Screen == FlowScreen.Confirm, Is.EqualTo(result is Held or ReadThrows), "読めなくなった後のセーブは確かめる");
            if (flow.Screen == FlowScreen.Confirm) { Yes(flow); }
            Assert.That(store.Memory.Content, Is.EqualTo(SaveCodec.Encode(flow.Run!, play.Config)));
            Assert.That((flow.SaveFailed, flow.HasUnsaved, flow.SaveMessage), Is.EqualTo((false, false, string.Empty)));
        }

        /// <summary>1 フレームに数 Tick 進む途中で例外が出ても、次の呼び出しで残りの Tick に追いつき、初期化は 1 回だけ。</summary>
        [Test]
        public void ExceptionInTheMiddleOfAFrameLosesNoTick([Values(ReadThrows, WriteThrows)] string result)
        {
            var good = new Play(ByBrush, Good);
            var play = new Play(ByBrush, result);
            good.Queue();
            play.Queue();
            var now = play.Flow.TimeOf(play.Flow.Tick + 4) + 0.001;
            good.Flow.Advance(good.Flow.TimeOf(good.Flow.Tick + 4) + 0.001);
            Expect(result, () => play.Flow.Advance(now));
            play.Flow.Advance(now);
            Assert.That(play.State(), Is.EqualTo(good.State()));
            Assert.That(Count(play.Flow.TakeEvents(), FlowEvent.Reset), Is.EqualTo(1));
        }

        /// <summary>達成の前から保存できていなくても、達成した盤面を保存できたら、その知らせは消える。新しい世界は未保存のまま。</summary>
        [Test]
        public void SavingTheAchievedBoardDoesNotCoverTheNewWorld()
        {
            var play = new Play(ByBrush, Fails);
            var (flow, store) = (play.Flow, play.Store);
            Assert.That(flow.SaveNow(), Is.False);
            store.Memory.WriteFailure = null;
            play.Queue();
            flow.StepOneTick();
            Assert.That((flow.SaveFailed, flow.HasUnsaved, store.Memory.Content), Is.EqualTo((false, true, play.Achieved)));
            Assert.That(flow.SaveNow(), Is.True);
            Assert.That((flow.HasUnsaved, store.Memory.Content), Is.EqualTo((false, SaveCodec.Encode(flow.Run!, play.Config))));
        }
    }
}
