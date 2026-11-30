using System;
using System.Collections.Generic;
using System.Linq;
using Game.Core;
using NUnit.Framework;
using SaveText;

namespace Game.App.Tests
{
    /// <summary>セーブの失敗・削除の失敗で、今の農場や終わった試合の扱いを誤らないこと。</summary>
    public sealed class SaveFailureTests
    {
        [Test]
        public void SaveAndTitle_WhenWritingFails_StaysPaused_KeepsTheFarm_ThenRetrySucceeds()
        {
            var store = new MemorySaveStore();
            var flow = AppLab.NewFlow(9, store: store);
            AppLab.StartFarm(flow);
            AppLab.Sleep(flow);
            AppLab.Tap(flow, InputButton.Confirm); // 2 日目の朝（自動セーブ済み）
            var morning = store.Content;
            AppLab.GoFace(flow, 9, 3, Dir.Up);
            AppLab.Tap(flow, InputButton.Use); // 耕す
            var state = flow.State!;
            var hash = state.Hash();
            Assert.That(state.PlotAt(9, 2).Tilled, Is.True);

            store.WriteFailure = "アクセスが拒否されました";
            AppLab.Tap(flow, InputButton.Cancel);
            AppLab.Tap(flow, InputButton.Down);
            AppLab.Tap(flow, InputButton.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused), "書けなかったら一時停止に留まる");
            Assert.That(flow.State, Is.SameAs(state), "今の農場を捨てない");
            Assert.That(flow.State!.Hash(), Is.EqualTo(hash));
            Assert.That(store.Content, Is.EqualTo(morning), "古いセーブは変わらない");
            Assert.That(flow.Notice, Does.Contain("アクセスが拒否されました"));
            Assert.That(flow.MenuCursor, Is.EqualTo(FarmFlow.PauseSaveTitle));

