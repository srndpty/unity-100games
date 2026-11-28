#nullable enable
using System;
using Game.App;
using Game.Core;
using Game.Unity.Evidence;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// <c>dev capture 057</c> の撮影台本。シードは <see cref="EvidenceCapture.Seed"/> に固定し、実時間では進めず Tick で進めるので、毎回同じ画像になる。
    /// 最初の 1 発は台本のキー入力（バズーカ・狙いを上げる・Space を溜める）で撃ち、以後の人間のチームは操縦役（<see cref="Pilot"/>）が動かす。
    /// タイトル・遊び方・狙いと溜め・弾の飛行・地形が削れた直後・CPU の考え中・一時停止・結果を撮る。
    /// </summary>
    public sealed class MoleCaptureScenario : MonoBehaviour, ICaptureScenario
    {
        public const int MaxTicks = 400_000;

        public async Awaitable RunAsync(CaptureContext capture)
        {
            if (capture == null) { throw new ArgumentNullException(nameof(capture)); }
            var game = FindAnyObjectByType<MoleGame>();
            if (game == null) { throw new InvalidOperationException("MoleGame がありません。"); }
            await capture.WaitUntilAsync(() => game.Hud != null, 10f);
            game.Reinitialize(EvidenceCapture.Seed);
            var flow = game.Flow;
            var pilot = new Pilot(game.Settings.ToCpu());
            capture.Record("pilot", "最初の 1 発は台本のキー入力、以後の人間のチームは操縦役（CPU と同じ撃ち方の選び方をキーの意図に変える）");

            async Awaitable Shoot(string name, string note)
            {
                game.Render();
                var b = flow.Battle;
                var state = b == null ? "" : $" (turn={b.Turn}, tick={b.Tick}, hash=0x{b.Hash():X8})";
                await capture.ShootAsync(name, note + state);
            }

            void Press(InputButton button, int key = 0)
            {
                flow.Press(button, key);
                flow.Release(button, key);
                flow.StepTicks(1);
            }

            void Hold(InputButton button, int ticks)
            {
                flow.Press(button);
                flow.StepTicks(ticks);
            }

            await Shoot("01_title", "タイトル");
            Press(InputButton.Down);
            Press(InputButton.Confirm);
            await Shoot("02_howto", "遊び方");
            Press(InputButton.Confirm); // タイトルへ（選択は先頭）
            Press(InputButton.Confirm); // 始める
            if (flow.Screen != FlowScreen.Playing || !flow.IsHumanTurn) { throw new InvalidOperationException("人間のターンで始まりません"); }

            Press(InputButton.Weapon, (int)Weapon.Bazooka);
            Hold(InputButton.Up, 70); // 30 → 65 度（このシードでは手前の丘を越える）
            flow.Release(InputButton.Up);
            Hold(InputButton.Fire, 40);
            if (!flow.IsCharging) { throw new InvalidOperationException("溜めていません"); }
            await Shoot("03_aiming", "狙いと溜め（照準と強さのゲージ）");

            flow.Release(InputButton.Fire);
            flow.StepTicks(30);
            if (flow.Battle!.World.Projectiles.Count == 0) { throw new InvalidOperationException("弾が飛んでいません"); }
            await Shoot("04_flight", "弾の飛行（バズーカは風で流れる）");

            for (var i = 0; i < 600 && flow.RecentBlasts.Count == 0; i++) { flow.StepTicks(1); }
            if (flow.RecentBlasts.Count == 0) { throw new InvalidOperationException("破裂しません"); }
            flow.StepTicks(3);
            await Shoot("05_crater", "爆発で地形が削れた直後（閃光と穴）");

            // CPU のターンで考えている途中
            for (var i = 0; i < MaxTicks && !(flow.Battle.ActiveTeam == BattleFlow.CpuTeam && flow.Cpu?.Planner is { } p && p.Evaluated >= p.Total / 2); i++)
            {
                pilot.Drive(flow, flow.Enqueue);
                flow.StepTicks(1);
            }

            await Shoot("06_cpu_turn", "CPU のターン（撃ち方を考え中）");
            Press(InputButton.Cancel);
            if (flow.Screen != FlowScreen.Paused) { throw new InvalidOperationException("一時停止になりません"); }
            await Shoot("07_pause", "一時停止");
            Press(InputButton.Cancel);

            for (var i = 0; i < MaxTicks && flow.Screen != FlowScreen.Result; i++)
            {
                pilot.Drive(flow, flow.Enqueue);
                flow.StepTicks(1);
            }

            if (flow.Screen != FlowScreen.Result) { throw new InvalidOperationException("結果の画面に着きません"); }
            await Shoot("08_result", "結果");
        }
    }
}
