using System.Collections.Generic;
using Game.Core;
using TileMotion;

namespace Game.App.Tests
{
    internal static class AppKit
    {
        /// <summary>柱のある 1 部屋。開始 (1,1)、通用口 (5,1)。敵も品もない。</summary>
        public static Mansion Corridor()
        {
            var rows = new[]
            {
                "#######",
                "#.....#",
                "#.##..#",
                "#S...E#",
                "#######",
            };
            return Mansion.Parse(rows, new List<(string, Cell)> { ("廊下", new Cell(1, 1)) }, new List<EnemyPlan>(), Mansion.AmmoPerBox);
        }

        /// <summary>タイトルから時刻 0 に試合を始めた Flow。</summary>
        public static HorrorFlow Playing(System.Func<Mansion> createMansion)
        {
            var flow = new HorrorFlow(new HorrorConfig(), 1, createMansion);
            flow.Apply(Intent.Of(IntentKind.Submit, 0));
            flow.Apply(Intent.Of(IntentKind.Submit, 0));
            return flow;
        }

        /// <summary>1 フレームに 1 Tick ずつ、時刻 origin から数えて tick Tick 目の区間の中ほどまで進める。</summary>
        public static void Frames(HorrorFlow flow, double origin, int tick)
        {
            for (var k = 1; k <= tick; k++) { flow.Advance(origin + ((k + 0.5) / Units.TickRate)); }
        }

        /// <summary>本番の洋館を操縦役に最後まで遊ばせる（Flow を通さず、試合を直接進める。測定用）。</summary>
        public static (MansionRun Run, Survivor Pilot) Play(HorrorConfig config, SurvivorStyle style, int seed)
        {
            var run = new MansionRun(config, Mansion.Manor(), seed);
            var pilot = new Survivor(style, config, seed);
            while (!run.IsOver) { run.Tick(pilot.InputFor(run.View)); }
            return (run, pilot);
        }
    }
}
