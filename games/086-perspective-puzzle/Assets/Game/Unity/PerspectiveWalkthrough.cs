using System;
using System.Collections.Generic;
using Game.App;
using Game.Core;

namespace Game.Unity
{
    /// <summary>撮影の台本：操縦役で全区画を進め、決めた場面で止まって名前を返す。</summary>
    internal sealed class PerspectiveWalkthrough
    {
        /// <summary>
        /// （撮影名、区画、手順、構えた瞬間か、見る先）。手順の始めの Tick、または離す直前の Tick で止まる。
        /// 見る先があれば視点だけを向けて撮る（次の Tick に操縦役が向きを決め直すので、進行は変わらない）。
        /// </summary>
        internal static readonly (string Name, int Room, string Step, bool Aiming, Vec3i? Look)[] Shots =
        {
            ("02-climb-aim", 0, "踏み台を段の前へ", true, null),
            ("03-climb-step", 0, "段に登る", false, null),
            ("04-window-aim", 1, "小窓越しに受け皿へ", true, null),
            ("05-weight-aim", 2, "大きくして受け皿へ", true, null),
            ("06-weight-door", 2, "箱の横を通る", false, Vec3i.Meters(0, 1.2, 16)),
            ("07-bridge", 3, "箱の奥の端へ", false, Vec3i.Meters(1.5, -1.6, RoomCatalog.PitFarZ)),
            ("08-finale", 4, "段に登る", false, null),
        };

        /// <summary>1 区画の操縦にかかる Tick の上限。</summary>
        private const int TickLimit = 40000;

        private readonly PerspectiveGame game;

        public PerspectiveWalkthrough(PerspectiveGame game) => this.game = game;

        public RoutePilot Pilot { get; private set; }

        /// <summary>試合を始め、場面ごとに名前を返す。最後に結果の画面で "09-result" を返す。</summary>
        public IEnumerable<string> Run()
        {
            var flow = game.Flow;
            game.Manual = true;
            if (!flow.Start(0))
            {
                throw new InvalidOperationException("撮影の試合を始められません。");
            }

            Pilot = new(flow);
            game.Render();
            yield return "01-intro";
            var next = 0;
            var ticks = 0;
            while (flow.Screen != PerspectiveScreen.Result)
            {
                if (next < Shots.Length && flow.Screen == PerspectiveScreen.Playing &&
                    flow.RoomIndex == Shots[next].Room && Pilot.CurrentStep == Shots[next].Step &&
                    Pilot.Aiming == Shots[next].Aiming)
                {
                    if (Shots[next].Look.HasValue)
                    {
                        Pilot.LookAt(Shots[next].Look.Value);
                    }

                    game.Render();
                    yield return Shots[next++].Name;
                }

                if (++ticks > TickLimit || !Pilot.Step() || Pilot.Failures.Count > 0)
                {
                    throw new InvalidOperationException("撮影の操縦が止まりました：" + string.Join(" / ", Pilot.Failures));
                }
            }

            Pilot.Finish();
            if (next != Shots.Length || !Pilot.Clean)
            {
                throw new InvalidOperationException($"撮影の場面が {next} / {Shots.Length} 枚しか撮れませんでした。");
            }

            game.Render();
            yield return "09-result";
        }
    }
}
