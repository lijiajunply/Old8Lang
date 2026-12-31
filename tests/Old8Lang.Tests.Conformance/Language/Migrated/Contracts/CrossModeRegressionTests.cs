namespace Old8Lang.Tests.Conformance.Language.Migrated.Contracts;

/// <summary>
/// 第 1 轮审核修复的定向回归：类型注解/提升、静态字段延迟初始化、
/// 控制流、异步生成器、算术边界、递归守卫与解析器边界。
/// </summary>
public class CrossModeRegressionTests
{
    [Fact]
    public void Issue5_UnionAliasListAndDoubleCoercion_MatchAcrossModes()
    {
        const string code = """
            type IntList <- list<int>
            func unionParam(xs:list<int> | list<string>) {
                xs[0] <- 3
                PrintLine(xs[0])
            }
            unionParam({1, 2})
            func aliasParam(xs:IntList) {
                try { xs.Add("bad") } catch e { PrintLine(e.ErrorCode) }
                try { xs[0] <- "bad" } catch e { PrintLine(e.ErrorCode) }
                try { xs <- "bad" } catch e { PrintLine(e.ErrorCode) }
                PrintLine(xs[0])
            }
            aliasParam({1, 2})
            func returnsList():list<int> { return {1, 2} }
            ys <- returnsList()
            try { ys.Add("bad") } catch e { PrintLine(e.ErrorCode) }
            func takesDouble(xs:list<double>) {
                PrintLine(typeof(xs[0]))
                PrintLine(xs[0] / 2)
            }
            takesDouble({1, 2})
            c <- {1, 2}
            d:list<double> <- c
            c[0] <- 9
            PrintLine(typeof(d[0]))
            PrintLine(d[0])
            PrintLine(typeof(c[0]))
            """;

        ContractTestHost.AssertAllModes(code, """
            3
            TYPE_ERROR
            TYPE_ERROR
            TYPE_ERROR
            1
            TYPE_ERROR
            Double
            0.5
            Double
            1
            Int
            """ + "\n");
    }

    [Fact]
    public void Issue9_DeferredStaticFieldsAndRetry_MatchAcrossModes()
    {
        const string code = """
            class EmptyStatic { static count: int }
            PrintLine(EmptyStatic.count)
            base <- 3
            class Holder {
                static simple <- base + 1
                static fn <- (x:int) -> x + base
                static dict <- {"k": base}
            }
            PrintLine(Holder.simple)
            f <- Holder.fn
            PrintLine(f(2))
            PrintLine(Holder.dict["k"])
            x <- 10
            class Chain {
                static a <- x + 1
                static b <- Chain.a + 2
            }
            PrintLine(Chain.a)
            PrintLine(Chain.b)
            class Base { static s <- base + 1 }
            class Child : Base { }
            PrintLine(Child.s)
            class State { static tried: bool <- false }
            func boom():int {
                if State.tried == false {
                    State.tried <- true
                    throw ValueError("first")
                }
                return 7
            }
            class C { static s <- boom() }
            try { PrintLine(C.s) } catch e { PrintLine("first:" + e.ErrorCode) }
            PrintLine(C.s)
            """;

        ContractTestHost.AssertAllModes(code, """
            null
            4
            5
            3
            11
            13
            4
            first:VALUE_ERROR
            7
            """ + "\n");
    }

    [Fact]
    public void Issue12_ClassMethodDeleteAndFinallyLoopControl_MatchAcrossModes()
    {
        const string code = """
            x <- 1
            class C {
                func drop():int {
                    del x
                    x <- 5
                    return x
                }
            }
            PrintLine(C().drop())
            func f():int {
                try { return 1 } finally { for i in [1,2] { break } }
            }
            func g():int {
                try { return 2 } finally { for i in [1,2] { continue } }
            }
            PrintLine(f())
            PrintLine(g())
            func gen() {
                try { yield 3 } finally { for i in [1,2,3] { if i == 2 { break } } }
            }
            for v in gen() { PrintLine(v) }
            async func agen() {
                try { yield 4 } finally { for i in [1,2,3] { if i == 2 { break } } }
            }
            async func main() {
                async for v in agen() { PrintLine(v) }
            }
            await main()
            """;

        ContractTestHost.AssertAllModes(code, "5\n1\n2\n3\n4\n");
    }

