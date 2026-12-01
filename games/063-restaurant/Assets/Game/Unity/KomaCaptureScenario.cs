#nullable enable
using System;
using Game.App;
using Game.Core;
using Game.Unity.Evidence;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// <c>dev capture 063</c> の撮影台本。シードは <see cref="EvidenceCapture.Seed"/> に固定し、実時間では進めず Tick で進めるので、毎回同じ画像になる。
    /// 開店直後は誰も案内せずに行列を伸ばし（混雑でサービス待ち）、最初の組が怒って帰るのを撮ってから、
    /// 操縦役（<see cref="Hostess"/>）が人と同じクリックで予約して店を回す。
    /// タイトル・遊び方・開店・行列と組の選択・怒って帰る・予約の列と番号札・料理を運ぶ・一時停止・営業終了・結果を撮る。
    /// </summary>
    public sealed class KomaCaptureScenario : MonoBehaviour, ICaptureScenario
    {
        public const int MaxTicks = 40_000;

        public async Awaitable RunAsync(CaptureContext capture)
        {
            if (capture == null) { throw new ArgumentNullException(nameof(capture)); }
            var game = FindAnyObjectByType<KomaGame>();
            if (game == null) { throw new InvalidOperationException("KomaGame がありません。"); }
            await capture.WaitUntilAsync(() => game.Hud != null, 10f);
            game.Reinitialize(EvidenceCapture.Seed);
            var flow = game.Flow;
            var hostess = new Hostess { Lookahead = 4 };
            capture.Record("pilot", "開店から最初の組が怒って帰るまでは何もしない。その後は操縦役が人と同じクリックで予約する（列は 4 件まで）");

            async Awaitable Shoot(string name, string note)
            {
                game.Render();
                var d = flow.Day;
                var state = d == null ? "" : $" (tick={d.Tick}, sales={d.Sales}, hash=0x{d.StateHash():X8})";
                await capture.ShootAsync(name, note + state);
            }

            void Key(InputKey k)
            {
                flow.Enqueue(Intent.Press(k));
                flow.StepTicks(1);
            }

            void Run(Func<bool> done, bool drive, string what)
            {
                for (var i = 0; i < MaxTicks; i++)
                {
                    if (done()) { return; }
                    if (drive && flow.Screen == FlowScreen.Service)
                    {
                        foreach (var it in hostess.Next(flow)) { flow.Enqueue(it); }
                    }

                    flow.StepTicks(1);
                }

                throw new InvalidOperationException($"{what}の場面になりません（{flow.Screen}、Tick {flow.Day?.Tick}）");
            }

            await Shoot("01_title", "タイトル");
            Key(InputKey.Down);
            Key(InputKey.Confirm);
            if (flow.Screen != FlowScreen.HowTo) { throw new InvalidOperationException("遊び方が開きません"); }
            await Shoot("02_howto", "遊び方");
            Key(InputKey.Confirm);
            Key(InputKey.Confirm);
            if (flow.Screen != FlowScreen.Service) { throw new InvalidOperationException("開店しません"); }
            var day = flow.Day!;
            var layout = day.Layout;
            flow.StepTicks(3 * FlowSettings.TickRate);
            await Shoot("03_open", "開店直後（行列の最初のお客さま）");

            // 誰も案内せずに行列を伸ばし、先頭の組を選んで席を指す
            Run(() => day.Queue.Count >= 3 && day.GraceLeft(day.Queue[0]) == 0, false, "行列");
            var head = layout.QueueSlots[0];
            flow.Enqueue(Intent.Select(head.X, head.Y));
            flow.FlushIntents();
            if (flow.SelectedParty != day.Queue[0]) { throw new InvalidOperationException("組を選べません"); }
            game.HoverOverride = new ClickTarget(ClickTargetKind.Table, 0);
            await Shoot("04_queue", "混雑で行列ができ、待ちすぎた組の満足度が下がる（枠が赤）。先頭の組を選んで席を指す");
            game.HoverOverride = null;
            flow.Enqueue(Intent.Back());
            flow.FlushIntents();

            var angry = -1;
            Run(() =>
            {
                foreach (var e in day.Events)
                {
                    if (e.Kind == DayEventKind.LeftAngry) { angry = e.Party; }
                }

                return angry >= 0;
            }, false, "怒って帰る");
            await Shoot("05_angry", $"満足度が 0 になった組（{KomaHud.KindName(day.Parties[angry].Kind)}）が払わずに帰る");

            Run(() => day.Tasks.Count >= 3, true, "予約の列");
            await Shoot("06_reserved", "予約の列（上の札と店の中の番号札）");

            Run(() => day.Hand == HandKind.Dish && day.Tasks.Count >= 2, true, "配膳");
            await Shoot("07_serving", "料理口の料理を席へ運ぶ");

            Run(() => day.Tick >= day.OpenTicks / 2 && day.Cooking >= 0, true, "昼の山");
            await Shoot("08_rush", "昼の山（料理人が作り、お客さまが食べる）");

            Key(InputKey.Cancel);
            if (flow.Screen != FlowScreen.Paused) { throw new InvalidOperationException("一時停止になりません"); }
            await Shoot("09_pause", "一時停止");
            Key(InputKey.Cancel);
            if (flow.Screen != FlowScreen.Service) { throw new InvalidOperationException("再開しません"); }

            Run(() => flow.Screen == FlowScreen.Closing, true, "営業終了");
            await Shoot("10_closing", "本日の営業終了（売上の確定）");

            Run(() => flow.Screen == FlowScreen.Result, false, "結果");
            await Shoot("11_result", "結果（売上・星・内訳）");
            hostess.Verify(flow);
            if (hostess.Pending) { throw new InvalidOperationException("操縦役の最後の予約の結果が確かめられません"); }
            if (hostess.Failures.Count > 0) { throw new InvalidOperationException("操縦役の予約が期待どおりになりません：" + hostess.Failures[0]); }
        }
    }
}
