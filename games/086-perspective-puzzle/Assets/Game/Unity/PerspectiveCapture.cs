using System.Globalization;
using Game.Unity.Evidence;
using UnityEngine;

namespace Game.Unity
{
    public sealed class PerspectiveCapture : MonoBehaviour, ICaptureScenario
    {
        public async Awaitable RunAsync(CaptureContext capture)
        {
            var game = GetComponent<PerspectiveGame>();
            capture.Record("tickRate", "60 Hz");
            capture.Record("unitsPerMeter", "4096");
            await capture.WaitUntilAsync(() => game.Hud != null, 10);
            game.Render();
            await capture.ShootAsync("00-title", "タイトル");
            var walkthrough = new PerspectiveWalkthrough(game);
            foreach (var point in walkthrough.Run())
            {
                var flow = game.Flow;
                var note = flow.Room != null
                    ? $"Tick {flow.Room.Tick}, room {flow.RoomIndex + 1}"
                    : $"room {flow.RoomIndex + 1}";
                if (game.Preview.HasValue)
                {
                    var pose = game.Preview.Value;
                    note += string.Format(CultureInfo.InvariantCulture, ", hold {0} edge {1} distance {2}",
                        pose.Status, pose.Box.Size.X, pose.Distance);
                }

                await capture.ShootAsync(point, note);
            }

            capture.Record("totalTicks", game.Flow.TotalTicks.ToString(CultureInfo.InvariantCulture));
            capture.Record("grabs", walkthrough.Pilot.Sent.ToString(CultureInfo.InvariantCulture));
        }
    }
}
