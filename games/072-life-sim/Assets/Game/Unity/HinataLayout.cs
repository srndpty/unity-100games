#nullable enable
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// 画面の配置。間取りの 1 マスを 1 ワールド単位にし、マス (x, y) の中心は (x + 0.5, y + 0.5)。間取り 24 × 14 は [0, 24) × [0, 14)。
    /// HUD は 1920 × 1080 基準で、上の帯・右の住人の札・左下の案内の帯を除いた領域に間取りが収まるよう、カメラの大きさと位置を画面の縦横比から決める（横長の範囲だけ）。
    /// </summary>
    public static class HinataLayout
    {
        public const float ReferenceHeight = 1080f;
        public const float TopBand = 72f;
        public const float BottomBand = 104f;
        public const float SidePanel = 660f;
        public const float Margin = 0.3f;

        public static int FieldWidth => LifeRules.Default.Map.Width;

        public static int FieldHeight => LifeRules.Default.Map.Height;

        /// <summary>縦横比 <paramref name="aspect"/> で間取り全体が帯と札の間に収まる正投影の大きさ。</summary>
        public static float CameraSizeFor(float aspect)
        {
            aspect = Mathf.Max(1f, aspect);
            var heightFraction = 1f - ((TopBand + BottomBand) / ReferenceHeight);
            var widthFraction = 1f - (SidePanel / (ReferenceHeight * aspect));
            var byHeight = (FieldHeight + (2 * Margin)) / (2f * heightFraction);
            var byWidth = (FieldWidth + (2 * Margin)) / (2f * aspect * widthFraction);
            return Mathf.Max(byHeight, byWidth);
        }

        /// <summary>間取りの中央が帯と札の間の中央に来るカメラの位置。</summary>
        public static Vector3 CameraPositionFor(float aspect)
        {
            var size = CameraSizeFor(aspect);
            var worldPerPixel = 2f * size / ReferenceHeight;
            var x = (FieldWidth / 2f) + (SidePanel / 2f * worldPerPixel);
            var y = (FieldHeight / 2f) - ((BottomBand - TopBand) / 2f * worldPerPixel);
            return new Vector3(x, y, -10f);
        }

        /// <summary>マスの中心のワールドの座標。</summary>
        public static Vector2 CellCenter(HouseMap map, int cell) => new(map.XOf(cell) + 0.5f, map.YOf(cell) + 0.5f);

        /// <summary>ワールドの点のマス（間取りの外は −1）。</summary>
        public static int CellAt(HouseMap map, Vector3 world)
        {
            var x = Mathf.FloorToInt(world.x);
            var y = Mathf.FloorToInt(world.y);
            return map.Contains(x, y) ? map.CellOf(x, y) : -1;
        }

        /// <summary>家具が占めるマスを囲む矩形（ワールドの座標）。</summary>
        public static Rect FurnitureRect(HouseMap map, int furniture)
        {
            var cells = map.Furniture[furniture].Cells;
            int x0 = int.MaxValue, y0 = int.MaxValue, x1 = int.MinValue, y1 = int.MinValue;
            foreach (var c in cells)
            {
                x0 = Mathf.Min(x0, map.XOf(c));
                y0 = Mathf.Min(y0, map.YOf(c));
                x1 = Mathf.Max(x1, map.XOf(c));
                y1 = Mathf.Max(y1, map.YOf(c));
            }

            return Rect.MinMaxRect(x0, y0, x1 + 1, y1 + 1);
        }

        /// <summary>
        /// そのマスに描かれている住人（家の外にいる住人は描かないので除く）。いなければ −1。番号の小さい方。
        /// 描く位置（<see cref="ResidentPosition"/>）と同じ規則で、ベッドで眠っている住人はベッドのマスで当たる。
        /// </summary>
        public static int ResidentAt(LifeRun run, int cell)
        {
            var map = run.Rules.Map;
            for (var i = 0; i < run.ResidentCount; i++)
            {
                var r = run.ResidentAt(i);
                if (r.Away) { continue; }
                if (InBed(r))
                {
                    foreach (var c in map.Furniture[r.ActionFurniture].Cells)
                    {
                        if (c == cell) { return i; }
                    }
                }
                else if (r.Cell == cell) { return i; }
            }

            return -1;
        }

        static bool InBed(Resident r) => r.Using && r.Action == ActionKind.Sleep && r.ActionFurniture >= 0;

        /// <summary>
        /// 住人を描く位置：ベッドで眠っている間はベッドの上、それ以外は今のマスの中心（Core の状態そのもの。Tick の間を補間しない）。
        /// 同じマスに 2 人いれば、番号の大きい方を少しずらす。
        /// </summary>
        public static Vector2 ResidentPosition(LifeRun run, int id)
        {
            var map = run.Rules.Map;
            var r = run.ResidentAt(id);
            if (r.Using && r.Action == ActionKind.Sleep && r.ActionFurniture >= 0) { return FurnitureRect(map, r.ActionFurniture).center; }
            var at = CellCenter(map, r.Cell);
            for (var i = 0; i < id; i++)
            {
                var o = run.ResidentAt(i);
                if (!o.Away && o.Cell == r.Cell && !(o.Using && o.Action == ActionKind.Sleep)) { return at + new Vector2(0.28f, 0.10f); }
            }

            return at;
        }
    }
}
