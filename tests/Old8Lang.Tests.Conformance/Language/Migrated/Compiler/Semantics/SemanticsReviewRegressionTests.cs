using Old8Lang.Bytecode;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using Old8Lang.Runtime;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Semantics;

public class SemanticsReviewRegressionTests
{
    private static string Capture(Action action)
    {
        var originalOut = TestOutput.Out;
        using var writer = new StringWriter();
        TestOutput.SetOut(writer);
        try
        {
            action();
            return writer.ToString().Replace("\r\n", "\n");
        }
        finally
        {
            TestOutput.SetOut(originalOut);
        }
    }

    private static string RunInterpreter(string code) => Capture(() =>
    {
        var interpreter = new LangInterpreter();
        interpreter.Build(code).Run(interpreter.Manager);
    });

    private static string RunIl(string code)
    {
        var output = Capture(() =>
        {
            var interpreter = new LangInterpreter();
            Old8Lang.Compiler.Compiler.Compile(interpreter.Build(code), "stage2_review", interpreter)();
        });
        const string compileBanner = "[编译信息] 编译成功";
        var bannerIndex = output.IndexOf(compileBanner, StringComparison.Ordinal);
        return bannerIndex < 0 ? output : output[(bannerIndex + compileBanner.Length)..].TrimStart('\n', '\r', ' ');
    }

    private static string RunVm(string code) => Capture(() =>
    {
        var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
        new VM(bytecode).Execute();
    });

    private static void AssertAllModes(string code, string expected)
    {
        expected = expected.Replace("\r\n", "\n");
        if (!expected.EndsWith('\n'))
            expected += "\n";
        Assert.Equal(expected, RunInterpreter(code));
        Assert.Equal(expected, RunIl(code));
        Assert.Equal(expected, RunVm(code));
    }

    [Fact]
    public void Review_MissingPlainRequiredField_AndExplicitInitialSatisfiesRequired()
    {
        const string code = """
            class Missing {
                public required host:string
            }
            try { Missing(); PrintLine("bad") } catch (e) { PrintLine("missing=" + e.Type) }
            class Defaulted {
                public required host:string <- "default"
            }
            PrintLine(Defaulted().host)
            """;
        AssertAllModes(code, "missing=InvalidOperationError\ndefault\n");
    }

    [Fact]
    public void Review_RequiredPlainFieldDefaultPropertySetterArrowAndGenericInitializer()
    {
        const string code = """
            class Conf {
                public required host:string
                public required port:int { get; init; } <- 8080
                public v:int {
                    get => this._v
                    set => this._v <- value
                }
                private _v:int <- 1
            }
            c <- Conf() { host <- "h" }
            PrintLine(c.host + ":" + c.port.ToStr() + ":" + c.v.ToStr())
            c.v <- 9
            PrintLine(c.v.ToStr())
            class G<T> {
                public x:T <- 0
            }
            PrintLine(G<int>() { x <- 4 }.x.ToStr())
            """;
        AssertAllModes(code, "h:8080:1\n9\n4\n");
    }

    [Fact]
    public void Review_PrivateGetter_EmptyAndStandaloneInitializers()
    {
        const string emptyAndStandalone = """
            class E {}
            e1 <- (E() {})
            PrintLine("empty-ok")
            class A {
                public x:int <- 0
                public func init(v:int) { this.x <- v }
            }
            (a: A(2) { x <- 5 })
            PrintLine("standalone-ok")
            """;
        AssertAllModes(emptyAndStandalone, "empty-ok\nstandalone-ok\n");

        const string privateGetter = """
            class C {
                public x:int { private get; set; }
                public func init() { this.x <- 3 }
            }
            c <- C()
            try { PrintLine(c.x.ToStr()); PrintLine("read-ok") } catch (e) { PrintLine("read=" + e.Type) }
            c.x <- 4
            PrintLine("write-ok")
            """;
        const string expected = "read=AccessViolationError\nwrite-ok\n";
        Assert.Equal(expected, RunInterpreter(privateGetter));
        Assert.ThrowsAny<Exception>(() => RunIl(privateGetter));
        Assert.Equal(expected, RunVm(privateGetter));
    }

