#nullable enable
using System;
using Game.App;
using Game.Core;
using Game.Unity.Evidence;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// <c>dev capture 061</c> の撮影台本。シードは <see cref="EvidenceCapture.Seed"/> に固定し、人物は操縦役（<see cref="Autopilot"/>）がキーの意図で動かす。
    /// 実時間では進めず Tick で進めるので、毎回同じ画像になる。保存領域は撮影ごとの一時フォルダ（<see cref="IsolatedSaveFolder"/>）。
    /// タイトル・遊び方・1 日目の手順・種屋・植えた畑・夜の報告・実った畑・一時停止・結果を撮る。
    /// </summary>
    public sealed class HidamariCaptureScenario : MonoBehaviour, ICaptureScenario
    {
        public const int MaxTicks = 200_000;

        public async Awaitable RunAsync(CaptureContext capture)
        {
            if (capture == null) { throw new ArgumentNullException(nameof(capture)); }
            var game = FindAnyObjectByType<HidamariGame>();
            if (game == null) { throw new InvalidOperationException("HidamariGame がありません。"); }
            SaveIsolation.VerifyCapture(capture, HidamariGame.IsIsolated(game.FirstStore));
            await capture.WaitUntilAsync(() => game.Hud != null, 10f);
            game.Reinitialize(EvidenceCapture.Seed);
            var flow = game.Flow;
            var pilot = new Autopilot();
            capture.Record("pilot", "人物は操縦役（朝に段取りを決め、キーの押下・解放で歩いて道具を使う）");

            async Awaitable Shoot(string name, string note)
            {
                game.Render();
                var s = flow.State;
                var state = s == null ? "" : $" (day={s.Day}, tick={s.Tick}, money={s.Money}, hash=0x{s.Hash():X8})";
                await capture.ShootAsync(name, note + state);
            }

            void Press(InputButton b)
            {
                flow.Press(b);
                flow.Release(b);
                flow.StepTicks(1);
            }

            void Run(Func<bool> done, string what)
            {
                for (var i = 0; i < MaxTicks; i++)
                {
                    if (done()) { return; }
                    pilot.Drive(flow);
                    flow.StepTicks(1);
                }

                throw new InvalidOperationException($"{what}の場面になりません（{flow.Screen}、{flow.State?.Day} 日目）");
            }

            // 種をまいて水をやったマス（濡れた土）の数
            int WetPlanted()
            {
                var n = 0;
                var s = flow.State!;
                foreach (var i in HidamariStage.FieldIndices)
                {
                    var p = s.PlotAt(i % FarmMap.Width, i / FarmMap.Width);
                    if (p.HasCrop && p.Watered) { n++; }
                }

                return n;
            }

            await Shoot("01_title", "タイトル");
            Press(InputButton.Down);
            Press(InputButton.Down);
            Press(InputButton.Confirm);
            if (flow.Screen != FlowScreen.HowTo) { throw new InvalidOperationException("遊び方が開きません"); }
            await Shoot("02_howto", "遊び方");
            Press(InputButton.Confirm); // タイトルへ（選択は先頭）
            Press(InputButton.Confirm); // はじめから
            if (flow.Screen != FlowScreen.Farm) { throw new InvalidOperationException("農場が始まりません"); }
            Run(() => flow.State!.Tick >= 40, "1 日目の始め");
            await Shoot("03_day1", "1 日目（手順の案内・上下の帯）");

            Run(() => flow.Screen == FlowScreen.Shop && flow.ShopCount > 1, "種屋");
            await Shoot("04_shop", "種屋（モーダル、Tick は止まる）");

            Run(() => flow.Screen == FlowScreen.Farm && WetPlanted() >= 12, "植えて水をやった畑");
            await Shoot("05_planted", "耕して種をまき、水をやった畑（濡れた土）");

            Run(() => flow.Screen == FlowScreen.Night, "夜の報告");
            await Shoot("06_night", "1 日目の夜の報告（朝にセーブ）");

            Run(() => flow.Screen == FlowScreen.Farm && flow.State!.Day == 3, "3 日目の朝");
            await Shoot("07_mature", "3 日目の朝（水が入った夜が 2 回で実ったハツカダイコン）");

            Press(InputButton.Cancel);
            if (flow.Screen != FlowScreen.Paused) { throw new InvalidOperationException("一時停止になりません"); }
            await Shoot("08_pause", "一時停止（セーブしてタイトルへ戻れる）");
            Press(InputButton.Cancel);

            Run(() => flow.Screen == FlowScreen.Result, "結果");
            await Shoot("09_result", "結果（所持金と目標、日ごとの売上と種代）");
        }
    }
}
