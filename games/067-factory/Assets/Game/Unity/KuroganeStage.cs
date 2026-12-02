#nullable enable
using System;
using Game.App;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// 地図の描画（Prefab）。地面（既定の地図から作った 1 枚絵）と、建物・物・印の 3 つの四角形の層（<see cref="QuadLayer"/>）を描画順を分けて持つ。
    /// 毎フレーム Core の状態をそのまま描く（補間しない）。部品の数はマス数から決めた容量で足り、実行時に GameObject を作らない。
    /// 印の層には、機械の状態の点（稼働・原料待ち・出力詰まり）と進みの棒、ボトルネックの工程の枠、重ね表示（Tab）の滞留と状態の色、
    /// 置く・撤去のプレビュー、マウスの下の枠を描く。
    /// </summary>
    public sealed class KuroganeStage : MonoBehaviour
    {
        public const int GroundOrder = 0;
        public const int BuildingOrder = 1;
        public const int ItemOrder = 2;
        public const int MarkOrder = 3;

        /// <summary>1 マスに描く物の上限（コンベヤの 4 個。分岐は 1 個、機械は作りかけ 1 ＋ 出力 2）。</summary>
        public const int ItemsPerCell = 4;

        /// <summary>1 マスに描く印の上限（重ね表示・状態の点・進みの棒 2・ボトルネックの枠・プレビュー 2・マウスの枠）。</summary>
        public const int MarksPerCell = 8;

        public const float ItemSize = 0.30f;
        public const float ProductSize = 0.40f;

        public static readonly Color32 Working = new(90, 214, 102, 255);
        public static readonly Color32 Starved = new(242, 200, 56, 255);
        public static readonly Color32 Blocked = new(240, 78, 64, 255);
        public static readonly Color32 BottleneckFrame = new(255, 150, 40, 255);
        public static readonly Color32 PreviewOk = new(120, 230, 140, 150);
        public static readonly Color32 PreviewNg = new(240, 80, 70, 170);
        public static readonly Color32 HoverFrame = new(255, 255, 255, 200);
        public static readonly Color32 BarBack = new(30, 32, 38, 220);

        [SerializeField] private SpriteRenderer? _ground;
        [SerializeField] private QuadLayer? _buildings;
        [SerializeField] private QuadLayer? _items;
        [SerializeField] private QuadLayer? _marks;

        public SpriteRenderer Ground => _ground!;

        public QuadLayer Buildings => _buildings!;

        public QuadLayer Items => _items!;

        public QuadLayer Marks => _marks!;

        public static int CellCount => FactoryRules.Default.Map.CellCount;

        /// <summary>Prefab の参照と配置の検査（生成と同じ値で照合する、027）。合っていれば null。</summary>
        public string? Mismatch()
        {
            if (_ground == null || _ground.sprite == null || _ground.sortingOrder != GroundOrder) { return "地面がありません"; }

            // Renderer の bounds は Prefab アセットでは決まらないので、スプライトの範囲と置き場所で確かめる
            var b = _ground.sprite.bounds;
            var at = _ground.transform.position;
            if (at.sqrMagnitude > 1e-6f || _ground.transform.lossyScale != Vector3.one || Mathf.Abs(b.min.x) > 0.01f || Mathf.Abs(b.min.y) > 0.01f
                || Mathf.Abs(b.max.x - KuroganeLayout.FieldWidth) > 0.01f || Mathf.Abs(b.max.y - KuroganeLayout.FieldHeight) > 0.01f)
            {
                return $"地面は地図の全体（0, 0）〜（{KuroganeLayout.FieldWidth}, {KuroganeLayout.FieldHeight}）を覆う（{b.min}〜{b.max}、位置 {at}）";
            }

            var layers = new[] { (_buildings, BuildingOrder, CellCount, "建物"), (_items, ItemOrder, CellCount * ItemsPerCell, "物"), (_marks, MarkOrder, CellCount * MarksPerCell, "印") };
            Material? shared = null;
            foreach (var (layer, order, capacity, label) in layers)
            {
                if (layer == null) { return $"{label}の層がありません"; }
                var r = layer.GetComponent<MeshRenderer>();
                if (r == null || r.sortingOrder != order) { return $"{label}の層の描画順は {order}"; }
                if (layer.Capacity < capacity) { return $"{label}の層の容量は {capacity} 以上（{layer.Capacity}）"; }
                if (r.sharedMaterial == null || r.sharedMaterial.mainTexture == null) { return $"{label}の層にタイル帳のマテリアルがありません"; }
                if (shared != null && r.sharedMaterial != shared) { return "3 つの層は同じマテリアル"; }
                shared = r.sharedMaterial;
                if (layer.transform.position.sqrMagnitude > 1e-6f || layer.transform.lossyScale != Vector3.one) { return $"{label}の層は原点・等倍"; }
            }

            return null;
        }

        /// <summary>
        /// 今の Flow を描く。<paramref name="hover"/> はマウスの下のマス（地図の外・HUD の上は −1）、<paramref name="report"/> は計測（ボトルネックの枠に使う。
        /// なければ枠を描かない）。
        /// </summary>
        public void Show(FactoryFlow flow, int hover, FactoryReport? report)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            var run = flow.Screen == FlowScreen.Title || flow.Screen == FlowScreen.HowTo ? null : flow.Run;
            _buildings!.Begin();
            _items!.Begin();
            _marks!.Begin();
            if (run != null)
            {
                var map = run.Rules.Map;
                var bottleneck = report?.Bottleneck;
                for (var cell = 0; cell < map.CellCount; cell++)
                {
                    var b = run.BuildingAt(cell);
                    if (b != null) { ShowBuilding(run, b, flow.Overlay, bottleneck); }
                }

                ShowPreview(flow, run, hover);
                if (map.IsCell(hover)) { _marks.Add(Center(map, hover), Vector2.one, KuroganeAtlas.Frame, Dir.Up, HoverFrame); }
            }

            _buildings.End();
            _items.End();
            _marks.End();
        }

        private void ShowBuilding(FactoryRun run, Building b, bool overlay, Stage? bottleneck)
        {
            var map = run.Rules.Map;
            var c = Center(map, b.Cell);
            _buildings!.Add(c, Vector2.one, KuroganeAtlas.BuildingTile(b.Kind), b.Dir, new Color32(255, 255, 255, 255));
            var forward = KuroganeLayout.Vector(b.Dir);
            switch (b.Kind)
            {
                case BuildingKind.Belt:
                    if (overlay && b.Stall > 0)
                    {
                        var a = (byte)Mathf.Clamp(40 + (b.Stall * 170 / Building.StallScale), 0, 210);
                        _marks!.Add(c, Vector2.one, KuroganeAtlas.Solid, Dir.Up, new Color32(Blocked.r, Blocked.g, Blocked.b, a));
                    }

                    // 毎フレームの描画なので、読み取り専用のリストを foreach で回さない（列挙子が箱に入って割り当てが起きる、027）
                    var items = b.BeltItems;
                    for (var i = 0; i < items.Count; i++) { AddItem(c + (forward * BeltOffset(items[i].Position)), items[i].Item.Kind); }
                    return;
                case BuildingKind.Splitter:
                    if (b.Held is { } held) { AddItem(c, held.Kind); }
                    return;
                default:
                    break;
            }

            // 機械：作りかけ（中央）と出力（出口の側）、状態の点と進みの棒
            if (b.Making is { } making) { AddItem(c, making); }
            // 出力は 2 つまで描く（それより多い分は HUD の詳細に出す）
            for (var i = 0; i < Math.Min(b.Output.Count, 2); i++)
            {
                var side = new Vector2(-forward.y, forward.x) * (i == 0 ? -0.12f : 0.12f);
                AddItem(c + (forward * 0.36f) + side, b.Output[i].Kind);
            }

            var color = StatusColor(b.Status);
            if (overlay)
            {
                _marks!.Add(c, Vector2.one, KuroganeAtlas.Solid, Dir.Up, new Color32(color.r, color.g, color.b, 70));
            }

            _marks!.Add(c + new Vector2(-0.34f, 0.34f), new Vector2(0.2f, 0.2f), KuroganeAtlas.Dot, Dir.Up, color);
            if (run.StageOf(b) is { } stage)
            {
                var duration = run.DurationOf(stage);
                var fill = b.Making == null ? 0f : Mathf.Clamp01(b.Progress / (float)duration);
                var bar = new Vector2(0.80f, 0.08f);
                var barAt = c + new Vector2(0f, -0.42f);
                _marks.Add(barAt, bar, KuroganeAtlas.Solid, Dir.Up, BarBack);
                if (fill > 0f) { _marks.Add(barAt + new Vector2((fill - 1f) * bar.x / 2f, 0f), new Vector2(bar.x * fill, bar.y), KuroganeAtlas.Solid, Dir.Up, Working); }
                if (bottleneck == stage) { _marks.Add(c, Vector2.one * 1.04f, KuroganeAtlas.Frame, Dir.Up, BottleneckFrame); }
            }
        }

        private void ShowPreview(FactoryFlow flow, FactoryRun run, int hover)
        {
            if (flow.Preview(hover) is not { } preview) { return; }
            var map = run.Rules.Map;
            var cmd = preview.Command;
            var ok = preview.Outcome.Accepted;
            var fill = ok ? PreviewOk : PreviewNg;
            switch (cmd.Kind)
            {
                case CommandKind.Remove:
                    {
                        int x0 = Math.Min(map.XOf(cmd.A), map.XOf(cmd.B)), x1 = Math.Max(map.XOf(cmd.A), map.XOf(cmd.B));
                        int y0 = Math.Min(map.YOf(cmd.A), map.YOf(cmd.B)), y1 = Math.Max(map.YOf(cmd.A), map.YOf(cmd.B));
                        for (var y = y0; y <= y1; y++)
                        {
                            for (var x = x0; x <= x1; x++) { _marks!.Add(Center(map, map.CellOf(x, y)), Vector2.one, KuroganeAtlas.Solid, Dir.Up, PreviewNg); }
                        }

                        return;
                    }

                case CommandKind.PlaceBelts:
                    {
                        var path = BeltPath.Cells(map, cmd.A, cmd.B, cmd.HorizontalFirst, cmd.Dir);
                        for (var i = 0; i < path.Count; i++) { Ghost(map, path[i].Cell, BuildingKind.Belt, path[i].Dir, fill); }
                        return;
                    }

                default:
                    Ghost(map, cmd.A, cmd.Building, cmd.Dir, fill);
                    return;
            }
        }

        private void Ghost(FactoryMap map, int cell, BuildingKind kind, Dir dir, Color32 fill)
        {
            var c = Center(map, cell);
            _marks!.Add(c, Vector2.one, KuroganeAtlas.Solid, Dir.Up, fill);
            _marks.Add(c, Vector2.one * 0.9f, KuroganeAtlas.BuildingTile(kind), dir, new Color32(255, 255, 255, 150));
        }

        private void AddItem(Vector2 at, ItemKind kind)
        {
            var size = kind == ItemKind.Product ? ProductSize : ItemSize;
            _items!.Add(at, new Vector2(size, size), KuroganeAtlas.ItemTile(kind), Dir.Up, new Color32(255, 255, 255, 255));
        }

        /// <summary>
        /// コンベヤの上の位置（0〜255）を、マスの中心からの進む向きのずれにする。マスの 0.8 倍に縮めて描くので、終わり（255）で待つ物と
        /// 次のマスの入口（0）の物も 0.2 マス離れる（マスの中の最小の間隔 64 も 0.2 マス。詰まると絵が少し重なり、列に見える）。
        /// </summary>
        public static float BeltOffset(int position) => (((position + 0.5f) / FactoryConfig.CellLength) - 0.5f) * BeltScale;

        public const float BeltScale = 0.8f;

        public static Color32 StatusColor(MachineStatus status) => status switch
        {
            MachineStatus.Working => Working,
            MachineStatus.Blocked => Blocked,
            _ => Starved,
        };

        private static Vector2 Center(FactoryMap map, int cell) => KuroganeLayout.CellCenter(map, cell);
    }
}