    [Fact]
    public void Review_TimestampTicksDivisionAndTodayOffsets()
    {
        const string code = """
            t <- DateTime.Parse("2024-01-01T00:00:00Z", "utc")
            PrintLine(t.UnixTimeMilliseconds.ToStr())
            PrintLine(t.ToUnixTimeMilliseconds().ToStr())
            PrintLine(TimeSpan.FromSeconds(300).Ticks.ToStr())
            try { x <- TimeSpan.FromSeconds(1) / 0; PrintLine("bad-div") } catch (e) { PrintLine("div=" + e.Type) }
            DateTime.SetClock("2024-06-15T02:00:00+08:00")
            PrintLine(DateTime.Today().ToStr())
            DateTime.SetClock("2024-06-15T23:30:00-05:00")
            PrintLine(DateTime.Today().ToStr())
            DateTime.ClearClock()
            """;
        try
        {
            AssertAllModes(code,
                "1704067200000\n1704067200000\n3000000000\ndiv=ZeroDivisionError\n" +
                "2024-06-15T00:00:00+08:00\n2024-06-15T00:00:00-05:00\n");
        }
        finally
        {
            RunInterpreter("DateTime.ClearClock()");
        }
    }

    [Fact]
    public void Review_FixedClock_FlowAcrossAsyncTask_AndClearFromErrorPath()
    {
        const string asyncCode = """
            DateTime.SetClock("2000-01-01T00:00:00+00:00")
            async func readClock() -> string {
                return DateTime.Now().ToStr()
            }
            func runAsync() {
                r <- await readClock()
                PrintLine("same=" + r)
            }
            try { runAsync() } catch (e) { PrintLine("err=" + e.Type) }
            DateTime.ClearClock()
            """;
        try
        {
            AssertAllModes(asyncCode, "same=2000-01-01T00:00:00+00:00\n");
        }
        finally
        {
            RunInterpreter("try { DateTime.SetClock(\"2000-01-01T00:00:00+00:00\"); throw ValueError(\"x\") } catch (e) { } DateTime.ClearClock()");
        }
        Assert.Equal("true\n", RunInterpreter("PrintLine((DateTime.Now().Year > 2000).ToStr())"));
    }

    [Fact]
    public void KeywordMigration_InitDualUse_GenericInitOnlyProperty_AndSameNameBindings()
    {
        const string initCode = """
            class G<T> {
                public x:T { get; init; }
                public func init(v:T) { this.x <- v }
            }
            PrintLine(G<int>(9).x.ToStr())
            class Base {
                public a:int <- 0
                public func init() { this.a <- 1 }
            }
            class Child extends Base {
                public b:int <- 0
                public func init() { this.b <- 2 }
            }
            ch <- Child()
            PrintLine(ch.a.ToStr() + "/" + ch.b.ToStr())
            init <- 42
            func init(v:int) -> int { return v + 1 }
            PrintLine(init.ToStr() + "/" + init(3).ToStr())
            class Coexist {
                public v:int { get; init; }
                public func init() { this.v <- 5 }
            }
            PrintLine(Coexist().v.ToStr())
            """;
        AssertAllModes(initCode, "9\n0/2\n42/4\n5\n");

        const string namesCode = """
            get <- 2
            set <- 3
            init <- 4
            dsl <- 5
            function <- 6
            func nameof(x) -> int { return x + 1 }
            func sum(get:int, set:int, init:int, dsl:int, function:int) -> int {
                return get + set + init + dsl + function
            }
            PrintLine(sum(1, 2, 3, 4, 5).ToStr() + "/" + nameof(99).ToStr())
            """;
        AssertAllModes(namesCode, "15/100\n");
    }

    [Fact]
    public void Review_RecordDefaultsNamedInitializersAndSelfConstruction_AllModes()
    {
        const string code = """
            record Config(host:string, port:int <- 8080) {}
            c <- Config("127.0.0.1")
            c2 <- Config(host: "localhost", port: 9090)
            c3 <- Config("h", port: 81)
            PrintLine(c.host + ":" + c.port.ToStr())
            PrintLine(c2.host + ":" + c2.port.ToStr())
            PrintLine(c3.host + ":" + c3.port.ToStr())
            record R(a:string, b:int <- 2) {
                public func twice() -> int { return Config("x", port: 9).port + this.b }
            }
            PrintLine(R("r").twice().ToStr())
            class S {
                public a:string
                public b:int
                public c:int
                public func init(a, b: 2, c: 3) {
                    this.a <- a
                    this.b <- b
                    this.c <- c
                }
            }
            s1 <- S("x")
            s2 <- S(a: "y", c: 9)
            PrintLine(s1.a + ":" + s1.b.ToStr() + ":" + s1.c.ToStr())
            PrintLine(s2.a + ":" + s2.b.ToStr() + ":" + s2.c.ToStr())
            class O {
                public x:int <- 1
                public func init(x: 5) { this.x <- x }
            }
            PrintLine(O().x.ToStr())
            PrintLine(O(x: 7).x.ToStr())
            """;

        AssertAllModes(code,
            "127.0.0.1:8080\nlocalhost:9090\nh:81\n11\nx:2:3\ny:2:9\n5\n7\n");
    }