            // 保存領域が戻れば、やり直しでタイトルへ戻り、続きから同じ状態になる
            store.WriteFailure = null;
            AppLab.Tap(flow, InputButton.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(flow.CanContinue, Is.True);
            AppLab.Tap(flow, InputButton.Down);
            flow.Press(InputButton.Confirm);
            flow.Release(InputButton.Confirm);
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Farm));
            Assert.That(flow.State!.Hash(), Is.EqualTo(hash));
        }

        [Test]
        public void SaveAndTitle_WhenWritingFails_CanResumeTheFarm()
        {
            var store = new MemorySaveStore();
            var flow = AppLab.NewFlow(9, store: store);
            AppLab.StartFarm(flow);
            var hash = flow.State!.Hash();
            store.WriteFailure = "容量が足りません";
            AppLab.Tap(flow, InputButton.Cancel);
            AppLab.Tap(flow, InputButton.Down);
            AppLab.Tap(flow, InputButton.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            flow.Press(InputButton.Cancel);
            flow.FlushIntents(); // Tick を進めずに比べる
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Farm));
            Assert.That(flow.State!.Hash(), Is.EqualTo(hash));
        }

        [Test]
        public void FinishedGame_WhoseSaveCouldNotBeDeleted_IsNotOfferedToContinue()
        {
            var store = new MemorySaveStore();
            var flow = AppLab.NewFlow(4, store: store);
            AppLab.RunUntil(flow, f => f.Screen == FlowScreen.Farm && f.State!.Day == 7);
            Assert.That(store.Content, Is.Not.Null);
            store.WriteFailure = "ロックされています";
            AppLab.RunToResult(flow);
            Assert.That(store.Content, Is.Not.Null, "消せずに残った");

            // 結果 → タイトル。読み直しても終わった試合の古いセーブを「続きから」に出さない
            AppLab.Tap(flow, InputButton.Down);
            AppLab.Tap(flow, InputButton.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(flow.CanContinue, Is.False);
            Assert.That(flow.Notice, Does.Contain("ロックされています"));

            // 保存領域が戻ったら、次に読むときに消し直す
            store.WriteFailure = null;
            AppLab.Tap(flow, InputButton.Down);
            AppLab.Tap(flow, InputButton.Down);
            AppLab.Tap(flow, InputButton.Confirm); // 遊び方
            AppLab.Tap(flow, InputButton.Cancel); // タイトルへ（読み直す）
            Assert.That(store.Content, Is.Null);
            Assert.That(flow.CanContinue, Is.False);
        }
    }

    /// <summary>時刻付きの入力が、Tick の途中の画面の切り替え（種屋・夜の報告）をまたいで別の操作にならないこと。</summary>
    public sealed class TimedTransitionTests
    {
        private static FarmFlow AtShopFront(double t0)
        {
            var flow = AppLab.NewFlow(3);
            AppLab.StartFarm(flow);
            AppLab.GoFace(flow, 16, 3, Dir.Right);
            flow.Advance(t0);
            return flow;
        }

        [Test]
        public void UsesPressedOnTheFarm_DoNotBuyInTheShopThatOpened()
        {
            const double t0 = 20;
            var flow = AtShopFront(t0);
            var money = flow.State!.Money;
            flow.Enqueue(new Intent(InputButton.Use, true, 0, t0 + 0.001));
            flow.Enqueue(new Intent(InputButton.Use, false, 0, t0 + 0.002));
            flow.Enqueue(new Intent(InputButton.Right, true, 0, t0 + 0.040));
            flow.Enqueue(new Intent(InputButton.Use, true, 0, t0 + 0.050));
            flow.Enqueue(new Intent(InputButton.Use, false, 0, t0 + 0.051));
            flow.Advance(t0 + 0.1);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Shop));
            Assert.That(flow.State!.Money, Is.EqualTo(money), "農場で押した 2 回目の Space は買わない");
            Assert.That(flow.ShopCount, Is.EqualTo(1), "農場で押した右は数を変えない");
            for (int c = 0; c < FarmConfig.CropCount; c++) { Assert.That(flow.State.SeedCount(c), Is.Zero); }

            // 店が開いた後に押したものは効く
            flow.Enqueue(new Intent(InputButton.Use, true, 0, t0 + 0.2));
            flow.Advance(t0 + 0.25);
            Assert.That(flow.State.SeedCount(0), Is.EqualTo(1));
        }

        [Test]
        public void UsePressedBeforeSleeping_DoesNotCloseTheNightReport()
        {
            const double t0 = 30;
            var flow = AppLab.NewFlow(3);
            AppLab.StartFarm(flow);
            AppLab.GoFace(flow, DayScheduler.Wake.X, DayScheduler.Wake.Y, Dir.Up);
            flow.Advance(t0);
            flow.Enqueue(new Intent(InputButton.Use, true, 0, t0 + 0.001));
            flow.Enqueue(new Intent(InputButton.Use, false, 0, t0 + 0.002));
            flow.Enqueue(new Intent(InputButton.Use, true, 0, t0 + 0.050));
            flow.Advance(t0 + 0.1);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Night), "夜の報告を読まないうちに閉じない");
            Assert.That(flow.State!.Day, Is.EqualTo(2));
        }

        [Test]
        public void SameEvents_GiveTheSameResult_AtAnyFrameRate_AcrossTheShop()
        {
            var events = new (double time, InputButton button, bool press)[]
            {
                (0.100, InputButton.Use, true),
                (0.105, InputButton.Use, false),
                (0.110, InputButton.Use, true), // 店が開く Tick（0.1167 秒）より前に農場で押した 2 回目
                (0.112, InputButton.Use, false),
                (0.60, InputButton.Use, true),
                (0.62, InputButton.Use, false),
                (0.70, InputButton.Cancel, true),
            };

            uint? expected = null;
            foreach (var fps in new[] { 30.0, 60.0, 144.0, 17.0 })
            {
                const double t0 = 40;
                var flow = AtShopFront(t0);
                int next = 0;
                for (double now = t0; now < t0 + 1.0; now += 1.0 / fps)
                {
                    while (next < events.Length && t0 + events[next].time <= now)
                    {
                        var e = events[next++];
                        flow.Enqueue(new Intent(e.button, e.press, 0, t0 + e.time));
                    }

                    flow.Advance(now);
                }

                flow.Advance(t0 + 1.0);
                Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Farm), $"{fps} fps");
                Assert.That(flow.State!.SeedCount(0), Is.EqualTo(1), $"{fps} fps：店が開いた後の 1 回だけ買う");
                var h = flow.State.Hash();
                expected ??= h;
                Assert.That(h, Is.EqualTo(expected), $"{fps} fps");
            }
        }
    }

    /// <summary>フォーカスを失っている間の入力の扱い。</summary>
    public sealed class FocusTests
    {
        [Test]
        public void FocusLoss_CancelsTheQueuedUse_ResumingDoesNotRunIt()
        {
            var flow = AppLab.NewFlow(3, new FarmConfig { RainPercent = 0 });
            AppLab.StartFarm(flow);
            AppLab.GoFace(flow, 9, 8, Dir.Up);
            flow.Press(InputButton.Up);
            flow.StepTicks(1); // (9, 7) へ歩き始める
            AppLab.Tap(flow, InputButton.Use);
            Assert.That(flow.State!.Farmer.UseQueued, Is.True);
            var energy = flow.State.Energy;

            flow.OnFocusChanged(false);
            Assert.That(flow.State.Farmer.UseQueued, Is.False, "未実行の先行入力も消す");
            flow.OnFocusChanged(true);
            AppLab.Tap(flow, InputButton.Cancel); // 手で再開
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Farm));
            flow.StepTicks(30);
            Assert.That(flow.State.PlotAt(9, 6).Tilled, Is.False, "再開しても前の「使う」を実行しない");
            Assert.That(flow.State.Energy, Is.EqualTo(energy));
        }

        [Test]
        public void PausingWithEsc_AlsoCancelsTheQueuedUse()
        {
            var flow = AppLab.NewFlow(3);
            AppLab.StartFarm(flow);
            AppLab.GoFace(flow, DayScheduler.Wake.X, DayScheduler.Wake.Y + 1, Dir.Up);
            flow.Press(InputButton.Up);
            flow.StepTicks(1); // 寝床の前へ歩き始める
            flow.Release(InputButton.Up);
            AppLab.Tap(flow, InputButton.Use);
            Assert.That(flow.State!.Farmer.UseQueued, Is.True);
            AppLab.Tap(flow, InputButton.Cancel);
            AppLab.Tap(flow, InputButton.Cancel);
            flow.StepTicks(30);
            Assert.That(flow.State!.Day, Is.EqualTo(1), "戸口の前に着いても寝ない");
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Farm));
        }

        [Test]
        public void InputQueuedWhileUnfocused_IsDropped_EvenIfFocusReturnsBeforeItIsApplied()
        {
            var flow = AppLab.NewFlow();
            flow.OnFocusChanged(false);
            flow.Press(InputButton.Confirm);
            flow.Release(InputButton.Confirm);
            flow.OnFocusChanged(true);
            flow.Advance(1.0);
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title), "喪失中に届いた決定は始めない");

            AppLab.StartFarm(flow);
            flow.OnFocusChanged(false);
            flow.Press(InputButton.Cancel);
            flow.OnFocusChanged(true);
            flow.StepTicks(1);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused), "喪失中に届いた Esc で再開しない");
        }
    }

    /// <summary>操縦役が操作ごとに事後条件を確かめること。</summary>
    public sealed class PilotCheckTests
    {
        [Test]
        public void EveryOperation_IsConfirmed_OnEverySeed()
        {
            for (int seed = 1; seed <= 20; seed++)
            {
                var pilot = new Autopilot();
                var s = AppLab.RunToResult(AppLab.NewFlow(seed), pilot);
                Assert.That(pilot.Failures, Is.Empty, $"シード {seed}");
                Assert.That(pilot.Confirmed, Is.GreaterThan(100), $"シード {seed}");
                Assert.That(pilot.Harvests, Is.GreaterThan(0));
                Assert.That(s.Succeeded, Is.True);
            }
        }

        [Test]
        public void OperationsThatDoNotTakeEffect_AreReportedWithReasons_AndThePilotDoesNotHang()
        {
            var flow = AppLab.NewFlow(5);
            var pilot = new Autopilot();

            // 農場の「使う」だけが届かない（キーが壊れた）
            void Send(Intent i)
            {
                if (flow.Screen == FlowScreen.Farm && i.Button == InputButton.Use) { return; }
                flow.Enqueue(i);
            }

            for (int t = 0; t < 3000; t++)
            {
                pilot.Drive(flow, Send);
                flow.StepTicks(1);
            }

            Assert.That(pilot.Failures, Is.Not.Empty);
            Assert.That(pilot.Failures[0], Does.Contain("効きません"));
            Assert.That(pilot.Failures.Count, Is.GreaterThan(3), "失敗の後も段取りを作り直して続ける");
        }

        [Test]
        public void ShopPurchaseThatIsRejected_IsReported()
        {
            var flow = AppLab.NewFlow(5);
            var pilot = new Autopilot();

            // 店の「使う」（買う）だけが届かない
            void Send(Intent i)
            {
                if (flow.Screen == FlowScreen.Shop && i.Button == InputButton.Use) { return; }
                flow.Enqueue(i);
            }

            for (int t = 0; t < 3000 && pilot.Failures.Count == 0; t++)
            {
                pilot.Drive(flow, Send);
                flow.StepTicks(1);
            }

            Assert.That(pilot.Failures, Is.Not.Empty);
            Assert.That(pilot.Failures[0], Does.Contain("買えません"));
        }

        [Test]
        public void RipeRegrowingCrop_OnTheLastDay_IsHarvestedButNotWatered()
        {
            // トマトだけを植える。7 日目の朝に実ったトマトは収穫しても、もう実る夜がないので水をやらない
            var pilot = new Autopilot { FixedCrop = 3 };
            var flow = AppLab.NewFlow(11, new FarmConfig { RainPercent = 0 });
            AppLab.RunUntil(flow, f => f.Screen == FlowScreen.Farm && f.State!.Day == 7, pilot);
            var harvestsBefore = pilot.Harvests;
            var s = AppLab.RunToResult(flow, pilot);
            Assert.That(pilot.Failures, Is.Empty);
            Assert.That(pilot.Harvests, Is.GreaterThan(harvestsBefore), "7 日目に収穫した");
            Assert.That(s.Energy, Is.EqualTo(s.Rules.MaxEnergy), "7 日目は体力を使わない（水をやらない）");
        }

        [Test]
        public void WillMatureInTime_CountsTheRegrowAfterTodaysHarvest()
        {
            var rules = FarmRules.Default;
            var tomato = rules.Crop(3);
            var ripe = new Plot(true, false, 3, tomato.GrowDays, 0, 3);
            Assert.That(ripe.IsMature(rules), Is.True);
            Assert.That(Autopilot.WillMatureInTime(AtDay(rules, rules.Days), ripe), Is.False, "最後の日は収穫した後に実る夜がない");
            Assert.That(Autopilot.WillMatureInTime(AtDay(rules, rules.Days - tomato.RegrowDays), ripe), Is.True);
            Assert.That(Autopilot.WillMatureInTime(AtDay(rules, rules.Days - tomato.RegrowDays + 1), ripe), Is.False);
        }

        private static FarmState AtDay(FarmRules rules, int day)
        {
            var s = new FarmState(rules, 1);
            while (s.Day < day) { Assert.That(DayScheduler.EndDay(s, s.Day).Accepted, Is.True); }
            return s;
        }
    }

    /// <summary>製品の設定が遊べるか（<see cref="Playability"/>）。</summary>
    public sealed class PlayabilityTests
    {
        [Test]
        public void DefaultSettings_ArePlayable_AndThePilotReachesTheGoal()
        {
            Assert.That(Playability.Check(new FarmConfig()), Is.Empty);
            Assert.That(Playability.CheckByPilot(new FarmConfig()), Is.Empty);
        }

        [TestCase("StartMoney", 0, "買えない")]
        [TestCase("StartMoney", 9, "買えない")]
        [TestCase("MaxEnergy", 3, "体力")]
        [TestCase("Days", 1, "Days")]
        public void UnplayableCombinations_PassTheCoreCheck_ButAreRejected(string field, int value, string because)
        {
            var c = new FarmConfig();
            typeof(FarmConfig).GetField(field)!.SetValue(c, value);
            if (field == "Days") { foreach (var crop in c.Crops) { crop.GrowDays = 1; crop.RegrowDays = 0; } }
            Assert.That(c.Validate(), Is.Empty, "Core の検証は通る（状態遷移は安全）");
            var errors = Playability.Check(c);
            Assert.That(errors, Is.Not.Empty);
            Assert.That(errors.Any(e => e.Contains(because, StringComparison.Ordinal)), Is.True, string.Join(" / ", errors));
        }

        [Test]
        public void Play_CountsTheCropsLeftOnTheField()
        {
            // トマトは収穫しても畑に残る。結果の画面の集計を経てから結果を返す
            var r = Playability.Play(new FarmConfig(), 1, new Autopilot { FixedCrop = 3 });
            Assert.That(r.Finished, Is.True);
            Assert.That(r.Failures, Is.Empty);
            Assert.That(r.Wasted, Is.GreaterThan(0));

            var radish = Playability.Play(new FarmConfig(), 1, new Autopilot());
            Assert.That(radish.Wasted, Is.Zero, "ハツカダイコンは最後の日に全て収穫する");

            // 同じ操縦役で試合ごとに Flow を作って続けても、毎試合の結果を数える（通し番号はどの Flow も 1）
            var pilot = new Autopilot { FixedCrop = 3 };
            var first = Playability.Play(new FarmConfig(), 1, pilot).Wasted;
            var both = Playability.Play(new FarmConfig(), 1, pilot).Wasted;
            Assert.That(both, Is.EqualTo(first * 2));
        }

        [Test]
        public void GoalTheBestPilotCannotReach_IsRejected()
        {
            var c = new FarmConfig { GoalMoney = 5000 };
            Assert.That(Playability.Check(c), Is.Empty);
            var errors = Playability.CheckByPilot(c, seeds: 2);
            Assert.That(errors, Has.Count.EqualTo(2));
            Assert.That(errors[0], Does.Contain("届かない"));
        }
    }

    /// <summary>
    /// 作物の比較の実験（手で流す）。作物を 1 種に固定した操縦役と、日ごとに選ぶ既定の操縦役を、晴れだけ・雨 25 %・毎日雨で比べる。
    /// 結果は README の「作物の比較」に写す。
    /// </summary>
    public sealed class CropComparisonProbe
    {
        [Test]
        [Explicit("比較の実験。手で流して結果を README に写す")]
        public void CompareStrategies()
        {
            var rows = new List<string> { "戦略 | 雨 | 平均の所持金 | 最小 | 達成 | 収穫 | まいた | 使った体力 | 残した体力 | 歩いた Tick | 残った作物" };
            var names = new[] { "既定（BestCrop）", "ハツカダイコン", "カブ", "ジャガイモ", "トマト", "メロン" };
            foreach (var rain in new[] { 0, 25, 100 })
            {
                for (int k = 0; k < names.Length; k++)
                {
                    var config = new FarmConfig { RainPercent = rain };
                    var pilot = new Autopilot { FixedCrop = k - 1 };
                    const int seeds = 20;
                    long sum = 0, min = long.MaxValue;
                    int wins = 0;
                    var failures = 0;
                    for (int seed = 1; seed <= seeds; seed++)
                    {
                        var r = Playability.Play(config, seed, pilot);
                        sum += r.Money;
                        min = Math.Min(min, r.Money);
                        if (r.Succeeded) { wins++; }
                        failures = r.Failures.Count;
                    }

                    Assert.That(failures, Is.Zero, $"{names[k]} 雨 {rain}");
                    rows.Add($"{names[k]} | {rain} % | {sum / seeds} | {min} | {wins}/{seeds} | {pilot.Harvests / (double)seeds:0.0} | {pilot.Planted / (double)seeds:0.0} | {pilot.EnergyUsed / (double)seeds:0} | {pilot.EnergyLeft / (double)seeds:0} | {pilot.WalkTicks / seeds} | {pilot.Wasted / (double)seeds:0.0}");
                }
            }

            TestContext.WriteLine(string.Join("\n", rows));
        }
    }
}
