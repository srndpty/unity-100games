using System.Globalization;
using System.Linq;
using Game.App;
using Game.Core;
using Game.Unity.Evidence;
using UnityEngine;

namespace Game.Unity
{
    [RequireComponent(typeof(PhotographyGame))]
    public sealed class PhotographyCapture : MonoBehaviour, ICaptureScenario
    {
        public async Awaitable RunAsync(CaptureContext capture)
        {
            var game = GetComponent<PhotographyGame>();
            await capture.WaitUntilAsync(() => game.HudReady, 10);
            await capture.ShootAsync("01-title", "Title and controls");
            var surveyTicks = Enumerable.Range(0, PhotoAlbum.SpeciesCount).Select(game.SurveyTick).ToArray();
            game.OnApplicationFocus(false);
            game.StartOrResume();
            for (var id = 0; id < PhotoAlbum.SpeciesCount; id++)
            {
                game.AdvanceScript(surveyTicks[id], id, true);
                if (id == 0)
                {
                    await capture.ShootAsync("02-course", $"Rust Fox, tick {game.Flow.Tick}");
                    game.OnApplicationFocus(false);
                    for (var extra = 1; extra <= 5; extra++)
                    {
                        game.AdvanceScript(surveyTicks[id] + extra * 10, id, true);
                    }
                }
            }

            game.AdvanceScript(game.CourseTicks);
            if (game.Flow.Screen != PhotoScreen.Selection)
            {
                throw new System.InvalidOperationException("写真選定へ進めませんでした。");
            }

            for (var id = 0; id < PhotoAlbum.SpeciesCount; id++)
            {
                if (game.Flow.Album.Selected(id) == null)
                {
                    throw new System.InvalidOperationException($"被写体 {id} の写真がありません。");
                }
            }

            var album = game.Flow.Album;
            if (album.Exposures != 10 || album.Photos.Count(photo => photo.Species == 0) != 6)
            {
                throw new System.InvalidOperationException("撮影10回とキツネの写真6枚が必要です。");
            }

            await capture.ShootAsync("03-album", "Horizontal contact sheet with six photos of the same subject");
            game.Submit();
            if (game.Flow.Screen != PhotoScreen.Result)
            {
                throw new System.InvalidOperationException("結果画面へ進めませんでした。");
            }

            capture.Record("albumTotal", game.Flow.Album.Total.ToString(CultureInfo.InvariantCulture));
            await capture.ShootAsync("04-results", "Five scores and the album total");
        }
    }
}
