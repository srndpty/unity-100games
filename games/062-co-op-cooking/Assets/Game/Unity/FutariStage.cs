#nullable enable
using System;
using System.Collections.Generic;
using Game.App;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// キッチン（床と台の 1 枚絵）・台の上の物（皿の中身・進みのゲージ・焦げの警告）・人物 2 人（手の物・対象の枠）の Stage（Prefab）。
    /// Core の状態をその Tick のまま写すだけで、自分では状態を持たない。台の部品は Core の台の番号順に並べ、
    /// 位置は <see cref="StageLayout"/> と <see cref="Mismatch"/> で照合する。
    /// </summary>
    public sealed class FutariStage : MonoBehaviour
    {
        public const int FloorOrder = 0;
        public const int ItemOrder = 10;
        public const int PartOrder = 11;
        public const int GaugeOrder = 20;
        public const int CursorOrder = 25;
        public const int ChefOrder = 30;
        public const int HandOrder = 31;
        public const int HandPartOrder = 32;
        public const int WarnOrder = 40;

        /// <summary>人物の向きの絵（下・右・上・左）。</summary>
        public const int Facings = 4;

        public const float PartScale = 0.5f;
        public const float GaugeWidth = 0.84f;
        public const float GaugeHeight = 0.12f;
        public static readonly Vector3 GaugeOffset = new(0f, 0.42f, 0f);
        public static readonly Vector3 WarnOffset = new(0.3f, 0.3f, 0f);

        private static RecipeBook? _book;
        private static KitchenLayout? _layout;

        [SerializeField] private SpriteRenderer? _floor;
        [SerializeField] private SpriteRenderer[] _items = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer[] _parts = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer[] _gaugeBacks = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer[] _gaugeFills = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer[] _warns = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer[] _chefs = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer[] _hands = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer[] _handParts = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer[] _cursors = Array.Empty<SpriteRenderer>();
        [SerializeField] private Sprite[] _foodSprites = Array.Empty<Sprite>();
        [SerializeField] private Sprite? _plateSprite;
        [SerializeField] private Sprite[] _chefSprites = Array.Empty<Sprite>();

        /// <summary>既定の献立（絵の並びと照合に使う。数値は描画に関わらない）。</summary>
        public static RecipeBook Book => _book ??= DefaultMenu.Build(new ShiftConfig());

        public static KitchenLayout Layout => _layout ??= KitchenLayout.Parse(KitchenLayout.DefaultRows, Book);

        public SpriteRenderer Floor => _floor!;

        /// <summary>台の上の物（Core の台の番号順）。</summary>
        public IReadOnlyList<SpriteRenderer> Items => _items;

        /// <summary>台の上の皿の中身（台ごとに 3 つ）。</summary>
        public IReadOnlyList<SpriteRenderer> Parts => _parts;

        public IReadOnlyList<SpriteRenderer> GaugeFills => _gaugeFills;

        public IReadOnlyList<SpriteRenderer> Warns => _warns;

        public IReadOnlyList<SpriteRenderer> Chefs => _chefs;

        public IReadOnlyList<SpriteRenderer> Hands => _hands;

        public IReadOnlyList<SpriteRenderer> HandParts => _handParts;

        public IReadOnlyList<SpriteRenderer> Cursors => _cursors;

        public Sprite FoodSprite(int node) => _foodSprites[node];

        public Sprite PlateSprite => _plateSprite!;

        public Sprite ChefSprite(int chef, int facing) => _chefSprites[(chef * Facings) + facing];

        /// <summary>皿の中身の 3 つの置き場所（皿の中心から）。</summary>
        public static Vector3 PartOffset(int k) => k switch
        {
            0 => new Vector3(-0.17f, 0.06f, 0f),
            1 => new Vector3(0.17f, 0.06f, 0f),
            _ => new Vector3(0f, -0.13f, 0f),
        };

        /// <summary>向きの絵の番号（下 0・右 1・上 2・左 3）。斜めは横の向きで描く。</summary>
        public static int FacingOf(int faceX, int faceY)
        {
            if (faceX > 0) { return 1; }
            if (faceX < 0) { return 3; }
            return faceY > 0 ? 2 : 0;
        }

        /// <summary>手の物の位置（人物の中心から向きへ少し前、少し上）。</summary>
        public static Vector3 HandOffset(int faceX, int faceY) => new(faceX * 0.3f, 0.12f + (faceY * 0.18f), 0f);

        /// <summary>試合を写す。試合が無い（タイトル）ときは、何も置いていないキッチンと初めの位置の 2 人を描く。</summary>
        public void Show(CookFlow flow)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            var s = flow.Shift;
            if (s == null)
            {
                ShowEmpty();
                return;
            }

            for (var i = 0; i < _items.Length; i++)
            {
                var st = s.Stations[i];
                ShowHeld(st.Item, _items[i], i * PlateItems.Capacity, _parts);
                ShowGauge(s, st, i);
            }

            for (var c = 0; c < 2; c++)
            {
                var chef = s.Chefs[c];
                var body = _chefs[c];
                body.enabled = true;
                body.sprite = ChefSprite(c, FacingOf(chef.FaceX, chef.FaceY));
                var at = StageLayout.ChefCenter(chef.Body);
                body.transform.localPosition = at;
                var hand = _hands[c];
                hand.transform.localPosition = at + HandOffset(chef.FaceX, chef.FaceY);
                ShowHeld(chef.Hand, hand, c * PlateItems.Capacity, _handParts);

                var cursor = _cursors[c];
                var target = flow.Screen == FlowScreen.Kitchen ? s.TargetStation(c) : -1;
                cursor.enabled = target >= 0;
                if (target >= 0)
                {
                    var spot = s.Stations[target].Spot;
                    cursor.transform.localPosition = StageLayout.Cell(spot.Column, spot.Row);
                    var ok = s.CheckGrab(c) == Refusal.None || chef.Work == WorkState.Working;
                    var color = c == 0 ? new Color(1f, 0.55f, 0.35f, 1f) : new Color(0.4f, 0.75f, 1f, 1f);
                    color.a = ok ? 1f : 0.4f;
                    cursor.color = color;
                }
            }
        }

        /// <summary>持ち物を 1 つの絵と皿の中身の絵に写す。</summary>
        private void ShowHeld(Held held, SpriteRenderer main, int partBase, SpriteRenderer[] parts)
        {
            main.enabled = !held.IsEmpty;
            if (held.IsFood) { main.sprite = _foodSprites[held.Node]; }
            else if (held.IsPlate) { main.sprite = _plateSprite; }
            for (var k = 0; k < PlateItems.Capacity; k++)
            {
                var part = parts[partBase + k];
                var on = held.IsPlate && k < held.Plate.Count;
                part.enabled = on;
                if (on) { part.sprite = _foodSprites[held.Plate[k]]; }

                // 手の皿の中身は手の物について動く
                part.transform.localPosition = main.transform.localPosition + PartOffset(k);
            }
        }

        private void ShowGauge(Shift s, Station st, int i)
        {
            var item = st.Item;
            var next = item.IsFood ? s.Book.Next(item.Node) : null;
            var processing = next != null && next.Value.Station == st.Kind && (st.Kind == StationKind.Board || st.Kind == StationKind.Stove);
            var burning = processing && s.Book.IsWaste(next!.Value.To);
            var showGauge = processing && !burning && (st.Kind == StationKind.Stove || item.Progress > 0);
            _gaugeBacks[i].enabled = showGauge;
            _gaugeFills[i].enabled = showGauge;
            if (showGauge)
            {
                var p = s.ProgressPermille(item) / 1000f;
                var fill = _gaugeFills[i];
                var cell = StageLayout.Cell(st.Spot.Column, st.Spot.Row);
                fill.transform.localPosition = cell + GaugeOffset + new Vector3(-GaugeWidth * (1f - p) / 2f, 0f, 0f);
                fill.transform.localScale = new Vector3(GaugeWidth * p, GaugeHeight, 1f);
                fill.color = st.Kind == StationKind.Stove ? new Color(1f, 0.62f, 0.2f, 1f) : new Color(0.55f, 0.9f, 0.45f, 1f);
            }

            // 焼き上がった物をコンロに置いたまま：焦げに近いほど赤く
            var warn = _warns[i];
            warn.enabled = burning;
            if (burning)
            {
                var p = s.ProgressPermille(item) / 1000f;
                warn.color = Color.Lerp(new Color(1f, 0.9f, 0.3f, 1f), new Color(1f, 0.2f, 0.15f, 1f), p);
            }
        }

        private void ShowEmpty()
        {
            for (var i = 0; i < _items.Length; i++)
            {
                _items[i].enabled = false;
                _gaugeBacks[i].enabled = false;
                _gaugeFills[i].enabled = false;
                _warns[i].enabled = false;
            }

            foreach (var p in _parts) { p.enabled = false; }
            foreach (var h in _hands) { h.enabled = false; }
            foreach (var p in _handParts) { p.enabled = false; }
            foreach (var c in _cursors) { c.enabled = false; }
            var spawns = new[] { Layout.Spawn1, Layout.Spawn2 };
            for (var c = 0; c < 2; c++)
            {
                _chefs[c].enabled = true;
                _chefs[c].sprite = ChefSprite(c, FacingOf(0, 1));
                _chefs[c].transform.localPosition = StageLayout.Cell(spawns[c].X, spawns[c].Y);
            }
        }

        /// <summary>Prefab が期待する構成と合わなければ理由を返す。</summary>
        public string? Mismatch()
        {
            if (_floor == null || _floor.sprite == null) { return "床の 1 枚絵がない"; }
            if (_floor.transform.localPosition.sqrMagnitude > 1e-6f || _floor.sortingOrder != FloorOrder) { return "床の位置か描画順が違う"; }
            if (_plateSprite == null) { return "皿の絵がない"; }
            if (_foodSprites.Length != Book.NodeCount) { return $"食材の絵が {_foodSprites.Length}（{Book.NodeCount}）"; }
            foreach (var f in _foodSprites)
            {
                if (f == null) { return "食材の絵が欠けている"; }
            }

            if (_chefSprites.Length != 2 * Facings) { return $"人物の絵が {_chefSprites.Length}（{2 * Facings}）"; }
            foreach (var c in _chefSprites)
            {
                if (c == null) { return "人物の絵が欠けている"; }
            }

            var n = Layout.Stations.Count;
            if (_items.Length != n || _gaugeBacks.Length != n || _gaugeFills.Length != n || _warns.Length != n || _parts.Length != n * PlateItems.Capacity)
            {
                return $"台の部品の数が違う（物 {_items.Length}・ゲージ {_gaugeBacks.Length}/{_gaugeFills.Length}・警告 {_warns.Length}・中身 {_parts.Length}、台 {n}）";
            }

            for (var i = 0; i < n; i++)
            {
                var spot = Layout.Stations[i];
                var at = StageLayout.Cell(spot.Column, spot.Row);
                var checks = new[]
                {
                    (_items[i], at, ItemOrder),
                    (_gaugeBacks[i], at + GaugeOffset, GaugeOrder),
                    (_warns[i], at + WarnOffset, WarnOrder),
                };
                foreach (var (part, pos, order) in checks)
                {
                    if (part == null) { return $"台 {i} の部品がない"; }
                    if ((part.transform.localPosition - pos).sqrMagnitude > 1e-6f) { return $"台 {i} の {part.name} の位置が {part.transform.localPosition}（{pos}）"; }
                    if (part.sortingOrder != order) { return $"台 {i} の {part.name} の描画順が {part.sortingOrder}（{order}）"; }
                }

                if (_gaugeFills[i] == null || _gaugeFills[i].sortingOrder != GaugeOrder + 1) { return $"台 {i} のゲージの中身の描画順が違う"; }
                for (var k = 0; k < PlateItems.Capacity; k++)
                {
                    var part = _parts[(i * PlateItems.Capacity) + k];
                    if (part == null || part.sortingOrder != PartOrder) { return $"台 {i} の皿の中身 {k} の部品か描画順が違う"; }
                }
            }

            if (_chefs.Length != 2 || _hands.Length != 2 || _cursors.Length != 2 || _handParts.Length != 2 * PlateItems.Capacity) { return "人物の部品の数が違う"; }
            for (var c = 0; c < 2; c++)
            {
                if (_chefs[c] == null || _chefs[c].sortingOrder != ChefOrder) { return $"人物 {c} の部品か描画順が違う"; }
                if (_hands[c] == null || _hands[c].sortingOrder != HandOrder) { return $"人物 {c} の手の部品か描画順が違う"; }
                if (_cursors[c] == null || _cursors[c].sortingOrder != CursorOrder || _cursors[c].sprite == null) { return $"人物 {c} の対象の枠が違う"; }
                for (var k = 0; k < PlateItems.Capacity; k++)
                {
                    var part = _handParts[(c * PlateItems.Capacity) + k];
                    if (part == null || part.sortingOrder != HandPartOrder) { return $"人物 {c} の手の皿の中身 {k} が違う"; }
                }
            }

            return null;
        }
    }
}
