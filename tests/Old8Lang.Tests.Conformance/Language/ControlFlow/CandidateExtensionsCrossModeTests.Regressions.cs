using Old8Lang.Error;
using Old8Lang.Tests.Conformance.Infrastructure;

namespace Old8Lang.Tests.Conformance.Language.ControlFlow;

/// <summary>第四轮审查回归：类型身份、约束写入、控制流清理与作用域恢复。</summary>
public partial class CandidateExtensionsCrossModeTests
{
    [Fact]
    public void Regression_ParenthesizedFunctionTypes() => AssertAllThreeModesOutput("""
        func adder(a:int):((int) -> int) -> (b:int):int -> a + b
        func apply(f:((int) -> int), n:int):int -> f(n)
        g:((int) -> int) <- (x:int):int -> x * 2
        func maybe(f:((int) -> int)?):string -> f == null ? "none" : "some"
        PrintLine(adder(1)(2).ToStr() + ":" + apply(g, 4).ToStr() + ":" + maybe(null) + ":" + maybe(g))
        try {
            apply((x:string):string -> x, 1)
            PrintLine("accepted")
        } catch e:TypeError { PrintLine("rejected") }
        """, "3:8:none:some\nrejected");

    [Fact]
    public void Regression_FunctionTypesInsideGenericArguments() => AssertAllThreeModesOutput("""
        type L<T> <- list<T>
        type Fn<A, B> <- (A) -> B
        type Reg <- dict<string, (int) -> int>
        func run(xs:L<(int) -> int>):int -> xs[0](4)
        func run2(xs:list<Fn<int, int>>):int -> xs[0](5)
        func run3(m:Reg):int {
          f <- m["a"]
          return f(6) }
        func run4(f:Fn<Fn<int, int>, int>):int -> f((x:int):int -> x * 10)
        func run5(m:dict<(int) -> int, string>):int -> m.Count()
        func twice(g:(int) -> int):int { return g(2) }
        inc <- (x:int):int -> x + 1
        PrintLine(run({inc}))
        PrintLine(run2({inc}))
        PrintLine(run3({"a": inc}))
        PrintLine(run4(twice))
        try {
          run({(x:string):string -> x})
          PrintLine("accepted")
        } catch e:TypeError { PrintLine("rejected") }
        try {
          run3({"a": 5})
          PrintLine("accepted")
        } catch e:TypeError { PrintLine("rejected") }
        """, "5\n6\n7\n20\nrejected\nrejected");

    [Fact]
    public void Regression_GenericExtensionReturnAnnotation() => AssertAllThreeModesOutput("""
        extension list<T> {
            func firstOr(fallback:T):T {
                if this.Count() == 0 { return fallback }
                return this[0]
            }
        }
        PrintLine({1, 2}.firstOr(9))
        PrintLine({"a"}.firstOr("z"))
        """, "1\na");

    [Fact]
    public void Regression_ComptimeNegativeIntegerKeepsIntType() => AssertAllThreeModesOutput("""
        func neg(n:int):int -> -n
        a:int <- comptime -1
        PrintLine(typeof(a))
        PrintLine(comptime neg(3))
        PrintLine(comptime -7 % 3)
        PrintLine(typeof(comptime -1.5))
        """, "Int\n-3\n-1\nDouble");

    [Fact]
    [Trait("Category", "PerformanceSmoke")]
    public void Regression_ComptimeInLoopDoesNotRebuildFingerprint()
    {
        var functions = string.Join('\n', Enumerable.Range(1, 200)
            .Select(index => $"func f{index}(x:int):int -> x * {index} + {index} * 2 - x"));
        var interpreter = new Old8Lang.Interpreter.LangInterpreter();
        var program = interpreter.Build(functions + """

            total <- 0
            for i in [1~2000] { total <- total + comptime f3(4) }
            """);
        var before = GC.GetAllocatedBytesForCurrentThread();
        program.Run(interpreter.Manager);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        // 每轮重建 200 个函数的指纹约分配数百 MB；命中缓存时远低于此阈值。
        Assert.True(allocated < 50_000_000, $"comptime 循环分配 {allocated} 字节");
    }

