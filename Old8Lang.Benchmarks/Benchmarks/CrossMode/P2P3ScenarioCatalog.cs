using System.Globalization;

namespace Old8Lang.Benchmarks.Benchmarks.CrossMode;

/// <summary>
/// P2（直接范围循环）与 P3（同步序列链）性能审核场景。
/// 用于在固定基线与候选实现之间，以同一套进程内热执行驱动测量耗时与分配。
/// </summary>
public static class P2P3ScenarioCatalog
{
    private const long Modulus = 1_000_000_007L;
    private static readonly int[] Scales = [0, 1, 32, 1_000, 1_000_000];

    public static IReadOnlyList<CrossModeScenario> GetScenarios()
    {
        var scenarios = new List<CrossModeScenario>();
        foreach (var n in Scales)
        {
            var scale = n.ToString(CultureInfo.InvariantCulture);
            scenarios.Add(RangeDirect(n, scale));
            scenarios.Add(RangeBound(n, scale));
            scenarios.Add(LazyFull(n, scale));
            scenarios.Add(ManualFull(n, scale));
            scenarios.Add(Comprehension(n, scale));
            scenarios.Add(LazyShort(n, scale));
            scenarios.Add(ManualShort(n, scale));
            scenarios.Add(LazyWhereOnly(n, scale));
            scenarios.Add(LazySelectOnly(n, scale));
        }

        return scenarios;
    }

    private static CrossModeScenario RangeDirect(int n, string scale) => new(
        Name: $"P2RangeDirect_{scale}",
        Category: "P2Range",
        OperationsCount: n,
        OperationUnit: "iters",
        SourceCode: $$"""
            acc:int <- 0
            for i in [0~<{{n}}] {
                acc <- acc + i % 128
            }
            result:int <- acc
            """,
        ResultVariable: "result",
        ExpectedResult: SumMod128(n),
        CSharpBaseline: () =>
        {
            int acc = 0;
            for (int i = 0; i < n; i++)
            {
                acc += i % 128;
            }
            return acc;
        },
        Notes: "for-in 直接范围字面量；解释器计数循环快路径的目标场景");

    private static CrossModeScenario RangeBound(int n, string scale) => new(
        Name: $"P2RangeBound_{scale}",
        Category: "P2Range",
        OperationsCount: n,
        OperationUnit: "iters",
        SourceCode: $$"""
            r <- [0~<{{n}}]
            acc:int <- 0
            for i in r {
                acc <- acc + i % 128
            }
            result:int <- acc
            """,
        ResultVariable: "result",
        ExpectedResult: SumMod128(n),
        CSharpBaseline: () =>
        {
            var r = new int[n];
            for (int i = 0; i < n; i++)
            {
                r[i] = i;
            }

            int acc = 0;
            foreach (var i in r)
            {
                acc += i % 128;
            }
            return acc;
        },
        Notes: "范围先物化为变量再迭代（P2 前的等价路径，作为同版本基线）");

    private static string SequencePrelude => """
        func isEven(x:int) -> bool {
            return x % 2 == 0
        }

        func double(x:int) -> int {
            return x * 2
        }
        """;

    private static CrossModeScenario LazyFull(int n, string scale) => new(
        Name: $"P3LazyFull_{scale}",
        Category: "P3Sequence",
        OperationsCount: n,
        OperationUnit: "elems",
        SourceCode: $$"""
            {{SequencePrelude}}

            xs <- [0~<{{n}}]
            r <- ToList(Select(Where(xs, isEven), double))
            acc <- 0
            for v in r {
                acc <- (acc + v) % {{Modulus}}
            }
            result:int <- acc
            """,
        ResultVariable: "result",
        ExpectedResult: EvenDoubleSumMod(n),
        CSharpBaseline: () =>
        {
            static bool IsEven(int x) => x % 2 == 0;
            static int Double(int x) => x * 2;

            var list = Enumerable.Range(0, n).Where(IsEven).Select(Double).ToList();
            long acc = 0;
            foreach (var v in list)
            {
                acc = (acc + v) % Modulus;
            }
            return acc;
        },
        Notes: "Where→Select→ToList 惰性链完整消费");

    private static CrossModeScenario ManualFull(int n, string scale) => new(
        Name: $"P3ManualFull_{scale}",
        Category: "P3Sequence",
        OperationsCount: n,
        OperationUnit: "elems",
        SourceCode: $$"""
            {{SequencePrelude}}

            xs <- [0~<{{n}}]
            acc <- 0
            for x in xs {
                if (isEven(x)) {
                    acc <- (acc + double(x)) % {{Modulus}}
                }
            }
            result:int <- acc
            """,
        ResultVariable: "result",
        ExpectedResult: EvenDoubleSumMod(n),
        CSharpBaseline: () =>
        {
            static bool IsEven(int x) => x % 2 == 0;
            static int Double(int x) => x * 2;

            long acc = 0;
            for (int x = 0; x < n; x++)
            {
                if (IsEven(x))
                {
                    acc = (acc + Double(x)) % Modulus;
                }
            }
            return acc;
        },
        Notes: "手写循环等价形态（惰性链的对照）");

    private static CrossModeScenario Comprehension(int n, string scale) => new(
        Name: $"P3Comprehension_{scale}",
        Category: "P3Sequence",
        OperationsCount: n,
        OperationUnit: "elems",
        SourceCode: $$"""
            xs <- [0~<{{n}}]
            r <- [x * 2 for x in xs if x % 2 == 0]
            acc <- 0
            for v in r {
                acc <- (acc + v) % {{Modulus}}
            }
            result:int <- acc
            """,
        ResultVariable: "result",
        ExpectedResult: EvenDoubleSumMod(n),
        CSharpBaseline: () =>
        {
            var list = Enumerable.Range(0, n).Where(static x => x % 2 == 0).Select(static x => x * 2).ToList();
            long acc = 0;
            foreach (var v in list)
            {
                acc = (acc + v) % Modulus;
            }
            return acc;
        },
        Notes: "立即推导式等价形态");

