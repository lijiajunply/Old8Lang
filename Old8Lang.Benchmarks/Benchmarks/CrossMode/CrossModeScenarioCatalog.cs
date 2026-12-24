using System.Globalization;

namespace Old8Lang.Benchmarks.Benchmarks.CrossMode;

/// <summary>
/// 三端（解释器 / IL / VM）与 C# 同算法对照场景定义。
/// 所有脚本均使用完整类型注解，确保三端在 Int32 安全范围内语义一致并可精确校验结果。
/// 核心场景的 C# 对照使用 <c>checked</c> 算术：IL 的整数溢出一律报错，对照须付出相同的检查。
/// </summary>
public sealed record CrossModeScenario(
    string Name,
    string Category,
    int OperationsCount,
    string OperationUnit,
    string SourceCode,
    string ResultVariable,
    long ExpectedResult,
    Func<long> CSharpBaseline,
    bool SupportsInterpreter = true,
    bool SupportsIl = true,
    bool SupportsVm = true,
    string? Notes = null,
    Func<long>? CSharpDynamicBaseline = null);

public static class CrossModeScenarioCatalog
{
    public static IReadOnlyList<CrossModeScenario> GetCoreScenarios() =>
        [.. GetBaseScenarios(), .. Stage4CollectionScenarioCatalog.GetScenarios()];

    internal static CrossModeScenario GetListScenario() =>
        GetBaseScenarios().Single(s => s.Name == "CollectionList_10k");

