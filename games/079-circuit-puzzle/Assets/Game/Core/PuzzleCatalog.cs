using System;
using System.Collections.Generic;
using IntGeometry;
using TileMotion;

namespace Game.Core
{
    public sealed class TestCase
    {
        private readonly int[] _in0;
        private readonly int[] _in1;
        private readonly int[] _expected;

        public TestCase(int[] in0, int[] in1, int[] expected)
        {
            if (in0 == null) { throw new ArgumentNullException(nameof(in0)); }
            if (in1 == null) { throw new ArgumentNullException(nameof(in1)); }
            if (expected == null) { throw new ArgumentNullException(nameof(expected)); }

            _in0 = new int[in0.Length];
            Array.Copy(in0, _in0, in0.Length);
            _in1 = new int[in1.Length];
            Array.Copy(in1, _in1, in1.Length);
            _expected = new int[expected.Length];
            Array.Copy(expected, _expected, expected.Length);
        }

        public int In0Count => _in0.Length;
        public int In1Count => _in1.Length;
        public int ExpectedCount => _expected.Length;

        public int GetIn0(int index) => _in0[index];
        public int GetIn1(int index) => _in1[index];
        public int GetExpected(int index) => _expected[index];

        public int[] CopyIn0()
        {
            var copy = new int[_in0.Length];
            Array.Copy(_in0, copy, _in0.Length);
            return copy;
        }

        public int[] CopyIn1()
        {
            var copy = new int[_in1.Length];
            Array.Copy(_in1, copy, _in1.Length);
            return copy;
        }

        public int[] CopyExpected()
        {
            var copy = new int[_expected.Length];
            Array.Copy(_expected, copy, _expected.Length);
            return copy;
        }

        public uint ComputeHash()
        {
            var hash = StateHash.Start();
            hash.Mix(_in0.Length);
            for (int i = 0; i < _in0.Length; i++) { hash.Mix(_in0[i]); }
            hash.Mix(_in1.Length);
            for (int i = 0; i < _in1.Length; i++) { hash.Mix(_in1[i]); }
            hash.Mix(_expected.Length);
            for (int i = 0; i < _expected.Length; i++) { hash.Mix(_expected[i]); }
            return hash.Value;
        }
    }

    public sealed class PuzzleSpec
    {
        private readonly TestCase[] _cases;
        private readonly Func<int[], int[], int[]> _referenceFn;

        public PuzzleSpec(
            int index,
            string code,
            string title,
            string description,
            bool usesIn1,
            string referenceSource,
            TestCase[] cases,
            Func<int[], int[], int[]> referenceFn)
        {
            Index = index;
            Code = code ?? throw new ArgumentNullException(nameof(code));
            Title = title ?? throw new ArgumentNullException(nameof(title));
            Description = description ?? throw new ArgumentNullException(nameof(description));
            UsesIn1 = usesIn1;
            ReferenceSource = referenceSource ?? throw new ArgumentNullException(nameof(referenceSource));
            if (cases == null) { throw new ArgumentNullException(nameof(cases)); }
            _cases = new TestCase[cases.Length];
            Array.Copy(cases, _cases, cases.Length);
            _referenceFn = referenceFn ?? throw new ArgumentNullException(nameof(referenceFn));
        }

        public int Index { get; }
        public string Code { get; }
        public string Title { get; }
        public string Description { get; }
        public bool UsesIn1 { get; }
        public string ReferenceSource { get; }
        public int CaseCount => _cases.Length;

        public TestCase GetCase(int caseIndex) => _cases[caseIndex];

        public int[] EvaluateReference(int[] in0, int[] in1) => _referenceFn(in0, in1);

        public uint ComputeHash()
        {
            var hash = StateHash.Start();
            hash.Mix(Index);
            hash.Mix(UsesIn1);
            hash.Mix(_cases.Length);
            for (int i = 0; i < _cases.Length; i++)
            {
                hash.Mix(_cases[i].ComputeHash());
            }

            return hash.Value;
        }
    }

    /// <summary>10 問の標準カタログ。各問のテストケースは固定シードから決定的に生成し、期待出力は参照関数で求める。</summary>
    public sealed class PuzzleCatalog
    {
        public const int PuzzleCount = 10;
        public const int CasesPerPuzzle = 3;
        public const int BaseSeed = 79001;

        private readonly PuzzleSpec[] _puzzles;

        private PuzzleCatalog(PuzzleSpec[] puzzles)
        {
            _puzzles = puzzles;
        }

        public int Count => _puzzles.Length;

