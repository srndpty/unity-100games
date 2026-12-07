#nullable enable
using System;
using System.Globalization;
using Game.App;
using Game.Core;
using Game.Unity.Evidence;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// <c>dev capture 075</c> の撮影台本。運行のシードは <see cref="RunSeed"/> に固定し、実時間では進めず Tick で進めるので、毎回同じ画像になる。
    /// 最初の指示と予約の場面は台本が人と同じ画面の点（列車 → 行き先の◆）をクリックして作り、残りは操縦役（<see cref="Dispatcher"/>）が同じクリックの意図で指示する。
    /// 同じ運行のやり直しでは、D 駅の列車を発たせ忘れる操縦役と、C 駅の列車 3 を Shift の急ぎで単線へ送るクリックで立ち往生を作る（場面の探し方は <see cref="Showcase"/>、
    /// 製品の設定で作れることは App の <c>ShowcaseTests</c> で確かめている）。
    /// </summary>
    public sealed class TansenCaptureScenario : MonoBehaviour, ICaptureScenario
    {
        public const int RunSeed = 7501;
        public const int MaxTicks = 4000;

        public async Awaitable RunAsync(CaptureContext capture)
        {
            if (capture == null) { throw new ArgumentNullException(nameof(capture)); }
            var game = FindAnyObjectByType<TansenGame>();
            if (game == null) { throw new InvalidOperationException("TansenGame がありません。"); }
            await capture.WaitUntilAsync(() => game.Hud != null, 10f);
            game.Reinitialize(RunSeed);
            var flow = game.Flow;
            capture.Record("runSeed", RunSeed.ToString(CultureInfo.InvariantCulture));
            capture.Record("pilot", "最初の指示と予約は台本が列車と行き先の◆をクリックし、残りは操縦役がクリックの意図で指示する。やり直しでは D 駅の列車を発たせ忘れ、C 駅の列車 3 を急ぎで単線へ送る");

            async Awaitable Shoot(string name, string note)
            {
                game.Render();
                var run = flow.Run;
                var state = run == null ? "" : $" (seed={flow.Seed}, tick={run.Tick}, delay={Grade.Of(run).TotalDelay})";
                await capture.ShootAsync(name, note + state);
            }

            void Key(InputKey k)
            {
                flow.Enqueue(Intent.KeyPress(k));
                flow.Advance(double.NaN);
                game.Render();
            }

            // 人と同じ経路：列車の体の画面の点をクリックして選ぶ
            void ClickTrain(int train)
            {
                if (game.ScreenOfTrain(train) is not { } at) { throw new InvalidOperationException($"列車 {train} が線路の上にいません"); }
                game.ClickAt(at, double.NaN, false);
                flow.Advance(double.NaN);
                if (flow.SelectedTrain != train) { throw new InvalidOperationException($"列車 {train} のクリックで選べません"); }
                game.Render();
            }

            // 選んだ列車の行き先の◆をクリックする（Shift で急ぎ）
            CommandRecord ClickMarker(int itinerary, bool shift = false)
            {
                var executed = flow.Executed;
                game.ClickAt(game.ScreenOfMarker(itinerary), double.NaN, shift);
                flow.Advance(double.NaN);
                if (flow.Executed != executed + 1) { throw new InvalidOperationException($"行き先 {Texts.Destination(flow.Layout, itinerary)} のクリックが命令になりません"); }
                var record = flow.Find(flow.Executed)!.Value;
                if (record.Kind != CommandKind.Dispatch) { throw new InvalidOperationException("行き先の指示になりません：" + record); }
                return record;
            }

            await Shoot("01_title", "タイトル");
            Key(InputKey.Confirm);
            if (flow.Screen != FlowScreen.HowTo) { throw new InvalidOperationException("遊び方が開きません"); }
            await Shoot("02_howto", "遊び方（操作と、時刻表から読んだ行き違いの予定）");
            Key(InputKey.Confirm);
            if (flow.Screen != FlowScreen.Running) { throw new InvalidOperationException("はじめられません"); }

            // 列車 1 が西の入口で指示待ちになるまで進め、最初の指示を人がクリックで出す
            var run = flow.Run!;
            while (!Orders.NeedsOrder(run, 0) && run.Tick < MaxTicks) { flow.StepTick(); }
            await Shoot("03_start", "運行の始め（列車 1 が西から入って「指示待ち」）");
            ClickTrain(0);
            await Shoot("04_select", "列車を選ぶと光り、行き先の番線に◆が出る（緑は今すぐ開通、橙は予約）");
            var destinations = Orders.Destinations(run, 0);
            if (destinations.Count == 0) { throw new InvalidOperationException("最初の行き先がありません"); }
            var set = ClickMarker(destinations[0]);
            if (set.Answer.Result != RouteResult.Set) { throw new InvalidOperationException("最初の行程が開きません：" + set); }
            await Shoot("05_route_set", "行き先までの進路を一度に開通（予約した線路が緑、信号の矢印が進行）");

            // 操縦役で進め、予約の場面で人が開けない行き先を押す（予約）→ 空いた Tick に一度に開通
            var pilot = new Dispatcher(flow);
            var booked = -1;
            var opened = false;
            var crossed = false;
            while (flow.Screen == FlowScreen.Running && run.Tick < MaxTicks)
            {
                var sent = pilot.Sent;
                pilot.Step();
                flow.Advance(double.NaN);
                if (booked < 0 && pilot.Sent == sent && pilot.Sent == pilot.Verified && run.Tick >= Showcase.ConflictFrom)
                {
                    var itinerary = Showcase.BlockedItinerary(run, Showcase.ConflictTrain);
                    if (itinerary >= 0)
                    {
                        ClickTrain(Showcase.ConflictTrain);
                        await Shoot("06_choose", "対向の列車が使う番線は橙の◆（押すと予約になる）");
                        var record = ClickMarker(itinerary);
                        if (record.Answer.Result != RouteResult.Booked) { throw new InvalidOperationException("予約になりません：" + record); }
                        booked = itinerary;
                        await Shoot("07_booked", "予約（橙）。列車は駅で待ち、理由が知らせに出る");
                    }
                }

                if (booked >= 0 && !opened && run.BookingOf(Showcase.ConflictTrain) < 0)
                {
                    opened = true;
                    await Shoot("08_opened", "対向の列車が単線を抜けて線路が空いた Tick に、予約が一度に開通する");
                }

                if (opened && !crossed && Crossing(run))
                {
                    crossed = true;
                    await Shoot("09_crossing", "行き違い（同じ駅の 2 本の番線に列車が並ぶ）");
                }

                flow.StepTick();
            }

            pilot.Finish();
            if (!pilot.Clean) { throw new InvalidOperationException("操縦役の照合：" + string.Join(" / ", pilot.Failures)); }
            if (!opened || !crossed) { throw new InvalidOperationException($"予約の開通・行き違いの場面がありません（予約 {booked}、開通 {opened}、行き違い {crossed}）"); }
            if (flow.Screen != FlowScreen.Result || run.Status != RunStatus.Won) { throw new InvalidOperationException("完走しません：" + run.Status); }
            await Shoot("10_result_won", "完走の結果（遅れの合計と星）");

            // 同じ運行をやり直し、D 駅の列車を発たせ忘れて、C 駅の列車 3 を急ぎで単線へ送る
            Key(InputKey.Retry);
            if (flow.Screen != FlowScreen.Running || flow.Seed != RunSeed) { throw new InvalidOperationException("同じ運行でやり直せません"); }
            run = flow.Run!;
            var forgetful = new Dispatcher(flow, Showcase.Forget(Showcase.ForgetStation));
            var rushed = false;
            while (flow.Screen == FlowScreen.Running && run.Tick < MaxTicks)
            {
                var sent = forgetful.Sent;
                forgetful.Step();
                flow.Advance(double.NaN);
                if (!rushed && forgetful.Sent == sent && forgetful.Sent == forgetful.Verified)
                {
                    var itinerary = Showcase.CarelessItinerary(run);
                    if (itinerary >= 0)
                    {
                        ClickTrain(Showcase.CarelessTrain);
                        var record = ClickMarker(itinerary, shift: true);
                        if (record.Answer.Result != RouteResult.Advanced) { throw new InvalidOperationException("急ぎで単線へ送れません：" + record); }
                        rushed = true;
                        await Shoot("11_rush", "D 駅が 2 本で埋まったまま、Shift の急ぎで列車 3 を単線の途中まで進める");
                    }
                }

                flow.StepTick();
            }

            forgetful.Finish();
            if (!forgetful.Clean) { throw new InvalidOperationException("操縦役の照合：" + string.Join(" / ", forgetful.Failures)); }
            if (flow.Screen != FlowScreen.Result || run.Status != RunStatus.Deadlock) { throw new InvalidOperationException("立ち往生になりません：" + run.Status); }
            await Shoot("12_result_deadlock", "立ち往生（デッドロック）の敗北。関わる列車と理由が出る");
        }

        /// <summary>同じ駅の 2 本の番線に、向きの違う 2 本の列車が並んでいる（行き違い。体のどこかが番線にあればよい）。</summary>
        private static bool Crossing(RailRun run)
        {
            for (var a = 0; a < run.TrainCount; a++)
            {
                for (var b = a + 1; b < run.TrainCount; b++)
                {
                    if (run.TrainAt(a).Heading == run.TrainAt(b).Heading) { continue; }
                    foreach (var pa in run.TrainAt(a).Body)
                    {
                        var sa = run.Layout.SectionAt(pa.Section);
                        if (sa.Kind != SectionKind.Platform) { continue; }
                        foreach (var pb in run.TrainAt(b).Body)
                        {
                            var sb = run.Layout.SectionAt(pb.Section);
                            if (sb.Kind == SectionKind.Platform && pb.Section != pa.Section && sb.Station == sa.Station) { return true; }
                        }
                    }
                }
            }

            return false;
        }
    }
}