    private static int TakeCount(int n) => Math.Min(1_000, EvensCount(n));

    private static CrossModeScenario LazyShort(int n, string scale) => new(
        Name: $"P3LazyShort_{scale}",
        Category: "P3Sequence",
        OperationsCount: TakeCount(n),
        OperationUnit: "taken",
        SourceCode: $$"""
            {{SequencePrelude}}

            xs <- [0~<{{n}}]
            r <- ToList(Take(Select(Where(xs, isEven), double), 1000))
            acc <- 0
            for v in r {
                acc <- (acc + v) % {{Modulus}}
            }
            result:int <- acc
            """,
        ResultVariable: "result",
        ExpectedResult: TakeEvenDoubleSumMod(n, 1_000),
        CSharpBaseline: () =>
        {
            static bool IsEven(int x) => x % 2 == 0;
            static int Double(int x) => x * 2;

            var list = Enumerable.Range(0, n).Where(IsEven).Select(Double).Take(1_000).ToList();
            long acc = 0;
            foreach (var v in list)
            {
                acc = (acc + v) % Modulus;
            }
            return acc;
        },
        Notes: "Where→Select→Take(1000)→ToList 短路消费");

    private static CrossModeScenario ManualShort(int n, string scale) => new(
        Name: $"P3ManualShort_{scale}",
        Category: "P3Sequence",
        OperationsCount: TakeCount(n),
        OperationUnit: "taken",
        SourceCode: $$"""
            {{SequencePrelude}}

            xs <- [0~<{{n}}]
            acc <- 0
            taken <- 0
            for x in xs {
                if (isEven(x)) {
                    if (taken >= 1000) {
                        break
                    }
                    acc <- (acc + double(x)) % {{Modulus}}
                    taken <- taken + 1
                }
            }
            result:int <- acc
            """,
        ResultVariable: "result",
        ExpectedResult: TakeEvenDoubleSumMod(n, 1_000),
        CSharpBaseline: () =>
        {
            static bool IsEven(int x) => x % 2 == 0;
            static int Double(int x) => x * 2;

            long acc = 0;
            int taken = 0;
            for (int x = 0; x < n; x++)
            {
                if (IsEven(x))
                {
                    if (taken >= 1_000)
                    {
                        break;
                    }
                    acc = (acc + Double(x)) % Modulus;
                    taken++;
                }
            }
            return acc;
        },
        Notes: "手写循环 + 提前停止等价形态（惰性短链的对照）");

    private static CrossModeScenario LazyWhereOnly(int n, string scale) => new(
        Name: $"P3LazyWhereOnly_{scale}",
        Category: "P3Sequence",
        OperationsCount: n,
        OperationUnit: "elems",
        SourceCode: $$"""
            {{SequencePrelude}}

            xs <- [0~<{{n}}]
            r <- ToList(Where(xs, isEven))
            acc <- 0
            for v in r {
                acc <- (acc + v) % {{Modulus}}
            }
            result:int <- acc
            """,
        ResultVariable: "result",
        ExpectedResult: EvenSumMod(n),
        CSharpBaseline: () =>
        {
            static bool IsEven(int x) => x % 2 == 0;

            var list = Enumerable.Range(0, n).Where(IsEven).ToList();
            long acc = 0;
            foreach (var v in list)
            {
                acc = (acc + v) % Modulus;
            }
            return acc;
        },
        Notes: "仅 Where 阶段，用于定位链各段开销");

    private static CrossModeScenario LazySelectOnly(int n, string scale) => new(
        Name: $"P3LazySelectOnly_{scale}",
        Category: "P3Sequence",
        OperationsCount: n,
        OperationUnit: "elems",
        SourceCode: $$"""
            {{SequencePrelude}}

            xs <- [0~<{{n}}]
            r <- ToList(Select(xs, double))
            acc <- 0
            for v in r {
                acc <- (acc + v) % {{Modulus}}
            }
            result:int <- acc
            """,
        ResultVariable: "result",
        ExpectedResult: DoubleSumMod(n),
        CSharpBaseline: () =>
        {
            static int Double(int x) => x * 2;

            var list = Enumerable.Range(0, n).Select(Double).ToList();
            long acc = 0;
            foreach (var v in list)
            {
                acc = (acc + v) % Modulus;
            }
            return acc;
        },
        Notes: "仅 Select 阶段，用于定位链各段开销");

    private static long SumMod128(int n)
    {
        long full = n / 128;
        long rest = n % 128;
        return full * 8128 + rest * (rest - 1) / 2;
    }

    private static int EvensCount(int n) => (n + 1) / 2;

    private static long EvenSumMod(int n)
    {
        long k = EvensCount(n);
        return k * (k - 1) % Modulus;
    }

    private static long EvenDoubleSumMod(int n) => EvenSumMod(n) * 2 % Modulus;

    private static long TakeEvenDoubleSumMod(int n, int take)
    {
        long k = Math.Min(take, EvensCount(n));
        return 2 * (k * (k - 1) % Modulus) % Modulus;
    }

    private static long DoubleSumMod(int n)
    {
        long nn = n;
        return nn * (nn - 1) % Modulus;
    }
}
