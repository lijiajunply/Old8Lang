using Old8Lang.Bytecode;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using Old8Lang.Tests.Conformance.Infrastructure;

namespace Old8Lang.Tests.Conformance.Language.ControlFlow;

/// <summary>01–17 扩展的正式三模式验收：集合、别名、泛型/函数类型、循环不变量、comptime 与拒绝边界。</summary>
public partial class CandidateExtensionsCrossModeTests
{
    private static string Capture(Action action)
    {
        var original = TestOutput.Out;
        using var writer = new StringWriter();
        TestOutput.SetOut(writer);
        try
        {
            action();
        }
        finally
        {
            TestOutput.SetOut(original);
        }

        return writer.ToString().Replace("\r\n", "\n").Replace('\r', '\n').Trim();
    }

    private static (string Interpreter, string Il, string Vm) RunAllThreeModes(string code)
    {
        var interpOutput = Capture(() =>
        {
            var interp = new LangInterpreter();
            interp.Build(code).Run(interp.Manager);
        });

        var ilOutput = Capture(() =>
        {
            var ilInterp = new LangInterpreter();
            Compiler.Compiler.Compile(ilInterp.Build(code), "candidate_extensions_case", ilInterp)();
        });

        var vmOutput = Capture(() =>
        {
            var vmInterp = new LangInterpreter();
            var bytecode = new BytecodeCompiler().Compile(vmInterp.Build(code));
            new Bytecode.VM.VirtualMachine(bytecode).Execute();
        });

        return (interpOutput, ilOutput, vmOutput);
    }

    private static void AssertAllThreeModesOutput(string code, string expected = "ok")
    {
        var outputs = RunAllThreeModes(code);
        Assert.Equal(expected, outputs.Interpreter);
        Assert.Equal(expected, outputs.Il);
        Assert.Equal(expected, outputs.Vm);
    }

    private static void AssertAllThreeModesReject(string code) =>
        AssertAllThreeModesReject<Old8Exception>(code);

    private static void AssertAllThreeModesReject<TError>(string code) where TError : Old8Exception
    {
        var interp = new LangInterpreter();
        Assert.ThrowsAny<TError>(() => interp.Build(code).Run(interp.Manager));

        Assert.ThrowsAny<TError>(() =>
        {
            var ilInterp = new LangInterpreter();
            var action = Compiler.Compiler.Compile(ilInterp.Build(code), "candidate_extensions_negative", ilInterp);
            action();
        });

        Assert.ThrowsAny<TError>(() =>
        {
            var vmInterp = new LangInterpreter();
            var bytecode = new BytecodeCompiler().Compile(vmInterp.Build(code));
            new Bytecode.VM.VirtualMachine(bytecode).Execute();
        });
    }

    [Fact]
    public void DictionaryComprehensionSpreadAndChainComparisons_ThreeModes()
    {
        const string code = """
            calls <- 0
            func next(x:int):int {
                calls <- calls + 1
                return x
            }
            squares <- {x: x * x for x in [1, 2, 3]}
            dup <- {x % 2: x for x in [1, 2, 3]}
            a <- {"x": 1, "y": 2}
            b <- {"y": 9}
            merged <- {...a, "n": 5, ...b}
            PrintLine(squares[2].ToStr() + ":" + dup[1].ToStr() + ":" + dup[0].ToStr())
            PrintLine(a["y"].ToStr() + ":" + b["y"].ToStr() + ":" + merged["y"].ToStr() + ":" + merged["n"].ToStr())
            PrintLine((0 <= next(3) < 10).ToStr() + ":" + calls.ToStr())
            PrintLine((3 < 2 < next(1)).ToStr() + ":" + calls.ToStr())
            """;

        AssertAllThreeModesOutput(code, """
            4:3:2
            2:9:9:5
            true:1
            false:1
            """);
    }

    [Fact]
    public void DictionarySpreadRejectsNullAndProjectionSkipStillRunsCleanup()
    {
        AssertAllThreeModesReject("""
            a <- {"x": 1}
            merged <- {...a, ...null}
            """);

        const string code = """
            skipped <- 0
            done <- 0
            func gen():any {
                defer { done <- done + 1 }
                return [1, 2, 3]
            }
            result <- {x: x for x in gen() if x == 2}
            PrintLine(result[2].ToStr() + ":" + result.Count().ToStr() + ":" + done.ToStr())
            """;
        AssertAllThreeModesOutput(code, "2:1:1");
        AssertAllThreeModesReject("""
            bad <- {x: x for x in [1] if 1 / 0 == 0}
            """);
    }

