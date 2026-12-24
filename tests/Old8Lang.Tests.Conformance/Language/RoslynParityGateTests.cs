using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Visitor;
using Old8Lang.Compiler;
using Old8Lang.Compiler.Roslyn;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using Old8Lang.Runtime;
using Old8Lang.Runtime.Contracts;

namespace Old8Lang.Tests.Conformance.Language;

/// <summary>R0 Roslyn 后端真实转译门禁：已点亮的最小语法族不允许回退到解释器桥接。</summary>
public class RoslynParityGateTests
{
    private const string MinimalCode = "a <- 1 + 2\nPrintLine(a)\n";

    [Fact]
    public void R0_MinimalProgram_RunsRealCSharpAndExportsGlobals()
    {
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(MinimalCode, "r0_minimal.old8");
        var action = Old8Lang.Compiler.Compiler.Compile(
            ast,
            "r0_minimal.old8",
            interpreter,
            new CompilationOptions(Engine: IlEngineKind.RoslynCSharp));

        using var writer = new StringWriter();
        using (ExecutionOutput.PushOut(writer))
        {
            action();
        }

        Assert.Equal("3\n", writer.ToString().Replace("\r\n", "\n"));
        var value = Assert.IsType<IntLangValue>(interpreter.Manager.GetValue(new LangId("a")));
        Assert.Equal(3, value.Value);
    }

    [Fact]
    public void R0_GeneratedSource_IsRealCSharpWithLineMappingAndFields()
    {
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(MinimalCode, "r0_minimal.old8");
        var source = RoslynIlCompiler.GenerateSource(ast, "r0_minimal.old8");

        Assert.Contains("#line 1 \"r0_minimal.old8\"", source);
        Assert.Contains("private int __g_a;", source);
        Assert.Contains("__g_a = ", source);
        Assert.Contains("IlFast.AddChecked(1, 2, ", source);
        var dynamicSource = TypedLoweringDifferential.WithTypedLowering(false,
            () => RoslynIlCompiler.GenerateSource(ast, "r0_minimal.old8"));
        Assert.Contains("IlDynamicIntrinsics.Add(1, 2)", dynamicSource);
        Assert.Contains("ExportGlobals", source);
        Assert.Contains("RuntimeGlobalWriter.WriteInt(target, \"a\", __g_a)", source);
        Assert.Contains("RuntimeGlobalWriter.Write(target, \"a\", __g_a)", dynamicSource);
        Assert.DoesNotContain("IlAstBridge", source);
        Assert.DoesNotContain("RuntimeVisitors", source);
        Assert.DoesNotContain("__Source", source);
        Assert.DoesNotContain("dynamic ", source);
    }

    /// <summary>只有 <c>int</c> 槽位走 <c>WriteInt</c>；其他标量写回后必须保持自己的类型和值。</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void R0_ScalarGlobals_ExportWithTheirOwnTypes(bool typedLowering)
    {
        const string code = """
            top:int <- 2147483647
            low <- 0 - 5
            letter <- 'A'
            ratio <- 2.0
            flag <- true
            text <- "5"
            mixed <- "x"
            mixed <- 7
            """;
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code, "r0_scalars.old8");

        var source = TypedLoweringDifferential.WithTypedLowering(typedLowering, () =>
        {
            var generated = RoslynIlCompiler.GenerateSource(ast, "r0_scalars.old8");
            Old8Lang.Compiler.Compiler.Compile(ast, "r0_scalars.old8", interpreter,
                new CompilationOptions(Engine: IlEngineKind.RoslynCSharp))();
            return generated;
        });

        var intWriter = typedLowering ? "WriteInt" : "Write";
        Assert.Contains($"RuntimeGlobalWriter.{intWriter}(target, \"top\", __g_top)", source);
        Assert.Contains($"RuntimeGlobalWriter.{intWriter}(target, \"low\", __g_low)", source);
        foreach (var name in (string[])["letter", "ratio", "flag", "text", "mixed"])
            Assert.Contains($"RuntimeGlobalWriter.Write(target, \"{name}\", __g_{name})", source);
        Assert.Equal(int.MaxValue, Assert.IsType<IntLangValue>(Global("top")).Value);
        Assert.Equal(-5, Assert.IsType<IntLangValue>(Global("low")).Value);
        Assert.Equal('A', Assert.IsType<CharLangValue>(Global("letter")).Value);
        Assert.Equal(2.0, Assert.IsType<DoubleLangValue>(Global("ratio")).Value);
        Assert.True(Assert.IsType<BoolLangValue>(Global("flag")).Value);
        Assert.Equal("5", Assert.IsType<StringLangValue>(Global("text")).Value);
        Assert.Equal(7, Assert.IsType<IntLangValue>(Global("mixed")).Value);

