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
    /// 撮影台本。乱数は使わず、解答の入力の列を操縦役で Flow に送って Tick で進める。
    /// 各場面の条件（倒れた・緑が押された・巻き戻している・これ以上戻れない・扉が開いた）を確かめてから撮り、成り立たなければ失敗にする。
    /// 全問を解いたログの検算の要約を manifest に残す。
    /// </summary>
    public sealed class RewindCaptureScenario : MonoBehaviour, ICaptureScenario
    {
        // 4 問目で右へ歩き続けると、廊下の敵に触れて倒れる。
        private const string FallRoute = "R200";

        public async Awaitable RunAsync(CaptureContext capture)
        {
            var game = FindAnyObjectByType<RewindGame>();
            if (game == null || game.Flow == null) { throw new InvalidOperationException("RewindGame がシーンにありません。"); }
            await capture.WaitUntilAsync(() => game.IsHudReady, 10f);
            game.ExternalDriver = true;
            var flow = game.Flow;
            var solutions = (game.Settings ?? throw new InvalidOperationException("RewindSettings がありません。")).Load().Solutions;
            capture.Record("levels", flow.LevelCount.ToString(CultureInfo.InvariantCulture));

            game.Draw();
            await capture.ShootAsync("01-title", "タイトル（後ろは 1 問目の始め）");

            Press(game, FlowKey.Down);
            Press(game, FlowKey.Confirm);
            Expect(flow.Screen == FlowScreen.HowTo, "遊び方の画面");
            await capture.ShootAsync("02-howto", "遊び方");
            Press(game, FlowKey.Back);
            Expect(flow.Screen == FlowScreen.Title, "タイトルへ戻る");
            Press(game, FlowKey.Up);
            Press(game, FlowKey.Confirm);
            Press(game, FlowKey.Down);
            Press(game, FlowKey.Down);
            Expect(flow.Screen == FlowScreen.Select && flow.Cursor == 2, "一覧で 3 問目を選ぶ");
            await capture.ShootAsync("03-select", "問題の一覧（後ろは 3 問目の始め）");

            // 1 問目：穴の底で緑のスイッチを押し（登れない）、巻き戻して穴の手前へ戻る。スイッチは押されたまま。
            Begin(game, 0);
            await capture.ShootAsync("04-level1-start", "1 問目の始め");
            var pilot = new Pilot(flow, solutions.Routes[0]);
            Drive(game, pilot, () => flow.Run!.Immune.IsPressed(0));
            Expect(flow.Run!.Status == RunStatus.Playing && flow.Run.GoalOpen, "穴の底で緑のスイッチを押して扉が開く");
            await capture.ShootAsync("05-green-pressed", "穴の底で緑のスイッチを押した（ゴールの扉が開くが、穴からは登れない）");
            var pressedAt = flow.Run.WorldTick;
            Drive(game, pilot, () => flow.Rewinding && flow.Run!.WorldTick <= pressedAt - 30);
            Expect(flow.Rewinding && flow.Run.Status == RunStatus.Playing && flow.Run.Immune.IsPressed(0),
                $"巻き戻しても緑のスイッチは押されたまま（{flow.Run.Status}・{flow.Rewinding}・{flow.Run.WorldTick}/{pressedAt}）");
            await capture.ShootAsync("06-rewinding", "巻き戻し中（時限物は青く、緑のスイッチとゴールは色を保つ）");
            Finish(game, pilot);
            capture.Record("level1Hash", flow.Run.Hash().ToString(CultureInfo.InvariantCulture));
            await capture.ShootAsync("07-result", "1 問目のクリア（時間・巻き戻した Tick・やり直し）");

            // 3 問目：始めから巻き戻し続けると、世界は最古の時点で止まり、緑の足場だけが進む。
            Begin(game, 2);
            pilot = new Pilot(flow, solutions.Routes[2]);
            Drive(game, pilot, () => pilot.Sent >= 150);
            Expect(flow.Rewinding && flow.Run!.AtOldest && flow.Run.ImmuneTick > flow.Run.WorldTick, "最古の時点で止まり、免疫の時刻だけが進む");
            await capture.ShootAsync("08-history-end", "これ以上戻れない（緑の足場は進み続ける）");
            pilot.Release(flow.TimeOf(flow.Tick + 1));

            // 4 問目：右へ歩き続けると敵に触れて倒れ、時間が止まる。
            Begin(game, 3);
            pilot = new Pilot(flow, RouteScript.Parse(FallRoute));
            Drive(game, pilot, () => flow.Run!.Status == RunStatus.Fallen);
            Expect(flow.Run!.Status == RunStatus.Fallen, "敵に触れて倒れる");
            await capture.ShootAsync("09-fallen", "敵に触れて倒れた（時間が止まり、巻き戻すかやり直すかを選ぶ）");
            pilot.Release(flow.TimeOf(flow.Tick + 1));

            // 4 問目：時限スイッチで扉が開く（始めから解答を送る）。
            Begin(game, 3);
            pilot = new Pilot(flow, solutions.Routes[3]);
            Drive(game, pilot, () => flow.Run!.State.DoorOpen);
            await capture.ShootAsync("10-door-open", "時限スイッチで扉が開いた（巻き戻すと閉じる）");
            pilot.Release(flow.TimeOf(flow.Tick + 1));

            Press(game, FlowKey.Back);
            Expect(flow.Screen == FlowScreen.Paused, "一時停止");
            await capture.ShootAsync("11-paused", "一時停止");

            // 全問を解いてログを検算する（撮らない）。
            long ticks = 0;
            long rewound = 0;
            for (var i = 0; i < flow.LevelCount; i++)
            {
                Begin(game, i);
                pilot = new Pilot(flow, solutions.Routes[i]);
                Drive(game, pilot, () => false);
                var audit = flow.Audit() ?? throw new InvalidOperationException("ログがありません。");
                Expect(audit.Ok, $"{i + 1} 問目のログの検算（{audit.Error}）");
                ticks += flow.Run!.WorldTick;
                rewound += flow.Run.RewoundTicks;
                capture.Record($"audit{i + 1}", $"{audit}");
                Finish(game, pilot);
            }

            capture.Record("totalWorldTicks", ticks.ToString(CultureInfo.InvariantCulture));
            capture.Record("totalRewoundTicks", rewound.ToString(CultureInfo.InvariantCulture));
        }

        private static void Press(RewindGame game, FlowKey key)
        {
            Playability.Press(game.Flow!, key);
            game.Draw();
        }

        /// <summary>一覧へ移ってから問題を選んで始める。</summary>
        private static void Begin(RewindGame game, int level)
        {
            var flow = game.Flow!;
            for (var guard = 0; flow.Screen != FlowScreen.Select; guard++)
            {
                Expect(guard < 8, "一覧へ戻る");
                switch (flow.Screen)
                {
                    case FlowScreen.Title: Press(game, FlowKey.Confirm); break;
                    case FlowScreen.Play: Press(game, FlowKey.Back); break;
                    case FlowScreen.Paused:
                    case FlowScreen.Result:
                        // 一覧へ戻る項目（一番下）を選ぶ。
                        for (var i = 0; i < 3; i++) { Press(game, FlowKey.Down); }
                        Press(game, FlowKey.Confirm);
                        break;
                    default: Press(game, FlowKey.Back); break;
                }
            }

            while (flow.Cursor < level) { Press(game, FlowKey.Down); }
            while (flow.Cursor > level) { Press(game, FlowKey.Up); }
            Press(game, FlowKey.Confirm);
            Expect(flow.Screen == FlowScreen.Play && flow.LevelIndex == level, $"{level + 1} 問目を始める");
        }

        /// <summary>操作を 1 Tick ずつ送り、<paramref name="until"/> が成り立った Tick で止まる。送り終えたら止まる。</summary>
        private static void Drive(RewindGame game, Pilot pilot, Func<bool> until)
        {
            var flow = game.Flow!;
            while (pilot.SendNext(flow.TimeOf(flow.Tick + 1)))
            {
                game.StepTick();
                if (until()) { return; }
            }
        }

        /// <summary>残りを送ってクリアし、結果の画面まで進める。</summary>
        private static void Finish(RewindGame game, Pilot pilot)
        {
            var flow = game.Flow!;
            Drive(game, pilot, () => false);
            pilot.Release(flow.TimeOf(flow.Tick + 1));
            game.StepTick();
            Expect(pilot.Finish(), "解答でクリアする: " + string.Join(" / ", pilot.Failures));
            for (var t = 0; t <= flow.Settings.WinDelayTicks + 1 && flow.Screen != FlowScreen.Result; t++) { game.StepTick(); }
            Expect(flow.Screen == FlowScreen.Result, "結果の画面");
        }

        private static void Expect(bool condition, string what)
        {
            if (!condition) { throw new InvalidOperationException("撮影の場面になっていない: " + what); }
        }
    }
}