    [Fact]
    public void TypeAliasesLiteralRefinementAndDistinct_ThreeModes()
    {
        const string code = """
            type UserId <- int
            type State <- "idle" | "running" | "done"
            type Age <- int where 0 <= value and value <= 150
            distinct OrderId <- int
            func uid():UserId -> 42
            func age(a:Age):int -> a
            func label(s:"idle" | "done"):string {
                return switch s {
                    case "idle" -> "I"
                    case "done" -> "D"
                }
            }
            func render(s:State):string {
                return switch s {
                    case "idle" -> "I"
                    case "running" -> "R"
                    case "done" -> "D"
                }
            }
            PrintLine(uid().ToStr() + ":" + age(150).ToStr())
            PrintLine(label("idle") + render("running") + render("done"))
            id1 <- OrderId(7)
            id2 <- OrderId(7)
            PrintLine((id1 == id2).ToStr() + ":" + id1.Value.ToStr())
            readonlyRejected <- false
            try {
                id1.Value <- 9
            } catch e:InvalidOperationError {
                readonlyRejected <- true
            }
            Assert.True(readonlyRejected)
            """;

        AssertAllThreeModesOutput(code, """
            42:150
            IRD
            true:7
            """);

        AssertAllThreeModesReject("""
            type Age <- int where 0 <= value and value <= 150
            func take(a:Age):int -> a
            take(-1)
            """);
        AssertAllThreeModesReject("""
            type Age <- int where 0 <= value and value <= 150
            func take(a:Age):int -> a
            take(151)
            """);
        AssertAllThreeModesReject("""
            distinct OrderId <- int
            func take(x:OrderId):int -> x.Value
            take(1)
            """);
        AssertAllThreeModesReject("""
            type State <- "idle" | "running"
            s:State <- "unknown"
            """);
    }

    [Fact]
    public void GenericDefaultsAndFunctionTypes_ThreeModes()
    {
        const string code = """
            class Box<T <- string> {
                public value:T
                func get():T -> this.value
            }
            b <- Box()
            b.value <- "default"
            bi <- Box<int>()
            bi.value <- 5
            func identity<T <- int>(x:T):T -> x
            type Fn <- (int) -> string
            func apply(f:Fn, x:int):string -> f(x)
            func good(x:int):string -> x.ToStr()
            func bad(x:string):string -> x
            PrintLine(b.get() + ":" + bi.get().ToStr() + ":" + identity(9).ToStr())
            PrintLine(apply(good, 12))
            rejected <- false
            try {
                apply(bad, 1)
            } catch e:TypeError {
                rejected <- true
            }
            Assert.True(rejected)
            """;

        AssertAllThreeModesOutput(code, """
            default:5:9
            12
            """);

        AssertAllThreeModesReject("""
            class Box<T <- string> {
                public value:T
            }
            b <- Box()
            b.value <- 123
            """);
        AssertAllThreeModesReject("""
            class Box<T <- string> {
                public value:T
            }
            bi <- Box<int>()
            bi.value <- "bad"
            """);
        AssertAllThreeModesReject("""
            func one(x:int):int -> x
            func take(f:(int, int) -> int):int -> f(1, 2)
            take(one)
            """);
    }

    [Fact]
    public void NestedAliasContainersAndDefaultedGenericReturn_ThreeModes()
    {
        const string code = """
            class Box<T <- string> {
                public value:T
            }
            func make():Box {
                return Box()
            }
            distinct OrderId <- int
            func take(xs:list<OrderId>):int -> xs.Count()
            b <- make()
            b.value <- "ok"
            PrintLine(b.value + ":" + take({OrderId(1)}).ToStr())
            """;

        AssertAllThreeModesOutput(code, "ok:1");

        AssertAllThreeModesReject("""
            distinct OrderId <- int
            func take(xs:list<OrderId>):int -> xs.Count()
            take({1})
            """);
        AssertAllThreeModesReject("""
            type MapT <- dict<string, int>
            func count(m:MapT):int -> m.Count()
            count({"a": "bad"})
            """);
        AssertAllThreeModesReject("""
            type PairT <- tuple<int, string>
            func count(p:PairT):int -> p.Count()
            count(("bad", "x"))
            """);
        AssertAllThreeModesReject("""
            func count(p:tuple<int, string>):int -> p.Count()
            count(("bad", "x"))
            """);
    }

