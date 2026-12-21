using Old8Lang.AST.Statement;
using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using Old8Lang.LangParser;
using Old8Lang.Semantic;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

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

    public static string RunInterpreter(string code) => Capture(() =>
    {
        var interpreter = new LangInterpreter();
        interpreter.Build(code).Run(interpreter.Manager);
    });

    public static string RunIl(string code)
    {
        var output = Capture(() =>
        {
            var interpreter = new LangInterpreter();
            Old8Lang.Compiler.Compiler.Compile(interpreter.Build(code), "contract_test", interpreter)();
        });
        const string compileBanner = "[编译信息] 编译成功";
        var bannerIndex = output.IndexOf(compileBanner, StringComparison.Ordinal);
        return bannerIndex < 0
            ? output
            : output[(bannerIndex + compileBanner.Length)..].TrimStart('\n', '\r', ' ');
    }

    public static string RunVm(string code) => Capture(() =>
    {
        var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
        new VM(bytecode).Execute();
    });

    public static string RunVmRoundTrip(string code) => Capture(() =>
    {
        var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            bytecode.WriteTo(writer);
        }

        stream.Position = 0;
        BytecodeFile reloaded;
        using (var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            reloaded = BytecodeFile.ReadFrom(reader);
        }

        new VM(reloaded).Execute();
    });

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
        var error = Assert.Throws<Old8Lang.Error.ContractDeclarationError>(() =>
            Old8Lang.Runtime.Contracts.ContractProgramValidator.ValidateProgram(ast, "contracts.old8"));
        Assert.Contains(messagePart, error.OriginalMessage);

        var interpreter = new LangInterpreter();
        var interpreterError = Assert.Throws<Old8Lang.Error.ContractDeclarationError>(() =>
            interpreter.Build(code));
        Assert.Contains(messagePart, interpreterError.OriginalMessage);

        var ilAst = ParseAst(code);
        var ilError = Assert.Throws<Old8Lang.Error.ContractDeclarationError>(() =>
            Old8Lang.Compiler.Compiler.Compile(ilAst, "contracts.old8", interpreter));
        Assert.Contains(messagePart, ilError.OriginalMessage);

        var vmAst = ParseAst(code);
        var vmError = Assert.Throws<Old8Lang.Error.ContractDeclarationError>(() =>
            new BytecodeCompiler().Compile(vmAst));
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