    private static IReadOnlyList<CrossModeScenario> GetBaseScenarios() =>
    [
        new(
            Name: "ArithmeticLoop_50k",
            Category: "Loop",
            OperationsCount: 50_000,
            OperationUnit: "iters",
            SourceCode: """
                func sumLoop(n:int):int {
                    sum:int <- 0
                    i:int <- 0
                    while i < n {
                        sum <- sum + i
                        i <- i + 1
                    }
                    return sum
                }

                result:int <- sumLoop(50000)
                """,
            ResultVariable: "result",
            ExpectedResult: 1_249_975_000L,
            CSharpBaseline: static () =>
            {
                checked
                {
                    int sum = 0;
                    int i = 0;
                    while (i < 50_000)
                    {
                        sum += i;
                        i++;
                    }
                    return sum;
                }
            }),

        new(
            Name: "FunctionCall_8Args_30k",
            Category: "FunctionCall",
            OperationsCount: 30_000,
            OperationUnit: "calls",
            SourceCode: """
                func fold8(a:int, b:int, c:int, d:int, e:int, f:int, g:int, h:int):int {
                    return a + b + c + d + e + f + g + h
                }

                func runCalls(n:int):int {
                    sum:int <- 0
                    i:int <- 0
                    while i < n {
                        sum <- sum + fold8(i, 1, 2, 3, 4, 5, 6, 7)
                        i <- i + 1
                    }
                    return sum
                }

                result:int <- runCalls(30000)
                """,
            ResultVariable: "result",
            ExpectedResult: 450_825_000L,
            CSharpBaseline: static () =>
            {
                checked
                {
                    static int Fold8(int a, int b, int c, int d, int e, int f, int g, int h) =>
                        a + b + c + d + e + f + g + h;

                    int sum = 0;
                    for (int i = 0; i < 30_000; i++)
                    {
                        sum += Fold8(i, 1, 2, 3, 4, 5, 6, 7);
                    }
                    return sum;
                }
            }),

        new(
            Name: "ClosureCall_8Captures_50k",
            Category: "Closure",
            OperationsCount: 50_000,
            OperationUnit: "calls",
            SourceCode: """
                a:int <- 1
                b:int <- 2
                c:int <- 3
                d:int <- 4
                e:int <- 5
                f:int <- 6
                g:int <- 7
                h:int <- 8

                adder <- (x:int) -> {
                    return x + a + b + c + d + e + f + g + h
                }

                sum:int <- 0
                i:int <- 0
                while i < 50000 {
                    sum <- sum + adder(i)
                    i <- i + 1
                }
                result:int <- sum
                """,
            ResultVariable: "result",
            ExpectedResult: 1_251_775_000L,
            CSharpBaseline: static () =>
            {
                checked
                {
                    int a = 1, b = 2, c = 3, d = 4, e = 5, f = 6, g = 7, h = 8;
                    Func<int, int> adder = x => x + a + b + c + d + e + f + g + h;
                    int sum = 0;
                    for (int i = 0; i < 50_000; i++)
                    {
                        sum += adder(i);
                    }
                    return sum;
                }
            }),

        new(
            Name: "ClosureCapturedDelegate_50k",
            Category: "Closure",
            OperationsCount: 50_000,
            OperationUnit: "calls",
            SourceCode: """
                func runCaptured(n:int):int {
                    f <- (x:int) -> { return x + 1 }
                    wrapper <- (x:int) -> { return f(x) }
                    sum:int <- 0
                    i:int <- 0
                    while i < n {
                        sum <- sum + wrapper(i)
                        i <- i + 1
                    }
                    return sum
                }
                result:int <- runCaptured(50000)
                """,
            ResultVariable: "result",
            ExpectedResult: 1_250_025_000L,
            CSharpBaseline: static () =>
            {
                checked
                {
                    Func<int, int> f = x => x + 1;
                    Func<int, int> wrapper = x => f(x);
                    int sum = 0;
                    for (int i = 0; i < 50_000; i++)
                    {
                        sum += wrapper(i);
                    }
                    return sum;
                }
            }),

        new(
            Name: "ClosureCreateAndCall_10k",
            Category: "Closure",
            OperationsCount: 10_000,
            OperationUnit: "creates+calls",
            SourceCode: """
                func makeAdder(baseVal:int):object {
                    return (x:int) -> {
                        return x + baseVal
                    }
                }

                func runClosures(n:int):int {
                    sum:int <- 0
                    i:int <- 0
                    while i < n {
                        fn <- makeAdder(i)
                        sum <- sum + fn(1)
                        i <- i + 1
                    }
                    return sum
                }

                result:int <- runClosures(10000)
                """,
            ResultVariable: "result",
            ExpectedResult: 50_005_000L,
            CSharpBaseline: static () =>
            {
                checked
                {
                    static Func<int, int> MakeAdder(int baseVal) => x => x + baseVal;
                    int sum = 0;
                    for (int i = 0; i < 10_000; i++)
                    {
                        var fn = MakeAdder(i);
                        sum += fn(1);
                    }
                    return sum;
                }
            }),

        new(
            Name: "ObjectFieldAndMethod_20k",
            Category: "Object",
            OperationsCount: 20_000,
            OperationUnit: "calls",
            SourceCode: """
                class Counter {
                    public value:int <- 0
                    public func add(delta:int):int {
                        this.value <- this.value + delta
                        return this.value
                    }
                }

                func runObj(n:int):int {
                    c:Counter <- Counter()
                    i:int <- 0
                    while i < n {
                        c.add(1)
                        i <- i + 1
                    }
                    return c.value
                }

                result:int <- runObj(20000)
                """,
            ResultVariable: "result",
            ExpectedResult: 20_000L,
            CSharpBaseline: static () =>
            {
                checked
                {
                    var c = new CSharpCounter();
                    for (int i = 0; i < 20_000; i++)
                    {
                        c.Add(1);
                    }
                    return c.Value;
                }
            }),

        new(
            Name: "ObjectCreateAndField_10k",
            Category: "Object",
            OperationsCount: 10_000,
            OperationUnit: "allocs",
            SourceCode: """
                class Point {
                    public x:int <- 0
                    public y:int <- 0
                    func init(px:int, py:int) {
                        this.x <- px
                        this.y <- py
                    }
                    public func sum():int {
                        return this.x + this.y
                    }
                }

                func runPoints(n:int):int {
                    total:int <- 0
                    i:int <- 0
                    while i < n {
                        p:Point <- Point(i, 1)
                        total <- total + p.sum()
                        i <- i + 1
                    }
                    return total
                }

                result:int <- runPoints(10000)
                """,
            ResultVariable: "result",
            ExpectedResult: 50_005_000L,
            CSharpBaseline: static () =>
            {
                checked
                {
                    int total = 0;
                    for (int i = 0; i < 10_000; i++)
                    {
                        var p = new CSharpPoint(i, 1);
                        total += p.Sum();
                    }
                    return total;
                }
            }),

        new(
            Name: "PolymorphicDispatch_10k",
            Category: "Object",
            OperationsCount: 10_000,
            OperationUnit: "calls",
            SourceCode: """
                class Shape {
                    public func score(x:int):int {
                        return x
                    }
                }

                class Circle : Shape {
                    public func score(x:int):int {
                        return x + 1
                    }
                }

                class Square : Shape {
                    public func score(x:int):int {
                        return x + 2
                    }
                }

                func invokeScore(s:Shape, x:int):int {
                    return s.score(x)
                }

                func runPoly(n:int):int {
                    c:Shape <- Circle()
                    sq:Shape <- Square()
                    sum:int <- 0
                    i:int <- 0
                    while i < n {
                        if i % 2 == 0 {
                            sum <- sum + invokeScore(c, i)
                        } else {
                            sum <- sum + invokeScore(sq, i)
                        }
                        i <- i + 1
                    }
                    return sum
                }

                result:int <- runPoly(10000)
                """,
            ResultVariable: "result",
            ExpectedResult: 50_010_000L,
            CSharpBaseline: static () =>
            {
                checked
                {
                    CSharpShape c = new CSharpCircle();
                    CSharpShape sq = new CSharpSquare();
                    int sum = 0;
                    for (int i = 0; i < 10_000; i++)
                    {
                        sum += (i % 2 == 0 ? c : sq).Score(i);
                    }
                    return sum;
                }
            }),

        new(
            Name: "CollectionList_10k",
            Category: "Collection",
            OperationsCount: 10_000,
            OperationUnit: "elements",
            SourceCode: """
                func runList(n:int):int {
                    items:list <- {}
                    i:int <- 0
                    while i < n {
                        items.Add(i)
                        i <- i + 1
                    }
                    sum:int <- 0
                    j:int <- 0
                    while j < n {
                        sum <- sum + items[j]
                        j <- j + 1
                    }
                    return sum
                }

                result:int <- runList(10000)
                """,
            ResultVariable: "result",
            ExpectedResult: 49_995_000L,
            CSharpBaseline: static () =>
            {
                checked
                {
                    var items = new List<int>();
                    for (int i = 0; i < 10_000; i++)
                    {
                        items.Add(i);
                    }
                    int sum = 0;
                    for (int j = 0; j < 10_000; j++)
                    {
                        sum += items[j];
                    }
                    return sum;
                }
            },
            CSharpDynamicBaseline: static () =>
            {
                checked
                {
                    var items = new List<object?>();
                    for (int i = 0; i < 10_000; i++)
                    {
                        items.Add(i);
                    }
                    int sum = 0;
                    for (int j = 0; j < 10_000; j++)
                    {
                        sum += (int)items[j]!;
                    }
                    return sum;
                }
            }),

        new(
            Name: "StringConcat_2k",
            Category: "String",
            OperationsCount: 2_000,
            OperationUnit: "concats",
            SourceCode: """
                func runStr(n:int):int {
                    s:string <- ""
                    i:int <- 0
                    while i < n {
                        s <- s + "ab"
                        i <- i + 1
                    }
                    return s.Length()
                }

                result:int <- runStr(2000)
                """,
            ResultVariable: "result",
            ExpectedResult: 4_000L,
            CSharpBaseline: static () =>
            {
                checked
                {
                    string s = "";
                    for (int i = 0; i < 2_000; i++)
                    {
                        s += "ab";
                    }
                    return s.Length;
                }
            }),

        new(
            Name: "ExceptionTryCatch_10k",
            Category: "Exception",
            OperationsCount: 10_000,
            OperationUnit: "iters(2500 throws)",
            SourceCode: """
                func runTryCatch(n:int):int {
                    sum:int <- 0
                    i:int <- 0
                    while i < n {
                        try {
                            if i % 4 == 0 {
                                throw "err"
                            }
                            sum <- sum + i
                        } catch {
                            sum <- sum + 3
                        }
                        i <- i + 1
                    }
                    return sum
                }

                result:int <- runTryCatch(10000)
                """,
            ResultVariable: "result",
            ExpectedResult: 37_507_500L,
            CSharpBaseline: static () =>
            {
                checked
                {
                    int sum = 0;
                    for (int i = 0; i < 10_000; i++)
                    {
                        try
                        {
                            if (i % 4 == 0)
                            {
                                throw new InvalidOperationException("err");
                            }
                            sum += i;
                        }
                        catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
                        {
                            sum += 3;
                        }
                    }
                    return sum;
                }
            })
    ];

