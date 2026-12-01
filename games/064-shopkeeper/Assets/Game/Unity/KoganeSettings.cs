#nullable enable
using System;
using System.Collections.Generic;
using Game.App;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>遊んで決める値（日数・資金・目標・客の来方・需要・商品と客・画面・音量）。ほかの値は Core と App の既定値を使う。</summary>
    [CreateAssetMenu(menuName = "Kogane/Settings", fileName = "KoganeSettings")]
    public sealed class KoganeSettings : ScriptableObject
    {
        [Header("7 日の経営")]
        public int Days = new ShopConfig().Days;
        public int StartFunds = new ShopConfig().StartFunds;

        [Header("目標（7 日後の利益）")]
        public int GoalProfit = new ShopConfig().GoalProfit;
        public int TwoStarProfit = new ShopConfig().TwoStarProfit;
        public int ThreeStarProfit = new ShopConfig().ThreeStarProfit;

        [Header("店")]
        [Tooltip("棚に置ける 1 種あたりの数")]
        public int ShelfPerItem = new ShopConfig().ShelfPerItem;

        [Tooltip("倉庫に置ける総数")]
        public int WarehouseCapacity = new ShopConfig().WarehouseCapacity;

        [Tooltip("はじめの値札（%）")]
        public int DefaultTag = new ShopConfig().DefaultTag;

        [Header("問屋（卸値は基準価格の %）")]
        public int WholesaleMin = new ShopConfig().WholesaleMin;
        public int WholesaleMax = new ShopConfig().WholesaleMax;

        [Header("客と需要")]
        public int CustomersMin = new ShopConfig().CustomersMin;
        public int CustomersMax = new ShopConfig().CustomersMax;

        [Tooltip("流行の需要（千分率）")]
        public int HotPermille = new ShopConfig().HotPermille;

        [Tooltip("不人気の需要（千分率）")]
        public int ColdPermille = new ShopConfig().ColdPermille;

        [Tooltip("品を選ぶ抽選の「何も買わない」の重み")]
        public int BrowseWeight = new ShopConfig().BrowseWeight;

        [Header("商品 10 種")]
        public ItemConfig[] Items = ShopConfig.DefaultItems();

        [Header("客 5 タイプ（子ども・冒険者・貴婦人・商人・お年寄りの順）")]
        public CustomerTypeConfig[] Types = ShopConfig.DefaultTypes();

        [Header("画面（60 Tick/秒）")]
        public int EnterTicks = new FlowSettings().EnterTicks;
        public int LeaveTicks = new FlowSettings().LeaveTicks;
        public int NoticeTicks = new FlowSettings().NoticeTicks;

        [Header("音")]
        [Tooltip("効果音の音量（0〜1、控えめが既定）")]
        public float Volume = 0.05f;

        public ShopConfig ToConfig() => new()
        {
            Days = Days,
            StartFunds = StartFunds,
            GoalProfit = GoalProfit,
            TwoStarProfit = TwoStarProfit,
            ThreeStarProfit = ThreeStarProfit,
            ShelfPerItem = ShelfPerItem,
            WarehouseCapacity = WarehouseCapacity,
            DefaultTag = DefaultTag,
            WholesaleMin = WholesaleMin,
            WholesaleMax = WholesaleMax,
            CustomersMin = CustomersMin,
            CustomersMax = CustomersMax,
            HotPermille = HotPermille,
            ColdPermille = ColdPermille,
            BrowseWeight = BrowseWeight,
            Items = Items == null ? null! : Array.ConvertAll(Items, x => x?.Copy()!),
            Types = Types == null ? null! : Array.ConvertAll(Types, x => x?.Copy()!),
        };

        public FlowSettings ToFlowSettings() => new() { EnterTicks = EnterTicks, LeaveTicks = LeaveTicks, NoticeTicks = NoticeTicks };

        /// <summary>試合と同じ規則で検証し、範囲の外の値を全て挙げて例外にする（遊べるかはビルド前の検証で操縦役を走らせて確かめる）。</summary>
        public void Validate()
        {
            var errors = new List<string>();
            var config = ToConfig();
            errors.AddRange(config.Validate());
            errors.AddRange(ToFlowSettings().Validate());

            // 棚の 1 種の数は棚の絵の数字（1〜9）で描く
            if (ShelfPerItem > KoganeStage.MaxCountDigit) { errors.Add($"ShelfPerItem は棚の数字の上限 {KoganeStage.MaxCountDigit} まで（{ShelfPerItem}）"); }
            if (!float.IsFinite(Volume) || Volume < 0f || Volume > 1f) { errors.Add($"Volume は 0〜1（{Volume}）"); }
            if (errors.Count > 0) { throw new InvalidOperationException(string.Join("\n", errors)); }
        }
    }

    /// <summary>
    /// 店の絵の配置（世界の座標、1 単位 = 32 px）。横から見た店：左にカウンターと店主、奥の壁に棚 8 枠（4 × 2）、右に入口。
    /// 描画（Stage）・Prefab の照合・絵の生成は同じ値を使う（018）。
    /// </summary>
    public static class KoganeLayout
    {
        public const float Width = 16f;
        public const float Height = 9f;

        /// <summary>カメラの位置と、16:9 での縦の半分の大きさ。</summary>
        public static readonly Vector3 CameraPosition = new(0f, 0f, -10f);

        public const float CameraSize = 4.5f;

        /// <summary>床の高さ（人の足もと）。</summary>
        public const float FloorY = -1.4f;

        /// <summary>棚の枠の中心（左上から右へ、上の段 → 下の段）。</summary>
        public static Vector3 Slot(int i)
        {
            var col = i % 4;
            var row = i / 4;
            return new Vector3(1.4f + (col * 1.5f), 2.35f - (row * 1.45f), 0f);
        }

        /// <summary>棚の数字の位置（枠の右下）。</summary>
        public static Vector3 SlotCount(int i) => Slot(i) + new Vector3(0.48f, -0.42f, 0f);

        public static readonly Vector3 Keeper = new(-5.6f, FloorY + 1.1f, 0f);
        public static readonly Vector3 Counter = new(-2.9f, FloorY + 1.1f, 0f);
        public static readonly Vector3 Door = new(8.6f, FloorY + 1.1f, 0f);

        /// <summary>棚の前で品を見る位置（枠の真下の床）。</summary>
        public static Vector3 BeforeSlot(int i) => new(Slot(i).x, FloorY + 1.1f, 0f);

        /// <summary>手に持った品の位置（人の位置から）。</summary>
        public static readonly Vector3 HandOffset = new(-0.55f, -0.1f, 0f);

        /// <summary>横長の範囲で、16:9 より縦長でも店の左右が切れないカメラの大きさ。</summary>
        public static float CameraSizeFor(float aspect)
        {
            var needHalfWidth = Width / 2f;
            return Mathf.Max(CameraSize, needHalfWidth / Mathf.Max(0.1f, aspect));
        }
    }
}