    [Fact]
    public void Regression_RecordUpdateChecksAliasConstraints() => AssertAllThreeModesOutput("""
        type Age <- int where 0 <= value <= 150
        distinct UserId <- int
        record User(age:Age, id:UserId) {}
        ada <- User(20, UserId(1))
        rejected <- 0
        try { x <- ada with { age <- -5 } } catch e { rejected <- rejected + 1 }
        try { x <- ada with { age <- "s" } } catch e { rejected <- rejected + 1 }
        try { x <- ada with { id <- 5 } } catch e { rejected <- rejected + 1 }
        ok <- ada with { age <- 21, id <- UserId(2) }
        PrintLine(rejected.ToStr() + ":" + ada.age.ToStr() + ":" + ok.age.ToStr() + ":" + ok.id.Value.ToStr())
        """, "3:20:21:2");

    [Fact]
    public void Regression_RefinedFieldDynamicWrites() => AssertAllThreeModesOutput("""
        type Age <- int where 0 <= value <= 150
        type Square <- int where value * value >= 0
        class Holder { public age:Age <- 1 }
        class Box<T> { public v:T }
        func setAge(target) { target.age <- 999 }
        func square(x:Square):int -> x
        h <- Holder()
        b <- Box<Age>()
        rejected <- 0
        try { h.age +<- 999 } catch e:TypeError { rejected <- rejected + 1 }
        try { setAge(h) } catch e:TypeError { rejected <- rejected + 1 }
        try { g <- Holder() { age <- 999 } } catch e:TypeError { rejected <- rejected + 1 }
        try { b.v <- 999 } catch e:TypeError { rejected <- rejected + 1 }
        try { square(100000) } catch e:TypeError { rejected <- rejected + 1 }
        h.age +<- 5
        PrintLine(rejected.ToStr() + ":" + h.age.ToStr())
        """, "5:6");

    [Fact]
    public void Regression_ResultPropagationErrorTypes()
    {
        AssertAllThreeModesOutput("""
            class Failure {
                public code:int
                public func init(code:int) { this.code <- code }
            }
            func custom():Result<int, Failure> { return Result<int, Failure>.Err(Failure(4)) }
            func viaCustom():Result<bool, Failure> {
                v <- custom()?
                return Result<bool, Failure>.Ok(true)
            }
            func items():Result<int, list<int>> { return Result<int, list<int>>.Err({1}) }
            func viaItems():Result<bool, list<int>> {
                v <- items()?
                return Result<bool, list<int>>.Ok(true)
            }
            func mapped():Result<int, dict<string,int>> { return Result<int, dict<string,int>>.Err({"a": 1}) }
            func viaMapped():Result<bool, dict<string, int>> {
                v <- mapped()?
                return Result<bool, dict<string, int>>.Ok(true)
            }
            PrintLine(switch viaCustom() { case Result.Err(e) -> e.code default -> 0 })
            PrintLine(viaItems())
            PrintLine(viaMapped())
            """, "4\nResult.Err([1])\nResult.Err({\"a\": 1})");
        AssertAllThreeModesReject<TypeError>("""
            func items():Result<int, list<string>> { return Result<int, list<string>>.Err({"q"}) }
            func viaItems():Result<bool, list<int>> {
                v <- items()?
                return Result<bool, list<int>>.Ok(true)
            }
            viaItems()
            """);
    }

    [Fact]
    public void Regression_NestedGenericAliasUsage()
    {
        AssertAllThreeModesOutput("""
            type L<T> <- list<T>
            type Table<K, V> <- dict<K, L<V>>
            func size(x:L<L<int>>):int -> x.Count()
            func rows(x:Table<string, L<int>>):int -> x["a"].Count()
            PrintLine(size({{1, 2}, {3}}).ToStr() + ":" + rows({"a": {{1}, {2}, {3}}}).ToStr())
            """, "2:3");
        AssertAllThreeModesReject<ContractDeclarationError>("""
            type A <- list<B>
            type B <- list<A>
            """);
    }

