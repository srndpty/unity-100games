using System;
using System.Globalization;

namespace SaveText.Tests
{
    /// <summary>テストが起こす例外（製品のコードが投げる例外と取り違えないための型）。</summary>
    internal sealed class InjectedException : Exception
    {
        public InjectedException()
            : base("テストが起こした例外")
        {
        }
    }

    /// <summary>呼ばれた回数を数え、失敗と例外を注入できる保存領域。</summary>
    internal sealed class ProbeStore : ISaveStore
    {
        private readonly MemorySaveStore _inner = new();

        public string? Content { get => _inner.Content; set => _inner.Content = value; }

        public string? ReadFailure { get => _inner.ReadFailure; set => _inner.ReadFailure = value; }

        public string? WriteFailure { get => _inner.WriteFailure; set => _inner.WriteFailure = value; }

        public bool ReadThrows { get; set; }

        public bool WriteThrows { get; set; }

        /// <summary>消去だけの失敗。</summary>
        public string? DeleteFailure { get; set; }

        /// <summary>DeleteFailure・DeleteThrows のとき、実際には消えている。</summary>
        public bool DeleteLands { get; set; }

        public bool DeleteThrows { get; set; }

        public int Reads { get; private set; }

        public int WriteCalls { get; private set; }

        public int DeleteCalls { get; private set; }

        public SaveReadStatus TryRead(out string content, out string failure)
        {
            Reads++;
            if (ReadThrows) { throw new InjectedException(); }
            return _inner.TryRead(out content, out failure);
        }

        public bool TryWrite(string content, out string failure)
        {
            WriteCalls++;
            if (WriteThrows) { throw new InjectedException(); }
            return _inner.TryWrite(content, out failure);
        }

        public bool TryDelete(out string failure)
        {
            DeleteCalls++;
            if (DeleteLands) { _inner.Content = null; }
            if (DeleteThrows) { throw new InjectedException(); }
            if (DeleteFailure == null) { return _inner.TryDelete(out failure); }
            failure = DeleteFailure;
            return false;
        }
    }

    /// <summary>整数の並びだけのコーデック。</summary>
    internal static class Ints
    {
        private const string Kind = "tally-test";

        public static string Encode(params int[] values)
        {
            var body = SaveLines.Header(Kind, 1, 7);
            for (int i = 0; i < values.Length; i++) { body += SaveLines.Line(Key(i), SaveLines.Num(values[i])); }
            return SaveLines.Sign(body);
        }

        public static bool Decode(string content, int count, out int[] values, out string reason)
        {
            values = new int[count];
            reason = "";
            if (!SaveLines.TryOpen(content, Kind, 1, 7, out var map, out var error))
            {
                reason = error!.ToString();
                return false;
            }

            for (int i = 0; i < count; i++)
            {
                if (SaveLines.TryInt(map, Key(i), 0, int.MaxValue, out values[i], out error)) { continue; }
                reason = error!.ToString();
                return false;
            }

            return true;
        }

        public static int Add(int a, int b) => (int)Math.Min(int.MaxValue, (long)a + b);

        private static string Key(int index) => "v" + index.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>飽和加算だけの記録（空は default と同じ）。</summary>
    internal readonly struct Count
    {
        public readonly int Clears;

        public Count(int clears) => Clears = clears;

        public static Count Merge(Count a, Count b) => new(Ints.Add(a.Clears, b.Clears));

        public static string Encode(Count v) => Ints.Encode(v.Clears);

        public static bool Decode(string content, out Count value, out string reason)
        {
            var ok = Ints.Decode(content, 1, out var v, out reason);
            value = new Count(v[0]);
            return ok;
        }

        public override string ToString() => $"{Clears}";
    }

    /// <summary>独立した 2 つの勝利数。</summary>
    internal readonly struct Wins
    {
        public readonly int First;
        public readonly int Second;

        public Wins(int first, int second)
        {
            First = first;
            Second = second;
        }

        public static Wins Merge(Wins a, Wins b) => new(Ints.Add(a.First, b.First), Ints.Add(a.Second, b.Second));

        public static string Encode(Wins v) => Ints.Encode(v.First, v.Second);

        public static bool Decode(string content, out Wins value, out string reason)
        {
            var ok = Ints.Decode(content, 2, out var v, out reason);
            value = new Wins(v[0], v[1]);
            return ok;
        }

        public override string ToString() => $"{First}/{Second}";
    }

    /// <summary>最短タイムとクリア回数。記録なしを int.MaxValue で表すので、空は default と違う。</summary>
    internal readonly struct BestTime
    {
        public static readonly BestTime Empty = new(int.MaxValue, 0);

        public readonly int Best;
        public readonly int Clears;

        public BestTime(int best, int clears)
        {
            Best = best;
            Clears = clears;
        }

        public static BestTime Merge(BestTime a, BestTime b) => new(Math.Min(a.Best, b.Best), Ints.Add(a.Clears, b.Clears));

        public static string Encode(BestTime v) => Ints.Encode(v.Best, v.Clears);

        public static bool Decode(string content, out BestTime value, out string reason)
        {
            var ok = Ints.Decode(content, 2, out var v, out reason);
            value = new BestTime(v[0], v[1]);
            return ok;
        }

        public override string ToString() => $"{Best}ms×{Clears}";
    }

    /// <summary>見た結末のビットの論理和と回数。</summary>
    internal readonly struct Seen
    {
        public readonly int Mask;
        public readonly int Plays;

        public Seen(int mask, int plays)
        {
            Mask = mask;
            Plays = plays;
        }

        public static Seen Merge(Seen a, Seen b) => new(a.Mask | b.Mask, Ints.Add(a.Plays, b.Plays));

        public static string Encode(Seen v) => Ints.Encode(v.Mask, v.Plays);

        public static bool Decode(string content, out Seen value, out string reason)
        {
            var ok = Ints.Decode(content, 2, out var v, out reason);
            value = new Seen(v[0], v[1]);
            return ok;
        }

        public override string ToString() => $"{Mask:X}×{Plays}";
    }
}