    [Fact]
    public void Review_InitNamedArgumentErrors_RejectInAllModes()
    {
        static void AssertArgumentErrorAllModes(string code)
        {
            Assert.Throws<ArgumentError>(() => RunInterpreter(code));
            Assert.Throws<ArgumentError>(() => RunIl(code));
            Assert.Throws<ArgumentError>(() => RunVm(code));
        }

        AssertArgumentErrorAllModes("""
            record Config(host:string) {}
            c <- Config(host: "h", port: 1)
            """);
        AssertArgumentErrorAllModes("""
            record Config(host:string) {}
            c <- Config(host: "a", host: "b")
            """);
        AssertArgumentErrorAllModes("""
            record Config(host:string) {}
            c <- Config()
            """);
        AssertArgumentErrorAllModes("""
            class S {
                public a:int
                public b:int
                public func init(a, b) { this.a <- a; this.b <- b }
            }
            s <- S(1, a: 2)
            """);
        AssertArgumentErrorAllModes("""
            class S {
                public a:int
                public func init(a) { this.a <- a }
            }
            s <- S(unknown: 2)
            """);
    }

    [Fact]
    public void Review_WrongSelfArgumentCount_RejectsInAllModesWithoutSwallowingIlError()
    {
        const string code = """
            class Self {
                public name:string
                public func init(name) { this.name <- name }
                public func make() {
                    return Self(1, 2, 3)
                }
            }
            s <- Self("a")
            PrintLine(s.make().ToStr())
            """;

        Assert.Throws<ArgumentError>(() => RunInterpreter(code));
        var ilError = Assert.ThrowsAny<Old8Exception>(() => RunIl(code));
        Assert.IsType<ArgumentError>(ilError);
        Assert.Contains("期望最多 1 个参数", ilError.Message);
        Assert.Throws<ArgumentError>(() => RunVm(code));
    }

    [Fact]
    public void Review_InitOnlyGuard_TypedLeakRejectsDirectWriteAndMethodMutation_AllModes()
    {
        const string code = """
            leaked:Leak? <- null
            class Leak {
                public y:int { get; init; }
                public func init() { this.y <- 1; leaked <- this; throw ValueError("boom") }
                public func mutate(v:int) { this.y <- v }
            }
            try { Leak() } catch (e) { PrintLine("ctor=" + e.Type) }
            try { leaked.y <- 2; PrintLine("write-ok") } catch (e) { PrintLine("write=" + e.Type) }
            try { leaked.mutate(2); PrintLine("mutate-ok") } catch (e) { PrintLine("mutate=" + e.Type) }
            PrintLine(leaked.y.ToStr())
            """;

        AssertAllModes(code,
            "ctor=ValueError\nwrite=InvalidOperationError\nmutate=InvalidOperationError\n1\n");
    }

