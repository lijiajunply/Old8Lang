using Old8Lang.Bytecode;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Modules;

/// <summary>
/// 入口函数声明在 import 之前的跨模式契约（批次 51，Todo 条目 2461）。
/// </summary>
/// <remarks>
/// 契约（解释器 / IL / VM 三模式一致）：入口函数/类方法声明写在 <c>import</c> 之前时，
/// 函数体读取导入模块的模块级变量仍绑定到提供方模块的存储，与导入写在声明之前同形；
/// 入口顶层对该名字重新赋值仍只改入口自己的绑定，不回写模块存储（批次 50 语义）。
/// </remarks>
public class EntryFunctionBeforeImportModuleVariableCrossModeTests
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

    private static (string Interpreter, string Il, string Vm) RunAllModes(
        string mainCode,
        IReadOnlyDictionary<string, string>? extraModules = null)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "o8-entry-before-import-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            File.WriteAllText(Path.Combine(tempDir, "mod_leaf.old8"), Module);
            if (extraModules is not null)
            {
                foreach (var (name, code) in extraModules)
                {
                    File.WriteAllText(Path.Combine(tempDir, name), code);
                }
            }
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

    private static void AssertAllModes(
        string expected,
        string mainCode,
        IReadOnlyDictionary<string, string>? extraModules = null)
    {
        var (interpreted, il, vm) = RunAllModes(mainCode, extraModules);
        Assert.Equal(expected, interpreted);
        Assert.Equal(expected, il);
        Assert.Equal(expected, vm);
    }

    [Fact]
    public void EntryFunction_DeclaredBeforePlainImport_ReadsImportedModuleVariable_AllModes()
    {
        const string main = """
            func readEntry() -> int {
                return base
            }
            import "./mod_leaf.old8"
            PrintLine(readEntry())
            """;

        AssertAllModes("41\n", main);
    }

    [Fact]
    public void EntryReassignment_AfterLateImport_KeepsEntryBinding_AllModes()
    {
        // 与批次 50 的导入前置版本同口径：入口函数读导入值 41，入口重赋值只改入口绑定 7，
        // 模块函数仍读模块存储 41 并自增得到 42。
        const string main = """
            func readEntry() -> int {
                return base
            }
            import "./mod_leaf.old8"
            PrintLine(readEntry())
            base <- 7
            PrintLine(readEntry())
            PrintLine(bumpB())
            """;

        AssertAllModes("41\n7\n42\n", main);
    }

    [Fact]
    public void EntryFunction_DeclaredBeforeSelectiveImport_ReadsImportedModuleVariable_AllModes()
    {
        const string main = """
            func readBase() -> int {
                return base
            }
            import { base } from "./mod_leaf.old8"
            PrintLine(readBase())
            """;

        AssertAllModes("41\n", main);
    }

    [Fact]
    public void EntryFunction_DeclaredBeforeAliasImport_CallsAliasMember_AllModes()
    {
        const string main = """
            func callB() -> int {
                return m.bumpB()
            }
            import "./mod_leaf.old8" as m
            PrintLine(callB())
            """;

        AssertAllModes("42\n", main);
    }

    [Fact]
    public void InterleavedDeclaration_KeepsImportOrderAndSideEffects_AllModes()
    {
        var modules = new Dictionary<string, string>
        {
            ["mod_a.old8"] = "PrintLine(\"A\")\nax <- 1\n",
            ["mod_b.old8"] = "PrintLine(\"B\")\nbx <- 2\n"
        };
        const string main = """
            import "./mod_a.old8"
            func sum() -> int {
                return ax + bx
            }
            import "./mod_b.old8"
            PrintLine(sum())
            """;

        AssertAllModes("A\nB\n3\n", main, modules);
    }

    [Fact]
    public void EntryClassMethod_DeclaredBeforeImport_ReadsImportedModuleVariable_AllModes()
    {
        const string main = """
            class Reader {
                func readBase() -> int {
                    return base
                }
            }
            import "./mod_leaf.old8"
            reader <- Reader()
            PrintLine(reader.readBase())
            """;

        AssertAllModes("41\n", main);
    }
}