    [Fact]
    public void Issue14_DoubleFieldAndTypedListParameter_MatchAcrossModes()
    {
        const string code = """
            class P { public x:double <- 0.0 }
            p <- P()
            p.x <- 1
            p.x <- 2
            PrintLine(typeof(p.x))
            PrintLine(p.x / 2)
            func f():double {
                x:double <- 1
                return x / 2
            }
            PrintLine(f())
            func mutate(xs:list<int>) {
                try { xs[0] <- "bad" } catch e { PrintLine(e.ErrorCode) }
                try { xs.Add("bad") } catch e { PrintLine(e.ErrorCode) }
                PrintLine(xs[0])
            }
            mutate({1, 2})
            """;

        ContractTestHost.AssertAllModes(code, "Double\n1\n0.5\nTYPE_ERROR\nTYPE_ERROR\n1\n");
    }

    [Fact]
    public void Issue14_CrossModuleClassIdentityAndVisibility_AllModes()
    {
        var directory = Path.Combine(Path.GetTempPath(), "old8lang-review1-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllText(Path.Combine(directory, "modA.old8"), "class C { x:int <- 1 }\n");
            File.WriteAllText(Path.Combine(directory, "modB.old8"), "class C { y:int <- 2 }\n");
            const string code = """
                import { C as A } from "./modA.old8"
                import { C as B } from "./modB.old8"
                a <- A()
                b <- B()
                PrintLine(a is A)
                PrintLine(a is B)
                PrintLine(b is A)
                PrintLine(b is B)
                """;
            var mainPath = Path.Combine(directory, "main.old8");
            File.WriteAllText(mainPath, code);

            foreach (var mode in new[] { ExecutionMode.Vm, ExecutionMode.VmRoundTrip })
            {
                Assert.Equal("true\nfalse\nfalse\ntrue\n", MigratedConformanceBridge.Run(mode, code, mainPath));
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Issue15_ClassInstantiationRetryAndMixinInterfaces_MatchAcrossModes()
    {
        const string code = """
            interface I { func m() }
            class C : I { }
            try { C() } catch e { PrintLine(e.ErrorCode) }
            try { C() } catch e { PrintLine(e.ErrorCode) }
            class Base : I { }
            class Sub : Base { }
            try { Sub() } catch e { PrintLine(e.ErrorCode) }
            try { Sub() } catch e { PrintLine(e.ErrorCode) }
            interface J { func m() }
            mixin M1 { func m() { return 1 } }
            mixin M2 : M1 { }
            class OK : M2, J { }
            PrintLine("ok")
            """;

        ContractTestHost.AssertAllModes(code, "TYPE_ERROR\nTYPE_ERROR\nTYPE_ERROR\nTYPE_ERROR\nok\n");
    }

    [Fact]
    public void Issue16_GenericAsyncNestedPrivateAndStaticInit_MatchAcrossModes()
    {
        const string code = """
            class Box<T> {
                v:T
                func init(v:T) { this.v <- v }
                async func get():T { return this.v }
            }
            func make() {
                func gen() {
                    defer { PrintLine("defer") }
                    try {
                        yield 1
                        yield 2
                    } finally {
                        PrintLine("finally")
                    }
                }
                return gen
            }
            class Outer {
                private static func mk():int { return 4 }
                static x <- Outer.mk()
                class Inner {
                    private func secret():int { return 3 }
                    func call():int { return this.secret() }
                }
                func make():int {
                    i <- Inner()
                    return i.call()
                }
            }
            async func main() {
                b <- Box<int>(1)
                PrintLine(await b.get())
                g <- make()
                for v in g() { PrintLine(v); break }
                PrintLine(Outer.x)
                PrintLine(Outer().make())
            }
            await main()
            """;

        ContractTestHost.AssertAllModes(code, "1\n1\nfinally\ndefer\n4\n3\n");
    }

    [Fact]
    public void Issue16_AsyncGeneratorDeferAndClassAsyncGenerator_IlAndVm()
    {
        const string deferOnBreak = """
            async func gen() {
                defer { PrintLine("defer") }
                yield 1
                yield 2
            }
            async func main() {
                async for x in gen() {
                    PrintLine(x)
                    if x == 1 { break }
                }
            }
            await main()
            """;

        foreach (var output in new[]
                 {
                     ContractTestHost.RunIl(deferOnBreak),
                     ContractTestHost.RunVm(deferOnBreak),
                     ContractTestHost.RunVmRoundTrip(deferOnBreak)
                 })
        {
            Assert.Equal("1\ndefer\n", output);
        }

        const string classAsyncGenerator = """
            class C {
                async func gen() {
                    yield 1
                    yield 2
                }
            }
            async func main() {
                c <- C()
                async for x in c.gen() { PrintLine(x) }
            }
            await main()
            """;

        Assert.Equal("1\n2\n", ContractTestHost.RunIl(classAsyncGenerator));
        Assert.Equal("1\n2\n", ContractTestHost.RunVm(classAsyncGenerator));
        Assert.Equal("1\n2\n", ContractTestHost.RunVmRoundTrip(classAsyncGenerator));
    }

    [Fact]
    public void Issue20_ArithmeticBoundaries_MatchAcrossModes()
    {
        const string code = """
            try { PrintLine(0 ^ -1) } catch e { PrintLine("int:" + e.ErrorCode) }
            try { PrintLine(0.0 ^ -1) } catch e { PrintLine("dbl:" + e.ErrorCode) }
            PrintLine(10 ^ -20)
            PrintLine(2 ^ -1)
            PrintLine(1.0 / 1e-13)
            try { PrintLine(1.0 % 0.0) } catch e { PrintLine("mod:" + e.ErrorCode) }
            """;

        ContractTestHost.AssertAllModes(code, """
            int:ZERO_DIVISION_ERROR
            dbl:ZERO_DIVISION_ERROR
            1E-20
            0.5
            10000000000000
            mod:ZERO_DIVISION_ERROR
            """ + "\n");
    }

    [Fact]
    public void Issue20_UsingInsideGenerator_ReleasesResource_InterpreterAndVm()
    {
        const string code = """
            class R {
                public func dispose() {
                    PrintLine("dispose")
                }
            }
            func gen() {
                using r <- R() {
                    yield 1
                    yield 2
                }
            }
            for v in gen() { PrintLine("v:" + v.ToStr()) }
            """;

        Assert.Equal("v:1\nv:2\ndispose\n", ContractTestHost.RunInterpreter(code));
        Assert.Equal("v:1\nv:2\ndispose\n", ContractTestHost.RunVm(code));
        Assert.Equal("v:1\nv:2\ndispose\n", ContractTestHost.RunVmRoundTrip(code));
    }

    [Fact]
    public void Issue21_IlRecursiveFieldAndGeneratorReportRecursionError()
    {
        const string field = """
            class A { x <- A() }
            try { a <- A() } catch e { PrintLine(e.ErrorCode) }
            """;
        var fieldOutcome = MigratedConformanceBridge.RunOutcome(ExecutionMode.Il, field);
        Assert.Null(fieldOutcome.Error);
        Assert.Equal("RECURSION_ERROR\n", fieldOutcome.Output);

        const string generator = """
            func gen(n:int) {
                yield n
                for v in gen(n + 1) { yield v }
            }
            try {
                for v in gen(0) { }
            } catch e {
                PrintLine(e.ErrorCode)
            }
            """;
        var generatorOutcome = MigratedConformanceBridge.RunOutcome(ExecutionMode.Il, generator);
        Assert.Null(generatorOutcome.Error);
        Assert.EndsWith("RECURSION_ERROR\n", generatorOutcome.Output);

        const string asyncGenerator = """
            async func agen(n:int) {
                yield n
                async for v in agen(n + 1) { yield v }
            }
            async func main() {
                try {
                    async for v in agen(0) { }
                } catch e {
                    PrintLine(e.ErrorCode)
                }
            }
            await main()
            """;
        var asyncOutcome = MigratedConformanceBridge.RunOutcome(ExecutionMode.Il, asyncGenerator);
        Assert.Null(asyncOutcome.Error);
        Assert.EndsWith("RECURSION_ERROR\n", asyncOutcome.Output);
    }

    [Fact]
    public void Issue22_ParserBoundariesRejectInvalidDeclarations()
    {
        foreach (var code in new[]
                 {
                     """
                     class C {
                         p:int {
                             get { class D { } return 1 }
                         }
                     }
                     """,
                     "x <- async { class C { } }\n",
                     "class C<> { }\n",
                     "interface I<> { }\n"
                 })
        {
            Assert.ThrowsAny<Old8Lang.Error.Old8Exception>(() => ContractTestHost.ParseAst(code));
        }
    }

    [Fact]
    public void Issue22_TernarySafeIndexAndLocalFieldShadowing()
    {
        const string ternary = """
            arr <- [10, 20]
            flag <- true
            PrintLine(arr[flag? 0 : 1])
            """;
        ContractTestHost.AssertAllModes(ternary, "10\n");

        const string shadow = """
            class C {
                x:int <- 1
                func f():int {
                    x:int <- 42
                    return x
                }
                func bump() {
                    x++
                }
            }
            c <- C()
            PrintLine(c.f())
            PrintLine(c.x)
            c.bump()
            PrintLine(c.x)
            """;
        // 解释器把带注解的同名局部声明视为遮蔽字段；VM 目前把它写入字段，
        // 该既有跨模式差异已登记在 changes/Todo.md 观察项。
        Assert.Equal("42\n1\n2\n", ContractTestHost.RunInterpreter(shadow));
        Assert.Equal("42\n42\n43\n", ContractTestHost.RunVm(shadow));

        const string constrained = """
            type Age <- int where 0 <= value <= 150
            class C {
                x:Age <- 150
                func bump() {
                    x++
                }
            }
            c <- C()
            try { c.bump() } catch e { PrintLine(e.ErrorCode) }
            PrintLine(c.x)
            """;
        Assert.Equal("TYPE_ERROR\n150\n", ContractTestHost.RunInterpreter(constrained));
        Assert.Equal("TYPE_ERROR\n150\n", ContractTestHost.RunVm(constrained));

        const string constrainedOk = """
            type Age <- int where 0 <= value <= 150
            class C {
                x:Age <- 10
                func bump() {
                    x++
                }
            }
            c <- C()
            c.bump()
            PrintLine(c.x)
            """;
        Assert.Equal("11\n", ContractTestHost.RunInterpreter(constrainedOk));
        Assert.Equal("11\n", ContractTestHost.RunVm(constrainedOk));
    }

    [Fact]
    public void Issue23_ArgumentTypeRecoveryAndNamedDefaults_MatchAcrossModes()
    {
        const string code = """
            func need(x:int):int { return x }
            func run() {
                try { PrintLine(need("bad")) } catch e { PrintLine(e.ErrorCode) }
                PrintLine(need(5))
                a <- () -> need("bad2")
                try { PrintLine(a()) } catch e { PrintLine(e.ErrorCode) }
                PrintLine(need(6))
            }
            run()
            func hit(x:int <- 3, y:string <- "s"):string { return y + x.ToStr() }
            t <- Task.Run(() -> 1)
            PrintLine(await t)
            PrintLine(hit())
            """;

        ContractTestHost.AssertAllModes(code, "TYPE_ERROR\n5\nTYPE_ERROR\n6\n1\ns3\n");
    }
}
