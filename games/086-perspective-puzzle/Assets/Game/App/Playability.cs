using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    /// <summary>製品の設定で遊べるかの検証：操縦役が Flow を通して全区画を完走し、操作の照合がすべて済む。</summary>
    public static class Playability
    {
        /// <summary>完走までの Tick の上限（既定の設定では約 4,000 Tick）。</summary>
        public const int TickLimit = 40000;

        /// <summary>問題の一覧を返す（空なら遊べる）。</summary>
        public static IReadOnlyList<string> Check(PerspectiveConfig config)
        {
            if (config == null)
            {
                throw new ArgumentNullException(nameof(config));
            }

            var errors = config.Validate();
            if (errors.Count > 0)
            {
                return errors;
            }

            PerspectiveFlow flow = new(config);
            RoutePilot pilot = new(flow);
            flow.Start(0);
            for (var i = 0; i < TickLimit && flow.Screen != PerspectiveScreen.Result; i++)
            {
                pilot.Step();
                if (flow.Screen == PerspectiveScreen.RoomFailed)
                {
                    pilot.Fail("区画に失敗した");
                    break;
                }
            }

            pilot.Finish();
            List<string> problems = new(pilot.Failures);
            if (flow.Screen != PerspectiveScreen.Result)
            {
                problems.Add($"区画 {flow.RoomIndex + 1} で止まり、結果に届かなかった");
            }

            return problems;
        }
    }
}
