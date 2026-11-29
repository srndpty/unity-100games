#nullable enable
using System;
using Game.App;
using Game.Core;
using Game.Unity.Evidence;
using IntGeometry;
using UnityEngine;
using Space = Game.Core.Space;

namespace Game.Unity
{
    /// <summary>
    /// <c>dev capture 059</c> の撮影台本。シードは <see cref="EvidenceCapture.Seed"/> に固定し、実時間では進めず Tick で進めるので、毎回同じ画像になる。
    /// 人間の陣営は操縦役（<see cref="Pilot"/>：CPU と同じ決め方を、クリック・右クリック・キー・HUD のボタンの意図に変える）が動かす。
    /// 操縦役は攻める時刻を遅らせ（<see cref="Pilot.PatientBrain"/>）、先に CPU の攻撃を受ける場面を撮る。
    /// </summary>
    public sealed class RtsCaptureScenario : MonoBehaviour, ICaptureScenario
    {
        public const int MaxTicks = 40_000;

        public async Awaitable RunAsync(CaptureContext capture)
        {
            if (capture == null) { throw new ArgumentNullException(nameof(capture)); }
            var game = FindAnyObjectByType<RtsGame>();
            if (game == null) { throw new InvalidOperationException("RtsGame がありません。"); }
            await capture.WaitUntilAsync(() => game.Hud != null, 10f);
            game.Reinitialize(EvidenceCapture.Seed);
            var flow = game.Flow;
            var pilot = new Pilot(Pilot.PatientBrain());
            capture.Record("pilot", "人間の陣営は操縦役（CPU と同じ決め方をクリック・右クリック・キー・HUD のボタンの意図に変える。攻撃は 4 分から）");

            async Awaitable Shoot(string name, string note)
            {
                game.Render();
                await Awaitable.NextFrameAsync();
                game.Render();
                var m = flow.Match;
                var state = m == null ? "" : $" (tick={m.Tick}, hash=0x{m.Hash():X8})";
                await capture.ShootAsync(name, note + state);
            }

            void Step()
            {
                pilot.Drive(flow, flow.Enqueue);
                flow.StepTicks(1);
            }

            void Click(Vec2i p)
            {
                flow.Enqueue(Intent.Down(p, false, flow.Version));
                flow.Enqueue(Intent.Up(p, false, flow.Version));
                flow.FlushIntents();
            }

            await Shoot("01_title", "タイトル");
            flow.Press(InputButton.Down);
            flow.Press(InputButton.Confirm);
            flow.StepTicks(1);
            await Shoot("02_howto", "遊び方");
            flow.Press(InputButton.Cancel);
            flow.StepTicks(1);
            flow.Ui(UiAction.Menu, index: RtsFlow.TitleStart); // タイトルの「対戦を始める」を押す
            flow.StepTicks(1);
            if (!flow.IsPlaying) { throw new InvalidOperationException("対戦が始まりません"); }
            await Shoot("03_start", "開始（本拠地と作業員 4 人）");

            // 箱選択：作業員を囲むドラッグの途中を撮り、離して選ぶ。
            var m0 = flow.Match!;
            var hq = Base(m0, RtsFlow.Human);
            var a = new Vec2i((hq.Rect.Right * Space.Cell) + 2600, (hq.Rect.Y * Space.Cell) - 1800);
            var b = new Vec2i((hq.Rect.X * Space.Cell) + 400, (hq.Rect.Top * Space.Cell) + 200);
            flow.Enqueue(Intent.Down(a, false, flow.Version));
            flow.FlushIntents();
            game.HoverOverride = b;
            await Shoot("04_box_select", "箱選択（左ドラッグで作業員を囲む）");
            flow.Enqueue(Intent.Up(b, false, flow.Version));
            flow.FlushIntents();
            game.HoverOverride = null;
            if (flow.Selected.Count == 0) { throw new InvalidOperationException("箱選択で作業員を選べません"); }

            bool gathering = false, construction = false, queue = false, battle = false, attack = false;
            var attacks = flow.Cues.Attack;
            for (var i = 0; i < MaxTicks && flow.Screen == FlowScreen.Playing; i++)
            {
                Step();
                var m = flow.Match!;
                if (!gathering && m.Tick >= 900)
                {
                    gathering = true;
                    await Shoot("05_gathering", "採掘（作業員が鉱石と木材を往復する）");
                }

                if (!construction && FoundationHalfway(m) is { } site)
                {
                    construction = true;
                    Click(site.Rect.CenterUnits);
                    await Shoot("06_construction", "建設中の基礎（払ったのは置いた瞬間の 1 回だけ）");
                }

                if (!queue && QueuedBarracks(m) is { } barracks)
                {
                    queue = true;
                    Click(barracks.Rect.CenterUnits);
                    await Shoot("07_queue", "兵舎の生産キュー（押すと取り消し・全額を返す）");
                }

                if (!attack && flow.Cpu!.Waves > 0 && EnemyNear(m, hq))
                {
                    attack = true;
                    flow.Press(InputButton.SelectArmy);
                    flow.FlushIntents();
                    await Shoot("08_cpu_attack", "CPU の攻撃（攻撃移動で本拠地へ向かう兵）");
                }

                if (!battle && attack && flow.Cues.Attack > attacks + 20)
                {
                    battle = true;
                    await Shoot("09_battle", "戦闘（押し合いながら射程に入った兵が撃ち合う）");
                }
            }

            if (flow.Screen != FlowScreen.Result) { throw new InvalidOperationException("結果の画面に着きません"); }
            if (!gathering || !construction || !queue || !battle || !attack) { throw new InvalidOperationException($"撮れていない場面があります（採掘 {gathering}・建設 {construction}・生産 {queue}・CPU の攻撃 {attack}・戦闘 {battle}）"); }
            await Shoot("10_result", "結果");
        }

        private static Building Base(Match m, int side)
        {
            foreach (var b in m.Buildings)
            {
                if (b.Side == side && b.Kind == BuildingKind.Base) { return b; }
            }

            throw new InvalidOperationException("本拠地がありません");
        }

        private static Building? FoundationHalfway(Match m)
        {
            foreach (var b in m.Buildings)
            {
                if (b.Side == RtsFlow.Human && !b.Complete && b.Kind == BuildingKind.Barracks && b.Progress * 2 >= m.Rules.BuildTicks(b.Kind)) { return b; }
            }

            return null;
        }

        private static Building? QueuedBarracks(Match m)
        {
            foreach (var b in m.Buildings)
            {
                if (b.Side == RtsFlow.Human && b.Kind == BuildingKind.Barracks && b.Complete && b.Queue.Count >= 2 && b.Queue.Progress > 60) { return b; }
            }

            return null;
        }

        private static bool EnemyNear(Match m, Building hq)
        {
            var c = hq.Rect.CenterUnits;
            foreach (var u in m.Units)
            {
                if (u.Side == RtsFlow.Computer && u.Kind != UnitKind.Worker && u.Order.Kind == OrderKind.AttackMove && Vec2i.DistanceSquared(u.Position, c) < 16L * 16 * Space.Cell * Space.Cell) { return true; }
            }

            return false;
        }
    }
}
