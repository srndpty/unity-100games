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
    /// 敷地の描画（Prefab）。地面（敷地の芝と目地の 1 枚絵）、床の層、家具の層、辺の層（壁・扉・窓）、印の層（部屋の種類・玄関・置く前の幽霊）を
    /// 描画順を分けて持つ。毎回 Core の家をそのまま描く。部品の数はマス数・辺の数から決めた容量で足り、実行時に GameObject を作らない。
    /// 幽霊は Flow のプレビュー（離したら送る命令と、Core の <see cref="Builder.Preview"/> の見積もり）から描き、置けるなら緑・置けないなら赤にする。
    /// プレイ前の Scene ビューでも配置が見えるよう、シーン生成がタイトルの家（<see cref="MadoriGame.TitleHouse"/>）を各層の Mesh に焼いて Prefab に保存する。
    /// </summary>
    public sealed class MadoriStage : MonoBehaviour
    {
        public const int GroundOrder = 0;
        public const int FloorOrder = 1;
        public const int FurnitureOrder = 2;
        public const int EdgeOrder = 3;
        public const int MarkOrder = 4;

        /// <summary>家具 1 つに描く四角形（体・絵・正面の矢印）。家具は 1 マス以上を占めるので、マス数 × これで足りる。</summary>
        public const int QuadsPerPiece = 3;

        /// <summary>辺 1 本に描く四角形の上限（扉・窓は両端の壁と中身の 3 つ）。</summary>
        public const int QuadsPerEdge = 3;

        /// <summary>部屋 1 つに描く種類の絵の上限（寝室・台所・浴室・居間）。部屋は 1 マス以上なので、マス数 × これで足りる。</summary>
        public const int KindsPerRoom = 4;

        /// <summary>幽霊の家具の四角形（体・絵・矢印）と、線の端の印の分。</summary>
        public const int GhostExtra = 16;

        public const float WallThickness = 0.16f;

        public static readonly Color32 White = new(255, 255, 255, 255);
        public static readonly Color32 OpenRoom = new(255, 176, 160, 255);
        public static readonly Color32 Unreached = new(196, 204, 255, 255);
        public static readonly Color32 WallColor = new(58, 52, 50, 255);
        public static readonly Color32 DoorColor = new(176, 116, 62, 255);
        public static readonly Color32 EntranceColor = new(236, 156, 48, 255);
        public static readonly Color32 WindowColor = new(150, 212, 255, 255);
        public static readonly Color32 GhostOk = new(90, 235, 120, 190);
        public static readonly Color32 GhostNg = new(255, 80, 70, 200);
        public static readonly Color32 GhostRemove = new(255, 150, 50, 200);
        public static readonly Color32 RoomBadge = new(255, 255, 255, 230);
        public static readonly Color32 ArrowColor = new(40, 36, 34, 200);

        private static readonly RoomKind[] _kinds = { RoomKind.Bedroom, RoomKind.Kitchen, RoomKind.Bathroom, RoomKind.Living };

        [SerializeField] private SpriteRenderer? _ground;
        [SerializeField] private QuadLayer? _floors;
        [SerializeField] private QuadLayer? _furniture;
        [SerializeField] private QuadLayer? _edges;
        [SerializeField] private QuadLayer? _marks;

        private readonly List<Vec2i> _cells = new();
        private readonly List<Edge> _line = new();

        public SpriteRenderer Ground => _ground!;

        public QuadLayer Floors => _floors!;

        public QuadLayer Furniture => _furniture!;

        public QuadLayer Edges => _edges!;

        public QuadLayer Marks => _marks!;

        public static int FloorCapacity => Lot.CellCount;

        public static int FurnitureCapacity => Lot.CellCount * QuadsPerPiece;

        public static int EdgeCapacity => Lot.EdgeCount * QuadsPerEdge;

        /// <summary>部屋の種類の印（下地と絵の 2 つ）と、幽霊（床の矩形は全マス、辺は 1 本に 3 つまで）。</summary>
        public static int MarkCapacity => (Lot.CellCount * KindsPerRoom * 2) + (Lot.EdgeCount * QuadsPerEdge) + Lot.CellCount + GhostExtra;

        /// <summary>家具の体の色（カタログの番号）。寝室は青、台所は橙、水回りは水色、居間は緑、その他は木の色。</summary>
        public static Color32 BodyColor(int kind) => kind switch
        {
            0 or 1 => new Color32(150, 176, 226, 255),
            2 or 3 or 4 or 10 => new Color32(204, 170, 126, 255),
            5 or 6 or 9 => new Color32(150, 200, 140, 255),
            7 or 8 => new Color32(222, 186, 130, 255),
            11 or 12 or 13 or 14 => new Color32(240, 186, 120, 255),
            15 or 16 or 17 => new Color32(170, 222, 236, 255),
            _ => new Color32(214, 214, 196, 255),
        };

        /// <summary>部屋の種類の印の絵（寝室はシングルベッド、台所はコンロ、浴室は浴槽、居間はソファ）。</summary>
        public static int RoomTile(RoomKind kind) => kind switch
        {
            RoomKind.Bedroom => MadoriAtlas.FurnitureTile(0),
            RoomKind.Kitchen => MadoriAtlas.FurnitureTile(11),
            RoomKind.Bathroom => MadoriAtlas.FurnitureTile(16),
            RoomKind.Living => MadoriAtlas.FurnitureTile(5),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

        /// <summary>Prefab の参照と配置の検査（生成と同じ値で照合する、027）。合っていれば null。</summary>
        public string? Mismatch()
        {
            if (_ground == null || _ground.sprite == null || _ground.sortingOrder != GroundOrder) { return "地面がありません"; }
            var b = _ground.sprite.bounds;
            var at = _ground.transform.position;
            if (at.sqrMagnitude > 1e-6f || _ground.transform.lossyScale != Vector3.one || Mathf.Abs(b.min.x) > 0.01f || Mathf.Abs(b.min.y) > 0.01f
                || Mathf.Abs(b.max.x - Lot.Width) > 0.01f || Mathf.Abs(b.max.y - Lot.Height) > 0.01f)
            {
                return $"地面は敷地の全体（0, 0）〜（{Lot.Width}, {Lot.Height}）を覆う（{b.min}〜{b.max}、位置 {at}）";
            }

            Material? shared = null;
            foreach (var (layer, order, capacity, label) in new[]
            {
                (_floors, FloorOrder, FloorCapacity, "床"),
                (_furniture, FurnitureOrder, FurnitureCapacity, "家具"),
                (_edges, EdgeOrder, EdgeCapacity, "辺"),
                (_marks, MarkOrder, MarkCapacity, "印"),
            })
            {
                if (layer == null) { return $"{label}の層がありません"; }
                var r = layer.GetComponent<MeshRenderer>();
                if (r == null || r.sortingOrder != order) { return $"{label}の層の描画順は {order}"; }
                if (layer.Capacity < capacity) { return $"{label}の層の容量は {capacity} 以上（{layer.Capacity}）"; }
                if (r.sharedMaterial == null || r.sharedMaterial.mainTexture == null) { return $"{label}の層にタイル帳のマテリアルがありません"; }
                if (shared != null && r.sharedMaterial != shared) { return "全ての層は同じマテリアル"; }
                shared = r.sharedMaterial;
                if (layer.transform.position.sqrMagnitude > 1e-6f || layer.transform.lossyScale != Vector3.one) { return $"{label}の層は原点・等倍"; }
            }

            return null;
        }

        /// <summary>家 <paramref name="builder"/> と、あれば幽霊 <paramref name="preview"/> を描く。</summary>
        public void Show(Builder builder, PreviewInfo? preview)
        {
            if (builder == null) { throw new ArgumentNullException(nameof(builder)); }
            _floors!.Begin();
            _furniture!.Begin();
            _edges!.Begin();
            _marks!.Begin();
            var house = builder.House;
            var rules = builder.Rules;
            var rooms = builder.Rooms;
            DrawFloors(house, rooms);
            var pieces = house.Pieces;
            for (var i = 0; i < pieces.Count; i++) { DrawPiece(_furniture, rules, pieces[i].Kind, pieces[i].Origin, pieces[i].Rotation, null); }
            for (var i = 0; i < Lot.EdgeCount; i++)
            {
                var e = Edge.FromIndex(i);
                var fill = house.EdgeAt(e);
                if (fill != EdgeFill.None) { DrawEdge(_edges, e, fill, Entrance(house, e), null); }
            }

            DrawRooms(rooms);
            if (preview is { } p) { DrawGhost(builder, p); }
            _floors.End();
            _furniture.End();
            _edges.End();
            _marks.End();
        }

        /// <summary>扉の片側が床なし・敷地の外なら玄関（Core の <see cref="RoomMap"/> と同じ判定）。</summary>
        public static bool Entrance(House house, Edge e)
        {
            if (house.EdgeAt(e) != EdgeFill.Door) { return false; }
            var a = e.IsVertical ? new Vec2i(e.X - 1, e.Y) : new Vec2i(e.X, e.Y - 1);
            var b = new Vec2i(e.X, e.Y);
            return house.FloorAt(a) == FloorKind.None || house.FloorAt(b) == FloorKind.None;
        }

        private void DrawFloors(House house, RoomMap rooms)
        {
            for (var i = 0; i < Lot.CellCount; i++)
            {
                var cell = Lot.CellAt(i);
                var kind = house.FloorAt(cell);
                if (kind == FloorKind.None) { continue; }
                var room = rooms.Rooms[rooms.RoomAt(cell)];
                var tint = !room.Closed ? OpenRoom : !room.Reachable ? Unreached : White;
                _floors!.Add(MadoriLayout.CellCenter(cell), Vector2.one, MadoriAtlas.FloorTile(kind), tint);
            }
        }

        private void DrawRooms(RoomMap map)
        {
            var rooms = map.Rooms;
            for (var r = 0; r < rooms.Count; r++)
            {
                var room = rooms[r];
                if (!room.Closed || room.Kinds == RoomKind.None) { continue; }
                var at = MadoriLayout.CellCenter(room.Anchor);
                var n = 0;
                foreach (var k in _kinds)
                {
                    if ((room.Kinds & k) == 0) { continue; }
                    _marks!.Add(at + new Vector2(-0.28f + (n * 0.36f), 0.28f), Vector2.one * 0.36f, MadoriAtlas.Body, RoomBadge);
                    _marks.Add(at + new Vector2(-0.28f + (n * 0.36f), 0.28f), Vector2.one * 0.32f, RoomTile(k), White);
                    n++;
                }
            }
        }

        /// <summary>家具を描く：占めるマスの全体に体、真ん中に正面を向けた絵、正面の辺に矢印。<paramref name="ghost"/> なら全て幽霊の色。</summary>
        private void DrawPiece(QuadLayer layer, HouseRules rules, int kind, Vec2i origin, int rotation, Color32? ghost)
        {
            var type = rules.Furniture[kind];
            var size = Footprint.Size(type, rotation);
            var center = new Vector2(origin.X + (size.X / 2f), origin.Y + (size.Y / 2f));
            var body = new Vector2(size.X - 0.12f, size.Y - 0.12f);
            layer.Add(center, body, MadoriAtlas.Body, ghost ?? BodyColor(kind));
            var icon = Mathf.Min(size.X, size.Y) * 0.82f;
            layer.Add(center, new Vector2(icon, icon), MadoriAtlas.FurnitureTile(kind), ghost is { } g ? new Color32(255, 255, 255, g.a) : White, rotation);
            if (!type.HasFront) { return; }
            var facing = (Facing)rotation;
            var toward = facing switch
            {
                Facing.South => new Vector2(0f, -1f),
                Facing.West => new Vector2(-1f, 0f),
                Facing.North => new Vector2(0f, 1f),
                _ => new Vector2(1f, 0f),
            };
            var reach = Mathf.Abs(toward.x) > 0f ? (size.X / 2f) - 0.2f : (size.Y / 2f) - 0.2f;
            layer.Add(center + (toward * reach), Vector2.one * 0.3f, MadoriAtlas.Arrow, ghost ?? ArrowColor, rotation);
        }

        /// <summary>辺を描く：壁は太い線、扉と窓は両端に短い壁を残して中を扉・窓の色にする。</summary>
        private static void DrawEdge(QuadLayer layer, Edge e, EdgeFill fill, bool entrance, Color32? ghost)
        {
            var c = MadoriLayout.EdgeCenter(e);
            Vector2 Along(float length, float thickness) => e.IsVertical ? new Vector2(thickness, length) : new Vector2(length, thickness);
            var axis = e.IsVertical ? Vector2.up : Vector2.right;
            if (fill == EdgeFill.Wall)
            {
                // 幽霊は壁より太く描き、置く辺が分かるようにする
                var t = ghost.HasValue ? WallThickness * 1.8f : WallThickness;
                layer.Add(c, Along(1f + t, t), ghost.HasValue ? MadoriAtlas.Solid : MadoriAtlas.Wall, ghost ?? WallColor);
                return;
            }

            const float jamb = 0.14f;
            var jambCenter = 0.5f - (jamb / 2f) + (WallThickness / 4f);
            layer.Add(c - (axis * jambCenter), Along(jamb + (WallThickness / 2f), WallThickness), MadoriAtlas.Solid, ghost ?? WallColor);
            layer.Add(c + (axis * jambCenter), Along(jamb + (WallThickness / 2f), WallThickness), MadoriAtlas.Solid, ghost ?? WallColor);
            var color = fill == EdgeFill.Door ? (entrance ? EntranceColor : DoorColor) : WindowColor;
            var thickness = fill == EdgeFill.Door ? WallThickness * 0.7f : WallThickness;
            layer.Add(c, Along(1f - (2f * jamb), thickness), fill == EdgeFill.Door ? MadoriAtlas.Solid : MadoriAtlas.Frame, ghost ?? color);
        }

        private void DrawGhost(Builder b, PreviewInfo p)
        {
            var c = p.Command;
            var ok = p.Plan.Accepted;
            var removing = c.Kind is CommandKind.ClearFloor or CommandKind.RemoveWalls or CommandKind.RemoveOpening or CommandKind.RemoveFurniture;
            var color = !ok ? GhostNg : removing ? GhostRemove : GhostOk;
            var house = b.House;
            switch (c.Kind)
            {
                case CommandKind.PaintFloor:
                case CommandKind.ClearFloor:
                    {
                        var x0 = Math.Max(0, Math.Min(c.From.X, c.To.X));
                        var x1 = Math.Min(Lot.Width - 1, Math.Max(c.From.X, c.To.X));
                        var y0 = Math.Max(0, Math.Min(c.From.Y, c.To.Y));
                        var y1 = Math.Min(Lot.Height - 1, Math.Max(c.From.Y, c.To.Y));
                        for (var y = y0; y <= y1; y++)
                        {
                            for (var x = x0; x <= x1; x++)
                            {
                                var at = MadoriLayout.CellCenter(new Vec2i(x, y));
                                _marks!.Add(at, Vector2.one * 0.94f, c.Kind == CommandKind.PaintFloor ? MadoriAtlas.FloorTile(c.Floor) : MadoriAtlas.Cross, color);
                            }
                        }

                        break;
                    }

                case CommandKind.BuildWalls:
                case CommandKind.RemoveWalls:
                    _line.Clear();
                    if (Lot.Line(c.From, c.To, _line) is Refusal.None or Refusal.Nothing)
                    {
                        for (var i = 0; i < _line.Count; i++) { DrawEdge(_marks!, _line[i], EdgeFill.Wall, false, color); }
                    }

                    if (c.From == c.To && Lot.ContainsCorner(c.From))
                    {
                        _marks!.Add(new Vector2(c.From.X, c.From.Y), Vector2.one * 0.3f, MadoriAtlas.Body, color);
                    }

                    break;
                case CommandKind.PlaceDoor:
                case CommandKind.PlaceWindow:
                case CommandKind.RemoveOpening:
                    if (Lot.Contains(c.Edge))
                    {
                        var fill = c.Kind == CommandKind.PlaceWindow ? EdgeFill.Window : c.Kind == CommandKind.PlaceDoor ? EdgeFill.Door : house.EdgeAt(c.Edge);
                        DrawEdge(_marks!, c.Edge, fill == EdgeFill.None ? EdgeFill.Door : fill, false, color);
                    }

                    break;
                case CommandKind.PlaceFurniture:
                    DrawPiece(_marks!, b.Rules, c.Furniture, c.From, c.Rotation, color);
                    break;
                case CommandKind.MoveFurniture:
                    if (house.TryGetPiece(c.PieceId, out var moved)) { DrawPiece(_marks!, b.Rules, moved.Kind, c.From, c.Rotation, color); }
                    break;
                case CommandKind.RemoveFurniture:
                    if (house.TryGetPiece(c.PieceId, out var gone))
                    {
                        var type = b.Rules.Furniture[gone.Kind];
                        var size = Footprint.Size(type, gone.Rotation);
                        var center = new Vector2(gone.Origin.X + (size.X / 2f), gone.Origin.Y + (size.Y / 2f));
                        _marks!.Add(center, new Vector2(size.X, size.Y), MadoriAtlas.Frame, color);
                        _marks.Add(center, Vector2.one * 0.5f, MadoriAtlas.Cross, color);
                    }

                    break;
                default:
                    break;
            }
        }
    }
}
