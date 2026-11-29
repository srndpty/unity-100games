#nullable enable
using System;
using System.Collections.Generic;
using Game.App;
using Game.Core;
using UnityEngine;
using Terrain = Game.Core.Terrain;

namespace Game.Unity
{
    /// <summary>
    /// 盤の描画：マスごとの地形（霧）と強調、遺跡・都市・部隊・体力の帯の置き場。描くのは人間に見えている物（<see cref="CivView"/>）だけ。
    /// 部品の数を抑えるため、地形と霧は 1 つの部品で描き分け（056 の Prefab の大きさの知見）、都市・部隊は置き場の数だけ用意して使い回す。
    /// 盤は <see cref="MatchFlow.Changes"/> が替わったときだけ作り直す。
    /// </summary>
    public sealed class HexStage : MonoBehaviour
    {
        public const int TileOrder = 0;
        public const int HighlightOrder = 5;
        public const int RuinOrder = 8;
        public const int CityOrder = 10;
        public const int UnitOrder = 20;
        public const int BarOrder = 25;

        public const int RuinSlots = 8;
        public const int CitySlots = 16;
        public const int UnitSlots = 48;

        public static readonly Color Reach = new(0.35f, 0.75f, 1f, 1f);
        public static readonly Color Target = new(1f, 0.35f, 0.30f, 1f);
        public static readonly Color Chosen = new(1f, 0.88f, 0.30f, 1f);
        public static readonly Color Worked = new(0.55f, 1f, 0.45f, 1f);
        public static readonly Color Remembered = new(0.55f, 0.55f, 0.6f, 1f);

        [SerializeField] private SpriteRenderer[] _tiles = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer[] _highlights = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer[] _ruins = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer[] _cities = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer[] _units = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer[] _bars = Array.Empty<SpriteRenderer>();
        [SerializeField] private Sprite[] _terrainSprites = Array.Empty<Sprite>();
        [SerializeField] private Sprite? _fog;
        [SerializeField] private Sprite[] _unitSprites = Array.Empty<Sprite>();
        [SerializeField] private Sprite[] _citySprites = Array.Empty<Sprite>();

        private int _drawnChanges = -1;
        private int _drawnSerial = -1;
        private FlowScreen _drawnScreen = (FlowScreen)(-1);

        public IReadOnlyList<SpriteRenderer> Tiles => _tiles;

        public IReadOnlyList<SpriteRenderer> Highlights => _highlights;

        public IReadOnlyList<SpriteRenderer> Ruins => _ruins;

        public IReadOnlyList<SpriteRenderer> CityRenderers => _cities;

        public IReadOnlyList<SpriteRenderer> UnitRenderers => _units;

        public IReadOnlyList<SpriteRenderer> Bars => _bars;

        /// <summary>描いた部隊の置き場ごとの部隊の番号（−1 は空き。テスト用）。</summary>
        public int[] DrawnUnits { get; } = new int[UnitSlots];

        /// <summary>描いた都市の置き場ごとのマス（−1 は空き。テスト用）。</summary>
        public int[] DrawnCities { get; } = new int[CitySlots];

        /// <summary>描き直した回数（テスト用）。</summary>
        public int Redraws { get; private set; }

        public Sprite TerrainSprite(Terrain t) => _terrainSprites[(int)t];

        public Sprite FogSprite => _fog!;

        public Sprite UnitSprite(int civ, Item kind) => _unitSprites[(civ * 6) + ((int)kind - 1)];

        /// <summary>試合（人間に見えている物）か、タイトルの飾りの地図（全て見える）を描く。</summary>
        public void Show(MatchFlow flow, Match title)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            if (title == null) { throw new ArgumentNullException(nameof(title)); }
            if (flow.Changes == _drawnChanges && flow.MatchSerial == _drawnSerial && flow.Screen == _drawnScreen) { return; }
            _drawnChanges = flow.Changes;
            _drawnSerial = flow.MatchSerial;
            _drawnScreen = flow.Screen;
            Redraws++;
            var view = flow.View;
            if (view == null)
            {
                ShowTitle(title);
                return;
            }

