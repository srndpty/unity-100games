using System;
using System.Collections.Generic;
using IntGeometry;

namespace Game.Core
{
    /// <summary>命令の見積もり（プレビューと受付で同じもの）。</summary>
    public readonly struct Plan
    {
        internal Plan(Refusal refusal, long cost, Edit? edit)
        {
            Refusal = refusal;
            Cost = cost;
            Edit = edit;
        }

        public Refusal Refusal { get; }

        /// <summary>払う額（負は払い戻し）。見積もりの前の拒否では 0。</summary>
        public long Cost { get; }

        public bool Accepted => Refusal == Refusal.None;

        internal Edit? Edit { get; }
    }

    /// <summary>
    /// 1 軒の家の編集。命令は「差分（<see cref="Edit"/>）を作る → 写しに当てて不変条件（<see cref="Validate"/>）を確かめる → 予算」の順に受け付け、
    /// 受け付けたら同じ差分を本物に当てて履歴に積む。時間も乱数もなく、初期状態と命令の列だけで状態が決まる。
    /// </summary>
    public sealed class Builder
    {
        private readonly List<Edit> _undo = new();
        private readonly List<Edit> _redo = new();
        private readonly List<Edge> _edges = new();
        private readonly House _house;
        private RoomMap? _rooms;
        private int _roomsVersion = -1;

        public Builder(HouseRules rules, int brief)
        {
            Rules = rules ?? throw new ArgumentNullException(nameof(rules));
            if (brief < 0 || brief >= rules.Briefs.Count) { throw new ArgumentOutOfRangeException(nameof(brief)); }
            BriefIndex = brief;
            _house = new House();
        }

        private Builder(Builder other)
        {
            Rules = other.Rules;
            BriefIndex = other.BriefIndex;
            _house = other._house.Clone();
            _undo.AddRange(other._undo);
            _redo.AddRange(other._redo);
            Spent = other.Spent;
            Finished = other.Finished;
            Version = other.Version;
        }

        public HouseRules Rules { get; }

        public int BriefIndex { get; }

        public Brief Brief => Rules.Briefs[BriefIndex];

        public House House => _house;

        public long Budget => Brief.Budget;

        /// <summary>置いた物の価格の合計（撤去すると全額戻る）。</summary>
        public long Spent { get; private set; }

        public long Remaining => Budget - Spent;

        /// <summary>申告して合格した（以後の編集・取り消しは拒否）。</summary>
        public bool Finished { get; private set; }

        /// <summary>家が変わるたびに増える版（描画のキャッシュの鍵、069）。</summary>
        public int Version { get; private set; }

        public int UndoCount => _undo.Count;

        public int RedoCount => _redo.Count;

        public bool CanUndo => !Finished && _undo.Count > 0;

        public bool CanRedo => !Finished && _redo.Count > 0;

        /// <summary>直前に受け付けた・取り消した・やり直した命令（なければ null）。</summary>
        public Edit? LastEdit { get; private set; }

        /// <summary>部屋と接続（家の版ごとに作り直す派生の状態。ハッシュ・取り消しには入らない）。</summary>
        public RoomMap Rooms
        {
            get
            {
                if (_rooms == null || _roomsVersion != Version)
                {
                    _rooms = RoomMap.Compute(_house, Rules);
                    _roomsVersion = Version;
                }

                return _rooms;
            }
        }

        public Builder Clone() => new(this);

        public Refusal Check(Command command) => Preview(command).Refusal;

        /// <summary>受け付けるか・いくらかかるかの見積もり。状態は変えない。</summary>
        public Plan Preview(Command command)
        {
            if (Finished) { return new Plan(Refusal.Finished, 0, null); }
            var pre = Diff(command, out var edit);
            if (pre != Refusal.None) { return new Plan(pre, 0, null); }
            if (edit!.IsEmpty) { return new Plan(Refusal.Nothing, 0, null); }
            var trial = _house.Clone();
            var reason = edit.Forward(trial, Rules) ? Validate(trial, Rules) : Refusal.Overlap;
            if (reason == Refusal.None && edit.Cost > 0 && Spent + edit.Cost > Budget) { reason = Refusal.OverBudget; }
            return new Plan(reason, edit.Cost, edit);
        }

