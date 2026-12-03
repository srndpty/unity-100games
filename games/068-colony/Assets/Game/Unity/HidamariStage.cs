#nullable enable
using System;
using Game.App;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// 地図の描画（Prefab）。地面（既定の地図から作った 1 枚絵）と、設備・物・夜・印の 4 つの四角形の層（<see cref="QuadLayer"/>）を描画順を分けて持つ。
    /// 毎フレーム Core の状態をそのまま描く（補間しない）。部品の数はマス数から決めた容量で足り、実行時に GameObject を作らない。
    /// 設備の層には区画・完成した設備・設計図（青く透ける）、物の層には木・作物・物の山・住民（運んでいる物・眠り・飢えの印・選んだ印）、
    /// 夜の層には明かりの届かないマスの暗がり、印の層には伐採の印・建設と作業の進みの棒・置く／取消のプレビュー・マウスの下の枠を描く。
    /// プレイ前の Scene ビューでも配置が見えるよう、シーン生成が試合の始めの状態（<see cref="ShowStart"/>）を 4 層の Mesh に焼いて Prefab に保存する。
    /// 実行時は各層が自分の Mesh に差し替えて描く。
    /// </summary>
    public sealed class HidamariStage : MonoBehaviour
    {
        public const int GroundOrder = 0;
        public const int StructureOrder = 1;
        public const int ThingOrder = 2;
        public const int NightOrder = 3;
        public const int MarkOrder = 4;

        /// <summary>1 マスに描く設備の上限（床・区画と、その上の設備か設計図）。</summary>
        public const int StructuresPerCell = 2;

        /// <summary>1 マスに描く物の上限（木か作物と物の山）。住民の分は <see cref="ColonistQuads"/> で足す。</summary>
        public const int ThingsPerCell = 2;

        /// <summary>住民 1 人に描く四角形の上限（選んだ印・体・運んでいる物・眠りか飢えの印）。</summary>
        public const int ColonistQuads = 4;

        /// <summary>1 マスに描く印の上限（伐採の印・進みの棒 2・納めた木材の棒 2・プレビュー・マウスの枠）。</summary>
        public const int MarksPerCell = 7;

        public static readonly Color32 White = new(255, 255, 255, 255);
        public static readonly Color32 BlueprintTint = new(120, 190, 255, 170);
        public static readonly Color32 NightShade = new(10, 16, 48, 150);
        public static readonly Color32 PreviewOk = new(120, 230, 140, 110);
        public static readonly Color32 PreviewNg = new(240, 80, 70, 130);
        public static readonly Color32 HoverFrame = new(255, 255, 255, 200);
        public static readonly Color32 BarBack = new(30, 32, 38, 220);
        public static readonly Color32 WorkBar = new(110, 220, 110, 255);
        public static readonly Color32 WoodBar = new(232, 176, 90, 255);
        public static readonly Color32 SelectRing = new(255, 226, 90, 255);
        public static readonly Color32 StarvingMark = new(240, 70, 60, 255);
        public static readonly Color32 Collapsed = new(120, 120, 128, 255);

        /// <summary>住民の色（番号順）。HUD の札も同じ色を使う。</summary>
        public static readonly Color32[] ColonistColors = { new(242, 150, 70, 255), new(80, 200, 190, 255), new(170, 130, 230, 255) };

        [SerializeField] private SpriteRenderer? _ground;
        [SerializeField] private QuadLayer? _structures;
        [SerializeField] private QuadLayer? _things;
        [SerializeField] private QuadLayer? _night;
        [SerializeField] private QuadLayer? _marks;

        public SpriteRenderer Ground => _ground!;

        public QuadLayer Structures => _structures!;

        public QuadLayer Things => _things!;

        public QuadLayer Night => _night!;

        public QuadLayer Marks => _marks!;

        public static int CellCount => ColonyRules.Default.Map.CellCount;

        public static int ThingCapacity => (CellCount * ThingsPerCell) + (ColonyConfig.ColonistCount * ColonistQuads);

        /// <summary>Prefab の参照と配置の検査（生成と同じ値で照合する、027）。合っていれば null。</summary>
        public string? Mismatch()
        {
            if (_ground == null || _ground.sprite == null || _ground.sortingOrder != GroundOrder) { return "地面がありません"; }
            var b = _ground.sprite.bounds;
            var at = _ground.transform.position;
            if (at.sqrMagnitude > 1e-6f || _ground.transform.lossyScale != Vector3.one || Mathf.Abs(b.min.x) > 0.01f || Mathf.Abs(b.min.y) > 0.01f
                || Mathf.Abs(b.max.x - HidamariLayout.FieldWidth) > 0.01f || Mathf.Abs(b.max.y - HidamariLayout.FieldHeight) > 0.01f)
            {
                return $"地面は地図の全体（0, 0）〜（{HidamariLayout.FieldWidth}, {HidamariLayout.FieldHeight}）を覆う（{b.min}〜{b.max}、位置 {at}）";
            }

            var layers = new[]
            {
                (_structures, StructureOrder, CellCount * StructuresPerCell, "設備"),
                (_things, ThingOrder, ThingCapacity, "物"),
                (_night, NightOrder, CellCount, "夜"),
                (_marks, MarkOrder, CellCount * MarksPerCell, "印"),
            };
            Material? shared = null;
            foreach (var (layer, order, capacity, label) in layers)
            {
                if (layer == null) { return $"{label}の層がありません"; }
                var r = layer.GetComponent<MeshRenderer>();
                if (r == null || r.sortingOrder != order) { return $"{label}の層の描画順は {order}"; }
                if (layer.Capacity < capacity) { return $"{label}の層の容量は {capacity} 以上（{layer.Capacity}）"; }
                if (r.sharedMaterial == null || r.sharedMaterial.mainTexture == null) { return $"{label}の層にタイル帳のマテリアルがありません"; }
                if (shared != null && r.sharedMaterial != shared) { return "4 つの層は同じマテリアル"; }
                shared = r.sharedMaterial;
                if (layer.transform.position.sqrMagnitude > 1e-6f || layer.transform.lossyScale != Vector3.one) { return $"{label}の層は原点・等倍"; }
            }

            return null;
        }

        /// <summary>今の Flow を描く。<paramref name="hover"/> はマウスの下のマス（地図の外・HUD の上は −1）。</summary>
        public void Show(ColonyFlow flow, int hover)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            var run = flow.Screen == FlowScreen.Title || flow.Screen == FlowScreen.HowTo ? null : flow.Run;
            Draw(run, flow, flow.Selected, hover);
        }

        /// <summary>試合の始めの状態を、選択・プレビュー・マウスの枠なしで描く（シーン生成が Prefab に焼く初期表示）。</summary>
        public void ShowStart(ColonyRun run) => Draw(run ?? throw new ArgumentNullException(nameof(run)), null, -1, -1);

        private void Draw(ColonyRun? run, ColonyFlow? flow, int selected, int hover)
        {
            _structures!.Begin();
            _things!.Begin();
            _night!.Begin();
            _marks!.Begin();
            if (run != null)
            {
                var map = run.Rules.Map;
                for (var cell = 0; cell < map.CellCount; cell++)
                {
                    ShowCell(run, cell);
                    if (run.IsNight && !run.LitByTorch(cell)) { _night.Add(Center(map, cell), Vector2.one, HidamariAtlas.Solid, NightShade); }
                }

                for (var i = 0; i < run.ColonistCount; i++) { ShowColonist(run, run.ColonistAt(i), i == selected); }
                if (flow != null) { ShowPreview(flow, run, hover); }
                if (map.IsCell(hover)) { _marks.Add(Center(map, hover), Vector2.one, HidamariAtlas.Frame, HoverFrame); }
            }

            _structures.End();
            _things.End();
            _night.End();
            _marks.End();
        }

        private void ShowCell(ColonyRun run, int cell)
        {
            var rules = run.Rules;
            var c = Center(rules.Map, cell);
            var kind = run.StructureAt(cell);
            if (kind != StructureKind.None)
            {
                if (run.IsBuilt(cell))
                {
                    _structures!.Add(c, Vector2.one, HidamariAtlas.StructureTile(kind), White);
                }
                else
                {
                    _structures!.Add(c, Vector2.one, HidamariAtlas.Blueprint, BlueprintTint);
                    _structures.Add(c, Vector2.one * 0.86f, HidamariAtlas.StructureTile(kind), BlueprintTint);
                    var cost = rules.CostOf(kind);
                    if (cost > 0) { Bar(c + new Vector2(0f, 0.40f), run.DeliveredAt(cell) / (float)cost, WoodBar); }
                    if (run.WorkAt(cell) > 0) { Bar(c + new Vector2(0f, -0.40f), run.WorkAt(cell) / (float)rules.WorkOf(kind), WorkBar); }
                }
            }

            if (run.TreeAt(cell))
            {
                _things!.Add(c, Vector2.one, HidamariAtlas.Tree, White);
                if (run.ChopMarked(cell)) { _marks!.Add(c + new Vector2(0.26f, 0.26f), Vector2.one * 0.5f, HidamariAtlas.ChopMark, White); }
                if (run.WorkAt(cell) > 0) { Bar(c + new Vector2(0f, -0.40f), run.WorkAt(cell) / (float)rules.ChopWork, WorkBar); }
            }
            else if (kind == StructureKind.Field && run.Planted(cell))
            {
                var grown = 1f - Mathf.Clamp01((run.ReadyAt(cell) - run.Tick) / (float)rules.GrowTicks);
                var tile = run.Ripe(cell) ? HidamariAtlas.Ripe : grown < 0.5f ? HidamariAtlas.Sprout : HidamariAtlas.Growing;
                _things!.Add(c, Vector2.one * 0.9f, tile, White);
                if (run.WorkAt(cell) > 0) { Bar(c + new Vector2(0f, -0.40f), run.WorkAt(cell) / (float)rules.HarvestWork, WorkBar); }
            }
            else if (kind == StructureKind.Field && run.WorkAt(cell) > 0)
            {
                Bar(c + new Vector2(0f, -0.40f), run.WorkAt(cell) / (float)rules.PlantWork, WorkBar);
            }

            var (item, count) = run.PileAt(cell);
            if (item != ItemKind.None && count > 0)
            {
                var size = 0.40f + (0.40f * Mathf.Clamp01(count / (float)rules.PileCap));
                _things!.Add(c, new Vector2(size, size), HidamariAtlas.ItemTile(item), White);
            }
        }

        private void ShowColonist(ColonyRun run, Colonist c, bool selected)
        {
            var map = run.Rules.Map;
            var at = HidamariLayout.ColonistPosition(map, c);
            if (selected) { _things!.Add(at, Vector2.one * 1.05f, HidamariAtlas.Ring, SelectRing); }
            if (!c.Alive)
            {
                _things!.Add(at + new Vector2(0f, -0.15f), new Vector2(0.9f, 0.6f), HidamariAtlas.Colonist, Collapsed);
                return;
            }

            _things!.Add(at, Vector2.one * 0.82f, HidamariAtlas.Colonist, ColonistColors[c.Id % ColonistColors.Length]);
            if (c.CarryItem != ItemKind.None && c.CarryCount > 0) { _things.Add(at + new Vector2(0.22f, -0.18f), Vector2.one * 0.42f, HidamariAtlas.ItemTile(c.CarryItem), White); }
            if (c.Sleeping) { _things.Add(at + new Vector2(0.26f, 0.32f), Vector2.one * 0.45f, HidamariAtlas.Sleep, White); }
            else if (c.Hunger < run.Rules.StarvingBelow) { _things.Add(at + new Vector2(0.26f, 0.32f), Vector2.one * 0.42f, HidamariAtlas.Alert, StarvingMark); }
        }

        private void ShowPreview(ColonyFlow flow, ColonyRun run, int hover)
        {
            if (flow.Preview(hover) is not { } preview) { return; }
            var map = run.Rules.Map;
            var cmd = preview.Command;
            var fill = preview.Outcome.Accepted && cmd.Kind != CommandKind.Cancel ? PreviewOk : PreviewNg;
            int x0 = Math.Min(map.XOf(cmd.A), map.XOf(cmd.B)), x1 = Math.Max(map.XOf(cmd.A), map.XOf(cmd.B));
            int y0 = Math.Min(map.YOf(cmd.A), map.YOf(cmd.B)), y1 = Math.Max(map.YOf(cmd.A), map.YOf(cmd.B));
            for (var y = y0; y <= y1; y++)
            {
                for (var x = x0; x <= x1; x++) { _marks!.Add(Center(map, map.CellOf(x, y)), Vector2.one, HidamariAtlas.Solid, fill); }
            }
        }

        /// <summary>マスの幅の 8 割の進みの棒（背景と、進んだ分）。</summary>
        private void Bar(Vector2 at, float fill, Color32 color)
        {
            var bar = new Vector2(0.80f, 0.09f);
            fill = Mathf.Clamp01(fill);
            _marks!.Add(at, bar, HidamariAtlas.Solid, BarBack);
            if (fill > 0f) { _marks.Add(at + new Vector2((fill - 1f) * bar.x / 2f, 0f), new Vector2(bar.x * fill, bar.y), HidamariAtlas.Solid, color); }
        }

        private static Vector2 Center(ColonyMap map, int cell) => HidamariLayout.CellCenter(map, cell);
    }
}
