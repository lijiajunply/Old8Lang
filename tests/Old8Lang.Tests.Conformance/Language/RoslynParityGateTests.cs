using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Compiler;
using Old8Lang.Compiler.Roslyn;
using Old8Lang.Compiler.Verification;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using Old8Lang.Runtime;
using Old8Lang.Runtime.Contracts;

namespace Old8Lang.Tests.Conformance.Language;

/// <summary>Roslyn 后端真实转译门禁：已点亮语法族不允许回退到解释器桥接。</summary>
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
        Assert.Contains("IlDynamicIntrinsics.Add(1, 2)", source);
        Assert.Contains("ExportGlobals", source);
        Assert.Contains("IlValueBridge.Wrap(__g_a)", source);
        Assert.DoesNotContain("IlAstBridge", source);
        Assert.DoesNotContain("RuntimeVisitors", source);
        Assert.DoesNotContain("__Source", source);
        Assert.DoesNotContain("dynamic ", source);
    }

    [Fact]
    public void R0_MinimalProgram_PassesEcmaIlVerification()
    {
        var interpreter = new LangInterpreter();
        var result = EcmaIlVerificationService.Verify(
            interpreter,
            MinimalCode,
            "r0_minimal.old8",
            IlEngineKind.RoslynCSharp);

        Assert.True(result.IsValid, result.ErrorSummary);
    }

    [Fact]
    public void R0_DefaultEngine_RemainsLegacyEmit()
    {
        Assert.Equal(IlEngineKind.LegacyEmit, Old8Lang.Compiler.Compiler.DefaultIlEngine);
    }

    [Fact]
    public void R0_UnsupportedSyntax_ReportsExplicitErrorInsteadOfInterpreterFallback()
    {
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build("piece <- dsl echo \"\"\"\nbody\n\"\"\"\n", "r0_unsupported.old8");

        var exception = Assert.Throws<CompilerException>(() =>
            RoslynIlCompiler.GenerateSource(ast, "r0_unsupported.old8"));

        Assert.Contains("ROSLYN_R", exception.Message);
    }
}
