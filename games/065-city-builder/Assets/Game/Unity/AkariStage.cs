#nullable enable
using System;
using System.Collections.Generic;
using Game.App;
using Game.Core;
using IntGeometry;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace Game.Unity
{
    /// <summary>
    /// 町の描画（Prefab）。Grid の下に地面・道路・区画と建物・電線・印・重ね表示・プレビュー・カーソルの Tilemap を重ねる。
    /// Core の状態から各マスの「描く物の番号」を求め、前に描いた番号と違うマスだけ SetTile する（毎フレーム全マスを書き換えない）。
    /// 地面は Prefab に既定の固定マップで焼いてあり（プレイ前から Scene ビューで見える）、規則の指紋が変わったら描き直す。
    /// 建物の窓は通電していれば灯り、停電・道路なし・通勤できない区画には印を出す。
    /// </summary>
    public sealed class AkariStage : MonoBehaviour
    {
        public const int GroundOrder = 0;
        public const int RoadOrder = 1;
        public const int ZoneOrder = 2;
        public const int LineOrder = 3;
        public const int IconOrder = 4;
        public const int OverlayOrder = 5;
        public const int PreviewOrder = 6;
        public const int CursorOrder = 7;

        private const int N = CityConfig.Width * CityConfig.Height;
        private const int Empty = 0;

        private static readonly Color PoweredColor = new(1f, 0.92f, 0.25f, 0.55f);
        private static readonly Color ShortColor = new(1f, 0.30f, 0.20f, 0.60f);
        private static readonly Color ConductorColor = new(1f, 0.85f, 0.35f, 0.35f);
        private static readonly Color DeadColor = new(0.35f, 0.35f, 0.45f, 0.45f);
        private static readonly Color PreviewOk = new(0.45f, 1f, 0.55f, 0.45f);
        private static readonly Color PreviewPoor = new(1f, 0.30f, 0.25f, 0.50f);
        private static readonly Color PreviewRemove = new(1f, 0.60f, 0.20f, 0.50f);

        [SerializeField] private AkariTileSet? _tiles;
        [SerializeField] private Grid? _grid;
        [SerializeField] private Tilemap? _ground;
        [SerializeField] private Tilemap? _roads;
        [SerializeField] private Tilemap? _zones;
        [SerializeField] private Tilemap? _lines;
        [SerializeField] private Tilemap? _icons;
        [SerializeField] private Tilemap? _overlay;
        [SerializeField] private Tilemap? _preview;
        [SerializeField] private Tilemap? _cursor;

        private readonly int[] _road = new int[N];
        private readonly int[] _zone = new int[N];
        private readonly int[] _line = new int[N];
        private readonly int[] _icon = new int[N];
        private readonly int[] _over = new int[N];
        private readonly List<int> _previewCells = new();
        private uint _groundFingerprint;
        private bool _groundPainted;
        private CityRun? _blank;
        private int _cursorCell = -1;
        private Func<int, TileBase>? _roadTile;
        private Func<int, TileBase>? _lineTile;
        private Func<int, TileBase>? _zoneTile;
        private Func<int, TileBase>? _iconTile;

        public AkariTileSet Tiles => _tiles!;

        public Tilemap GroundMap => _ground!;

        public Tilemap RoadMap => _roads!;

        public Tilemap ZoneMap => _zones!;

        public Tilemap LineMap => _lines!;

        public Tilemap IconMap => _icons!;

        public Tilemap OverlayMap => _overlay!;

        public Tilemap PreviewMap => _preview!;

        /// <summary>プレビューに出しているマス（テストの照合）。</summary>
        public IReadOnlyList<int> PreviewCells => _previewCells;

        /// <summary>Prefab の参照と配置の検査（生成と同じ値で照合する、027）。合っていれば null。</summary>
        public string? Mismatch()
        {
            if (_tiles == null) { return "タイルの組がありません"; }
            var missing = _tiles.Missing();
            if (missing != null) { return "タイルの組が欠けています：" + missing; }
            if (_grid == null) { return "Grid がありません"; }
            if (_grid.cellSize != Vector3.one || _grid.transform.position != Vector3.zero || _grid.transform.lossyScale != Vector3.one) { return "Grid は原点・1 単位・等倍"; }
            var maps = new[] { (_ground, GroundOrder), (_roads, RoadOrder), (_zones, ZoneOrder), (_lines, LineOrder), (_icons, IconOrder), (_overlay, OverlayOrder), (_preview, PreviewOrder), (_cursor, CursorOrder) };
            foreach (var (map, order) in maps)
            {
                if (map == null) { return "Tilemap が欠けています"; }
                if (map.layoutGrid != _grid || map.transform.localPosition != Vector3.zero) { return $"{map.name} は Grid の直下・原点"; }
                var r = map.GetComponent<TilemapRenderer>();
                if (r == null || r.sortingOrder != order) { return $"{map.name} の描画順は {order}"; }
            }

            // 焼いた地面が既定の固定マップと一致する
            var rules = CityRules.Default;
            for (var y = 0; y < CityConfig.Height; y++)
            {
                for (var x = 0; x < CityConfig.Width; x++)
                {
                    var expected = _tiles.Land[AkariTileSet.LandIndex(rules.GroundAt(CityRules.Index(x, y)), x, y)];
                    if (_ground!.GetTile(new Vector3Int(x, y, 0)) != expected) { return $"地面 ({x}, {y}) が固定マップと違います"; }
                }
            }

            return null;
        }

        /// <summary>地面を規則のマップで塗る（エディタの Prefab 作りと、規則が変わったとき）。</summary>
        public void PaintGround(CityRules rules)
        {
            if (rules == null) { throw new ArgumentNullException(nameof(rules)); }
            for (var y = 0; y < CityConfig.Height; y++)
            {
                for (var x = 0; x < CityConfig.Width; x++)
                {
                    _ground!.SetTile(new Vector3Int(x, y, 0), _tiles!.Land[AkariTileSet.LandIndex(rules.GroundAt(CityRules.Index(x, y)), x, y)]);
                }
            }

            _groundFingerprint = rules.Fingerprint;
            _groundPainted = true;
        }

        /// <summary>
        /// 今の Flow を描く。試合がなければ（タイトル・遊び方）入口だけの空の町を描く。
        /// <paramref name="preview"/> はドラッグ中の見積もり（なければ null）、<paramref name="hover"/> はマウスの下のマス。
        /// </summary>
        public void Show(CityFlow flow, BuildPlan? preview, Vec2i? hover)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            var rules = flow.Rules;
            if (!_groundPainted || _groundFingerprint != rules.Fingerprint)
            {
                PaintGround(rules);
                _blank = null;
            }

            var run = flow.Run;
            if (run == null)
            {
                _blank ??= new CityRun(rules, 0);
                run = _blank;
            }

            // 毎フレームの描画で割り当てない（タイルを選ぶ関数は一度だけ作る）
            _roadTile ??= k => _tiles!.Road[k - 1];
            _lineTile ??= k => _tiles!.Line[k - 1];
            _zoneTile ??= ZoneTile;
            _iconTile ??= k => k switch
            {
                1 => _tiles!.NoPower!,
                2 => _tiles!.NoRoad!,
                _ => _tiles!.NoCommute!,
            };
            var overlay = flow.PowerOverlay && flow.Run != null;
            var conn = run.Connectivity;
            for (var i = 0; i < N; i++)
            {
                int x = i % CityConfig.Width, y = i / CityConfig.Width;
                var t = run.Tile(i);
                Put(_roads!, _road, i, x, y, t.HasRoad ? 1 + Mask(run, x, y, false) : Empty, _roadTile);
                Put(_lines!, _line, i, x, y, t.HasLine ? 1 + Mask(run, x, y, true) : Empty, _lineTile);
                Put(_zones!, _zone, i, x, y, ZoneKey(t, i, conn), _zoneTile);
                Put(_icons!, _icon, i, x, y, IconKey(t, i, conn), _iconTile);
                var over = overlay ? OverlayKey(t, i, conn) : Empty;
                if (over != _over[i])
                {
                    _over[i] = over;
                    var cell = new Vector3Int(x, y, 0);
                    _overlay!.SetTile(cell, over == Empty ? null : _tiles!.Square);
                    if (over != Empty) { _overlay.SetColor(cell, OverlayColor(over)); }
                }
            }

            ShowPreview(preview, flow.Run);
            ShowCursor(flow.Screen == FlowScreen.Playing ? hover : null);
        }

        /// <summary>隣接の組（上 1・右 2・下 4・左 8）。道路は道路と、電線は電気を伝える物とつながって見える。</summary>
        private static int Mask(CityRun run, int x, int y, bool power)
        {
            var m = 0;
            if (Links(run, x, y + 1, power)) { m |= 1; }
            if (Links(run, x + 1, y, power)) { m |= 2; }
            if (Links(run, x, y - 1, power)) { m |= 4; }
            if (Links(run, x - 1, y, power)) { m |= 8; }

            // 入口の道路は地図の外へ続く
            if (!power && CityRules.Index(x, y) == run.Rules.Entrance)
            {
                if (x == 0) { m |= 8; }
                else if (x == CityConfig.Width - 1) { m |= 2; }
                else if (y == 0) { m |= 4; }
                else { m |= 1; }
            }

            return m;
        }

        private static bool Links(CityRun run, int x, int y, bool power)
        {
            if (!CityRules.Inside(x, y)) { return false; }
            var t = run.Tile(x, y);
            return power ? t.Conducts : t.HasRoad;
        }

        /// <summary>区画の番号：1〜3 は段階 0 の区画、4〜 は建物（<see cref="AkariTileSet.BuildingIndex"/> ＋ 4）、999 は発電所。</summary>
        private static int ZoneKey(CityTile t, int i, Connectivity conn)
        {
            if (t.Facility == Facility.Plant) { return t.PlantAnchor == i ? 999 : Empty; }
            if (!t.IsZone) { return Empty; }
            var kind = Zones.KindOf(t.Facility);
            return t.Level == 0 ? 1 + kind : 4 + AkariTileSet.BuildingIndex(kind, t.Level, conn.Powered(i));
        }

        private TileBase ZoneTile(int key) => key switch
        {
            999 => _tiles!.Plant!,
            < 4 => _tiles!.Lot[key - 1],
            _ => _tiles!.Building[key - 4],
        };

        /// <summary>印：1 停電、2 道路なし、3 通勤できない（育たない理由を 1 つだけ、優先の高い順に）。</summary>
        public static int IconKey(CityTile t, int i, Connectivity conn)
        {
            if (!t.IsZone) { return Empty; }
            if (!conn.Powered(i)) { return 1; }
            if (!conn.RoadAccess(i)) { return 2; }
            return conn.Reach(i) ? Empty : 3;
        }

        /// <summary>重ね表示：1 通電、2 容量不足で停電、3 電気が届かない区画、4 電気の通り道（発電所・電線）。</summary>
        private static int OverlayKey(CityTile t, int i, Connectivity conn)
        {
            if (t.IsZone)
            {
                if (conn.Powered(i)) { return 1; }
                return conn.PowerDistance(i) != Connectivity.Unreached ? 2 : 3;
            }

            if (t.Facility == Facility.Plant || t.HasLine) { return conn.PowerDistance(i) != Connectivity.Unreached ? 4 : 3; }
            return Empty;
        }

        private static Color OverlayColor(int key) => key switch
        {
            1 => PoweredColor,
            2 => ShortColor,
            3 => DeadColor,
            _ => ConductorColor,
        };

        private static void Put(Tilemap map, int[] drawn, int i, int x, int y, int key, Func<int, TileBase> tile)
        {
            if (drawn[i] == key) { return; }
            drawn[i] = key;
            map.SetTile(new Vector3Int(x, y, 0), key == Empty ? null : tile(key));
        }

        private void ShowPreview(BuildPlan? plan, CityRun? run)
        {
            foreach (var i in _previewCells) { _preview!.SetTile(new Vector3Int(i % CityConfig.Width, i / CityConfig.Width, 0), null); }
            _previewCells.Clear();
            if (plan == null || run == null) { return; }
            // お金が足りなければ撤去も赤（建てられない・壊せないことを先に見せる）
            var color = plan.Cost > run.Funds ? PreviewPoor : plan.Tool == BuildTool.Bulldoze ? PreviewRemove : PreviewOk;
            foreach (var i in plan.Tiles)
            {
                var cell = new Vector3Int(i % CityConfig.Width, i / CityConfig.Width, 0);
                _preview!.SetTile(cell, _tiles!.Square);
                _preview.SetColor(cell, color);
                _previewCells.Add(i);
            }
        }

        private void ShowCursor(Vec2i? hover)
        {
            var cell = hover is { } h ? CityRules.Index(h.X, h.Y) : -1;
            if (cell == _cursorCell) { return; }
            if (_cursorCell >= 0) { _cursor!.SetTile(new Vector3Int(_cursorCell % CityConfig.Width, _cursorCell / CityConfig.Width, 0), null); }
            _cursorCell = cell;
            if (cell >= 0) { _cursor!.SetTile(new Vector3Int(hover!.Value.X, hover.Value.Y, 0), _tiles!.Frame); }
        }
    }
}
