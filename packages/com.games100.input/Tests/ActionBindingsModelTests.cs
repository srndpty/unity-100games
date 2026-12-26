using System.Collections.Generic;
using NUnit.Framework;

namespace Games100.Input.Tests
{
    public sealed class ActionBindingsModelTests
    {
        private enum Operation { Press, Disabled, Release, Invalidate, Reset }

        [Test]
        public void EveryFourStepSequenceOnTwoKeys()
        {
            // 2 キー × 3 操作と、操作全体の無効化・初期化。各列の途中も照合する。
            for (var sequence = 0; sequence < 8 * 8 * 8 * 8; sequence++)
            {
                var check = new Comparison(sequence);
                var remaining = sequence;
                for (var step = 0; step < 4; step++)
                {
                    var choice = remaining % 8;
                    remaining /= 8;
                    if (choice < 6)
                    {
                        check.Apply((Operation)(choice % 3), choice < 3 ? 0 : 31);
                    }
                    else
                    {
                        check.Apply(choice == 6 ? Operation.Invalidate : Operation.Reset, 0);
                    }
                }
            }
        }

        [Test]
        public void SeededSequenceMatchesReference() => CompareSequence(8192);

        [Test]
        [Explicit("全件の照合。パッケージを変えたときに実行する")]
        public void MillionOperationsMatchReference() => CompareSequence(1_000_000);

        private static void CompareSequence(int count)
        {
            const int Seed = 5413021;
            var check = new Comparison(Seed);
            // .NET と Mono で同じ系列を使う。中間値は long に収まる。
            var state = Seed;
            int Next() => state = (int)((state * 48271L) % 2147483647);

            var op = Operation.Press;
            var key = 0;
            for (var i = 0; i < count; i++)
            {
                // 直前の通知を繰り返す場合も含める。端のキーを多めに選ぶ。
                if (Next() % 8 != 0)
                {
                    op = (Next() % 32) switch
                    {
                        0 => Operation.Reset,
                        1 or 2 => Operation.Invalidate,
                        < 15 => Operation.Release,
                        < 21 => Operation.Disabled,
                        _ => Operation.Press,
                    };
                    key = (Next() % 8) switch
                    {
                        0 => 0,
                        1 => 1,
                        2 => 30,
                        3 => 31,
                        _ => Next() % 32,
                    };
                }

                check.Apply(op, key);
            }
        }

        private sealed class Comparison
        {
            private readonly HashSet<int> _down = new();
            private readonly HashSet<int> _active = new();
            private readonly List<(Operation Op, int Key)> _history = new();
            private readonly int _seed;
            private ActionBindings _actual;
            private int _step;

            public Comparison(int seed) => _seed = seed;

            public void Apply(Operation op, int key)
            {
                _step++;
                _history.Add((op, key));
                var wasActive = _active.Count != 0;
                var changed = false;
                switch (op)
                {
                    case Operation.Press:
                    case Operation.Disabled:
                        if (_down.Add(key) && op == Operation.Press) { _active.Add(key); }
                        changed = _actual.Press(key, op == Operation.Press);
                        break;
                    case Operation.Release:
                        _down.Remove(key);
                        _active.Remove(key);
                        changed = _actual.Release(key);
                        break;
                    case Operation.Invalidate:
                        _active.Clear();
                        _actual.Invalidate();
                        break;
                    case Operation.Reset:
                        _down.Clear();
                        _active.Clear();
                        _actual.Reset();
                        break;
                }

                if (op != Operation.Invalidate && op != Operation.Reset && changed != (wasActive != (_active.Count != 0)))
                {
                    Fail("戻り値が異なる");
                }

                CheckState();
                if (op == Operation.Reset) { _history.Clear(); }
            }

            private void CheckState()
            {
                // コピーを無効化すると、物理的に離れているキーだけが次の押下で有効になる。
                var invalidated = _actual;
                invalidated.Invalidate();
                for (var key = 0; key < 32; key++)
                {
                    var probe = invalidated;
                    if (probe.Press(key, true) == _down.Contains(key)) { Fail($"物理押下が異なるキー {key}"); }
                }

                if (_active.Count == 0)
                {
                    var probe = _actual;
                    for (var key = 0; key < 32; key++)
                    {
                        if (probe.Release(key)) { Fail($"有効なキーが残っている {key}"); }
                    }
                }

                // 期待する各キーを最後に離す。余分な有効キーがあっても最後の解放が失敗する。
                foreach (var last in _active)
                {
                    var probe = _actual;
                    foreach (var other in _active)
                    {
                        if (other != last && probe.Release(other)) { Fail($"最後より前に解除されたキー {other}"); }
                    }

                    if (!probe.Release(last)) { Fail($"最後に解除できないキー {last}"); }
                }
            }

            private void Fail(string reason) =>
                Assert.Fail($"{reason}。シードまたは列番号 {_seed}、第 {_step} 操作。初期状態から {string.Join(" → ", _history)}");
        }
    }
}
