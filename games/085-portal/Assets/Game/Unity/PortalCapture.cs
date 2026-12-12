using Game.Unity.Evidence;
using UnityEngine;

namespace Game.Unity
{
    public sealed class PortalCapture : MonoBehaviour, ICaptureScenario
    {
        public async Awaitable RunAsync(CaptureContext capture)
        {
            var game = GetComponent<PortalGame>();
            capture.Record("tickRate", "60 Hz");
            capture.Record("renderDepthLimit", "2");
            await Awaitable.NextFrameAsync();
            await capture.ShootAsync("00-title", "タイトル");
            foreach (var point in new PortalWalkthrough(game).Run())
            {
                await capture.ShootAsync(point, $"Tick {game.TickCount}, room {game.RoomIndex + 1}");
                if (point == "01-linked-apertures")
                {
                    capture.Record("linkedAperturesDepth", game.RecursionDepth.ToString(System.Globalization.CultureInfo.InvariantCulture));
                }
                else if (point == "03-momentum")
                {
                    capture.Record("horizontalLaunchMetersPerSecond",
                        game.PlayerVelocity.x.ToString("F3", System.Globalization.CultureInfo.InvariantCulture));
                }
            }
        }
    }
}
