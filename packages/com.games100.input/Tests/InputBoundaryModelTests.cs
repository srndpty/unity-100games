using System.Collections.Generic;
using NUnit.Framework;

namespace Games100.Input.Tests
{
    public sealed class InputBoundaryModelTests
    {
        [TestCase(1)]
        [TestCase(529)]
        [TestCase(76543)]
        public void SeededHistory(int seed) => Compare(seed, 8192);

        [Test]
        [Explicit("同じ履歴を .NET と Mono で照合する")]
        public void MillionBoundaryOperationsMatchHistory() => Compare(5501, 1_000_000);

        private static void Compare(int seed, int count)
        {
            var state = seed;
            int Next() => state = (int)((state * 48271L) % 2147483647);

            long digest = 0;
            for (var start = 0; start < count; start += 32)
            {
                // 独立した短い列に分け、失敗時にはその列だけを表示する。
                var boundary = new InputBoundary();
                var changes = new List<int>();
                var history = new List<int>();
                var trace = new List<(int Op, int Version, int Time)>();
                for (var step = start; step < start + 32 && step < count; step++)
                {
                    var op = Next() % 4;
                    var version = changes.Count + (Next() % 3) - 1;
                    var time = (Next() % 21) - 10;
                    trace.Add((op, version, time));
                    var accepted = false;
                    switch (op)
                    {
                        case 0:
                            changes.Add(time);
                            history.Add(time);
                            boundary.Change(time);
                            break;
                        case 1:
                            history.Add(time);
                            boundary.Restore(time);
                            break;
                        case 2:
                            accepted = boundary.Accept(version, time);
                            // 受信した画面が履歴中の最後の画面か。後の時刻に境界が一つでもあれば無効。
                            var expected = version == changes.Count && history.TrueForAll(t => t <= time);
                            if (accepted != expected) { Fail("Accept"); }
                            break;
                        case 3:
                            break; // 時計だけを照会する。全操作の直後にも同じ照会を行う。
                    }

                    history.Add(time);
                    history.Sort();
                    var latest = history[history.Count - 1];
                    history.Remove(time);
                    var actual = boundary.Untimed(time);
                    if (actual != latest || boundary.Version != changes.Count) { Fail("Untimed/Version"); }
                    digest = ((digest * 131) + boundary.Version + ((long)actual * 37) + (accepted ? 1 : 0)) % 2147483647;

                    void Fail(string query) =>
                        Assert.Fail($"{query} seed={seed} step={step} (0=Change 1=Restore 2=Accept 3=Untimed,版,時刻) {string.Join(" ", trace)}");
                }
            }

            TestContext.WriteLine($"seed={seed} count={count} digest={digest}");
        }
    }
}
