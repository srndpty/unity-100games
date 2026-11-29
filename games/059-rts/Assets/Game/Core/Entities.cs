using System.Collections.Generic;
using System.Collections.ObjectModel;
using IntGeometry;
using TileMotion;

namespace Game.Core
{
    /// <summary>受けた指示の種類。</summary>
    public enum OrderKind
    {
        /// <summary>待機（停止の指示も同じ）。兵は近くの敵を自分から狙う。</summary>
        Idle = 0,
        Move,
        AttackMove,
        Attack,
        Gather,
        Build,
        Resume,
    }

    /// <summary>実行状態の段階（指示を実行している途中のどこにいるか）。</summary>
    public enum JobPhase
    {
        Idle = 0,

        /// <summary>目標の点へ歩いている。</summary>
        Moving,

        /// <summary>攻撃の相手を追っている。</summary>
        Chasing,

        /// <summary>射程の中で攻撃している。</summary>
        Attacking,

        ToNode,
        Mining,
        ToDrop,

        /// <summary>納品先（完成した本拠地）がなくて待っている。</summary>
        WaitingDrop,

        ToSite,
        Constructing,
    }

    /// <summary>受けた指示（不変）。実行の途中の状態は <see cref="Unit"/> の Job の値が持つ。</summary>
    public readonly struct Order
    {
        public Order(OrderKind kind, Vec2i point = default, int target = -1, BuildingKind building = BuildingKind.Base, int cellX = 0, int cellY = 0)
        {
            Kind = kind;
            Point = point;
            Target = target;
            Building = building;
            CellX = cellX;
            CellY = cellY;
        }

        public OrderKind Kind { get; }

        /// <summary>移動・攻撃移動の目標の点（複数で動くときは広げた後の、このユニットの点）。</summary>
        public Vec2i Point { get; }

        /// <summary>攻撃の相手・資源・建設を続ける基礎の ID。</summary>
        public int Target { get; }

        /// <summary>建てる建物と、その左下のマス。</summary>
        public BuildingKind Building { get; }

        public int CellX { get; }

        public int CellY { get; }

        public static Order Idle => default;

        public override string ToString() => $"{Kind}({Point}, {Target}, {Building}, {CellX}, {CellY})";

        internal void MixInto(ref StateHash h)
        {
            h.Mix((int)Kind);
            h.Mix(Point.X);
            h.Mix(Point.Y);
            h.Mix(Target);
            h.Mix((int)Building);
            h.Mix(CellX);
            h.Mix(CellY);
        }
    }

    /// <summary>
    /// ユニット。受けた指示（<see cref="Order"/>）と実行状態（Job：番号・段階・経路・相手・残り Tick）を分けて持つ。
    /// 指示を受けるたびに実行状態を捨てて作り直し、<see cref="JobId"/> を進める。
    /// </summary>
    public sealed class Unit
    {
        internal readonly List<Vec2i> PathPoints = new();

        internal Unit(int id, int side, UnitKind kind, Vec2i position, int hp)
        {
            Id = id;
            Side = side;
            Kind = kind;
            Position = position;
            PreviousPosition = position;
            Hp = hp;
            Waypoints = new ReadOnlyCollection<Vec2i>(PathPoints);
        }

        public int Id { get; }

        public int Side { get; }

        public UnitKind Kind { get; }

        public Vec2i Position { get; internal set; }

        /// <summary>直前の Tick の始めの位置（描画の補間用。以後の動きには使わない）。</summary>
        public Vec2i PreviousPosition { get; internal set; }

        public int Hp { get; internal set; }

        public bool Alive => Hp > 0;

        /// <summary>次に攻撃できるまでの Tick。</summary>
        public int Cooldown { get; internal set; }

        /// <summary>運んでいる資源（量 0 なら何も運んでいない）。</summary>
        public ResourceKind CarryKind { get; internal set; }

        public int CarryAmount { get; internal set; }

        public Order Order { get; internal set; }

        // ---- 実行状態（Job）----

        /// <summary>実行状態の番号（指示を受けるたび・指示を終えるたびに進む）。</summary>
        public long JobId { get; internal set; }

        public JobPhase Phase { get; internal set; }

        /// <summary>攻撃している相手（自分から狙った相手を含む。いなければ -1）。</summary>
        public int TargetId { get; internal set; } = -1;

        /// <summary>採掘している資源（尽きたら次の資源に替わる。いなければ -1）。</summary>
        public int NodeId { get; internal set; } = -1;

        /// <summary>採掘している資源の種類と位置（尽きた後に近くの同じ種類を探す元）。</summary>
        public ResourceKind GatherKind { get; internal set; }

        internal Vec2i GatherCell { get; set; }

        /// <summary>建てている基礎（いなければ -1）。</summary>
        public int SiteId { get; internal set; } = -1;

