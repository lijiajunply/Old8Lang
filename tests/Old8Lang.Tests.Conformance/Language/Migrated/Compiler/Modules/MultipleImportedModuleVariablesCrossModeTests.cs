using Old8Lang.Bytecode;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Modules;

/// <summary>
/// 多个导入模块各自暴露同名顶层变量的跨模式契约（批次 51，Todo 条目 2466）。
/// </summary>
/// <remarks>
/// 契约（解释器 / IL / VM 三模式一致）：每个模块的顶层变量由自己的存储承载，
/// 后导入模块的同名变量覆盖导入方的裸名绑定，但先导入模块的函数仍读自己的值。
/// 模块只有顶层变量（没有函数）时，导入方的函数也必须能读到该变量。
/// </remarks>
public class MultipleImportedModuleVariablesCrossModeTests
{
    private const string ModuleA = """
        x <- 10
        func readA() -> int {
            return x
        }
        """;

    private const string ModuleB = """
        x <- 20
        func readB() -> int {
            return x
        }
        """;

    private const string VariableOnlyModule = "base <- 41\n";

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

    private static (string Interpreter, string Il, string Vm) RunAllModes(string mainCode)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "o8-multi-module-vars-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            File.WriteAllText(Path.Combine(tempDir, "mod_a.old8"), ModuleA);
            File.WriteAllText(Path.Combine(tempDir, "mod_b.old8"), ModuleB);
            File.WriteAllText(Path.Combine(tempDir, "mod_var.old8"), VariableOnlyModule);
            var mainPath = Path.Combine(tempDir, "main.old8");
            File.WriteAllText(mainPath, mainCode);

            var interpreter = new LangInterpreter();
            var interpreted = Capture(() => interpreter.Build(mainCode, mainPath).Run(interpreter.Manager));

            var ilInterpreter = new LangInterpreter();
            var il = Normalize(Capture(() =>
                Old8Lang.Compiler.Compiler.Compile(ilInterpreter.Build(mainCode, mainPath), mainPath, ilInterpreter)()));

            var vmInterpreter = new LangInterpreter();
            var vm = Capture(() =>
                new Old8Lang.Bytecode.VM.VirtualMachine(
                        new BytecodeCompiler().Compile(vmInterpreter.Build(mainCode, mainPath)), baseDirectory: tempDir)
                    .Execute());

            return (interpreted, il, vm);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void AssertAllModes(string expected, string mainCode)
    {
        var (interpreted, il, vm) = RunAllModes(mainCode);
        Assert.Equal(expected, interpreted);
        Assert.Equal(expected, il);
        Assert.Equal(expected, vm);
    }

    [Fact]
    public void TwoPlainImports_SameVariableName_EachFunctionReadsOwnModule_AllModes()
    {
        const string main = """
            import "./mod_a.old8"
            import "./mod_b.old8"
            PrintLine(x)
            PrintLine(readA())
            PrintLine(readB())
            """;

        AssertAllModes("20\n10\n20\n", main);
    }

    [Fact]
    public void TwoPlainImports_ReverseOrder_EachFunctionReadsOwnModule_AllModes()
    {
        const string main = """
            import "./mod_b.old8"
            import "./mod_a.old8"
            PrintLine(x)
            PrintLine(readB())
            PrintLine(readA())
            """;

        AssertAllModes("10\n20\n10\n", main);
    }

    [Fact]
    public void VariableOnlyModule_EntryFunctionAfterImport_ReadsVariable_AllModes()
    {
        const string main = """
            import "./mod_var.old8"
            func readEntry() -> int {
                return base
            }
            PrintLine(readEntry())
            """;

        AssertAllModes("41\n", main);
    }

    [Fact]
    public void VariableOnlyModule_EntryFunctionBeforeImport_ReadsVariable_AllModes()
    {
        const string main = """
            func readEntry() -> int {
                return base
            }
            import "./mod_var.old8"
            PrintLine(readEntry())
            """;

        AssertAllModes("41\n", main);
    }
}
