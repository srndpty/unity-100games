using System;
using System.Collections.Generic;
using Game.App;
using Game.Unity.Evidence;
using UnityEngine;

namespace Game.Unity
{
    public sealed class PlatformerCapture : MonoBehaviour, ICaptureScenario
    {
        private PlatformerGame game;
        private double now;

        public async Awaitable RunAsync(CaptureContext capture)
        {
            game = GetComponent<PlatformerGame>();
            await capture.WaitUntilAsync(() => game.IsHudReady, 10f);
            foreach (var (file, caption) in Replay())
            {
                await capture.ShootAsync(file, caption);
            }
        }

        public IEnumerable<(string File, string Caption)> Replay()
        {
            game = GetComponent<PlatformerGame>();
            now = 0;
            game.Advance(0, 0f);
            yield return ("01-title", "タイトル");

            game.Toggle(now);
            WalkTo(0, -2);
            WalkTo(0, -1);
            WalkTo(-3, -1);
            Require(game.Flow.Round.Collected >= 2 && game.Motor.Grounded
                && game.Motor.transform.position.y > 0.15f, "段差上の接地と収集");
            yield return ("02-step", "低い段差を登る");

            WalkTo(-3, 2.4f);
            WalkTo(2.6f, 2.7f);
            WalkTo(2.6f, 1.4f);
            game.Aim(90f, 12f);
            game.Advance(now, 1f);
            Require(game.CameraIsClear && game.OrbitCamera.transform.position.x > 1.22f, "壁の手前にカメラが収まる");
            yield return ("03-wall", "壁の周辺で追従するカメラ");

            WalkTo(2.6f, -5.65f);
            for (var tick = 0; tick < 60 && game.Flow.Round.Falls == 0; tick++)
            {
                Tick();
            }

            Require(game.Flow.Round.Falls == 1 && game.Flow.Round.Collected == 4
                && Vector3.Distance(game.Motor.transform.position, game.Spawn) < 0.01f, "収集を保持して復帰");
            yield return ("04-return", "落下後に開始地点へ復帰");

            WalkTo(-2.3f, 3f);
            WalkTo(-2.3f, 8.3f);
            WalkTo(1.8f, 9.3f);
            WalkTo(0f, 9.93f);
            game.Aim(0f, 18f);
            game.Flow.Enqueue(now, PlatformerKey.Jump, true);
            for (var tick = 0; tick < 13; tick++)
            {
                Tick();
            }

            Require(!game.Motor.Grounded && game.Motor.transform.position.y > 2.25f, "足場間のジャンプ");
            yield return ("05-jump", "次の足場へジャンプ");
            WalkTo(0f, 12.4f);
            game.Flow.Enqueue(now, PlatformerKey.Forward, false);
            for (var tick = 0; tick < 24 && !game.Motor.Grounded; tick++)
            {
                AdvanceTick();
            }

            Require(game.Motor.Grounded && game.Motor.transform.position.z > 11.4f
                && game.Motor.transform.position.y > 1.6f, "ジャンプ先の足場へ着地");
            WalkTo(2.1f, 14.2f);
            WalkTo(5.4f, 14.0f, true);
            WalkTo(6f, 11.1f, finish: true);
            Require(game.Flow.Screen == PlatformerScreen.Cleared, "全10個を収集");
            yield return ("06-clear", "クリア結果");
        }

        private void WalkTo(float x, float z, bool jump = false, bool finish = false)
        {
            if (jump)
            {
                game.Flow.Enqueue(now, PlatformerKey.Jump, false);
                Tick();
                game.Flow.Enqueue(now, PlatformerKey.Jump, true);
            }

            for (var tick = 0; tick < 180 && game.Flow.Screen == PlatformerScreen.Playing; tick++)
            {
                var current = game.Motor.transform.position;
                var offset = new Vector2(x - current.x, z - current.z);
                if (offset.sqrMagnitude < 0.009f)
                {
                    return;
                }

                game.Aim(Mathf.Atan2(offset.x, offset.y) * Mathf.Rad2Deg, 20f);
                Tick();
            }

            Require(finish && game.Flow.Screen == PlatformerScreen.Cleared, $"目標位置 ({x}, {z})、現在位置 {game.Motor.transform.position:F3}、収集 {game.Flow.Round.Collected}、落下 {game.Flow.Round.Falls}、画面 {game.Flow.Screen}");
        }

        private void Tick()
        {
            game.Flow.Enqueue(now, PlatformerKey.Forward, true);
            AdvanceTick();
        }

        private void AdvanceTick()
        {
            now += 1.0 / PlatformerFlow.TickRate;
            game.Advance(now + 1e-8, 1f / PlatformerFlow.TickRate);
        }

        private static void Require(bool value, string checkpoint)
        {
            if (!value)
            {
                throw new InvalidOperationException("撮影台本の未達成地点 " + checkpoint);
            }
        }
    }
}