        public Refusal Apply(Command command)
        {
            var plan = Preview(command);
            if (!plan.Accepted) { return plan.Refusal; }
            var edit = plan.Edit!;
            if (!edit.Forward(_house, Rules)) { throw new InvalidOperationException("見積もりで受け付けた命令を当てられません"); }
            Spent += edit.Cost;
            _undo.Add(edit);
            if (_undo.Count > Rules.HistoryLimit) { _undo.RemoveAt(0); }
            _redo.Clear();
            Changed(edit);
            return Refusal.None;
        }

        public bool Undo()
        {
            if (!CanUndo) { return false; }
            var edit = _undo[_undo.Count - 1];
            _undo.RemoveAt(_undo.Count - 1);
            edit.Backward(_house, Rules);
            Spent -= edit.Cost;
            _redo.Add(edit);
            Changed(edit);
            return true;
        }

        public bool Redo()
        {
            if (!CanRedo) { return false; }
            var edit = _redo[_redo.Count - 1];
            _redo.RemoveAt(_redo.Count - 1);
            if (!edit.Forward(_house, Rules)) { throw new InvalidOperationException("やり直しを当てられません"); }
            Spent += edit.Cost;
            _undo.Add(edit);
            Changed(edit);
            return true;
        }

        /// <summary>依頼の要件ごとの合否（いつでも見られる）。</summary>
        public Evaluation Evaluate() => Evaluation.Of(this);

        /// <summary>完成を申告する。全て合格なら編集を終える（以後の命令は <see cref="Refusal.Finished"/>）。</summary>
        public Evaluation Submit()
        {
            var e = Evaluate();
            if (!Finished && e.Passed)
            {
                Finished = true;
                Version++;
            }

            return e;
        }

        /// <summary>家の中身（床・辺・家具・次の番号・使った額）だけのハッシュ。取り消しで戻ったかの照合と、セーブの往復に使う。</summary>
        public uint HouseHash()
        {
            var h = TileMotion.StateHash.Start();
            h.Mix(Rules.Fingerprint);
            _house.Mix(ref h);
            h.Mix(Spent);
            return h.Value;
        }

        /// <summary>以後の動きを決める状態を全て混ぜたハッシュ（022）：家・依頼・合格・取り消しとやり直しの履歴。部屋（派生の状態）は混ぜない。</summary>
        public uint StateHash()
        {
            var h = TileMotion.StateHash.Start();
            h.Mix(HouseHash());
            h.Mix(BriefIndex);
            h.Mix(Finished);
            h.Mix(_undo.Count);
            foreach (var e in _undo) { e.Mix(ref h); }
            h.Mix(_redo.Count);
            foreach (var e in _redo) { e.Mix(ref h); }
            return h.Value;
        }

        /// <summary>取り消しの履歴を捨てる（セーブの読み込みの後）。</summary>
        internal void ClearHistory()
        {
            _undo.Clear();
            _redo.Clear();
            LastEdit = null;
        }

        /// <summary>
        /// 家の不変条件を確かめ、最初に破れたものの理由を返す（家具を番号順に：床・内側の壁・正面・背面、続いて扉を辺の番号順に：床・家具）。
        /// 重なりは占有の索引に入れるとき（<see cref="House.TryAdd"/>）に検出する。受け付けた後の家ではいつも <see cref="Refusal.None"/>。
        /// </summary>
        public static Refusal Validate(House house, HouseRules rules)
        {
            if (house == null) { throw new ArgumentNullException(nameof(house)); }
            if (rules == null) { throw new ArgumentNullException(nameof(rules)); }
            var cells = new List<Vec2i>();
            var edges = new List<Edge>();
            foreach (var p in house.Pieces)
            {
                var r = ValidatePiece(house, rules, p, cells, edges);
                if (r != Refusal.None) { return r; }
            }

            for (var i = 0; i < Lot.EdgeCount; i++)
            {
                var e = Edge.FromIndex(i);
                if (house.EdgeAt(e) != EdgeFill.Door) { continue; }
                var floorA = house.FloorAt(e.SideA) != FloorKind.None;
                var floorB = house.FloorAt(e.SideB) != FloorKind.None;
                if (!floorA && !floorB) { return Refusal.DoorNeedsFloor; }
                if (house.OccupantAt(e.SideA) != 0 || house.OccupantAt(e.SideB) != 0) { return Refusal.BlocksDoor; }
            }

            return Refusal.None;
        }

