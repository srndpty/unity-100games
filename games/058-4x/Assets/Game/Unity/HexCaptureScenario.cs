#nullable enable
using System;
using Game.App;
using Game.Core;
using Game.Unity.Evidence;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// <c>dev capture 058</c> の撮影台本。シードは <see cref="EvidenceCapture.Seed"/> に固定し、実時間では進めず Tick で進めるので、毎回同じ画像になる。
    /// 人間の文明は操縦役（<see cref="Pilot"/>：AI と同じ決め方を盤のクリックと HUD のボタンの意図に変える）が動かす。
    /// タイトル・遊び方・開始・都市の生産の選択・中盤・戦闘・AI の手番・結果を撮る。
    /// </summary>
    public sealed class HexCaptureScenario : MonoBehaviour, ICaptureScenario
    {
        public const int MaxTicks = 200_000;

        /// <summary>中盤の 1 枚を撮るターン。</summary>
        public const int MidTurn = 12;

        public async Awaitable RunAsync(CaptureContext capture)
        {
            if (capture == null) { throw new ArgumentNullException(nameof(capture)); }
            var game = FindAnyObjectByType<HexGame>();
            if (game == null) { throw new InvalidOperationException("HexGame がありません。"); }
            await capture.WaitUntilAsync(() => game.Hud != null, 10f);
            game.Reinitialize(EvidenceCapture.Seed);
            var flow = game.Flow;
            var pilot = new Pilot(game.Settings.ToAi());
            capture.Record("pilot", "人間の文明は操縦役（AI と同じ決め方を盤のクリックと HUD のボタンの意図に変える）");

            async Awaitable Shoot(string name, string note)
            {
                game.Render();
                await Awaitable.NextFrameAsync();
                game.Render();
                var m = flow.Match;
                var state = m == null ? "" : $" (turn={m.Turn}, active={m.Active}, hash=0x{m.Hash():X8})";
                await capture.ShootAsync(name, note + state);
            }

            void Step()
            {
                pilot.Drive(flow, flow.Enqueue);
                flow.StepTicks(1);
            }

            await Shoot("01_title", "タイトル");
            flow.Press(InputButton.Down);
            flow.Press(InputButton.Confirm);
            flow.StepTicks(1);
            await Shoot("02_howto", "遊び方");
            flow.Press(InputButton.Cancel);
            flow.StepTicks(1);
            flow.Ui(UiAction.Menu, index: MatchFlow.TitleStart); // タイトルの「対戦を始める」を押す
            flow.StepTicks(1);
            if (!flow.IsHumanTurn || flow.SelectedUnit < 0) { throw new InvalidOperationException("人間の手番で部隊を選んで始まりません"); }
            await Shoot("03_start", "開始（開拓者を選び、行ける所が青）");

            bool city = false, mid = false, battle = false, ai = false;
            var attacks = flow.Cues.Attack;
            var aiTicks = 0;
            for (var i = 0; i < MaxTicks && flow.Screen == FlowScreen.Playing; i++)
            {
                Step();
                var m = flow.Match!;
                if (!city && flow.SelectedCity >= 0 && flow.IsHumanTurn)
                {
                    city = true;
                    await Shoot("04_city", "都市を建てた直後（右の板で生産を選ぶ）");
                }

                if (!mid && m.Turn >= MidTurn && flow.IsHumanTurn)
                {
                    mid = true;
                    await Shoot("05_midgame", "中盤（霧・遺跡・複数の都市）");
                }

                if (!battle && flow.Cues.Attack > attacks)
                {
                    battle = true;
                    await Shoot("06_battle", "戦闘（攻撃の直後、体力の帯）");
                }

                aiTicks = flow.IsAiTurn ? aiTicks + 1 : 0;
                if (!ai && m.Turn >= 6 && aiTicks == game.Settings.AiStepTicks * 4)
                {
                    ai = true;
                    await Shoot("07_ai_turn", "AI の手番（命令を 1 つずつ見せる）");
                }
            }

            if (flow.Screen != FlowScreen.Result) { throw new InvalidOperationException("結果の画面に着きません"); }
            if (!city || !mid || !battle || !ai) { throw new InvalidOperationException($"撮れていない場面があります（都市 {city}・中盤 {mid}・戦闘 {battle}・AI {ai}）"); }
            await Shoot("08_result", "結果");
        }
    }
}
