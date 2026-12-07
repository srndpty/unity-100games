using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    /// <summary>
    /// 製品の設定で遊べるかの検証（ビルド前と EditMode テスト）。Core の検証は負例のテストのために遊べない設定も通すので、ここで確かめる（061）：
    /// 検証のシードの全てで盤が作れ、操縦役が実際の Flow の経路（クリックの意図）で最適化後の案を組んで出発し、
    /// 照合が全て通り（<see cref="Dispatcher.Clean"/>）、全注文を届けて星 <see cref="MinStars"/> 以上で結果に着く（072）。
    /// </summary>
    public static class Playability
    {
        /// <summary>最適化後の案が取るべき星の数（局所探索が最適値から大きく外れる設定を拒否する）。</summary>
        public const int MinStars = 2;

        /// <summary>検証のシード（測定・調整に使ったシードとは分ける、071）。</summary>
        public static readonly IReadOnlyList<int> Seeds = Array.AsReadOnly(new[] { 7001, 7002, 7003, 7004, 7005, 7006, 7007, 7008, 7009, 7010, 7011, 7012 });

        /// <summary>1 試合のフレームの上限（再生を含む）。</summary>
        public const int MaxFrames = 20000;

        public static IReadOnlyList<string> Check(RoutingConfig config) => Check(config, Seeds);

        public static IReadOnlyList<string> Check(RoutingConfig config, IReadOnlyList<int> seeds)
        {
            var errors = new List<string>();
            foreach (var seed in seeds)
            {
                var error = Play(config, seed);
                if (error != null) { errors.Add($"シード {seed}：{error}"); }
            }

            return errors;
        }

        /// <summary>1 試合を操縦役で通す。問題がなければ null。</summary>
        public static string? Play(RoutingConfig config, int seed)
        {
            RoutingFlow flow;
            try
            {
                flow = new RoutingFlow(config, seed);
                flow.StartRound(seed);
            }
            catch (InvalidOperationException e)
            {
                return e.Message;
            }

            var pilot = new Dispatcher(flow);
            for (var frame = 0; frame < MaxFrames && flow.Screen != FlowScreen.Result; frame++)
            {
                pilot.Step();
                flow.Advance(1.0 / FlowSettings.TickRate);
            }

            pilot.Finish();
            if (flow.Screen != FlowScreen.Result) { return $"{MaxFrames} フレームで結果に着かない（{flow.Screen}）"; }
            if (!pilot.Clean) { return "操縦役の照合：" + string.Join(" / ", pilot.Failures); }
            var round = flow.Round!;
            if (flow.Playback!.DeliveredCount != round.Orders.Count) { return $"届けた数 {flow.Playback.DeliveredCount} が注文数 {round.Orders.Count} と違う"; }
            if (flow.TotalOf(ShownPlan.Human) != flow.TotalOf(ShownPlan.Optimized)) { return "組んだ案の総距離が最適化後と違う"; }
            var grade = flow.HumanGrade!.Value;
            if (grade.Stars < MinStars) { return $"最適化後の案が星 {grade.Stars}（最適値との差 {Texts.Over(grade)}）"; }
            return null;
        }
    }
}
