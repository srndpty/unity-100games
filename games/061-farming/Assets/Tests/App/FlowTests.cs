using System;
using Game.Core;
using NUnit.Framework;
using SaveText;

namespace Game.App.Tests
{
    public sealed class FlowTests
    {
        [Test]
        public void Title_Start_WritesTheFirstMorning()
        {
            var store = new MemorySaveStore();
            var flow = AppLab.NewFlow(7, store: store);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(flow.CanContinue, Is.False);
            AppLab.StartFarm(flow);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Farm));
            Assert.That(flow.State!.Day, Is.EqualTo(1));
            Assert.That(FarmSaveCodec.TryDecode(flow.Rules, store.Content, out var saved, out var error), Is.True, error?.ToString());
            Assert.That(saved!.Day, Is.EqualTo(1));
            Assert.That(flow.CanContinue, Is.True);
        }

        [Test]
        public void HowTo_ReturnsToTitle()
        {
            var flow = AppLab.NewFlow();
            AppLab.Tap(flow, InputButton.Down);
            AppLab.Tap(flow, InputButton.Down);
            Assert.That(flow.MenuCursor, Is.EqualTo(FarmFlow.TitleHowTo));
            AppLab.Tap(flow, InputButton.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.HowTo));
            AppLab.Tap(flow, InputButton.Cancel);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
        }

        [Test]
        public void ContinueWithoutSave_IsRejected()
        {
            var flow = AppLab.NewFlow();
            AppLab.Tap(flow, InputButton.Down);
            AppLab.Tap(flow, InputButton.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(flow.Notice, Does.Contain("セーブ"));
        }

        [Test]
        public void Pause_StopsTicks_ForgetsHeldKeys_AndResumes()
        {
            var flow = AppLab.NewFlow();
            AppLab.StartFarm(flow);
            flow.Press(InputButton.Down);
            flow.StepTicks(3);
            Assert.That(flow.HeldDir, Is.EqualTo((int)Dir.Down));
            AppLab.Tap(flow, InputButton.Cancel);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Assert.That(flow.HeldDir, Is.EqualTo(Farmer.NoDir));
            var h = flow.State!.Hash();
            flow.StepTicks(50);
            Assert.That(flow.State.Hash(), Is.EqualTo(h), "一時停止の間は Tick が止まる");
            AppLab.Tap(flow, InputButton.Cancel);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Farm));
        }

        [Test]
        public void SaveAndTitle_ThenContinue_RestoresTheSameState()
        {
            var store = new MemorySaveStore();
            var flow = AppLab.NewFlow(9, store: store);
            AppLab.RunUntil(flow, f => f.State != null && f.State.Day == 3 && f.Screen == FlowScreen.Farm && f.State.Tick > 200);
            var h = flow.State!.Hash();
            AppLab.Tap(flow, InputButton.Cancel);
            AppLab.Tap(flow, InputButton.Down);
            AppLab.Tap(flow, InputButton.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(flow.CanContinue, Is.True);

            // 作り直した Flow（起動し直し）からも続きを読める
            var again = AppLab.NewFlow(1, store: store);
            Assert.That(again.CanContinue, Is.True);
            AppLab.Tap(again, InputButton.Down);
            again.Press(InputButton.Confirm);
            again.FlushIntents(); // Tick を進めずに比べる
            Assert.That(again.Screen, Is.EqualTo(FlowScreen.Farm));
            Assert.That(again.State!.Hash(), Is.EqualTo(h));
        }

        [Test]
        public void FocusLoss_Pauses_AndDropsLaterInput()
        {
            var flow = AppLab.NewFlow();
            AppLab.StartFarm(flow);
            flow.Press(InputButton.Down);
            flow.OnFocusChanged(false);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            flow.Press(InputButton.Cancel);
            flow.StepTicks(1);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused), "喪失の後に届いた入力は当てはめない");
            flow.OnFocusChanged(true);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused), "戻っても手で再開する");
            Assert.That(flow.HeldDir, Is.EqualTo(Farmer.NoDir));
        }

        [Test]
        public void Shop_IsModal_StopsTicks_AndBuys()
        {
            var flow = AppLab.NewFlow();
            AppLab.StartFarm(flow);
            AppLab.OpenShop(flow);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Shop));
            var s = flow.State!;
            var x = s.Farmer.X;
            var tick = s.Tick;
            AppLab.Tap(flow, InputButton.Down);
            AppLab.Tap(flow, InputButton.Right);
            AppLab.Tap(flow, InputButton.Right);
            Assert.That(flow.ShopCursor, Is.EqualTo(1));
            Assert.That(flow.ShopCount, Is.EqualTo(3));
            Assert.That(s.Farmer.X, Is.EqualTo(x), "店の中の入力で歩かない");
            Assert.That(s.Tick, Is.EqualTo(tick), "店の間は Tick が止まる");
            long money = s.Money;
            AppLab.Tap(flow, InputButton.Use);
            Assert.That(s.SeedCount(1), Is.EqualTo(3));
            Assert.That(s.Money, Is.EqualTo(money - (3 * s.Rules.Crop(1).SeedPrice)));
            Assert.That(flow.Cues.Buy, Is.EqualTo(1));

            // 足りないときは拒否して案内を出す
            for (int i = 0; i < 40; i++) { flow.Press(InputButton.Right); }
            AppLab.Tap(flow, InputButton.Use);
            Assert.That(flow.Cues.Reject, Is.EqualTo(1));
            Assert.That(flow.Notice, Is.EqualTo(FarmFlow.RejectText(Reject.NoMoney)));
            AppLab.Tap(flow, InputButton.Cancel);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Farm));
        }

        [Test]
        public void Sleeping_ShowsTheNight_SavesTheMorning_AndExtraUseDoesNotRunAnotherNight()
        {
            var store = new MemorySaveStore();
            var flow = AppLab.NewFlow(store: store);
            AppLab.StartFarm(flow);
            AppLab.GoFace(flow, DayScheduler.Wake.X, DayScheduler.Wake.Y, Dir.Up);
            flow.Press(InputButton.Use);
            flow.Release(InputButton.Use);
            flow.Press(InputButton.Use, key: 1);
            flow.StepTicks(1);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Night));
            Assert.That(flow.LastNight!.Day, Is.EqualTo(1));
            Assert.That(flow.State!.Day, Is.EqualTo(2));
            Assert.That(FarmSaveCodec.TryDecode(flow.Rules, store.Content, out var saved, out _), Is.True);
            Assert.That(saved!.Day, Is.EqualTo(2));
            Assert.That(saved.Hash(), Is.EqualTo(flow.State.Hash()));

            // 夜の報告の間は Tick が止まり、決定を 2 回押しても夜は 1 回
            flow.StepTicks(30);
            Assert.That(flow.State.Day, Is.EqualTo(2));
            flow.Press(InputButton.Confirm);
            flow.Press(InputButton.Use);
            flow.StepTicks(1);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Farm));
            Assert.That(flow.State.Day, Is.EqualTo(2));
            Assert.That(flow.Pending, Is.Empty, "画面が変わったら同じフレームの残りの入力を捨てる");
        }

        [Test]
        public void Finishing_DeletesTheSave_AndReplayUsesANewSeed()
        {
            var store = new MemorySaveStore();
            var flow = AppLab.NewFlow(5, store: store);
            var first = AppLab.RunToResult(flow);
            Assert.That(store.Content, Is.Null);
            Assert.That(flow.CanContinue, Is.False);
            Assert.That(flow.Cues.Success + flow.Cues.Failure, Is.EqualTo(1));
            int seed = first.Seed;

            // 結果の後の操作は拒否（Core の状態は変わらない）
            var h = first.Hash();
            flow.Press(InputButton.Left);
            flow.StepTicks(10);
            Assert.That(first.Hash(), Is.EqualTo(h));

            AppLab.Tap(flow, InputButton.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Farm));
            Assert.That(flow.State!.Seed, Is.Not.EqualTo(seed));
            Assert.That(flow.State.Day, Is.EqualTo(1));
            Assert.That(store.Content, Is.Not.Null, "新しい試合のはじめのセーブ");
        }

        [Test]
        public void ResultToTitle_LooksLikeAFreshStart()
        {
            var flow = AppLab.NewFlow(5);
            AppLab.RunToResult(flow);
            AppLab.Tap(flow, InputButton.Down);
            AppLab.Tap(flow, InputButton.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(flow.State, Is.Null);
            Assert.That(flow.MenuCursor, Is.EqualTo(FarmFlow.TitleStart));
            Assert.That(flow.CanContinue, Is.False);
        }

        [Test]
        public void SaveFailure_IsShown_AndTheGameGoesOn()
        {
            var store = new MemorySaveStore { WriteFailure = "容量が足りません" };
            var flow = AppLab.NewFlow(store: store);
            AppLab.StartFarm(flow);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Farm));
            Assert.That(flow.Notice, Does.Contain("容量が足りません"));
            Assert.That(flow.CanContinue, Is.False);
            AppLab.Sleep(flow);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Night));
            Assert.That(flow.Notice, Does.Contain("失敗"));
        }

        [Test]
        public void BrokenOrUnreadableSave_IsReportedOnTheTitle()
        {
            var broken = new MemorySaveStore { Content = "kind=farm-061\nversion=1\n" };
            var a = AppLab.NewFlow(store: broken);
            Assert.That(a.CanContinue, Is.False);
            Assert.That(a.Notice, Does.Contain("セーブを読めません"));

            var unreadable = new MemorySaveStore { ReadFailure = "アクセスが拒否されました" };
            var b = AppLab.NewFlow(store: unreadable);
            Assert.That(b.CanContinue, Is.False);
            Assert.That(b.Notice, Does.Contain("アクセスが拒否されました"));
        }

        [Test]
        public void ToolAndUseInOneTick_ApplyInOrder()
        {
            var flow = AppLab.NewFlow();
            AppLab.StartFarm(flow);
            AppLab.GoFace(flow, 8, 3, Dir.Up);
            flow.Press(InputButton.ToolCan);
            flow.Press(InputButton.ToolHoe);
            flow.Press(InputButton.Use);
            flow.StepTicks(1);
            Assert.That(flow.State!.PlotAt(8, 2).Tilled, Is.True, "最後に選んだクワで耕す");
            Assert.That(flow.Cues.Till, Is.EqualTo(1));
        }

        [Test]
        public void TimedInput_GivesTheSameResult_AtAnyFrameRate()
        {
            // 押下・解放の時刻を決めておき、フレームの間隔だけを変えて届ける
            var events = new (double time, InputButton button, bool press)[]
            {
                (0.10, InputButton.Down, true),
                (0.55, InputButton.Down, false),
                (0.60, InputButton.Right, true),
                (1.30, InputButton.Right, false),
                (1.32, InputButton.Up, true),
                (1.36, InputButton.Up, false),
                (1.50, InputButton.ToolHoe, true),
                (1.55, InputButton.Use, true),
                (2.00, InputButton.Right, true),
                (2.90, InputButton.Right, false),
            };

            uint? expected = null;
            foreach (var fps in new[] { 30.0, 60.0, 144.0, 17.0 })
            {
                var flow = AppLab.NewFlow(3);
                AppLab.StartFarm(flow);
                double t0 = 10;
                flow.Advance(t0);
                int next = 0;
                for (double now = t0; now < t0 + 3.5; now += 1.0 / fps)
                {
                    while (next < events.Length && t0 + events[next].time <= now)
                    {
                        var e = events[next++];
                        flow.Enqueue(new Intent(e.button, e.press, 0, t0 + e.time));
                    }

                    flow.Advance(now);
                }

                flow.Advance(t0 + 3.5);
                var h = flow.State!.Hash();
                expected ??= h;
                Assert.That(h, Is.EqualTo(expected), $"{fps} fps");
            }
        }

        [Test]
        public void Settings_AreValidated()
        {
            Assert.Throws<ArgumentException>(() => _ = new FarmFlow(new FarmConfig { GoalMoney = 0 }, new MemorySaveStore(), 1));
            Assert.Throws<ArgumentException>(() => _ = new FarmFlow(new FarmConfig(), new MemorySaveStore(), 1, new FlowSettings { MaxTicksPerFrame = 0 }));
        }
    }
}
