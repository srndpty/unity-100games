using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using IntGeometry;
using TileMotion;

namespace Game.Core
{
    /// <summary>置いた家具 1 つ。<see cref="Origin"/> は占めるマスの左下、<see cref="Rotation"/> は 0〜3（南から時計回り）。</summary>
    public readonly struct Piece : IEquatable<Piece>
    {
        public Piece(int id, int kind, Vec2i origin, int rotation)
        {
            Id = id;
            Kind = kind;
            Origin = origin;
            Rotation = rotation;
        }

        public int Id { get; }
        public int Kind { get; }
        public Vec2i Origin { get; }
        public int Rotation { get; }
        public Facing Facing => (Facing)Rotation;

        public bool Equals(Piece other) => Id == other.Id && Kind == other.Kind && Origin == other.Origin && Rotation == other.Rotation;

        public override bool Equals(object? obj) => obj is Piece other && Equals(other);

        public override int GetHashCode() => unchecked((((((Id * 397) ^ Kind) * 397) ^ Origin.GetHashCode()) * 4) + Rotation);

        public override string ToString() => $"#{Id} 種類 {Kind} {Origin} 向き {Facing}";

        public static bool operator ==(Piece left, Piece right) => left.Equals(right);

        public static bool operator !=(Piece left, Piece right) => !left.Equals(right);
    }

    /// <summary>
    /// 家具の占めるマスと、正面・背面・内側の辺。回転が奇数なら幅と奥行きを入れ替える。
    /// 描画・プレビュー・受付が全てこの関数を使う（068：描画と規則で同じ関数）。
    /// </summary>
    public static class Footprint
    {
        public static Vec2i Size(FurnitureType type, int rotation)
        {
            if (type == null) { throw new ArgumentNullException(nameof(type)); }
            return (rotation & 1) == 0 ? new Vec2i(type.Width, type.Depth) : new Vec2i(type.Depth, type.Width);
        }

        public static void Cells(FurnitureType type, Vec2i origin, int rotation, List<Vec2i> into)
        {
            if (into == null) { throw new ArgumentNullException(nameof(into)); }
            into.Clear();
            var size = Size(type, rotation);
            for (var y = 0; y < size.Y; y++)
            {
                for (var x = 0; x < size.X; x++) { into.Add(new Vec2i(origin.X + x, origin.Y + y)); }
            }
        }

        public static bool InsideLot(FurnitureType type, Vec2i origin, int rotation)
        {
            var size = Size(type, rotation);
            return Lot.Contains(origin) && Lot.Contains(new Vec2i(origin.X + size.X - 1, origin.Y + size.Y - 1));
        }

        /// <summary>辺 f に接する家具のマスの列（正面なら向き、背面なら向きの反対）。</summary>
        public static void Side(FurnitureType type, Vec2i origin, int rotation, Facing f, List<Vec2i> into)
        {
            if (into == null) { throw new ArgumentNullException(nameof(into)); }
            into.Clear();
            var size = Size(type, rotation);
            switch (f)
            {
                case Facing.South:
                    for (var x = 0; x < size.X; x++) { into.Add(new Vec2i(origin.X + x, origin.Y)); }
                    break;
                case Facing.North:
                    for (var x = 0; x < size.X; x++) { into.Add(new Vec2i(origin.X + x, origin.Y + size.Y - 1)); }
                    break;
                case Facing.West:
                    for (var y = 0; y < size.Y; y++) { into.Add(new Vec2i(origin.X, origin.Y + y)); }
                    break;
                case Facing.East:
                    for (var y = 0; y < size.Y; y++) { into.Add(new Vec2i(origin.X + size.X - 1, origin.Y + y)); }
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(f));
            }
        }