        public PuzzleSpec GetPuzzle(int index) => _puzzles[index];

        public uint ComputeFingerprint()
        {
            var hash = StateHash.Start();
            hash.Mix(_puzzles.Length);
            for (int i = 0; i < _puzzles.Length; i++)
            {
                hash.Mix(_puzzles[i].ComputeHash());
            }

            return hash.Value;
        }

        public static PuzzleCatalog CreateDefault()
        {
            var puzzles = new PuzzleSpec[PuzzleCount];

            puzzles[0] = BuildPuzzle(
                0,
                "P01",
                "中継",
                "in0 の値をそのまま out へ出力せよ。",
                false,
                "mov in0 out",
                (in0, _) => CopyClamped(in0),
                rng => (RangeArray(rng, 8, -50, 50), Array.Empty<int>()));

            puzzles[1] = BuildPuzzle(
                1,
                "P02",
                "3 倍",
                "in0 を 3 倍した値（−999〜999 で飽和）を out へ出力せよ。",
                false,
                "mov in0 acc\nmul 3\nmov acc out",
                (in0, _) =>
                {
                    var res = new int[in0.Length];
                    for (int i = 0; i < in0.Length; i++)
                    {
                        res[i] = MachineSpec.Clamp(in0[i] * 3);
                    }

                    return res;
                },
                rng => (RangeArray(rng, 8, -400, 400), Array.Empty<int>()));

            puzzles[2] = BuildPuzzle(
                2,
                "P03",
                "合流",
                "in0 と in1 の和（−999〜999 で飽和）を out へ出力せよ。",
                true,
                "mov in0 acc\nadd in1\nmov acc out",
                (in0, in1) =>
                {
                    var res = new int[in0.Length];
                    for (int i = 0; i < in0.Length; i++)
                    {
                        res[i] = MachineSpec.Clamp(in0[i] + in1[i]);
                    }

                    return res;
                },
                rng => (RangeArray(rng, 8, -600, 600), RangeArray(rng, 8, -600, 600)));

            puzzles[3] = BuildPuzzle(
                3,
                "P04",
                "差の大きさ",
                "in0 と in1 の差の絶対値 |in0 - in1| を out へ出力せよ（入力は −400〜400）。",
                true,
                "mov in0 acc\nsub in1\njgz emit\njez emit\nneg\nemit:\nmov acc out",
                (in0, in1) =>
                {
                    var res = new int[in0.Length];
                    for (int i = 0; i < in0.Length; i++)
                    {
                        var diff = in0[i] - in1[i];
                        res[i] = MachineSpec.Clamp(diff < 0 ? -diff : diff);
                    }

                    return res;
                },
                rng => (RangeArray(rng, 8, -400, 400), RangeArray(rng, 8, -400, 400)));

            puzzles[4] = BuildPuzzle(
                4,
                "P05",
                "大きい方",
                "in0 と in1 のうち大きい方の値を out へ出力せよ（入力は −400〜400）。",
                true,
                "mov in0 acc\nmov in1 dat\nsub dat\njlz use_b\nadd dat\njmp emit\nuse_b:\nmov dat acc\nemit:\nmov acc out",
                (in0, in1) =>
                {
                    var res = new int[in0.Length];
                    for (int i = 0; i < in0.Length; i++)
                    {
                        res[i] = in0[i] >= in1[i] ? in0[i] : in1[i];
                    }

                    return res;
                },
                rng => (RangeArray(rng, 8, -400, 400), RangeArray(rng, 8, -400, 400)));

            puzzles[5] = BuildPuzzle(
                5,
                "P06",
                "符号",
                "in0 が正なら 1、0 なら 0、負なら −1 を out へ出力せよ。",
                false,
                "start:\nmov in0 acc\njgz pos\njlz neg_v\nmov 0 out\njmp start\npos:\nmov 1 out\njmp start\nneg_v:\nmov -1 out",
                (in0, _) =>
                {
                    var res = new int[in0.Length];
                    for (int i = 0; i < in0.Length; i++)
                    {
                        res[i] = in0[i] > 0 ? 1 : (in0[i] < 0 ? -1 : 0);
                    }

                    return res;
                },
                rng =>
                {
                    var arr = RangeArray(rng, 10, -20, 20);
                    arr[2] = 0;
                    arr[7] = 0;
                    return (arr, Array.Empty<int>());
                });

            puzzles[6] = BuildPuzzle(
                6,
                "P07",
                "積み上げ",
                "in0 の累積和を読むたびに out へ出力せよ（−999〜999 で飽和）。",
                false,
                "add in0\nmov acc out",
                (in0, _) =>
                {
                    var res = new int[in0.Length];
                    var sum = 0;
                    for (int i = 0; i < in0.Length; i++)
                    {
                        sum = MachineSpec.Clamp(sum + in0[i]);
                        res[i] = sum;
                    }

                    return res;
                },
                rng => (RangeArray(rng, 8, -50, 50), Array.Empty<int>()));

            puzzles[7] = BuildPuzzle(
                7,
                "P08",
                "区切りの合計",
                "in0 の列を 0 で区切り、各区間の合計を out へ出力せよ（空区間は 0）。",
                false,
                "loop:\nmov in0 acc\njez emit\nadd dat\nmov acc dat\njmp loop\nemit:\nmov dat out\nmov 0 dat",
                (in0, _) =>
                {
                    var res = new List<int>();
                    var sum = 0;
                    for (int i = 0; i < in0.Length; i++)
                    {
                        if (in0[i] == 0)
                        {
                            res.Add(sum);
                            sum = 0;
                        }
                        else
                        {
                            sum = MachineSpec.Clamp(sum + in0[i]);
                        }
                    }

                    return res.ToArray();
                },
                rng =>
                {
                    var list = new List<int>();
                    for (int seg = 0; seg < 4; seg++)
                    {
                        var len = seg == 2 ? 0 : rng.Range(1, 3);
                        for (int j = 0; j < len; j++)
                        {
                            var v = rng.Range(-40, 40);
                            if (v == 0)
                            {
                                v = 1;
                            }

                            list.Add(v);
                        }

                        list.Add(0);
                    }

                    return (list.ToArray(), Array.Empty<int>());
                });

            puzzles[8] = BuildPuzzle(
                8,
                "P09",
                "数え下げ",
                "in0 の各値 x（1〜5）について、x, x-1, ..., 1 を順に out へ出力せよ。",
                false,
                "mov in0 acc\ndown:\nmov acc out\nsub 1\njgz down",
                (in0, _) =>
                {
                    var res = new List<int>();
                    for (int i = 0; i < in0.Length; i++)
                    {
                        for (int x = in0[i]; x >= 1; x--)
                        {
                            res.Add(x);
                        }
                    }

                    return res.ToArray();
                },
                rng => (RangeArray(rng, 6, 1, 5), Array.Empty<int>()));

            puzzles[9] = BuildPuzzle(
                9,
                "P10",
                "4 で割る",
                "in0（0〜60）を 4 で割った商（切り捨て）を out へ出力せよ。",
                false,
                "mov in0 acc\nmov 0 dat\nloop:\nsub 4\njlz done\nswp\nadd 1\nswp\njmp loop\ndone:\nmov dat out",
                (in0, _) =>
                {
                    var res = new int[in0.Length];
                    for (int i = 0; i < in0.Length; i++)
                    {
                        res[i] = in0[i] / 4;
                    }

                    return res;
                },
                rng =>
                {
                    var arr = RangeArray(rng, 8, 0, 60);
                    arr[0] = 0;
                    arr[1] = 3;
                    arr[2] = 4;
                    return (arr, Array.Empty<int>());
                });

            return new PuzzleCatalog(puzzles);
        }

        private static PuzzleSpec BuildPuzzle(
            int index,
            string code,
            string title,
            string description,
            bool usesIn1,
            string referenceSource,
            Func<int[], int[], int[]> referenceFn,
            Func<RandomSeries, (int[] In0, int[] In1)> caseGenerator)
        {
            var cases = new TestCase[CasesPerPuzzle];
            for (int c = 0; c < CasesPerPuzzle; c++)
            {
                var rng = RandomSeries.Derive(BaseSeed, index * 16 + c, 1);
                var (in0, in1) = caseGenerator(rng);
                var expected = referenceFn(in0, in1);
                cases[c] = new TestCase(in0, in1, expected);
            }

            return new PuzzleSpec(index, code, title, description, usesIn1, referenceSource, cases, referenceFn);
        }

        private static int[] RangeArray(RandomSeries rng, int count, int min, int max)
        {
            var arr = new int[count];
            for (int i = 0; i < count; i++)
            {
                arr[i] = rng.Range(min, max);
            }

            return arr;
        }

        private static int[] CopyClamped(int[] source)
        {
            var res = new int[source.Length];
            for (int i = 0; i < source.Length; i++)
            {
                res[i] = MachineSpec.Clamp(source[i]);
            }

            return res;
        }
    }
}
