using System;
using TileMotion;

namespace Game.Core
{
    /// <summary>命令を受け付けない理由。拒否は状態・所持品・ハッシュを変えない。</summary>
    public enum Reject
    {
        None,

        /// <summary>試合が終わっている。</summary>
        Finished,

        /// <summary>未知の命令・範囲外の値。</summary>
        BadCommand,

        /// <summary>存在しないレシピ。</summary>
        UnknownRecipe,

        /// <summary>材料が足りない。</summary>
        MissingInput,

        /// <summary>所持品に入らない（材料を除いた後でも）。</summary>
        NoSpace,

        /// <summary>燃えている火の近くでしか作れない。</summary>
        NeedsFire,

        /// <summary>前のマスに置けない（地図の外・水・採集物・火・自分の体と重なる）。</summary>
        FrontBlocked,

        /// <summary>もう持っている（背負い袋）。</summary>
        AlreadyOwned,

        /// <summary>空の枠。</summary>
        EmptySlot,

        /// <summary>枠の中身が押したときと違う。</summary>
        SlotChanged,

        /// <summary>使い道のない品目（道具・縄・石・丸太などを火の外で）。</summary>
        NotUsable,

        /// <summary>満腹なので食べない。</summary>
        NotHungry,

        /// <summary>くべる火が近くにない。</summary>
        NoFireNearby,

        /// <summary>火の燃料が上限。</summary>
        FireFull,

        /// <summary>もうたいまつを持っている。</summary>
        TorchLit,

        /// <summary>前にも足元にも採れる物がない。</summary>
        NothingHere,

        /// <summary>道具がない（木は斧、大岩はつるはし）。</summary>
        NeedsTool,

        /// <summary>同じ物をもう採っている。</summary>
        AlreadyGathering,
    }

    public enum RunResult
    {
        Playing,

        /// <summary>最後の日の夜の終わりまで体力が残った。</summary>
        Won,

        /// <summary>体力が 0 になった。</summary>
        Lost,
    }

    /// <summary>倒れた原因（最後に体力を 0 にした被害）。</summary>
    public enum LossCause
    {
        None,
        Starved,
        Darkness,
    }

    public enum CommandKind
    {
        /// <summary>前（なければ足元）の物を採り始める。移動・別の命令で中断する。</summary>
        Gather,

        /// <summary>レシピ <see cref="SurvivalCommand.Index"/> を作る。</summary>
        Craft,

        /// <summary>枠 <see cref="SurvivalCommand.Index"/> の物を使う：食べる・たいまつを灯す・火にくべる。</summary>
        Use,

        /// <summary>枠 <see cref="SurvivalCommand.Index"/> の物を 1 つ捨てる。</summary>
        Discard,
    }

    public readonly struct SurvivalCommand : IEquatable<SurvivalCommand>
    {
        private SurvivalCommand(CommandKind kind, int index, ItemKind item)
        {
            Kind = kind;
            Index = index;
            Item = item;
        }

        public CommandKind Kind { get; }

        /// <summary>レシピの番号（0 から）か枠の番号。</summary>
        public int Index { get; }

        /// <summary>使う・捨てるで、押したときに枠にあった品目（None なら照合しない）。違えば <see cref="Reject.SlotChanged"/>。</summary>
        public ItemKind Item { get; }

        public static SurvivalCommand Gather() => new(CommandKind.Gather, 0, ItemKind.None);

        public static SurvivalCommand Craft(int recipe) => new(CommandKind.Craft, recipe, ItemKind.None);

        public static SurvivalCommand Use(int slot, ItemKind expected = ItemKind.None) => new(CommandKind.Use, slot, expected);

        public static SurvivalCommand Discard(int slot, ItemKind expected = ItemKind.None) => new(CommandKind.Discard, slot, expected);

        public bool Equals(SurvivalCommand other) => Kind == other.Kind && Index == other.Index && Item == other.Item;

        public override bool Equals(object? obj) => obj is SurvivalCommand other && Equals(other);

        public override int GetHashCode() => ((int)Kind * 1024) + (Index * 16) + (int)Item;

        public override string ToString() => Kind switch
        {
            CommandKind.Gather => "採集",
            CommandKind.Craft => $"クラフト {Index}",
            CommandKind.Use => $"使う 枠{Index}（{Item}）",
            _ => $"捨てる 枠{Index}（{Item}）",
        };

        public static bool operator ==(SurvivalCommand left, SurvivalCommand right) => left.Equals(right);

        public static bool operator !=(SurvivalCommand left, SurvivalCommand right) => !left.Equals(right);
    }