    public static long ConvertToInt64(object? value)
    {
        return value switch
        {
            long l => l,
            int i => i,
            short s => s,
            byte b => b,
            double d when Math.Abs(d - Math.Round(d)) < 1e-6 => (long)Math.Round(d),
            AST.Expression.Value.IntLangValue ilv => ilv.Value,
            AST.Expression.Value.DoubleLangValue dlv when Math.Abs(dlv.Value - Math.Round(dlv.Value)) < 1e-6 => (long)Math.Round(dlv.Value),
            _ => long.Parse(Convert.ToString(value, CultureInfo.InvariantCulture) ?? "0", CultureInfo.InvariantCulture)
        };
    }

    private sealed class CSharpCounter
    {
        public int Value;
        public int Add(int delta)
        {
            Value = checked(Value + delta);
            return Value;
        }
    }

    private sealed class CSharpPoint(int x, int y)
    {
        public int X = x;
        public int Y = y;
        public int Sum() => checked(X + Y);
    }

    private class CSharpShape
    {
        public virtual int Score(int x) => x;
    }

    private sealed class CSharpCircle : CSharpShape
    {
        public override int Score(int x) => checked(x + 1);
    }

    private sealed class CSharpSquare : CSharpShape
    {
        public override int Score(int x) => checked(x + 2);
    }
}