    [Fact]
    public void LoopInvariantsAndComptime_ThreeModes()
    {
        const string code = """
            func loopCount():int {
                i <- 0
                limit <- 3
                count <- 0
                while i < limit
                    invariant { 0 <= i and i <= limit }
                {
                    count <- count + 1
                    i <- i + 1
                }
                return count
            }
            func half():int -> 10 / 2
            a <- comptime 10 / 2
            b <- comptime 2 + 3
            c <- comptime half()
            neg <- comptime -1
            added <- 1 + comptime 2
            grouped <- comptime (1 + 2) * 2
            PrintLine(loopCount().ToStr())
            PrintLine(a.ToStr() + ":" + b.ToStr() + ":" + c.ToStr())
            PrintLine(neg.ToStr() + ":" + added.ToStr() + ":" + grouped.ToStr())
            """;

        AssertAllThreeModesOutput(code, """
            3
            5:5:5
            -1:3:6
            """);
    }

    [Fact]
    public void LoopInvariantsScopeAndComptimeDeadBranchRejected()
    {
        AssertAllThreeModesReject("""
            func run():int {
                i <- 0
                while i < 3
                    invariant { bodyLocal >= 0 }
                {
                    bodyLocal <- 1
                    i <- i + 1
                }
                return 0
            }
            run()
            """);

        AssertAllThreeModesReject("""
            func zero():int -> 1 / 0
            if false {
                x <- comptime zero()
            }
            """);
        AssertAllThreeModesReject("""
            g <- 1
            x <- comptime g + 1
            """);
        AssertAllThreeModesReject("""
            func bad(x:int):int -> comptime x + 1
            bad(1)
            """);
    }

    [Fact]
    public void ResultPropagationGlobalTargetRejected_ThreeModes()
    {
        AssertAllThreeModesReject("""
            g <- 7
            func read(ok:bool):Result<int, string> {
                if ok { return Result<int, string>.Ok(1) }
                return Result<int, string>.Err("bad")
            }
            func bad():Result<int, string> {
                g <- read(false)?
                return Result<int, string>.Ok(g)
            }
            bad()
            """);
    }

    [Fact]
    public void RecordInvariantsAndContractEntrySnapshots_ThreeModes()
    {
        const string code = """
            record User(age:int) {
                invariant { this.age >= 0 }
            }
            class Counter {
                private count:int <- 0
                public func add(x:int):int
                    requires { x >= 0 }
                    ensures { result == old(this.count) + x }
                    ensures { this.count == old(this.count) + x }
                {
                    this.count <- this.count + x
                    return this.count
                }
            }
            u <- User(5)
            copied <- u with { age <- 6 }
            c <- Counter()
            Assert.Equal(6, copied.age)
            Assert.Equal(3, c.add(3))
            Assert.Equal(7, c.add(4))
            caught <- 0
            try { User(-1) } catch e:InvariantError { caught <- caught + 1 }
            try { badCopy <- u with { age <- -2 } } catch e:InvariantError { caught <- caught + 1 }
            try { badJson <- JsonDeserializeRecord("{\"age\":-1}", u) } catch e:InvariantError { caught <- caught + 1 }
            try { c.add(-1) } catch e:PreconditionError { caught <- caught + 10 }
            Assert.Equal(13, caught)
            Assert.True(u == User(5))
            PrintLine("ok")
            """;
        AssertAllThreeModesOutput(code);
    }

