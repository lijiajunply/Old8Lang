using Old8Lang.Error;

namespace Old8Lang.Tests.Conformance.Language.TypedLowering;

/// <summary>
/// IL 整数溢出契约：两个 <c>int</c> 运算超出 32 位范围时一律抛 <c>OVERFLOW_ERROR</c>，
/// 与是否写注解、结果赋给谁、特化是否开启无关。
/// </summary>
[Trait("Category", "Conformance")]
public class IlIntegerOverflowTests
{
    private const int Max = int.MaxValue;
    private const int Min = int.MinValue;

    /// <summary>语句固定位于第 3 行，操作数分别来自原生槽位、动态形参与推断出的顶层变量。</summary>
    private static readonly (string Name, Func<string, int, int, string> Source)[] Shapes =
    [
        ("注解", static (statement, a, b) => $$"""
            func run(a:int, b:int):int {
                c:int <- 0
                {{statement}}
                return c
            }
            PrintLine(run({{a}}, {{b}}))
            """),
        ("动态", static (statement, a, b) => $$"""
            func run(a:object, b:object):object {
                c:object <- 0
                {{statement}}
                return c
            }
            PrintLine(run({{a}}, {{b}}))
            """),
        ("顶层推断", static (statement, a, b) => $$"""
            a <- {{a}}
            b <- {{b}}; c <- 0
            {{statement}}
            PrintLine(c)
            """)
    ];

    private static readonly (string Statement, int A, int B)[] Overflowing =
    [
        ("c <- a + b", Max, 1),
        ("c <- a + b", Min, -1),
        ("c <- a - b", Min, 1),
        ("c <- a - b", 0, Min),
        ("c <- a * b", 65536, 65536),
        ("c <- a * b", Min, -1),
        ("c <- a * b - a * b", 65536, 65536),
        ("c <- -a", Min, 0),
        ("c <- a / b", Min, -1),
        ("a++", Max, 0),
        ("a--", Min, 0),
        ("c <- a++", Max, 0),
        ("c <- a--", Min, 0),
        ("a +<- b", Max, 1),
        ("a -<- b", Min, 1),
        ("a *<- b", Max, 2)
    ];

    private static readonly (string Statement, int A, int B, string Expected)[] InRange =
    [
        ("c <- a + b", Max - 1, 1, "2147483647"),
        ("c <- a - b", Min + 1, 1, "-2147483648"),
        ("c <- a * b", 46340, 46340, "2147395600"),
        ("c <- a * b", 1073741824, -2, "-2147483648"),
        ("c <- -a", Max, 0, "-2147483647"),
        ("c <- a / b", -7, 2, "-3"),
        ("c <- a / b", Max, -1, "-2147483647"),
        ("c <- a % b", Min, -1, "0"),
        ("c <- a % b", -7, 3, "-1"),
        ("c <- a++", 5, 0, "5"),
        ("c <- a--", 5, 0, "5")
    ];

    public static TheoryData<string, string, int, int, bool> OverflowCases()
    {
        var data = new TheoryData<string, string, int, int, bool>();
        foreach (var (statement, a, b) in Overflowing)
        foreach (var (shape, _) in Shapes)
        foreach (var typed in (bool[])[true, false])
            data.Add(shape, statement, a, b, typed);
        return data;
    }

    public static TheoryData<string, string, int, int, string, bool> InRangeCases()
    {
        var data = new TheoryData<string, string, int, int, string, bool>();
        foreach (var (statement, a, b, expected) in InRange)
        foreach (var (shape, _) in Shapes)
        foreach (var typed in (bool[])[true, false])
            data.Add(shape, statement, a, b, expected, typed);
        return data;
    }

    [Theory]
    [MemberData(nameof(OverflowCases))]
    public void 溢出抛出带位置的OverflowError(string shape, string statement, int a, int b, bool typedLowering)
    {
        var (output, error) = RunIl(Source(shape, statement, a, b), typedLowering);

        var overflow = Assert.IsType<OverflowError>(error);
        Assert.Equal((OverflowError.ErrorCode, 3, ""),
            (((Old8Exception)overflow).ErrorCode, overflow.Position.Line, output));
    }

    [Theory]
    [MemberData(nameof(InRangeCases))]
    public void 范围内结果保持int(string shape, string statement, int a, int b, string expected, bool typedLowering)
    {
        var source = Source(shape, statement, a, b);
        var (output, error) = RunIl(source, typedLowering);

        Assert.Null(error);
        Assert.Equal(expected, output);
    }

    [Theory]
    [InlineData("a / b", true)]
    [InlineData("a / b", false)]
    [InlineData("a % b", true)]
    [InlineData("a % b", false)]
    public void 除数为零仍是除零错误(string expression, bool typedLowering)
    {
        foreach (var (shape, _) in Shapes)
        {
            var (_, error) = RunIl(Source(shape, $"c <- {expression}", Min, 0), typedLowering);
            Assert.Equal(3, Assert.IsType<ZeroDivisionError>(error).Position.Line);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void 溢出可被语言捕获(bool typedLowering)
    {
        const string source = """
            class Worker {
                public func run(a:int):int { return a * 2 }
            }
            func add(a:int, b:int):int { return a + b }
            func probe(w:Worker) {
                try { add(2147483647, 1) } catch e:OverflowError { PrintLine(TypeOf(e)) }
                try { w.run(2147483647) } catch e:OverflowError { PrintLine(TypeOf(e)) }
                PrintLine("done")
            }
            probe(Worker())
            """;

        var (output, error) = RunIl(source, typedLowering);

        Assert.Null(error);
        Assert.Equal("OverflowError|OverflowError|done", output);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void 浮点与超范围字面量不受影响(bool typedLowering)
    {
        const string source = """
            func mix(a:int, b:double):object { return a * b }
            PrintLine(mix(2147483647, 2.0))
            PrintLine(2147483648 + 1)
            PrintLine(1.0e308 * 10)
            """;

        var (output, error) = RunIl(source, typedLowering);

        Assert.Null(error);
        Assert.Equal("4294967294|2147483649|Infinity", output);
    }

    private static string Source(string shape, string statement, int a, int b) =>
        Shapes.Single(candidate => candidate.Name == shape).Source(statement, a, b);

    private static (string Output, Exception? Error) RunIl(string source, bool typedLowering)
    {
        var (output, error) = TypedLoweringDifferential.WithTypedLowering(typedLowering,
            () => MigratedConformanceBridge.RunOutcome(ExecutionMode.Il, source));
        return (output.ReplaceLineEndings("\n").TrimEnd('\n').Replace('\n', '|'), error);
    }
}
