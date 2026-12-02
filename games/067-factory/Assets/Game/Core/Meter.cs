using System;
using System.Collections.Generic;

namespace Game.Core
{
    /// <summary>工程。ボトルネックの判定と表示の順。</summary>
    public enum Stage
    {
        MineIron = 0,
        MineCopper = 1,
        SmeltIron = 2,
        SmeltCopper = 3,
        Assemble = 4,
    }

    /// <summary>ボトルネックと判定した理由。</summary>
    public enum BottleneckReason
    {
        /// <summary>まだ計測していない（試合の最初の Tick の前）。</summary>
        None,

        /// <summary>その工程の機械が 1 台もない。</summary>
        Missing,

        /// <summary>その工程の機械の稼働率が一番高い（他の工程は待っている時間がある）。</summary>
        Busiest,
    }

    /// <summary>品目ごとの累計。保存則：作った数 ＝ 消費した数 ＋ 存在する数 ＋ 納品した数 ＋ 撤去で回収した数。</summary>
    public sealed class Ledger
    {
        private readonly long[] _made = new long[Items.Count];
        private readonly long[] _consumed = new long[Items.Count];
        private readonly long[] _delivered = new long[Items.Count];
        private readonly long[] _salvaged = new long[Items.Count];

        public long Made(ItemKind k) => _made[(int)k];

        public long Consumed(ItemKind k) => _consumed[(int)k];

        public long Delivered(ItemKind k) => _delivered[(int)k];

        public long Salvaged(ItemKind k) => _salvaged[(int)k];

        /// <summary>組立機が作り始めた回数（材料を消費した回数）。</summary>
        public long AssemblyStarts { get; internal set; }

        /// <summary>作りかけのまま撤去した組立機の数（材料は消費済みで、製品にはならない）。</summary>
        public long AssemblyAbandoned { get; internal set; }

        internal void Make(ItemKind k) => _made[(int)k]++;

        internal void Consume(ItemKind k, int count) => _consumed[(int)k] += count;

        internal void Deliver(ItemKind k) => _delivered[(int)k]++;

        internal void Salvage(ItemKind k) => _salvaged[(int)k]++;

        internal Ledger Clone()
        {
            var c = new Ledger { AssemblyStarts = AssemblyStarts, AssemblyAbandoned = AssemblyAbandoned };
            Array.Copy(_made, c._made, Items.Count);
            Array.Copy(_consumed, c._consumed, Items.Count);
            Array.Copy(_delivered, c._delivered, Items.Count);
            Array.Copy(_salvaged, c._salvaged, Items.Count);
            return c;
        }

        internal void Mix(ref TileMotion.StateHash h)
        {
            h.Mix(AssemblyStarts);
            h.Mix(AssemblyAbandoned);
            for (var k = 0; k < Items.Count; k++)
            {
                h.Mix(_made[k]);
                h.Mix(_consumed[k]);
                h.Mix(_delivered[k]);
                h.Mix(_salvaged[k]);
            }
        }
    }

    /// <summary>工程ごとに窓の中で作った数（輪のバッファ）。機械の段だけが書く。</summary>
    internal sealed class Meter
    {
        public const int Stages = 5;

        private readonly int[] _ring;
        private readonly int[] _sums = new int[Stages];
        private readonly int _window;

        public Meter(int window)
        {
            _window = window;
            _ring = new int[Stages * window];
        }

        /// <summary>窓に入っている Tick の数（試合の始めは短い）。</summary>
        public int Elapsed { get; private set; }

        public int MadeInWindow(Stage s) => _sums[(int)s];

        /// <summary>この Tick の欄を空けて使い始める。</summary>
        public void Begin(long tick)
        {
            var slot = (int)(tick % _window);
            for (var s = 0; s < Stages; s++)
            {
                var i = (s * _window) + slot;
                _sums[s] -= _ring[i];
                _ring[i] = 0;
            }

            if (Elapsed < _window) { Elapsed++; }
        }

        public void RecordMade(Stage s, long tick)
        {
            _ring[((int)s * _window) + (int)(tick % _window)]++;
            _sums[(int)s]++;
        }

        public Meter Clone()
        {
            var c = new Meter(_window) { Elapsed = Elapsed };
            Array.Copy(_ring, c._ring, _ring.Length);
            Array.Copy(_sums, c._sums, Stages);
            return c;
        }