    [Fact]
    public void CrossModuleSameAliasNamesKeepDeclarationIdentity_ThreeModes()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "o8-candidate-module-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            File.WriteAllText(Path.Combine(tempDir, "a.old8"), """
                type Id <- int
                func makeA():Id -> 5
                """);
            File.WriteAllText(Path.Combine(tempDir, "b.old8"), """
                distinct Id <- int
                func makeB():Id -> Id(9)
                """);
            const string main = """
                import { Id as AId, makeA } from "./a.old8"
                import { Id as BId, makeB } from "./b.old8"
                func fa(x:AId):int -> x + 1
                func fb(x:BId):int -> x.Value
                func reject(x:BId):bool -> true
                PrintLine(fa(makeA()).ToStr() + ":" + fb(makeB()).ToStr())
                try {
                    fa(makeB())
                    PrintLine("mixed:accepted")
                } catch e:TypeError {
                    PrintLine("mixed:rejected")
                }
                """;
            var mainPath = Path.Combine(tempDir, "main.old8");
            var expected = "6:9\nmixed:rejected";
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

    [Fact]
    public void BytecodeArtifactSnapshotsTypeAliasesAndReExecutesAfterRegistryClear()
    {
        const string code = """
            type State <- "on" | "off"
            type Age <- int where 0 <= value and value <= 150
            distinct OrderId <- int
            func label(s:State):string -> switch s { case "on" -> "ON" case "off" -> "OFF" }
            func check(a:Age):int -> a
            func oid():OrderId -> OrderId(7)
            PrintLine(label("on") + ":" + check(5).ToStr() + ":" + oid().Value.ToStr())
            """;

        var interp = new LangInterpreter();
        var bytecode = new BytecodeCompiler().Compile(interp.Build(code));
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            bytecode.WriteTo(writer);
        }

        stream.Position = 0;
        BytecodeFile loaded;
        using (var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            loaded = BytecodeFile.ReadFrom(reader);
        }

        Old8Lang.TypeSystem.TypeAliasRuntime.Clear();
        Assert.NotEmpty(loaded.TypeAliases);
        var output = Capture(() => new Bytecode.VM.VirtualMachine(loaded).Execute());
        Assert.Equal("ON:5:7", output);
    }

    [Fact]
    public void TypeAliasSingleLiteralNullableFunctionAndInvalidDistinctBases_ThreeModes()
    {
        const string code = """
            type Lit <- "on"
            type OptionalHandler <- ((int) -> int)?
            func label(s:Lit):string -> switch s { case "on" -> "on" }
            func maybe(f:OptionalHandler):int -> 0
            PrintLine(label("on") + ":" + maybe(null).ToStr())
            """;
        AssertAllThreeModesOutput(code, "on:0");

        AssertAllThreeModesReject("""
            type Lit <- "on"
            func label(s:Lit):string -> s
            label("off")
            """);
        AssertAllThreeModesReject("""
            type Fn <- (int) -> int
            type FnList <- list<Fn>
            func count(fs:FnList):int -> fs.Count()
            count({1})
            """);
        AssertAllThreeModesReject("""
            type Age <- int where 0 <= value and value <= 150
            distinct AgeId <- Age
            x <- AgeId(1)
            """);
        AssertAllThreeModesReject("""
            type State <- "a" | "b"
            distinct StateId <- State
            x <- StateId("a")
            """);
        AssertAllThreeModesReject("""
            distinct A <- int
            distinct B <- A
            x <- B(A(1))
            """);
    }

    private static string NormalizeBridge(string output) =>
        string.Join('\n', output.Replace("\r\n", "\n").Split('\n')
            .Where(line => !line.StartsWith("[DEBUG]", StringComparison.Ordinal) &&
                           !line.StartsWith("[编译信息]", StringComparison.Ordinal))
            .Where(line => line.Length > 0));

    [Fact]
    public void ComptimeIdentifier_SubtractionAndNegativePrefix_ThreeModes() =>
        AssertAllThreeModesOutput("""
            comptime <- 5
            PrintLine(comptime - 1)
            PrintLine(comptime-1)
            PrintLine(comptime -1)
            """, "4\n4\n-1");

    [Fact]
    public void Comptime_NestedArgumentsAreNotRecursion_ThreeModes() =>
        AssertAllThreeModesOutput("""
            func square(n:int):int -> n * n
            PrintLine(comptime square(square(2)))
            """, "16");

    [Fact]
    public void Comptime_TransparentParameterAndReturnAliases_ThreeModes() =>
        AssertAllThreeModesOutput("""
            type Count <- int
            type Size <- Count
            func square(n:Count):Size -> n * n
            PrintLine(comptime square(2))
            """, "4");

    [Theory]
    [InlineData("func f(n:int):int -> f(n)")]
    [InlineData("func f(n:int):int -> g(n)\nfunc g(n:int):int -> f(n)")]
    [InlineData("type Positive <- int where value > 0\nfunc f(n:int):Positive -> -n")]
    public void Comptime_RejectsRecursionAndInvalidRefinement_ThreeModes(string declarations) =>
        AssertAllThreeModesReject(declarations + "\nx <- comptime f(1)");
}
