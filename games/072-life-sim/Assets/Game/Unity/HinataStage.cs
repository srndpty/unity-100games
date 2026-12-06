#nullable enable
using System;
using Game.App;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// 間取りの描画（Prefab）。床と壁（既定の間取りから作った 1 枚絵）と、家具・夕暮れ・住人・印の 4 つの四角形の層（<see cref="QuadLayer"/>）を描画順を分けて持つ。
    /// 毎フレーム Core の状態をそのまま描く（補間しない）。部品の数は間取りと住人の数から決めた容量で足り、実行時に GameObject を作らない。
    /// 家具の層には家具・席の印・予約された席（予約した住人の色の輪）・指示を積んだ家具の点、住人の層には住人（選んだ輪・行動の吹き出し・欲求の注意・進みの棒）、
    /// 印の層にはマウスの下の家具・住人の枠（積めるなら緑、拒否なら赤）を描く。夕暮れの層は夜の時刻に間取りを暗くする（住人は暗くしない）。
    /// プレイ前の Scene ビューでも配置が見えるよう、シーン生成が 1 日の始めの状態（<see cref="ShowStart"/>）を 4 層の Mesh に焼いて Prefab に保存する。
    /// </summary>
    public sealed class HinataStage : MonoBehaviour
    {
        public const int GroundOrder = 0;
        public const int FurnitureOrder = 1;
        public const int ShadeOrder = 2;
        public const int ResidentOrder = 3;
        public const int MarkOrder = 4;

        /// <summary>住人 1 人に描く四角形の上限（選んだ輪・体・吹き出しと行動のアイコン・注意・進みの棒 2）。</summary>
        public const int ResidentQuads = 7;

        /// <summary>印の層の上限（マウスの下の枠と塗り）。</summary>
        public const int MarkQuads = 2;

        /// <summary>1 人の指示に描く点の上限（HUD の札と同じ数、設定の検証で指示の上限をこれ以下にする）。</summary>
        public const int QueueDots = HinataHud.QueueChips;

        public static readonly Color32 White = new(255, 255, 255, 255);
        public static readonly Color32 SeatMark = new(255, 255, 255, 60);
        public static readonly Color32 HoverOk = new(120, 230, 140, 255);
        public static readonly Color32 HoverNg = new(240, 90, 80, 255);
        public static readonly Color32 HoverPlain = new(255, 255, 255, 220);
        public static readonly Color32 HoverFillOk = new(120, 230, 140, 60);
        public static readonly Color32 HoverFillNg = new(240, 90, 80, 70);
        public static readonly Color32 BarBack = new(30, 32, 38, 220);
        public static readonly Color32 BarFill = new(110, 220, 110, 255);
        public static readonly Color32 SelectRing = new(255, 226, 90, 255);
        public static readonly Color32 AlertColor = new(240, 70, 60, 255);
        public static readonly Color32 Night = new(16, 22, 60, 255);

        /// <summary>住人の色（番号順）。HUD の札も同じ色を使う。</summary>
        public static readonly Color32[] ResidentColors = { new(242, 150, 70, 255), new(80, 190, 230, 255) };

        [SerializeField] private SpriteRenderer? _ground;
        [SerializeField] private QuadLayer? _furniture;
        [SerializeField] private QuadLayer? _shade;
        [SerializeField] private QuadLayer? _residents;
        [SerializeField] private QuadLayer? _marks;

        public SpriteRenderer Ground => _ground!;

        public QuadLayer FurnitureLayer => _furniture!;

        public QuadLayer Shade => _shade!;

        public QuadLayer Residents => _residents!;

        public QuadLayer Marks => _marks!;

        private static HouseMap Map => LifeRules.Default.Map;

        /// <summary>家具の層の容量：家具・席の印・予約の輪と、住人ごとの指示の点。</summary>
        public static int FurnitureCapacity => Map.FurnitureCount + (Map.SeatCount * 2) + (HouseMap.ResidentCount * QueueDots);

        public static int ResidentCapacity => HouseMap.ResidentCount * ResidentQuads;

        /// <summary>夕暮れの濃さ（0〜1）：18:00 から 21:00 にかけて濃くなり、朝 6:00〜7:00 は薄れていく。</summary>
        public static float ShadeAt(int minute)
        {
            if (minute < 7 * 60) { return Mathf.Lerp(0.30f, 0f, (minute - (6 * 60)) / 60f); }
            if (minute < 18 * 60) { return 0f; }
            return Mathf.Lerp(0f, 0.42f, (minute - (18 * 60)) / 180f);
        }

        /// <summary>Prefab の参照と配置の検査（生成と同じ値で照合する、027）。合っていれば null。</summary>
        public string? Mismatch()
        {
            if (_ground == null || _ground.sprite == null || _ground.sortingOrder != GroundOrder) { return "床がありません"; }
            var b = _ground.sprite.bounds;
            var at = _ground.transform.position;
            if (at.sqrMagnitude > 1e-6f || _ground.transform.lossyScale != Vector3.one || Mathf.Abs(b.min.x) > 0.01f || Mathf.Abs(b.min.y) > 0.01f
                || Mathf.Abs(b.max.x - HinataLayout.FieldWidth) > 0.01f || Mathf.Abs(b.max.y - HinataLayout.FieldHeight) > 0.01f)
            {
                return $"床は間取りの全体（0, 0）〜（{HinataLayout.FieldWidth}, {HinataLayout.FieldHeight}）を覆う（{b.min}〜{b.max}、位置 {at}）";
            }

            var layers = new[]
            {
                (_furniture, FurnitureOrder, FurnitureCapacity, "家具"),
                (_shade, ShadeOrder, 1, "夕暮れ"),
                (_residents, ResidentOrder, ResidentCapacity, "住人"),
                (_marks, MarkOrder, MarkQuads, "印"),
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

        /// <summary>今の Flow を描く。<paramref name="hover"/> はマウスの下のマス（間取りの外・HUD の上は −1）。</summary>
        public void Show(LifeFlow flow, int hover)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            var run = flow.Screen == FlowScreen.Title || flow.Screen == FlowScreen.HowTo ? null : flow.Run;
            Draw(run, flow, flow.Selected, hover);
        }

        /// <summary>1 日の始めの状態を、選択・マウスの枠なしで描く（シーン生成が Prefab に焼く初期表示）。</summary>
        public void ShowStart(LifeRun run) => Draw(run ?? throw new ArgumentNullException(nameof(run)), null, LifeFlow.NoResident, -1);

        private void Draw(LifeRun? run, LifeFlow? flow, int selected, int hover)
        {
            _furniture!.Begin();
            _shade!.Begin();
            _residents!.Begin();
            _marks!.Begin();
            if (run != null)
            {
                var map = run.Rules.Map;
                for (var f = 0; f < map.FurnitureCount; f++) { ShowFurniture(run, f); }
                for (var i = 0; i < run.ResidentCount; i++) { ShowQueue(run, i); }
                var shade = ShadeAt(run.Minute);
                if (shade > 0f)
                {
                    var c = Night;
                    c.a = (byte)Mathf.RoundToInt(255f * shade);
                    _shade.Add(new Vector2(map.Width / 2f, map.Height / 2f), new Vector2(map.Width, map.Height), HinataAtlas.Solid, c);
                }

                for (var i = 0; i < run.ResidentCount; i++) { ShowResident(run, i, i == selected); }
                if (flow != null) { ShowHover(flow, run, hover); }
            }

            _furniture.End();
            _shade.End();
            _residents.End();
            _marks.End();
        }

        private void ShowFurniture(LifeRun run, int f)
        {
            var map = run.Rules.Map;
            var furniture = map.Furniture[f];
            var rect = HinataLayout.FurnitureRect(map, f);
            _furniture!.Add(rect.center, rect.size, HinataAtlas.FurnitureTile(furniture.Kind), White, HinataAtlas.FurnitureSpan);
            foreach (var seat in furniture.Seats)
            {
                var at = HinataLayout.CellCenter(map, map.SeatCell(seat));
                _furniture.Add(at, Vector2.one * 0.86f, HinataAtlas.Seat, SeatMark);
                var owner = run.Reservations.OwnerOf(seat);
                if (owner >= 0) { _furniture.Add(at, Vector2.one * 0.92f, HinataAtlas.Ring, ResidentColors[owner % ResidentColors.Length]); }
            }
        }

        /// <summary>指示を積んだ家具に、住人の色の点を積んだ順に並べる（家具の上の縁）。</summary>
        private void ShowQueue(LifeRun run, int id)
        {
            var map = run.Rules.Map;
            var queue = run.ResidentAt(id).Queue;
            var n = Mathf.Min(queue.Count, QueueDots);
            for (var k = 0; k < n; k++)
            {
                var rect = HinataLayout.FurnitureRect(map, queue[k].Furniture);
                var at = new Vector2(rect.xMin + 0.22f + (0.30f * k), rect.yMax - 0.14f - (0.26f * id));
                _furniture!.Add(at, Vector2.one * 0.26f, HinataAtlas.Dot, ResidentColors[id % ResidentColors.Length]);
            }
        }

        private void ShowResident(LifeRun run, int id, bool selected)
        {
            var r = run.ResidentAt(id);
            if (r.Away) { return; }
            var rules = run.Rules;
            var at = HinataLayout.ResidentPosition(run, id);
            if (selected) { _residents!.Add(at, Vector2.one * 1.08f, HinataAtlas.Ring, SelectRing); }
            _residents!.Add(at, Vector2.one * 0.84f, HinataAtlas.Resident, ResidentColors[id % ResidentColors.Length]);
            var bubble = at + new Vector2(0.34f, 0.56f);
            _residents.Add(bubble, Vector2.one * 0.62f, HinataAtlas.Bubble, White);
            _residents.Add(bubble + new Vector2(0f, 0.03f), Vector2.one * 0.44f, HinataAtlas.IconTile(r.Action), White);
            if (NeedsAlert(rules, r)) { _residents.Add(at + new Vector2(-0.36f, 0.40f), Vector2.one * 0.36f, HinataAtlas.Alert, AlertColor); }
            if (r.Using && Actions.UsesFurniture(r.Action) && r.Action != ActionKind.Sleep)
            {
                var total = rules.DurationOf(Actions.FurnitureOf(r.Action));
                Bar(at + new Vector2(0f, -0.48f), total <= 0 ? 0f : r.Progress / (float)total);
            }
        }

        /// <summary>注意の印を出すか：空腹が飢餓の境より下か、どれかの欲求が 0。</summary>
        public static bool NeedsAlert(LifeRules rules, Resident r)
        {
            if (r.Need(NeedKind.Hunger) < rules.StarvingBelow) { return true; }
            for (var n = 0; n < Kinds.NeedCount; n++)
            {
                if (r.Need((NeedKind)n) == 0) { return true; }
            }

            return false;
        }

        private void ShowHover(LifeFlow flow, LifeRun run, int hover)
        {
            var map = run.Rules.Map;
            if (hover < 0 || hover >= map.CellCount) { return; }
            var resident = HinataLayout.ResidentAt(run, hover);
            if (resident >= 0)
            {
                _marks!.Add(HinataLayout.ResidentPosition(run, resident), Vector2.one * 1.16f, HinataAtlas.Frame, HoverPlain);
                return;
            }

            var f = FurnitureUnder(map, hover);
            if (f < 0) { return; }
            var rect = HinataLayout.FurnitureRect(map, f);
            var preview = flow.Screen == FlowScreen.Playing ? flow.Preview(f) : null;
            var ok = preview is { } p && p.Refusal == Refusal.None;
            var frame = preview == null ? HoverPlain : ok ? HoverOk : HoverNg;
            if (preview != null) { _marks!.Add(rect.center, rect.size, HinataAtlas.Solid, ok ? HoverFillOk : HoverFillNg); }
            _marks!.Add(rect.center, rect.size + (Vector2.one * 0.12f), HinataAtlas.Frame, frame);
        }

        /// <summary>マスの家具（家具のマスか、家具の席）。どちらでもなければ −1。</summary>
        public static int FurnitureUnder(HouseMap map, int cell)
        {
            var f = map.FurnitureAt(cell);
            if (f >= 0) { return f; }
            var seat = map.SeatAt(cell);
            return seat >= 0 ? map.SeatFurniture(seat) : -1;
        }

        /// <summary>マスの幅の 8 割の進みの棒（背景と、進んだ分）。</summary>
        private void Bar(Vector2 at, float fill)
        {
            var bar = new Vector2(0.80f, 0.10f);
            fill = Mathf.Clamp01(fill);
            _residents!.Add(at, bar, HinataAtlas.Solid, BarBack);
            if (fill > 0f) { _residents.Add(at + new Vector2((fill - 1f) * bar.x / 2f, 0f), new Vector2(bar.x * fill, bar.y), HinataAtlas.Solid, BarFill); }
        }
    }
}
