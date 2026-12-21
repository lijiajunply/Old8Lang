using Old8Lang.Bytecode;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Modules;

/// <summary>
/// 模块函数写入导入模块变量的跨模式契约（批次 50，Todo 条目 2456）。
/// </summary>
/// <remarks>
/// 契约（解释器 / IL / VM 三模式一致）：模块 A 导入模块 B 后，A 的函数对 B 的模块级变量
/// 赋值写回 B 的同一份存储，B 自己的函数立即读到新值。普通 / 别名 / 选择性导入三种入口同形。
/// </remarks>
public class VMImportedModuleVariableWriteBackCrossModeTests
{
    private const string LeafModule = """
        base <- 41
        func bumpB() -> int {
            return base + 1
        }
        """;

    private const string MiddleModule = """
        import "./mod_b.old8"
        func bumpA() -> int {
            return bumpB()
        }
        func readBase() -> int {
            return base
        }
        func writeBase(v: int) -> void {
            base <- v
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
        var tempDir = Path.Combine(Path.GetTempPath(), "o8-modwrite-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            File.WriteAllText(Path.Combine(tempDir, "mod_b.old8"), LeafModule);
            File.WriteAllText(Path.Combine(tempDir, "mod_a.old8"), MiddleModule);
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
    public void AliasImport_WriteBackSharedWithProvider_AllModes()
    {
        const string main = """
            import "./mod_a.old8" as a
            a.writeBase(10)
            PrintLine(a.readBase())
            PrintLine(a.bumpA())
            """;

        AssertAllModes("10\n11\n", main);
    }

    [Fact]
    public void PlainImport_WriteBackSharedWithProvider_AllModes()
    {
        const string main = """
            import "./mod_a.old8"
            writeBase(10)
            PrintLine(readBase())
            PrintLine(bumpA())
            """;

        AssertAllModes("10\n11\n", main);
    }

    [Fact]
    public void SelectiveImport_WriteBackSharedWithProvider_AllModes()
    {
        const string main = """
            import { writeBase, readBase, bumpA } from "./mod_a.old8"
            writeBase(10)
            PrintLine(readBase())
            PrintLine(bumpA())
            """;

        AssertAllModes("10\n11\n", main);
    }
}
