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
            if (expected.Length == 0)
            {
                throw new ArgumentException("期待出力は 1 つ以上必要です。", nameof(expected));
            }

            ValidateRange(in0, nameof(in0));
            ValidateRange(in1, nameof(in1));
            ValidateRange(expected, nameof(expected));

            _in0 = new int[in0.Length];
            Array.Copy(in0, _in0, in0.Length);
            _in1 = new int[in1.Length];
            Array.Copy(in1, _in1, in1.Length);
            _expected = new int[expected.Length];
            Array.Copy(expected, _expected, expected.Length);
        }

        private static void ValidateRange(int[] values, string paramName)
        {
            for (int i = 0; i < values.Length; i++)
            {
                if (!MachineSpec.IsInRange(values[i]))
                {
                    throw new ArgumentOutOfRangeException(
                        paramName,
                        $"値が機械仕様の範囲（{MachineSpec.MinValue}〜{MachineSpec.MaxValue}）外です: {values[i]}");
                }
            }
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
        private readonly TestCase[] _hiddenCases;
        private readonly string[] _hints;
        private readonly Func<int[], int[], int[]> _referenceFn;

        public PuzzleSpec(
            int index,
            string code,
            string title,
            string description,
            bool usesIn1,
            string referenceSource,
            string[] hints,
            TestCase[] cases,
            TestCase[] hiddenCases,
            Func<int[], int[], int[]> referenceFn)
        {
            Index = index;
            Code = code ?? throw new ArgumentNullException(nameof(code));
            Title = title ?? throw new ArgumentNullException(nameof(title));
            Description = description ?? throw new ArgumentNullException(nameof(description));
            UsesIn1 = usesIn1;
            ReferenceSource = referenceSource ?? throw new ArgumentNullException(nameof(referenceSource));
            if (hints == null || hints.Length == 0) { throw new ArgumentException("ヒントは 1 つ以上必要です。", nameof(hints)); }
            _hints = new string[hints.Length];
            Array.Copy(hints, _hints, hints.Length);
            if (cases == null) { throw new ArgumentNullException(nameof(cases)); }
            _cases = new TestCase[cases.Length];
            Array.Copy(cases, _cases, cases.Length);
            if (hiddenCases == null) { throw new ArgumentNullException(nameof(hiddenCases)); }
            _hiddenCases = new TestCase[hiddenCases.Length];
            Array.Copy(hiddenCases, _hiddenCases, hiddenCases.Length);
            _referenceFn = referenceFn ?? throw new ArgumentNullException(nameof(referenceFn));
        }

        public int Index { get; }
        public string Code { get; }
        public string Title { get; }
        public string Description { get; }
        public bool UsesIn1 { get; }
        public string ReferenceSource { get; }
        public int HintCount => _hints.Length;
        public int CaseCount => _cases.Length;
        public int HiddenCaseCount => _hiddenCases.Length;

        public string GetHint(int hintIndex) => _hints[hintIndex];

        public TestCase GetCase(int caseIndex) => _cases[caseIndex];

        public TestCase GetHiddenCase(int hiddenIndex) => _hiddenCases[hiddenIndex];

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

            hash.Mix(_hiddenCases.Length);
            for (int i = 0; i < _hiddenCases.Length; i++)
            {
                hash.Mix(_hiddenCases[i].ComputeHash());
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

        private static readonly string[][] _defaultHints =
        {
            new[]
            {
                "入力ポート in0 から出力ポート out へ値を運ぶだけで解けます。",
                "最後の命令を実行すると自動で先頭（1 命令目）に戻るので、ループ用の jmp は不要です。",
                "mov 命令はポートからポートへ直接コピーできます（mov in0 out）。",
            },
            new[]
            {
                "演算命令（add / sub / mul）はすべてレジスタ acc に対して働きます。",
                "まず in0 を acc に読み込み、mul 命令で 3 倍してから out へ出力します。",
                "手順：mov in0 acc → mul 3 → mov acc out の 3 命令です（飽和は自動）。",
            },
            new[]
            {
                "add 命令の引数には入力ポート（in1 など）を直接指定できます。",
                "in0 を acc に入れたあと、in1 を acc に足し合わせます。",
                "手順：mov in0 acc → add in1 → mov acc out の 3 命令です。",
            },
            new[]
            {
                "まず in0 - in1 を acc に求め、結果が負のときだけ符号を反転（neg）します。",
                "ラベル（例：emit:）を置き、jgz / jez で負でないときに neg を飛び越えます。",
                "手順：mov in0 acc → sub in1 → 0 以上なら emit へ分岐 → neg → emit: mov acc out。",
            },
            new[]
            {
                "入力ポートは一度読むと消えるため、比較する片方を dat に退避します。",
                "acc = in0 - dat と引き算して符号を調べ、in0 が大きければ add dat で元の in0 を復元できます。",
                "手順：mov in0 acc → mov in1 dat → sub dat → jlz use_b → add dat → jmp emit → use_b: mov dat acc → emit: mov acc out。",
            },
            new[]
            {
                "in0 を acc に入れ、jgz（正）と jlz（負）で 3 通りの分岐を作ります。",
                "それぞれの分岐先で 1・0・-1 を out へ出力し、先頭のラベル（start:）へ jmp で戻ります。",
                "手順：start: mov in0 acc → jgz pos → jlz neg_v → mov 0 out → jmp start → pos: mov 1 out → jmp start → neg_v: mov -1 out。",
            },
            new[]
            {
                "レジスタ acc は初期値 0 で、ループを回っても値が保持され続けます。",
                "mov in0 acc で上書きせず、add in0 で足し続ければ累積和になります。",
                "手順：add in0 → mov acc out の 2 命令だけで完成します。",
            },
            new[]
            {
                "区間の途中合計を dat に貯め、in0 から読んだ値が 0 かどうかを acc と jez で判定します。",
                "0 でなければ dat に足してループし、0 が来たら dat を出力して 0 にリセットします。",
                "手順：loop: mov in0 acc → jez emit → add dat → mov acc dat → jmp loop → emit: mov dat out → mov 0 dat。",
            },
            new[]
            {
                "in0 を acc に読み込んだあと、1 ずつ引きながら 0 より大きい間ループします。",
                "ループから抜けたらプログラム末尾に達して先頭に戻り、次の in0 を読みます。",
                "手順：mov in0 acc → down: mov acc out → sub 1 → jgz down の 4 命令です。",
            },
            new[]
            {
                "割り算命令はないため、acc から 4 を引けた回数（商）を dat で数えます。",
                "dat に 1 を足すには、swp で acc と dat を入れ替えて add 1 し、もう一度 swp で戻します。",
                "手順：mov in0 acc → mov 0 dat → loop: sub 4 → jlz done → swp → add 1 → swp → jmp loop → done: mov dat out。",
            },
        };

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
                _defaultHints[0],
                (in0, _) => CopyClamped(in0),
                rng => (RangeArray(rng, 8, -50, 50), Array.Empty<int>()));

            puzzles[1] = BuildPuzzle(
                1,
                "P02",
                "3 倍",
                "in0 を 3 倍した値（−999〜999 で飽和）を out へ出力せよ。",
                false,
                "mov in0 acc\nmul 3\nmov acc out",
                _defaultHints[1],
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
                _defaultHints[2],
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
                _defaultHints[3],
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
                _defaultHints[4],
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
                _defaultHints[5],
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
                _defaultHints[6],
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
                _defaultHints[7],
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
                _defaultHints[8],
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
                _defaultHints[9],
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

        private static readonly (int[] In0, int[] In1)[] _boundaryInputs =
        {
            (new[] { -999, -1, 0, 1, 999, 42 }, Array.Empty<int>()),
            (new[] { -334, -333, -1, 0, 1, 333, 334 }, Array.Empty<int>()),
            (new[] { -600, 600, 500, -500, 0, 999 }, new[] { -600, 600, -500, 500, 0, 1 }),
            (new[] { 0, 100, -100, 400, -400, 50 }, new[] { 0, 100, 100, -400, 400, -50 }),
            (new[] { 0, -50, -400, 400, 10, -10 }, new[] { 0, -100, -200, -400, -10, 10 }),
            (new[] { -999, -1, 0, 1, 999, 0, -5, 5 }, Array.Empty<int>()),
            (new[] { 600, 600, -500, -999, -999, 500 }, Array.Empty<int>()),
            (new[] { 0, 10, -10, 0, 500, 600, 0, -500, -600, 0 }, Array.Empty<int>()),
            (new[] { 1, 2, 3, 4, 5 }, Array.Empty<int>()),
            (new[] { 0, 1, 2, 3, 4, 5, 6, 7, 59, 60 }, Array.Empty<int>()),
        };

        private static PuzzleSpec BuildPuzzle(
            int index,
            string code,
            string title,
            string description,
            bool usesIn1,
            string referenceSource,
            string[] hints,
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

            // 採点用の非表示ケース（境界値ケース 1 件＋独立シードケース 1 件）
            var boundary = _boundaryInputs[index];
            var hidden0 = new TestCase(boundary.In0, boundary.In1, referenceFn(boundary.In0, boundary.In1));
            var hiddenRng = RandomSeries.Derive(BaseSeed, index * 16 + 10, 2);
            var (hIn0, hIn1) = caseGenerator(hiddenRng);
            var hidden1 = new TestCase(hIn0, hIn1, referenceFn(hIn0, hIn1));
            var hiddenCases = new[] { hidden0, hidden1 };

            return new PuzzleSpec(index, code, title, description, usesIn1, referenceSource, hints, cases, hiddenCases, referenceFn);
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
