using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using IntGeometry;
using TileMotion;

namespace Game.Core
{
    public enum CommandKind
    {
        /// <summary>矩形のマスに床を張る（同じ種類のマスは飛ばす、違う種類は張り替える）。</summary>
        PaintFloor,

        /// <summary>矩形のマスの床をはがす。</summary>
        ClearFloor,

        /// <summary>角から角への直線に壁を建てる（既にある辺は飛ばす）。</summary>
        BuildWalls,

        /// <summary>角から角への直線の壁を壊す（壁のない辺は飛ばす）。</summary>
        RemoveWalls,

        PlaceDoor,
        PlaceWindow,

        /// <summary>扉・窓を外して壁に戻す。</summary>
        RemoveOpening,

        PlaceFurniture,
        MoveFurniture,
        RemoveFurniture,
    }

    /// <summary>拒否の理由。<see cref="None"/> 以外では状態・予算・履歴・ハッシュを変えない。判定はこの順（README に固定）。</summary>
    public enum Refusal
    {
        None,

        /// <summary>申告して合格した後（編集は終わった）。</summary>
        Finished,

        /// <summary>未知の家具・床の種類・向き・命令。</summary>
        Unknown,

        /// <summary>敷地の外。</summary>
        OutOfLot,

        /// <summary>壁の線が横でも縦でもない。</summary>
        NotStraight,

        /// <summary>その番号の家具がない。</summary>
        NoSuchPiece,

        /// <summary>扉・窓を置く辺に壁がない。</summary>
        NoWall,

        /// <summary>その辺には既に扉か窓がある。</summary>
        HasOpening,

        /// <summary>何も変わらない（全て既にある・はがす物がない）。</summary>
        Nothing,

        /// <summary>他の家具と重なる。</summary>
        Overlap,

        /// <summary>家具の下に床がない。</summary>
        NoFloor,

        /// <summary>家具の内側に壁がある（家具を壁が割る）。</summary>
        SplitByWall,

        /// <summary>家具の正面が空いた床でない・間に壁がある。</summary>
        FrontBlocked,

        /// <summary>正面のある壁付けの家具の背面に壁がない。</summary>
        NeedsWallBehind,

        /// <summary>正面のない壁付けの家具の、どの辺も壁に付いていない（1 辺の全てが壁か窓であればよい）。</summary>
        NeedsWallSide,

        /// <summary>扉の両側とも床がない（扉は少なくとも片側に床が要る）。</summary>
        DoorNeedsFloor,

        /// <summary>扉の前のマスに家具がある。</summary>
        BlocksDoor,

        /// <summary>家具の番号を使い切った（<see cref="House.MaxPieceId"/> まで）。</summary>
        NoMoreIds,

        /// <summary>予算を超える。</summary>
        OverBudget,
    }

    /// <summary>プレイヤーの命令（値）。受付は <see cref="Builder.Check"/>、適用は <see cref="Builder.Apply"/>。</summary>
    public readonly struct Command : IEquatable<Command>
    {
        private Command(CommandKind kind, Vec2i from, Vec2i to, Edge edge, FloorKind floor, int furniture, int rotation, int pieceId)
        {
            Kind = kind;
            From = from;
            To = to;
            Edge = edge;
            Floor = floor;
            Furniture = furniture;
            Rotation = rotation;
            PieceId = pieceId;
        }

        public CommandKind Kind { get; }

        /// <summary>床は矩形の対角のマス、壁は線の端の角、家具は置く左下のマス。</summary>
        public Vec2i From { get; }

        public Vec2i To { get; }

        public Edge Edge { get; }

        public FloorKind Floor { get; }

        /// <summary>家具の種類（カタログの番号）。</summary>
        public int Furniture { get; }

        public int Rotation { get; }

        public int PieceId { get; }

        public static Command PaintFloor(Vec2i a, Vec2i b, FloorKind kind) => new(CommandKind.PaintFloor, a, b, default, kind, 0, 0, 0);

        public static Command ClearFloor(Vec2i a, Vec2i b) => new(CommandKind.ClearFloor, a, b, default, FloorKind.None, 0, 0, 0);

        public static Command BuildWalls(Vec2i fromCorner, Vec2i toCorner) => new(CommandKind.BuildWalls, fromCorner, toCorner, default, FloorKind.None, 0, 0, 0);

        public static Command RemoveWalls(Vec2i fromCorner, Vec2i toCorner) => new(CommandKind.RemoveWalls, fromCorner, toCorner, default, FloorKind.None, 0, 0, 0);

        public static Command PlaceDoor(Edge edge) => new(CommandKind.PlaceDoor, default, default, edge, FloorKind.None, 0, 0, 0);

        public static Command PlaceWindow(Edge edge) => new(CommandKind.PlaceWindow, default, default, edge, FloorKind.None, 0, 0, 0);

        public static Command RemoveOpening(Edge edge) => new(CommandKind.RemoveOpening, default, default, edge, FloorKind.None, 0, 0, 0);

        public static Command PlaceFurniture(int kind, Vec2i origin, int rotation) => new(CommandKind.PlaceFurniture, origin, origin, default, FloorKind.None, kind, rotation, 0);

        public static Command MoveFurniture(int pieceId, Vec2i origin, int rotation) => new(CommandKind.MoveFurniture, origin, origin, default, FloorKind.None, 0, rotation, pieceId);

        public static Command RemoveFurniture(int pieceId) => new(CommandKind.RemoveFurniture, default, default, default, FloorKind.None, 0, 0, pieceId);

        /// <summary>番号を決めて置く（セーブの読み込み専用）。</summary>
        internal static Command PlaceFurnitureAs(int pieceId, int kind, Vec2i origin, int rotation) => new(CommandKind.PlaceFurniture, origin, origin, default, FloorKind.None, kind, rotation, pieceId);

        public bool Equals(Command other) =>
            Kind == other.Kind && From == other.From && To == other.To && Edge == other.Edge && Floor == other.Floor &&
            Furniture == other.Furniture && Rotation == other.Rotation && PieceId == other.PieceId;

        public override bool Equals(object? obj) => obj is Command other && Equals(other);

        public override int GetHashCode() => unchecked((((((int)Kind * 397) ^ From.GetHashCode()) * 397) ^ To.GetHashCode()) * 397) ^ Edge.GetHashCode() ^ (Furniture << 8) ^ (Rotation << 4) ^ PieceId;

        public override string ToString() => Kind switch
        {
            CommandKind.PaintFloor => $"床 {Floor} {From}-{To}",
            CommandKind.ClearFloor => $"床をはがす {From}-{To}",
            CommandKind.BuildWalls => $"壁 {From}-{To}",
            CommandKind.RemoveWalls => $"壁を壊す {From}-{To}",
            CommandKind.PlaceDoor => $"扉 {Edge}",
            CommandKind.PlaceWindow => $"窓 {Edge}",
            CommandKind.RemoveOpening => $"扉・窓を外す {Edge}",
            CommandKind.PlaceFurniture => $"家具 {Furniture} {From} 向き {Rotation}",
            CommandKind.MoveFurniture => $"動かす #{PieceId} {From} 向き {Rotation}",
            CommandKind.RemoveFurniture => $"撤去 #{PieceId}",
            _ => Kind.ToString(),
        };

        public static bool operator ==(Command left, Command right) => left.Equals(right);

        public static bool operator !=(Command left, Command right) => !left.Equals(right);
    }

