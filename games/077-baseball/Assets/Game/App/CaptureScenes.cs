using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    /// <summary>撮影の場面の 1 つ：番号付きの名前、説明、成り立つ条件。</summary>
    public sealed class CaptureScene
    {
        public CaptureScene(string name, string note, Func<BallFlow, bool> when)
        {
            Name = name;
            Note = note;
            When = when;
        }

        public string Name { get; }

        public string Note { get; }

        public Func<BallFlow, bool> When { get; }
    }

    /// <summary>
    /// <c>dev capture 077</c> の試合中の場面（撮影台本と App テストで共有する）。試合のシード <see cref="MatchSeed"/> で、人の席を操縦役が遊ぶ通しの中で、
    /// 条件が成り立った最初の Tick に撮る。条件は場面ごとに別の状態（状態の種類と状態の Tick）なので、2 つの場面が同じ Tick にならない（075）。
    /// </summary>
    public static class CaptureScenes
    {
        public const int MatchSeed = 7712;

        /// <summary>撮影の通しの Tick の上限。</summary>
        public const int MaxTicks = 60 * 60 * 40;

        public static IReadOnlyList<CaptureScene> InPlay { get; } = Array.AsReadOnly(new[]
        {
            new CaptureScene("03_batting", "あなたの打席：球が来る間にミートカーソル（黄の円）を動かす", f => f.HumanBats && f.Game!.Phase == BallPhase.InFlight && f.Game.PhaseTick == 16),
            new CaptureScene("04_pitch_select", "あなたの投球：球種（右の欄）とコース（橙の印・5×5）を選ぶ", f => f.CanStartPitch && f.Game!.PhaseTick == 4),
            new CaptureScene("05_gauge", "リリースのゲージ：満ちたところで離すとぶれない", f => f.CanRelease && f.Game!.PhaseTick == f.Game.Config.GaugeRiseTicks - 3),
            new CaptureScene("06_strikeout", "三振（打球は出ず、カウントだけでアウト）", f => Result(f, PlateResult.Strikeout)),
            new CaptureScene("07_grounder", "ゴロ：内野手が捕って一塁へ投げる", f => Fielding(f, PlayKind.GroundOut, 0)),
            new CaptureScene("08_fly", "フライ：外野手が落下点で捕る（走者は動かない）", f => Fielding(f, PlayKind.Caught, 0) && f.Game!.Play!.Ball.Kind == BattedKind.Fly),
            new CaptureScene("09_hit", "安打：走者は前から順に進み、追い越さない", f => Fielding(f, PlayKind.Hit, 25) && f.Game!.Play!.Runners.Count >= 2),
            new CaptureScene("10_homerun", "本塁打：柵を越える", f => f.Game!.Phase == BallPhase.InPlay && f.Game.Play!.Kind == PlayKind.HomeRun && NearFence(f)),
            new CaptureScene("11_change", "3 アウトで攻守交代", f => f.Game!.Phase == BallPhase.Change && f.Game.PhaseTick == 20),
        });

        /// <summary>今の Tick に成り立つ場面（なければ null）。</summary>
        public static CaptureScene? Match(BallFlow flow, ISet<string> shot)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            if (shot == null) { throw new ArgumentNullException(nameof(shot)); }
            if (flow.Screen != FlowScreen.Playing || flow.Game == null || flow.Game.IsFinished) { return null; }
            foreach (var scene in InPlay)
            {
                if (!shot.Contains(scene.Name) && scene.When(flow)) { return scene; }
            }

            return null;
        }

        /// <summary>打球が柵の手前 5 m より遠くにある（本塁打が柵を越える直前）。</summary>
        private static bool NearFence(BallFlow f)
        {
            var (ground, _) = f.Game!.Play!.BallAt(f.Game.PhaseTick);
            long reach = FieldLayout.FenceDistance - 5000;
            return ((long)ground.X * ground.X) + ((long)ground.Y * ground.Y) >= reach * reach;
        }

        private static bool Result(BallFlow f, PlateResult result) => f.Game!.Phase == BallPhase.PlateResult && f.Game.PhaseTick == 5 && f.Game.LastResult == result;

        private static bool Fielding(BallFlow f, PlayKind kind, int after)
        {
            var game = f.Game!;
            return game.Phase == BallPhase.InPlay && game.Play!.Kind == kind && game.Play.Fielder != null && game.PhaseTick == game.Play.FieldTick + after;
        }
    }
}