        private static Refusal ValidatePiece(House house, HouseRules rules, Piece p, List<Vec2i> cells, List<Edge> edges)
        {
            var type = rules.Furniture[p.Kind];
            Footprint.Cells(type, p.Origin, p.Rotation, cells);
            foreach (var c in cells)
            {
                if (house.FloorAt(c) == FloorKind.None) { return Refusal.NoFloor; }
            }

            Footprint.InnerEdges(type, p.Origin, p.Rotation, edges);
            foreach (var e in edges)
            {
                if (house.HasWall(e)) { return Refusal.SplitByWall; }
            }

            if (type.HasFront)
            {
                Footprint.Side(type, p.Origin, p.Rotation, p.Facing, cells);
                foreach (var c in cells)
                {
                    var front = Lot.Step(c, p.Facing);
                    if (!Lot.Contains(front) || house.FloorAt(front) == FloorKind.None || house.OccupantAt(front) != 0 || house.HasWall(Lot.EdgeToward(c, p.Facing)))
                    {
                        return Refusal.FrontBlocked;
                    }
                }
            }

            if (type.WallBacked)
            {
                // 正面のある家具は背面を壁に付ける。正面のない家具（浴槽など）は向きを問わず、どれか 1 辺の全てが壁ならよい。
                if (type.HasFront)
                {
                    if (!SideAgainstWall(house, type, p, Lot.Opposite(p.Facing), cells)) { return Refusal.NeedsWallBehind; }
                }
                else
                {
                    var any = false;
                    foreach (var f in Lot.Directions)
                    {
                        if (SideAgainstWall(house, type, p, f, cells))
                        {
                            any = true;
                            break;
                        }
                    }

                    if (!any) { return Refusal.NeedsWallSide; }
                }
            }

            return Refusal.None;
        }

        /// <summary>家具の <paramref name="side"/> の側の辺が全て壁か窓。</summary>
        private static bool SideAgainstWall(House house, FurnitureType type, Piece p, Facing side, List<Vec2i> cells)
        {
            Footprint.Side(type, p.Origin, p.Rotation, side, cells);
            foreach (var c in cells)
            {
                if (house.EdgeAt(Lot.EdgeToward(c, side)) is not (EdgeFill.Wall or EdgeFill.Window)) { return false; }
            }

            return true;
        }

        private void Changed(Edit edit)
        {
            LastEdit = edit;
            Version++;
        }

