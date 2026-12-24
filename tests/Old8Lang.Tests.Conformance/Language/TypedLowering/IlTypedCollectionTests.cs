using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Compiler.Roslyn;
using Old8Lang.Interpreter;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.Tests.Conformance.Language.TypedLowering;

/// <summary>IL 列表快速路径、函数值定长入口与顶层 lambda 直调：特化开关两侧结果必须相同。</summary>
[Trait("Category", "Conformance")]
public class IlTypedCollectionTests
{
    private static readonly (string Name, string Source, string Expected)[] Cases =
    [
        ("Add 返回被添加的元素", """
            func f():object { xs:list <- {1}
             return xs.Add("a") }
            PrintLine(f())
            """, "a"),
        ("负索引与越界读取", """
            func f(i:int):object { xs:list <- {1,2,3}
             return xs[i] }
            PrintLine(f(-1))
            try { PrintLine(f(3)) } catch e { PrintLine(e.Message) }
            """, "3|索引越界: 索引 3 超出范围 [0, 2]"),
        ("负索引与越界写入", """
            func f(i:int):object { xs:list <- {1,2,3}
             xs[i] <- 9
             return xs }
            PrintLine(f(-1))
            try { PrintLine(f(3)) } catch e { PrintLine(e.Message) }
            """, "[1, 2, 9]|索引越界: 索引 3 超出范围 [0, 2]"),
        ("字符串下标", """
            func f(k:object):object { xs:list <- {1,2,3}
             return xs[k] }
            try { PrintLine(f("a")) } catch e { PrintLine(e.Message) }
            """, "类型不匹配: 期望 int，但得到 StringLangValue。索引类型不匹配"),
        ("字符下标不当作整数", """
            func f():object { xs:list <- {1,2,3}
             c:char <- 'a'
             return xs[c] }
            try { PrintLine(f()) } catch e { PrintLine(e.Message) }
            """, "类型不匹配: 期望 int，但得到 CharLangValue。索引类型不匹配"),
        ("遍历中修改私有列表", """
            func f():void { xs:list <- {1,2,3}
             for x in xs { xs.Add(x) } }
            try { f() } catch e { PrintLine(e.Message) }
            """, "Collection was modified; enumeration operation may not execute."),
        ("遍历中修改共享列表", """
            xs:list <- {1,2,3}
            try { for x in xs { xs.Add(x) } } catch e { PrintLine(e.Message) }
            """, "Collection was modified; enumeration operation may not execute."),
        ("遍历其他集合", """
            func f(o:object):void { for x in o { PrintLine(x) } }
            f("ab")
            f({"k": 1})
            f([4,5])
            try { f(null) } catch e { PrintLine(e.Message) }
            """, "a|b|(\"k\", 1)|4|5|类型不匹配: 期望 集合类型，但得到 null。无法遍历 null"),
        ("分支内声明列表", """
            func f(b:bool):object { if b { xs:list <- {1}
             xs.Add(2)
             return xs.Count() }
             return 0 }
            PrintLine(f(true))
            """, "2"),
        ("重新赋值的列表", """
            func f():object { xs <- {1}
             ys <- {xs.Count}
             i:int <- 0
             while i < 3 { xs <- {i}
              xs.Add(i)
              i <- i + 1 }
             ys.Add(xs.Length())
             return ys }
            PrintLine(f())
            """, "[1, 2]"),
        ("计数 for 初始化为列表", """
            func f():void {
                xs:list <- {0}
                n <- 0
                for xs <- {1}, n < 3, n <- n + 1 {
                    xs.Add(n)
                    PrintLine(xs.Count)
                }
            }
            f()
            """, "2|3|4"),
        ("计数 for 迭代时给列表重新赋值", """
            func f():object {
                xs:list <- {}
                i <- 0
                for j <- 0, i < 3, xs <- {i} { i <- i + 1 }
                return xs[0]
            }
            PrintLine(f())
            """, "3"),
        ("被闭包捕获的列表", """
            func f():object { xs:list <- {1}
             g <- (v:int) -> { return xs.Add(v) }
             g(5)
             h:object <- g
             h(6)
             return xs }
            PrintLine(f())
            """, "[1, 5, 6]"),
        ("存入其他集合的列表", """
            func f():object { xs:list <- {1}
             ys:list <- {xs, 2}
             xs.Add(3)
             return ys[0].Count() }
            PrintLine(f())
            """, "2"),
        ("用户类的 Add 与下标", """
            class Bag { public n:int <- 0
             public func Add(x:int):int { this.n <- this.n + x
             return this.n }
             public func _getitem(k:object):object { return k } }
            func f(b:object):void { PrintLine(b.Add(3))
             PrintLine(b[7])
             PrintLine(b["z"]) }
            f(Bag())
            """, "3|7|z"),
        ("对 null 调用 Add", """
            func f(o:object):void { o.Add(1) }
            try { f(null) } catch e { PrintLine(e.Message) }
            """, "无法调用 null 的方法 'Add'"),
        ("字典下标读写", """
            func f(d:object):object { d["a"] <- 2
             return d["a"] }
            PrintLine(f({"a": 1}))
            """, "2"),
        ("各类接收者的 Count 与 Length", """
            class Bag {
                public Count:int <- 4
                public func Length():int { return 5 }
            }
            func f(o:object):void {
                PrintLine(o.Count)
                PrintLine(o.Length())
            }
            f({1, 2, 3})
            f(Bag())
            f({"k": 1})
            try { f(null) } catch e { PrintLine(e.Message) }
            """, "3|3|4|5|1|1|无法读取 null 的成员 'Count'"),
        ("元组下标写入", """
            func f(d:object):void { d[0] <- 2 }
            try { f((1,2)) } catch e { PrintLine(e.Message) }
            """, "无法对类型 Tuple 执行索引赋值"),
        ("函数值缺少实参", """
            func f(g:object):void { g() }
            try { f((x:int) -> { return x }) } catch e { PrintLine(e.Message) }
            """, "参数错误：函数 'lambda' 的参数 'x' 缺少实参且没有默认值"),
        ("函数值实参过多", """
            func f(g:object):void { g(1,2) }
            try { f((x:int) -> { return x }) } catch e { PrintLine(e.Message) }
            """, "参数错误：函数 'lambda' 期望最多 1 个参数，但实际提供了 2 个参数"),
        ("函数值命名实参", """
            func f(g:object):object { return g(b: 1, a: 5) }
            PrintLine(f((a:int, b:int) -> { return a - b }))
            """, "4"),
        ("函数值未知命名实参", """
            func f(g:object):object { return g(c: 1) }
            try { PrintLine(f((a:int) -> { return a })) } catch e { PrintLine(e.Message) }
            """, "参数错误：函数 'lambda' 没有名为 'c' 的参数"),
        ("函数值实参类型不符", """
            func f(g:object):object { return g("s") }
            try { PrintLine(f((a:int) -> { return a })) } catch e { PrintLine(e.Message) }
            """, "类型不匹配: 期望 int，但得到 string。参数 'a' 类型不匹配"),
        ("零到五个参数的函数值", """
            func f(g0:object,g2:object,g3:object,g4:object,g5:object):void {
             PrintLine(g0())
             PrintLine(g2("a","b"))
             PrintLine(g3(1,2,3))
             PrintLine(g4(1,2.5,'c',true))
             PrintLine(g5(1,2,3,4,5)) }
            f(() -> { return 7 }, (a:string,b:string) -> { return a + b }, (a:int,b:int,c:int) -> { return a+b+c }, (a:int,b:double,c:char,d:bool) -> { return d }, (a:int,b:int,c:int,d:int,e:int) -> { return e })
            """, "7|ab|6|true|5"),
        ("带函数类型注解的函数值校验返回值", """
            g:(int) -> int <- (x:int) -> { return "s" }
            try { PrintLine(g(1)) } catch e { PrintLine(e.Message) }
            """, "类型不匹配: 期望 int，但得到 String。回调 '<lambda>' 返回值 类型不匹配（期望 int）"),
        ("调用非函数值", """
            func f(g:object):object { return g(1) }
            try { PrintLine(f(5)) } catch e { PrintLine(e.Message) }
            """, "类型不匹配: 期望 function，但得到 Int32。该值不可调用"),
        ("闭包内整数溢出", """
            func mk(a:int):object { return (x:int) -> { return x + a } }
            g <- mk(2147483647)
            try { PrintLine(g(1)) } catch e { PrintLine(e.Message) }
            """, "数值溢出: 整数加法"),
        ("顶层 lambda 在赋值前被调用", """
            func f():int { return add(1) }
            try { PrintLine(f()) } catch e { PrintLine(e.Message) }
            add <- (x:int) -> { return x + 1 }
            PrintLine(f())
            """, "名称 'add' 未定义|2"),
        ("顶层 lambda 重新赋值", """
            add <- (x:int) -> { return x + 1 }
            PrintLine(add(1))
            add <- (x:int) -> { return x + 2 }
            PrintLine(add(1))
            """, "2|3"),
        ("顶层 lambda 作为值传递", """
            add <- (x:int) -> { return x + 1 }
            h:object <- add
            PrintLine(h(1))
            PrintLine(add(1))
            """, "2|2"),
        ("形参遮蔽顶层 lambda", """
            add <- (x:int) -> { return x + 1 }
            func f(add:object):object { return add(1) }
            PrintLine(f((x:int) -> { return x * 10 }))
            PrintLine(add(1))
            """, "10|2"),
        ("顶层 lambda 读取变量的最新值", """
            k:int <- 1
            add <- (x:int) -> { return x + k }
            PrintLine(add(1))
            k <- 10
            PrintLine(add(1))
            """, "2|11"),
        ("方法内调用顶层 lambda", """
            add <- (x:int) -> { return x + 1 }
            class C { public func go():int { return add(4) } }
            PrintLine(C().go())
            """, "5"),
        ("顶层 lambda 实参类型不符", """
            add <- (x:int) -> { return x + 1 }
            func d():object { return "s" }
            try { PrintLine(add(d())) } catch e { PrintLine(e.Message) }
            """, "类型不匹配: 期望 int，但得到 string。参数 'x' 类型不匹配"),
        ("顶层 lambda 先求值全部实参再按序校验", """
            func d():object { return "s" }
            func say(s:string):int {
                PrintLine(s)
                return 1
            }
            func pass(o:object):object { return o }
            limit:int <- 2147483647
            add <- (x:int, y:int) -> { return x + y }
            try { PrintLine(add(d(), say("evaluated"))) } catch e { PrintLine(e.Message) }
            try { PrintLine(add(d(), limit + 1)) } catch e { PrintLine(e.Message) }
            try { PrintLine(add(d(), pass(true))) } catch e { PrintLine(e.Message) }
            try { PrintLine(add(say("first"), pass(true))) } catch e { PrintLine(e.Message) }
            PrintLine(add(pass(2), say("last")))
            """, "evaluated|类型不匹配: 期望 int，但得到 string。参数 'x' 类型不匹配|数值溢出: 整数加法|" +
                 "类型不匹配: 期望 int，但得到 string。参数 'x' 类型不匹配|" +
                 "first|类型不匹配: 期望 int，但得到 bool。参数 'y' 类型不匹配|last|3"),
        ("函数内调用顶层 lambda 的实参顺序", """
            func say():int {
                PrintLine("say")
                return 1
            }
            add <- (x:int, y:int) -> { return x + y }
            func inert(o:object, n:int):int { return add(o, n) }
            func effect(o:object):int { return add(o, say()) }
            PrintLine(inert(1, 2))
            PrintLine(effect(3))
            try { inert("s", 2) } catch e { PrintLine(e.Message) }
            try { effect("s") } catch e { PrintLine(e.Message) }
            """, "3|say|4|类型不匹配: 期望 int，但得到 string。参数 'x' 类型不匹配|" +
                 "say|类型不匹配: 期望 int，但得到 string。参数 'x' 类型不匹配"),
        ("顶层 lambda 的浮点加法得到 NaN 时报错", """
            plus <- (a:double, b:double) -> { return a + b }
            same <- (a:double) -> { return a }
            func argument(v:double, w:double):double { return same(v + w) }
            big:double <- 1.0e308 * 10.0
            low:double <- 0.0 - big
            try { PrintLine(plus(big, low)) } catch e { PrintLine(TypeOf(e)) }
            try { PrintLine(argument(big, low)) } catch e { PrintLine(TypeOf(e)) }
            PrintLine(plus(1.5, 2.0))
            """, "OverflowError|OverflowError|3.5"),
        ("别名遮蔽标量注解名时保留别名校验", """
            type Number <- int where value > 0
            pick <- (x:Number) -> { return 1 }
            low:int <- 0 - 1
            try { PrintLine(pick(low)) } catch e { PrintLine("rejected") }
            PrintLine(pick(5))
            """, "rejected|1"),
        ("顶层 lambda 溢出", """
            add <- (x:int) -> { return x + 1 }
            try { PrintLine(add(2147483647)) } catch e { PrintLine(e.Message) }
            """, "数值溢出: 整数加法"),
        ("函数内改写顶层 lambda", """
            add <- (x:int) -> { return x + 1 }
            func f():void { add <- (x:int) -> { return x + 5 } }
            f()
            PrintLine(add(1))
            """, "6"),
        ("固定解构改写局部 lambda", """
            replacement:object <- (x:int) -> { return x + 100 }
            func f():object {
                add <- (x:int) -> { return x + 1 }
                other <- 0
                [add, other] <- [replacement, 5]
                return add(1)
            }
            PrintLine(f())
            """, "101"),
        ("字典展开项内的 lambda 改写顶层 lambda", """
            add <- (x:int) -> { return x + 1 }
            replacement:object <- (x:int) -> { return x + 100 }
            func apply(change:object):object {
                change()
                return {"k": 1}
            }
            merged <- {...apply(() -> { add <- replacement }), "z": 2}
            PrintLine(add(1))
            """, "101"),
        ("函数读取未赋值的顶层变量", """
            func f():object { return zz }
            try { PrintLine(f()) } catch e { PrintLine(e.Message) }
            zz <- 5
            PrintLine(f())
            """, "名称 'zz' 未定义|5"),
        ("嵌套闭包各自保留捕获值", """
            func makeOuter(a:int):object {
                return (b:int) -> { return (c:int) -> { return a + b + c } }
            }
            mid <- makeOuter(10)
            first <- mid(20)
            second <- mid(30)
            PrintLine(first(1))
            PrintLine(second(1))
            PrintLine(first(2))
            """, "31|41|32"),
        ("方法内的嵌套闭包", """
            class Maker {
                public func make(a:int):object {
                    return (b:int) -> { return (c:int) -> { return a + b + c } }
                }
            }
            mid <- Maker().make(1)
            inner <- mid(2)
            PrintLine(inner(3))
            """, "6")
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
    public void 集合与函数值语义与动态形态一致(string name, bool typedLowering)
    {
        var (_, source, expected) = Cases.Single(candidate => candidate.Name == name);

        var output = TypedLoweringDifferential.WithTypedLowering(typedLowering,
            () => MigratedConformanceBridge.Il(source));

        Assert.Equal(expected, output.ReplaceLineEndings("\n").TrimEnd('\n').Replace('\n', '|'));
    }

    [Fact]
    public void 未逃逸的列表使用原生槽位而逃逸的列表仍加锁()
    {
        var local = Generate("""
            func f(n:int):int {
                xs:list <- {}
                xs.Add(n)
                return xs.Count
            }
            """);
        var escaped = Generate("""
            func f(n:int, sink:object):int {
                xs:list <- {}
                sink(xs)
                xs.Add(n)
                return xs.Count
            }
            """);

        var filledInFor = Generate("""
            func f():int {
                xs:list <- {}
                for i <- 0, i < 3, i <- i + 1 { xs.Add(i) }
                return xs.Count
            }
            """);

        Assert.Contains("IlFast.PrivateListAddValue(", local);
        Assert.Contains("IlFast.PrivateListAdd(", filledInFor);
        Assert.Contains("IlFast.ListAddValue(", escaped);
        Assert.DoesNotContain("PrivateListAdd", escaped);
    }

    [Fact]
    public void 顶层单次赋值的_lambda_直接调用()
    {
        var generated = Generate("""
            add <- (x:int) -> { return x + 1 }
            result:int <- add(1)
            """);

        Assert.Matches(@"__g_result = __dl_\d+_add\(1\);", generated);
        Assert.DoesNotContain("IlFast.Invoke(", generated);
        Assert.DoesNotContain("InvokeCallable(", generated);
    }

    /// <summary>待校验实参之后只有无副作用的实参时仍直接调用，否则退回函数值调用以保持求值顺序。</summary>
    [Theory]
    [InlineData("n", true)]
    [InlineData("2", true)]
    [InlineData("n + 1", false)]
    [InlineData("say()", false)]
    public void 顶层_lambda_直调不改变实参求值顺序(string second, bool direct)
    {
        var generated = Generate($$"""
            func say():int { return 1 }
            add <- (x:int, y:int) -> { return x + y }
            func f(o:object, n:int):object { return add(o, {{second}}) }
            """);

        if (direct) Assert.DoesNotContain("IlFast.Invoke(", generated);
        else Assert.Contains("IlFast.Invoke(", generated);
        Assert.Equal(direct, System.Text.RegularExpressions.Regex.IsMatch(generated, @"\? __dl_\d+_add\("));
    }

    /// <summary>
    /// 描述缓存若是实例字段，创建内层闭包的外层 lambda 会捕获模块实例，从而持有解释器。
    /// </summary>
    [Fact]
    public void 闭包描述缓存不引用模块实例()
    {
        var generated = Generate("""
            func makeOuter(a:int):object {
                return (b:int) -> { return (c:int) -> { return a + b + c } }
            }
            class Maker {
                public func make(a:int):object {
                    return (b:int) -> { return (c:int) -> { return a + b + c } }
                }
            }
            """);

        const string info = "global::Old8Lang.Runtime.IlSupport.IlCallableInfo?";
        Assert.Equal(4, Count(generated, "private static " + info + " __ci"));
        Assert.Equal(4, Count(generated, info));
        Assert.Equal(4, Count(generated, "IlCallable(__ci"));
        Assert.DoesNotContain("__module.__ci", generated);

        static int Count(string text, string value) => text.Split(value).Length - 1;
    }

    /// <summary>逃逸到其他线程的列表并发追加不得丢失元素。</summary>
    [Fact]
    public void 闭包共享的列表并发追加不丢元素()
    {
        const string source = """
            func run():int {
                xs:list <- {}
                worker <- () -> {
                    i:int <- 0
                    while i < 2000 {
                        xs.Add(i)
                        i <- i + 1
                    }
                    return 0
                }
                a <- Spawn(worker)
                b <- Spawn(worker)
                c <- Spawn(worker)
                a.Start()
                b.Start()
                c.Start()
                a.Join()
                b.Join()
                c.Join()
                return xs.Count()
            }
            PrintLine(run())
            """;

        Assert.Equal("6000", MigratedConformanceBridge.Il(source).Trim());
    }

    /// <summary>函数值写回宿主后类型、可调用性不变；改存其他值的变量按其当前值写回。</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void 顶层函数值写回宿主后仍可调用(bool typedLowering)
    {
        const string code = """
            add <- (x:int) -> { return x + 1 }
            replaced <- (x:int) -> { return x }
            replaced <- 5
            """;
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code, "export.old8");

        var generated = TypedLoweringDifferential.WithTypedLowering(typedLowering, () =>
        {
            var source = RoslynIlCompiler.GenerateSource(ast, "export.old8");
            Old8Lang.Compiler.Compiler.Compile(ast, "export.old8", interpreter)();
            return source;
        });

        var exported = Assert.IsType<NativeAnyLangValue>(interpreter.Manager.GetValue(new LangId("add")));
        var callable = Assert.IsType<IlCallable>(exported.GetValue());
        Assert.Equal(3, callable.Invoke([2], [], default));
        Assert.Equal(5, Assert.IsType<IntLangValue>(interpreter.Manager.GetValue(new LangId("replaced"))).Value);
        Assert.Equal(typedLowering, generated.Contains(".NativeAnyLangValue(__exported_", StringComparison.Ordinal));
    }

