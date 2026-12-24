#nullable enable
using System;
using Game.App;
using Game.Core;
using Game.Unity.Evidence;
using SaveText;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// <c>dev capture 064</c> の撮影台本。シードは <see cref="EvidenceCapture.Seed"/> に固定し、実時間では進めず Tick で進めるので、毎回同じ画像になる。
    /// 操縦役（<see cref="Merchant"/>、相場の方針）が人と同じボタンのクリックで朝の支度をし、最初の客とだけ台本が交渉する
    /// （期待より高く出して言い返されたところを撮り、受け入れて売る）。セーブはメモリ上に置き、遊んでいるセーブに触れない。
    /// タイトル・遊び方・朝の表・支度の済んだ朝・客が品を手に取る・交渉・言い返し・売れた・一時停止・夜・結果を撮る。
    /// </summary>
    public sealed class KoganeCaptureScenario : MonoBehaviour, ICaptureScenario
    {
        public const int MaxTicks = 100_000;

        public async Awaitable RunAsync(CaptureContext capture)
        {
            if (capture == null) { throw new ArgumentNullException(nameof(capture)); }
            var game = FindAnyObjectByType<KoganeGame>();
            if (game == null) { throw new InvalidOperationException("KoganeGame がありません。"); }
            SaveIsolation.VerifyCapture(capture, game.FirstStore is MemorySaveStore);
            await capture.WaitUntilAsync(() => game.Hud != null, 10f);
            game.Reinitialize(EvidenceCapture.Seed, new MemorySaveStore());
            var flow = game.Flow;
            var merchant = new Merchant();
            capture.Record("pilot", "朝の支度と 2 人目以降の交渉は操縦役（相場の方針）が人と同じボタンのクリックで行う。最初の客とだけ台本が交渉する");

            async Awaitable Shoot(string name, string note)
            {
                game.Render();
                var r = flow.Run;
                var state = r == null ? "" : $" (day={r.Day}, funds={r.Funds}, hash=0x{r.StateHash():X8})";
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
                    if (drive)
                    {
                        foreach (var it in merchant.Next(flow)) { flow.Enqueue(it); }
                    }

                    flow.StepTicks(1);
                }

                throw new InvalidOperationException($"{what}の場面になりません（{flow.Screen}、{flow.Run?.Day} 日目）");
            }

            await Shoot("01_title", "タイトル");
            Key(InputKey.Down);
            Key(InputKey.Down);
            Key(InputKey.Confirm);
            if (flow.Screen != FlowScreen.HowTo) { throw new InvalidOperationException("遊び方が開きません"); }
            await Shoot("02_howto", "遊び方");
            Key(InputKey.Confirm);

            // タイトルへ戻ると選択は「はじめから」
            Key(InputKey.Confirm);
            if (flow.Screen != FlowScreen.Morning) { throw new InvalidOperationException("はじめられません"); }
            var run = flow.Run!;
            Key(InputKey.Down);
            Key(InputKey.Down);
            await Shoot("03_morning", "1 日目の朝（流行・不人気・卸値・問屋の数。まだ何も仕入れていない）");

            // 操縦役が支度を終え、開店のクリックを送る直前まで進める
            Run(() =>
            {
                // 送ったクリックの実行を先に確かめてから、次の手が開店か（支度が済んだか）を見る
                merchant.Verify(flow);
                return flow.Screen == FlowScreen.Morning && !merchant.Pending && merchant.PlanMorning(run, out _) == PickTarget.Open;
            }, true, "朝の支度");
            if (flow.Screen != FlowScreen.Morning) { throw new InvalidOperationException("支度の途中で開店しました"); }
            await Shoot("04_stocked", "支度の済んだ朝（仕入れて棚に並べ、流行の品は高め、不人気の品は安めの値札）");

            // 開店して、最初に品を手に取る客を待つ
            Run(() => flow.Screen == FlowScreen.Business && flow.Visit == Visit.Entering && flow.VisitItem >= 0 && flow.VisitTicks <= flow.VisitLength / 3, true, "品を手に取る客");
            await Shoot("05_picked", "お客さまが棚の品を手に取ってカウンターへ来る");
            Run(() => flow.Visit == Visit.Haggling, false, "交渉");
            await Shoot("06_haggle", "交渉の始め（値札の額から値段を決める）");

            // 期待より高く出して言い返させ、受け入れて売る
            var deal = run.Deal!;
            var target = deal.Expect + ((deal.Limit - deal.Expect) / 2) + 1;
            for (var i = 0; i < 200 && flow.OfferPrice < target; i++) { Key(InputKey.Up); }
            for (var i = 0; i < 200 && flow.OfferPrice - flow.OfferStep(deal.Item) >= target; i++) { Key(InputKey.Down); }
            Key(InputKey.Confirm);
            if (deal.State != DealState.Countered) { throw new InvalidOperationException($"言い返されません（{deal.State}）"); }
            await Shoot("07_counter", "高めに出して言い返された（機嫌と残りの回数）");
            Key(InputKey.Accept);
            if (deal.State != DealState.Sold) { throw new InvalidOperationException($"売れません（{deal.State}）"); }
            flow.StepTicks(Math.Max(1, flow.VisitLength / 3));
            await Shoot("08_sold", "言い返しの額で売れて、お客さまが帰っていく");

            Key(InputKey.Cancel);
            if (flow.Screen != FlowScreen.Paused) { throw new InvalidOperationException("一時停止になりません"); }
            await Shoot("09_pause", "一時停止");
            Key(InputKey.Cancel);

            Run(() => flow.Screen == FlowScreen.Night, true, "夜");
            await Shoot("10_night", "1 日目の夜の報告（売上・仕入れ値・粗利・お客さまの内訳）");

            Run(() => flow.Screen == FlowScreen.Result, true, "結果");
            await Shoot("11_result", "7 日後の結果（利益・星・日ごとの内訳）");
            merchant.Verify(flow);
            if (merchant.Failures.Count > 0) { throw new InvalidOperationException("操縦役のクリックが期待どおりになりません：" + merchant.Failures[0]); }
        }
    }
}
