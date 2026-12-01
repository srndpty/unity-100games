#nullable enable
using System;
using System.Collections.Generic;
using Game.App;
using Game.Core;
using IntGeometry;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// 店（床と席の 1 枚絵）・席の客と料理と食器・行列・料理口・給仕・料理人・予約の番号札の Stage（Prefab）。
    /// Core の状態をその Tick のまま写すだけで、自分では状態を持たない。部品は Core の番号順に並べ、
    /// 位置は <see cref="KomaLayout"/> と同じ関数で決めて <see cref="Mismatch"/> で照合する。
    /// </summary>
    public sealed class KomaStage : MonoBehaviour
    {
        public const int FloorOrder = 0;
        public const int DirtyOrder = 5;
        public const int DishOrder = 6;
        public const int PersonOrder = 10;
        public const int RingOrder = 9;
        public const int GaugeOrder = 20;
        public const int BubbleOrder = 22;
        public const int StaffOrder = 30;
        public const int HandOrder = 31;
        public const int MarkerOrder = 40;

        public const int MaxPartySize = 4;
        public const float PersonScale = 0.62f;
        public const float QueuePersonScale = 0.55f;
        public const float DishScale = 0.62f;
        public const float GaugeWidth = 1.0f;
        public const float GaugeHeight = 0.11f;

        /// <summary>吹き出しの絵の番号。</summary>
        public enum BubbleKind
        {
            Menu,
            Order,
            Food,
            Check,
        }

        public const int BubbleKinds = 4;

        [SerializeField] private SpriteRenderer? _floor;
        [SerializeField] private SpriteRenderer[] _seats = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer[] _tableDishes = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer[] _tableDirty = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer[] _tableBubbles = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer[] _tableGaugeBacks = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer[] _tableGaugeFills = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer[] _queuePeople = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer[] _queueGaugeBacks = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer[] _queueGaugeFills = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer[] _queueRings = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer[] _passDishes = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer[] _escort = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer? _waiter;
        [SerializeField] private SpriteRenderer? _hand;
        [SerializeField] private SpriteRenderer? _chef;
        [SerializeField] private SpriteRenderer? _pot;
        [SerializeField] private SpriteRenderer? _cookBack;
        [SerializeField] private SpriteRenderer? _cookFill;
        [SerializeField] private SpriteRenderer[] _markers = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer? _hover;
        [SerializeField] private Sprite[] _customerSprites = Array.Empty<Sprite>();
        [SerializeField] private Sprite[] _dishSprites = Array.Empty<Sprite>();
        [SerializeField] private Sprite[] _bubbleSprites = Array.Empty<Sprite>();
        [SerializeField] private Sprite[] _digitSprites = Array.Empty<Sprite>();
        [SerializeField] private Sprite? _dirtySprite;

        public static DinerLayout Layout => KomaLayout.Layout;

        public static int TableCount => Layout.Tables.Count;

        public static int QueueSlots => Layout.QueueSlots.Count;

        public static int PassSlots => Layout.PassSlots.Count;

        public SpriteRenderer Floor => _floor!;

        public IReadOnlyList<SpriteRenderer> Seats => _seats;

        public IReadOnlyList<SpriteRenderer> TableDishes => _tableDishes;

        public IReadOnlyList<SpriteRenderer> TableDirty => _tableDirty;

        public IReadOnlyList<SpriteRenderer> TableBubbles => _tableBubbles;

        public IReadOnlyList<SpriteRenderer> TableGaugeFills => _tableGaugeFills;

        public IReadOnlyList<SpriteRenderer> QueuePeople => _queuePeople;

        public IReadOnlyList<SpriteRenderer> QueueRings => _queueRings;

        public IReadOnlyList<SpriteRenderer> PassDishes => _passDishes;

        public IReadOnlyList<SpriteRenderer> Escort => _escort;

        public SpriteRenderer Waiter => _waiter!;

        public SpriteRenderer Hand => _hand!;

        public SpriteRenderer Pot => _pot!;

        public IReadOnlyList<SpriteRenderer> Markers => _markers;

        public SpriteRenderer Hover => _hover!;

        public Sprite CustomerSprite(CustomerKind kind) => _customerSprites[(int)kind];

        public Sprite DishSprite(CustomerKind kind) => _dishSprites[(int)kind];

        public Sprite BubbleSprite(BubbleKind kind) => _bubbleSprites[(int)kind];

        public Sprite DirtySprite => _dirtySprite!;

        // ---- 置き場所（生成と照合と描画で同じ関数を使う） ----

        public static Vector3 TableCenter(int table) => KomaLayout.World(Layout.Tables[table].Center);

        /// <summary>席の椅子の位置（席の中心から）。4 人席は左右に 2 つずつ、2 人席は左右に 1 つずつ。</summary>
        public static Vector3 SeatOffset(int seats, int k)
        {
            var side = k % 2 == 0 ? -0.72f : 0.72f;
            if (seats <= 2) { return new Vector3(side, 0.05f, 0f); }
            return new Vector3(side, k < 2 ? 0.3f : -0.28f, 0f);
        }

        /// <summary>席の k 人目の位置（2 人席の 3・4 人目の部品は使わないが、4 人席と同じ所に置く）。</summary>
        public static Vector3 SeatPosition(int table, int k) => TableCenter(table) + SeatOffset(Math.Max(Layout.Tables[table].Seats, k + 1), k);

        public static Vector3 TableGauge(int table) => TableCenter(table) + new Vector3(0f, Layout.Tables[table].Seats > 2 ? -0.72f : -0.52f, 0f);

        public static Vector3 TableBubble(int table) => TableCenter(table) + new Vector3(0f, Layout.Tables[table].Seats > 2 ? 0.66f : 0.5f, 0f);

        public static Vector3 QueueCenter(int slot) => KomaLayout.World(Layout.QueueSlots[slot]);

        public static Vector3 QueuePerson(int slot, int k) => QueueCenter(slot) + new Vector3(-0.42f + (0.28f * k), 0.06f, 0f);

        public static Vector3 QueueGauge(int slot) => QueueCenter(slot) + new Vector3(0f, -0.36f, 0f);

        public static Vector3 PassCenter(int slot) => KomaLayout.World(Layout.PassSlots[slot]);

        public static Vector3 ChefCenter => KomaLayout.World(Layout.ChefSpot);

        public static Vector3 PotCenter => ChefCenter + new Vector3(-1.0f, -0.15f, 0f);

        public static Vector3 CookGauge => PotCenter + new Vector3(0f, 0.5f, 0f);

        public static Vector3 HandOffset => new(0.32f, 0.08f, 0f);

        /// <summary>案内中の組（給仕の後ろについて歩く）の k 人目。</summary>
        public static Vector3 EscortOffset(int k) => new(-0.45f - (0.25f * k), -0.05f, 0f);

        /// <summary>予約の番号札の位置。同じ対象に何枚も付くときは横にずらす。</summary>
        public static Vector3 MarkerAt(Vector3 target, int stacked) => target + new Vector3(-0.55f + (0.36f * stacked), 0.62f, 0f);

        /// <summary>作業の対象の位置（席、配膳で料理を受け取る前なら料理口の料理、案内を連れ出す前なら行列の組）。</summary>
        public static Vector3? TaskTarget(Day day, WaiterTask t)
        {
            switch (t.Kind)
            {
                case TaskKind.Seat when t.Step == 0:
                    var slot = day.Queue.IndexOf(t.Party);
                    return slot >= 0 ? QueueCenter(slot) : TableCenter(t.Table);
                case TaskKind.Serve when t.Step == 0:
                    var pass = day.PassSlotOf(t.Party);
                    return pass >= 0 ? PassCenter(pass) : TableCenter(t.Table);
                default:
                    return t.Table >= 0 ? TableCenter(t.Table) : null;
            }
        }

        /// <summary>今の状態を写す。1 日が無い（タイトル）ときは、誰もいない店と給仕・料理人を描く。</summary>
        public void Show(DinerFlow flow, ClickTarget hover)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            var day = flow.Day;
            if (day == null)
            {
                ShowEmpty();
                return;
            }

            ShowTables(day);
            ShowQueue(day, flow.SelectedParty);
            for (var s = 0; s < _passDishes.Length; s++)
            {
                var p = s < day.PassCount ? day.PassAt(s) : -1;
                _passDishes[s].enabled = p >= 0;
                if (p >= 0) { _passDishes[s].sprite = DishSprite(day.Parties[p].Kind); }
            }

            // 給仕と手の物、案内中の組
            var at = KomaLayout.World(day.WaiterPosition);
            Waiter.enabled = true;
            Waiter.transform.localPosition = at;
            var next = day.Path.Count > 0 ? KomaLayout.World(day.Layout.Nodes[day.Path[0]]) : at;
            if (Mathf.Abs(next.x - at.x) > 0.001f) { Waiter.flipX = next.x < at.x; }
            Hand.transform.localPosition = at + new Vector3(Waiter.flipX ? -HandOffset.x : HandOffset.x, HandOffset.y, 0f);
            Hand.enabled = day.Hand != HandKind.None;
            if (day.Hand == HandKind.Dish) { Hand.sprite = DishSprite(day.Parties[day.HandParty].Kind); }
            else if (day.Hand == HandKind.Dishes) { Hand.sprite = DirtySprite; }
            var escorted = -1;
            foreach (var p in day.Parties)
            {
                if (p.State == PartyState.Escorted) { escorted = p.Id; }
            }

            for (var k = 0; k < _escort.Length; k++)
            {
                var on = escorted >= 0 && k < day.Parties[escorted].Size;
                _escort[k].enabled = on;
                if (!on) { continue; }
                _escort[k].sprite = CustomerSprite(day.Parties[escorted].Kind);
                var off = EscortOffset(k);
                _escort[k].transform.localPosition = at + new Vector3(Waiter.flipX ? -off.x : off.x, off.y, 0f);
            }

            // 料理人：作っている間は鍋とゲージ
            var cooking = day.Cooking >= 0;
            Pot.enabled = cooking;
            _cookBack!.enabled = cooking;
            _cookFill!.enabled = cooking;
            if (cooking)
            {
                var total = day.TypeOf(day.Parties[day.Cooking].Kind).CookTicks;
                var ratio = total <= 0 ? 1f : Mathf.Clamp01((total - day.CookLeft) / (float)total);
                Gauge(_cookFill, CookGauge, ratio, new Color(1f, 0.62f, 0.2f, 1f));
            }

            ShowMarkers(day);
            ShowHover(flow.Screen == FlowScreen.Service ? hover : default, day);
        }

        private void ShowTables(Day day)
        {
            for (var t = 0; t < _tableDishes.Length; t++)
            {
                var party = day.PartyAt(t);
                var p = party >= 0 ? day.Parties[party] : null;
                for (var k = 0; k < MaxPartySize; k++)
                {
                    var seat = _seats[(t * MaxPartySize) + k];
                    var on = p != null && k < p.Size;
                    seat.enabled = on;
                    if (on) { seat.sprite = CustomerSprite(p!.Kind); }
                }

                _tableDirty[t].enabled = day.TableStateOf(t) == TableState.Dirty;
                var dish = _tableDishes[t];
                dish.enabled = p != null && p.State == PartyState.Eating;
                if (dish.enabled) { dish.sprite = DishSprite(p!.Kind); }
                var bubble = _tableBubbles[t];
                BubbleKind? kind = p?.State switch
                {
                    PartyState.Browsing => BubbleKind.Menu,
                    PartyState.WaitingOrder => BubbleKind.Order,
                    PartyState.WaitingFood => BubbleKind.Food,
                    PartyState.WaitingCheck => BubbleKind.Check,
                    _ => null,
                };
                bubble.enabled = kind.HasValue;
                if (kind.HasValue) { bubble.sprite = BubbleSprite(kind.Value); }
                ShowMood(day, p, _tableGaugeBacks[t], _tableGaugeFills[t], TableGauge(t));
            }
        }

        private void ShowQueue(Day day, int selected)
        {
            for (var s = 0; s < _queueRings.Length; s++)
            {
                var party = s < day.Queue.Count ? day.Queue[s] : -1;
                var p = party >= 0 ? day.Parties[party] : null;
                for (var k = 0; k < MaxPartySize; k++)
                {
                    var person = _queuePeople[(s * MaxPartySize) + k];
                    var on = p != null && k < p.Size;
                    person.enabled = on;
                    if (on) { person.sprite = CustomerSprite(p!.Kind); }
                }

                _queueRings[s].enabled = p != null && p.Id == selected;
                ShowMood(day, p, _queueGaugeBacks[s], _queueGaugeFills[s], QueueGauge(s));
            }
        }

        /// <summary>満足度のゲージ。猶予を過ぎて下がっている間は枠を赤くする。</summary>
        private static void ShowMood(Day day, Party? p, SpriteRenderer back, SpriteRenderer fill, Vector3 at)
        {
            var on = p != null && p.IsInside && p.State != PartyState.Escorted;
            back.enabled = on;
            fill.enabled = on;
            if (!on) { return; }
            var ratio = p!.Satisfaction / (float)DinerConfig.MaxSatisfaction;
            var color = ratio > 0.6f ? new Color(0.45f, 0.85f, 0.4f, 1f) : ratio > 0.3f ? new Color(1f, 0.78f, 0.25f, 1f) : new Color(1f, 0.35f, 0.3f, 1f);
            Gauge(fill, at, ratio, color);
            back.color = p.IsWaiting && day.GraceLeft(p.Id) == 0 ? new Color(0.75f, 0.12f, 0.1f, 0.95f) : new Color(0.12f, 0.1f, 0.1f, 0.85f);
        }

        private static void Gauge(SpriteRenderer fill, Vector3 center, float ratio, Color color)
        {
            fill.transform.localPosition = center + new Vector3(-GaugeWidth * (1f - ratio) / 2f, 0f, 0f);
            fill.transform.localScale = new Vector3(GaugeWidth * ratio, GaugeHeight, 1f);
            fill.color = color;
        }

        private void ShowMarkers(Day day)
        {
            var used = new List<Vector3>();
            for (var i = 0; i < _markers.Length; i++)
            {
                var marker = _markers[i];
                var target = i < day.Tasks.Count ? TaskTarget(day, day.Tasks[i]) : null;
                marker.enabled = target.HasValue;
                if (!target.HasValue) { continue; }
                var stacked = 0;
                foreach (var u in used)
                {
                    if ((u - target.Value).sqrMagnitude < 0.01f) { stacked++; }
                }

                used.Add(target.Value);
                marker.transform.localPosition = MarkerAt(target.Value, stacked);
            }
        }

        private void ShowHover(ClickTarget hover, Day? day)
        {
            Vector3? at = hover.Kind switch
            {
                ClickTargetKind.Table => TableCenter(hover.Index),
                ClickTargetKind.Queue when day != null && hover.Index < day.Queue.Count => QueueCenter(hover.Index),
                ClickTargetKind.Pass when day != null && day.PassAt(hover.Index) >= 0 => PassCenter(hover.Index),
                _ => null,
            };
            Hover.enabled = at.HasValue;
            if (!at.HasValue) { return; }
            Hover.transform.localPosition = at.Value;
            var size = hover.Kind == ClickTargetKind.Table ? (Layout.Tables[hover.Index].Seats > 2 ? new Vector3(2.1f, 1.9f, 1f) : new Vector3(2.1f, 1.5f, 1f)) : hover.Kind == ClickTargetKind.Queue ? new Vector3(1.9f, 1f, 1f) : new Vector3(1f, 1f, 1f);
            Hover.transform.localScale = size;
        }

        private void ShowEmpty()
        {
            foreach (var r in _seats) { r.enabled = false; }
            foreach (var r in _tableDishes) { r.enabled = false; }
            foreach (var r in _tableDirty) { r.enabled = false; }
            foreach (var r in _tableBubbles) { r.enabled = false; }
            foreach (var r in _tableGaugeBacks) { r.enabled = false; }
            foreach (var r in _tableGaugeFills) { r.enabled = false; }
            foreach (var r in _queuePeople) { r.enabled = false; }
            foreach (var r in _queueGaugeBacks) { r.enabled = false; }
            foreach (var r in _queueGaugeFills) { r.enabled = false; }
            foreach (var r in _queueRings) { r.enabled = false; }
            foreach (var r in _passDishes) { r.enabled = false; }
            foreach (var r in _escort) { r.enabled = false; }
            foreach (var r in _markers) { r.enabled = false; }
            Hover.enabled = false;
            Hand.enabled = false;
            Pot.enabled = false;
            _cookBack!.enabled = false;
            _cookFill!.enabled = false;
            Waiter.enabled = true;
            Waiter.flipX = false;
            Waiter.transform.localPosition = KomaLayout.World(Layout.Nodes[DinerLayout.HostNode]);
        }

        /// <summary>Prefab が期待する構成と合わなければ理由を返す。</summary>
        public string? Mismatch()
        {
            if (_floor == null || _floor.sprite == null) { return "床の 1 枚絵がない"; }
            if (_floor.transform.localPosition.sqrMagnitude > 1e-6f || _floor.sortingOrder != FloorOrder) { return "床の位置か描画順が違う"; }
            if (_customerSprites.Length != DinerConfig.TypeCount || Array.Exists(_customerSprites, s => s == null)) { return "客の絵が足りない"; }
            if (_dishSprites.Length != DinerConfig.TypeCount || Array.Exists(_dishSprites, s => s == null)) { return "料理の絵が足りない"; }
            if (_bubbleSprites.Length != BubbleKinds || Array.Exists(_bubbleSprites, s => s == null)) { return "吹き出しの絵が足りない"; }
            if (_dirtySprite == null) { return "食器の絵がない"; }
            var n = TableCount;
            if (_seats.Length != n * MaxPartySize || _tableDishes.Length != n || _tableDirty.Length != n || _tableBubbles.Length != n || _tableGaugeBacks.Length != n || _tableGaugeFills.Length != n)
            {
                return $"席の部品の数が違う（席 {n}）";
            }

            for (var t = 0; t < n; t++)
            {
                var at = TableCenter(t);
                for (var k = 0; k < MaxPartySize; k++)
                {
                    var err = Check(_seats[(t * MaxPartySize) + k], SeatPosition(t, k), PersonOrder, $"席 {t} の客 {k}");
                    if (err != null) { return err; }
                }

                var errs = new[]
                {
                    Check(_tableDishes[t], at, DishOrder, $"席 {t} の料理"),
                    Check(_tableDirty[t], at, DirtyOrder, $"席 {t} の食器"),
                    Check(_tableBubbles[t], TableBubble(t), BubbleOrder, $"席 {t} の吹き出し"),
                    Check(_tableGaugeBacks[t], TableGauge(t), GaugeOrder, $"席 {t} のゲージ"),
                };
                foreach (var e in errs)
                {
                    if (e != null) { return e; }
                }

                if (_tableGaugeFills[t] == null || _tableGaugeFills[t].sortingOrder != GaugeOrder + 1) { return $"席 {t} のゲージの中身が違う"; }
            }

            var q = QueueSlots;
            if (_queuePeople.Length != q * MaxPartySize || _queueGaugeBacks.Length != q || _queueGaugeFills.Length != q || _queueRings.Length != q) { return $"行列の部品の数が違う（{q} 組）"; }
            for (var s = 0; s < q; s++)
            {
                for (var k = 0; k < MaxPartySize; k++)
                {
                    var e = Check(_queuePeople[(s * MaxPartySize) + k], QueuePerson(s, k), PersonOrder, $"行列 {s} の客 {k}");
                    if (e != null) { return e; }
                }

                var e2 = Check(_queueGaugeBacks[s], QueueGauge(s), GaugeOrder, $"行列 {s} のゲージ") ?? Check(_queueRings[s], QueueCenter(s), RingOrder, $"行列 {s} の選択の輪");
                if (e2 != null) { return e2; }
                if (_queueGaugeFills[s] == null || _queueGaugeFills[s].sortingOrder != GaugeOrder + 1) { return $"行列 {s} のゲージの中身が違う"; }
            }

            if (_passDishes.Length != PassSlots) { return $"料理口の部品が {_passDishes.Length}（{PassSlots}）"; }
            for (var s = 0; s < PassSlots; s++)
            {
                var e = Check(_passDishes[s], PassCenter(s), DishOrder, $"料理口 {s}");
                if (e != null) { return e; }
            }

            if (_escort.Length != MaxPartySize || Array.Exists(_escort, r => r == null || r.sortingOrder != PersonOrder)) { return "案内中の組の部品が違う"; }
            if (_waiter == null || _waiter.sortingOrder != StaffOrder || _waiter.sprite == null) { return "給仕の部品が違う"; }
            if (_hand == null || _hand.sortingOrder != HandOrder) { return "給仕の手の部品が違う"; }
            if (_chef == null || _chef.sprite == null) { return "料理人の部品がない"; }
            var chefErr = Check(_chef, ChefCenter, StaffOrder, "料理人") ?? Check(_pot, PotCenter, DishOrder, "鍋") ?? Check(_cookBack, CookGauge, GaugeOrder, "調理のゲージ");
            if (chefErr != null) { return chefErr; }
            if (_cookFill == null || _cookFill.sortingOrder != GaugeOrder + 1) { return "調理のゲージの中身が違う"; }
            if (_markers.Length != KomaHud.TaskCards) { return $"予約の番号札が {_markers.Length}（{KomaHud.TaskCards}）"; }
            for (var i = 0; i < _markers.Length; i++)
            {
                if (_markers[i] == null || _markers[i].sortingOrder != MarkerOrder || _markers[i].sprite == null) { return $"予約の番号札 {i + 1} が違う"; }
                if (_digitSprites.Length != _markers.Length || _markers[i].sprite != _digitSprites[i]) { return $"予約の番号札 {i + 1} の数字の絵が違う"; }
            }

            if (_hover == null || _hover.sortingOrder != RingOrder || _hover.sprite == null) { return "指している物の枠が違う"; }
            return null;
        }

        private static string? Check(SpriteRenderer? r, Vector3 pos, int order, string what)
        {
            if (r == null) { return $"{what}の部品がない"; }
            if ((r.transform.localPosition - pos).sqrMagnitude > 1e-6f) { return $"{what}の位置が {r.transform.localPosition}（{pos}）"; }
            if (r.sortingOrder != order) { return $"{what}の描画順が {r.sortingOrder}（{order}）"; }
            return null;
        }
    }
}