    /// <summary>1 つの値の前と後（マス・辺の番号と中身）。</summary>
    public readonly struct Change
    {
        public Change(int index, int before, int after)
        {
            Index = index;
            Before = before;
            After = after;
        }

        public int Index { get; }
        public int Before { get; }
        public int After { get; }
    }

    /// <summary>
    /// 1 つの命令が変えたもの（取り消しの記録）。マスと辺の前後の値、撤去した家具・加えた家具、番号の前後、費用。
    /// Undo は後 → 前の値を、Redo は前 → 後の値を当て直す。命令を実行し直さないので、Redo の時点で受付が別の結論になることはない。
    /// </summary>
    public sealed class Edit
    {
        internal Edit(Command command, List<Change> cells, List<Change> edges, Piece? removed, Piece? added, int nextIdBefore, int nextIdAfter, long cost)
        {
            Command = command;
            Cells = new ReadOnlyCollection<Change>(cells);
            Edges = new ReadOnlyCollection<Change>(edges);
            Removed = removed;
            Added = added;
            NextIdBefore = nextIdBefore;
            NextIdAfter = nextIdAfter;
            Cost = cost;
        }

        public Command Command { get; }
        public IReadOnlyList<Change> Cells { get; }
        public IReadOnlyList<Change> Edges { get; }
        public Piece? Removed { get; }
        public Piece? Added { get; }
        public int NextIdBefore { get; }
        public int NextIdAfter { get; }

        /// <summary>払った額（撤去・はがすは負＝払い戻し）。</summary>
        public long Cost { get; }

        public bool IsEmpty => Cells.Count == 0 && Edges.Count == 0 && Removed == null && Added == null;

        /// <summary>前 → 後。家具を加える前に撤去する（動かすは同じ番号の撤去と追加）。加えられなければ false（重なり）。</summary>
        internal bool Forward(House house, HouseRules rules)
        {
            if (Removed is Piece r) { house.Remove(r.Id, rules); }
            foreach (var c in Cells) { house.SetFloor(c.Index, (FloorKind)c.After); }
            foreach (var e in Edges) { house.SetEdge(e.Index, (EdgeFill)e.After); }
            house.NextId = NextIdAfter;
            return Added is not Piece a || house.TryAdd(a, rules);
        }

        /// <summary>後 → 前（逆の順）。</summary>
        internal void Backward(House house, HouseRules rules)
        {
            if (Added is Piece a) { house.Remove(a.Id, rules); }
            foreach (var e in Edges) { house.SetEdge(e.Index, (EdgeFill)e.Before); }
            foreach (var c in Cells) { house.SetFloor(c.Index, (FloorKind)c.Before); }
            house.NextId = NextIdBefore;
            if (Removed is Piece r && !house.TryAdd(r, rules)) { throw new InvalidOperationException($"取り消しで家具 #{r.Id} を戻せません"); }
        }

        internal void Mix(ref StateHash h)
        {
            h.Mix((int)Command.Kind);
            h.Mix(Cells.Count);
            foreach (var c in Cells)
            {
                h.Mix(c.Index);
                h.Mix(c.Before);
                h.Mix(c.After);
            }

            h.Mix(Edges.Count);
            foreach (var e in Edges)
            {
                h.Mix(e.Index);
                h.Mix(e.Before);
                h.Mix(e.After);
            }

            MixPiece(ref h, Removed);
            MixPiece(ref h, Added);
            h.Mix(NextIdBefore);
            h.Mix(NextIdAfter);
            h.Mix(Cost);
        }

        private static void MixPiece(ref StateHash h, Piece? p)
        {
            h.Mix(p.HasValue);
            if (p is Piece v)
            {
                h.Mix(v.Id);
                h.Mix(v.Kind);
                h.Mix(v.Origin.X);
                h.Mix(v.Origin.Y);
                h.Mix(v.Rotation);
            }
        }
    }
}
