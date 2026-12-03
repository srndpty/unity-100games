#nullable enable
using System;
using Game.App;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// 地図の描画（Prefab）。地面（既定の地図から作った 1 枚絵）、物の層（採集物・切り株・置いた火）、闇の層（<see cref="DarknessLayer"/>）、
    /// 印の層（プレイヤー・手に持つたいまつ・前のマスの枠・採集の進み・火の燃料）を描画順を分けて持つ。プレイヤーと印は闇の上に描く。
    /// 毎フレーム Core の状態をそのまま描く（補間しない）。部品の数はマス数から決めた容量で足り、実行時に GameObject を作らない。
    /// プレイ前の Scene ビューでも配置が見えるよう、シーン生成が試合の始めの状態（<see cref="ShowStart"/>）を物と印の Mesh に焼いて Prefab に保存する。
    /// </summary>
    public sealed class TomoshibiStage : MonoBehaviour
    {
        public const int GroundOrder = 0;
        public const int ThingOrder = 1;
        public const int DarknessOrder = 2;
        public const int MarkOrder = 3;

        /// <summary>1 マスに描く物の上限（採集物か切り株か火の土台と、火の炎）。</summary>
        public const int ThingsPerCell = 2;

        /// <summary>1 マスに描く印の上限（火の燃料の棒 2）。プレイヤーの分は <see cref="PlayerMarks"/> で足す。</summary>
        public const int MarksPerCell = 2;

        /// <summary>プレイヤーに描く印の上限（体・たいまつ・前の枠・採集の進みの棒 2）。</summary>
        public const int PlayerMarks = 5;

        public static readonly Color32 White = new(255, 255, 255, 255);
        public static readonly Color32 EmberTint = new(150, 150, 150, 255);
        public static readonly Color32 TargetOk = new(255, 255, 255, 210);
        public static readonly Color32 TargetNg = new(255, 140, 90, 210);
        public static readonly Color32 BarBack = new(30, 32, 38, 220);
        public static readonly Color32 WorkBar = new(120, 230, 120, 255);
        public static readonly Color32 FuelBar = new(255, 196, 80, 255);
        public static readonly Color32 FuelLow = new(240, 90, 60, 255);

        [SerializeField] private SpriteRenderer? _ground;
        [SerializeField] private QuadLayer? _things;
        [SerializeField] private DarknessLayer? _darkness;
        [SerializeField] private QuadLayer? _marks;

        public SpriteRenderer Ground => _ground!;

        public QuadLayer Things => _things!;

        public DarknessLayer Darkness => _darkness!;

        public QuadLayer Marks => _marks!;

        public static int CellCount => TomoshibiLayout.DefaultMap.CellCount;

        public static int ThingCapacity => CellCount * ThingsPerCell;

        public static int MarkCapacity => (CellCount * MarksPerCell) + PlayerMarks;

        /// <summary>Prefab の参照と配置の検査（生成と同じ値で照合する、027）。合っていれば null。</summary>
        public string? Mismatch()
        {
            if (_ground == null || _ground.sprite == null || _ground.sortingOrder != GroundOrder) { return "地面がありません"; }
            var b = _ground.sprite.bounds;
            var at = _ground.transform.position;
            if (at.sqrMagnitude > 1e-6f || _ground.transform.lossyScale != Vector3.one || Mathf.Abs(b.min.x) > 0.01f || Mathf.Abs(b.min.y) > 0.01f
                || Mathf.Abs(b.max.x - TomoshibiLayout.FieldWidth) > 0.01f || Mathf.Abs(b.max.y - TomoshibiLayout.FieldHeight) > 0.01f)
            {
                return $"地面は地図の全体（0, 0）〜（{TomoshibiLayout.FieldWidth}, {TomoshibiLayout.FieldHeight}）を覆う（{b.min}〜{b.max}、位置 {at}）";
            }

            Material? shared = null;
            foreach (var (layer, order, capacity, label) in new[] { (_things, ThingOrder, ThingCapacity, "物"), (_marks, MarkOrder, MarkCapacity, "印") })
            {
                if (layer == null) { return $"{label}の層がありません"; }
                var r = layer.GetComponent<MeshRenderer>();
                if (r == null || r.sortingOrder != order) { return $"{label}の層の描画順は {order}"; }
                if (layer.Capacity < capacity) { return $"{label}の層の容量は {capacity} 以上（{layer.Capacity}）"; }
                if (r.sharedMaterial == null || r.sharedMaterial.mainTexture == null) { return $"{label}の層にタイル帳のマテリアルがありません"; }
                if (shared != null && r.sharedMaterial != shared) { return "物と印の層は同じマテリアル"; }
                shared = r.sharedMaterial;
                if (layer.transform.position.sqrMagnitude > 1e-6f || layer.transform.lossyScale != Vector3.one) { return $"{label}の層は原点・等倍"; }
            }

            if (_darkness == null) { return "闇の層がありません"; }
            var dr = _darkness.GetComponent<MeshRenderer>();
            if (dr == null || dr.sortingOrder != DarknessOrder || dr.sharedMaterial == null) { return $"闇の層の描画順は {DarknessOrder}・マテリアルが要る"; }
            if (_darkness.transform.position.sqrMagnitude > 1e-6f || _darkness.transform.lossyScale != Vector3.one) { return "闇の層は原点・等倍"; }
            return null;
        }

        /// <summary>今の Flow を描く。タイトルと遊び方では <paramref name="startView"/>（試合の始めの状態）を描く。</summary>
        public void Show(SurvivalFlow flow, SurvivalRun startView)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            var title = flow.Screen is FlowScreen.Title or FlowScreen.HowTo;
            var run = title || flow.Run == null ? startView : flow.Run;
            Draw(run, !title);
            _darkness!.Paint(title ? null : run, title ? 0 : flow.Serial);
        }

        /// <summary>試合の始めの状態を、前の枠なしで描く（シーン生成が Prefab に焼く初期表示）。</summary>
        public void ShowStart(SurvivalRun run) => Draw(run ?? throw new ArgumentNullException(nameof(run)), false);

        private void Draw(SurvivalRun run, bool playing)
        {
            _things!.Begin();
            _marks!.Begin();
            var map = run.Rules.Map;
            for (var cell = 0; cell < map.CellCount; cell++) { ShowCell(run, cell); }
            ShowPlayer(run, playing);
            _things.End();
            _marks.End();
        }

        private void ShowCell(SurvivalRun run, int cell)
        {
            var c = TomoshibiLayout.CellCenter(run.Rules.Map, cell);
            var node = run.NodeAt(cell);
            if (node != NodeKind.None)
            {
                var size = node is NodeKind.Tree or NodeKind.Boulder ? 1.05f : 0.86f;
                _things!.Add(c, Vector2.one * size, TomoshibiAtlas.NodeTile(node, run.NodeReady(cell)), White);
            }
            else if (run.Stump(cell))
            {
                _things!.Add(c, Vector2.one * 0.8f, TomoshibiAtlas.Stump, White);
            }

            var fire = run.FireAt(cell);
            if (fire == FireKind.None) { return; }
            var fuel = run.FuelAt(cell);
            _things!.Add(c, Vector2.one, TomoshibiAtlas.FireTile(fire), White);
            _things.Add(c + new Vector2(0f, 0.12f), Vector2.one * 0.7f, fuel > 0 ? TomoshibiAtlas.Flame : TomoshibiAtlas.Ember, fuel > 0 ? White : EmberTint);
            var max = run.Rules.FireMaxFuel(fire);
            Bar(c + new Vector2(0f, -0.44f), fuel / (float)max, fuel * 4 < max ? FuelLow : FuelBar);
        }

        private void ShowPlayer(SurvivalRun run, bool playing)
        {
            var at = TomoshibiLayout.PlayerCenter(run);
            if (playing && !run.Finished && run.GatherTarget is var target and >= 0)
            {
                var ok = run.GatherCell == target || run.Check(SurvivalCommand.Gather()).Accepted;
                _marks!.Add(TomoshibiLayout.CellCenter(run.Rules.Map, target), Vector2.one, TomoshibiAtlas.Frame, ok ? TargetOk : TargetNg);
            }

            _marks!.Add(at, Vector2.one * 0.95f, TomoshibiAtlas.PlayerTile(run.Facing), White);
            if (run.TorchFuel > 0)
            {
                var side = run.Facing == Facing.Left ? -0.3f : 0.3f;
                _marks.Add(at + new Vector2(side, 0.1f), Vector2.one * 0.5f, TomoshibiAtlas.HeldTorch, White);
            }

            if (run.GatherCell >= 0 && run.GatherTotal > 0) { Bar(at + new Vector2(0f, 0.62f), run.GatherProgress / (float)run.GatherTotal, WorkBar); }
        }

        /// <summary>マスの幅の 8 割の進みの棒（背景と、進んだ分）。</summary>
        private void Bar(Vector2 at, float fill, Color32 color)
        {
            var bar = new Vector2(0.80f, 0.10f);
            fill = Mathf.Clamp01(fill);
            _marks!.Add(at, bar, TomoshibiAtlas.Solid, BarBack);
            if (fill > 0f) { _marks.Add(at + new Vector2((fill - 1f) * bar.x / 2f, 0f), new Vector2(bar.x * fill, bar.y), TomoshibiAtlas.Solid, color); }
        }
    }
}