        /// <summary>命令から差分を作る（敷地・種類・番号などの前提だけを見る。家の不変条件は <see cref="Validate"/>）。</summary>
        private Refusal Diff(Command c, out Edit? edit)
        {
            edit = null;
            var cells = new List<Change>();
            var edges = new List<Change>();
            Piece? removed = null;
            Piece? added = null;
            var nextId = _house.NextId;
            long cost = 0;
            switch (c.Kind)
            {
                case CommandKind.PaintFloor:
                case CommandKind.ClearFloor:
                    {
                        var paint = c.Kind == CommandKind.PaintFloor;
                        if (paint && (c.Floor == FloorKind.None || !Enum.IsDefined(typeof(FloorKind), c.Floor))) { return Refusal.Unknown; }
                        if (!Lot.Contains(c.From) || !Lot.Contains(c.To)) { return Refusal.OutOfLot; }
                        var target = paint ? c.Floor : FloorKind.None;
                        for (var y = Math.Min(c.From.Y, c.To.Y); y <= Math.Max(c.From.Y, c.To.Y); y++)
                        {
                            for (var x = Math.Min(c.From.X, c.To.X); x <= Math.Max(c.From.X, c.To.X); x++)
                            {
                                var i = Lot.Cell(new Vec2i(x, y));
                                var before = _house.FloorAt(i);
                                if (before == target) { continue; }
                                cells.Add(new Change(i, (int)before, (int)target));
                                cost += Rules.FloorPrice(target) - Rules.FloorPrice(before);
                            }
                        }

                        break;
                    }

                case CommandKind.BuildWalls:
                case CommandKind.RemoveWalls:
                    {
                        var line = Lot.Line(c.From, c.To, _edges);
                        if (line != Refusal.None) { return line; }
                        var build = c.Kind == CommandKind.BuildWalls;
                        foreach (var e in _edges)
                        {
                            var before = _house.EdgeAt(e);
                            if (build)
                            {
                                if (before != EdgeFill.None) { continue; }
                                edges.Add(new Change(e.Index, (int)before, (int)EdgeFill.Wall));
                                cost += Rules.WallPrice;
                            }
                            else
                            {
                                if (before == EdgeFill.None) { continue; }
                                if (before != EdgeFill.Wall) { return Refusal.HasOpening; }
                                edges.Add(new Change(e.Index, (int)before, (int)EdgeFill.None));
                                cost -= Rules.WallPrice;
                            }
                        }

                        break;
                    }

                case CommandKind.PlaceDoor:
                case CommandKind.PlaceWindow:
                    {
                        if (!Lot.Contains(c.Edge)) { return Refusal.OutOfLot; }
                        var before = _house.EdgeAt(c.Edge);
                        if (before == EdgeFill.None) { return Refusal.NoWall; }
                        if (before != EdgeFill.Wall) { return Refusal.HasOpening; }
                        var after = c.Kind == CommandKind.PlaceDoor ? EdgeFill.Door : EdgeFill.Window;
                        edges.Add(new Change(c.Edge.Index, (int)before, (int)after));
                        cost += Rules.EdgePrice(after) - Rules.EdgePrice(before);
                        break;
                    }

                case CommandKind.RemoveOpening:
                    {
                        if (!Lot.Contains(c.Edge)) { return Refusal.OutOfLot; }
                        var before = _house.EdgeAt(c.Edge);
                        if (before is EdgeFill.Door or EdgeFill.Window)
                        {
                            edges.Add(new Change(c.Edge.Index, (int)before, (int)EdgeFill.Wall));
                            cost += Rules.EdgePrice(EdgeFill.Wall) - Rules.EdgePrice(before);
                        }

                        break;
                    }

                case CommandKind.PlaceFurniture:
                    {
                        if (c.Furniture < 0 || c.Furniture >= Rules.Furniture.Count || c.Rotation < 0 || c.Rotation > 3) { return Refusal.Unknown; }
                        var type = Rules.Furniture[c.Furniture];
                        if (!Footprint.InsideLot(type, c.From, c.Rotation)) { return Refusal.OutOfLot; }
                        var id = nextId;
                        if (c.PieceId != 0)
                        {
                            // 読み込みで番号を決めて置く。
                            if (c.PieceId < 1 || c.PieceId > House.MaxPieceId || _house.TryGetPiece(c.PieceId, out _)) { return Refusal.Unknown; }
                            id = c.PieceId;
                        }
                        else if (id > House.MaxPieceId)
                        {
                            // 番号を使い切った：状態を変える前に拒否する（id + 1 が桁あふれして番号が重なるのを防ぐ）
                            return Refusal.NoMoreIds;
                        }

                        added = new Piece(id, c.Furniture, c.From, c.Rotation);
                        nextId = Math.Max(nextId, id + 1);
                        cost += type.Price;
                        break;
                    }

                case CommandKind.MoveFurniture:
                    {
                        if (c.Rotation < 0 || c.Rotation > 3) { return Refusal.Unknown; }
                        if (!_house.TryGetPiece(c.PieceId, out var old)) { return Refusal.NoSuchPiece; }
                        if (!Footprint.InsideLot(Rules.Furniture[old.Kind], c.From, c.Rotation)) { return Refusal.OutOfLot; }
                        if (old.Origin == c.From && old.Rotation == c.Rotation) { break; }
                        removed = old;
                        added = new Piece(old.Id, old.Kind, c.From, c.Rotation);
                        break;
                    }

                case CommandKind.RemoveFurniture:
                    {
                        if (!_house.TryGetPiece(c.PieceId, out var old)) { return Refusal.NoSuchPiece; }
                        removed = old;
                        cost -= Rules.Furniture[old.Kind].Price;
                        break;
                    }

                default:
                    return Refusal.Unknown;
            }

            edit = new Edit(c, cells, edges, removed, added, _house.NextId, nextId, cost);
            return Refusal.None;
        }
    }
}
