#nullable enable
using System;
using Game.App;
using Game.Core;
using Game.Unity.Evidence;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// <c>dev capture 072</c> の撮影台本。1 日は撮影のシードで作り、実時間では進めず刻みで進めるので、毎回同じ画像になる。
    /// 最初の指示と住人・札の選択・一時停止・メニューは台本が人と同じ入力（キー・マスや HUD の画面の点のクリック）で出す。
    /// 1 日目は操縦役（<see cref="Caretaker"/>）が残りの指示を出して勝つまで、2 日目はユウに本を読ませ続けて飢えの割り込みを起こし、目標が残る結果まで撮る。
    /// </summary>
    public sealed class HinataCaptureScenario : MonoBehaviour, ICaptureScenario
    {
        public async Awaitable RunAsync(CaptureContext capture)
        {
            if (capture == null) { throw new ArgumentNullException(nameof(capture)); }
            var game = FindAnyObjectByType<HinataGame>();
            if (game == null) { throw new InvalidOperationException("HinataGame がありません。"); }
            await capture.WaitUntilAsync(() => game.Hud != null, 10f);
            game.Reinitialize();
            var flow = game.Flow;
            var map = flow.Rules.Map;
            var bookshelf = CarePlan.First(flow.Run ?? new LifeRun(flow.Rules, 0), FurnitureKind.Bookshelf);
            capture.Record("pilot", "最初の指示・選択・メニューは人と同じクリックとキー。1 日目の残りは操縦役（Caretaker）が同じ意図で指示する");

            async Awaitable Shoot(string name, string note)
            {
                game.Render();
                var r = flow.Run;
                var state = r == null ? "" : $" (tick={r.Tick}, {Texts.Clock(r.Minute)}, hash=0x{r.StateHash():X8})";
                await capture.ShootAsync(name, note + state);
            }

            void Key(InputKey k)
            {
                flow.Enqueue(Intent.Press(k));
                flow.FlushIntents();
            }

            void ClickScreen(Vector2 screen)
            {
                game.MoveTo(screen);
                game.PressAt(screen, double.NaN);
                flow.FlushIntents();
            }

            void ClickButton(PickTarget target, int value)
            {
                var bounds = game.Hud!.ButtonBounds(target, value);
                if (bounds.width <= 0f || game.ScreenOfPanel(bounds.center) is not { } screen) { throw new InvalidOperationException($"{target} {value} のボタンが見えません"); }
                ClickScreen(screen);
            }

            void ClickResident(int id)
            {
                var r = flow.Run!.ResidentAt(id);
                ClickScreen(game.ScreenOfCell(r.Cell));
                if (flow.Selected != id) { throw new InvalidOperationException($"{r.Name}を選べません"); }
            }

            void ClickFurniture(int furniture)
            {
                var executed = flow.Executed;
                ClickScreen(game.ScreenOfFurniture(furniture));
                if (flow.Executed != executed + 1 || !flow.Log[flow.Log.Count - 1].Accepted)
                {
                    throw new InvalidOperationException($"家具 {furniture} の指示が受理されません（{flow.Notice}）");
                }
            }

            // 時計の刻みで進める（案内が消えるのも遊ぶときと同じ）。pilot があれば毎刻み指示を出させる
            void Run(Func<bool> done, string what, Caretaker? pilot = null)
            {
                var limit = ((flow.Rules.DayTicks + 10) * FlowSettings.StepsPerTick) + 10;
                for (var i = 0; i < limit; i++)
                {
                    if (done()) { return; }
                    pilot?.Act(flow);
                    flow.Step(1);
                }

                throw new InvalidOperationException($"{what}の場面になりません（{flow.Screen}、{(flow.Run == null ? "" : Texts.Clock(flow.Run.Minute))}）");
            }

            bool AnyEnded(ReasonKind reason, out int resident)
            {
                resident = -1;
                foreach (var e in flow.Run!.Events)
                {
                    if (e.Kind == LifeEventKind.Ended && e.Reason == reason) { resident = e.Resident; }
                }

                return resident >= 0;
            }

            await Shoot("01_title", "タイトル");
            Key(InputKey.Down);
            Key(InputKey.Confirm);
            if (flow.Screen != FlowScreen.HowTo) { throw new InvalidOperationException("遊び方が開きません"); }
            await Shoot("02_howto", "遊び方");
            Key(InputKey.Confirm);

            // ---- 1 日目：操縦役と一緒に勝つ ----
            Key(InputKey.Confirm);
            if (flow.Screen != FlowScreen.Playing || flow.Speed != GameSpeed.Stopped) { throw new InvalidOperationException("止まった状態ではじまりません"); }
            var run = flow.Run!;
            const int yu = 1;
            ClickResident(yu);
            game.MoveTo(game.ScreenOfFurniture(bookshelf));
            await Shoot("03_start", "1 日の始め（止まっている）。ユウを選び、本棚にマウスを重ねた（クリックで何が起きるかを下の帯に出す）");

            ClickFurniture(bookshelf);
            game.MoveTo(Vector2.one);
            await Shoot("04_queued", "ユウに「本を読む」を指示した（札の指示の欄と、本棚の上のユウの色の点）");

            var pilot = new Caretaker();
            Key(InputKey.Stop);
            Run(() => run.Minute >= (7 * 60) + 20, "7:20", pilot);
            await Shoot("05_morning", "動かした朝（住人は欲求から行動を選ぶ。右の札に今の行動・根拠・候補の効用の内訳・行動根拠ログ）");

            // 席の取り合い：朝の 1 枚より後に、誰かの候補に「予約済み」が出た所
            var contested = -1;
            var morning = run.Tick;
            Run(
                () =>
                {
                    if (run.Tick == morning) { return false; }
                    for (var i = 0; i < run.ResidentCount; i++)
                    {
                        foreach (var c in run.ResidentAt(i).LastCandidates)
                        {
                            if (c.Status == CandidateStatus.ReservedByOther) { contested = i; }
                        }
                    }

                    return contested >= 0;
                },
                "席の取り合い",
                pilot);
            if (flow.Selected != contested) { ClickButton(PickTarget.Resident, contested); }
            await Shoot("06_reserved", $"{run.ResidentAt(contested).Name}の候補に「予約済み」（相手が席を予約している家具は選べない。席の輪が予約した住人の色）");

            Run(() => run.ResidentAt(0).Away, "出勤", pilot);
            ClickButton(PickTarget.Resident, 0);
            await Shoot("07_work", "アオイが出勤した（家の外にいる間は描かない。札は出勤中）");

            Run(() => run.Minute >= (20 * 60) + 30, "20:30", pilot);
            await Shoot("08_evening", "夜（夕暮れの影。眠る前に料理・読書の目標を片付ける）");

            Key(InputKey.Cancel);
            Key(InputKey.Cancel);
            if (flow.Screen != FlowScreen.Paused) { throw new InvalidOperationException("一時停止になりません"); }
            await Shoot("09_pause", "一時停止（Esc で選択を外し、もう一度 Esc）");
            Key(InputKey.Cancel);

            Run(() => flow.Screen == FlowScreen.Result, "1 日目の結果", pilot);
            pilot.Finish(flow);
            if (run.Outcome != DayOutcome.Won || !pilot.Clean) { throw new InvalidOperationException($"1 日目に勝てません（{run.Outcome}、{string.Join(" / ", pilot.Failures)}）"); }
            await Shoot("10_result_won", "1 日目の結果（全ての目標を達成し、欲求 0 の時間が上限以内。右の札でログを読める）");

            // ---- 2 日目：ユウに本を読ませ続けて飢えの割り込みを起こす ----
            var again = game.Hud!.MenuRowBounds(FlowScreen.Result, LifeFlow.ResultAgain);
            ClickScreen(game.ScreenOfPanel(again.center) ?? throw new InvalidOperationException("もう一度の行が見えません"));
            if (flow.Screen != FlowScreen.Playing || flow.Serial != 2) { throw new InvalidOperationException("2 日目がはじまりません"); }
            run = flow.Run!;
            ClickResident(yu);
            Key(InputKey.Faster);
            var starving = -1;
            Run(
                () =>
                {
                    if (AnyEnded(ReasonKind.StarvingInterrupt, out var who) && who == yu)
                    {
                        starving = who;
                        return true;
                    }

                    // 指示が減ったら、ユウの指示を本棚で埋め直す（人と同じクリック）
                    if (run.ResidentAt(yu).Queue.Count < run.Rules.QueueCapacity && !run.ResidentAt(yu).Away) { ClickFurniture(bookshelf); }
                    return false;
                },
                "飢えの割り込み");
            Run(() => run.ResidentAt(starving).Action == ActionKind.Cook, "料理しに行く");
            await Shoot("11_starving", "2 日目：本を読ませ続けたユウが飢えて読書を中断し、料理しに行く（ログに中断の理由。指示は残る）");

            Run(() => flow.Screen == FlowScreen.Result, "2 日目の結果");
            Key(InputKey.LogOlder);
            await Shoot("12_result", $"2 日目の結果（{Texts.OutcomeText(run)}。PageUp でログを古い方へ送った）");
        }
    }
}
