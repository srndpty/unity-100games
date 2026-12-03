using System;
using Game.Core;
using IntGeometry;

namespace Game.App
{
    public enum IntentKind
    {
        /// <summary>キーの押下。</summary>
        Key,

        /// <summary>HUD のボタン・メニューの行・カタログの札のクリック（押したときの画面の版と照合する）。</summary>
        Pick,

        /// <summary>敷地で左ボタンを押した（Flow がその時点の道具と点を覚える）。</summary>
        Press,

        /// <summary>敷地で左ボタンを離した（押したときの道具で 1 つの命令）。</summary>
        Release,

        /// <summary>ドラッグの取り消し（右クリック・敷地の外や HUD の上で離した）。</summary>
        Cancel,
    }

    public enum InputKey
    {
        Up,
        Down,

        /// <summary>Enter：メニューの決定。編集中は完成を申告。</summary>
        Confirm,

        /// <summary>Esc：編集中はドラッグの取り消し（ドラッグしていなければ一時停止）、一時停止では再開。</summary>
        Back,

        /// <summary>R：家具の向きを時計回りに 90°。</summary>
        Rotate,

        /// <summary>Ctrl+Z。</summary>
        Undo,

        /// <summary>Ctrl+Y / Ctrl+Shift+Z。</summary>
        Redo,

        ToolFloor,
        ToolWall,
        ToolDoor,
        ToolWindow,
        ToolFurniture,
        ToolRemove,
    }

    /// <summary>道具（1〜6 のキー・HUD の札）。</summary>
    public enum BuildTool
    {
        Floor,
        Wall,
        Door,
        Window,
        Furniture,
        Remove,
    }

    /// <summary>HUD のボタン。</summary>
    public enum PickTarget
    {
        /// <summary>メニューの行（<see cref="Intent.Value"/> は項目）。</summary>
        Menu,

        /// <summary>道具（<see cref="Intent.Value"/> は <see cref="BuildTool"/>）。</summary>
        Tool,

        /// <summary>床の種類（<see cref="Intent.Value"/> は <see cref="FloorKind"/>）。床の道具に替える。</summary>
        Floor,

        /// <summary>家具の種類（<see cref="Intent.Value"/> はカタログの番号）。家具の道具に替える。</summary>
        Furniture,

        Undo,
        Redo,
        Rotate,

        /// <summary>完成を申告する。</summary>
        Submit,

        /// <summary>遊び方を閉じる。</summary>
        Next,

        /// <summary>依頼の要件の行（<see cref="Intent.Value"/> は行）。条件と足りないものを案内に出す。</summary>
        Requirement,
    }

    /// <summary>
    /// 入力の意図。<see cref="Point"/> は敷地の点（1 マス = <see cref="LotPoint.Scale"/>、左下が原点）。<see cref="Time"/> は起きた時刻（秒、フォーカスの判定だけに使う）。
    /// クリック・押す・離すは押したときの画面の版（<see cref="BuildFlow.PickVersion"/>）を持ち、当てるときに違えば捨てる（033・044）。
    /// 人のドラッグは押す・離す・取り消しの 3 つの意図に分け、道具の選択と同じ列で順に当てる。押した時点の道具を Flow が覚える（063・065）。
    /// </summary>
    public readonly struct Intent : IEquatable<Intent>
    {
        private Intent(IntentKind kind, InputKey key, PickTarget target, int value, Vec2i point, int version, double time)
        {
            Kind = kind;
            Key = key;
            Target = target;
            Value = value;
            Point = point;
            Version = version;
            Time = time;
        }

        public IntentKind Kind { get; }
        public InputKey Key { get; }
        public PickTarget Target { get; }
        public int Value { get; }
        public Vec2i Point { get; }
        public int Version { get; }
        public double Time { get; }

        /// <summary>画面の版と照合する入力。取り消しとキーは照合しない。</summary>
        public bool IsPointer => Kind is IntentKind.Pick or IntentKind.Press or IntentKind.Release;

        /// <summary>フォーカスを戻した前後に起きたら捨てる入力（押す操作。離す・取り消しは捨てない、010）。</summary>
        public bool IsPress => Kind is IntentKind.Pick or IntentKind.Press;

        public static Intent KeyPress(InputKey key, double time = double.NaN) => new(IntentKind.Key, key, default, 0, default, 0, time);

        public static Intent Pick(PickTarget target, int value, int version, double time = double.NaN) => new(IntentKind.Pick, default, target, value, default, version, time);

        public static Intent Press(Vec2i point, int version, double time = double.NaN) => new(IntentKind.Press, default, default, 0, point, version, time);

        public static Intent Release(Vec2i point, int version, double time = double.NaN) => new(IntentKind.Release, default, default, 0, point, version, time);

        public static Intent CancelDrag(double time = double.NaN) => new(IntentKind.Cancel, default, default, 0, default, 0, time);

        public bool Equals(Intent other) =>
            Kind == other.Kind && Key == other.Key && Target == other.Target && Value == other.Value && Point == other.Point && Version == other.Version && Time.Equals(other.Time);

        public override bool Equals(object? obj) => obj is Intent other && Equals(other);

        public override int GetHashCode() => unchecked(((((int)Kind * 397) ^ ((int)Key << 8) ^ ((int)Target << 4) ^ Value) * 397) ^ Point.GetHashCode() ^ (Version << 16));

        public override string ToString() => Kind switch
        {
            IntentKind.Key => $"キー {Key}",
            IntentKind.Pick => $"クリック {Target} {Value}（版 {Version}）",
            IntentKind.Press => $"押す {Point}（版 {Version}）",
            IntentKind.Release => $"離す {Point}（版 {Version}）",
            _ => "取り消し",
        };

        public static bool operator ==(Intent left, Intent right) => left.Equals(right);

        public static bool operator !=(Intent left, Intent right) => !left.Equals(right);
    }