    public readonly struct Outcome : IEquatable<Outcome>
    {
        private Outcome(bool accepted, Reject reason)
        {
            Accepted = accepted;
            Reason = reason;
        }

        public bool Accepted { get; }
        public Reject Reason { get; }

        public static Outcome Ok { get; } = new(true, Reject.None);

        public static Outcome Fail(Reject reason) => new(false, reason);

        public bool Equals(Outcome other) => Accepted == other.Accepted && Reason == other.Reason;

        public override bool Equals(object? obj) => obj is Outcome other && Equals(other);

        public override int GetHashCode() => ((int)Reason * 2) + (Accepted ? 1 : 0);

        public override string ToString() => Accepted ? "受理" : $"拒否（{Reason}）";

        public static bool operator ==(Outcome left, Outcome right) => left.Equals(right);

        public static bool operator !=(Outcome left, Outcome right) => !left.Equals(right);
    }

    public enum SurvivalEventKind
    {
        GatherStarted,

        /// <summary>採れた（Item × Value、Cell は採集物のマス）。</summary>
        Gathered,

        /// <summary>採集が中断された（移動・別の命令・入らない）。</summary>
        GatherStopped,

        /// <summary>レシピ Value を作った。</summary>
        Crafted,

        /// <summary>火を Cell に置いた。</summary>
        FirePlaced,

        /// <summary>Item を食べた（Value は回復量）。</summary>
        Ate,

        TorchLit,
        TorchOut,

        /// <summary>Cell の火に Item をくべた。</summary>
        Fed,

        /// <summary>Cell の火が消えた。</summary>
        FireOut,

        Discarded,

        /// <summary>闇で Value の被害。</summary>
        DarkHurt,

        /// <summary>飢えで Value の被害。</summary>
        StarveHurt,

        /// <summary>区間が Value（<see cref="DayPhase"/>）になった。</summary>
        PhaseChanged,

        Won,
        Lost,
    }

    public readonly struct SurvivalEvent : IEquatable<SurvivalEvent>
    {
        public SurvivalEvent(SurvivalEventKind kind, int cell, ItemKind item, int value)
        {
            Kind = kind;
            Cell = cell;
            Item = item;
            Value = value;
        }

        public SurvivalEventKind Kind { get; }
        public int Cell { get; }
        public ItemKind Item { get; }
        public int Value { get; }

        public bool Equals(SurvivalEvent other) => Kind == other.Kind && Cell == other.Cell && Item == other.Item && Value == other.Value;

        public override bool Equals(object? obj) => obj is SurvivalEvent other && Equals(other);

        public override int GetHashCode() => ((int)Kind * 65536) + (Cell * 16) + (int)Item + (Value * 131);

        public override string ToString() => $"{Kind} @{Cell} {Item} {Value}";

        public static bool operator ==(SurvivalEvent left, SurvivalEvent right) => left.Equals(right);

        public static bool operator !=(SurvivalEvent left, SurvivalEvent right) => !left.Equals(right);
    }

    /// <summary>品目ごとの累計と記録。保存則：生まれた数（採集・クラフト）＝ 消費した数（材料・食べた・灯した・くべた・捨てた）＋ 所持品にある数。</summary>
    public sealed class Ledger
    {
        private readonly long[] _produced = new long[Kinds.ItemSlots];
        private readonly long[] _consumed = new long[Kinds.ItemSlots];
        private readonly int[] _crafted = new int[SurvivalConfig.RecipeCount];

        public long Produced(ItemKind item) => _produced[(int)item];

        public long Consumed(ItemKind item) => _consumed[(int)item];

        /// <summary>レシピごとに作った回数。</summary>
        public int Crafted(int recipe) => _crafted[recipe];

        public int Gathers { get; internal set; }
        public int Meals { get; internal set; }
        public int FiresPlaced { get; internal set; }
        public int Feeds { get; internal set; }

        /// <summary>夜に闇で受けた被害の合計。</summary>
        public int DarkDamage { get; internal set; }

        internal void Produce(ItemKind item, int count) => _produced[(int)item] += count;

        internal void Consume(ItemKind item, int count) => _consumed[(int)item] += count;

        internal void CountCraft(int recipe) => _crafted[recipe]++;

        internal Ledger Clone()
        {
            var l = new Ledger { Gathers = Gathers, Meals = Meals, FiresPlaced = FiresPlaced, Feeds = Feeds, DarkDamage = DarkDamage };
            Array.Copy(_produced, l._produced, _produced.Length);
            Array.Copy(_consumed, l._consumed, _consumed.Length);
            Array.Copy(_crafted, l._crafted, _crafted.Length);
            return l;
        }

        internal void Mix(ref StateHash h)
        {
            foreach (var v in _produced) { h.Mix(v); }
            foreach (var v in _consumed) { h.Mix(v); }
            foreach (var v in _crafted) { h.Mix(v); }
            h.Mix(Gathers);
            h.Mix(Meals);
            h.Mix(FiresPlaced);
            h.Mix(Feeds);
            h.Mix(DarkDamage);
        }
    }
}
