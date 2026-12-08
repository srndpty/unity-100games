#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using Game.App;
using Game.Unity.Evidence;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// <c>dev capture 077</c> の撮影台本。試合のシードは <see cref="CaptureScenes.MatchSeed"/> に固定し、実時間では進めず Tick で進めるので、毎回同じ画像になる。
    /// タイトル・遊び方は台本がキーの意図を送り、試合は人の席の操縦役（<see cref="Pilot"/>）が同じキーの意図で打ち・投げる。
    /// 試合中の場面は App の <see cref="CaptureScenes"/>（App テストが、この試合で全ての場面が起きることを確かめている）。
    /// </summary>
    public sealed class SanninCaptureScenario : MonoBehaviour, ICaptureScenario
    {
        public async Awaitable RunAsync(CaptureContext capture)
        {
            if (capture == null) { throw new ArgumentNullException(nameof(capture)); }
            var game = FindAnyObjectByType<SanninGame>();
            if (game == null) { throw new InvalidOperationException("SanninGame がありません。"); }
            await capture.WaitUntilAsync(() => game.Hud != null, 10f);
            game.Reinitialize(CaptureScenes.MatchSeed);
            var flow = game.Flow;
            capture.Record("matchSeed", CaptureScenes.MatchSeed.ToString(CultureInfo.InvariantCulture));
            capture.Record("pilot", "人の席は操縦役（狙い ±90 mm・時機 ±3 Tick）がキーの意図で打ち・投げる。CPU は Flow の CPU");

            async Awaitable Shoot(string name, string note)
            {
                game.Render();
                var match = flow.Game;
                var state = match == null ? "" : $" (seed={flow.Seed}, inning={match.Inning + 1}{match.Half}, tick={flow.Ticks}, hash={match.Hash()})";
                await capture.ShootAsync(name, note + state);
            }

            void Key(InputKey k)
            {
                flow.Enqueue(Intent.Press(k, flow.InputVersion));
                flow.Advance(double.NaN);
                game.Render();
            }

            await Shoot("01_title", "タイトル");
            Key(InputKey.Confirm);
            if (flow.Screen != FlowScreen.HowTo) { throw new InvalidOperationException("遊び方が開きません"); }
            await Shoot("02_howto", "遊び方（数は設定から）");
            Key(InputKey.Confirm);
            if (flow.Screen != FlowScreen.Playing) { throw new InvalidOperationException("試合が始まりません"); }

            var pilot = new Pilot(flow);
            var shot = new HashSet<string>();
            async Awaitable Check()
            {
                var scene = CaptureScenes.Match(flow, shot);
                if (scene == null) { return; }
                shot.Add(scene.Name);
                await Shoot(scene.Name, scene.Note);
            }

            var ticks = 0;
            while (flow.Screen == FlowScreen.Playing && ticks < CaptureScenes.MaxTicks)
            {
                pilot.Step();
                flow.Advance(double.NaN);
                game.Render();
                await Check();
                flow.StepTick();
                ticks++;
                game.Render();
                await Check();
            }

            pilot.Finish();
            if (!pilot.Clean) { throw new InvalidOperationException("操縦役の照合：" + string.Join(" / ", pilot.Failures)); }
            if (flow.Screen != FlowScreen.Result) { throw new InvalidOperationException($"結果に着きません（{ticks} Tick）"); }
            foreach (var scene in CaptureScenes.InPlay)
            {
                if (!shot.Contains(scene.Name)) { throw new InvalidOperationException($"場面 {scene.Name} がこの試合にありません（シード {CaptureScenes.MatchSeed}）"); }
            }

            await Shoot("12_result", "結果（イニングごとの得点表）");
        }
    }
}
