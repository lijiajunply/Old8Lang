using Old8Lang.Bytecode;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Modules;

/// <summary>
/// 入口程序函数体读取导入模块的模块级变量的跨模式契约（批次 50，Todo 条目 2451）。
/// </summary>
/// <remarks>
/// 契约（解释器 / IL / VM 三模式一致）：
/// <list type="bullet">
/// <item>入口 <c>import "./mod"</c> 后，入口函数体里的裸名读取绑定到提供方模块的模块变量存储。</item>
/// <item>入口顶层对同名变量重新赋值只改入口自己的绑定，不回写提供方模块的存储
/// （模块自己的函数仍读到原值）。</item>
/// </list>
/// </remarks>
public class EntryFunctionModuleVariableCrossModeTests
{
    private const string Module = """
        base <- 41
        func bumpB() -> int {
            return base + 1
        }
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

    private static (string Interpreter, string Il, string Vm) RunAllModes(string mainCode)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "o8-entry-modvar-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            File.WriteAllText(Path.Combine(tempDir, "mod_leaf.old8"), Module);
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
    public void EntryFunction_ReadsImportedModuleVariable_AllModes()
    {
        const string main = """
            import "./mod_leaf.old8"
            func readBase() -> int {
                return base
            }
            PrintLine(readBase())
            """;

        AssertAllModes("41\n", main);
    }

    [Fact]
    public void EntryReassignment_DoesNotAffectProviderModule_AllModes()
    {
        // 入口重赋值只改入口自己的绑定：入口函数读到 7，模块函数仍读模块存储的 41。
        const string main = """
            import "./mod_leaf.old8"
            func readEntry() -> int {
                return base
            }
            PrintLine(readEntry())
            base <- 7
            PrintLine(readEntry())
            PrintLine(bumpB())
            """;

        AssertAllModes("41\n7\n42\n", main);
    }
}
