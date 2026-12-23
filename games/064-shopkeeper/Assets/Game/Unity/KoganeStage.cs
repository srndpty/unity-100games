#nullable enable
using System;
using Game.App;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// 店の絵（Prefab）。背景・店主・棚 8 枠（品と数）・客と手に持った品を、Flow のその Tick の状態から描く（補間しない）。
    /// 棚の枠は棚に並んでいる品（取り置きを含む）を品の番号順に詰めて割り当てる。客の位置は営業の段の進み具合（Tick）だけで決める。
    /// </summary>
    public sealed class KoganeStage : MonoBehaviour
    {
        /// <summary>棚の数字の絵（1〜9）。</summary>
        public const int MaxCountDigit = 9;

        public const int BackgroundOrder = 0;
        public const int ShelfOrder = 10;
        public const int CountOrder = 11;
        public const int PersonOrder = 20;
        public const int HandOrder = 21;

        public const float PersonScale = 2.2f;
        public const float ItemScale = 1.25f;

        [SerializeField] private SpriteRenderer? _background;
        [SerializeField] private SpriteRenderer? _keeper;
        [SerializeField] private SpriteRenderer? _customer;
        [SerializeField] private SpriteRenderer? _hand;
        [SerializeField] private SpriteRenderer[] _slotItems = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer[] _slotCounts = Array.Empty<SpriteRenderer>();
        [SerializeField] private Sprite[] _itemSprites = Array.Empty<Sprite>();
        [SerializeField] private Sprite[] _customerSprites = Array.Empty<Sprite>();
        [SerializeField] private Sprite[] _digitSprites = Array.Empty<Sprite>();

        private readonly int[] _slotOf = new int[ShopConfig.ItemCount];

        /// <summary>今描いている棚の枠の品（空なら -1、テストで Core と照合する）。</summary>
        public int SlotItem(int slot) => _slotItems[slot].enabled ? Array.IndexOf(_itemSprites, _slotItems[slot].sprite) : -1;

        /// <summary>今描いている棚の枠の数（数字を描いていなければ 0）。</summary>
        public int SlotCount(int slot) => _slotCounts[slot].enabled ? Array.IndexOf(_digitSprites, _slotCounts[slot].sprite) + 1 : 0;

        public bool CustomerVisible => _customer != null && _customer.enabled;

        public Vector3 CustomerPosition => _customer!.transform.localPosition;

        /// <summary>客が手に持っている品（なければ -1）。</summary>
        public int HandItem => _hand != null && _hand.enabled ? Array.IndexOf(_itemSprites, _hand.sprite) : -1;

        /// <summary>参照・数・置き場所が生成と同じ関数の値か（違えば理由、027）。</summary>
        public string? Mismatch()
        {
            if (_background == null || _keeper == null || _customer == null || _hand == null) { return "背景・店主・客・手の参照がありません"; }
            if (_slotItems.Length != ShopConfig.ShelfKinds || _slotCounts.Length != ShopConfig.ShelfKinds) { return $"棚の枠は {ShopConfig.ShelfKinds}（{_slotItems.Length}・{_slotCounts.Length}）"; }
            if (_itemSprites.Length != ShopConfig.ItemCount) { return $"品の絵は {ShopConfig.ItemCount}（{_itemSprites.Length}）"; }
            if (_customerSprites.Length != ShopConfig.TypeCount) { return $"客の絵は {ShopConfig.TypeCount}（{_customerSprites.Length}）"; }
            if (_digitSprites.Length != MaxCountDigit) { return $"数字の絵は {MaxCountDigit}（{_digitSprites.Length}）"; }
            for (var i = 0; i < ShopConfig.ShelfKinds; i++)
            {
                if (_slotItems[i] == null || _slotCounts[i] == null) { return $"棚の枠 {i} の参照がありません"; }
                if (!Near(_slotItems[i].transform.localPosition, KoganeLayout.Slot(i))) { return $"棚の枠 {i} の位置が違います"; }
                if (!Near(_slotCounts[i].transform.localPosition, KoganeLayout.SlotCount(i))) { return $"棚の数 {i} の位置が違います"; }
                if (_slotItems[i].sortingOrder != ShelfOrder || _slotCounts[i].sortingOrder != CountOrder) { return $"棚の枠 {i} の描画順が違います"; }
            }

            foreach (var s in _itemSprites) { if (s == null) { return "品の絵がありません"; } }
            foreach (var s in _customerSprites) { if (s == null) { return "客の絵がありません"; } }
            foreach (var s in _digitSprites) { if (s == null) { return "数字の絵がありません"; } }
            if (!Near(_keeper.transform.localPosition, KoganeLayout.Keeper)) { return "店主の位置が違います"; }
            if (_background.sortingOrder != BackgroundOrder || _customer.sortingOrder != PersonOrder || _hand.sortingOrder != HandOrder) { return "描画順が違います"; }
            if (transform.localScale != Vector3.one) { return "Stage の大きさが 1 ではありません"; }
            return null;
        }

        public void Show(ShopFlow flow)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            var run = flow.Run;
            ShowShelf(run);
            ShowCustomer(flow, run);
        }

        private void ShowShelf(ShopRun? run)
        {
            var slot = 0;
            for (var i = 0; i < ShopConfig.ItemCount; i++)
            {
                _slotOf[i] = -1;
                if (run == null || run.OnShelf(i) <= 0 || slot >= ShopConfig.ShelfKinds) { continue; }
                _slotOf[i] = slot;
                var count = run.Shelf[i];
                var item = _slotItems[slot];
                item.enabled = true;
                item.sprite = _itemSprites[i];

                // 取り置きだけになった枠は薄く描く（客が手に持っている）
                item.color = count > 0 ? Color.white : new Color(1f, 1f, 1f, 0.3f);
                var digit = _slotCounts[slot];
                digit.enabled = count > 0;
                if (count > 0) { digit.sprite = _digitSprites[Math.Min(MaxCountDigit, count) - 1]; }
                slot++;
            }

            for (; slot < ShopConfig.ShelfKinds; slot++)
            {
                _slotItems[slot].enabled = false;
                _slotCounts[slot].enabled = false;
            }
        }

        private void ShowCustomer(ShopFlow flow, ShopRun? run)
        {
            var v = flow.Visitor;
            var visible = run != null && v != null && flow.Visit != Visit.None && flow.Screen is FlowScreen.Business or FlowScreen.Paused or FlowScreen.Confirm;
            _customer!.enabled = visible;
            _hand!.enabled = false;
            if (!visible) { return; }

            _customer.sprite = _customerSprites[v!.Type];
            var item = flow.VisitItem;
            var shelfStop = KoganeLayout.BeforeSlot(item >= 0 && _slotOf[item] >= 0 ? _slotOf[item] : 2);
            var p = flow.VisitLength > 0 ? 1f - (flow.VisitTicks / (float)flow.VisitLength) : 1f;
            Vector3 at;
            var holding = false;
            switch (flow.Visit)
            {
                case Visit.Entering when item >= 0:
                    at = p < 0.5f ? Vector3.Lerp(KoganeLayout.Door, shelfStop, p * 2f) : Vector3.Lerp(shelfStop, KoganeLayout.Counter, (p - 0.5f) * 2f);
                    holding = p >= 0.5f;
                    _customer.flipX = false;
                    break;
                case Visit.Entering:
                    at = Vector3.Lerp(KoganeLayout.Door, shelfStop, p);
                    _customer.flipX = false;
                    break;
                case Visit.Haggling:
                    at = KoganeLayout.Counter;
                    holding = true;
                    _customer.flipX = false;
                    break;
                default:
                    var from = item >= 0 ? KoganeLayout.Counter : shelfStop;
                    at = Vector3.Lerp(from, KoganeLayout.Door, p);
                    holding = item >= 0 && run!.LastDeal != null && run.LastDeal.State == DealState.Sold;
                    _customer.flipX = true;
                    break;
            }

            _customer.transform.localPosition = at;
            if (holding && item >= 0)
            {
                _hand.enabled = true;
                _hand.sprite = _itemSprites[item];
                var offset = KoganeLayout.HandOffset;
                if (_customer.flipX) { offset.x = -offset.x; }
                _hand.transform.localPosition = at + offset;
            }
        }

        private static bool Near(Vector3 a, Vector3 b) => (a - b).sqrMagnitude < 1e-6f;
    }
}
