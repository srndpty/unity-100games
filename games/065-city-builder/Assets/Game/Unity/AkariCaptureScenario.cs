#nullable enable
using System;
using Game.App;
using Game.Core;
using Game.Unity.Evidence;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// <c>dev capture 065</c> の撮影台本。シードは <see cref="EvidenceCapture.Seed"/> に固定し、実時間では進めず Tick で進めるので、毎回同じ画像になる。
    /// 最初の道路と区画は台本が人と同じドラッグ（マスの画面の点を押して離す）で置き、発電所の前に停電の印、置くときのプレビュー、
    /// 電力の重ね表示を撮る。その後は操縦役（<see cref="Mayor"/>）が人と同じドラッグの意図で町を広げ、育った町・一時停止・結果を撮る。
    /// </summary>
    public sealed class AkariCaptureScenario : MonoBehaviour, ICaptureScenario
    {
        public const int MaxTicks = 20_000;

        public async Awaitable RunAsync(CaptureContext capture)
        {
            if (capture == null) { throw new ArgumentNullException(nameof(capture)); }
            var game = FindAnyObjectByType<AkariGame>();
            if (game == null) { throw new InvalidOperationException("AkariGame がありません。"); }
            await capture.WaitUntilAsync(() => game.Hud != null, 10f);
            game.Reinitialize(EvidenceCapture.Seed);
            var flow = game.Flow;
            var mayor = new Mayor();
            capture.Record("pilot", "最初の道路・区画・発電所は台本がドラッグで置き、その後は操縦役（素直な方針）が人と同じドラッグの意図で町を広げる");

            async Awaitable Shoot(string name, string note)
            {
                game.Render();
                var r = flow.Run;
                var state = r == null ? "" : $" (month={r.Month}, population={r.Population}, funds={r.Funds}, hash=0x{r.StateHash():X8})";
                await capture.ShootAsync(name, note + state);
            }

            void Key(InputKey k)
            {
                flow.Enqueue(Intent.Press(k));
                flow.FlushIntents();
            }

            // 人と同じ経路のドラッグ：マスの画面の点を押して、動かして、離す
            void DragCells(int x0, int y0, int x1, int y1, bool release = true)
            {
                game.PressAt(game.ScreenOfCell(x0, y0), double.NaN);
                game.MoveTo(game.ScreenOfCell(x1, y1));
                if (!release) { return; }
                var executed = flow.Executed;
                game.ReleaseAt(game.ScreenOfCell(x1, y1), double.NaN);
                flow.FlushIntents();
                if (flow.Executed != executed + 1 || !flow.LastOutcome.Accepted)
                {
                    throw new InvalidOperationException($"ドラッグ ({x0}, {y0}) → ({x1}, {y1}) が建設になりません（{flow.LastOutcome}）");
                }
            }

            void Run(Func<bool> done, string what)
            {
                for (var i = 0; i < MaxTicks; i++)
                {
                    if (done()) { return; }
                    foreach (var it in mayor.Next(flow)) { flow.Enqueue(it); }
                    flow.StepTicks(1);
                }

                throw new InvalidOperationException($"{what}の場面になりません（{flow.Screen}、{flow.Run?.Month} か月）");
            }

            await Shoot("01_title", "タイトル");
            Key(InputKey.Down);
            Key(InputKey.Confirm);
            if (flow.Screen != FlowScreen.HowTo) { throw new InvalidOperationException("遊び方が開きません"); }
            await Shoot("02_howto", "遊び方");
            Key(InputKey.Confirm);

            // タイトルへ戻ると選択は「はじめる」
            Key(InputKey.Confirm);
            if (flow.Screen != FlowScreen.Playing) { throw new InvalidOperationException("はじめられません"); }
            var run = flow.Run!;
            var y = run.Rules.Entrance / CityConfig.Width;

            // 入口から道路、その上に住宅・商業・工業の区画（まだ発電所がないので停電の印）
            Key(InputKey.ToolRoad);
            DragCells(1, y, Mayor.MaxX, y);
            Key(InputKey.ToolLine);
            DragCells(1, y, Mayor.MaxX, y);
            Key(InputKey.ToolResidential);
            DragCells(2, y + 1, 6, y + 1);
            Key(InputKey.ToolCommercial);
            DragCells(7, y + 1, 8, y + 1);
            Key(InputKey.ToolIndustrial);
            DragCells(9, y + 1, 12, y + 1);
            flow.StepTicks(run.Rules.TicksPerMonth);
            game.MoveTo(game.ScreenOfCell(3, y + 1));
            await Shoot("03_no_power", "道路と区画を置いた（発電所がなく、区画に停電の印。マスの情報に育たない理由）");

            // 発電所を置くドラッグの途中（プレビュー）。工業の隣に置き、区画どうしの隣接で電気が伝わる（操縦役の道路の行とは重ならない）
            Key(InputKey.ToolPlant);
            DragCells(13, y + 1, 13, y + 1, release: false);
            await Shoot("04_plant_preview", "発電所を置く前のプレビュー（置けるマスと費用）");
            game.ReleaseAt(game.ScreenOfCell(13, y + 1), double.NaN);
            flow.FlushIntents();
            if (!flow.LastOutcome.Accepted) { throw new InvalidOperationException($"発電所を置けません（{flow.LastOutcome}）"); }

            // 数か月で窓が灯り、育ち始める。電力の重ね表示
            Run(() => run.Month >= 4, "4 か月");
            Key(InputKey.Overlay);
            await Shoot("05_power_overlay", "電力の重ね表示（黄：通電、灰：届かない、電線と発電所）");
            Key(InputKey.Overlay);

            // 操縦役が町を広げる
            Run(() => run.Month >= 30, "30 か月");
            game.MoveTo(game.ScreenOfCell(4, y + 1));
            await Shoot("06_town", "30 か月目の町（灯った窓・需要の棒・人口と税収と需要の推移）");
            Key(InputKey.Cancel);
            if (flow.Screen != FlowScreen.Paused) { throw new InvalidOperationException("一時停止になりません"); }
            await Shoot("07_pause", "一時停止");
            Key(InputKey.Cancel);

            Run(() => flow.Screen == FlowScreen.Result, "結果");
            await Shoot("08_result", "結果（達成した月・星・人口の推移）");
            mayor.Verify(flow);
            if (mayor.Failures.Count > 0) { throw new InvalidOperationException("操縦役の建設が期待どおりになりません：" + mayor.Failures[0]); }
        }
    }
}
