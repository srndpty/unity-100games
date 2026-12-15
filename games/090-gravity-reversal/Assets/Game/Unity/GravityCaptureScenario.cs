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
    /// 各場面の条件（回転の途中・天井に立った・壁に立った・逆さのジャンプ・断られた・倒れた）を確かめてから撮り、成り立たなければ失敗にする。
    /// 全ての部屋を解いた最後のハッシュを manifest に残す。
    /// </summary>
    public sealed class GravityCaptureScenario : MonoBehaviour, ICaptureScenario
    {
        // 1 部屋目で右へ歩き続けると、床のトゲに触れて倒れる。
        private const string FallRoute = "R200";

        // 4 部屋目の始めは灰色の床の上なので、上への切り替えは断られる。
        private const string LockedRoute = "N2 TU N4";

        public async Awaitable RunAsync(CaptureContext capture)
        {
            var game = FindAnyObjectByType<GravityGame>();
            if (game == null || game.Flow == null) { throw new InvalidOperationException("GravityGame がシーンにありません。"); }
            await capture.WaitUntilAsync(() => game.IsHudReady, 10f);
            game.ExternalDriver = true;
            var flow = game.Flow;
            var turnTicks = flow.Config.TurnTicks;
            var solutions = (game.Settings ?? throw new InvalidOperationException("GravitySettings がありません。")).Load().Solutions;
            capture.Record("rooms", flow.RoomCount.ToString(CultureInfo.InvariantCulture));

            game.Draw();
            await capture.ShootAsync("01-title", "タイトル（後ろは 1 部屋目の始め）");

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
            Expect(flow.Screen == FlowScreen.Select && flow.Cursor == 2, "一覧で 3 部屋目を選ぶ");
            await capture.ShootAsync("03-select", "部屋の一覧（後ろは 3 部屋目の始め）");

            // 1 部屋目：重力を上へ切り替え、カメラが回る途中と、回り終えて天井に立ったところ。
            Begin(game, 0);
            await capture.ShootAsync("04-room1-start", "1 部屋目の始め（床はトゲ）");
            var pilot = new Pilot(flow, solutions.Routes[0]);
            Drive(game, pilot, () => flow.Run!.Player.Gravity == Gravity.Up && flow.Run.Player.SinceTurn == turnTicks / 2);
            Expect(flow.Run!.Player.Gravity == Gravity.Up && game.CameraDegrees > 30f && game.CameraDegrees < 150f,
                $"上へ切り替えた直後で、カメラが回っている途中（{game.CameraDegrees}）");
            await capture.ShootAsync("05-turning", "重力を上へ切り替えた直後（カメラが回っている途中）");
            Drive(game, pilot, () => flow.Run!.Player.Grounded && flow.Run.Player.Gravity == Gravity.Up && flow.Run.Player.SinceTurn >= turnTicks);
            Expect(flow.Run.Player.Gravity == Gravity.Up && flow.Run.Player.Grounded && Mathf.Abs(Mathf.DeltaAngle(game.CameraDegrees, 180f)) < 0.01f,
                "天井に立ち、カメラが回り終えた（天井が画面の下）");
            await capture.ShootAsync("06-ceiling", "天井に立った（重力がいつも画面の下になる）");
            Finish(game, pilot);
            capture.Record("room1Hash", flow.Run.Hash().ToString(CultureInfo.InvariantCulture));
            await capture.ShootAsync("07-result", "1 部屋目のクリア（時間・切り替えた回数・倒れた回数）");

            // 2 部屋目：右の壁を床にして登る。
            Begin(game, 1);
            pilot = new Pilot(flow, solutions.Routes[1]);
            Drive(game, pilot, () => flow.Run!.Player.Gravity == Gravity.Right && flow.Run.Player.Grounded && flow.Run.Player.SinceTurn >= turnTicks && pilot.Sent >= 40);
            Expect(flow.Run!.Player.Gravity == Gravity.Right && flow.Run.Player.Grounded, "右の壁に立った");
            await capture.ShootAsync("08-wall", "右の壁を床にして立つ（天井はトゲ）");
            Finish(game, pilot);

            // 3 部屋目：天井に立ったまま跳ぶ（足元から離れる向き＝世界の下へ）。
            Begin(game, 2);
            pilot = new Pilot(flow, solutions.Routes[2]);
            Drive(game, pilot, () => flow.Run!.Player.Gravity == Gravity.Up && !flow.Run.Player.Grounded && flow.Run.Player.VelocityUp > 0 && flow.Run.Turns == 1 && pilot.Sent > 80);
            Expect(flow.Run!.Player.Gravity == Gravity.Up && flow.Run.Player.VelocityUp > 0, "逆さのジャンプの途中");
            await capture.ShootAsync("09-inverted-jump", "天井から跳んでトゲを越える（逆さのジャンプ）");
            Finish(game, pilot);

            // 4 部屋目：灰色の床の上では切り替えが断られる。
            Begin(game, 3);
            pilot = new Pilot(flow, RouteScript.Parse(LockedRoute));
            Drive(game, pilot, () => flow.RefusalShown);
            Expect(flow.Refusal == TurnOutcome.Locked && flow.Run!.Player.Gravity == Gravity.Down, "灰色の床で断られた");
            await capture.ShootAsync("10-locked", "灰色の床の上では重力を切り替えられない");
            pilot.Release(flow.TimeOf(flow.Tick + 1));

            // 1 部屋目：右へ歩き続けるとトゲに触れて倒れる。
            Begin(game, 0);
            pilot = new Pilot(flow, RouteScript.Parse(FallRoute));
            Drive(game, pilot, () => flow.Run!.Status == RunStatus.Fallen);
            Expect(flow.Run!.Status == RunStatus.Fallen, "トゲに触れて倒れる");
            await capture.ShootAsync("11-fallen", "トゲに触れて倒れた（少しして部屋の始めに戻る）");
            pilot.Release(flow.TimeOf(flow.Tick + 1));
            game.StepTick();

            Press(game, FlowKey.Back);
            Expect(flow.Screen == FlowScreen.Paused, "一時停止");
            await capture.ShootAsync("12-paused", "一時停止");

            // 全ての部屋を解く（撮らない）。
            long ticks = 0;
            for (var i = 0; i < flow.RoomCount; i++)
            {
                Begin(game, i);
                pilot = new Pilot(flow, solutions.Routes[i]);
                Finish(game, pilot);
                ticks += flow.Run!.Ticks;
                capture.Record($"hash{i + 1}", flow.Run.Hash().ToString(CultureInfo.InvariantCulture));
            }

            capture.Record("totalTicks", ticks.ToString(CultureInfo.InvariantCulture));
        }

        private static void Press(GravityGame game, FlowKey key)
        {
            Playability.Press(game.Flow!, key);
            game.Draw();
        }

        /// <summary>一覧へ移ってから部屋を選んで始める。</summary>
        private static void Begin(GravityGame game, int room)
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

            while (flow.Cursor < room) { Press(game, FlowKey.Down); }
            while (flow.Cursor > room) { Press(game, FlowKey.Up); }
            Press(game, FlowKey.Confirm);
            Expect(flow.Screen == FlowScreen.Play && flow.RoomIndex == room, $"{room + 1} 部屋目を始める");
        }

        /// <summary>操作を 1 Tick ずつ送り、<paramref name="until"/> が成り立った Tick で止まる。送り終えて成り立たなければ失敗にする。</summary>
        private static void Drive(GravityGame game, Pilot pilot, Func<bool> until)
        {
            var flow = game.Flow!;
            while (pilot.SendNext(flow.TimeOf(flow.Tick + 1)))
            {
                game.StepTick();
                if (until()) { return; }
            }

            Expect(false, "入力の列が尽きるまでに場面にならなかった");
        }

        /// <summary>残りを送ってクリアし、結果の画面まで進める。</summary>
        private static void Finish(GravityGame game, Pilot pilot)
        {
            var flow = game.Flow!;
            while (pilot.SendNext(flow.TimeOf(flow.Tick + 1))) { game.StepTick(); }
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
