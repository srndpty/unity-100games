using System;
using System.Globalization;
using System.Text;
using Game.Core;
using NUnit.Framework;
using TileMotion;

namespace Game.Core.Tests
{
    /// <summary>
    /// 問題を作るときの補助（普段は流さない）。環境変数 PROBE_LEVEL（1 から）と PROBE_ROUTE（入力の列）で、
    /// 経過を数 Tick ごとに表示する。PROBE_EVERY で表示の間隔を変える。
    /// </summary>
    [Explicit]
    public sealed class Probe
    {
        [Test]
        public void 経過を表示する()
        {
            var levels = LevelBook.Parse(Lab.DataText("Levels.txt")).Require();
            var number = int.Parse(Environment.GetEnvironmentVariable("PROBE_LEVEL") ?? "1", CultureInfo.InvariantCulture);
            var route = RouteScript.Parse(Environment.GetEnvironmentVariable("PROBE_ROUTE") ?? "N1");
            var every = int.Parse(Environment.GetEnvironmentVariable("PROBE_EVERY") ?? "4", CultureInfo.InvariantCulture);
            var run = new RewindRun(levels.Levels[number - 1], new RewindConfig());
            var text = new StringBuilder();
            var i = 0;
            foreach (var step in route.Ticks())
            {
                if (run.Status == RunStatus.Cleared) { break; }
                if (step.Action == RouteAction.Restart) { run.Restart(); }
                else { run.Tick(step.Input, step.Action == RouteAction.Rewind); }
                var events = run.TakeEvents();
                i++;
                if (i % every == 0 || events != RunEvents.None)
                {
                    var p = run.Player;
                    text.AppendLine(string.Format(
                        CultureInfo.InvariantCulture,
                        "{0,5} w{1,5} i{2,5} x{3,6:0.00} y{4,6:0.00} vx{5,4} vy{6,4} {7} {8} {9} plat {10}",
                        i, run.WorldTick, run.ImmuneTick, p.Body.X / (double)Units.Tile, p.Body.Y / (double)Units.Tile,
                        p.VelocityX, p.VelocityY, p.Grounded ? "G" : " ", run.Status, events,
                        run.Level.Platforms.Count > 0 ? (run.PlatformBox(0).X / (double)Units.Tile).ToString("0.00", CultureInfo.InvariantCulture) : "-"));
                }
            }

            text.AppendLine($"結果 {run.Status} w{run.WorldTick} i{run.ImmuneTick} 巻き戻し {run.RewindTicks} 緑 {string.Join(",", run.Immune.Pressed)}");
            TestContext.WriteLine(text.ToString());
        }
    }
}
