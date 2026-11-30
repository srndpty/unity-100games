#nullable enable
using System;
using Game.App;
using Game.Core;
using Game.Unity.Evidence;
using IntGeometry;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// <c>dev capture 060</c> の撮影台本。シードは <see cref="EvidenceCapture.Seed"/> に固定し、実時間では進めず Tick で進めるので、毎回同じ画像になる。
    /// 人間の英雄（術士）は操縦役（<see cref="Pilot"/>：CPU と同じ判断を右クリック・キー・強化の画面のボタンの意図に変える）が動かす。
    /// 操縦役は倒れないように退くので、倒れて復活を待つ場面は、台本が一度だけ敵の塔へ右クリックで突っ込ませて撮る。
    /// </summary>
    public sealed class MobaCaptureScenario : MonoBehaviour, ICaptureScenario
    {
        public const int MaxTicks = 24_000;
        public const HeroKind Hero = HeroKind.Mage;

        /// <summary>この Tick を過ぎたら、塔へ突っ込ませて倒れる場面を撮る。</summary>
        public const int DiveAfter = 2_400;

        public async Awaitable RunAsync(CaptureContext capture)
        {
            if (capture == null) { throw new ArgumentNullException(nameof(capture)); }
            var game = FindAnyObjectByType<MobaGame>();
            if (game == null) { throw new InvalidOperationException("MobaGame がありません。"); }
            await capture.WaitUntilAsync(() => game.Hud != null, 10f);
            game.Reinitialize(EvidenceCapture.Seed);
            var flow = game.Flow;
            var pilot = new Pilot(CpuSettings.Sharp());
            capture.Record("pilot", $"人間の英雄（{MobaHud.HeroName(Hero)}）は操縦役（CPU と同じ判断を右クリック・キー・強化の画面のボタンの意図に変える）。{DiveAfter} Tick の後に一度だけ台本が敵の塔へ突っ込ませる");

            async Awaitable Shoot(string name, string note)
            {
                game.Render();
                await Awaitable.NextFrameAsync();
                game.Render();
                var m = flow.Match;
                var state = m == null ? "" : $" (tick={m.Tick}, hash=0x{m.Hash():X8})";
                await capture.ShootAsync(name, note + state);
            }

            await Shoot("01_title", "タイトル");
            flow.Press(InputButton.Down);
            flow.Press(InputButton.Confirm);
            flow.StepTicks(1);
            await Shoot("02_howto", "遊び方");
            flow.Press(InputButton.Cancel);
            flow.StepTicks(1);
            flow.Ui(UiAction.Menu, MobaFlow.TitleStart);
            flow.StepTicks(1);
            flow.Press(InputButton.Down);
            flow.StepTicks(1);
            if (flow.Screen != FlowScreen.HeroSelect || flow.MenuCursor != (int)Hero) { throw new InvalidOperationException("英雄選びに着きません"); }
            await Shoot("03_select", "英雄選び（CPU はもう一方）");
            flow.Press(InputButton.Confirm);
            flow.StepTicks(1);
            if (!flow.IsPlaying) { throw new InvalidOperationException("対戦が始まりません"); }
            await Shoot("04_start", "開始（泉の英雄と両陣営の塔・基地）");

            bool clash = false, skill = false, tower = false, shop = false, dead = false, diving = false;
            var skills = flow.Cues.Skill;
            for (var i = 0; i < MaxTicks && flow.Screen == FlowScreen.Playing; i++)
            {
                var m = flow.Match!;
                var me = m.Hero(MobaFlow.Human)!;
                if (!dead && m.Tick >= DiveAfter && me.Alive && !diving && !m.InFountain(me)) { diving = true; }
                if (diving && !dead)
                {
                    // 倒れるまで、残っている最も手前の敵の塔を右クリックし続ける（操縦役は止める）。
                    var target = FrontTower(m);
                    if (target != null && me.OrderTarget != target.Id) { flow.Enqueue(Intent.Right(target.Position, flow.Version)); }
                }
                else
                {
                    pilot.Act(flow);
                }

                flow.StepTicks(1);
                if (flow.Screen != FlowScreen.Playing) { break; }

                if (!clash && LaneClash(m, me))
                {
                    clash = true;
                    await Shoot("05_lane", "レーンの交戦（ミニオンの波がぶつかる。英雄は後ろでとどめを狙う）");
                }

                if (clash && !skill && flow.Cues.Skill > skills && (m.Projectiles.Count > 0 || HasEvent(m, GameEventKind.SkillHit)))
                {
                    skill = true;
                    await Shoot("06_skill", "スキル（光弾・凍土。Q/W/E の枠に待ち時間）");
                }

                if (!tower && TowerShotInView(m, me))
                {
                    tower = true;
                    await Shoot("07_tower", "塔の攻撃（ミニオンを先に撃つ）");
                }

                if (!shop && !diving && me.Alive && m.InFountain(me) && me.Gold >= m.Rules.UpgradePrice(0))
                {
                    flow.Press(InputButton.Shop);
                    flow.FlushIntents();
                    if (flow.ShopOpen)
                    {
                        shop = true;
                        await Shoot("08_shop", "強化の画面（泉でだけ開く。開いている間も試合は進む）");
                        flow.Press(InputButton.Shop);
                        flow.FlushIntents();
                    }
                }

                if (diving && !dead && me.Down)
                {
                    dead = true;
                    diving = false;
                    flow.StepTicks(20);
                    await Shoot("09_dead", "倒された（泉での復活を待つ。賞金と経験値は 1 回だけ）");
                }
            }

            if (flow.Screen != FlowScreen.Result) { throw new InvalidOperationException("結果の画面に着きません"); }
            if (!clash || !skill || !tower || !shop || !dead) { throw new InvalidOperationException($"撮れていない場面があります（交戦 {clash}・スキル {skill}・塔 {tower}・強化 {shop}・倒れる {dead}）"); }
            await Shoot("10_result", "結果");
        }

        private static Actor? FrontTower(Match m)
        {
            foreach (var kind in new[] { ActorKind.OuterTower, ActorKind.InnerTower, ActorKind.Base })
            {
                var t = m.Structure(MobaFlow.Computer, kind);
                if (m.Targetable(t, MobaFlow.Human)) { return t; }
            }

            return null;
        }

        private static bool HasEvent(Match m, GameEventKind kind)
        {
            foreach (var e in m.Events)
            {
                if (e.Kind == kind) { return true; }
            }

            return false;
        }

        /// <summary>英雄の近く（6 マス）で両陣営のミニオンが攻撃し合っている。</summary>
        private static bool LaneClash(Match m, Actor me)
        {
            if (me.Down) { return false; }
            var blue = 0;
            var red = 0;
            foreach (var a in m.Actors)
            {
                if (!a.IsMinion || a.MinionState != MinionState.Engage || !Lane.Within(a.Position, me.Position, 6 * Lane.Cell)) { continue; }
                if (a.Team == Team.Blue) { blue++; }
                else { red++; }
            }

            return blue >= 2 && red >= 2;
        }

        /// <summary>英雄の近く（10 マス）の塔がこの Tick にミニオンを撃った。</summary>
        private static bool TowerShotInView(Match m, Actor me)
        {
            if (me.Down) { return false; }
            foreach (var e in m.Events)
            {
                if (e.Kind != GameEventKind.Attacked) { continue; }
                var a = m.Find(e.Actor);
                var t = m.Find(e.Other);
                if (a != null && a.IsTower && t != null && t.IsMinion && Lane.Within(a.Position, me.Position, 10 * Lane.Cell)) { return true; }
            }

            return false;
        }
    }
}
