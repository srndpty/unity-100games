#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Game.App;
using Game.Core;
using Game.Unity.Evidence;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// <c>dev capture 067</c> の撮影台本。乱数を使わず、実時間では進めず Tick で進めるので、毎回同じ画像になる。
    /// 建物は全て台本が人と同じ入力（道具のキー・R・マスの画面の点を押して、動かして、離す）で置く。まず組立機 1 台の配置（<see cref="Blueprints.Plan.OneAssembler"/>）を
    /// 組んで動かし、ボトルネック（組立）と滞留の重ね表示を撮る。次に 2 台目の組立機を足して比を合わせた配置にし、勝つまで進める。
    /// </summary>
    public sealed class KuroganeCaptureScenario : MonoBehaviour, ICaptureScenario
    {
        public const int MaxTicks = 20_000;

        public async Awaitable RunAsync(CaptureContext capture)
        {
            if (capture == null) { throw new ArgumentNullException(nameof(capture)); }
            var game = FindAnyObjectByType<KuroganeGame>();
            if (game == null) { throw new InvalidOperationException("KuroganeGame がありません。"); }
            await capture.WaitUntilAsync(() => game.Hud != null, 10f);
            game.Reinitialize();
            var flow = game.Flow;
            var map = flow.Rules.Map;
            var first = Blueprints.Commands(map, Blueprints.Plan.OneAssembler);
            var rest = Blueprints.Commands(map, Blueprints.Plan.Balanced).Where(c => !first.Contains(c)).ToList();
            capture.Record("pilot", "建物は全て台本が人と同じキーとドラッグで置く（組立機 1 台の配置で動かしてから、2 台目を足して比を合わせる）");

            async Awaitable Shoot(string name, string note)
            {
                game.Render();
                var r = flow.Run;
                var state = r == null ? "" : $" (ticks={r.Ticks}, delivered={r.Delivered}, hash=0x{r.StateHash():X8})";
                await capture.ShootAsync(name, note + state);
            }

            void Key(InputKey k)
            {
                flow.Enqueue(Intent.Press(k));
                flow.FlushIntents();
            }

            // 人と同じ経路：道具と向きをキーで合わせ、始めのマスの画面の点を押して、終わりのマスへ動かす（離すのは呼ぶ側）
            void Press(FactoryCommand c)
            {
                if (c.Kind == CommandKind.Remove) { throw new InvalidOperationException("撤去は撮らない"); }
                if (flow.Tool != c.Building) { Key(Foreman.ToolKey(c.Building)); }
                while (flow.PlaceDir != c.Dir) { Key(InputKey.Rotate); }
                game.PressAt(game.ScreenOfCell(c.A), PointerButton.Left, double.NaN);
                flow.FlushIntents();
                game.MoveTo(game.ScreenOfCell(End(c)));
            }

            void Release(FactoryCommand c)
            {
                var executed = flow.Executed;
                game.ReleaseAt(game.ScreenOfCell(End(c)), PointerButton.Left, double.NaN);
                flow.FlushIntents();
                if (flow.Executed != executed + 1 || !flow.LastOutcome.Accepted || flow.Log[flow.Log.Count - 1].Command != c)
                {
                    throw new InvalidOperationException($"{c} が建設になりません（{flow.LastOutcome}）");
                }
            }

            void Build(IEnumerable<FactoryCommand> commands)
            {
                foreach (var c in commands)
                {
                    Press(c);
                    Release(c);
                }
            }

            void Run(Func<bool> done, string what)
            {
                for (var i = 0; i < MaxTicks; i++)
                {
                    if (done()) { return; }
                    flow.StepTicks(1);
                }

                throw new InvalidOperationException($"{what}の場面になりません（{flow.Screen}、Tick {flow.Run?.Ticks}）");
            }

            await Shoot("01_title", "タイトル");
            Key(InputKey.Down);
            Key(InputKey.Confirm);
            if (flow.Screen != FlowScreen.HowTo) { throw new InvalidOperationException("遊び方が開きません"); }
            await Shoot("02_howto", "遊び方");
            Key(InputKey.Confirm);

            // タイトルへ戻ると選択は「はじめる」。試合は止まった状態で始まる
            Key(InputKey.Confirm);
            if (flow.Screen != FlowScreen.Playing || flow.Speed != GameSpeed.Stopped) { throw new InvalidOperationException("止まった状態ではじまりません"); }
            var run = flow.Run!;
            game.MoveTo(game.ScreenOfCell(map.CellOf(2, 12)));
            await Shoot("03_start", "はじめ（止まった状態。鉄鉱石の鉱床・銅鉱石の鉱床・中央の納品口。右の表は機械のない工程をボトルネックとして示す）");

            // 鉄の採掘機を 3 台置いてから、その下にコンベヤを引く途中（プレビュー）
            var line = first.First(c => c.Kind == CommandKind.PlaceBelts && c.A != c.B);
            var before = first.TakeWhile(c => c != line).ToList();
            Build(before);
            Press(line);
            await Shoot("04_drag_preview", "コンベヤを L 字に引く途中（離すと緑のマスに並ぶ）");
            Release(line);
            Build(first.Skip(before.Count + 1));

            // 動かして、組立機 1 台で詰まる様子と重ね表示
            Key(InputKey.Stop);
            // 2 台目のない側（分岐の右）のコンベヤが満ちて詰まりが上流へ伝わると、組立がボトルネックになる
            Run(() => run.Ticks >= 720 && run.Report() is { Reason: BottleneckReason.Busiest, Bottleneck: Stage.Assemble }, "組立がボトルネック");
            Key(InputKey.Overlay);
            var assembler = first.First(c => c.Building == BuildingKind.Assembler).A;
            game.MoveTo(game.ScreenOfCell(assembler));
            await Shoot("05_bottleneck", "組立機 1 台：組立がボトルネック（橙の枠と ◀）。Tab の重ね表示で、上流のコンベヤの滞留が赤く出る。右下はマウスの下の組立機の中身");

            // 止めて 2 台目の組立機を足し、比を合わせる
            Key(InputKey.Stop);
            Build(rest);
            Key(InputKey.Stop);
            var added = run.Ticks;
            Run(() => run.Ticks >= added + 330, "2 台目を足して 11 秒");
            game.MoveTo(Vector2.one);
            await Shoot("06_balanced", "2 台目の組立機を足した後（組立の能力が 2 倍になり、工程の能力がそろう）");

            Key(InputKey.Cancel);
            if (flow.Screen != FlowScreen.Paused) { throw new InvalidOperationException("一時停止になりません"); }
            await Shoot("07_pause", "一時停止");
            Key(InputKey.Cancel);

            Run(() => flow.Screen == FlowScreen.Result, "結果");
            if (run.Result != FactoryOutcome.Won) { throw new InvalidOperationException($"勝てません（{run.Result}）"); }
            await Shoot("08_result", "結果（納品までの時間と星）");
        }

        private static int End(FactoryCommand c) => c.Kind == CommandKind.Place ? c.A : c.B;
    }
}