    /// <summary>
    /// 敷地の点（1 マス = <see cref="Scale"/>）からマス・角・辺を決める。描画のプレビュー・Flow・操縦役が同じ関数を使う。
    /// </summary>
    public static class LotPoint
    {
        public const int Scale = 64;

        /// <summary>撤去の道具で辺を指したとみなす距離（1/4 マス）。</summary>
        public const int EdgeGrab = Scale / 4;

        public static Vec2i Cell(Vec2i point) => new(FloorDiv(point.X), FloorDiv(point.Y));

        /// <summary>一番近い角。</summary>
        public static Vec2i Corner(Vec2i point) => new(FloorDiv(point.X + (Scale / 2)), FloorDiv(point.Y + (Scale / 2)));

        /// <summary>点を含むマスの 4 辺のうち一番近い辺（同じ距離なら南・西・北・東の順）。</summary>
        public static Edge NearestEdge(Vec2i point) => NearestEdge(point, out _);

        public static Edge NearestEdge(Vec2i point, out int distance)
        {
            var cell = Cell(point);
            var fx = point.X - (cell.X * Scale);
            var fy = point.Y - (cell.Y * Scale);
            var best = Lot.EdgeToward(cell, Facing.South);
            distance = fy;
            if (fx < distance)
            {
                distance = fx;
                best = Lot.EdgeToward(cell, Facing.West);
            }

            if (Scale - fy < distance)
            {
                distance = Scale - fy;
                best = Lot.EdgeToward(cell, Facing.North);
            }

            if (Scale - fx < distance)
            {
                distance = Scale - fx;
                best = Lot.EdgeToward(cell, Facing.East);
            }

            return best;
        }

        /// <summary>壁の線の終点：押した角から、長い方の軸に沿った角へそろえる（横か縦の線）。</summary>
        public static Vec2i LineEnd(Vec2i fromCorner, Vec2i point)
        {
            var to = Corner(point);
            return Math.Abs(to.X - fromCorner.X) >= Math.Abs(to.Y - fromCorner.Y) ? new Vec2i(to.X, fromCorner.Y) : new Vec2i(fromCorner.X, to.Y);
        }

        /// <summary>マスの中心の点（操縦役とテスト）。</summary>
        public static Vec2i CellCenter(Vec2i cell) => new((cell.X * Scale) + (Scale / 2), (cell.Y * Scale) + (Scale / 2));

        public static Vec2i CornerPoint(Vec2i corner) => new(corner.X * Scale, corner.Y * Scale);

        /// <summary>辺を指す点（辺の中ほど、敷地の中のマスの側へ少し入った所）。</summary>
        public static Vec2i EdgePoint(Edge e)
        {
            const int inset = 4;
            if (e.IsVertical)
            {
                var x = e.X < Lot.Width ? (e.X * Scale) + inset : (e.X * Scale) - inset;
                return new Vec2i(x, (e.Y * Scale) + (Scale / 2));
            }

            var y = e.Y < Lot.Height ? (e.Y * Scale) + inset : (e.Y * Scale) - inset;
            return new Vec2i((e.X * Scale) + (Scale / 2), y);
        }

        private static int FloorDiv(int v) => v >= 0 ? v / Scale : -(((-v) + Scale - 1) / Scale);
    }
}
