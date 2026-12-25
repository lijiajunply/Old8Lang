using Old8Lang.Error;

namespace Old8Lang.Tests.Conformance.Language.TypedLowering;

/// <summary>
/// 固定影响 IL 强类型特化的边界语义。三种模式各自断言实测现状，包括已登记的跨模式差异：
/// 特化改变任何一条 IL 结果都会在此失败。
/// </summary>
[Trait("Category", "Conformance")]
public class IlTypedLoweringSemanticsTests
{
    /// <summary>期望值：普通文本为标准输出（以 <c>|</c> 连接行），<c>!码</c> 结尾表示抛出该错误码。</summary>
    public sealed record Probe(string Name, string Source, string Interpreter, string Il, string Vm)
    {
        /// <summary>已批准的行为变化（D1）：特化与动态形态允许不同，不参与差分。</summary>
        public bool ApprovedChange { get; init; }

        public override string ToString() => Name;
    }

    private static Probe Same(string name, string source, string expected) =>
        new(name, source, expected, expected, expected);

    private static readonly Probe[] Probes =
    [
        // 两个 int 运算溢出一律报 OVERFLOW_ERROR，中间结果也不例外（D3 及 2026-12-23 裁定）。
        new("加法链含函数调用时内层溢出", """
            func f(x:int):int { return x }
            func g():int {
                s:int <- 2147483647
                s <- s + f(1) + 1
                return s
            }
            PrintLine(g())
            """, "!OVERFLOW_ERROR", "!OVERFLOW_ERROR", "!OVERFLOW_ERROR"),
        new("加法链为纯局部变量时内层溢出", """
            func g(a:int, b:int):int {
                s:int <- a + b + 1
                return s
            }
            PrintLine(g(2147483647, 1))
            """, "!OVERFLOW_ERROR", "!OVERFLOW_ERROR", "!OVERFLOW_ERROR"),
        new("减号下的内层加法溢出", """
            func f(x:int):int { return x }
            func g():int {
                s:int <- 2147483647
                s <- s + f(1) - 1
                return s
            }
            PrintLine(g())
            """, "!OVERFLOW_ERROR", "!OVERFLOW_ERROR", "!OVERFLOW_ERROR"),
        new("返回表达式的加法溢出", """
            func f(a:int, b:int):int { return a + b }
            PrintLine(f(2147483647, 1))
            """, "!OVERFLOW_ERROR", "!OVERFLOW_ERROR", "!OVERFLOW_ERROR"),
        new("赋值减法溢出", """
            func f(a:int, b:int):int {
                c:int <- a - b
                return c
            }
            PrintLine(f(-2147483648, 1))
            """, "!OVERFLOW_ERROR", "!OVERFLOW_ERROR", "!OVERFLOW_ERROR"),
        new("返回 int 的乘法溢出", """
            func f(a:int, b:int):int { return a * b }
            PrintLine(f(65536, 65536))
            """, "!OVERFLOW_ERROR", "!OVERFLOW_ERROR", "!OVERFLOW_ERROR"),
        new("赋给 int 的乘法溢出", """
            func f(a:int, b:int):int {
                c:int <- a * b
                return c
            }
            PrintLine(f(65536, 65536))
            """, "!OVERFLOW_ERROR", "!OVERFLOW_ERROR", "!OVERFLOW_ERROR"),
        new("乘法中间结果溢出", """
            func f(a:int, b:int):int { return a * b - a * b + 3 }
            PrintLine(f(65536, 65536))
            """, "!OVERFLOW_ERROR", "!OVERFLOW_ERROR", "!OVERFLOW_ERROR"),
        new("返回 object 的乘法溢出", """
            func f(a:int, b:int):object { return a * b }
            PrintLine(f(65536, 65536))
            """, "!OVERFLOW_ERROR", "!OVERFLOW_ERROR", "!OVERFLOW_ERROR"),
        Same("整数除法与取余", """
            func f(a:int, b:int):object { return a / b }
            func m(a:int, b:int):object { return a % b }
            PrintLine(f(7, 2))
            PrintLine(f(-7, 2))
            PrintLine(m(-7, 3))
            """, "3|-3|-1"),
        Same("整数除零", """
            func f(a:int, b:int):int { return a / b }
            PrintLine(f(1, 0))
            """, "!ZERO_DIVISION_ERROR"),
        new("浮点除零", """
            func f(a:double, b:double):double { return a / b }
            PrintLine(f(1.5, 0.0))
            """, "!ZERO_DIVISION_ERROR", "!ZERO_DIVISION_ERROR", "Infinity"),

        // 字符串：修复前 bool 目标编译失败，string 目标把 null 拼成空串。
        Same("字符串比较赋给 bool", """
            func f(a:string, b:string):object {
                r:bool <- a < b
                return r
            }
            PrintLine(f("a", "b"))
            PrintLine(f("B", "a"))
            PrintLine(f("a", "B"))
            """, "true|true|false"),
        Same("字符串四种比较", """
            func f(a:string, b:string) {
                r1:bool <- a < b
                r2:bool <- a <= b
                r3:bool <- a > b
                r4:bool <- a >= b
                PrintLine($"{r1},{r2},{r3},{r4}")
            }
            f("a", "a")
            f("a", "b")
            """, "false,true,false,true|true,true,false,false"),
        Same("字符串拼接 null 赋给 string", """
            func f(a:string, b:string):string {
                c:string <- a + b
                return c
            }
            PrintLine(f("a", null))
            """, "anull"),
        Same("字符串拼接 null 直接返回", """
            func f(a:string, b:string):string { return a + b }
            PrintLine(f("a", null))
            """, "anull"),
        Same("字符串与 null 比较", """
            func f(a:string, b:string):object { return a < b }
            PrintLine(f("a", null))
            """, "!INVALID_OPERATION_ERROR"),

        // 返回值：注解不足以证明返回类型。
        new("int 函数返回 null", """
            func f(x:int):int { return null }
            PrintLine(f(1))
            """, "!TYPE_ERROR", "null", "!TYPE_ERROR"),
        new("int 函数落空", """
            func f(x:int):int { if x > 5 { return 1 } }
            PrintLine(f(1))
            """, "", "0", ""),
        new("int 函数返回小数", """
            func f(x:double):int { return x }
            PrintLine(f(3.7))
            """, "3.7", "3", "!TYPE_ERROR"),
        new("double 函数返回整数", """
            func f():double { return 3 }
            PrintLine(TypeOf(f()))
            """, "Double", "Int", "Int"),
        Same("类返回 null", """
            class Counter { public n:int <- 1 }
            func f():Counter { return null }
            PrintLine(f())
            """, "null"),

        // 参数：先求值全部实参，再校验。
        Same("实参先求值后校验", """
            func say(s:string):int {
                PrintLine(s)
                return 1
            }
            func f(a:int, b:int):int { return a + b }
            func dyn():object { return "bad" }
            f(dyn(), say("evaluated"))
            """, "evaluated!TYPE_ERROR"),
        Same("int 形参拒绝 null", """
            func f(x:int):object { return x }
            PrintLine(f(null))
            """, "!TYPE_ERROR"),
        Same("int 形参拒绝 double", """
            func f(x:int):object { return x }
            PrintLine(f(3.0))
            """, "!TYPE_ERROR"),
        Same("string 形参接受 null", """
            func f(x:string):object { return x }
            PrintLine(f(null))
            """, "null"),
        new("double 形参接收整数", """
            func f(x:double):object { return x }
            PrintLine(f(3) / 2)
            """, "1", "1.5", "1"),
        Same("类形参可改写为其他类型", """
            class Counter { public n:int <- 1 }
            func f(a:Counter):object {
                a <- 5
                return a
            }
            PrintLine(f(Counter()))
            """, "5"),
        Same("类局部变量拒绝其他类型", """
            class Counter { public n:int <- 1 }
            func f():object {
                a:Counter <- Counter()
                a <- 5
                return a
            }
            PrintLine(f())
            """, "!TYPE_ERROR"),
        Same("类局部变量接受 null", """
            class Counter { public n:int <- 1 }
            func f():object {
                a:Counter <- Counter()
                a <- null
                return a
            }
            PrintLine(f())
            """, "null"),
        new("函数名重新赋值", """
            func f(n:int):int { return 1 }
            f <- (n:int) -> 2
            PrintLine(f(0))
            """, "1", "2", "1"),

        // 对象字段与方法。
        Same("字段写入 null", """
            class Point { public x:int <- 0 }
            p:Point <- Point()
            p.x <- null
            PrintLine(p.x)
            """, "!TYPE_ERROR"),
        Same("字段写入字符串", """
            class Point { public x:int <- 0 }
            p <- Point()
            p.x <- "s"
            PrintLine(p.x)
            """, "!TYPE_ERROR"),
        // D1：动态接收者写入错误类型与解释器、VM 一样报错；关闭特化时仍是旧行为。
        new("经 object 接收者写入错误类型", """
            class Point { public x:int <- 0 }
            func set(o:object) { o.x <- "s" }
            p <- Point()
            set(p)
            PrintLine(p.x)
            """, "!TYPE_ERROR", "!TYPE_ERROR", "!TYPE_ERROR") { ApprovedChange = true },
        Same("字段初值类型不符", """
            class Point { public x:int <- "abc" }
            PrintLine(Point().x)
            """, "abc"),
        Same("无初值字段为 null", """
            class Point {
                public x:int
                public s:string
            }
            p <- Point()
            PrintLine(p.x)
            PrintLine(p.s)
            """, "null|null"),
        Same("double 字段保留整数", """
            class Point { public x:double <- 1 }
            p:Point <- Point()
            PrintLine(TypeOf(p.x))
            p.x <- 3
            PrintLine(p.x / 2)
            """, "Int|1"),
        Same("类字段写入 null", """
            class Inner { public n:int <- 1 }
            class Outer { public inner:Inner <- Inner() }
            o:Outer <- Outer()
            o.inner <- null
            PrintLine(o.inner)
            """, "null"),
        new("null 接收者的实参求值顺序", """
            class Worker { public func run(a:int):int { return a } }
            func say():int {
                PrintLine("evaluated")
                return 1
            }
            func g(w:Worker):int { return w.run(say()) }
            g(null)
            """, "!NULL_REFERENCE_ERROR", "evaluated!NULL_REFERENCE_ERROR", "evaluated!NULL_REFERENCE_ERROR"),
        Same("null 接收者读字段", """
            class Point { public x:int <- 1 }
            func f(p:Point):int { return p.x }
            f(null)
            """, "!NULL_REFERENCE_ERROR"),
        Same("null 接收者写字段先求值", """
            class Point { public x:int <- 1 }
            func say():int {
                PrintLine("value")
                return 1
            }
            func f(p:Point) { p.x <- say() }
            f(null)
            """, "value!NULL_REFERENCE_ERROR"),
        new("派生类以不同参数类型声明同名方法", """
            class Shape { public func score(x:int):int { return x } }
            class Named : Shape { public func score(x:string):int { return 9 } }
            func g(s:Shape):object { return s.score(1) }
            PrintLine(g(Named()))
            """, "!TYPE_ERROR", "1", "!TYPE_ERROR"),
        Same("覆盖方法改变返回类型", """
            class Shape { public func score(x:int):int { return x } }
            class Named : Shape { public func score(x:int):string { return "d" } }
            func g(s:Shape):object { return s.score(1) }
            PrintLine(g(Named()))
            """, "d"),
        // D2：方法内溢出的错误类型与普通函数一致。
        new("外部调用方法内溢出的错误类型", """
            class Worker {
                public func run(a:int):int {
                    c:int <- a + 1
                    return c
                }
            }
            func g(w:Worker) {
                try { w.run(2147483647) } catch e { PrintLine(TypeOf(e)) }
            }
            g(Worker())
            """, "OverflowError", "OverflowError", "OverflowError"),
        new("函数内溢出的错误类型", """
            func run(a:int):int {
                c:int <- a + 1
                return c
            }
            func g() {
                try { run(2147483647) } catch e { PrintLine(TypeOf(e)) }
            }
            g()
            """, "OverflowError", "OverflowError", "OverflowError"),

        // 集合与顶层变量。
        Same("list<int> 接受字符串元素", """
            func f():object {
                a:list<int> <- {1, 2}
                a.Add("x")
                return a
            }
            PrintLine(f())
            """, "[1, 2, \"x\"]"),
        Same("Add 返回被添加的元素", """
            items:list <- {1}
            PrintLine(items.Add(7))
            PrintLine(items[-1])
            """, "7|7"),
        Same("列表索引越界", """
            func f(items:list):object { return items[5] }
            f({1})
            """, "!INDEX_ERROR"),
        Same("函数读取未初始化的顶层变量", """
            func f():int { return a + 1 }
            try { PrintLine(f()) } catch e { PrintLine(e.Message) }
            a:int <- 5
            PrintLine(f())
            """, "名称 'a' 未定义|6")
    ];

    public static TheoryData<string> Names() => [.. Probes.Select(static probe => probe.Name)];

    [Theory]
    [MemberData(nameof(Names))]
    public void 边界语义与实测一致(string name)
    {
        var probe = Probes.Single(candidate => candidate.Name == name);
        TypedLoweringDifferential.SuppressForCurrentCase.Value = probe.ApprovedChange;
        Assert.Equal(
            (probe.Interpreter, probe.Il, probe.Vm),
            (Observe(ExecutionMode.Interpreter, probe.Source), Observe(ExecutionMode.Il, probe.Source),
                Observe(ExecutionMode.Vm, probe.Source)));
    }

    private static string Observe(ExecutionMode mode, string source)
    {
        var (output, error) = MigratedConformanceBridge.RunOutcome(mode, source);
        var text = output.ReplaceLineEndings("\n").TrimEnd('\n').Replace("\n", "|", StringComparison.Ordinal);
        return error switch
        {
            null => text,
            Old8Exception language => $"{text}!{language.ErrorCode}",
            _ => $"{text}!{error.GetType().Name}"
        };
    }
}