    [Fact]
    public void Regression_AliasIsAndTypePattern() => AssertAllThreeModesOutput("""
        type UserId <- int
        type State <- "a" | "b"
        type Age <- int where value > 0
        distinct Order <- int
        o <- Order(1)
        PrintLine((3 is UserId).ToStr() + ("s" is UserId).ToStr() + ("a" is State).ToStr() + ("z" is State).ToStr())
        PrintLine((3 is Age).ToStr() + (-3 is Age).ToStr() + (o is Order).ToStr() + (o is int).ToStr() + (1 is not Order).ToStr())
        func kind(x):string {
            return switch x {
                case n:Age -> "age"
                case n:Order -> "order"
                case n:State -> "state"
                default -> "other"
            }
        }
        PrintLine(kind(5) + kind(-5) + kind(o) + kind("a"))
        """, "truefalsetruefalse\ntruefalsetruefalsetrue\nageotherorderstate");

    [Fact]
    public void Regression_GenericDefaultAnnotationAndConstraints()
    {
        AssertAllThreeModesOutput("""
            class Pair<K, V <- string> {
                public k:K
                public v:V
            }
            class Nest<A, B <- list<A>> { public b:B }
            func take(x:Pair<int>):string -> "ok"
            func full(x:Pair<int, string>):string -> "full"
            PrintLine(take(Pair<int>()) + take(Pair<int, string>()) + full(Pair<int>()))
            n <- Nest<int>()
            try {
                n.b <- ["x"]
                PrintLine("accepted")
            } catch e:TypeError { PrintLine("rejected") }
            n.b <- {1}
            PrintLine(n.b)
            """, "okokfull\nrejected\n[1]");

        const string invalidDefault = """
            interface Shape { func area():int }
            class Holder<T <- string> where T : Shape { public v:T }
            h <- Holder()
            """;
        Assert.ThrowsAny<TypeError>(() => RunInterpreterOnly(invalidDefault));
        Assert.ThrowsAny<TypeError>(() => RunIlOnly(invalidDefault));
        // VM 在编译特化时以 ArgumentException 报告既有约束错误。
        Assert.Throws<ArgumentException>(() => RunVmOnly(invalidDefault));
    }

    [Fact]
    public void Regression_BreakThroughFinallyWithInnerJump() => AssertAllThreeModesOutput("""
        func run(flag:bool):int {
            rounds <- 0
            for i in [1, 2, 3] {
                try {
                    rounds <- rounds + 1
                    break
                } finally {
                    try { rounds <- rounds + 10 } catch e { rounds <- -1 }
                }
            }
            for i in [1, 2, 3] {
                try { break } finally {
                    if flag { rounds <- rounds + 100 } else { rounds <- rounds + 1000 }
                }
            }
            return rounds
        }
        func overridden():int {
            count <- 0
            while count < 3 {
                count <- count + 1
                try { break } finally { if count < 2 { continue } }
            }
            return count
        }
        PrintLine(run(true).ToStr() + ":" + run(false).ToStr() + ":" + overridden().ToStr())
        """, "111:1011:2");

    [Fact]
    public void Regression_AwaitUsingBreakDisposesOnce() => AssertAllThreeModesOutput("""
        disposed <- 0
        async func release():int {
            disposed <- disposed + 1
            return 0
        }
        class Resource { public func DisposeAsync():any { return release() } }
        async func main():int {
            rounds <- 0
            for i in [1, 2, 3] {
                await using r <- Resource() {
                    rounds <- rounds + 1
                    if i == 1 { continue }
                    break
                }
            }
            return rounds
        }
        PrintLine((await main()).ToStr() + ":" + disposed.ToStr())
        """, "2:2");

    [Fact]
    public void Regression_AsyncScopeRestoresOuterScope() => AssertAllThreeModesOutput("""
        async func after(n:int):int {
            await Task.Delay(30)
            return n
        }
        finished <- 0
        async func mark():int {
            await Task.Delay(30)
            finished <- finished + 1
            return 0
        }
        async func main():int {
            total <- 0
            try { async scope { throw "body" } } catch e { total <- 1 }
            async scope {
                a <- after(10)
                total <- total + await a
            }
            for i in [1, 2] {
                async scope {
                    b <- after(100)
                    if i == 1 { continue }
                    total <- total + await b
                }
            }
            async scope {
                async scope { mark() }
                mark()
            }
            return total + finished * 1000
        }
        PrintLine(await main())
        """, "2111");

