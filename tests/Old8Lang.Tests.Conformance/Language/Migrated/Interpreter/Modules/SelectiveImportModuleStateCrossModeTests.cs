using Old8Lang.Bytecode;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Interpreter.Modules;

/// <summary>
/// 选择性导入导出的模块函数共享模块顶层变量存储的跨模式契约（批次 44 §3.1）。
/// </summary>
/// <remarks>
/// 选择性导入与别名/整模块导入口径一致：导出的函数读写的是本模块那一份存储，
/// 一个函数写回的顶层变量在后续调用中被其它导出函数读到。
/// 模块内部按裸名调用其它模块函数时也必须落在同一份环境上。
/// </remarks>
public class SelectiveImportModuleStateCrossModeTests
{
    private const string CounterModule = """
        count <- 1

        func get() -> int {
            return count
        }

        func inc() {
            count <- count + 1
        }

        func incTwice() {
            inc()
            inc()
        }
        """;

    private const string SelectiveMain = """
        import { get, inc } from "./counter.old8"
        PrintLine(get())
        inc()
        PrintLine(get())
        """;

    private const string SelectiveInternalCallMain = """
        import { get, incTwice } from "./counter.old8"
        PrintLine(get())
        incTwice()
        PrintLine(get())
        """;

    private const string AliasInternalCallMain = """
        import "./counter.old8" as c
        PrintLine(c.get())
        c.incTwice()
        PrintLine(c.get())
        """;

    private static string Capture(Action action)
    {
        var original = TestOutput.Out;
        var writer = new StringWriter();
        TestOutput.SetOut(writer);
        try
        {
            action();
        }
        finally
        {
            TestOutput.SetOut(original);
        }

        return writer.ToString().Replace("\r\n", "\n").Replace('\r', '\n');
    }

    private static string Normalize(string output) => string.Join('\n', output.Split('\n')
        .Where(line => !line.StartsWith("[DEBUG]") && !line.StartsWith("[编译信息]")));

    private static string RunInterpreter(string mainCode, string mainPath)
    {
        var interp = new LangInterpreter();
        return Capture(() => interp.Build(mainCode, mainPath).Run(interp.Manager));
    }

    private static string RunIl(string mainCode, string mainPath)
    {
        var ilInterp = new LangInterpreter();
        return Normalize(Capture(() =>
            Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(mainCode, mainPath), mainPath, ilInterp)()));
    }

    private static string RunVm(string mainCode, string mainPath, string tempDir)
    {
        var vmInterp = new LangInterpreter();
        return Capture(() =>
            new Old8Lang.Bytecode.VM.VirtualMachine(
                    new BytecodeCompiler().Compile(vmInterp.Build(mainCode, mainPath)), baseDirectory: tempDir)
                .Execute());
    }

    private static T InWorkspace<T>(string moduleCode, Func<string, string, T> action)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "o8-selective-state-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            File.WriteAllText(Path.Combine(tempDir, "counter.old8"), moduleCode);
            return action(tempDir, Path.Combine(tempDir, "main.old8"));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void SelectiveImportedFunctionsWriteBackToModuleStore_AllModes()
    {
        var outputs = InWorkspace(CounterModule, (tempDir, mainPath) => (
            RunInterpreter(SelectiveMain, mainPath),
            RunIl(SelectiveMain, mainPath),
            RunVm(SelectiveMain, mainPath, tempDir)));

        Assert.Equal("1\n2\n", outputs.Item1);
        Assert.Equal(outputs.Item1, outputs.Item2);
        Assert.Equal(outputs.Item1, outputs.Item3);
    }

    /// <remarks>
    /// 模块内部裸名调用走的是模块自己的函数表。IL/VM 对「模块函数内部再调模块函数」的
    /// 写回另有口径（批次 44 只覆盖直接写回），这里只在解释器内对齐选择性导入与别名导入。
    /// </remarks>
    [Fact]
    public void SelectiveImportedFunctionInternalCallSharesModuleStore_MatchesAliasImport()
    {
        var (selective, alias) = InWorkspace(CounterModule, (_, mainPath) => (
            RunInterpreter(SelectiveInternalCallMain, mainPath),
            RunInterpreter(AliasInternalCallMain, mainPath)));

        Assert.Equal("1\n3\n", selective);
        Assert.Equal(alias, selective);
    }
}
