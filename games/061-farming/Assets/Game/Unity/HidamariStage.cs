#nullable enable
using System;
using System.Collections.Generic;
using Game.App;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// 地面（柵・家・種屋・出荷箱を含む 1 枚絵）・畑のマスの土と作物・人物・対象の枠の Stage（Prefab）。
    /// Core の状態をその Tick のまま写すだけで、自分では状態を持たない。畑のマスの部品は地図の番号順に並べ、
    /// 位置は <see cref="StageLayout"/> と <see cref="Mismatch"/> で照合する。
    /// </summary>
    public sealed class HidamariStage : MonoBehaviour
    {
        public const int GroundOrder = 0;
        public const int SoilOrder = 5;
        public const int CropOrder = 10;
        public const int CursorOrder = 15;
        public const int FarmerOrder = 20;

        /// <summary>作物の段階（種・芽・育ち中・実り）。</summary>
        public const int Stages = 4;

        [SerializeField] private SpriteRenderer? _ground;
        [SerializeField] private SpriteRenderer[] _soils = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer[] _crops = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer? _farmer;
        [SerializeField] private SpriteRenderer? _cursor;
        [SerializeField] private Sprite? _tilled;
        [SerializeField] private Sprite? _wet;
        [SerializeField] private Sprite[] _cropSprites = Array.Empty<Sprite>();
        [SerializeField] private Sprite[] _farmerSprites = Array.Empty<Sprite>();

        private static readonly int[] FieldCells = BuildFieldCells();

        public SpriteRenderer Ground => _ground!;

        /// <summary>畑のマス（地図の番号順）の土。</summary>
        public IReadOnlyList<SpriteRenderer> Soils => _soils;

        /// <summary>畑のマス（地図の番号順）の作物。</summary>
        public IReadOnlyList<SpriteRenderer> Crops => _crops;

        public SpriteRenderer FarmerRenderer => _farmer!;

        public SpriteRenderer Cursor => _cursor!;

        /// <summary>畑のマスの地図の番号（<see cref="FarmMap.Index"/>）。部品の並びと同じ順。</summary>
        public static IReadOnlyList<int> FieldIndices => FieldCells;

        public Sprite TilledSprite => _tilled!;

        public Sprite WetSprite => _wet!;

        public Sprite CropSprite(int crop, int stage) => _cropSprites[(crop * Stages) + stage];

        public Sprite FarmerSprite(Dir dir) => _farmerSprites[(int)dir];

        /// <summary>作物の段階：まいた直後 0、育った夜が半分まで 1、それより後と再収穫を待つ間 2、実り 3。</summary>
        public static int StageOf(Plot p, FarmRules rules)
        {
            if (p.IsMature(rules)) { return 3; }
            var grow = rules.Crop(p.Crop).GrowDays;
            if (p.Growth >= grow) { return 2; }
            if (p.Growth == 0) { return 0; }
            return p.Growth * 2 <= grow ? 1 : 2;
        }

        /// <summary>試合を写す。試合が無い（タイトル）ときは、何も植えていない畑と家の前の人物を描く。</summary>
        public void Show(FarmFlow flow)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            var s = flow.State;
            if (s == null)
            {
                ShowEmpty();
                return;
            }

            for (var i = 0; i < FieldCells.Length; i++)
            {
                var index = FieldCells[i];
                var p = s.PlotAt(index % FarmMap.Width, index / FarmMap.Width);
                var soil = _soils[i];
                soil.enabled = p.Tilled;
                soil.sprite = p.Watered ? _wet : _tilled;
                var crop = _crops[i];
                crop.enabled = p.HasCrop;
                if (p.HasCrop) { crop.sprite = CropSprite(p.Crop, StageOf(p, s.Rules)); }
            }

            var f = s.Farmer;
            var farmer = _farmer!;
            farmer.enabled = true;
            farmer.sprite = FarmerSprite(f.Facing);
            farmer.transform.localPosition = StageLayout.FarmerWorld(f, s.Rules.StepTicks);

            // 対象の枠：止まっている間だけ、向いているマスに出す
            var cursor = _cursor!;
            cursor.enabled = flow.Screen == FlowScreen.Farm && f.StepLeft == 0 && FarmMap.InBounds(f.TargetX, f.TargetY);
            if (cursor.enabled)
            {
                cursor.transform.localPosition = StageLayout.World(f.TargetX, f.TargetY);
                var check = s.Check(FarmCommand.Use);
                cursor.color = check.Accepted ? new Color(1f, 0.95f, 0.55f, 1f) : new Color(1f, 1f, 1f, 0.45f);
            }
        }

        private void ShowEmpty()
        {
            foreach (var soil in _soils) { soil.enabled = false; }
            foreach (var crop in _crops) { crop.enabled = false; }
            var farmer = _farmer!;
            farmer.enabled = true;
            farmer.sprite = FarmerSprite(Dir.Down);
            farmer.transform.localPosition = StageLayout.World(FarmMap.StartX, FarmMap.StartY);
            _cursor!.enabled = false;
        }

        private static int[] BuildFieldCells()
        {
            var list = new List<int>();
            for (var y = 0; y < FarmMap.Height; y++)
            {
                for (var x = 0; x < FarmMap.Width; x++)
                {
                    if (FarmMap.At(x, y) == Game.Core.Ground.Field) { list.Add(FarmMap.Index(x, y)); }
                }
            }

            return list.ToArray();
        }

        /// <summary>Prefab が期待する構成と合わなければ理由を返す。</summary>
        public string? Mismatch()
        {
            if (_ground == null || _ground.sprite == null) { return "地面の 1 枚絵がない"; }
            if ((_ground.transform.localPosition - StageLayout.MapCenter).sqrMagnitude > 1e-6f || _ground.sortingOrder != GroundOrder) { return "地面の位置か描画順が違う"; }
            if (_tilled == null || _wet == null) { return "土のスプライトがない"; }
            if (_cropSprites.Length != FarmConfig.CropCount * Stages) { return $"作物のスプライトが {_cropSprites.Length}（{FarmConfig.CropCount * Stages}）"; }
            foreach (var c in _cropSprites)
            {
                if (c == null) { return "作物のスプライトが欠けている"; }
            }

            if (_farmerSprites.Length != 4) { return $"人物のスプライトが {_farmerSprites.Length}（4）"; }
            foreach (var c in _farmerSprites)
            {
                if (c == null) { return "人物のスプライトが欠けている"; }
            }

            var n = FieldCells.Length;
            if (_soils.Length != n || _crops.Length != n) { return $"畑の部品の数が違う（土 {_soils.Length}・作物 {_crops.Length}、{n}）"; }
            for (var i = 0; i < n; i++)
            {
                var index = FieldCells[i];
                var at = StageLayout.World(index % FarmMap.Width, index / FarmMap.Width);
                var parts = new[] { (_soils[i], SoilOrder), (_crops[i], CropOrder) };
                foreach (var (part, order) in parts)
                {
                    if (part == null) { return $"畑のマス {index} の部品がない"; }
                    if ((part.transform.localPosition - at).sqrMagnitude > 1e-6f) { return $"畑のマス {index} の {part.name} の位置が {part.transform.localPosition}（{at}）"; }
                    if (part.sortingOrder != order) { return $"畑のマス {index} の {part.name} の描画順が {part.sortingOrder}（{order}）"; }
                }
            }

            if (_farmer == null || _farmer.sortingOrder != FarmerOrder) { return "人物の部品か描画順が違う"; }
            if (_cursor == null || _cursor.sortingOrder != CursorOrder || _cursor.sprite == null) { return "対象の枠の部品・描画順・スプライトが違う"; }
            return null;
        }
    }
}