        object? Global(string name) => interpreter.Manager.GetValue(new LangId(name));
    }

    [Fact]
    public void R0_MinimalProgram_PassesEcmaIlVerification()
    {
        var interpreter = new LangInterpreter();
        var result = Old8Lang.Compiler.Verification.EcmaIlVerificationService.Verify(
            interpreter,
            MinimalCode,
            "r0_minimal.old8",
            IlEngineKind.RoslynCSharp);

        Assert.True(result.IsValid, result.ErrorSummary);
    }

    [Fact]
    public void R6_LambdaAssigningTopLevelVariable_PromotesSlotToPolymorphic()
    {
        const string code = """
            x <- 1
            f <- () -> { x <- "hello" }
            f()
            PrintLine(x)
            """;
        var expected = RunWithInterpreter(code, "lambda_top_level_assign.old8", ["x"]);
        var roslyn = RunWithEngine(code, "lambda_top_level_assign.old8", IlEngineKind.RoslynCSharp, ["x"]);

        Assert.Equal("hello\n", roslyn.Output);
        Assert.Equal(expected.Output, roslyn.Output);
        Assert.Equal(expected.Globals, roslyn.Globals);
    }

    [Fact]
    public void R6_OnlyRoslynEngineRemains()
    {
        Assert.Equal(IlEngineKind.RoslynCSharp, Old8Lang.Compiler.Compiler.DefaultIlEngine);
        Assert.Equal(IlEngineKind.RoslynCSharp,
            Old8Lang.Compiler.Compiler.ResolveIlEngine(new CompilationOptions(Engine: null)));
        Assert.Single(Enum.GetValues<IlEngineKind>());
    }

    private const string R1CoreCode = """
        i <- 2147483647
        sci <- 1.5e3
        frac <- 3.25
        PrintLine($"num={i},{sci},{Type(sci)},{frac}")
        PrintLine(true)
        PrintLine(false)
        PrintLine(null)
        PrintLine("eq=" + (null == null).ToStr())
        v <- 10
        alias <- v
        del v
        v <- 20
        PrintLine($"{alias},{v}")
        nums <- [0, 1, 2, 3, 4, 5, 6, 7, 8, 9]
        s1 <- nums[0:5]
        PrintLine($"{s1.Length},{s1[0]},{s1[4]}")
        r1 <- [1~5]
        PrintLine($"{r1.Length},{r1[0]},{r1[4]}")
        lst <- {1, 2}
        dict <- {"a": 1, "b": 2}
        dictA <- dict["a"]
        PrintLine($"{lst.Count()},{lst[0]},{dictA},{dict.Count()}")
        combined <- [1, ...[2, 3], 4]
        PrintLine($"{combined.Length},{combined[3]}")
        total <- 0
        for k <- 0, k < 5, k <- k + 1 {
            if k == 2 { continue }
            total <- total + k
        }
        w <- 0
        while w < 3 {
            w <- w + 1
        }
        for x in [10, 20] {
            total <- total + x
        }
        PrintLine($"{total},{w}")
        Assert.Equal(3, w)
        Assert.True(w == 3)
        """;

    [Fact]
    public void R1_LexicalControlFlowCollections_MatchesInterpreter()
    {
        var expected = RunWithInterpreter(R1CoreCode, "r1_core.old8",
            ["i", "sci", "frac", "alias", "v", "total", "w", "combined"]);
        var roslyn = RunWithEngine(R1CoreCode, "r1_core.old8", IlEngineKind.RoslynCSharp,
            ["i", "sci", "frac", "alias", "v", "total", "w", "combined"]);

        Assert.Equal(expected.Output, roslyn.Output);
        Assert.Equal(expected.Globals, roslyn.Globals);
    }

    private static (string Output, Dictionary<string, string> Globals) RunWithInterpreter(
        string code,
        string fileName,
        IReadOnlyList<string> observedGlobals)
    {
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code, fileName);
        using var writer = new StringWriter();
        using (ExecutionOutput.PushOut(writer))
        {
            ast.Accept(new InterpreterVisitor(interpreter.Manager));
        }

        var globals = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var name in observedGlobals)
        {
            var value = interpreter.Manager.GetValue(new LangId(name));
            globals[name] = value is null ? "<null>" : $"{value.TypeToString()}:{value.ToDisplayString()}";
        }

        return (writer.ToString().Replace("\r\n", "\n"), globals);
    }

    private static (string Output, Dictionary<string, string> Globals) RunWithEngine(
        string code,
        string fileName,
        IlEngineKind engine,
        IReadOnlyList<string> observedGlobals)
    {
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code, fileName);
        var action = Old8Lang.Compiler.Compiler.Compile(
            ast,
            fileName,
            interpreter,
            new CompilationOptions(Engine: engine));
        using var writer = new StringWriter();
        using (ExecutionOutput.PushOut(writer))
        {
            action();
        }

        var globals = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var name in observedGlobals)
        {
            var value = interpreter.Manager.GetValue(new LangId(name));
            globals[name] = value is null ? "<null>" : $"{value.TypeToString()}:{value.ToDisplayString()}";
        }

        return (writer.ToString().Replace("\r\n", "\n"), globals);
    }

    private const string R2ContractsCode = """
        func floorAt(x:int, lower:int):int
            requires { lower >= 0 }
            ensures { result >= lower }
            ensures { result >= x }
        {
            if x < lower { return lower }
            return x
        }
        func mutate(x:int):int
            requires { x >= 0 }
            ensures { result >= x }
        {
            x <- 0
            return x
        }
        PrintLine(floorAt(-3, 2).ToStr())
        try { PrintLine(floorAt(4, -1).ToStr()) } catch e { PrintLine(e.ErrorCode) }
        try { PrintLine(mutate(5).ToStr()) } catch e { PrintLine(e.ErrorCode) }
        try {
            floorAt(4, -1)
        } catch e {
            PrintLine(e.ContractOwner)
            PrintLine(e.ClauseIndex.ToStr())
            PrintLine(e.ClauseText)
            PrintLine((e.CallPosition == null).ToStr())
        }
        """;

    [Fact]
    public void R2_Contracts_RequiresEnsuresSnapshotsAndErrorMembers_MatchesInterpreter()
    {
        var expected = RunWithInterpreter(R2ContractsCode, "r2_contracts.old8", []);
        var roslyn = RunWithEngine(R2ContractsCode, "r2_contracts.old8", IlEngineKind.RoslynCSharp, []);

        Assert.Equal(expected.Output, roslyn.Output);
        Assert.Contains("PRECONDITION_ERROR", roslyn.Output);
        Assert.Contains("POSTCONDITION_ERROR", roslyn.Output);
    }

    private const string R3RecordsUnionsCode = """
        record User(id:int, name:string) {
            public func Label():string -> this.name + "#" + this.id.ToStr()
        }
        record Other(id:int, name:string) {}
        a <- User(1, "a")
        b <- User(1, "a")
        o <- Other(1, "a")
        c <- a with { name <- "b" }
        PrintLine((a == b).ToStr() + "/" + (a == o).ToStr() + "/" + c.Label())
        (id, name) <- c
        PrintLine(id.ToStr() + ":" + name)
        m <- Dict()
        m[a] <- "va"
        m[o] <- "vo"
        PrintLine(m[b] + "/" + m[Other(1, "a")])
        json <- JsonSerialize(a)
        back <- JsonDeserializeRecord(json, User(0, ""))
        PrintLine((back == a).ToStr())
        union LoadState<T> {
            Idle
            Busy(mark: int)
            Done(value: T)
        }
        x <- LoadState<string>.Done("x")
        y <- LoadState<string>.Done("x")
        z <- LoadState<int>.Done(1)
        PrintLine((x == y).ToStr() + "/" + (x == z).ToStr() + "/" + LoadState<string>.Idle.ToStr())
        PrintLine(switch x {
            case LoadState.Idle -> "idle"
            case LoadState.Done(v) -> "done:" + v
            case LoadState.Busy(m) -> "busy:" + m.ToStr()
        })
        uj <- JsonSerialize(x)
        ub <- JsonDeserializeRecord(uj, LoadState<string>.Idle)
        PrintLine((ub == x).ToStr() + "/" + ub.ToStr())
        err <- ""
        try {
            bad <- LoadState<string>.Done(7)
            PrintLine("bad")
        } catch e {
            err <- typeof(e).Name
        }
        PrintLine(err)
        """;

    [Fact]
    public void R3_RecordsUnionsAndPatterns_MatchesInterpreter()
    {
        var expected = RunWithInterpreter(R3RecordsUnionsCode, "r3_records_unions.old8", []);
        var roslyn = RunWithEngine(R3RecordsUnionsCode, "r3_records_unions.old8", IlEngineKind.RoslynCSharp, []);

        Assert.Equal(expected.Output, roslyn.Output);
        Assert.Contains("true/false/b#1", roslyn.Output);
        Assert.Contains("done:x", roslyn.Output);
        Assert.Contains("true/LoadState.Done(\"x\")", roslyn.Output);
        Assert.Contains("TypeError", roslyn.Output);
    }
}
