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
    /// 最初の進路と競合の場面は台本が信号の画面の点をクリックして作り（Shift の待ちも）、残りは操縦役（<see cref="Dispatcher"/>）が人と同じクリックの意図で設定する。
    /// 同じ運行のやり直しでは、D 駅の列車を発たせ忘れる操縦役と、C 駅の列車 3 を単線へうっかり送るクリックで立ち往生を作る（場面の探し方は <see cref="Showcase"/>、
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
            capture.Record("pilot", "最初の進路と競合・待ちは台本が信号をクリックし、残りは操縦役がクリックの意図で設定する。やり直しでは D 駅の列車を発たせ忘れ、C 駅の列車 3 を単線へ送る");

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

            // 人と同じ経路：信号の灯の画面の点をクリックする
            CommandRecord ClickSignal(int signal, bool shift = false)
            {
                var executed = flow.Executed;
                game.ClickAt(game.ScreenOfSignal(signal), double.NaN, shift);
                flow.Advance(double.NaN);
                if (flow.Executed != executed + 1) { throw new InvalidOperationException($"信号 {flow.Layout.SignalAt(signal).Name} のクリックが命令になりません"); }
                return flow.Find(flow.Executed)!.Value;
            }

            CommandRecord ClickRoute(int route, bool shift = false)
            {
                var r = flow.Layout.RouteAt(route);
                if (flow.SelectedSignal != r.From) { ClickSignal(r.From); }
                return ClickSignal(r.To, shift);
            }

            await Shoot("01_title", "タイトル");
            Key(InputKey.Confirm);
            if (flow.Screen != FlowScreen.HowTo) { throw new InvalidOperationException("遊び方が開きません"); }
            await Shoot("02_howto", "遊び方");
            Key(InputKey.Confirm);
            if (flow.Screen != FlowScreen.Running) { throw new InvalidOperationException("はじめられません"); }

            // 列車 1 が西の境界に向かってくるまで進め、最初の進路を人がクリックで開く
            var run = flow.Run!;
            while (run.SignalAhead(0) < 0 && run.Tick < MaxTicks) { flow.StepTick(); }
            await Shoot("03_start", "運行の始め（列車 1 が西から入ってくる）");
            var first = run.SignalAhead(0);
            ClickSignal(first);
            await Shoot("04_select", "始点の信号を選ぶと、行ける行き先の信号が水色の輪で出る");
            var set = ClickSignal(flow.Layout.RouteAt(flow.Layout.RoutesFrom(first)[0]).To);
            if (set.Answer.Result != RouteResult.Set) { throw new InvalidOperationException("最初の進路が開きません：" + set); }
            await Shoot("05_route_set", "進路を開通（予約したセクションが緑、信号が進行）");

            // 操縦役で進め、競合の場面で人が進路を押す（拒否）→ Shift で待ち → 解放で開く
            var pilot = new Dispatcher(flow);
            var queuedAt = -1;
            var opened = false;
            var crossed = false;
            while (flow.Screen == FlowScreen.Running && run.Tick < MaxTicks)
            {
                var sent = pilot.Sent;
                pilot.Step();
                flow.Advance(double.NaN);
                if (queuedAt < 0 && pilot.Sent == sent && pilot.Sent == pilot.Verified && run.Tick >= Showcase.ConflictFrom)
                {
                    var route = Showcase.BlockedRoute(run, Showcase.ConflictTrain);
                    if (route >= 0)
                    {
                        var refused = ClickRoute(route);
                        if (refused.Answer.Result is not (RouteResult.Occupied or RouteResult.Reserved or RouteResult.OpposingDirection)) { throw new InvalidOperationException("競合で拒否されません：" + refused); }
                        await Shoot("06_refused", "競合する進路は理由付きで拒否される（対向の列車が予約している単線）");
                        var queued = ClickRoute(route, shift: true);
                        if (queued.Answer.Result != RouteResult.Queued) { throw new InvalidOperationException("待ちに積めません：" + queued); }
                        queuedAt = flow.Layout.RouteAt(route).From;
                        await Shoot("07_queued", "Shift ＋ クリックで待ちに積む（橙）");
                    }
                }

                if (queuedAt >= 0 && !opened && run.RouteSetAt(queuedAt) >= 0)
                {
                    opened = true;
                    await Shoot("08_opened", "対向の列車が単線を抜けて閉塞が解放された Tick に、待ちの進路が開く");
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
            if (!opened || !crossed) { throw new InvalidOperationException("待ちの開通・行き違いの場面がありません"); }
            if (flow.Screen != FlowScreen.Result || run.Status != RunStatus.Won) { throw new InvalidOperationException("完走しません：" + run.Status); }
            await Shoot("10_result_won", "完走の結果（遅れの合計と星）");

            // 同じ運行をやり直し、D 駅の列車を発たせ忘れて、C 駅の列車 3 を単線へ送る
            Key(InputKey.Retry);
            if (flow.Screen != FlowScreen.Running || flow.Seed != RunSeed) { throw new InvalidOperationException("同じ運行でやり直せません"); }
            run = flow.Run!;
            var forgetful = new Dispatcher(flow, Showcase.Forget(Showcase.ForgetStation));
            var careless = false;
            while (flow.Screen == FlowScreen.Running && run.Tick < MaxTicks)
            {
                var sent = forgetful.Sent;
                forgetful.Step();
                flow.Advance(double.NaN);
                if (!careless && forgetful.Sent == sent && forgetful.Sent == forgetful.Verified)
                {
                    var route = Showcase.CarelessRoute(run);
                    if (route >= 0)
                    {
                        var r = ClickRoute(route);
                        if (r.Answer.Result != RouteResult.Set) { throw new InvalidOperationException("単線へ送れません：" + r); }
                        careless = true;
                        await Shoot("11_careless", "D 駅が 2 本で埋まったまま、C 駅の列車 3 を単線へ送る（連動は受け付ける）");
                    }
                }

                flow.StepTick();
            }

            forgetful.Finish();
            if (!forgetful.Clean) { throw new InvalidOperationException("操縦役の照合：" + string.Join(" / ", forgetful.Failures)); }
            if (flow.Screen != FlowScreen.Result || run.Status != RunStatus.Deadlock) { throw new InvalidOperationException("立ち往生になりません：" + run.Status); }
            await Shoot("12_result_deadlock", "立ち往生（デッドロック）の敗北。関わる列車と理由が出る");
        }

        /// <summary>同じ駅の 2 本の番線に列車が止まっている（行き違い）。</summary>
        private static bool Crossing(RailRun run)
        {
            for (var a = 0; a < run.TrainCount; a++)
            {
                var ha = run.TrainAt(a).HeadSection;
                if (ha < 0 || !run.TrainAt(a).AtStop || run.Layout.SectionAt(ha).Kind != SectionKind.Platform) { continue; }
                for (var b = a + 1; b < run.TrainCount; b++)
                {
                    var hb = run.TrainAt(b).HeadSection;
                    if (hb >= 0 && hb != ha && run.TrainAt(b).AtStop && run.Layout.SectionAt(hb).Kind == SectionKind.Platform && run.Layout.SectionAt(hb).Station == run.Layout.SectionAt(ha).Station) { return true; }
                }
            }

            return false;
        }
    }
}
