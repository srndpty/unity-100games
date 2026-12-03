#nullable enable
using System;
using Game.App;
using Game.Core;
using Game.Unity.Evidence;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// <c>dev capture 069</c> の撮影台本。試合は撮影のシードで作り、実時間では進めず Tick で進めるので、毎回同じ画像になる。
    /// メニューとレシピの札は画面の点のクリック（人と同じ経路）、試合の操作は操縦役（<see cref="Wayfarer"/>、人と同じ意図だけを送る）で行う。
    /// 1 試合目は素直な方針で 3 日を生き延び、2 試合目は焚火を作らない方針で闇に倒れる。
    /// </summary>
    public sealed class TomoshibiCaptureScenario : MonoBehaviour, ICaptureScenario
    {
        public async Awaitable RunAsync(CaptureContext capture)
        {
            if (capture == null) { throw new ArgumentNullException(nameof(capture)); }
            var game = FindAnyObjectByType<TomoshibiGame>();
            if (game == null) { throw new InvalidOperationException("TomoshibiGame がありません。"); }
            await capture.WaitUntilAsync(() => game.Hud != null, 10f);
            game.Reinitialize();
            var flow = game.Flow;
            capture.Record("pilot", "メニューと札は画面の点のクリック、試合の操作は操縦役 Wayfarer（人と同じ意図だけを送る）");

            async Awaitable Shoot(string name, string note)
            {
                game.Render();
                var r = flow.Run;
                var state = r == null || flow.Screen == FlowScreen.Title ? "" : $" (tick={r.Tick}, day={r.Day}, health={r.Health}, hunger={r.Hunger}, hash=0x{r.StateHash():X8})";
                await capture.ShootAsync(name, note + state);
            }

            void Key(InputButton b)
            {
                flow.Enqueue(Intent.Press(b));
                flow.Enqueue(Intent.Release(b));
                flow.FlushIntents();
            }

            // 表示を切り替えた直後は配置が済んでいないので、要素が並ぶまでフレームを待ってから押す
            async Awaitable Click(Func<UnityEngine.Rect> bounds, string what)
            {
                game.Render();
                await capture.WaitUntilAsync(() => bounds().width > 0f && !float.IsNaN(bounds().x), 5f);
                if (game.ScreenOfPanel(bounds().center) is not { } screen) { throw new InvalidOperationException($"{what}が見えません"); }
                game.PressAt(screen, false, double.NaN);
                flow.FlushIntents();
            }

            void Play(Wayfarer pilot, Func<bool> done, string what)
            {
                var limit = flow.Rules.TotalTicks + 10;
                for (var i = 0; i < limit; i++)
                {
                    if (done()) { return; }
                    pilot.Drive(flow);
                    flow.StepTicks(1);
                }

                throw new InvalidOperationException($"{what}の場面になりません（{flow.Screen}、Tick {flow.Run?.Tick}）");
            }

            await Shoot("01_title", "タイトル（試合の始めの地図）");
            Key(InputButton.Down);
            Key(InputButton.Confirm);
            if (flow.Screen != FlowScreen.HowTo) { throw new InvalidOperationException("遊び方が開きません"); }
            await Shoot("02_howto", "遊び方");
            Key(InputButton.Confirm);
            await Click(() => game.Hud!.MenuRowBounds(FlowScreen.Title, SurvivalFlow.TitleStart), "「はじめる」");
            if (flow.Screen != FlowScreen.Playing) { throw new InvalidOperationException("試合が始まりません"); }
            var run = flow.Run!;
            await Shoot("03_start", "はじめ（1 日目の朝。持ち物は空。右の札は材料の手持ち/必要数）");

            // 材料の足りない焚火の札をクリック：理由が出て、何も減らない
            var hash = run.StateHash();
            await Click(() => game.Hud!.CardBounds(4), "焚火の札");
            if (flow.LastRefusal != Reject.MissingInput || run.StateHash() != hash) { throw new InvalidOperationException($"焚火が材料不足で拒否されません（{flow.LastRefusal}）"); }
            await Shoot("04_refusal", "材料が足りない焚火の札をクリック（理由が出て、持ち物も地図も変わらない）");

            var pilot = new Wayfarer(WayfarerPolicy.Straight);
            Play(pilot, () => run.Tick >= 90 && run.GatherCell >= 0 && run.GatherProgress * 2 >= run.GatherTotal && run.NodeAt(run.GatherCell) != NodeKind.Tree, "採集");
            await Shoot("05_gather", "昼の採集（前の物に枠、頭の上に採集の進み）");

            Play(pilot, () => run.Inventory.Total(ItemKind.Axe) > 0 && run.GatherCell >= 0 && run.NodeAt(run.GatherCell) == NodeKind.Tree, "斧で木を切る");
            await Shoot("06_axe", "斧を作って木を切る（丸太は斧がないと採れない）");

            Play(pilot, () => run.Ledger.FiresPlaced > 0 && run.Phase == DayPhase.Dusk && run.Tick % flow.Rules.DayTicks >= flow.Rules.NightStart - 300, "夕の焚火");
            await Shoot("07_dusk", "夕方に焚火を置いた（夕は暗く描くが危険はない。明かりの中は暗くならない）");

            Play(pilot, () => run.Phase == DayPhase.Night && run.TimeOfDay >= flow.Rules.NightStart + 900 && run.Ledger.Feeds > 0, "最初の夜");
            await Shoot("08_night", "最初の夜（焚火の明かりの中でくべて、焼き実を作って食べる）");

            Key(InputButton.Cancel);
            if (flow.Screen != FlowScreen.Paused) { throw new InvalidOperationException("一時停止になりません"); }
            await Shoot("09_pause", "一時停止");
            Key(InputButton.Cancel);

            Play(pilot, () => flow.Screen == FlowScreen.Result, "結果");
            if (run.Result != RunResult.Won) { throw new InvalidOperationException($"素直な方針で勝てません（{run.Result}、{run.Cause}）"); }
            await Shoot("10_won", "3 日を生き延びた（星と記録）");

            // もう一度：焚火を作らない方針で闇に倒れる
            await Click(() => game.Hud!.MenuRowBounds(FlowScreen.Result, SurvivalFlow.ResultAgain), "「もう一度」");
            if (flow.Screen != FlowScreen.Playing || flow.Run == run) { throw new InvalidOperationException("新しい試合が始まりません"); }
            run = flow.Run!;
            var reckless = new Wayfarer(WayfarerPolicy.NoFire);
            Play(reckless, () => run.Phase == DayPhase.Night && run.DarkTicks > flow.Rules.DarkGrace + 45, "闇の被害");
            await Shoot("11_dark", "焚火を作らずに夜を迎えた（明かりの外に猶予より長くいると体力が減る）");

            Play(reckless, () => flow.Screen == FlowScreen.Result, "敗北");
            if (run.Result != RunResult.Lost || run.Cause != LossCause.Darkness) { throw new InvalidOperationException($"闇に倒れません（{run.Result}、{run.Cause}）"); }
            await Shoot("12_lost", "闇にのまれた（星 0）");
        }
    }
}
