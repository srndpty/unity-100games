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
    /// 面の描画：地形の 1 枚絵、資源のマス、建物と体力の帯、ユニット・選択の輪・体力の帯、箱選択の枠、配置の影。
    /// 部品は置き場の数だけ Prefab に用意して使い回す（実行時に作らない）。ユニットは直前の Tick の位置から今の位置へ <see cref="RtsFlow.Alpha"/> で補間する
    /// （撮影は Alpha = 1 で、その Tick の状態をそのまま描く）。毎フレーム描き直すが、割り当てはしない。
    /// </summary>
    public sealed class RtsStage : MonoBehaviour
    {
        public const int TerrainOrder = 0;
        public const int NodeOrder = 5;
        public const int BuildingOrder = 10;
        public const int RingOrder = 15;
        public const int UnitOrder = 20;
        public const int BarOrder = 30;
        public const int OverlayOrder = 40;

        public const int BuildingSlots = 40;
        public const int UnitSlots = 200;
        public const int RingSlots = 100;

        public const float UnitSpritePixels = 32f;

        public static readonly Color[] SideColors = { new(0.30f, 0.62f, 1f, 1f), new(0.95f, 0.35f, 0.30f, 1f) };

        private static readonly Color FoundationTint = new(1f, 1f, 1f, 0.55f);
        private static readonly Color BoxColor = new(0.55f, 1f, 0.55f, 0.22f);
        private static readonly Color GhostOk = new(0.55f, 1f, 0.55f, 0.6f);
        private static readonly Color GhostBad = new(1f, 0.35f, 0.3f, 0.6f);
        private static readonly Color Mine = new(0.45f, 1f, 0.45f, 1f);
        private static readonly Color Foe = new(1f, 0.4f, 0.35f, 1f);

        [SerializeField] private SpriteRenderer? _terrain;
        [SerializeField] private SpriteRenderer[] _nodes = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer[] _buildings = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer[] _buildingBars = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer[] _units = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer[] _unitBars = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer[] _rings = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer? _box;
        [SerializeField] private SpriteRenderer? _ghost;
        [SerializeField] private Sprite[] _unitSprites = Array.Empty<Sprite>();
        [SerializeField] private Sprite[] _buildingSprites = Array.Empty<Sprite>();

        public IReadOnlyList<SpriteRenderer> NodeRenderers => _nodes;

        public IReadOnlyList<SpriteRenderer> BuildingRenderers => _buildings;

        public IReadOnlyList<SpriteRenderer> UnitRenderers => _units;

        public IReadOnlyList<SpriteRenderer> Rings => _rings;

        public IReadOnlyList<SpriteRenderer> UnitBars => _unitBars;

        public SpriteRenderer Box => _box!;

        public SpriteRenderer Ghost => _ghost!;

        /// <summary>描いた置き場ごとのユニットの ID（−1 は空き。テスト用）。</summary>
        public int[] DrawnUnits { get; } = new int[UnitSlots];

        /// <summary>置き場が足りず描けなかったユニットの数（0 のはず）。</summary>
        public int Overflow { get; private set; }

        public Sprite UnitSprite(int side, UnitKind kind) => _unitSprites[(side * 4) + (int)kind];

        public Sprite BuildingSprite(int side, BuildingKind kind) => _buildingSprites[(side * 3) + (int)kind];

        /// <summary>ユニットの絵の大きさ（半径に合わせる）。</summary>
        public static float UnitScale(GameRules rules, UnitKind kind) => rules.Radius(kind) * 2f * RtsLayout.Scale * VisualScale / UnitSpritePixels;

        /// <summary>絵を当たりの円より大きく描く倍率（1 マス 36 ピクセルでは当たりの大きさのままだと小さすぎて見分けにくい）。</summary>
        public const float VisualScale = 1.6f;

        /// <summary>試合か、タイトルの飾りの面（動かさない試合）を描く。<paramref name="hover"/> はマウスの下の点（無ければ null）。</summary>
        public void Show(RtsFlow flow, Match title, Vec2i? hover)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            if (title == null) { throw new ArgumentNullException(nameof(title)); }
            var match = flow.Match ?? title;
            var alpha = flow.Match == null ? 1f : flow.Alpha;
            ShowNodes(match);
            ShowBuildings(match, flow);
            ShowUnits(match, flow, alpha);
            ShowOverlay(match, flow, hover);
        }

        /// <summary>資源の置き場は遊ぶ面（<see cref="MapData.Default"/>）の位置にあるので、ほかの面（テストの場面）では描かない。</summary>
        private void ShowNodes(Match match)
        {
            var map = match.Map;
            for (var i = 0; i < _nodes.Length; i++)
            {
                if (!ReferenceEquals(map, MapData.Default))
                {
                    _nodes[i].enabled = false;
                    continue;
                }

                var (x, y, _) = map.Resources[i];
                var id = match.Grid.Occupant(x, y);
                _nodes[i].enabled = id >= 0 && match.NodeById(id) != null;
            }
        }

        private void ShowBuildings(Match match, RtsFlow flow)
        {
            var bs = match.Buildings;
            for (var i = 0; i < _buildings.Length; i++)
            {
                var r = _buildings[i];
                var bar = _buildingBars[i];
                r.enabled = i < bs.Count;
                bar.enabled = false;
                if (!r.enabled) { continue; }
                var b = bs[i];
                r.sprite = BuildingSprite(b.Side, b.Kind);
                r.transform.localPosition = RtsLayout.Center(b.Rect);
                var selected = b.Id == flow.SelectedBuilding || b.Id == flow.Inspected;
                r.color = !b.Complete ? FoundationTint : selected ? new Color(1.15f, 1.15f, 1.15f, 1f) : Color.white;
                var max = match.Rules.MaxHp(b.Kind);
                var ratio = b.Complete ? (float)b.Hp / max : (float)b.Progress / match.Rules.BuildTicks(b.Kind);
                if (b.Complete && b.Hp >= max && !selected) { continue; }
                Bar(bar, RtsLayout.Center(b.Rect) + new Vector3(0f, (b.Rect.Height * RtsLayout.CellPixels / 2f) - 4f, 0f), b.Rect.Width * RtsLayout.CellPixels * 0.8f, ratio, b.Complete ? (Color?)null : new Color(1f, 0.85f, 0.35f, 1f));
            }
        }

        private void ShowUnits(Match match, RtsFlow flow, float alpha)
        {
            var us = match.Units;
            Overflow = Math.Max(0, us.Count - _units.Length);
            var ring = 0;
            for (var i = 0; i < _units.Length; i++)
            {
                var r = _units[i];
                var bar = _unitBars[i];
                r.enabled = i < us.Count;
                bar.enabled = false;
                DrawnUnits[i] = r.enabled ? us[i].Id : -1;
                if (!r.enabled) { continue; }
                var u = us[i];
                var at = RtsLayout.World(u.PreviousPosition, u.Position, alpha);
                r.sprite = UnitSprite(u.Side, u.Kind);
                r.transform.localPosition = at;
                var s = UnitScale(match.Rules, u.Kind);
                r.transform.localScale = new Vector3(u.Facing.X < 0 ? -s : s, s, 1f);
                var max = match.Rules.MaxHp(u.Kind);
                var radius = match.Rules.Radius(u.Kind) * RtsLayout.Scale;
                if (u.Hp < max) { Bar(bar, at + new Vector3(0f, (radius * VisualScale) + 3f, 0f), Mathf.Max(14f, radius * 2f * VisualScale), (float)u.Hp / max, null); }
                var chosen = u.Id == flow.Inspected || (u.Side == RtsFlow.Human && Contains(flow.Selected, u.Id));
                if (!chosen || ring >= _rings.Length) { continue; }
                var g = _rings[ring++];
                g.enabled = true;
                g.color = u.Side == RtsFlow.Human ? Mine : Foe;
                g.transform.localPosition = at;
                var gs = radius * 2f * (VisualScale + 0.35f) / UnitSpritePixels;
                g.transform.localScale = new Vector3(gs, gs, 1f);
            }

            for (var i = ring; i < _rings.Length; i++) { _rings[i].enabled = false; }
        }

        private static bool Contains(IReadOnlyList<int> list, int id)
        {
            for (var i = 0; i < list.Count; i++)
            {
                if (list[i] == id) { return true; }
            }

            return false;
        }

        private static void Bar(SpriteRenderer bar, Vector3 center, float width, float ratio, Color? color)
        {
            ratio = Mathf.Clamp01(ratio);
            var w = Mathf.Max(1f, width * ratio);
            bar.enabled = true;
            bar.transform.localScale = new Vector3(w, 3f, 1f);
            bar.transform.localPosition = center + new Vector3((w - width) / 2f, 0f, 0f);
            bar.color = color ?? Color.Lerp(new Color(0.95f, 0.25f, 0.2f), new Color(0.35f, 0.9f, 0.35f), ratio);
        }

        private void ShowOverlay(Match match, RtsFlow flow, Vec2i? hover)
        {
            var box = _box!;
            var ghost = _ghost!;
            box.enabled = false;
            ghost.enabled = false;
            if (flow.Match == null || flow.Screen != FlowScreen.Playing || hover is not { } h) { return; }
            if (flow.DragStart is { } start)
            {
                var a = RtsLayout.World(start);
                var b = RtsLayout.World(h);
                box.enabled = true;
                box.color = BoxColor;
                box.transform.localPosition = (a + b) / 2f;
                box.transform.localScale = new Vector3(Mathf.Max(1f, Mathf.Abs(b.x - a.x)), Mathf.Max(1f, Mathf.Abs(b.y - a.y)), 1f);
            }

            if (flow.Mode == PointerMode.Place)
            {
                var kind = flow.PlaceKind;
                var (x, y) = flow.PlaceCell(h, kind);
                var size = match.Rules.Size(kind);
                ghost.enabled = true;
                ghost.sprite = BuildingSprite(RtsFlow.Human, kind);
                ghost.transform.localPosition = RtsLayout.Center(new CellRect(x, y, size, size));
                ghost.color = match.CheckSite(RtsFlow.Human, kind, x, y) == Rejection.None ? GhostOk : GhostBad;
            }
        }

        /// <summary>Prefab が地図と合うか（資源の置き場の数・位置・種類、部品の数と順序）。合わなければ理由。</summary>
        public string? Mismatch()
        {
            var map = MapData.Default;
            if (_terrain == null || _terrain.sprite == null) { return "地形の絵がない"; }
            if (_nodes.Length != map.Resources.Count) { return $"資源の置き場 {_nodes.Length} が地図の {map.Resources.Count} と違う"; }
            for (var i = 0; i < _nodes.Length; i++)
            {
                var (x, y, kind) = map.Resources[i];
                var r = _nodes[i];
                if (r == null || r.sprite == null) { return $"資源 {i} の絵がない"; }
                var expected = RtsLayout.Center(new CellRect(x, y, 1, 1));
                if ((r.transform.localPosition - expected).sqrMagnitude > 0.01f) { return $"資源 {i} の位置 {r.transform.localPosition} が ({x}, {y}) と違う"; }
                if (!r.sprite.name.StartsWith(kind == ResourceKind.Ore ? "Ore" : "Wood", StringComparison.Ordinal)) { return $"資源 {i} の絵 {r.sprite.name} が {kind} と違う"; }
                if (r.sortingOrder != NodeOrder) { return $"資源 {i} の描画順"; }
            }

            if (_buildings.Length != BuildingSlots || _buildingBars.Length != BuildingSlots) { return "建物の置き場の数"; }
            if (_units.Length != UnitSlots || _unitBars.Length != UnitSlots) { return "ユニットの置き場の数"; }
            if (_rings.Length != RingSlots) { return "輪の置き場の数"; }
            if (_unitSprites.Length != 8 || _buildingSprites.Length != 6) { return "絵の数"; }
            if (_box == null || _ghost == null) { return "枠と影がない"; }
            foreach (var r in _units)
            {
                if (r == null || r.sortingOrder != UnitOrder) { return "ユニットの部品"; }
            }

            foreach (var r in _buildings)
            {
                if (r == null || r.sortingOrder != BuildingOrder) { return "建物の部品"; }
            }

            var terrainCenter = new Vector3(RtsLayout.MapLeft + (RtsLayout.MapWidth / 2f), RtsLayout.MapBottom + (RtsLayout.MapHeight / 2f), 0f);
            if ((_terrain.transform.localPosition - terrainCenter).sqrMagnitude > 0.01f) { return "地形の位置"; }
            if (transform.position != Vector3.zero || transform.localScale != Vector3.one) { return "Stage の Transform は原点・等倍"; }
            return null;
        }
    }
}
