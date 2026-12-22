using Old8Lang.AST.Statement;
using Old8Lang.LangParser;
using Old8Lang.Semantic;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Contracts;

internal static class ContractTestHost
{
    public static string Capture(Action action)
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

    public static string RunInterpreter(string code) => MigratedConformanceBridge.Interpreter(code);

    public static string RunIl(string code)
    {
        return MigratedConformanceBridge.Il(code);
    }

    public static string RunVm(string code) => MigratedConformanceBridge.Vm(code);

    public static string RunVmRoundTrip(string code) =>
        MigratedConformanceBridge.VmRoundTrip(code);

    public static void AssertAllModes(string code, string expected)
    {
        Assert.Equal(expected, RunInterpreter(code));
        Assert.Equal(expected, RunVmRoundTrip(code));
        Assert.Equal(expected, RunIl(code));
        Assert.Equal(expected, RunVm(code));
    }

    public static BlockStatement ParseAst(string code, string fileName = "contracts.old8")
    {
        var tokens = LangTokenizer.Tokenize(code);
        return new LangParser.LangParser(tokens, code, fileName).ParseProgram();
    }

    public static void AssertDeclarationRejectedAllBackends(string code, string messagePart)
    {
        var ast = ParseAst(code);
        var error = Assert.Throws<Error.ContractDeclarationError>(() =>
            Runtime.Contracts.ContractProgramValidator.ValidateProgram(ast, "contracts.old8"));
        Assert.Contains(messagePart, error.OriginalMessage);

        var interpreterError = Assert.Throws<Error.ContractDeclarationError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Interpreter, code, "contracts.old8"));
        Assert.Contains(messagePart, interpreterError.OriginalMessage);

        var ilError = Assert.Throws<Error.ContractDeclarationError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Il, code, "contracts.old8"));
        Assert.Contains(messagePart, ilError.OriginalMessage);

        var vmError = Assert.Throws<Error.ContractDeclarationError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Vm, code, "contracts.old8"));
        Assert.Contains(messagePart, vmError.OriginalMessage);
    }

    public static StaticSemanticResult Analyze(string code, TypeCheckLevel level, SemanticTargetMode mode)
        => StaticSemanticAnalysis.AnalyzeText(
            code,
            uri: "file:///contracts.old8",
            filePath: "contracts.old8",
            level: level,
            mode: mode);
}