    [Fact]
    public void Review_InitOnlyGuard_InitializerThrowRejectsTypedLeak_AllModes()
    {
        const string code = """
            func failInt() -> int { throw ValueError("initfail") }
            initLeaked:InitLeak? <- null
            class InitLeak {
                public y:int { get; init; }
                public func init() { this.y <- 3; initLeaked <- this }
                public func mutate(v:int) { this.y <- v }
            }
            try { x1 <- InitLeak() { y <- failInt() } } catch (e) { PrintLine("initthrow=" + e.Type) }
            try { initLeaked.y <- 4; PrintLine("write-ok") } catch (e) { PrintLine("write=" + e.Type) }
            try { initLeaked.mutate(4); PrintLine("mutate-ok") } catch (e) { PrintLine("mutate=" + e.Type) }
            PrintLine(initLeaked.y.ToStr())
            """;

        AssertAllModes(code,
            "initthrow=ValueError\nwrite=InvalidOperationError\nmutate=InvalidOperationError\n3\n");

        const string setterThrow = """
            setLeaked:SetLeak? <- null
            class SetLeak {
                public trigger:int {
                    get { return 0 }
                    set { throw ValueError("setter") }
                }
                public y:int { get; init; }
                public func init() { this.y <- 5; setLeaked <- this }
                public func mutate(v:int) { this.y <- v }
            }
            try { x <- SetLeak() { trigger <- 1 }; PrintLine("setter-ok") }
            catch (e) { PrintLine("setterthrow=" + e.Type) }
            try { setLeaked.y <- 6; PrintLine("write-ok") } catch (e) { PrintLine("write=" + e.Type) }
            try { setLeaked.mutate(6); PrintLine("mutate-ok") } catch (e) { PrintLine("mutate=" + e.Type) }
            PrintLine(setLeaked.y.ToStr())
            """;
        AssertAllModes(setterThrow,
            "setterthrow=ValueError\nwrite=InvalidOperationError\nmutate=InvalidOperationError\n5\n");
    }

    [Fact]
    public void Review_InitOnlyGuard_GenericConstructorAndInitializerThrowRejectTypedLeak_AllModes()
    {
        const string code = """
            func failInt() -> int { throw ValueError("initfail") }
            gleaked:GBox<int>? <- null
            class GBox<T> {
                public y:int { get; init; }
                public func init(v:int) { this.y <- v; gleaked <- this; throw ValueError("g") }
                public func mutate(v:int) { this.y <- v }
            }
            try { GBox<int>(1) } catch (e) { PrintLine("gctor=" + e.Type) }
            try { gleaked.y <- 5; PrintLine("gwrite-ok") } catch (e) { PrintLine("gwrite=" + e.Type) }
            try { gleaked.mutate(5); PrintLine("gmutate-ok") } catch (e) { PrintLine("gmutate=" + e.Type) }
            PrintLine(gleaked.y.ToStr())
            ginit:GInit<int>? <- null
            class GInit<T> {
                public y:int { get; init; }
                public func init() { this.y <- 6; ginit <- this }
                public func mutate(v:int) { this.y <- v }
            }
            try { x2 <- GInit<int>() { y <- failInt() } } catch (e) { PrintLine("ginitthrow=" + e.Type) }
            try { ginit.y <- 7; PrintLine("ginitwrite-ok") } catch (e) { PrintLine("ginitwrite=" + e.Type) }
            try { ginit.mutate(7); PrintLine("ginitmutate-ok") } catch (e) { PrintLine("ginitmutate=" + e.Type) }
            PrintLine(ginit.y.ToStr())
            """;

        AssertAllModes(code,
            "gctor=ValueError\ngwrite=InvalidOperationError\ngmutate=InvalidOperationError\n1\n" +
            "ginitthrow=ValueError\nginitwrite=InvalidOperationError\nginitmutate=InvalidOperationError\n6\n");
    }

