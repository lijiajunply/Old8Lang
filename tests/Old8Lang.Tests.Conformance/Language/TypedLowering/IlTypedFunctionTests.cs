using Old8Lang.Compiler.Roslyn;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Conformance.Language.TypedLowering;

/// <summary>IL 强类型函数入口：调用形态、返回类型判定与校验顺序，特化开关两侧结果必须相同。</summary>
[Trait("Category", "Conformance")]
public class IlTypedFunctionTests
{
    private static readonly (string Name, string Source, string Expected)[] Cases =
    [
        ("递归", """
            func fib(n:int):int {
                if n < 2 { return n }
                return fib(n - 1) + fib(n - 2)
            }
            PrintLine(fib(15))
            """, "610"),
        ("互递归", """
            func even(n:int):bool {
                if n == 0 { return true }
                return odd(n - 1)
            }
            func odd(n:int):bool {
                if n == 0 { return false }
                return even(n - 1)
            }
            PrintLine(even(10))
            PrintLine(odd(10))
            """, "true|false"),
        ("null 沿调用链传播", """
            func first(n:int):int {
                if n == 0 { return null }
                return second(n - 1)
            }
            func second(n:int):int { return first(n) }
            PrintLine(first(3))
            PrintLine(second(0))
            """, "null|null"),
        ("无值 return", """
            func f(x:int):int {
                if x > 0 { return }
                return 2
            }
            PrintLine(f(1))
            PrintLine(f(0))
            """, "null|2"),
        ("默认值与命名参数", """
            func f(a:int, b:int <- 5):int { return a * 10 + b }
            PrintLine(f(1))
            PrintLine(f(1, 2))
            PrintLine(f(b: 3, a: 4))
            """, "15|12|43"),
        ("多个动态实参按顺序校验", """
            func say(s:string):int {
                PrintLine(s)
                return 1
            }
            func f(xs:list, n:int):int { return n }
            func dyn():object { return "bad" }
            try { f(dyn(), say("evaluated")) } catch e { PrintLine(e.Message) }
            try { f(dyn(), dyn()) } catch e { PrintLine(e.Message) }
            try { f({1}, dyn()) } catch e { PrintLine(e.Message) }
            PrintLine(f({1}, 7))
            """, "evaluated|类型不匹配: 期望 list，但得到 string。参数 'xs' 类型不匹配|" +
                 "类型不匹配: 期望 list，但得到 string。参数 'xs' 类型不匹配|" +
                 "类型不匹配: 期望 int，但得到 string。参数 'n' 类型不匹配|7"),
        ("局部函数捕获与递归", """
            func outer(k:int):int {
                func inner(x:int):int { return x * k }
                func rec(n:int):int {
                    if n <= 0 { return 0 }
                    return inner(n) + rec(n - 1)
                }
                s:int <- 0
                if k > 0 {
                    k2:string <- "z"
                    s <- rec(4)
                }
                return s + inner(1)
            }
            PrintLine(outer(3))
            """, "33"),
        ("局部函数互调返回 null", """
            func outer():object {
                func p(n:int):int {
                    if n == 0 { return null }
                    return q(n - 1)
                }
                func q(n:int):int { return p(n) }
                return q(2)
            }
            PrintLine(outer())
            """, "null"),
        ("局部函数写回外层变量", """
            func f():int {
                n:int <- 0
                func add(d:int):int {
                    n <- n + d
                    return n
                }
                add(2)
                return add(3) + n
            }
            PrintLine(f())
            """, "10"),
        ("静态方法", """
            class Tool {
                public static func twice(x:int):int { return x * 2 }
                public static func quad(x:int):int { return twice(twice(x)) }
                public static func same(x):object { return x }
            }
            PrintLine(Tool.twice(4))
            PrintLine(Tool.quad(4))
            PrintLine(Tool.same("s"))
            """, "8|16|s"),
        ("作为函数值使用", """
            func inc(x:int):int { return x + 1 }
            g <- inc
            PrintLine(g(4))
            PrintLine({1, 2}.Select(inc).ToList())
            """, "5|[2, 3]"),
        ("弃元形参", """
            func f(_:int, b:int):int { return b }
            PrintLine(f(1, 2))
            """, "2"),
        ("try 与 defer 中返回", """
            func safe(x:int):int { try { return 10 / x } catch e { return -1 } }
            func later(x:int):int {
                defer { PrintLine("deferred") }
                return x + 1
            }
            PrintLine(safe(0))
            PrintLine(safe(5))
            PrintLine(later(1))
            """, "-1|2|deferred|2"),
        ("可空字符串返回", """
            func f(x:int):string {
                if x > 0 { return null }
                return "a"
            }
            PrintLine(f(1))
            PrintLine(f(0))
            """, "null|a"),
        ("整数实参进入 double 形参", """
            func f(x:double):double { return x + 1 }
            PrintLine(f(3))
            PrintLine(TypeOf(f(3)))
            """, "4|Double")
    ];

    public static TheoryData<string, bool> CaseNames()
    {
        var data = new TheoryData<string, bool>();
        foreach (var (name, _, _) in Cases)
        foreach (var typed in (bool[])[true, false])
            data.Add(name, typed);
        return data;
    }

    [Theory]
    [MemberData(nameof(CaseNames))]
    public void 函数调用语义与通用形态一致(string name, bool typedLowering)
    {
        var (_, source, expected) = Cases.Single(candidate => candidate.Name == name);

        var output = TypedLoweringDifferential.WithTypedLowering(typedLowering,
            () => MigratedConformanceBridge.Il(source));

        Assert.Equal(expected, output.ReplaceLineEndings("\n").TrimEnd('\n').Replace('\n', '|'));
    }

    [Fact]
    public void 类型已知的调用不分配参数包()
    {
        const string source = """
            func add(a:int, b:int):int { return a + b }
            func run(n:int):int { return add(n, 1) }
            """;
        var interpreter = new LangInterpreter();

        var generated = RoslynIlCompiler.GenerateSource(interpreter.Build(source, "shape.old8"), "shape.old8");

        Assert.Contains("private int __fnT_add(int ", generated);
        Assert.Contains("return __fnT_add(__l_", generated);
        Assert.DoesNotContain("new global::Old8Lang.Runtime.IlSupport.IlCallArguments(", generated);
    }

    [Fact]
    public void 返回类型证明不了时只特化形参()
    {
        const string source = "func f(x:int):int { return null }";
        var interpreter = new LangInterpreter();

        var generated = RoslynIlCompiler.GenerateSource(interpreter.Build(source, "shape.old8"), "shape.old8");

        Assert.Contains("private object? __fnT_f(int ", generated);
    }
}