            for (var t = 0; t < _tiles.Length; t++)
            {
                var terrain = view.TerrainAt(t);
                var r = _tiles[t];
                r.sprite = terrain == null ? _fog : _terrainSprites[(int)terrain.Value];
                r.color = terrain == null || view.IsVisible(t) ? Color.white : Remembered;
            }

            ShowHighlights(flow, view);
            var ruin = 0;
            for (var t = 0; t < _tiles.Length && ruin < _ruins.Length; t++)
            {
                if (!view.HasRuin(t)) { continue; }
                _ruins[ruin].enabled = true;
                _ruins[ruin].transform.localPosition = HexLayout.Center(t) + new Vector3(0f, -18f, 0f);
                ruin++;
            }

            for (var i = ruin; i < _ruins.Length; i++) { _ruins[i].enabled = false; }

            var cities = view.KnownCities();
            for (var i = 0; i < _cities.Length; i++)
            {
                var r = _cities[i];
                r.enabled = i < cities.Count;
                DrawnCities[i] = r.enabled ? cities[i].Tile : -1;
                if (!r.enabled) { continue; }
                var c = cities[i];
                r.sprite = _citySprites[c.Owner];
                r.color = c.Visible ? Color.white : Remembered;
                r.transform.localPosition = HexLayout.Center(c.Tile) + new Vector3(0f, 6f, 0f);
            }

            var units = view.MyUnits();
            units.AddRange(view.VisibleEnemies());
            for (var i = 0; i < _units.Length; i++)
            {
                var r = _units[i];
                var bar = _bars[i];
                r.enabled = i < units.Count;
                DrawnUnits[i] = r.enabled ? units[i].Id : -1;
                bar.enabled = false;
                if (!r.enabled) { continue; }
                var u = units[i];
                var at = HexLayout.Center(u.Tile);
                var inCity = view.CityAt(u.Tile) != null;
                r.sprite = UnitSprite(u.Owner, u.Kind);
                r.transform.localPosition = at + (inCity ? new Vector3(18f, -16f, 0f) : Vector3.zero);
                var done = u.Owner == MatchFlow.Human && flow.IsHumanTurn && u.MovesLeft <= 0;
                r.color = done ? new Color(0.72f, 0.72f, 0.72f, 1f) : Color.white;
                if (u.Hp >= 100) { continue; }
                bar.enabled = true;
                var w = 36f * u.Hp / 100f;
                bar.transform.localScale = new Vector3(w, 5f, 1f);
                bar.transform.localPosition = r.transform.localPosition + new Vector3(-18f + (w / 2f), -24f, 0f);
                bar.color = Color.Lerp(new Color(0.95f, 0.25f, 0.2f), new Color(0.35f, 0.9f, 0.35f), u.Hp / 100f);
            }
        }

        private void ShowTitle(Match title)
        {
            for (var t = 0; t < _tiles.Length; t++)
            {
                _tiles[t].sprite = _terrainSprites[(int)title.TerrainAt(t)];
                _tiles[t].color = Color.white;
                _highlights[t].enabled = false;
            }

            foreach (var r in _ruins) { r.enabled = false; }
            for (var i = 0; i < _cities.Length; i++)
            {
                _cities[i].enabled = false;
                DrawnCities[i] = -1;
            }

            for (var i = 0; i < _units.Length; i++)
            {
                _units[i].enabled = false;
                _bars[i].enabled = false;
                DrawnUnits[i] = -1;
            }
        }