        /// <summary>採掘の残り Tick。</summary>
        public int Timer { get; internal set; }

        /// <summary>経路の点の列（描画とテスト用）。</summary>
        public IReadOnlyList<Vec2i> Waypoints { get; }

        public int PathIndex { get; internal set; }

        /// <summary>経路を引いたときの格子の版（-1 なら経路なし）。</summary>
        internal int PathVersion { get; set; } = -1;

        /// <summary>経路を引いたときの目標の点。</summary>
        internal Vec2i PathGoal { get; set; }

        internal bool PathToRect { get; set; }

        /// <summary>経路が目標（点のマス、または矩形の隣）に届いたか。届かなければ行ける中で最も近い所までの経路。</summary>
        public bool PathReached { get; internal set; }

        internal CellRect PathRect { get; set; }

        internal int BestDistance { get; set; } = int.MaxValue;

        internal int StuckTicks { get; set; }

        /// <summary>詰まって経路を引き直した回数。</summary>
        public int Repaths { get; internal set; }

        /// <summary>この Tick に経路に沿って動こうとしたか（押し合いで押されにくさが変わる）。</summary>
        public bool Moving { get; internal set; }

        /// <summary>この Tick に向いた向き（描画用。動かなければ前の値）。</summary>
        public Vec2i Facing { get; internal set; } = new(1, 0);

        internal void ClearPath()
        {
            PathPoints.Clear();
            PathIndex = 0;
            PathVersion = -1;
        }

        internal void MixInto(ref StateHash h)
        {
            h.Mix(Id);
            h.Mix(Side);
            h.Mix((int)Kind);
            h.Mix(Position.X);
            h.Mix(Position.Y);
            h.Mix(Hp);
            h.Mix(Cooldown);
            h.Mix((int)CarryKind);
            h.Mix(CarryAmount);
            Order.MixInto(ref h);
            h.Mix(JobId);
            h.Mix((int)Phase);
            h.Mix(TargetId);
            h.Mix(NodeId);
            h.Mix((int)GatherKind);
            h.Mix(GatherCell.X);
            h.Mix(GatherCell.Y);
            h.Mix(SiteId);
            h.Mix(Timer);
            h.Mix(PathPoints.Count);
            foreach (var p in PathPoints)
            {
                h.Mix(p.X);
                h.Mix(p.Y);
            }

            h.Mix(PathIndex);
            h.Mix(PathVersion);
            h.Mix(PathGoal.X);
            h.Mix(PathGoal.Y);
            h.Mix(PathToRect);
            h.Mix(PathReached);
            h.Mix(BestDistance);
            h.Mix(StuckTicks);
            h.Mix(Repaths);
            h.Mix(Facing.X);
            h.Mix(Facing.Y);
        }
    }

    /// <summary>建物（完成前は基礎）。</summary>
    public sealed class Building
    {
        internal Building(int id, int side, BuildingKind kind, CellRect rect, int hp, bool complete)
        {
            Id = id;
            Side = side;
            Kind = kind;
            Rect = rect;
            Hp = hp;
            Complete = complete;
        }

        public int Id { get; }

        public int Side { get; }

        public BuildingKind Kind { get; }

        public CellRect Rect { get; }

        public int Hp { get; internal set; }

        public bool Alive => Hp > 0;

        public bool Complete { get; internal set; }

        /// <summary>建設の進み（Tick）。</summary>
        public int Progress { get; internal set; }

        /// <summary>この Tick に建設した作業員の数。</summary>
        public int Builders { get; internal set; }

        public Production Queue { get; } = new();

        internal void MixInto(ref StateHash h)
        {
            h.Mix(Id);
            h.Mix(Side);
            h.Mix((int)Kind);
            h.Mix(Rect.X);
            h.Mix(Rect.Y);
            h.Mix(Rect.Width);
            h.Mix(Hp);
            h.Mix(Complete);
            h.Mix(Progress);
            Queue.MixInto(ref h);
        }
    }

    /// <summary>資源のマス（尽きたら消えて通れるようになる）。</summary>
    public sealed class ResourceNode
    {
        internal ResourceNode(int id, ResourceKind kind, int x, int y, int amount)
        {
            Id = id;
            Kind = kind;
            X = x;
            Y = y;
            Amount = amount;
        }

        public int Id { get; }

        public ResourceKind Kind { get; }

        public int X { get; }

        public int Y { get; }

        public CellRect Rect => new(X, Y, 1, 1);

        public int Amount { get; internal set; }

        internal void MixInto(ref StateHash h)
        {
            h.Mix(Id);
            h.Mix((int)Kind);
            h.Mix(X);
            h.Mix(Y);
            h.Mix(Amount);
        }
    }
}