    [Fact]
    public void Review_InitOnlyGuard_SpreadRecordAndNestedLifecycle_AllModes()
    {
        const string spread = """
            sleaked:SLeak? <- null
            class SLeak {
                public y:int { get; init; }
                public func init(a:int, b:int) { this.y <- a + b; sleaked <- this; throw ValueError("s") }
                public func mutate(v:int) { this.y <- v }
            }
            xs <- [1, 2]
            try { SLeak(...xs) } catch (e) { PrintLine("sctor=" + e.Type) }
            try { sleaked.y <- 8; PrintLine("swrite-ok") } catch (e) { PrintLine("swrite=" + e.Type) }
            try { sleaked.mutate(8); PrintLine("smutate-ok") } catch (e) { PrintLine("smutate=" + e.Type) }
            PrintLine(sleaked.y.ToStr())
            """;
        AssertAllModes(spread,
            "sctor=ValueError\nswrite=InvalidOperationError\nsmutate=InvalidOperationError\n3\n");

        const string nested = """
            func failInt() -> int { throw ValueError("initfail") }
            oleaked:Outer? <- null
            ileaked:Inner? <- null
            class Inner {
                public v:int { get; init; }
                public func init() { this.v <- 11; ileaked <- this }
                public func mutate(v:int) { this.v <- v }
            }
            class Outer {
                public tag:int { get; init; } <- 1
                public child:Inner? <- null
                public func init() { oleaked <- this; this.child <- Inner() }
                public func mutate(v:int) { this.tag <- v }
            }
            try { x3 <- Outer() { tag <- failInt() } } catch (e) { PrintLine("outer=" + e.Type) }
            try { oleaked.tag <- 2; PrintLine("outerwrite-ok") } catch (e) { PrintLine("outerwrite=" + e.Type) }
            try { oleaked.mutate(2); PrintLine("outermutate-ok") } catch (e) { PrintLine("outermutate=" + e.Type) }
            try { ileaked.v <- 12; PrintLine("innerwrite-ok") } catch (e) { PrintLine("innerwrite=" + e.Type) }
            try { ileaked.mutate(12); PrintLine("innermutate-ok") } catch (e) { PrintLine("innermutate=" + e.Type) }
            PrintLine(oleaked.tag.ToStr() + ":" + ileaked.v.ToStr())
            """;
        AssertAllModes(nested,
            "outer=ValueError\nouterwrite=InvalidOperationError\noutermutate=InvalidOperationError\n" +
            "innerwrite=InvalidOperationError\ninnermutate=InvalidOperationError\n1:11\n");

        const string nestedConstructorFailure = """
            nestedLeaked:NOuter? <- null
            nestedInner:NInner? <- null
            class NInner {
                public v:int { get; init; }
                public func init() { this.v <- 7; nestedInner <- this; throw ValueError("inner") }
                public func mutate(v:int) { this.v <- v }
            }
            class NOuter {
                public tag:int { get; init; } <- 1
                public child:NInner? <- null
                public func init() { nestedLeaked <- this; this.child <- NInner() }
                public func mutate(v:int) { this.tag <- v }
            }
            try { NOuter() } catch (e) { PrintLine("nestctor=" + e.Type) }
            try { nestedLeaked.tag <- 2; PrintLine("nouterwrite-ok") } catch (e) { PrintLine("nouterwrite=" + e.Type) }
            try { nestedLeaked.mutate(2); PrintLine("noutersmutate-ok") } catch (e) { PrintLine("noutersmutate=" + e.Type) }
            try { nestedInner.v <- 8; PrintLine("ninnerwrite-ok") } catch (e) { PrintLine("ninnerwrite=" + e.Type) }
            try { nestedInner.mutate(8); PrintLine("ninnersmutate-ok") } catch (e) { PrintLine("ninnersmutate=" + e.Type) }
            PrintLine(nestedLeaked.tag.ToStr() + ":" + nestedInner.v.ToStr())
            """;
        AssertAllModes(nestedConstructorFailure,
            "nestctor=ValueError\nnouterwrite=InvalidOperationError\nnoutersmutate=InvalidOperationError\n" +
            "ninnerwrite=InvalidOperationError\nninnersmutate=InvalidOperationError\n1:7\n");

        const string record = """
            record Rec(x:int <- 9) {}
            r <- Rec()
            PrintLine("rec=" + r.x.ToStr())
            r2 <- Rec(10)
            PrintLine("rec2=" + r2.x.ToStr())
            """;
        AssertAllModes(record, "rec=9\nrec2=10\n");
    }

    [Fact]
    public void Review_InitOnlyGuard_UsesConstructionLifecycleAndCleansFailedLeak()
    {
        const string code = """
            class Box {
                public x:int { get; init; }
                public func init(v:int) { this.x <- v }
            }
            b <- Box(1)
            func init(target) { target.x <- 999 }
            try { init(b); PrintLine("top-ok") } catch (e) { PrintLine("top=" + e.Type) }
            try { b.init(7); PrintLine("explicit-ok") } catch (e) { PrintLine("explicit=" + e.Type) }
            PrintLine(b.x.ToStr())
            leaked <- null
            class Leak {
                public y:int { get; init; }
                public func init() { this.y <- 1; leaked <- this; throw ValueError("boom") }
            }
            try { Leak() } catch (e) { PrintLine("ctor=" + e.Type) }
            try { leaked.y <- 2; PrintLine("leak-write-ok") } catch (e) { PrintLine("leak-write=" + e.Type) }
            PrintLine(leaked.y.ToStr())
            """;

        AssertAllModes(code,
            "top=InvalidOperationError\nexplicit=InvalidOperationError\n1\nctor=ValueError\n" +
            "leak-write=InvalidOperationError\n1\n");
    }