    [Fact]
    public void Regression_RefinedStaticFieldAndPropertyWrites() => AssertAllThreeModesOutput("""
        type Age <- int where 0 <= value <= 150
        class H {
          public static s:Age <- 3
          public prop:Age { get; set; } <- 5
          public static func put(n:int):int {
            H.s <- n
            return H.s } }
        h <- H()
        try { H.s <- 999
        PrintLine("bad") } catch e:TypeError { PrintLine("ok1") }
        try { H.put(999)
        PrintLine("bad") } catch e:TypeError { PrintLine("ok2") }
        try { h.prop <- 999
        PrintLine("bad") } catch e:TypeError { PrintLine("ok3") }
        try { H.s +<- 999
        PrintLine("bad") } catch e:TypeError { PrintLine("ok4") }
        H.s <- 7
        h.prop <- 8
        PrintLine(H.s + h.prop)
        """, "ok1\nok2\nok3\nok4\n15");

    [Fact]
    public void Regression_AsyncScopeVariablesStayInsideBlock()
    {
        AssertAllThreeModesOutput("""
            async func main():int {
                kept <- 5
                async scope {
                    kept <- 6
                    local:int <- 2
                }
                local <- "text"
                PrintLine(local)
                return kept
            }
            PrintLine(await main())
            """, "text\n6");

        const string leaked = """
            async func main():int {
                async scope { local <- 1 }
                return local
            }
            PrintLine(await main())
            """;
        Assert.ThrowsAny<NameError>(() => RunInterpreterOnly(leaked));
        // IL 在编译期报告未声明变量，与 if 块一致。
        Assert.Throws<CompilerException>(() => RunIlOnly(leaked));
        Assert.ThrowsAny<NameError>(() => RunVmOnly(leaked));
    }

    [Fact]
    public void Regression_ModuleAliasesKeepConstraintsOutsideModule()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "o8-candidate-regress-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            File.WriteAllText(Path.Combine(tempDir, "lib.old8"), """
                type Age <- int where 0 <= value <= 150
                distinct UserId <- int
                record Person(age:Age, id:UserId) {}
                class Box<T> { public v:T }
                func makeId():UserId -> UserId(1)
                func isAge(x):bool -> x is Age
                func kind(x):string {
                    return switch x {
                        case n:Age -> "age"
                        case n:UserId -> "id"
                        default -> "other"
                    }
                }
                func box(n):int {
                    b <- Box<Age>()
                    b.v <- n
                    return b.v
                }
                """);
            const string main = """
                import { Person, makeId, isAge, kind, box } from "./lib.old8"
                p <- Person(3, makeId())
                PrintLine(isAge(5).ToStr() + isAge(500).ToStr() + kind(5) + kind(makeId()) + kind(900))
                try {
                    q <- p with { age <- 999 }
                    PrintLine("accepted")
                } catch e { PrintLine("with rejected") }
                try { PrintLine(box(999)) } catch e { PrintLine("box rejected") }
                PrintLine((p with { age <- 9 }).age + box(8))
                """;
            const string expected = "truefalseageidother\nwith rejected\nbox rejected\n17";
            var mainPath = Path.Combine(tempDir, "main.old8");
            Assert.Equal(expected, NormalizeBridge(MigratedConformanceBridge.Interpreter(main, mainPath)));
            Assert.Equal(expected, NormalizeBridge(MigratedConformanceBridge.Il(main, mainPath)));
            Assert.Equal(expected, NormalizeBridge(MigratedConformanceBridge.Vm(main, mainPath, tempDir)));
            Assert.Equal(expected, NormalizeBridge(MigratedConformanceBridge.VmRoundTrip(main, mainPath, tempDir)));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void RunInterpreterOnly(string code)
    {
        var interpreter = new Old8Lang.Interpreter.LangInterpreter();
        interpreter.Build(code).Run(interpreter.Manager);
    }

    private static void RunIlOnly(string code)
    {
        var interpreter = new Old8Lang.Interpreter.LangInterpreter();
        Compiler.Compiler.Compile(interpreter.Build(code), "candidate_extensions_regression", interpreter)();
    }

    private static void RunVmOnly(string code)
    {
        var interpreter = new Old8Lang.Interpreter.LangInterpreter();
        var bytecode = new Bytecode.BytecodeCompiler().Compile(interpreter.Build(code));
        new Bytecode.VM.VirtualMachine(bytecode).Execute();
    }
}