        /// <summary>家具の内側の辺（占めるマスどうしの間）。ここに壁があると家具を割る。</summary>
        public static void InnerEdges(FurnitureType type, Vec2i origin, int rotation, List<Edge> into)
        {
            if (into == null) { throw new ArgumentNullException(nameof(into)); }
            into.Clear();
            var size = Size(type, rotation);
            for (var y = 0; y < size.Y; y++)
            {
                for (var x = 1; x < size.X; x++) { into.Add(Edge.Vertical(origin.X + x, origin.Y + y)); }
            }

            for (var y = 1; y < size.Y; y++)
            {
                for (var x = 0; x < size.X; x++) { into.Add(Edge.Horizontal(origin.X + x, origin.Y + y)); }
            }
        }
    }

    /// <summary>
    /// 家の状態：床（マス）・辺（壁・扉・窓）・家具の一覧と占有の索引。変更は <see cref="Builder"/> の受付だけが行う（internal）。
    /// 占有の索引は家具の追加・撤去のたびに更新し、テストで一覧から作り直した索引と照合する。
    /// </summary>
    public sealed class House
    {
        private readonly FloorKind[] _floor = new FloorKind[Lot.CellCount];
        private readonly EdgeFill[] _edges = new EdgeFill[Lot.EdgeCount];
        private readonly int[] _occupant = new int[Lot.CellCount];
        private readonly List<Piece> _pieces = new();
        private readonly List<Vec2i> _scratch = new();

        internal House()
        {
            NextId = 1;
            Pieces = new ReadOnlyCollection<Piece>(_pieces);
        }

        private House(House other)
            : this()
        {
            Array.Copy(other._floor, _floor, _floor.Length);
            Array.Copy(other._edges, _edges, _edges.Length);
            Array.Copy(other._occupant, _occupant, _occupant.Length);
            _pieces.AddRange(other._pieces);
            NextId = other.NextId;
        }

        /// <summary>家具の番号の上限。番号は 1〜これで、使い切ったら置く命令を拒否する（セーブの値も同じ範囲に限る。番号の加算は桁あふれしない）。</summary>
        public const int MaxPieceId = 1_000_000;

        /// <summary>次に置く家具の番号（1〜<see cref="MaxPieceId"/> + 1。上限 + 1 なら使い切り）。</summary>
        public int NextId { get; internal set; }

        /// <summary>置いた家具（番号の昇順）。</summary>
        public IReadOnlyList<Piece> Pieces { get; }

        public FloorKind FloorAt(Vec2i cell) => Lot.Contains(cell) ? _floor[Lot.Cell(cell)] : FloorKind.None;

        public EdgeFill EdgeAt(Edge e) => Lot.Contains(e) ? _edges[e.Index] : EdgeFill.None;

        /// <summary>マスを占める家具の番号（なければ 0）。</summary>
        public int OccupantAt(Vec2i cell) => Lot.Contains(cell) ? _occupant[Lot.Cell(cell)] : 0;

        public bool HasWall(Edge e) => EdgeAt(e) != EdgeFill.None;

        public bool TryGetPiece(int id, out Piece piece)
        {
            var i = IndexOf(id);
            piece = i >= 0 ? _pieces[i] : default;
            return i >= 0;
        }

        /// <summary>占有の索引の写し（テストの照合用）。</summary>
        public int[] OccupancySnapshot() => (int[])_occupant.Clone();

        /// <summary>家具の一覧から作り直した占有の索引（重なりがあれば後の番号が上書きする）。</summary>
        public int[] RebuildOccupancy(HouseRules rules)
        {
            if (rules == null) { throw new ArgumentNullException(nameof(rules)); }
            var map = new int[Lot.CellCount];
            var cells = new List<Vec2i>();
            foreach (var p in _pieces)
            {
                Footprint.Cells(rules.Furniture[p.Kind], p.Origin, p.Rotation, cells);
                foreach (var c in cells) { map[Lot.Cell(c)] = p.Id; }
            }

            return map;
        }

        internal House Clone() => new(this);

        internal FloorKind FloorAt(int index) => _floor[index];

        internal EdgeFill EdgeAt(int index) => _edges[index];

        internal void SetFloor(int index, FloorKind kind) => _floor[index] = kind;

        internal void SetEdge(int index, EdgeFill fill) => _edges[index] = fill;

        /// <summary>家具を加える。占めるマスが敷地の外か既に占められていれば何も変えずに false（重なりの検出）。</summary>
        internal bool TryAdd(Piece piece, HouseRules rules)
        {
            if (IndexOf(piece.Id) >= 0) { throw new InvalidOperationException($"家具 #{piece.Id} は既にあります"); }
            var type = rules.Furniture[piece.Kind];
            if (!Footprint.InsideLot(type, piece.Origin, piece.Rotation)) { return false; }
            Footprint.Cells(type, piece.Origin, piece.Rotation, _scratch);
            foreach (var c in _scratch)
            {
                if (_occupant[Lot.Cell(c)] != 0) { return false; }
            }

            foreach (var c in _scratch) { _occupant[Lot.Cell(c)] = piece.Id; }
            var at = 0;
            while (at < _pieces.Count && _pieces[at].Id < piece.Id) { at++; }
            _pieces.Insert(at, piece);
            return true;
        }

        internal void Remove(int id, HouseRules rules)
        {
            var i = IndexOf(id);
            if (i < 0) { throw new InvalidOperationException($"家具 #{id} はありません"); }
            var p = _pieces[i];
            Footprint.Cells(rules.Furniture[p.Kind], p.Origin, p.Rotation, _scratch);
            foreach (var c in _scratch) { _occupant[Lot.Cell(c)] = 0; }
            _pieces.RemoveAt(i);
        }

        /// <summary>置いた物の価格の合計（使った額の不変条件の照合用）。</summary>
        public long TotalPrice(HouseRules rules)
        {
            if (rules == null) { throw new ArgumentNullException(nameof(rules)); }
            long sum = 0;
            foreach (var f in _floor) { sum += rules.FloorPrice(f); }
            foreach (var e in _edges) { sum += rules.EdgePrice(e); }
            foreach (var p in _pieces) { sum += rules.Furniture[p.Kind].Price; }
            return sum;
        }

        internal void Mix(ref StateHash h)
        {
            foreach (var f in _floor) { h.Mix((int)f); }
            foreach (var e in _edges) { h.Mix((int)e); }
            h.Mix(_pieces.Count);
            foreach (var p in _pieces)
            {
                h.Mix(p.Id);
                h.Mix(p.Kind);
                h.Mix(p.Origin.X);
                h.Mix(p.Origin.Y);
                h.Mix(p.Rotation);
            }

            h.Mix(NextId);
        }

        private int IndexOf(int id)
        {
            for (var i = 0; i < _pieces.Count; i++)
            {
                if (_pieces[i].Id == id) { return i; }
            }

            return -1;
        }
    }
}
