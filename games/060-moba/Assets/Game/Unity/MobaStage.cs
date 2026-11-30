#nullable enable
using System;
using System.Collections.Generic;
using Game.App;
using Game.Core;
using IntGeometry;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// レーンの描画：地形の 1 枚絵、建物 6 つと体力の帯、英雄・ミニオン（置き場の使い回し）と体力の帯、弾、塔・遠隔の攻撃の光線、スキルの当たりの輪、
    /// 自分の英雄・標的・攻撃移動の射程の輪。部品は置き場の数だけ Prefab に用意し、実行時に作らない。
    /// 英雄・ミニオン・弾は直前の Tick の位置から今の位置へ <see cref="MobaFlow.Alpha"/> で補間する（撮影は Alpha = 1 で、その Tick の状態をそのまま描く）。
    /// </summary>
    public sealed class MobaStage : MonoBehaviour
    {
        public const int TerrainOrder = 0;
        public const int RangeOrder = 5;
        public const int StructureOrder = 10;
        public const int RingOrder = 15;
        public const int ActorOrder = 20;
        public const int ProjectileOrder = 25;
        public const int BeamOrder = 28;
        public const int BarOrder = 30;

        public const int StructureSlots = 6;
        public const int ActorSlots = 96;
        public const int ProjectileSlots = 8;
        public const int BeamSlots = 24;
        public const int HitSlots = 8;

        public const float ActorSpritePixels = 64f;
        public const float StructureSpritePixels = 128f;
        public const float RingPixels = 128f;

        /// <summary>地形の絵は半分の解像度で作って 2 倍で描く（PNG を小さく保つ）。</summary>
        public const float TerrainScale = 2f;

        /// <summary>絵を当たりの円より大きく描く倍率（当たりの大きさのままだと小さくて見分けにくい）。</summary>
        public const float VisualScale = 1.35f;

        public static readonly Color[] TeamColors = { new(0.30f, 0.62f, 1f, 1f), new(0.95f, 0.35f, 0.30f, 1f) };

        private static readonly Color Rubble = new(0.35f, 0.33f, 0.32f, 0.85f);
        private static readonly Color Mine = new(0.45f, 1f, 0.45f, 0.9f);
        private static readonly Color TargetColor = new(1f, 0.85f, 0.3f, 0.9f);
        private static readonly Color RangeColor = new(1f, 1f, 1f, 0.25f);
        private static readonly Color HitColor = new(1f, 0.95f, 0.6f, 0.95f);
        private static readonly Color ShieldColor = new(0.55f, 0.9f, 1f, 0.9f);

        [SerializeField] private SpriteRenderer? _terrain;
        [SerializeField] private SpriteRenderer[] _structures = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer[] _structureBars = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer[] _actors = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer[] _actorBars = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer[] _projectiles = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer[] _beams = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer[] _hits = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer? _heroRing;
        [SerializeField] private SpriteRenderer? _targetRing;
        [SerializeField] private SpriteRenderer? _rangeRing;

        /// <summary>英雄 [陣営 × 2 ＋ 種類]・ミニオン [陣営 × 2 ＋ 種類]・建物 [陣営 × 2 ＋（基地 0・塔 1）]。</summary>
        [SerializeField] private Sprite[] _heroSprites = Array.Empty<Sprite>();
        [SerializeField] private Sprite[] _minionSprites = Array.Empty<Sprite>();
        [SerializeField] private Sprite[] _structureSprites = Array.Empty<Sprite>();

        public IReadOnlyList<SpriteRenderer> ActorRenderers => _actors;

        public IReadOnlyList<SpriteRenderer> StructureRenderers => _structures;

        public IReadOnlyList<SpriteRenderer> ProjectileRenderers => _projectiles;

        public IReadOnlyList<SpriteRenderer> Beams => _beams;

        public SpriteRenderer HeroRing => _heroRing!;

        public SpriteRenderer RangeRing => _rangeRing!;

        /// <summary>描いた置き場ごとの番号（−1 は空き。テスト用）。</summary>
        public int[] DrawnActors { get; } = new int[ActorSlots];

        /// <summary>置き場が足りず描けなかった英雄・ミニオンの数（0 のはず）。</summary>
        public int Overflow { get; private set; }

        public Sprite HeroSprite(Team t, HeroKind k) => _heroSprites[((int)t * 2) + (int)k];

        public Sprite MinionSprite(Team t, MinionKind k) => _minionSprites[((int)t * 2) + (int)k];

        public Sprite StructureSprite(Team t, bool isBase) => _structureSprites[((int)t * 2) + (isBase ? 0 : 1)];

        /// <summary>建物の置き場の並び（試合の番号の順：基地・内塔・外塔を青 → 赤で）。</summary>
        public static (Team Team, ActorKind Kind) StructureSlot(int i) => ((Team)(i % 2), i < 2 ? ActorKind.Base : i < 4 ? ActorKind.InnerTower : ActorKind.OuterTower);

        public static Vec2i StructurePosition(int i)
        {
            var (t, k) = StructureSlot(i);
            return k == ActorKind.Base ? Lane.BasePosition(t) : k == ActorKind.InnerTower ? Lane.InnerTowerPosition(t) : Lane.OuterTowerPosition(t);
        }

        /// <summary>試合か、タイトルの飾りの試合（動かさない）を描く。</summary>
        public void Show(MobaFlow flow, Match title)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            if (title == null) { throw new ArgumentNullException(nameof(title)); }
            var match = flow.Match ?? title;
            var alpha = flow.Match == null ? 1f : flow.Alpha;
            ShowStructures(match);
            ShowActors(match, alpha);
            ShowProjectiles(match, alpha);
            ShowEvents(match, alpha);
            ShowRings(flow, match, alpha);
        }

        private void ShowStructures(Match match)
        {
            for (var i = 0; i < _structures.Length; i++)
            {
                var (t, k) = StructureSlot(i);
                var s = match.Structure(t, k);
                var r = _structures[i];
                var size = s.Radius * 2f * MobaLayout.Scale * VisualScale / StructureSpritePixels;
                r.transform.localScale = new Vector3(size, size, 1f);
                r.color = s.Down ? Rubble : match.Invulnerable(s) ? new Color(0.85f, 0.85f, 0.9f, 1f) : Color.white;
                var bar = _structureBars[i];
                if (s.Down)
                {
                    bar.enabled = false;
                    continue;
                }

                var radius = s.Radius * MobaLayout.Scale;
                Bar(bar, MobaLayout.World(s.Position) + new Vector3(0f, (radius * VisualScale) + 8f, 0f), radius * 2f, 6f, (float)s.Hp / s.MaxHp, TeamColors[(int)t]);
            }
        }

        private void ShowActors(Match match, float alpha)
        {
            var slot = 0;
            Overflow = 0;
            var actors = match.Actors;
            for (var i = 0; i < actors.Count; i++)
            {
                var a = actors[i];
                if (!(a.IsHero || a.IsMinion) || a.Down) { continue; }
                if (slot >= _actors.Length)
                {
                    Overflow++;
                    continue;
                }

                var r = _actors[slot];
                var bar = _actorBars[slot];
                DrawnActors[slot] = a.Id;
                slot++;
                r.enabled = true;
                r.sprite = a.IsHero ? HeroSprite(a.Team, a.HeroKind) : MinionSprite(a.Team, a.MinionKind);
                var at = MobaLayout.World(a.PreviousPosition, a.Position, alpha);
                r.transform.localPosition = at;
                var s = a.Radius * 2f * MobaLayout.Scale * VisualScale / ActorSpritePixels;
                var facing = (a.Position.X - a.PreviousPosition.X) * Lane.Forward(a.Team) < 0 ? -1f : 1f;
                r.transform.localScale = new Vector3(Lane.Forward(a.Team) * facing * s, s, 1f);
                r.color = a.Stunned(match.Tick) ? new Color(1f, 1f, 0.55f, 1f) : a.ActiveSlow(match.Tick) > 0 ? new Color(0.65f, 0.85f, 1f, 1f) : Color.white;
                var radius = a.Radius * MobaLayout.Scale;
                if (a.IsHero || a.Hp < a.MaxHp)
                {
                    Bar(bar, at + new Vector3(0f, (radius * VisualScale) + 6f, 0f), a.IsHero ? 64f : 40f, a.IsHero ? 6f : 4f, (float)a.Hp / a.MaxHp, TeamColors[(int)a.Team]);
                }
                else
                {
                    bar.enabled = false;
                }
            }

            for (var i = slot; i < _actors.Length; i++)
            {
                _actors[i].enabled = false;
                _actorBars[i].enabled = false;
                DrawnActors[i] = -1;
            }
        }

        private void ShowProjectiles(Match match, float alpha)
        {
            var ps = match.Projectiles;
            for (var i = 0; i < _projectiles.Length; i++)
            {
                var r = _projectiles[i];
                r.enabled = i < ps.Count;
                if (!r.enabled) { continue; }
                var p = ps[i];
                r.transform.localPosition = MobaLayout.World(p.PreviousPosition, p.Position, alpha);
                r.color = Color.Lerp(TeamColors[(int)p.Team], Color.white, 0.5f);
            }
        }

        /// <summary>直前の Tick の出来事：塔・遠隔・術士の通常攻撃の光線と、スキルの当たり。</summary>
        private void ShowEvents(Match match, float alpha)
        {
            var beam = 0;
            var hit = 0;
            var events = match.Events;
            for (var i = 0; i < events.Count; i++)
            {
                var e = events[i];
                if (e.Kind == GameEventKind.Attacked && beam < _beams.Length)
                {
                    var a = match.Find(e.Actor);
                    var t = match.Find(e.Other);
                    if (a == null || t == null) { continue; }
                    var ranged = a.IsTower || a.Kind == ActorKind.RangedMinion || (a.IsHero && a.HeroKind == HeroKind.Mage);
                    if (!ranged) { continue; }
                    var from = MobaLayout.World(a.PreviousPosition, a.Position, alpha);
                    var to = MobaLayout.World(t.PreviousPosition, t.Position, alpha);
                    Line(_beams[beam++], from, to, a.IsTower ? 6f : 3f, Color.Lerp(TeamColors[(int)a.Team], Color.white, a.IsTower ? 0.6f : 0.3f));
                }
                else if (e.Kind == GameEventKind.SkillHit && hit < _hits.Length)
                {
                    var t = match.Find(e.Other);
                    if (t == null) { continue; }
                    var r = _hits[hit++];
                    r.enabled = true;
                    r.color = HitColor;
                    r.transform.localPosition = MobaLayout.World(t.PreviousPosition, t.Position, alpha);
                    var s = t.Radius * 2f * MobaLayout.Scale * (VisualScale + 0.5f) / RingPixels;
                    r.transform.localScale = new Vector3(s, s, 1f);
                }
            }

            for (var i = beam; i < _beams.Length; i++) { _beams[i].enabled = false; }
            for (var i = hit; i < _hits.Length; i++) { _hits[i].enabled = false; }
        }

        private void ShowRings(MobaFlow flow, Match match, float alpha)
        {
            var heroRing = _heroRing!;
            var targetRing = _targetRing!;
            var rangeRing = _rangeRing!;
            heroRing.enabled = false;
            targetRing.enabled = false;
            rangeRing.enabled = false;
            if (flow.Match == null) { return; }
            var me = match.Hero(MobaFlow.Human);
            if (me == null || me.Down) { return; }
            var at = MobaLayout.World(me.PreviousPosition, me.Position, alpha);
            heroRing.enabled = true;
            heroRing.color = me.ActiveShield(match.Tick) > 0 ? ShieldColor : Mine;
            heroRing.transform.localPosition = at;
            var s = me.Radius * 2f * MobaLayout.Scale * (VisualScale + 0.3f) / RingPixels;
            heroRing.transform.localScale = new Vector3(s, s, 1f);

            var target = match.Find(me.Order == OrderKind.Attack ? me.OrderTarget : me.Target);
            if (target != null && target.Alive && !target.Down && target.Team != me.Team)
            {
                targetRing.enabled = true;
                targetRing.color = TargetColor;
                targetRing.transform.localPosition = MobaLayout.World(target.PreviousPosition, target.Position, alpha);
                var ts = target.Radius * 2f * MobaLayout.Scale * (VisualScale + 0.3f) / RingPixels;
                targetRing.transform.localScale = new Vector3(ts, ts, 1f);
            }

            if (flow.AttackMoveArmed)
            {
                rangeRing.enabled = true;
                rangeRing.color = RangeColor;
                rangeRing.transform.localPosition = at;
                var rs = (match.AttackRange(me) + me.Radius) * 2f * MobaLayout.Scale / RingPixels;
                rangeRing.transform.localScale = new Vector3(rs, rs, 1f);
            }
        }

        private static void Bar(SpriteRenderer bar, Vector3 center, float width, float height, float ratio, Color color)
        {
            ratio = Mathf.Clamp01(ratio);
            var w = Mathf.Max(1f, width * ratio);
            bar.enabled = true;
            bar.transform.localScale = new Vector3(w, height, 1f);
            bar.transform.localPosition = center + new Vector3((w - width) / 2f, 0f, 0f);
            bar.color = color;
        }

        private static void Line(SpriteRenderer r, Vector3 from, Vector3 to, float width, Color color)
        {
            var d = to - from;
            r.enabled = true;
            r.color = color;
            r.transform.localPosition = (from + to) / 2f;
            r.transform.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg);
            r.transform.localScale = new Vector3(Mathf.Max(1f, d.magnitude), width, 1f);
        }

        /// <summary>Prefab が地図と合うか（建物の置き場の数・位置・絵、部品の数と描画順）。合わなければ理由。</summary>
        public string? Mismatch()
        {
            if (_terrain == null || _terrain.sprite == null) { return "地形の絵がない"; }
            var terrainCenter = new Vector3(MobaLayout.LaneWidth / 2f, MobaLayout.LaneHeight / 2f, 0f);
            if ((_terrain.transform.localPosition - terrainCenter).sqrMagnitude > 0.01f) { return "地形の位置"; }
            if (_terrain.transform.localScale != new Vector3(TerrainScale, TerrainScale, 1f)) { return "地形の倍率"; }
            if (_terrain.sortingOrder != TerrainOrder) { return "地形の描画順"; }
            if (_structures.Length != StructureSlots || _structureBars.Length != StructureSlots) { return "建物の置き場の数"; }
            for (var i = 0; i < StructureSlots; i++)
            {
                var (t, k) = StructureSlot(i);
                var r = _structures[i];
                if (r == null || r.sprite != StructureSprite(t, k == ActorKind.Base)) { return $"建物 {i} の絵"; }
                if ((r.transform.localPosition - MobaLayout.World(StructurePosition(i))).sqrMagnitude > 0.01f) { return $"建物 {i} の位置 {r.transform.localPosition}"; }
                if (r.sortingOrder != StructureOrder) { return $"建物 {i} の描画順"; }
            }

            if (_actors.Length != ActorSlots || _actorBars.Length != ActorSlots) { return "英雄・ミニオンの置き場の数"; }
            if (_projectiles.Length != ProjectileSlots || _beams.Length != BeamSlots || _hits.Length != HitSlots) { return "弾・光線・当たりの置き場の数"; }
            if (_heroSprites.Length != 4 || _minionSprites.Length != 4 || _structureSprites.Length != 4) { return "絵の数"; }
            if (_heroRing == null || _targetRing == null || _rangeRing == null) { return "輪がない"; }
            foreach (var r in _actors)
            {
                if (r == null || r.sortingOrder != ActorOrder) { return "英雄・ミニオンの部品"; }
            }

            if (transform.position != Vector3.zero || transform.localScale != Vector3.one) { return "Stage の Transform は原点・等倍"; }
            return null;
        }
    }
}