        /// <summary>選んだ部隊の行ける所（青）と攻撃できる相手（赤）と部隊のマス（黄）。選んだ都市のマス（黄）と働くマス（緑）。人間の手番だけ。</summary>
        private void ShowHighlights(MatchFlow flow, CivView view)
        {
            foreach (var h in _highlights) { h.enabled = false; }
            if (!flow.IsHumanTurn) { return; }
            if (flow.SelectedUnit >= 0)
            {
                UnitView? sel = null;
                foreach (var u in view.MyUnits())
                {
                    if (u.Id == flow.SelectedUnit) { sel = u; }
                }

                if (sel is not { } unit) { return; }
                if (unit.MovesLeft > 0)
                {
                    foreach (var t in view.Reachable(unit.Id).Keys)
                    {
                        if (t != unit.Tile) { Mark(t, Reach); }
                    }

                    var range = unit.Info.Ranged > 0 ? unit.Info.Range : 1;
                    for (var t = 0; t < _highlights.Length; t++)
                    {
                        if (view.Board.Distance(unit.Tile, t) <= range && view.CheckAttack(unit.Id, t) == Rejection.None) { Mark(t, Target); }
                    }
                }

                Mark(unit.Tile, Chosen);
                return;
            }

            if (flow.SelectedCity >= 0)
            {
                foreach (var c in view.MyCities())
                {
                    if (c.Id != flow.SelectedCity) { continue; }
                    foreach (var w in c.Worked) { Mark(w, Worked); }
                    Mark(c.Tile, Chosen);
                }
            }
        }

        private void Mark(int tile, Color color)
        {
            var h = _highlights[tile];
            h.enabled = true;
            h.color = color;
        }

        /// <summary>Prefab が期待する構成と合わなければ理由を返す（マスの位置は <see cref="HexLayout.Center"/> と照合する）。</summary>
        public string? Mismatch()
        {
            const int tiles = HexLayout.Columns * HexLayout.Rows;
            if (_tiles.Length != tiles || _highlights.Length != tiles) { return $"マスの部品が {_tiles.Length}・{_highlights.Length}（{tiles}）"; }
            if (_ruins.Length != RuinSlots || _cities.Length != CitySlots || _units.Length != UnitSlots || _bars.Length != UnitSlots) { return "置き場の数が違う"; }
            if (_terrainSprites.Length != 6 || _fog == null || _unitSprites.Length != 12 || _citySprites.Length != 2) { return "スプライトが足りない"; }
            for (var t = 0; t < tiles; t++)
            {
                if (_tiles[t] == null || _highlights[t] == null) { return $"マス {t} の部品が無い"; }
                if (_tiles[t].sortingOrder != TileOrder || _highlights[t].sortingOrder != HighlightOrder) { return $"マス {t} の描画順が違う"; }
                if ((_tiles[t].transform.localPosition - HexLayout.Center(t)).sqrMagnitude > 1e-4f) { return $"マス {t} の位置が違う"; }
                if ((_highlights[t].transform.localPosition - HexLayout.Center(t)).sqrMagnitude > 1e-4f) { return $"強調 {t} の位置が違う"; }
                if (Mathf.Abs(_tiles[t].transform.localScale.x - HexLayout.SpriteScale) > 1e-4f || Mathf.Abs(_highlights[t].transform.localScale.x - HexLayout.SpriteScale) > 1e-4f) { return $"マス {t} の大きさが違う"; }
            }

            foreach (var r in _ruins)
            {
                if (r == null || r.sortingOrder != RuinOrder) { return "遺跡の置き場"; }
            }

            foreach (var r in _cities)
            {
                if (r == null || r.sortingOrder != CityOrder) { return "都市の置き場"; }
            }

            foreach (var r in _units)
            {
                if (r == null || r.sortingOrder != UnitOrder) { return "部隊の置き場"; }
            }

            foreach (var r in _bars)
            {
                if (r == null || r.sortingOrder != BarOrder) { return "体力の帯の置き場"; }
            }

            if (transform.localPosition.sqrMagnitude > 1e-6f) { return "Stage が原点に無い"; }
            return null;
        }
    }
}
