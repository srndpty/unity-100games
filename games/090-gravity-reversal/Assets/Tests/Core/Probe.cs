using System.Diagnostics;
using System.Globalization;
using System.Text;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>部屋を作るときの補助（普段は流さない）。全ての部屋の解答を探し、切り替えなし・ジャンプなしで届くかも表示する。</summary>
    [Explicit]
    public sealed class Probe
    {
        [Test]
        public void 解答を探す()
        {
            var text = new StringBuilder();
            var config = new GravityConfig();
            foreach (var room in Lab.Book.Rooms)
            {
                var watch = Stopwatch.StartNew();
                var full = new Explorer();
                var route = full.Solve(room, config);
                var noTurn = new Explorer(turns: false);
                var noTurnRoute = noTurn.Solve(room, config);
                var noJump = new Explorer(jumps: false);
                var noJumpRoute = noJump.Solve(room, config);
                text.AppendLine(string.Format(
                    CultureInfo.InvariantCulture,
                    "{0} {1}: {2} 節点 {3}\n  切り替えなし: {4}（節点 {5}、尽きた {6}）\n  ジャンプなし: {7}（節点 {8}、尽きた {9}）\n  {10} ms",
                    room.Index + 1, room.Name, route ?? "なし", full.Visited,
                    noTurnRoute ?? "なし", noTurn.Visited, noTurn.Exhausted,
                    noJumpRoute ?? "なし", noJump.Visited, noJump.Exhausted,
                    watch.ElapsedMilliseconds));
            }

            TestContext.WriteLine(text.ToString());
        }

        /// <summary>環境変数 PROBE_ROOM（1 から）と PROBE_ROUTE（入力の列）の経過を表示する。</summary>
        [Test]
        public void 経過を表示する()
        {
            var number = int.Parse(System.Environment.GetEnvironmentVariable("PROBE_ROOM") ?? "1", CultureInfo.InvariantCulture);
            var route = RouteScript.Parse(System.Environment.GetEnvironmentVariable("PROBE_ROUTE") ?? "N1");
            var run = new GravityRun(Lab.Book.Rooms[number - 1], new GravityConfig());
            var text = new StringBuilder();
            var i = 0;
            foreach (var step in route.Ticks())
            {
                if (run.Status == RunStatus.Cleared) { break; }
                if (step.Restart) { run.Restart(); }
                run.Tick(step.Input);
                var events = run.TakeEvents();
                i++;
                var b = run.Player.Body;
                text.AppendLine(string.Format(
                    CultureInfo.InvariantCulture,
                    "{0,4} {1,-6} x{2,6:0.00}-{3,6:0.00} y{4,6:0.00}-{5,6:0.00} vr{6,4} vu{7,4} {8} {9} {10}",
                    i, run.Player.Gravity, b.Left / 256.0, b.Right / 256.0, b.Bottom / 256.0, b.Top / 256.0,
                    run.Player.VelocityRight, run.Player.VelocityUp, run.Player.Grounded ? "G" : " ", run.Status, events));
            }

            TestContext.WriteLine(text.ToString());
        }
    }
}