    /// <summary>固定数组解构改写顶层 lambda 后，调用必须使用新值。</summary>
    [Fact]
    public void P405ReassignedArray() => AssertReassignedLambda("RED-ARRAY", """
        add <- (x:int) -> { return x + 1 }
        replacement:object <- (x:int) -> { return x + 100 }
        other <- 0
        [add, other] <- [replacement, 5]
        PrintLine(add(1))
        """);

    /// <summary>对象解构经别名改写顶层 lambda 后，调用必须使用新值。</summary>
    [Fact]
    public void P405ReassignedObject() => AssertReassignedLambda("RED-OBJECT", """
        add <- (x:int) -> { return x + 1 }
        replacement:object <- (x:int) -> { return x + 100 }
        source <- {"x": replacement, "y": 5}
        {x: add, y: other} <- source
        PrintLine(add(1))
        """);

    /// <summary>
    /// 源码须让模块保持可直调，否则会掩盖漏判：替换值带 <c>object</c> 注解，因为无注解的 lambda 变量自身也是候选，
    /// 作为值出现时整个模块放弃直调；对象来源用字典，因为带字段的类同样会使扫描放弃。
    /// </summary>
    private static void AssertReassignedLambda(string label, string source)
    {
        // 两侧比较由本用例完成；附加差分会先行抛出，盖住下面的消息。
        TypedLoweringDifferential.SuppressForCurrentCase.Value = true;
        var off = Run(false);
        var on = Run(true);
        var message = $"{label} OFF={off} ON={on}";

        Assert.True(off == "101", message);
        Assert.True(on == "101", message);

        string Run(bool typedLowering) => TypedLoweringDifferential.WithTypedLowering(typedLowering,
            () => MigratedConformanceBridge.Il(source)).TrimEnd('\r', '\n');
    }

    private static string Generate(string source) =>
        RoslynIlCompiler.GenerateSource(new LangInterpreter().Build(source, "shape.old8"), "shape.old8");
}