    [Fact]
    public void Review_InheritedRequired_BaseInitSuperAndInitializers_AllModes()
    {
        const string code = """
            class Base {
                public required host:string
                public func init() { this.host <- "base" }
            }
            class Child extends Base {
                public func init() { super.init() }
            }
            PrintLine(Child().host)
            class Base2 {
                public required host:string
                public func init() {}
            }
            class Child2 extends Base2 {
                public func init() { super.init() }
            }
            try { Child2(); PrintLine("bad") } catch (e) { PrintLine("inherit=" + e.Type) }
            PrintLine(Child2() { host <- "h" }.host)
            class Base3 {
                public required host:string
            }
            class Child3 extends Base3 {
                public func init() {}
            }
            try { Child3(); PrintLine("bad") } catch (e) { PrintLine("inherited=" + e.Type) }
            PrintLine(Child3() { host <- "x" }.host)
            class Untyped {
                public required item
            }
            try { Untyped(); PrintLine("bad-untyped") } catch (e) { PrintLine("untyped=" + e.Type) }
            PrintLine(Untyped() { item <- 3 }.item.ToStr())
            class UntypedDefault {
                public required item <- 4
            }
            PrintLine(UntypedDefault().item.ToStr())
            class Base4 {
                public required host:string
                public func init() { this.host <- "auto" }
            }
            class Child4 extends Base4 {}
            PrintLine(Child4().host)
            class Base5 {
                public required host:string
                public func init() {}
            }
            class Child5 extends Base5 {}
            try { Child5(); PrintLine("bad-noinit") } catch (e) { PrintLine("noinit=" + e.Type) }
            PrintLine(Child5() { host <- "i" }.host)
            """;

        AssertAllModes(code,
            "base\ninherit=InvalidOperationError\nh\ninherited=InvalidOperationError\nx\n" +
            "untyped=InvalidOperationError\n3\n4\nauto\nnoinit=InvalidOperationError\ni\n");
    }

    [Fact]
    public void Review_UserDefinedNameOf_LocalParameterOmittedAndScope_AllModes()
    {
        const string localAndParameter = """
            func runLocal() -> int {
                nameof <- (x:int) -> x + 1
                return nameof(7)
            }
            PrintLine("local=" + runLocal().ToStr())
            func apply(nameof) -> int {
                return nameof(7)
            }
            PrintLine("param=" + apply((x:int) -> x + 2).ToStr())
            func scopeCheck() -> string {
                nameof <- (x:int) -> x + 1
                return nameof(3).ToStr()
            }
            PrintLine("scope=" + scopeCheck())
            v <- 9
            PrintLine("builtin=" + nameof(v))
            """;
        AssertAllModes(localAndParameter, "local=8\nparam=9\nscope=4\nbuiltin=v\n");

        const string localOmitted = """
            func localOmitted() -> int {
                nameof(x) { return x + 5 }
                return nameof(1)
            }
            PrintLine("lomitted=" + localOmitted().ToStr())
            v <- 9
            PrintLine("builtin=" + nameof(v))
            """;
        AssertAllModes(localOmitted, "lomitted=6\nbuiltin=v\n");

        const string topLevelOmitted = """
            nameof(x) { return x + 10 }
            PrintLine("omitted=" + nameof(7).ToStr())
            """;
        AssertAllModes(topLevelOmitted, "omitted=17\n");
    }

    [Fact]
    public void Review_ClassMethodNamedNameOf_KeepsTopLevelBuiltinAndMethodBinding_AllModes()
    {
        const string code = """
            class C {
                public func nameof(x:int):int -> x + 1
            }
            v <- 7
            PrintLine(C().nameof(3).ToStr())
            PrintLine(nameof(v))
            """;

        AssertAllModes(code, "4\nv\n");
    }

    [Fact]
    public void DuplicateNamedTuple_LastWins_AcrossModes()
    {
        const string code = """
            t <- (a: 1, a: 2)
            PrintLine(t.a.ToStr())
            """;
        AssertAllModes(code, "2\n");
    }
}