        public void Mix(ref TileMotion.StateHash h)
        {
            h.Mix(Elapsed);
            foreach (var v in _ring) { h.Mix(v); }
        }
    }

    /// <summary>1 つの工程の計測の結果。</summary>
    public readonly struct StageReport : IEquatable<StageReport>
    {
        public StageReport(Stage stage, int machines, long samples, long working, long starved, long blocked, int made, int window, int need)
        {
            Stage = stage;
            Machines = machines;
            Samples = samples;
            Working = working;
            Starved = starved;
            Blocked = blocked;
            Made = made;
            Window = window;
            Need = need;
        }

        public Stage Stage { get; }

        /// <summary>この工程の機械の台数（精錬炉は最後に作り始めた鉱石で分ける。まだ作っていない炉は数えない）。</summary>
        public int Machines { get; }

        /// <summary>機械ごとの窓の中の Tick の数の合計（稼働 ＋ 原料待ち ＋ 出力詰まり）。</summary>
        public long Samples { get; }
        public long Working { get; }
        public long Starved { get; }
        public long Blocked { get; }

        /// <summary>窓の中で作った数。</summary>
        public int Made { get; }

        /// <summary>窓の長さ（Tick）。</summary>
        public int Window { get; }

        /// <summary>製品 1 個に要るこの工程の物の数。</summary>
        public int Need { get; }

        /// <summary>製品換算の処理量（個/分 × 10、切り捨て）。</summary>
        public long PerMinuteX10 => Window == 0 ? 0 : (long)Made * FactoryConfig.TicksPerSecond * 60 * 10 / ((long)Window * Need);

        /// <summary>割合（%、切り捨て）。</summary>
        public int Percent(long part) => Samples == 0 ? 0 : (int)(part * 100 / Samples);

        public bool Equals(StageReport other) => Stage == other.Stage && Machines == other.Machines && Samples == other.Samples
            && Working == other.Working && Starved == other.Starved && Blocked == other.Blocked && Made == other.Made
            && Window == other.Window && Need == other.Need;

        public override bool Equals(object? obj) => obj is StageReport other && Equals(other);

        public override int GetHashCode() => ((int)Stage * 397) ^ (int)Working ^ (Made * 31) ^ (Machines * 7);

        public static bool operator ==(StageReport left, StageReport right) => left.Equals(right);

        public static bool operator !=(StageReport left, StageReport right) => !left.Equals(right);
    }

    /// <summary>工場全体の計測の結果とボトルネック。</summary>
    public sealed class FactoryReport
    {
        internal FactoryReport(IReadOnlyList<StageReport> stages, Stage bottleneck, BottleneckReason reason)
        {
            Stages = stages;
            Bottleneck = bottleneck;
            Reason = reason;
        }

        /// <summary>工程の順（<see cref="Stage"/>）に 5 つ。</summary>
        public IReadOnlyList<StageReport> Stages { get; }

        public Stage Bottleneck { get; }

        public BottleneckReason Reason { get; }

        /// <summary>
        /// ボトルネックの規則：機械のない工程があれば工程の順で最初のその工程（<see cref="BottleneckReason.Missing"/>）。
        /// なければ稼働率（稼働 ÷ 窓の Tick）が一番高い工程（同じなら工程の順で先）。上流が詰まり・下流が原料待ちになるので、
        /// 処理量は定常ではどの工程もほぼ同じになり、差が出るのは稼働率の方（<see cref="BottleneckReason.Busiest"/>）。
        /// </summary>
        internal static (Stage, BottleneckReason) Judge(IReadOnlyList<StageReport> stages, int elapsed)
        {
            if (elapsed == 0) { return (Stage.MineIron, BottleneckReason.None); }
            foreach (var s in stages)
            {
                if (s.Machines == 0) { return (s.Stage, BottleneckReason.Missing); }
            }

            var best = 0;
            for (var i = 1; i < stages.Count; i++)
            {
                var a = stages[i];
                var b = stages[best];

                // a.Working / a.Samples > b.Working / b.Samples を交差乗算で（窓の Tick が 0 の工程は稼働率 0 とみなす）
                if (b.Samples == 0 ? a.Working > 0 : a.Samples > 0 && a.Working * b.Samples > b.Working * a.Samples) { best = i; }
            }

            return (stages[best].Stage, BottleneckReason.Busiest);
        }
    }
}
